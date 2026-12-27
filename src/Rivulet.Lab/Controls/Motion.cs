using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Controls;

/// <summary>Attached motion behaviors for views, gated by the Appearance motion settings.</summary>
public static class Motion
{
    public static readonly AttachedProperty<bool> EnterProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Enter", typeof(Motion));

    // ReSharper disable once MemberCanBePrivate.Global
    public static readonly AttachedProperty<int> EnterDelayProperty =
        AvaloniaProperty.RegisterAttached<Control, int>("EnterDelay", typeof(Motion));

    // ReSharper disable once MemberCanBePrivate.Global
    public static readonly AttachedProperty<bool> GrowXProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("GrowX", typeof(Motion));

    // ReSharper disable once MemberCanBePrivate.Global
    public static readonly AttachedProperty<bool> PulseProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Pulse", typeof(Motion));

    public static readonly AttachedProperty<bool> FlashOnChangeProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("FlashOnChange", typeof(Motion));

    public static readonly AttachedProperty<bool> ShakeOnTextChangeProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("ShakeOnTextChange", typeof(Motion));

    private sealed class State
    {
        public bool LoadedHooked;
        public bool TextHooked;
        public bool OneShotsApplied;
    }

    private static readonly ConditionalWeakTable<Control, State> States = new();

    public static bool GetEnter(Control c) => c.GetValue(EnterProperty);
    public static void SetEnter(Control c, bool value) => c.SetValue(EnterProperty, value);
    public static int GetEnterDelay(Control c) => c.GetValue(EnterDelayProperty);
    public static void SetEnterDelay(Control c, int value) => c.SetValue(EnterDelayProperty, value);
    public static bool GetGrowX(Control c) => c.GetValue(GrowXProperty);
    public static void SetGrowX(Control c, bool value) => c.SetValue(GrowXProperty, value);
    public static bool GetPulse(Control c) => c.GetValue(PulseProperty);
    public static void SetPulse(Control c, bool value) => c.SetValue(PulseProperty, value);
    public static bool GetFlashOnChange(Control c) => c.GetValue(FlashOnChangeProperty);
    public static void SetFlashOnChange(Control c, bool value) => c.SetValue(FlashOnChangeProperty, value);
    public static bool GetShakeOnTextChange(Control c) => c.GetValue(ShakeOnTextChangeProperty);
    public static void SetShakeOnTextChange(Control c, bool value) => c.SetValue(ShakeOnTextChangeProperty, value);

    static Motion()
    {
        EnterProperty.Changed.AddClassHandler<Control>(OnBehaviorChanged);
        GrowXProperty.Changed.AddClassHandler<Control>(OnBehaviorChanged);
        PulseProperty.Changed.AddClassHandler<Control>(OnBehaviorChanged);
        FlashOnChangeProperty.Changed.AddClassHandler<Control>(OnBehaviorChanged);
        ShakeOnTextChangeProperty.Changed.AddClassHandler<Control>(OnBehaviorChanged);
    }

    private static void OnBehaviorChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        var state = States.GetOrCreateValue(control);
        if (e.GetNewValue<bool>() && HasOneShot(control) && !state.OneShotsApplied)
        {
            if (control.IsLoaded)
                ApplyOneShots(control, state);
            else
                HookLoaded(control, state);
        }

        HookText(control, state);
    }

    private static bool HasOneShot(Control control) =>
        GetEnter(control) || GetGrowX(control) || GetPulse(control);

    private static void HookLoaded(Control control, State state)
    {
        if (state.LoadedHooked) return;

        state.LoadedHooked = true;
        control.Loaded += (_, _) =>
        {
            if (!state.OneShotsApplied && HasOneShot(control))
                ApplyOneShots(control, state);
        };
    }

    private static void ApplyOneShots(Control control, State state)
    {
        state.OneShotsApplied = true;
        var delay = Math.Max(0, GetEnterDelay(control));
        if (GetEnter(control))
            MotionService.PlayEnter(control, offsetY: 6, durationMs: MotionService.StandardMs, delayMs: delay);
        if (GetGrowX(control))
            MotionService.GrowX(control, MotionService.GrowMs, delay);
        if (GetPulse(control))
            MotionService.PulseOnce(control, delay);
    }

    private static void HookText(Control control, State state)
    {
        if (state.TextHooked)
            return;
        if (!GetFlashOnChange(control) && !GetShakeOnTextChange(control))
            return;

        state.TextHooked = true;
        control.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBlock.TextProperty)
                return;

            if (GetFlashOnChange(control))
                MotionService.Flash(control, 0.45, MotionService.StandardMs);
            if (GetShakeOnTextChange(control))
                // ReSharper disable RedundantArgumentDefaultValue
                MotionService.ShakeX(control, 2, MotionService.ShakeMs);
            // ReSharper restore RedundantArgumentDefaultValue
        };
    }
}
