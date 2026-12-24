using CommunityToolkit.Mvvm.Input;

namespace SavefileSync.Dialogs;

public sealed partial class ConfirmDialog(string title, string message, string yes, string no) : Dialog<bool>
{
    public string Title => title;
    public string Message => message;
    public string Yes => yes;
    public string No => no;

    [RelayCommand]
    private void Confirm() => Close(true);
}
