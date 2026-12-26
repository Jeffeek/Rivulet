using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Controls;

/// <summary>Minimal sparkline: 2 px polyline, no gridlines, one baseline.</summary>
public sealed class Sparkline : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<IBrush?> BaselineProperty =
        AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Baseline));

    private readonly DispatcherTimer _timer;
    private double _reveal = 1;
    private long _startMs;
    private bool _attached;

    public Sparkline()
    {
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(MotionService.SparklineFrameMs), DispatcherPriority.Render, (_, _) => OnFrame());
        _timer.Stop();
        AttachedToVisualTree += (_, _) => _attached = true;
        DetachedFromVisualTree += (_, _) =>
        {
            _attached = false;
            _reveal = 1;
            _timer.Stop();
        };
    }

    public IReadOnlyList<double>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public IBrush? Baseline
    {
        get => GetValue(BaselineProperty);
        set => SetValue(BaselineProperty, value);
    }

    static Sparkline() => AffectsRender<Sparkline>(ValuesProperty, StrokeProperty, BaselineProperty);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ValuesProperty) return;

        if (!MotionService.Enabled || !_attached)
        {
            _reveal = 1;
            _timer.Stop();
            return;
        }

        _reveal = 0;
        _startMs = Environment.TickCount64;
        if (!_timer.IsEnabled)
            _timer.Start();
    }

    private void OnFrame()
    {
        var t = Math.Clamp((Environment.TickCount64 - _startMs) / 150.0, 0, 1);
        _reveal = 1 - Math.Pow(1 - t, 3);
        if (t >= 1)
            _timer.Stop();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var values = Values;
        if (values is null || values.Count < 2)
            return;

        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 1 || h <= 1)
            return;

        var brush = Stroke ?? Brushes.Cyan;
        var pen = new Pen(brush, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        if (Baseline is not null)
            // ReSharper disable once RedundantArgumentDefaultValue
            context.DrawLine(new Pen(Baseline, 1), new Point(0, h - 0.5), new Point(w, h - 0.5));

        var min = values[0];
        var max = min;
        for (var i = 1; i < values.Count; i++)
        {
            var v = values[i];
            if
                (v < min) min = v;
            else if
                (v > max) max = v;
        }

        var range = max - min;
        if (range < 1e-6)
            range = 1;
        const double pad = 3.0;
        var visible = Math.Clamp(_reveal, 0, 1) * values.Count;
        var lastIndex = Math.Min(values.Count - 1, (int)Math.Floor(visible));
        var frac = Math.Clamp(visible - lastIndex, 0, 1);

        var geo = new StreamGeometry();
        Point last = default;
        using (var ctx = geo.Open())
        {
            for (var i = 0; i <= lastIndex; i++)
            {
                var x = pad + ((w - (2 * pad)) * i / (values.Count - 1));
                var y = h - pad - ((h - (2 * pad)) * ((values[i] - min) / range));
                var p = new Point(x, y);
                if (i == 0) ctx.BeginFigure(p, false);
                else ctx.LineTo(p);
                last = p;
            }

            if (lastIndex < values.Count - 1 && frac > 0)
            {
                var i1 = lastIndex + 1;
                var x0 = pad + ((w - (2 * pad)) * lastIndex / (values.Count - 1));
                var y0 = h - pad - ((h - (2 * pad)) * ((values[lastIndex] - min) / range));
                var x1 = pad + ((w - (2 * pad)) * i1 / (values.Count - 1));
                var y1 = h - pad - ((h - (2 * pad)) * ((values[i1] - min) / range));
                last = new Point(x0 + ((x1 - x0) * frac), y0 + ((y1 - y0) * frac));
                ctx.LineTo(last);
            }

            ctx.EndFigure(false);
        }

        if (lastIndex <= 0 && !(frac > 0))
            return;

        context.DrawGeometry(null, pen, geo);
        if (_reveal >= 1)
            context.DrawEllipse(brush, null, last, 2.2, 2.2);
    }
}
