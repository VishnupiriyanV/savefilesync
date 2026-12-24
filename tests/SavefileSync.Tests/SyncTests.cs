using SavefileSync.Core;
using SavefileSync.Core.Cloud;
using Xunit;

namespace SavefileSync.Tests;

public sealed class SyncTests : IDisposable
{
    private readonly World _world = new();
    private readonly Pc _alice;
    private readonly Pc _bob;

    public SyncTests()
    {
        _alice = _world.NewPc("alice");
        _bob = _world.NewPc("bob");
    }

    public void Dispose() => _world.Dispose();

    private async Task AliceSyncs()
    {
        _alice.Write("slot1.sav", "day 1");
        _alice.Write("profiles/main.json", "{}");
        await _alice.Engine.AddAsync("Game", _alice.Saves);
        await _alice.Upload();
    }

    [Fact]
    public async Task Saves_travel_between_two_pcs_and_back()
    {
        await AliceSyncs();
        Assert.Equal(SyncStatus.InSync, (await _alice.State()).Status);

        var onBob = await _bob.State();
        Assert.Equal(SyncStatus.NotOnThisPc, onBob.Status);
        Assert.Equal(_bob.Saves, onBob.LocalPath);
        Assert.Equal(SyncStatus.InSync, (await _bob.Restore()).Status);
        Assert.Equal("day 1", _bob.Read("slot1.sav"));
        Assert.True(_bob.Has("profiles/main.json"));

        _bob.Write("slot1.sav", "day 2");
        Assert.Equal(SyncStatus.LocalNewer, (await _bob.State()).Status);
        await _bob.Upload();

        Assert.Equal(SyncStatus.CloudNewer, (await _alice.State()).Status);
        await _alice.Restore();
        Assert.Equal("day 2", _alice.Read("slot1.sav"));
    }

    [Fact]
    public async Task Changes_on_both_sides_are_a_conflict_and_never_resolved_silently()
    {
        await AliceSyncs();
        await _bob.Restore();
        _alice.Write("slot1.sav", "alice");
        _bob.Write("slot1.sav", "bob");
        await _alice.Upload();

        Assert.Equal(SyncStatus.Conflict, (await _bob.State()).Status);
        await Assert.ThrowsAsync<SavefileSyncException>(() => _bob.Upload());

        await _bob.Upload(replaceCloud: true);
        Assert.Equal(SyncStatus.CloudNewer, (await _alice.State()).Status);
    }

    [Fact]
    public async Task Different_saves_on_a_new_pc_are_a_conflict()
    {
        await AliceSyncs();
        _bob.Write("slot1.sav", "something else");
        Assert.Equal(SyncStatus.Conflict, (await _bob.State()).Status);
    }

    [Fact]
    public async Task Same_saves_on_a_new_pc_are_in_sync_right_away()
    {
        await AliceSyncs();
        _bob.Write("slot1.sav", "day 1");
        _bob.Write("profiles/main.json", "{}");
        Assert.Equal(SyncStatus.InSync, (await _bob.State()).Status);
    }

    [Fact]
    public async Task Empty_folder_never_overwrites_the_cloud()
    {
        await AliceSyncs();
        Directory.Delete(_alice.Saves, recursive: true);
        Directory.CreateDirectory(_alice.Saves);

        Assert.Equal(SyncStatus.NotOnThisPc, (await _alice.State()).Status);
        await Assert.ThrowsAsync<SavefileSyncException>(() => _alice.Upload(replaceCloud: true));
        await _alice.Restore();
        Assert.Equal("day 1", _alice.Read("slot1.sav"));
    }

    [Fact]
    public async Task Uploading_over_a_sync_from_another_pc_is_refused()
    {
        await AliceSyncs();
        await _bob.Restore();
        _bob.Write("slot1.sav", "bob");
        var seenByBob = (await _bob.State()).Game;
        _alice.Write("slot1.sav", "alice");
        await _alice.Upload();

        await Assert.ThrowsAsync<CloudChangedException>(() => _bob.Engine.UploadAsync(seenByBob));
        Assert.Equal(SyncStatus.InSync, (await _alice.State()).Status);
        Assert.Equal(2, SnapshotCount());
    }

