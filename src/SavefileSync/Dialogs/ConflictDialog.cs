using CommunityToolkit.Mvvm.Input;
using SavefileSync.Core;

namespace SavefileSync.Dialogs;

public enum ConflictAnswer { Neither, KeepLocal, KeepCloud }

public sealed partial class ConflictDialog(GameState state, RestorePlan plan) : Dialog<ConflictAnswer>
{
    private readonly LocalScan _local = state.Local!;
    private readonly Snapshot _cloud = state.Game.Head!;

    public string Title => $"Which {state.Game.Name} saves do you want to keep?";

    public string LocalWhen => $"Last played {Format.When(_local.LastModifiedUtc)}";
    public string LocalSize => $"{Format.Count(_local.Files.Count, "file")}, {Format.Size(_local.Size)}";
    public string CloudWhen => $"Last played {Format.When(_cloud.Files.Max(f => f.ModifiedUtc))}";
    public string CloudSize => $"{Format.Count(_cloud.Files.Count, "file")}, {Format.Size(_cloud.Size)}, from {_cloud.Device}";

    public string LocalEffect => "Uploads these saves. The current cloud version stays in the history.";

    public string CloudEffect
    {
        get
        {
            var changes = new[]
            {
                (plan.Replace.Count, "replaced"), (plan.Create.Count, "added"), (plan.Delete.Count, "removed"),
            }.Where(c => c.Count > 0).Select(c => $"{c.Count} {c.Item2}");
            return $"Files on this PC: {string.Join(", ", changes)}. The current ones are backed up first.";
        }
    }

    [RelayCommand]
    private void KeepLocal() => Close(ConflictAnswer.KeepLocal);

    [RelayCommand]
    private void KeepCloud() => Close(ConflictAnswer.KeepCloud);
}
