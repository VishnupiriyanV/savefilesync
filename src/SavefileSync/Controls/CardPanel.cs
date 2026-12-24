using Avalonia;
using Avalonia.Controls;

namespace SavefileSync.Controls;

/// <summary>Equal columns, as many as fit, stretched to use the full width.</summary>
public sealed class CardPanel : Panel
{
    private const double MinCard = 236;
    private const double Gap = 18;

    protected override Size MeasureOverride(Size available)
    {
        var (columns, width) = Columns(available.Width);
        foreach (var child in Children)
            child.Measure(new Size(width, double.PositiveInfinity));
        var rows = (Children.Count + columns - 1) / columns;
        return new Size(available.Width, Math.Max(0, rows * (RowHeight + Gap) - Gap));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (columns, width) = Columns(final.Width);
        for (var i = 0; i < Children.Count; i++)
        {
            var x = i % columns * (width + Gap);
            var y = i / columns * (RowHeight + Gap);
            Children[i].Arrange(new Rect(x, y, width, RowHeight));
        }

        return final;
    }

    private double RowHeight => Children.Count == 0 ? 0 : Children.Max(c => c.DesiredSize.Height);

    private static (int Count, double Width) Columns(double available)
    {
        var count = Math.Max(1, (int)((available + Gap) / (MinCard + Gap)));
        return (count, Math.Max(0, (available - Gap * (count - 1)) / count));
    }
}
