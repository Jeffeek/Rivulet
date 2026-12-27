using Avalonia;
using Avalonia.Media.Imaging;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;
using SkiaSharp;

namespace Rivulet.Lab.Tests.Services;

public sealed class VectorAssetTests
{
    public static TheoryData<string> PackageKeys => [.. PackageCatalog.All.Select(static p => p.Key)];

    [
        Theory,
        MemberData(nameof(PackageKeys))
    ]
    public Task Load_CatalogPackage_RasterizesVisibleSquareBitmap(string key) => Ui.Run(() =>
    {
        var bitmap = VectorAsset.Load(key, 24).ShouldBeOfType<Bitmap>();

        bitmap.PixelSize.ShouldBe(new PixelSize(24, 24));
        using var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        stream.Position = 0;
        using var decoded = SKBitmap.Decode(stream);
        decoded.Pixels.ShouldContain(static p => p.Alpha > 0);
    });

    [Fact]
    public Task Load_SameKeyAndSize_ReturnsCachedBitmapPerSize() => Ui.Run(static () =>
    {
        var first = VectorAsset.Load("Core", 40);

        VectorAsset.Load("Core", 40).ShouldBeSameAs(first);
        var larger = VectorAsset.Load("Core", 48).ShouldBeOfType<Bitmap>();
        larger.ShouldNotBeSameAs(first);
        larger.PixelSize.ShouldBe(new PixelSize(48, 48));
    });

    [
        Theory,
        InlineData("", 24),
        InlineData("  ", 24),
        InlineData("Core", 0),
        InlineData("Core", -1),
        InlineData("NoSuchPackage", 24)
    ]
    public Task Load_InvalidRequest_ReturnsNull(string key, int side) => Ui.Run(() =>
    {
        VectorAsset.Load(key, side).ShouldBeNull();
        VectorAsset.Load(key, side).ShouldBeNull();
    });
}
