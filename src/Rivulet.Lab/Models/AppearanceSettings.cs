using System.Text.Json.Serialization;

namespace Rivulet.Lab.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemeMode { System, Light, Dark }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemePreset { RivuletDark, RivuletLight, HighContrast, Custom }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AccentChoice { Cyan, Indigo, Cobalt, Violet, Custom }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Density { Comfortable, Compact }

public sealed class AppearanceSettings
{
    public const string DefaultAccentHex = "#3949AB";
    public const string DarkIndigoAccentHex = "#4B5BD1";

    public ThemeMode Mode { get; set; } = ThemeMode.Dark;
    public ThemePreset Preset { get; set; } = ThemePreset.RivuletDark;
    public AccentChoice Accent { get; set; } = AccentChoice.Indigo;
    public string CustomAccentHex { get; set; } = DefaultAccentHex;
    public Density Density { get; set; } = Density.Comfortable;
    public bool ReduceMotion { get; set; }
    public bool ExtraMotions { get; set; } = true;
}
