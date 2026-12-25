using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Controls;

/// <summary>Small moving dot that signals active data flow; speed follows throughput.</summary>
public sealed class FlowPulse : Control
{
    public static readonly StyledProperty<bool> ActiveProperty =
        AvaloniaProperty.Register<FlowPulse, bool>(nameof(Active));

    public static readonly StyledProperty<double> SpeedProperty =
        AvaloniaProperty.Register<FlowPulse, double>(nameof(Speed), 40);

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<FlowPulse, IBrush?>(nameof(Stroke));

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public FlowPulse()
    {
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Background, (_, _) => Tick());
        _timer.Start();
    }

    public bool Active
    {
        get => GetValue(ActiveProperty);
        set => SetValue(ActiveProperty, value);
    }

    public double Speed
    {
        get => GetValue(SpeedProperty);
        set => SetValue(SpeedProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    static FlowPulse()
    {
        AffectsRender<FlowPulse>(ActiveProperty, SpeedProperty, StrokeProperty);
    }

    private void Tick()
    {
        if (Active && MotionService.Enabled) InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (!Active || !MotionService.Enabled) return;
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 6 || h < 2) return;

        var brush = Stroke ?? Brushes.Cyan;
        var cy = h / 2;
        using (context.PushOpacity(0.22))
            context.DrawLine(new Pen(brush, 1), new Point(0, cy), new Point(w, cy));

        var speed = 24 + Math.Clamp(Math.Abs(Speed) * 0.9, 0, 96);
        var phase = _clock.Elapsed.TotalSeconds * speed / w % 1;
        var x = 2 + phase * (w - 4);
        context.DrawLine(new Pen(brush, 1.5, lineCap: PenLineCap.Round), new Point(Math.Max(0, x - 7), cy), new Point(x, cy));
        context.DrawEllipse(brush, null, new Point(x, cy), 2, 2);
    }
}
