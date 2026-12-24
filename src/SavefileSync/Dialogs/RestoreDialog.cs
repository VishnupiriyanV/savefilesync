using CommunityToolkit.Mvvm.Input;
using SavefileSync.Core;

namespace SavefileSync.Dialogs;

public enum RestoreAnswer { NotNow, Restore, OtherFolder }

public sealed record FileGroup(string Title, IReadOnlyList<string> Files);

public sealed partial class RestoreDialog(RestorePlan plan, bool canChangeFolder) : Dialog<RestoreAnswer>
{
    public string Title => $"Put these {plan.Game.Name} saves on this PC?";

    public string Version =>
        $"Uploaded {Format.When(plan.Snapshot.CreatedUtc)} from {plan.Snapshot.Device}, {Format.Size(plan.Snapshot.Size)}";

    public string Path => plan.Location.Path;
    public bool CanChangeFolder => canChangeFolder;
    public bool ReplacesFiles => plan.Replace.Count + plan.Delete.Count > 0;

    public List<FileGroup> Groups { get; } = new[]
    {
        Group("will be replaced", plan.Replace),
        Group("will be removed, not in this version", plan.Delete),
        Group("will be created", plan.Create),
    }.Where(g => g.Files.Count > 0).ToList();

    public string Yes => ReplacesFiles ? "Replace saves" : "Add saves";

    private static FileGroup Group(string what, List<SaveFile> files) =>
        new($"{Format.Count(files.Count, "file")} {what}", files.Select(f => f.Path).ToList());

    [RelayCommand]
    private void Restore() => Close(RestoreAnswer.Restore);

    [RelayCommand]
    private void OtherFolder() => Close(RestoreAnswer.OtherFolder);
}
