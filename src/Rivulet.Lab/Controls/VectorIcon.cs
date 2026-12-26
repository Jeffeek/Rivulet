using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Controls;

/// <summary>Renders a linked Rivulet package SVG vector as a crisp, aspect-preserving icon.</summary>
public sealed class VectorIcon : Control
{
    public static readonly StyledProperty<string?> PackageProperty =
        AvaloniaProperty.Register<VectorIcon, string?>(nameof(Package));

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<VectorIcon, double>(nameof(Size), 20d);

    public string? Package
    {
        get => GetValue(PackageProperty);
        set => SetValue(PackageProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    static VectorIcon()
    {
        AffectsRender<VectorIcon>(PackageProperty, SizeProperty);
        AffectsMeasure<VectorIcon>(SizeProperty);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? Size : Math.Min(Size, availableSize.Width),
            double.IsInfinity(availableSize.Height) ? Size : Math.Min(Size, availableSize.Height));

    public override void Render(DrawingContext context)
    {
        if (string.IsNullOrWhiteSpace(Package)) return;

        var side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 0) return;

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var pixelSide = Math.Max(1, (int)Math.Ceiling(side * scaling));
        var image = VectorAsset.Load(Package, pixelSide);
        if (image is null) return;

        var dx = (Bounds.Width - side) / 2;
        var dy = (Bounds.Height - side) / 2;
        context.DrawImage(image, new Rect(dx, dy, side, side));
    }
}
