using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rivulet.Lab.Controls;
using Rivulet.Lab.Tests.Infrastructure;
using SkiaSharp;

namespace Rivulet.Lab.Tests.Controls;

public sealed class VectorIconTests
{
    [
        Theory,
        InlineData(double.PositiveInfinity, double.PositiveInfinity, 32, 32),
        InlineData(10, 100, 10, 32),
        InlineData(100, 12, 32, 12)
    ]
    public Task Measure_UsesSizeCappedByAvailableSpace(
        double availableWidth,
        double availableHeight,
        double width,
        double height
    ) => Ui.Run(() =>
    {
        var icon = new VectorIcon { Size = 32 };

        icon.Measure(new Size(availableWidth, availableHeight));

        icon.DesiredSize.ShouldBe(new Size(width, height));
    });

    [Fact]
    public Task Size_Changed_Remeasures() => Ui.Run(static () =>
    {
        var icon = new VectorIcon { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

        return Ui.Host(icon,
            _ =>
            {
                icon.Bounds.Size.ShouldBe(new Size(20, 20));

                icon.Size = 48;
                Dispatcher.UIThread.RunJobs();

                icon.Bounds.Size.ShouldBe(new Size(48, 48));
                return Task.CompletedTask;
            });
    });

    [
        Theory,
        InlineData("Core", true),
        InlineData("Csv", true),
        InlineData("Pipeline", true),
        InlineData(null, false),
        InlineData("", false),
        InlineData("  ", false),
        InlineData("NoSuchPackage", false)
    ]
    public Task Render_DrawsOnlyKnownPackages(string? package, bool drawn) => Ui.Run(() =>
    {
        var icon = new VectorIcon { Package = package, Width = 64, Height = 64, Size = 64 };

        return Host(icon,
            window =>
            {
                using var frame = SparklineTests.Capture(window);
                SparklineTests.IsBlank(frame, SKColors.White).ShouldBe(!drawn);
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task Render_WideBounds_CentersSquareIcon() => Ui.Run(static () =>
    {
        var icon = new VectorIcon { Package = "Core", Width = 120, Height = 40 };

        return Host(icon,
            static window =>
            {
                using var frame = SparklineTests.Capture(window);
                var ink = Enumerable.Range(0, frame.Width)
                    .Where(x => Enumerable.Range(0, frame.Height).Any(y => frame.GetPixel(x, y) != SKColors.White))
                    .ToList();

                ink.ShouldNotBeEmpty();
                ink[0].ShouldBeGreaterThanOrEqualTo(40);
                ink[^1].ShouldBeLessThan(80);
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task Render_TallBounds_CentersSquareIconVertically() => Ui.Run(static () =>
    {
        var icon = new VectorIcon { Package = "Core", Width = 40, Height = 64, Size = 64 };

        return Host(icon,
            static window =>
            {
                using var frame = SparklineTests.Capture(window);
                var ink = Enumerable.Range(0, frame.Height)
                    .Where(y => Enumerable.Range(0, frame.Width).Any(x => frame.GetPixel(x, y) != SKColors.White))
                    .ToList();

                // A 40 px square centred in 64 px leaves 12 px above and below.
                ink.ShouldNotBeEmpty();
                ink[0].ShouldBeGreaterThanOrEqualTo(12);
                ink[^1].ShouldBeLessThan(52);
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task Package_Changed_Repaints() => Ui.Run(static () =>
    {
        var icon = new VectorIcon { Width = 64, Height = 64, Size = 64 };

        return Host(icon,
            window =>
            {
                icon.Package = "Core";
                using var shown = SparklineTests.Capture(window);
                SparklineTests.IsBlank(shown, SKColors.White).ShouldBeFalse();

                icon.Package = null;
                using var cleared = SparklineTests.Capture(window);
                SparklineTests.IsBlank(cleared, SKColors.White).ShouldBeTrue();
                return Task.CompletedTask;
            });
    });

    private static Task Host(Control icon, Func<Window, Task> body)
    {
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.VerticalAlignment = VerticalAlignment.Top;
        return Ui.Host(icon,
            window =>
            {
                window.Width = 120;
                window.Height = 64;
                window.Background = Brushes.White;
                Dispatcher.UIThread.RunJobs();
                return body(window);
            });
    }
}
