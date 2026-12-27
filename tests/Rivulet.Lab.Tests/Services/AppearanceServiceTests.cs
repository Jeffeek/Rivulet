using System.Reflection;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;

namespace Rivulet.Lab.Tests.Services;

public sealed class AppearanceServiceTests
{
    private static AppearanceService Service => AppearanceService.Instance;

    private static Color Resource(string key) => ((SolidColorBrush)Application.Current!.Resources[key]!).Color;

    private static Color Accent(string key) => (Color)Application.Current!.Resources[key]!;

    private static void WriteSettings(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AppearanceService.SettingsPath)!);
        File.WriteAllText(AppearanceService.SettingsPath, json);
    }

    [Fact]
    public Task Update_ThenLoad_RoundTripsEverySetting() => Ui.Run(static () =>
    {
        Service.Update(static s =>
        {
            s.Mode = ThemeMode.Light;
            s.Preset = ThemePreset.HighContrast;
            s.Accent = AccentChoice.Custom;
            s.CustomAccentHex = "#112233";
            s.Density = Density.Compact;
            s.ReduceMotion = true;
            s.ExtraMotions = false;
        });
        var saved = Service.Settings;

        Service.Load();

        File.ReadAllText(AppearanceService.SettingsPath).ShouldContain("\"Light\"");
        Service.Settings.ShouldNotBeSameAs(saved);
        Service.Settings.Mode.ShouldBe(ThemeMode.Light);
        Service.Settings.Preset.ShouldBe(ThemePreset.HighContrast);
        Service.Settings.Accent.ShouldBe(AccentChoice.Custom);
        Service.Settings.CustomAccentHex.ShouldBe("#112233");
        Service.Settings.Density.ShouldBe(Density.Compact);
        Service.Settings.ReduceMotion.ShouldBeTrue();
        Service.Settings.ExtraMotions.ShouldBeFalse();
    });

    [Fact]
    public Task Load_MissingFile_KeepsCurrentSettings() => Ui.Run(static () =>
    {
        Service.Update(static s => s.Density = Density.Compact);
        File.Delete(AppearanceService.SettingsPath);

        Service.Load();

        Service.Settings.Density.ShouldBe(Density.Compact);
    });

    [
        Theory,
        InlineData("{ not json"),
        InlineData("null"),
        InlineData("""{"Mode":"Sepia","Density":"Compact"}""")
    ]
    public Task Load_UnusableFile_FallsBackToDefaults(string json) => Ui.Run(() =>
    {
        Service.Update(static s => s.Mode = ThemeMode.Light);
        WriteSettings(json);

        Service.Load();

        Service.Settings.Mode.ShouldBe(ThemeMode.Dark);
        Service.Settings.Density.ShouldBe(Density.Comfortable);
        Service.Settings.CustomAccentHex.ShouldBe(AppearanceSettings.DefaultAccentHex);
    });

    [
        Theory,
        InlineData("null", AppearanceSettings.DefaultAccentHex),
        InlineData("\"\"", AppearanceSettings.DefaultAccentHex),
        InlineData("\"   \"", AppearanceSettings.DefaultAccentHex),
        InlineData("\"nonsense\"", AppearanceSettings.DefaultAccentHex),
        InlineData("\"#ABCDEF\"", "#ABCDEF")
    ]
    public Task Load_CustomAccent_ReplacesOnlyInvalidValues(string jsonValue, string expected) => Ui.Run(() =>
    {
        WriteSettings($$"""{"Density":"Compact","CustomAccentHex":{{jsonValue}}}""");

        Service.Load();

        Service.Settings.CustomAccentHex.ShouldBe(expected);
        Service.Settings.Density.ShouldBe(Density.Compact);
    });

    [Fact]
    public Task Update_UnwritablePath_StillAppliesAndNotifies() => Ui.Run(static () =>
    {
        var original = AppearanceService.SettingsPath;
        var blocker = Path.Combine(Path.GetTempPath(), $"RivuletLabTests-blocker-{Guid.NewGuid():N}");
        File.WriteAllText(blocker, "a file where a directory is needed");
        var changes = 0;
        Service.Changed += OnChanged;
        try
        {
            AppearanceService.SettingsPath = Path.Combine(blocker, "appearance.json");

            Service.Update(static s => s.Mode = ThemeMode.Light);

            changes.ShouldBe(1);
            Service.IsDark.ShouldBeFalse();
            File.Exists(AppearanceService.SettingsPath).ShouldBeFalse();
        }
        finally
        {
            Service.Changed -= OnChanged;
            AppearanceService.SettingsPath = original;
            File.Delete(blocker);
        }

        return;

        void OnChanged() => changes++;
    });

    [Fact]
    public Task ResetToDefaults_RestoresPersistsAndNotifies() => Ui.Run(static () =>
    {
        Service.Update(static s =>
        {
            s.Mode = ThemeMode.Light;
            s.Density = Density.Compact;
        });
        var changes = 0;
        Service.Changed += OnChanged;
        try
        {
            Service.ResetToDefaults();
        }
        finally
        {
            Service.Changed -= OnChanged;
        }

        changes.ShouldBe(1);
        Service.Load();
        Service.Settings.Mode.ShouldBe(ThemeMode.Dark);
        Service.Settings.Density.ShouldBe(Density.Comfortable);
        Resource("CanvasBrush").ShouldBe(Color.Parse("#0A0F16"));
        return;

        void OnChanged() => changes++;
    });

    [
        Theory,
        InlineData(true, false, true),
        InlineData(true, true, false),
        InlineData(false, false, false),
        InlineData(false, true, false)
    ]
    public Task AnimationsEnabled_RequiresExtraMotionsWithoutReduceMotion(bool extra, bool reduce, bool expected) => Ui.Run(() =>
    {
        Service.Update(s =>
        {
            s.ExtraMotions = extra;
            s.ReduceMotion = reduce;
        });

        Service.AnimationsEnabled.ShouldBe(expected);
    });

    [
        Theory,
        InlineData(ThemeMode.Dark,
            ThemePreset.RivuletDark,
            true,
            "#0A0F16",
            "#E8EEF7",
            180),
        InlineData(ThemeMode.Light,
            ThemePreset.RivuletLight,
            false,
            "#F4F7FB",
            "#162033",
            160),
        InlineData(ThemeMode.Dark,
            ThemePreset.HighContrast,
            true,
            "#000000",
            "#FFFFFF",
            180),
        InlineData(ThemeMode.Light,
            ThemePreset.HighContrast,
            false,
            "#000000",
            "#FFFFFF",
            160)]
    public Task Update_AppliesThemeVariantAndPalette(
        ThemeMode mode,
        ThemePreset preset,
        bool dark,
        string canvas,
        string text,
        int overlayAlpha
    ) => Ui.Run(() =>
    {
        Service.Update(s =>
        {
            s.Mode = mode;
            s.Preset = preset;
        });

        Service.IsDark.ShouldBe(dark);
        Application.Current!.RequestedThemeVariant.ShouldBe(mode == ThemeMode.Dark ? ThemeVariant.Dark : ThemeVariant.Light);
        Resource("CanvasBrush").ShouldBe(Color.Parse(canvas));
        Resource("TextPrimaryBrush").ShouldBe(Color.Parse(text));
        Resource("OverlayBrush").A.ShouldBe((byte)overlayAlpha);
    });

    [
        Theory,
        InlineData(AccentChoice.Cyan, true, null, "#0FA4CA"),
        InlineData(AccentChoice.Cobalt, false, null, "#2563EB"),
        InlineData(AccentChoice.Violet, true, null, "#6D5BD0"),
        InlineData(AccentChoice.Indigo, true, "#123456", AppearanceSettings.DarkIndigoAccentHex),
        InlineData(AccentChoice.Indigo, false, "#123456", AppearanceSettings.DefaultAccentHex),
        InlineData(AccentChoice.Custom, true, "#123456", "#123456"),
        InlineData(AccentChoice.Custom, true, "bogus", AppearanceSettings.DarkIndigoAccentHex),
        InlineData(AccentChoice.Custom, false, null, AppearanceSettings.DefaultAccentHex)
    ]
    public Task AccentColor_ResolvesChoice(
        AccentChoice accent,
        bool dark,
        string? custom,
        string expected
    ) => Ui.Run(() =>
        AppearanceService.ToHex(AppearanceService.AccentColor(accent, dark, custom)).ShouldBe(expected));

    [
        Theory,
        InlineData(ThemeMode.Dark, "#FF1E1E", "#45121A"),
        InlineData(ThemeMode.Light, "#E00000", "#FFC6C6")
    ]
    public Task Update_CustomAccent_DerivesHoverTintAndSystemShades(ThemeMode mode, string hover, string tint) => Ui.Run(() =>
    {
        Service.Update(s =>
        {
            s.Mode = mode;
            s.Preset = mode == ThemeMode.Dark ? ThemePreset.RivuletDark : ThemePreset.RivuletLight;
            s.Accent = AccentChoice.Custom;
            s.CustomAccentHex = "#FF0000";
        });

        Resource("PrimaryBrush").ShouldBe(Colors.Red);
        Resource("PrimaryHoverBrush").ShouldBe(Color.Parse(hover));
        Resource("PrimaryTintBrush").ShouldBe(Color.Parse(tint));
        Accent("SystemAccentColor").ShouldBe(Colors.Red);
        Accent("SystemAccentColorDark1").ShouldBe(Color.Parse("#D80000"));
        Accent("SystemAccentColorLight1").ShouldBe(Color.Parse("#FF2626"));
        Accent("SystemAccentColorDark3").R.ShouldBeLessThan(Accent("SystemAccentColorDark2").R);
        Accent("SystemAccentColorLight3").G.ShouldBeGreaterThan(Accent("SystemAccentColorLight2").G);
    });

    [
        Theory,
        InlineData("#FFFFFF", "#0A0F16"),
        InlineData("#FFFF00", "#0A0F16"),
        InlineData("#000000", "#FFFFFF"),
        InlineData("#0000FF", "#FFFFFF")
    ]
    public Task Update_PicksReadableTextOnPrimary(string accent, string expected) => Ui.Run(() =>
    {
        Service.Update(s =>
        {
            s.Accent = AccentChoice.Custom;
            s.CustomAccentHex = accent;
        });

        Resource("OnPrimaryBrush").ShouldBe(Color.Parse(expected));
    });

    [Fact]
    public Task Attach_SystemMode_FollowsPlatformUntilDetached() => Ui.Run(static async () =>
    {
        Service.Update(static s => s.Mode = ThemeMode.System);
        var platform = FakePlatform.Create(PlatformThemeVariant.Light);
        var next = FakePlatform.Create(PlatformThemeVariant.Dark);
        var changes = 0;
        Service.Changed += OnChanged;
        try
        {
            Service.Attach(platform.Settings);
            Service.Attach(platform.Settings);

            changes.ShouldBe(1);
            platform.Subscribers.ShouldBe(1);
            Service.IsDark.ShouldBeFalse();
            Resource("CanvasBrush").ShouldBe(Color.Parse("#F4F7FB"));
            Application.Current!.RequestedThemeVariant.ShouldBe(ThemeVariant.Default);

            platform.Change(PlatformThemeVariant.Dark);

            changes.ShouldBe(2);
            Service.IsDark.ShouldBeTrue();
            Resource("CanvasBrush").ShouldBe(Color.Parse("#0A0F16"));

            // A notification from a background thread is marshalled to the UI thread.
            await Task.Run(() => platform.Change(PlatformThemeVariant.Light), TestContext.Current.CancellationToken);
            await Ui.WaitUntil(static () => !Service.IsDark);
            changes.ShouldBe(3);

            Service.Attach(next.Settings);

            changes.ShouldBe(4);
            platform.Subscribers.ShouldBe(0);
            next.Subscribers.ShouldBe(1);
            Service.IsDark.ShouldBeTrue();

            Service.Attach(null);

            next.Subscribers.ShouldBe(0);
            changes.ShouldBe(4);
        }
        finally
        {
            Service.Changed -= OnChanged;
            Service.Attach(null);
        }

        return;

        void OnChanged() => changes++;
    });

    [Fact]
    public Task Attach_ExplicitMode_IgnoresPlatformColors() => Ui.Run(static () =>
    {
        var platform = FakePlatform.Create(PlatformThemeVariant.Light);
        var changes = 0;
        Service.Changed += OnChanged;
        try
        {
            Service.Attach(platform.Settings);
            platform.Change(PlatformThemeVariant.Light);

            changes.ShouldBe(0);
            Service.IsDark.ShouldBeTrue();
        }
        finally
        {
            Service.Changed -= OnChanged;
            Service.Attach(null);
        }

        return;

        void OnChanged() => changes++;
    });

    [Fact]
    public Task Attach_SystemModeWithFailingPlatform_FallsBackToDark() => Ui.Run(static () =>
    {
        Service.Update(static s => s.Mode = ThemeMode.System);
        var failing = FakePlatform.Create(PlatformThemeVariant.Light);
        failing.Fails = true;
        try
        {
            Service.Attach(FakePlatform.Create(PlatformThemeVariant.Light).Settings);
            Service.IsDark.ShouldBeFalse();

            Service.Attach(failing.Settings);

            Service.IsDark.ShouldBeTrue();
        }
        finally
        {
            Service.Attach(null);
        }
    });

    /// <summary>
    ///     <see cref="IPlatformSettings" /> is not client-implementable at compile time, so it is proxied at run time.
    ///     The class cannot be sealed: <see cref="DispatchProxy" /> derives from it.
    /// </summary>
    // ReSharper disable once ClassCanBeSealed.Local
    private class FakePlatform : DispatchProxy
    {
        private EventHandler<PlatformColorValues>? _colorsChanged;

        public IPlatformSettings Settings { get; private set; } = null!;
        private PlatformThemeVariant Variant { get; set; }
        public bool Fails { get; set; }
        public int Subscribers => _colorsChanged?.GetInvocationList().Length ?? 0;

        public static FakePlatform Create(PlatformThemeVariant variant)
        {
            var settings = Create<IPlatformSettings, FakePlatform>();
            // ReSharper disable once SuspiciousTypeConversion.Global
            var fake = (FakePlatform)settings;
            fake.Settings = settings;
            fake.Variant = variant;
            return fake;
        }

        public void Change(PlatformThemeVariant variant)
        {
            Variant = variant;
            _colorsChanged?.Invoke(Settings, Colors());
        }

        private PlatformColorValues Colors() => new() { ThemeVariant = Variant };

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case nameof(IPlatformSettings.GetColorValues):
                    return Fails ? throw new InvalidOperationException("no platform colors") : Colors();
                case "add_" + nameof(IPlatformSettings.ColorValuesChanged):
                    _colorsChanged += (EventHandler<PlatformColorValues>)args![0]!;
                    return null;
                case "remove_" + nameof(IPlatformSettings.ColorValuesChanged):
                    _colorsChanged -= (EventHandler<PlatformColorValues>)args![0]!;
                    return null;
                default:
                    throw new NotSupportedException(targetMethod.Name);
            }
        }
    }
}
