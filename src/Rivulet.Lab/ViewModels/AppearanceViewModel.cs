using System.Globalization;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public partial class AppearanceViewModel : ObservableObject
{
    private readonly AppearanceService _service = AppearanceService.Instance;
    private bool _syncing;

    [ObservableProperty] private string _mode = "Dark";
    [ObservableProperty] private string _preset = "RivuletDark";
    [ObservableProperty] private string _accent = "Indigo";
    [ObservableProperty] private string _customHex = "#3949AB";
    [ObservableProperty] private string _density = "Comfortable";
    [ObservableProperty] private bool _reduceMotion;
    [ObservableProperty] private bool _extraMotions = true;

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
    public string ResourceDictionaryName => _service.IsDark ? "Themes/RivuletDark.axaml" : "Themes/RivuletLight.axaml";
    public string CanvasHex => ColorHex("CanvasBrush");
    public string AccentHexValue => ColorHex("PrimaryBrush");
    public string FlowHex => ColorHex("SecondaryBrush");

    public AppearanceViewModel()
    {
        _service.Changed += Refresh;
        Refresh();
    }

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
        _syncing = false;
        NotifyAll();
    }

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
        OnPropertyChanged(nameof(ResourceDictionaryName));
        OnPropertyChanged(nameof(CanvasHex));
        OnPropertyChanged(nameof(AccentHexValue));
        OnPropertyChanged(nameof(FlowHex));
    }

    private string ColorHex(string key) =>
        Application.Current?.TryGetResource(key, null, out var value) == true && value is Avalonia.Media.ISolidColorBrush b
            ? AppearanceService.ToHex(b.Color)
            : "";

    [RelayCommand]
    private void SetMode(string mode)
    {
        _service.Update(s =>
        {
            s.Mode = Enum.Parse<ThemeMode>(mode);
            s.Preset = ThemePreset.Custom;
        });
        Refresh();
    }

    [RelayCommand]
    private void SetPreset(string preset)
    {
        _service.Update(s =>
        {
            s.Preset = Enum.Parse<ThemePreset>(preset);
            s.Accent = AccentChoice.Indigo;
            s.Mode = preset switch
            {
                "RivuletLight" => ThemeMode.Light,
                _ => ThemeMode.Dark
            };
        });
        Refresh();
    }

    [RelayCommand]
    private void SetAccent(string accent)
    {
        _service.Update(s =>
        {
            s.Accent = Enum.Parse<AccentChoice>(accent);
            s.Preset = ThemePreset.Custom;
        });
        Refresh();
    }

    [RelayCommand]
    private void SetDensity(string density)
    {
        _service.Update(s => s.Density = Enum.Parse<Models.Density>(density));
        Refresh();
    }

    partial void OnReduceMotionChanged(bool value)
    {
        if (_syncing) return;
        _service.Update(s => s.ReduceMotion = value);
    }

    partial void OnExtraMotionsChanged(bool value)
    {
        if (_syncing) return;
        _service.Update(s => s.ExtraMotions = value);
    }

    partial void OnCustomHexChanged(string value)
    {
        if (_syncing) return;
        if (value.Length == 7 && value[0] == '#' && int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            _service.Update(s =>
            {
                s.Accent = AccentChoice.Custom;
                s.CustomAccentHex = value.ToUpperInvariant();
                s.Preset = ThemePreset.Custom;
            });
            Refresh();
        }
    }

    [RelayCommand]
    private void PreviewTheme(string mode)
    {
        _service.Update(s =>
        {
            s.Mode = mode == "Dark" ? ThemeMode.Dark : ThemeMode.Light;
            s.Preset = mode == "Dark" ? ThemePreset.RivuletDark : ThemePreset.RivuletLight;
        });
        Refresh();
    }

    [RelayCommand]
    private void ResetToDefaults()
    {
        _service.Update(s =>
        {
            s.Mode = ThemeMode.Dark;
            s.Preset = ThemePreset.RivuletDark;
            s.Accent = AccentChoice.Indigo;
            s.CustomAccentHex = "#3949AB";
            s.Density = Models.Density.Comfortable;
            s.ReduceMotion = false;
            s.ExtraMotions = true;
        });
        Refresh();
    }
}
