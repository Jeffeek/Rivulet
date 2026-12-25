using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Controls;

/// <summary>Attached motion behaviors for views, gated by the Appearance motion settings.</summary>
public static class Motion
{
    public static readonly AttachedProperty<bool> EnterProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Enter", typeof(Motion));

    public static readonly AttachedProperty<int> EnterDelayProperty =
        AvaloniaProperty.RegisterAttached<Control, int>("EnterDelay", typeof(Motion));

    public static readonly AttachedProperty<bool> GrowXProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("GrowX", typeof(Motion));

    public static readonly AttachedProperty<bool> PopInProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("PopIn", typeof(Motion));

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
    }

    private static readonly ConditionalWeakTable<Control, State> States = new();

    public static bool GetEnter(Control c) => c.GetValue(EnterProperty);
    public static void SetEnter(Control c, bool value) => c.SetValue(EnterProperty, value);
    public static int GetEnterDelay(Control c) => c.GetValue(EnterDelayProperty);
    public static void SetEnterDelay(Control c, int value) => c.SetValue(EnterDelayProperty, value);
    public static bool GetGrowX(Control c) => c.GetValue(GrowXProperty);
    public static void SetGrowX(Control c, bool value) => c.SetValue(GrowXProperty, value);
    public static bool GetPopIn(Control c) => c.GetValue(PopInProperty);
    public static void SetPopIn(Control c, bool value) => c.SetValue(PopInProperty, value);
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
        PopInProperty.Changed.AddClassHandler<Control>(OnBehaviorChanged);
        PulseProperty.Changed.AddClassHandler<Control>(OnBehaviorChanged);
        FlashOnChangeProperty.Changed.AddClassHandler<Control>(OnBehaviorChanged);
        ShakeOnTextChangeProperty.Changed.AddClassHandler<Control>(OnBehaviorChanged);
    }

    private static void OnBehaviorChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.GetNewValue<bool>()) EnsureLoaded(control);
    }

    private static void EnsureLoaded(Control control)
    {
        var state = States.GetOrCreateValue(control);
        if (state.LoadedHooked)
        {
            if (control.IsLoaded) Apply(control, state);
            return;
        }
        state.LoadedHooked = true;
        if (control.IsLoaded) Apply(control, state);
        else control.Loaded += (_, _) => Apply(control, state);
    }

    private static void Apply(Control control, State state)
    {
        var delay = Math.Max(0, GetEnterDelay(control));
        if (GetEnter(control)) MotionService.PlayEnter(control, 6, MotionService.StandardMs, delay);
        if (GetGrowX(control)) MotionService.GrowX(control, 160, delay);
        if (GetPopIn(control)) MotionService.PopIn(control, 160, delay);
        if (GetPulse(control)) MotionService.PulseOnce(control, delay);

        if (state.TextHooked) return;
        if (!GetFlashOnChange(control) && !GetShakeOnTextChange(control)) return;
        state.TextHooked = true;
        control.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBlock.TextProperty) return;
            if (GetFlashOnChange(control)) MotionService.Flash(control, 0.45, 180);
            if (GetShakeOnTextChange(control)) MotionService.ShakeX(control, 2, 200);
        };
    }
}
