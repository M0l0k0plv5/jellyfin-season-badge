using SkiaSharp;

namespace Jellyfin.Plugin.SeasonBadge.Posters;

/// <summary>
/// Draws a badge into a poster.
/// </summary>
internal static class PosterPainter
{
    private const int MinWidth = 60; // smaller ones: nothing to read there
    private const int Quality = 90;

    /// <summary>
    /// Returns the poster with the badge in the format given, or null if it can't or needn't be drawn.
    /// </summary>
    public static byte[]? Draw(byte[] image, SKEncodedImageFormat format, PosterBadge badge)
    {
        using SKData source = SKData.CreateCopy(image);
        using SKCodec? codec = SKCodec.Create(source);
        if (codec is null)
        {
            return null;
        }

        using SKBitmap? bitmap = SKBitmap.Decode(codec);
        if (bitmap is null || bitmap.Width < MinWidth)
        {
            return null;
        }

        using SKSurface? surface = SKSurface.Create(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null)
        {
            return null;
        }

        SKCanvas canvas = surface.Canvas;
        canvas.DrawBitmap(bitmap, 0, 0);

        // Sized by the shorter side, so a wide picture doesn't get a giant one
        float size = Math.Min(bitmap.Width, bitmap.Height * 2 / 3f) * 0.095f;
        float margin = size * 0.4f;
        float width = badge.Text.Sum(c => Glyphs.All[c].Width) * size / 1000f + size;
        float height = size * 1.45f;
        float x = badge.Position.EndsWith("right", StringComparison.Ordinal) ? bitmap.Width - margin - width : margin;
        float y = badge.Position.StartsWith("bottom", StringComparison.Ordinal) ? bitmap.Height - margin - height : margin;

        using SKPaint paint = new() { IsAntialias = true, Color = SKColor.Parse(badge.Color) };
        canvas.DrawRoundRect(x, y, width, height, size * 0.35f, size * 0.35f, paint);

        paint.Color = SKColors.White;
        canvas.Translate(x + (size / 2), y + ((height + (Glyphs.CapHeight * size / 1000f)) / 2));
        canvas.Scale(size / 1000f);
        foreach (char c in badge.Text)
        {
            (int advance, string outline) = Glyphs.All[c];
            using SKPath? path = SKPath.ParseSvgPathData(outline);
            if (path is not null)
            {
                canvas.DrawPath(path, paint);
            }

            canvas.Translate(advance, 0);
        }

        using SKImage result = surface.Snapshot();
        using SKData? data = result.Encode(format, Quality);
        return data?.ToArray();
    }
}
