using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Rivulet.Lab.Services;

/// <summary>Shared motion tokens and small fire-and-forget animations gated by the Appearance motion settings.</summary>
public static class MotionService
{
    // Shared motion timing tokens (ms).
    public const int StandardMs = 180;
    public const int PageEnterMs = 160;
    public const int GrowMs = 160;
    private const int FlashMs = 160;
    private const int FlashThrottleMs = 70;
    private const int ShakeMs = 200;
    private const int PulseMs = 320;
    public const int HeaderPulseMs = 140;
    public const int FlowPulseMs = 40;
    public const int SparklineFrameMs = 16;

    private static readonly Easing EaseOut = new CubicEaseOut();
    private static readonly ConditionalWeakTable<Control, FlashState> FlashStates = new();
    private static readonly ConditionalWeakTable<Control, TransformState> TransformStates = new();
    private static readonly ConditionalWeakTable<Control, DetachHook> DetachHooks = new();
    private static readonly Dictionary<(Animatable Target, AvaloniaProperty Property), ActiveAnimation> Active = [];
    private static readonly Lock Gate = new();

    static MotionService() => AppearanceService.Instance.Changed += OnAppearanceChanged;

    internal static bool Enabled => AppearanceService.Instance.AnimationsEnabled;

    private sealed class FlashState
    {
        public long LastTick;
    }

    private sealed class TransformState
    {
        public TranslateTransform? Translate;
        public ScaleTransform? Scale;
        public TransformGroup? Group;
    }

    private sealed class DetachHook;

    private sealed record ActiveAnimation(CancellationTokenSource Cancellation, Control? Owner, Action? Restore);

    /// <summary>Stops any running animations and restores the final visual state when motion is switched off.</summary>
    private static void OnAppearanceChanged()
    {
        if (AppearanceService.Instance.AnimationsEnabled) return;

        List<ActiveAnimation> running;
        lock (Gate)
        {
            if (Active.Count == 0) return;

            running = Active.Values.ToList();
            Active.Clear();
        }

        foreach (var animation in running)
        {
            try
            {
                animation.Cancellation.Cancel();
            }
            catch
            {
                // ignored
            }
        }

        Dispatcher.UIThread.Post(() =>
            {
                foreach (var animation in running)
                {
                    if (animation.Owner is Visual visual && TopLevel.GetTopLevel(visual) is null)
                        continue;

                    try
                    {
                        animation.Restore?.Invoke();
                    }
                    catch
                    {
                        // ignored
                    }
                }
            },
            DispatcherPriority.Render);
    }

    /// <summary>Restores the control to its resting opacity and motion offsets (used when motion is disabled).</summary>
    public static void Reset(Control control)
    {
        control.Opacity = 1;
        if (!TransformStates.TryGetValue(control, out var state)) return;

        if (state.Translate is not null)
        {
            state.Translate.X = 0;
            state.Translate.Y = 0;
        }

        if (state.Scale is null)
            return;

        state.Scale.ScaleX = 1;
        state.Scale.ScaleY = 1;
    }

    public static void PlayEnter(
        Control? control,
        double offsetY = 6,
        int durationMs = StandardMs,
        int delayMs = 0
    )
    {
        if (!Enabled || control is null)
            return;

        var delay = TimeSpan.FromMilliseconds(Math.Max(0, delayMs));
        RunThen(BuildFade(0, 1, durationMs, delay), control, Visual.OpacityProperty, control, () => control.Opacity = 1);

        if (offsetY == 0)
            return;

        var translate = GetTranslate(control);
        RunThen(BuildKeyframes(durationMs, delay, TranslateTransform.YProperty, offsetY, 0d), control, TranslateTransform.YProperty, control, () => translate.Y = 0);
    }

    public static void Flash(Control? control, double from = 0.4, int durationMs = FlashMs)
    {
        if (!Enabled || control is null)
            return;

        var state = FlashStates.GetOrCreateValue(control);
        var now = Environment.TickCount64;
        if (now - state.LastTick < FlashThrottleMs)
            return;

        state.LastTick = now;
        RunThen(BuildFade(from, 1, durationMs, TimeSpan.Zero), control, Visual.OpacityProperty, control, () => control.Opacity = 1);
    }

    public static void ShakeX(Control? control, double amplitude = 2, int durationMs = ShakeMs)
    {
        if (!Enabled || control is null)
            return;

        var translate = GetTranslate(control);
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
        RunThen(anim, control, TranslateTransform.XProperty, control, () => translate.X = 0);
    }

    public static void GrowX(Control? control, int durationMs = GrowMs, int delayMs = 0)
    {
        if (!Enabled || control is null)
            return;

        var scale = GetScale(control, new RelativePoint(0, 0.5, RelativeUnit.Relative));
        scale.ScaleX = 0;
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
        RunThen(anim, control, ScaleTransform.ScaleXProperty, control, () => scale.ScaleX = 1);
    }

    public static void PulseOnce(Control? control, int delayMs = 0, int durationMs = PulseMs)
    {
        if (!Enabled || control is null)
            return;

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
        RunThen(anim, control, Visual.OpacityProperty, control, () => control.Opacity = 1);
    }

    private static TranslateTransform GetTranslate(Control control)
    {
        var state = TransformStates.GetOrCreateValue(control);
        DropStaleState(control, state);
        if (state.Translate is not null)
            return state.Translate;

        var current = control.RenderTransform;
        switch (current)
        {
            case null:
            {
                var translate = new TranslateTransform();
                state.Translate = translate;
                control.RenderTransform = translate;
                return translate;
            }
            case TransformGroup existingGroup:
            {
                var translate = new TranslateTransform();
                existingGroup.Children.Add(translate);
                state.Group = existingGroup;
                state.Translate = translate;
                return translate;
            }
            default:
                return AddToNewGroup(control, state, current, new TranslateTransform());
        }
    }

