using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace SavefileSync.Views;

internal static class Focusing
{
    /// <summary>Focuses the first text box, or failing that the first button.</summary>
    public static void MoveFocusInside(this Control control)
    {
        var inside = control.GetVisualDescendants().OfType<InputElement>()
            .Where(c => c is { Focusable: true, IsEffectivelyEnabled: true, IsEffectivelyVisible: true })
            .ToList();
        (inside.FirstOrDefault(c => c is TextBox) ?? inside.FirstOrDefault(c => c is Button))?.Focus();
    }
}
