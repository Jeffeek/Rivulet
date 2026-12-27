using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Rivulet.Lab.Models;

namespace Rivulet.Lab.Services;

/// <summary>Applies semantic theme brushes and persists appearance settings on this device.</summary>
public sealed class AppearanceService
{
    public static AppearanceService Instance { get; } = new();

    /// <summary>Preferences file; tests redirect it so they never touch the user's real settings.</summary>
    internal static string SettingsPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "RivuletLab",
        "appearance.json"
    );

    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };
    private IPlatformSettings? _platformSettings;

    public AppearanceSettings Settings { get; private set; } = new();
    public bool IsDark { get; private set; } = true;
    public bool AnimationsEnabled => Settings is { ExtraMotions: true, ReduceMotion: false };
    public event Action? Changed;

    public void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                Settings = JsonSerializer.Deserialize<AppearanceSettings>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch
        {
            Settings = new();
        }

        if (string.IsNullOrWhiteSpace(Settings.CustomAccentHex) || !Color.TryParse(Settings.CustomAccentHex, out _))
            Settings.CustomAccentHex = AppearanceSettings.DefaultAccentHex;
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Settings, _json));
        }
        catch
        {
            // Persisting appearance is best-effort; never break the app over preferences.
        }
    }

    public void Update(Action<AppearanceSettings> mutate)
    {
        mutate(Settings);
        Save();
        Apply();
        Changed?.Invoke();
    }

    public void ResetToDefaults()
    {
        Settings = new AppearanceSettings();
        Save();
        Apply();
        Changed?.Invoke();
    }

    /// <summary>Hooks the window/platform color settings so <see cref="ThemeMode.System"/> follows the OS live.</summary>
    public void Attach(IPlatformSettings? platformSettings)
    {
        if (ReferenceEquals(_platformSettings, platformSettings)) return;

        if (_platformSettings is not null) _platformSettings.ColorValuesChanged -= OnColorValuesChanged;
        _platformSettings = platformSettings;
        if (_platformSettings is null) return;

        _platformSettings.ColorValuesChanged += OnColorValuesChanged;
        if (Settings.Mode != ThemeMode.System) return;

        Apply();
        Changed?.Invoke();
    }

    private void OnColorValuesChanged(object? sender, PlatformColorValues e)
    {
        if (Settings.Mode != ThemeMode.System)
            return;

        if (Dispatcher.UIThread.CheckAccess())
            Reapply();
        else
            Dispatcher.UIThread.Post(Reapply);
        return;

        void Reapply()
        {
            Apply();
            Changed?.Invoke();
        }
    }

    internal void Apply()
    {
        var app = Application.Current;
        var dark = Settings.Mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => ResolveSystemDark(_platformSettings ?? app?.PlatformSettings)
        };
        IsDark = dark;

        if (app is null) return;

        app.RequestedThemeVariant = Settings.Mode switch
        {
            ThemeMode.Dark => ThemeVariant.Dark,
            ThemeMode.Light => ThemeVariant.Light,
            _ => ThemeVariant.Default
        };

        var p = GetPalette(Settings.Preset, dark);
        var primary = ResolveAccent(p, dark, out var hover, out var tint);
        var res = app.Resources;

        Set("CanvasBrush", p.Canvas);
        Set("SidebarBrush", p.Sidebar);
        Set("SurfaceBrush", p.Surface);
        Set("SurfaceVariantBrush", p.SurfaceVariant);
        Set("BorderSubtleBrush", p.BorderSubtle);
        Set("BorderStrongBrush", p.BorderStrong);
        Set("TextPrimaryBrush", p.TextPrimary);
        Set("TextSecondaryBrush", p.TextSecondary);
        Set("SecondaryBrush", p.Secondary);
        Set("SecondaryTintBrush", p.SecondaryTint);
        Set("SuccessBrush", p.Success);
        Set("SuccessTintBrush", p.SuccessTint);
        Set("WarningBrush", p.Warning);
        Set("WarningTintBrush", p.WarningTint);
        Set("ErrorBrush", p.Error);
        Set("ErrorTintBrush", p.ErrorTint);
        Set("NeutralBrush", p.Neutral);
        Set("NeutralTintBrush", p.NeutralTint);
        Set("PrimaryBrush", primary);
        Set("PrimaryHoverBrush", hover);
        Set("PrimaryTintBrush", tint);
        Set("OnPrimaryBrush", ContrastText(primary));
        Set("OverlayBrush", dark ? Color.FromArgb(180, 0, 0, 0) : Color.FromArgb(160, 0, 0, 0));

        res["SystemAccentColor"] = primary;
        res["SystemAccentColorDark1"] = Darken(primary, 0.15);
        res["SystemAccentColorDark2"] = Darken(primary, 0.3);
        res["SystemAccentColorDark3"] = Darken(primary, 0.45);
        res["SystemAccentColorLight1"] = Lighten(primary, 0.15);
        res["SystemAccentColorLight2"] = Lighten(primary, 0.3);
        res["SystemAccentColorLight3"] = Lighten(primary, 0.45);
        return;

        void Set(string key, Color c) => res[key] = new SolidColorBrush(c);
    }

    internal static Palette GetPalette(ThemePreset preset, bool dark) =>
        preset == ThemePreset.HighContrast ? HighContrast : dark ? Dark : Light;

    internal static Color AccentColor(AccentChoice accent, bool dark, string? customHex = null)
    {
        var hex = accent switch
        {
            AccentChoice.Cyan => "#0FA4CA",
            AccentChoice.Cobalt => "#2563EB",
            AccentChoice.Violet => "#6D5BD0",
            AccentChoice.Custom => customHex,
            _ => dark ? AppearanceSettings.DarkIndigoAccentHex : AppearanceSettings.DefaultAccentHex
        };

        return Color.TryParse(hex, out var color) ? color : Color.Parse(dark ? AppearanceSettings.DarkIndigoAccentHex : AppearanceSettings.DefaultAccentHex);
    }

    private Color ResolveAccent(
        Palette palette,
        bool dark,
        out Color hover,
        out Color tint
    )
    {
        var primary = AccentColor(Settings.Accent, dark, Settings.CustomAccentHex);
        hover = dark ? Lighten(primary, 0.12) : Darken(primary, 0.12);
        tint = Blend(palette.Surface, primary, 0.22);
        return primary;
    }

    private static bool ResolveSystemDark(IPlatformSettings? platform)
    {
        if (platform is null)
            return true;

        try
        {
            return platform.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark;
        }
        catch
        {
            return true;
        }
    }

    private static Color ContrastText(Color c)
    {
        var l = ((0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B)) / 255.0;
        return l > 0.62 ? Color.Parse("#0A0F16") : Colors.White;
    }

    private static Color Lighten(Color c, double amount) => Blend(c, Colors.White, amount);
    private static Color Darken(Color c, double amount) => Blend(c, Colors.Black, amount);

    private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Clamp(a.R + ((b.R - a.R) * t), 0, 255),
        (byte)Math.Clamp(a.G + ((b.G - a.G) * t), 0, 255),
        (byte)Math.Clamp(a.B + ((b.B - a.B) * t), 0, 255));

    internal static string ToHex(Color c) => string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);

    internal readonly record struct Palette(
        Color Canvas,
        Color Sidebar,
        Color Surface,
        Color SurfaceVariant,
        Color BorderSubtle,
        Color BorderStrong,
        Color TextPrimary,
        Color TextSecondary,
        Color Secondary,
        Color SecondaryTint,
        Color Success,
        Color SuccessTint,
        Color Warning,
        Color WarningTint,
        Color Error,
        Color ErrorTint,
        Color Neutral,
        Color NeutralTint
    );

    private static readonly Palette Dark = new(
        Color.Parse("#0A0F16"),
        Color.Parse("#080C12"),
        Color.Parse("#111822"),
        Color.Parse("#16202D"),
        Color.Parse("#253244"),
        Color.Parse("#34455C"),
        Color.Parse("#E8EEF7"),
        Color.Parse("#93A2B8"),
        Color.Parse("#3FC7E8"),
        Color.Parse("#122B38"),
        Color.Parse("#45D39A"),
        Color.Parse("#112B25"),
        Color.Parse("#F0B35C"),
        Color.Parse("#2E2414"),
        Color.Parse("#FF7A8A"),
        Color.Parse("#321820"),
        Color.Parse("#7D8DA3"),
        Color.Parse("#1A2330")
    );

    private static readonly Palette Light = new(
        Color.Parse("#F4F7FB"),
        Color.Parse("#EBF0F7"),
        Color.Parse("#FFFFFF"),
        Color.Parse("#EDF2F8"),
        Color.Parse("#D8E1EC"),
        Color.Parse("#B9C6D8"),
        Color.Parse("#162033"),
        Color.Parse("#58677D"),
        Color.Parse("#066D87"),
        Color.Parse("#E3F4F8"),
        Color.Parse("#0E6B4B"),
        Color.Parse("#E5F5EE"),
        Color.Parse("#8F5400"),
        Color.Parse("#FDF2E0"),
        Color.Parse("#C0354D"),
        Color.Parse("#FCEBEF"),
        Color.Parse("#8492A6"),
        Color.Parse("#EDF1F7")
    );

    private static readonly Palette HighContrast = new(
        Color.Parse("#000000"),
        Color.Parse("#000000"),
        Color.Parse("#0C0C0C"),
        Color.Parse("#171717"),
        Color.Parse("#5C5C5C"),
        Color.Parse("#E2E2E2"),
        Color.Parse("#FFFFFF"),
        Color.Parse("#D8D8D8"),
        Color.Parse("#55E3FF"),
        Color.Parse("#0B3A44"),
        Color.Parse("#52E6A8"),
        Color.Parse("#0B2E22"),
        Color.Parse("#FFC24F"),
        Color.Parse("#3A2A09"),
        Color.Parse("#FF8A96"),
        Color.Parse("#3D151B"),
        Color.Parse("#B4B4B4"),
        Color.Parse("#202020")
    );
}
