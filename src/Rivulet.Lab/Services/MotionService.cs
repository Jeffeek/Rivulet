using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Rivulet.Lab.Services;

/// <summary>Shared motion tokens and small fire-and-forget animations gated by the Appearance motion settings.</summary>
public static class MotionService
{
    // Tokens: micro 120 ms, standard 180 ms, emphasis 280 ms.
    public const int MicroMs = 120;
    public const int StandardMs = 180;
    public const int EmphasisMs = 280;

    private static readonly Easing EaseOut = new CubicEaseOut();
    private static readonly ConditionalWeakTable<Control, FlashState> FlashStates = new();

    public static bool Enabled => AppearanceService.Instance.AnimationsEnabled;

    private sealed class FlashState
    {
        public long LastTick;
    }

    public static void PlayEnter(Control control, double offsetY = 6, int durationMs = StandardMs, int delayMs = 0)
    {
        if (!Enabled || control is null) return;
        var delay = TimeSpan.FromMilliseconds(Math.Max(0, delayMs));
        Run(BuildFade(0, 1, durationMs, delay), control);

        if (offsetY == 0) return;
        if (control.RenderTransform is not TranslateTransform tt)
        {
            tt = new TranslateTransform();
            control.RenderTransform = tt;
        }
        Run(BuildKeyframes(durationMs, delay, (TranslateTransform.YProperty, offsetY), (TranslateTransform.YProperty, 0d)), tt);
    }

    public static void PlayEnterWithDelay(Control control, int delayMs, double offsetY = 6, int durationMs = StandardMs) =>
        PlayEnter(control, offsetY, durationMs, delayMs);

    public static void Flash(Control control, double from = 0.4, int durationMs = 160)
    {
        if (!Enabled || control is null) return;
        var state = FlashStates.GetOrCreateValue(control);
        var now = Environment.TickCount64;
        if (now - state.LastTick < 70) return;
        state.LastTick = now;
        Run(BuildFade(from, 1, durationMs, TimeSpan.Zero), control);
    }

    public static void ShakeX(Control control, double amplitude = 2, int durationMs = 200)
    {
        if (!Enabled || control is null) return;
        if (control.RenderTransform is not TranslateTransform tt)
        {
            tt = new TranslateTransform();
            control.RenderTransform = tt;
        }
        var anim = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(durationMs),
            Easing = EaseOut,
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(TranslateTransform.XProperty, 0d) } },
                new KeyFrame { Cue = new Cue(0.25), Setters = { new Setter(TranslateTransform.XProperty, -amplitude) } },
                new KeyFrame { Cue = new Cue(0.55), Setters = { new Setter(TranslateTransform.XProperty, amplitude) } },
                new KeyFrame { Cue = new Cue(0.8), Setters = { new Setter(TranslateTransform.XProperty, -amplitude / 2) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(TranslateTransform.XProperty, 0d) } }
            }
        };
        RunThen(anim, tt, () => tt.X = 0);
    }

    public static void GrowX(Control control, int durationMs = 160, int delayMs = 0)
    {
        if (!Enabled || control is null) return;
        control.RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative);
        var scale = new ScaleTransform(0, 1);
        control.RenderTransform = scale;
        var anim = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(durationMs),
            Delay = TimeSpan.FromMilliseconds(Math.Max(0, delayMs)),
            Easing = EaseOut,
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1d) } }
            }
        };
        RunThen(anim, scale, () => scale.ScaleX = 1);
    }

    public static void PopIn(Control control, int durationMs = 160, int delayMs = 0)
    {
        if (!Enabled || control is null) return;
        control.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        var scale = new ScaleTransform(0.4, 0.4);
        control.RenderTransform = scale;
        var anim = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(durationMs),
            Delay = TimeSpan.FromMilliseconds(Math.Max(0, delayMs)),
            Easing = new QuadraticEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters =
                    {
                        new Setter(ScaleTransform.ScaleXProperty, 0.4),
                        new Setter(ScaleTransform.ScaleYProperty, 0.4)
                    }
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters =
                    {
                        new Setter(ScaleTransform.ScaleXProperty, 1d),
                        new Setter(ScaleTransform.ScaleYProperty, 1d)
                    }
                }
            }
        };
        RunThen(anim, scale, () =>
        {
            scale.ScaleX = 1;
            scale.ScaleY = 1;
        });
    }

    public static void PulseOnce(Control control, int delayMs = 0, int durationMs = 320)
    {
        if (!Enabled || control is null) return;
        var anim = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(durationMs),
            Delay = TimeSpan.FromMilliseconds(Math.Max(0, delayMs)),
            Easing = EaseOut,
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0.45) } },
                new KeyFrame { Cue = new Cue(0.5), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d) } }
            }
        };
        RunThen(anim, control, () => control.Opacity = 1);
    }

    private static Animation BuildFade(double from, double to, int durationMs, TimeSpan delay) =>
        new()
        {
            Duration = TimeSpan.FromMilliseconds(durationMs),
            Delay = delay,
            Easing = EaseOut,
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, from) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, to) } }
            }
        };

    private static Animation BuildKeyframes(int durationMs, TimeSpan delay, params (AvaloniaProperty Property, double Value)[] frames)
    {
        var anim = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(durationMs),
            Delay = delay,
            Easing = EaseOut,
            FillMode = FillMode.Forward
        };
        for (var i = 0; i < frames.Length; i++)
        {
            var cue = frames.Length == 1 ? 1d : i / (double)(frames.Length - 1);
            anim.Children.Add(new KeyFrame { Cue = new Cue(cue), Setters = { new Setter(frames[i].Property, frames[i].Value) } });
        }
        return anim;
    }

    private static void Run(Animation animation, Animatable target)
    {
        RunThen(animation, target, null);
    }

    private static async void RunThen(Animation animation, Animatable target, Action? after)
    {
        try
        {
            await animation.RunAsync(target).ConfigureAwait(true);
        }
        catch
        {
            // Motion is decorative; never surface animation failures.
        }
        try { after?.Invoke(); } catch { }
    }
}
