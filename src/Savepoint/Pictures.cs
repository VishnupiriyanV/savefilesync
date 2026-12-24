using Savepoint.Core;
using SkiaSharp;

namespace Savepoint;

public static class Pictures
{
    private const int MaxWidth = 800;

    /// <summary>Shrinks a picture to a sensible size before it goes to the cloud.</summary>
    public static byte[] Prepare(string path)
    {
        using var original = SKBitmap.Decode(path)
            ?? throw new SavepointException("That file isn't a picture Savepoint can open. Try a PNG or JPG.");
        var width = Math.Min(MaxWidth, original.Width);
        var height = Math.Max(1, (int)((long)original.Height * width / original.Width));
        using var small = original.Resize(
            new SKImageInfo(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var image = SKImage.FromBitmap(small);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 88);
        return data.ToArray();
    }
}
