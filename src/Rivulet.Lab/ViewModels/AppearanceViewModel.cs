using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

/// <summary>Palette swatch brushes for a theme preview tile, derived from <see cref="AppearanceService"/>.</summary>
public sealed class ThemePreviewPalette
{
    public ThemePreviewPalette(
        ThemePreset preset,
        bool dark,
        AccentChoice accent,
        string? customHex
    )
    {
        var palette = AppearanceService.GetPalette(preset, dark);
        Canvas = Brush(palette.Canvas);
        Border = Brush(palette.BorderSubtle);
        Flow = Brush(palette.Secondary);
        Primary = Brush(AppearanceService.AccentColor(accent, dark, customHex));
    }

    public IBrush Canvas { get; }
    public IBrush Border { get; }
    public IBrush Flow { get; }
    public IBrush Primary { get; }

    private static IBrush Brush(Color color) => new ImmutableSolidColorBrush(color);
}

public sealed partial class AppearanceViewModel : ObservableObject, IDisposable
{
    private readonly AppearanceService _service = AppearanceService.Instance;
    private bool _syncing;

    [ObservableProperty]
    private string _mode = "Dark";
    [ObservableProperty]
    private string _preset = "RivuletDark";
    [ObservableProperty]
    private string _accent = "Indigo";
    [ObservableProperty]
    private string _customHex = "#3949AB";
    [ObservableProperty]
    private string _density = "Comfortable";
    [ObservableProperty]
    private bool _reduceMotion;
    [ObservableProperty]
    private bool _extraMotions = true;

    public bool IsModeSystem => Mode == "System";
    public bool IsModeLight => Mode == "Light";
    public bool IsModeDark => Mode == "Dark";
    public bool IsPresetDark => Preset == "RivuletDark";
    public bool IsPresetLight => Preset == "RivuletLight";
    public bool IsPresetContrast => Preset == "HighContrast";
    public bool IsAccentCyan => Accent == "Cyan";
    public bool IsAccentIndigo => Accent == "Indigo";
    public bool IsAccentCobalt => Accent == "Cobalt";
    public bool IsAccentViolet => Accent == "Violet";
    public bool IsAccentCustom => Accent == "Custom";
    public bool IsComfortable => Density == "Comfortable";
    public bool IsCompact => Density == "Compact";
    public bool MotionPreviewActive => ExtraMotions && !ReduceMotion;
    public bool MotionPreviewInactive => !MotionPreviewActive;

    public string MotionPreviewStatus => ReduceMotion
        ? "Disabled by Reduce motion"
        : ExtraMotions
            ? "Animations on"
            : "Extra motions off";

    public string MotionPreviewHint => MotionPreviewActive
        ? "Flow pulse, pulsing status dot, value flashes and transitions are active."
        : ReduceMotion
            ? "Reduce motion is on — all animations and transitions are disabled."
            : "Extra motions are off — flow pulse, pulsing dot, flashes and transitions are paused.";

    public ThemePreviewPalette PresetDark { get; private set; } = new(ThemePreset.RivuletDark, true, AccentChoice.Indigo, "#3949AB");
    public ThemePreviewPalette PresetLight { get; private set; } = new(ThemePreset.RivuletLight, false, AccentChoice.Indigo, "#3949AB");
    public ThemePreviewPalette PresetContrast { get; private set; } = new(ThemePreset.HighContrast, true, AccentChoice.Indigo, "#3949AB");

    public IBrush CyanSwatch => Swatch(AccentChoice.Cyan);
    public IBrush IndigoSwatch => Swatch(AccentChoice.Indigo);
    public IBrush CobaltSwatch => Swatch(AccentChoice.Cobalt);
    public IBrush VioletSwatch => Swatch(AccentChoice.Violet);

    public string CanvasHex => ColorHex("CanvasBrush");
    public string PrimaryHexValue => ColorHex("PrimaryBrush");
    public string SecondaryHexValue => ColorHex("SecondaryBrush");
    public string ThemeSummary => $"{PresetLabel} · {(_service.IsDark ? "Dark" : "Light")}";

    private string PresetLabel => Preset switch
    {
        "RivuletDark" => "Rivulet Dark",
        "RivuletLight" => "Rivulet Light",
        "HighContrast" => "High contrast",
        _ => "Custom palette"
    };

    internal AppearanceViewModel()
    {
        _service.Changed += Refresh;
        Refresh();
    }

    public void Dispose() => _service.Changed -= Refresh;

    private void Refresh()
    {
        _syncing = true;
        var s = _service.Settings;
        Mode = s.Mode.ToString();
        Preset = s.Preset.ToString();
        Accent = s.Accent.ToString();
        CustomHex = s.CustomAccentHex;
        Density = s.Density.ToString();
        ReduceMotion = s.ReduceMotion;
        ExtraMotions = s.ExtraMotions;
        PresetDark = CreatePreview(ThemePreset.RivuletDark, true);
        PresetLight = CreatePreview(ThemePreset.RivuletLight, false);
        PresetContrast = CreatePreview(ThemePreset.HighContrast, true);
        _syncing = false;
        NotifyAll();
    }

