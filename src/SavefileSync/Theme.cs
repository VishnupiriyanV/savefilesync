using Avalonia.Data.Converters;
using Avalonia.Media;
using SavefileSync.Core;

namespace SavefileSync;

public static class Theme
{
    private static readonly IBrush Mint = Brush("#6BE3B4");
    private static readonly IBrush Amber = Brush("#F2BE5C");
    private static readonly IBrush Sky = Brush("#7DBEF7");
    private static readonly IBrush Coral = Brush("#FF8A75");
    private static readonly IBrush Grey = Brush("#A3B0AB");

    private static readonly IBrush[] Tiles =
        [Brush("#2C4A40"), Brush("#4A3A2A"), Brush("#2B4257"), Brush("#4C3034"), Brush("#40385A"), Brush("#454A28")];

    public static readonly IValueConverter StatusBrush = new FuncValueConverter<SyncStatus, IBrush>(status => status switch
    {
        SyncStatus.InSync => Mint,
        SyncStatus.LocalNewer => Amber,
        SyncStatus.CloudNewer or SyncStatus.NotOnThisPc => Sky,
        SyncStatus.Conflict or SyncStatus.Unreadable => Coral,
        _ => Grey,
    });

    /// <summary>Background for games without a picture. Same name, same colour, on every PC.</summary>
    public static readonly IValueConverter TileBrush = new FuncValueConverter<string?, IBrush>(name =>
        Tiles[(name ?? "").Aggregate(0, (sum, c) => (sum * 31 + c) & 0xFFFF) % Tiles.Length]);

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color)).ToImmutable();
}
