using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Controls;

/// <summary>Renders one of the linked Rivulet package SVG vectors as crisp geometry, preserving fill and aspect ratio.</summary>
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
        VectorGeometry asset;
        try
        {
            asset = VectorAsset.Load(Package);
        }
        catch
        {
            return;
        }

        var side = Math.Min(Bounds.Width, Bounds.Height);
        var scale = Math.Min(side / asset.Width, side / asset.Height);
        var dx = (Bounds.Width - asset.Width * scale) / 2;
        var dy = (Bounds.Height - asset.Height * scale) / 2;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(dx, dy)))
            context.DrawGeometry(new ImmutableSolidColorBrush(asset.Fill), null, asset.Geometry);
    }
}