    private ThemePreviewPalette CreatePreview(ThemePreset preset, bool dark)
    {
        var s = _service.Settings;
        return new ThemePreviewPalette(preset, dark, s.Accent, s.CustomAccentHex);
    }

    private IBrush Swatch(AccentChoice choice) =>
        new ImmutableSolidColorBrush(AppearanceService.AccentColor(choice, _service.IsDark, _service.Settings.CustomAccentHex));

    private void NotifyAll()
    {
        OnPropertyChanged(nameof(IsModeSystem));
        OnPropertyChanged(nameof(IsModeLight));
        OnPropertyChanged(nameof(IsModeDark));
        OnPropertyChanged(nameof(IsPresetDark));
        OnPropertyChanged(nameof(IsPresetLight));
        OnPropertyChanged(nameof(IsPresetContrast));
        OnPropertyChanged(nameof(IsAccentCyan));
        OnPropertyChanged(nameof(IsAccentIndigo));
        OnPropertyChanged(nameof(IsAccentCobalt));
        OnPropertyChanged(nameof(IsAccentViolet));
        OnPropertyChanged(nameof(IsAccentCustom));
        OnPropertyChanged(nameof(IsComfortable));
        OnPropertyChanged(nameof(IsCompact));
        OnPropertyChanged(nameof(MotionPreviewActive));
        OnPropertyChanged(nameof(MotionPreviewInactive));
        OnPropertyChanged(nameof(MotionPreviewStatus));
        OnPropertyChanged(nameof(MotionPreviewHint));
        OnPropertyChanged(nameof(PresetDark));
        OnPropertyChanged(nameof(PresetLight));
        OnPropertyChanged(nameof(PresetContrast));
        OnPropertyChanged(nameof(CyanSwatch));
        OnPropertyChanged(nameof(IndigoSwatch));
        OnPropertyChanged(nameof(CobaltSwatch));
        OnPropertyChanged(nameof(VioletSwatch));
        OnPropertyChanged(nameof(CanvasHex));
        OnPropertyChanged(nameof(PrimaryHexValue));
        OnPropertyChanged(nameof(SecondaryHexValue));
        OnPropertyChanged(nameof(ThemeSummary));
    }

    private static string ColorHex(string key) =>
        Application.Current?.TryGetResource(key, null, out var value) == true && value is ISolidColorBrush b
            ? AppearanceService.ToHex(b.Color)
            : string.Empty;

    private static bool IsValidHex(string value) =>
        value is ['#', _, _, _, _, _, _] &&
        int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _);

    [RelayCommand]
    private void SetMode(string mode)
    {
        if (!Enum.TryParse<ThemeMode>(mode, out var next) || _service.Settings.Mode == next) return;

        _service.Update(s =>
        {
            s.Mode = next;
            s.Preset = next switch
            {
                ThemeMode.Light => ThemePreset.RivuletLight,
                ThemeMode.Dark => ThemePreset.RivuletDark,
                _ => ThemePreset.Custom
            };
        });
    }

    [RelayCommand]
    private void SetPreset(string preset)
    {
        if (!Enum.TryParse<ThemePreset>(preset, out var next) || next == ThemePreset.Custom) return;

        _service.Update(s =>
        {
            s.Preset = next;
            s.Accent = AccentChoice.Indigo;
            s.Mode = next == ThemePreset.RivuletLight ? ThemeMode.Light : ThemeMode.Dark;
        });
    }

    [RelayCommand]
    private void SetAccent(string accent)
    {
        if (!Enum.TryParse<AccentChoice>(accent, out var next))
            return;

        if (next == AccentChoice.Custom && !IsValidHex(_service.Settings.CustomAccentHex))
            next = AccentChoice.Indigo;

        _service.Update(s => s.Accent = next);
    }

    [RelayCommand]
    private void SetDensity(string density)
    {
        if (!Enum.TryParse<Density>(density, out var next))
            return;

        _service.Update(s => s.Density = next);
    }

    partial void OnReduceMotionChanged(bool value)
    {
        if (_syncing)
            return;

        _service.Update(s => s.ReduceMotion = value);
    }

    partial void OnExtraMotionsChanged(bool value)
    {
        if (_syncing)
            return;

        _service.Update(s => s.ExtraMotions = value);
    }

    partial void OnCustomHexChanged(string value)
    {
        if (_syncing || !IsValidHex(value))
            return;

        _service.Update(s =>
        {
            s.Accent = AccentChoice.Custom;
            s.CustomAccentHex = value.ToUpperInvariant();
        });
    }

    [RelayCommand]
    private void PreviewTheme(string mode)
    {
        var dark = mode == "Dark";
        _service.Update(s =>
        {
            s.Mode = dark ? ThemeMode.Dark : ThemeMode.Light;
            s.Preset = dark ? ThemePreset.RivuletDark : ThemePreset.RivuletLight;
        });
    }

    [RelayCommand]
    private void ResetToDefaults() =>
        _service.Update(static s =>
        {
            s.Mode = ThemeMode.Dark;
            s.Preset = ThemePreset.RivuletDark;
            s.Accent = AccentChoice.Indigo;
            s.CustomAccentHex = "#3949AB";
            s.Density = Models.Density.Comfortable;
            s.ReduceMotion = false;
            s.ExtraMotions = true;
        });
}