    private static ScaleTransform GetScale(Control control, RelativePoint origin)
    {
        var state = TransformStates.GetOrCreateValue(control);
        DropStaleState(control, state);
        if (state.Scale is not null) return state.Scale;

        var current = control.RenderTransform;
        switch (current)
        {
            case null:
            {
                var scale = new ScaleTransform(1, 1);
                state.Scale = scale;
                control.RenderTransformOrigin = origin;
                control.RenderTransform = scale;
                return scale;
            }
            case TransformGroup existingGroup:
            {
                var scale = new ScaleTransform(1, 1);
                existingGroup.Children.Add(scale);
                state.Group = existingGroup;
                state.Scale = scale;
                return scale;
            }
            default:
            {
                var newScale = new ScaleTransform(1, 1);
                return AddToNewGroup(control, state, current, newScale);
            }
        }
    }

    private static T AddToNewGroup<T>(
        Visual control,
        TransformState state,
        ITransform existing,
        T added
    )
        where T : Transform
    {
        var group = new TransformGroup();
        group.Children.Add(existing as Transform ?? new MatrixTransform(existing.Value));
        group.Children.Add(added);
        state.Group = group;

        switch (added)
        {
            case TranslateTransform translate:
                state.Translate = translate;
            break;
            case ScaleTransform scale:
                state.Scale = scale;
            break;
        }

        control.RenderTransform = group;
        return added;
    }

    private static void DropStaleState(Visual control, TransformState state)
    {
        if (state.Group is not null)
        {
            if (ReferenceEquals(control.RenderTransform, state.Group)) return;

            state.Translate = null;
            state.Scale = null;
            state.Group = null;
            return;
        }

        if (state.Translate is not null && !ReferenceEquals(control.RenderTransform, state.Translate))
            state.Translate = null;
        if (state.Scale is not null && !ReferenceEquals(control.RenderTransform, state.Scale))
            state.Scale = null;
    }

    private static Animation BuildFade(
        double from,
        double to,
        int durationMs,
        TimeSpan delay
    ) => new()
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

    private static Animation BuildKeyframes(
        int durationMs,
        TimeSpan delay,
        AvaloniaProperty property,
        double from,
        double to
    ) => new()
    {
        Duration = TimeSpan.FromMilliseconds(durationMs),
        Delay = delay,
        Easing = EaseOut,
        FillMode = FillMode.Forward,
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(property, from) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(property, to) } }
        }
    };

    private static void EnsureDetachHook(Control control)
    {
        if (DetachHooks.TryGetValue(control, out _))
            return;

        DetachHooks.Add(control, new DetachHook());
        control.DetachedFromVisualTree += (_, _) => CancelForOwner(control);
    }

    /// <summary>Cancels animations whose target control left the visual tree and puts the control back at rest.</summary>
    private static void CancelForOwner(Control owner)
    {
        List<ActiveAnimation> cancelled = [];
        lock (Gate)
        {
            foreach (var key in Active.Where(kv => ReferenceEquals(kv.Value.Owner, owner)).Select(static kv => kv.Key).ToList())
            {
                cancelled.Add(Active[key]);
                Active.Remove(key);
            }
        }

        foreach (var animation in cancelled)
        {
            try
            {
                animation.Cancellation.Cancel();
                animation.Restore?.Invoke();
            }
            catch
            {
                // ignored
            }
        }
    }

    /// <summary>
    ///     Runs one animation per (target, property). Overlapping animations on the same property are skipped,
    ///     detached targets are canceled, and the final value is restored on the dispatcher rather than inside the
    ///     animation completion callback.
    /// </summary>
    private static void RunThen(
        Animation animation,
        Animatable target,
        AvaloniaProperty property,
        Control? owner,
        Action restore
    )
    {
        if (!Enabled)
            return;

        var key = (target, property);
        var cancellation = new CancellationTokenSource();
        lock (Gate)
        {
            if (Active.ContainsKey(key))
            {
                cancellation.Dispose();
                return;
            }

            Active[key] = new ActiveAnimation(cancellation, owner, restore);
        }

        if (owner is not null) EnsureDetachHook(owner);
        _ = ExecuteAsync();
        return;

        async Task ExecuteAsync()
        {
            var completed = false;
            try
            {
                await animation.RunAsync(target, cancellation.Token).ConfigureAwait(true);
                completed = true;
            }
            catch
            {
                // Motion is decorative; cancellation and animation failures are non-fatal.
            }
            finally
            {
                bool owned;
                lock (Gate)
                {
                    owned = Active.TryGetValue(key, out var entry) &&
                            ReferenceEquals(entry.Cancellation, cancellation) &&
                            Active.Remove(key);
                }

                if (owned && completed)
                {
                    Dispatcher.UIThread.Post(() =>
                        {
                            lock (Gate)
                            {
                                if (Active.ContainsKey(key))
                                    return;
                            }

                            if (owner is Visual visual && TopLevel.GetTopLevel(visual) is null)
                                return;

                            try
                            {
                                restore();
                            }
                            catch
                            {
                                // ignored
                            }
                        },
                        DispatcherPriority.Render);
                }

                cancellation.Dispose();
            }
        }
    }
}