    [Fact]
    public async Task Interrupted_upload_keeps_the_old_version_current()
    {
        await AliceSyncs();
        _alice.Write("slot1.sav", "day 2");
        var seen = (await _alice.State()).Game;
        var flaky = new SyncEngine(
            new FailingStore(new FolderStore(_world.CloudFolder), "games/"), _alice.Local, _alice.Paths, "alice-pc");

        await Assert.ThrowsAsync<IOException>(() => flaky.UploadAsync(seen));
        Assert.Equal(SyncStatus.LocalNewer, (await _alice.State()).Status);
        await _bob.Restore();
        Assert.Equal("day 1", _bob.Read("slot1.sav"));
    }

    [Fact]
    public async Task Restore_plan_lists_changes_and_the_old_files_are_backed_up()
    {
        await AliceSyncs();
        _bob.Write("slot1.sav", "old");
        _bob.Write("extra.sav", "extra");

        var plan = await _bob.Engine.PlanRestoreAsync((await _bob.State()).Game);
        Assert.Equal(["profiles/main.json"], plan.Create.Select(f => f.Path));
        Assert.Equal(["slot1.sav"], plan.Replace.Select(f => f.Path));
        Assert.Equal(["extra.sav"], plan.Delete.Select(f => f.Path));
        Assert.Equal("old", _bob.Read("slot1.sav"));

        await _bob.Engine.RestoreAsync(plan);
        Assert.False(_bob.Has("extra.sav"));
        var backup = Directory.GetFiles(_bob.Local.Backups, "*.zip", SearchOption.AllDirectories).Single();
        using var zip = System.IO.Compression.ZipFile.OpenRead(backup);
        Assert.Equal(["extra.sav", "slot1.sav"], zip.Entries.Select(e => e.FullName).Order());
    }

    [Fact]
    public async Task Restore_stops_if_the_saves_changed_after_the_preview()
    {
        await AliceSyncs();
        _bob.Write("slot1.sav", "old");
        var plan = await _bob.Engine.PlanRestoreAsync((await _bob.State()).Game);
        _bob.Write("slot1.sav", "just played");

        await Assert.ThrowsAsync<SavefileSyncException>(() => _bob.Engine.RestoreAsync(plan));
        Assert.Equal("just played", _bob.Read("slot1.sav"));
    }

    [Fact]
    public async Task Damaged_download_changes_nothing()
    {
        await AliceSyncs();
        _bob.Write("slot1.sav", "old");
        var zip = Directory.GetFiles(_world.CloudFolder, "*.zip", SearchOption.AllDirectories).Single();
        File.WriteAllText(zip, "garbage");

        await Assert.ThrowsAsync<SavefileSyncException>(() => _bob.Restore());
        Assert.Equal("old", _bob.Read("slot1.sav"));
    }

    [Fact]
    public async Task Failed_restore_puts_the_old_saves_back()
    {
        await AliceSyncs();
        _alice.Write("a.sav", "cloud a");
        _alice.Write("z.sav", "cloud z");
        await _alice.Upload();

        // A folder sitting where z.sav should go makes the last file fail.
        _bob.Write("a.sav", "bob a");
        _bob.Write("slot1.sav", "bob 1");
        Directory.CreateDirectory(Path.Combine(_bob.Saves, "z.sav"));

        await Assert.ThrowsAsync<SavefileSyncException>(() => _bob.Restore());
        Assert.Equal("bob a", _bob.Read("a.sav"));
        Assert.Equal("bob 1", _bob.Read("slot1.sav"));
        Assert.False(_bob.Has("profiles/main.json"));
    }

