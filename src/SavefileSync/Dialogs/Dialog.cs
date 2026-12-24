using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SavefileSync.Dialogs;

/// <summary>A question shown over the main window. Dismissing it always means "do nothing".</summary>
public abstract partial class Dialog : ObservableObject
{
    [RelayCommand]
    public abstract void Dismiss();
}

public abstract class Dialog<T> : Dialog where T : struct
{
    private readonly TaskCompletionSource<T> _answer = new();

    public Task<T> Answer => _answer.Task;

    protected void Close(T answer) => _answer.TrySetResult(answer);

    public override void Dismiss() => Close(default);
}
