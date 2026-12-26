using System.Collections.Concurrent;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Rivulet.Lab.Models;
using SkiaSharp;
using Svg.Skia;

namespace Rivulet.Lab.Services;

/// <summary>Rasterizes the linked SVG package vectors with Svg.Skia and caches the results per pixel size.</summary>
public static class VectorAsset
{
    private static readonly ConcurrentDictionary<string, Lazy<SKSvg?>> Documents = new();
    private static readonly ConcurrentDictionary<(string Key, int PixelSide), Bitmap> Bitmaps = new();

    /// <summary>Returns a transparent bitmap of the package icon fitted into a square of <paramref name="pixelSide"/> px.</summary>
    public static IImage? Load(string key, int pixelSide)
    {
        if (string.IsNullOrWhiteSpace(key) || pixelSide <= 0) return null;

        var cacheKey = (key, pixelSide);
        if (Bitmaps.TryGetValue(cacheKey, out var cached)) return cached;

        try
        {
            var document = Documents.GetOrAdd(key, static k => new Lazy<SKSvg?>(() => CreateDocument(k)));
            var bitmap = document.Value is { } svg ? Rasterize(svg, pixelSide) : null;
            if (bitmap is null) return null;

            Bitmaps[cacheKey] = bitmap;
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static SKSvg? CreateDocument(string key)
    {
        var packageName = PackageCatalog.Find(key)?.PackageName ?? ("Rivulet." + key);
        var uri = new Uri($"avares://Rivulet.Lab/Assets/PackageVectors/{packageName}.svg");
        var svg = new SKSvg();
        try
        {
            using var source = AssetLoader.Open(uri);
            using var buffer = new MemoryStream();
            source.CopyTo(buffer);
            buffer.Position = 0;
            svg.Load(buffer);
            return svg;
        }
        catch
        {
            svg.Dispose();
            return null;
        }
    }

    private static Bitmap? Rasterize(SKSvg svg, int pixelSide)
    {
        var picture = svg.Picture;
        if (picture is null) return null;

        var bounds = picture.CullRect;
        if (bounds.Width <= 0 || bounds.Height <= 0) return null;

        var info = new SKImageInfo(pixelSide, pixelSide, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            var scale = Math.Min(pixelSide / bounds.Width, pixelSide / bounds.Height);
            canvas.Translate(
                ((pixelSide - (bounds.Width * scale)) / 2f) - (bounds.Left * scale),
                ((pixelSide - (bounds.Height * scale)) / 2f) - (bounds.Top * scale));
            canvas.Scale(scale);
            canvas.DrawPicture(picture);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        if (data is null) return null;

        using var stream = data.AsStream();
        return new Bitmap(stream);
    }
}