    [Fact]
    public async Task Older_version_can_be_restored_and_then_synced()
    {
        await AliceSyncs();
        _alice.Write("slot1.sav", "day 2");
        await _alice.Upload();

        var history = await _alice.Engine.HistoryAsync();
        Assert.Equal([HistoryAction.Uploaded, HistoryAction.Uploaded, HistoryAction.Added],
            history.Select(h => h.Entry.Action));
        Assert.Equal("alice-pc", history[0].Entry.Device);

        var state = await _alice.Restore(history[1].Entry.Snapshot);
        Assert.Equal("day 1", _alice.Read("slot1.sav"));
        Assert.Equal(SyncStatus.LocalNewer, state.Status);
        await _alice.Upload();
        Assert.Equal(SyncStatus.InSync, (await _alice.State()).Status);
    }

    [Fact]
    public async Task Only_recent_versions_are_kept()
    {
        await AliceSyncs();
        for (var i = 0; i < 12; i++)
        {
            _alice.Write("slot1.sav", $"round {i}");
            await _alice.Upload();
        }

        Assert.Equal(10, SnapshotCount());
        Assert.Equal(10, (await _alice.Engine.HistoryAsync()).Count(h => h.CanRestore));
        await _bob.Restore();
        Assert.Equal("round 11", _bob.Read("slot1.sav"));
    }

    [Fact]
    public async Task Single_file_saves_leave_their_neighbours_alone()
    {
        _alice.Write("save.dat", "mine");
        await _alice.Engine.AddAsync("Game", Path.Combine(_alice.Saves, "save.dat"));
        await _alice.Upload();

        _bob.Write("settings.ini", "keep me");
        await _bob.Restore();
        Assert.Equal("mine", _bob.Read("save.dat"));
        Assert.Equal("keep me", _bob.Read("settings.ini"));
    }

