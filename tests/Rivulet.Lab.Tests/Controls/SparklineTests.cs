using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Rivulet.Lab.Controls;
using Rivulet.Lab.Tests.Infrastructure;
using SkiaSharp;

namespace Rivulet.Lab.Tests.Controls;

// A 200x100 sparkline maps x to 3..197 and y from 97 (minimum) to 3 (maximum).
public sealed class SparklineTests
{
    [Fact]
    public Task Render_TwoValues_DrawsLineFromMinimumToMaximumOverBaseline() => Ui.Run(static () =>
    {
        Ui.DisableMotion();
        var chart = Chart();
        chart.Values = [0, 10];
        chart.Baseline = Brushes.Lime;

        return Host(chart,
            static window =>
            {
                using var frame = Capture(window);
                Has(frame, 3, 97, IsRed).ShouldBeTrue();
                Has(frame, 100, 49, IsRed).ShouldBeTrue();
                Has(frame, 197, 3, IsRed).ShouldBeTrue();
                Has(frame, 100, 99, static c => c is { Green: > 100, Red: < 80 }).ShouldBeTrue();
                Has(frame, 100, 20, IsRed).ShouldBeFalse();
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task Render_UnsortedValues_ScalesBetweenSmallestAndLargest() => Ui.Run(static () =>
    {
        Ui.DisableMotion();
        var chart = Chart();
        chart.Values = [5, 10, 0];

        return Host(chart,
            static window =>
            {
                using var frame = Capture(window);
                Has(frame, 3, 50, IsRed).ShouldBeTrue();
                Has(frame, 100, 3, IsRed).ShouldBeTrue();
                Has(frame, 196, 96, IsRed).ShouldBeTrue();
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task Render_FlatSeries_DrawsAlongTheBottom() => Ui.Run(static () =>
    {
        Ui.DisableMotion();
        var chart = Chart();
        chart.Values = [4, 4, 4];

        return Host(chart,
            static window =>
            {
                using var frame = Capture(window);
                Has(frame, 100, 97, IsRed).ShouldBeTrue();
                Has(frame, 100, 50, IsRed).ShouldBeFalse();
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task Render_NoStrokeOrBaseline_UsesCyanLineOnly() => Ui.Run(static () =>
    {
        Ui.DisableMotion();
        var chart = Chart();
        chart.Stroke = null;
        chart.Values = [0, 10];

        return Host(chart,
            static window =>
            {
                using var frame = Capture(window);
                Has(frame, 100, 49, static c => c is { Red: < 60, Green: > 200, Blue: > 200 }).ShouldBeTrue();
                Has(frame, 100, 98, static c => c != SKColors.Black).ShouldBeFalse();
                return Task.CompletedTask;
            });
    });

    [
        Theory,
        InlineData(null, 200, 100),
        InlineData(new double[0], 200, 100),
        InlineData(new double[] { 5 }, 200, 100),
        InlineData(new double[] { 1, 2 }, 1, 100),
        InlineData(new double[] { 1, 2 }, 200, 1)
    ]
    public Task Render_NothingToPlot_LeavesFrameBlank(double[]? values, double width, double height) => Ui.Run(() =>
    {
        Ui.DisableMotion();
        var chart = Chart();
        chart.Width = width;
        chart.Height = height;
        chart.Baseline = Brushes.Lime;
        chart.Values = values;

        return Host(chart,
            static window =>
            {
                using var frame = Capture(window);
                IsBlank(frame, SKColors.Black).ShouldBeTrue();
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task Values_ChangedWhileAttached_RevealsLineAndEndDot() => Ui.Run(static () =>
    {
        var chart = Chart();

        return Host(chart,
            async window =>
            {
                chart.Values = [0, 10, 0, 10];
                await Ui.WaitUntil(() => ShowsEndDot(window, 3));

                chart.Values = [10, 0];
                await Ui.WaitUntil(() => ShowsEndDot(window, 97));
            });
    });

    [Fact]
    public Task Detach_DuringReveal_ShowsCompleteLineWhenReattached() => Ui.Run(static () =>
    {
        var chart = Chart();
        var panel = new Panel { Children = { chart } };

        return Host(panel,
            window =>
            {
                chart.Values = [0, 10];
                panel.Children.Remove(chart);
                panel.Children.Add(chart);
                Dispatcher.UIThread.RunJobs();

                ShowsEndDot(window, 3).ShouldBeTrue();
                return Task.CompletedTask;
            });
    });

    private static Sparkline Chart() => new()
    {
        Width = 200,
        Height = 100,
        Stroke = Brushes.Red,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top
    };

    private static Task Host(Control content, Func<Window, Task> body) => Ui.Host(content,
        window =>
        {
            window.Width = 200;
            window.Height = 100;
            window.Background = Brushes.Black;
            Dispatcher.UIThread.RunJobs();
            return body(window);
        });

    // x = 198 lies inside the end dot but past the line's round cap, so only a fully revealed line paints it.
    private static bool ShowsEndDot(Window window, int y)
    {
        using var frame = Capture(window);
        return IsRed(frame.GetPixel(198, y));
    }

    private static bool IsRed(SKColor c) => c is { Red: > 180, Green: < 80, Blue: < 80 };

    internal static SKBitmap Capture(Window window)
    {
        using var rendered = window.CaptureRenderedFrame().ShouldNotBeNull();
        using var stream = new MemoryStream();
        rendered.Save(stream, new PngBitmapEncoderOptions());
        stream.Position = 0;
        return SKBitmap.Decode(stream);
    }

    /// <summary>Whether any pixel within one pixel of (x, y) matches, which tolerates anti-aliasing.</summary>
    private static bool Has(
        SKBitmap frame,
        int x,
        int y,
        Func<SKColor, bool> match
    )
    {
        for (var dx = -1; dx <= 1; dx++)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                var px = Math.Clamp(x + dx, 0, frame.Width - 1);
                var py = Math.Clamp(y + dy, 0, frame.Height - 1);
                if (match(frame.GetPixel(px, py))) return true;
            }
        }

        return false;
    }

    internal static bool IsBlank(SKBitmap frame, SKColor background) => frame.Pixels.All(c => c == background);
}