    [Fact]
    public async Task Picking_another_folder_only_affects_this_pc()
    {
        await AliceSyncs();
        var game = (await _bob.State()).Game;
        var elsewhere = Path.Combine(_bob.Home, "Games", "saves");
        await _bob.Engine.EditAsync(game.Id, "Renamed", path: elsewhere);
        await _bob.Restore();

        Assert.True(File.Exists(Path.Combine(elsewhere, "slot1.sav")));
        var onAlice = await _alice.State();
        Assert.Equal("Renamed", onAlice.Game.Name);
        Assert.Equal(_alice.Saves, onAlice.LocalPath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Moving_to_a_folder_with_other_saves_is_a_conflict(bool forEveryPc)
    {
        await AliceSyncs();
        await _bob.Restore();
        var before = (await _alice.State()).Game;
        foreach (var pc in new[] { _alice, _bob })
        {
            Directory.CreateDirectory(Path.Combine(pc.Home, "Other"));
            File.WriteAllText(Path.Combine(pc.Home, "Other", "slot1.sav"), "unrelated");
        }

        var moved = await _alice.Engine.EditAsync(
            before.Id, "Game", path: Path.Combine(_alice.Home, "Other"), pathForEveryPc: forEveryPc);
        Assert.Equal(SyncStatus.Conflict, moved.Status);
        await Assert.ThrowsAsync<SavefileSyncException>(() => _alice.Upload());

        // Bob never picked a folder himself, so he follows the shared one.
        Assert.Equal(forEveryPc ? SyncStatus.Conflict : SyncStatus.InSync, (await _bob.State()).Status);
        Assert.Equal(before.Head!.Id, (await _bob.State()).Game.Head!.Id);
    }

    [Fact]
    public async Task Undo_finds_files_whose_name_only_differs_in_case()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs a case-insensitive file system.");
        _alice.Write("Slot1.sav", "cloud 1");
        _alice.Write("z.sav", "cloud z");
        await _alice.Engine.AddAsync("Game", _alice.Saves);
        await _alice.Upload();

        // A folder in the way of the temp file makes z.sav fail after Slot1.sav was replaced.
        _bob.Write("slot1.sav", "bob 1");
        _bob.Write("z.sav", "bob z");
        Directory.CreateDirectory(Path.Combine(_bob.Saves, "z.sav.savefilesync-tmp"));

        await Assert.ThrowsAsync<SavefileSyncException>(() => _bob.Restore());
        Assert.Equal("bob 1", _bob.Read("slot1.sav"));
        Assert.Equal("bob z", _bob.Read("z.sav"));
    }

    [Fact]
    public void Renaming_only_the_case_is_not_a_change()
    {
        SaveFile File(string name) => new(name, "abc", 1, default);
        Assert.Equal(SaveLocation.HashOf([File("Slot1.sav")]), SaveLocation.HashOf([File("slot1.sav")]));
    }

    [Fact]
    public async Task Covers_sync_and_get_replaced()
    {
        await AliceSyncs();
        var id = (await _alice.State()).Game.Id;
        await _alice.Engine.EditAsync(id, "Game", [1, 2, 3]);
        await _alice.Engine.EditAsync(id, "Game", [4, 5, 6]);

        Assert.Equal([4, 5, 6], (await _bob.Engine.GetCoverAsync((await _bob.State()).Game))!);
        Assert.Single(Directory.GetFiles(Path.Combine(_world.CloudFolder, "covers")));
    }

    [Fact]
    public async Task Removing_a_game_clears_the_cloud_but_not_the_pc()
    {
        await AliceSyncs();
        await _alice.Engine.RemoveAsync((await _alice.State()).Game.Id);

        Assert.Empty(await _bob.Engine.LoadAsync());
        Assert.Equal(0, SnapshotCount());
        Assert.Equal("day 1", _alice.Read("slot1.sav"));
        Assert.Equal(HistoryAction.Removed, (await _bob.Engine.HistoryAsync())[0].Entry.Action);
    }

    [Fact]
    public async Task Bad_locations_are_refused()
    {
        await AliceSyncs();
        await Assert.ThrowsAsync<SavefileSyncException>(() => _alice.Engine.AddAsync("Again", _alice.Saves));
        await Assert.ThrowsAsync<SavefileSyncException>(() => _alice.Engine.AddAsync("Home", _alice.Home));
        await Assert.ThrowsAsync<SavefileSyncException>(() => _alice.Engine.AddAsync("AppData", _alice.AppData));
    }

    [Fact]
    public async Task Losing_local_state_is_harmless()
    {
        await AliceSyncs();
        File.WriteAllText(Path.Combine(_alice.Local.Root, "state.json"), "{ nope");
        var again = _world.NewPc("alice");
        Assert.Equal(SyncStatus.InSync, (await again.State()).Status);
    }

    [Theory]
    [InlineData("../evil.sav")]
    [InlineData("/etc/evil")]
    [InlineData("a/../../evil")]
    [InlineData("a\\evil")]
    public void Snapshot_names_cannot_escape_the_folder(string name)
    {
        var location = new SaveLocation(_alice.Saves, false, "");
        Assert.Throws<SavefileSyncException>(() => location.Resolve(name));
    }

    [Fact]
    public void Paths_use_the_most_specific_folder()
    {
        Assert.Equal("{AppData}/Game", _alice.Paths.ToPortable(_alice.Saves));
        Assert.Equal("{Home}/AppData/RoamingOther", _alice.Paths.ToPortable(_alice.AppData + "Other"));
        Assert.Equal(_bob.Saves, _bob.Paths.ToLocal("{AppData}/Game"));
        Assert.Null(_bob.Paths.ToLocal("{Steam}/userdata"));
        Assert.Null(_bob.Paths.ToLocal("{Home}/../alice"));
    }

    private int SnapshotCount() =>
        Directory.GetFiles(_world.CloudFolder, "*.zip", SearchOption.AllDirectories).Length;

    private sealed class FailingStore(ICloudStore inner, string prefix) : ICloudStore
    {
        public Task<List<CloudFile>> ListAsync(CancellationToken ct) => inner.ListAsync(ct);

        public Task<bool> DownloadAsync(string name, Stream destination, CancellationToken ct) =>
            inner.DownloadAsync(name, destination, ct);

        public Task DeleteAsync(string name, CancellationToken ct) => inner.DeleteAsync(name, ct);

        public Task UploadAsync(string name, Stream content, IProgress<long>? progress, CancellationToken ct) =>
            name.StartsWith(prefix)
                ? throw new IOException("connection lost")
                : inner.UploadAsync(name, content, progress, ct);
    }
}
