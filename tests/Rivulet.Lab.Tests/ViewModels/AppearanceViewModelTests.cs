using Avalonia.Media;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class AppearanceViewModelTests
{
    private static AppearanceSettings Settings => AppearanceService.Instance.Settings;

    private static Color ColorOf(IBrush brush) => ((ISolidColorBrush)brush).Color;

    private static Task WithViewModel(Action<AppearanceViewModel> body) => Ui.Run(() =>
    {
        using var vm = new AppearanceViewModel();
        body(vm);
    });

    [Fact]
    public Task Constructor_ReflectsCurrentSettings() => Ui.Run(static () =>
    {
        AppearanceService.Instance.Update(static s =>
        {
            s.Mode = ThemeMode.Light;
            s.Preset = ThemePreset.RivuletLight;
            s.Accent = AccentChoice.Violet;
            s.CustomAccentHex = "#102030";
            s.Density = Density.Compact;
            s.ReduceMotion = true;
            s.ExtraMotions = false;
        });

        using var vm = new AppearanceViewModel();

        vm.Mode.ShouldBe(ThemeMode.Light);
        vm.IsModeLight.ShouldBeTrue();
        vm.IsModeDark.ShouldBeFalse();
        vm.IsModeSystem.ShouldBeFalse();
        vm.IsPresetLight.ShouldBeTrue();
        vm.IsPresetDark.ShouldBeFalse();
        vm.IsAccentViolet.ShouldBeTrue();
        vm.IsAccentIndigo.ShouldBeFalse();
        vm.CustomHex.ShouldBe("#102030");
        vm.IsCompact.ShouldBeTrue();
        vm.IsComfortable.ShouldBeFalse();
        vm.ReduceMotion.ShouldBeTrue();
        vm.ExtraMotions.ShouldBeFalse();
        vm.ThemeSummary.ShouldBe("Rivulet Light · Light");
        vm.CanvasHex.ShouldBe("#F4F7FB");
        vm.PrimaryHexValue.ShouldBe("#6D5BD0");
        vm.SecondaryHexValue.ShouldBe("#066D87");
    });

    [
        Theory,
        InlineData("Light", ThemeMode.Light, ThemePreset.RivuletLight, "Rivulet Light · Light"),
        InlineData("System", ThemeMode.System, ThemePreset.Custom, "Custom palette · ")
    ]
    public Task SetMode_ChangesModeAndMatchingPreset(
        string parameter,
        ThemeMode mode,
        ThemePreset preset,
        string summary
    ) => WithViewModel(vm =>
    {
        vm.SetModeCommand.Execute(parameter);

        Settings.Mode.ShouldBe(mode);
        Settings.Preset.ShouldBe(preset);
        vm.Mode.ShouldBe(mode);
        vm.ThemeSummary.ShouldStartWith(summary);

        vm.SetModeCommand.Execute("Dark");

        Settings.Preset.ShouldBe(ThemePreset.RivuletDark);
        vm.ThemeSummary.ShouldBe("Rivulet Dark · Dark");
    });

    [
        Theory,
        InlineData("Dark"),
        InlineData("Sepia")
    ]
    public Task SetMode_CurrentOrUnknownMode_DoesNothing(string parameter) => WithViewModel(vm =>
    {
        var changes = 0;
        AppearanceService.Instance.Changed += OnChanged;
        try
        {
            vm.SetModeCommand.Execute(parameter);
        }
        finally
        {
            AppearanceService.Instance.Changed -= OnChanged;
        }

        changes.ShouldBe(0);
        return;

        void OnChanged() => changes++;
    });

    [
        Theory,
        InlineData("RivuletLight", ThemePreset.RivuletLight, ThemeMode.Light, "Rivulet Light · Light"),
        InlineData("RivuletDark", ThemePreset.RivuletDark, ThemeMode.Dark, "Rivulet Dark · Dark"),
        InlineData("HighContrast", ThemePreset.HighContrast, ThemeMode.Dark, "High contrast · Dark")
    ]
    public Task SetPreset_AppliesPresetModeAndDefaultAccent(
        string parameter,
        ThemePreset preset,
        ThemeMode mode,
        string summary
    ) => WithViewModel(vm =>
    {
        vm.SetAccentCommand.Execute("Cyan");

        vm.SetPresetCommand.Execute(parameter);

        Settings.Preset.ShouldBe(preset);
        Settings.Mode.ShouldBe(mode);
        Settings.Accent.ShouldBe(AccentChoice.Indigo);
        vm.IsPresetContrast.ShouldBe(preset == ThemePreset.HighContrast);
        vm.ThemeSummary.ShouldBe(summary);
    });

    [
        Theory,
        InlineData("Custom"),
        InlineData("Neon")
    ]
    public Task SetPreset_CustomOrUnknown_IsIgnored(string parameter) => WithViewModel(vm =>
    {
        vm.SetAccentCommand.Execute("Cyan");

        vm.SetPresetCommand.Execute(parameter);

        Settings.Preset.ShouldBe(ThemePreset.RivuletDark);
        Settings.Accent.ShouldBe(AccentChoice.Cyan);
    });

    [
        Theory,
        InlineData("Cyan", AccentChoice.Cyan, "#0FA4CA"),
        InlineData("Cobalt", AccentChoice.Cobalt, "#2563EB"),
        InlineData("Violet", AccentChoice.Violet, "#6D5BD0"),
        InlineData("Custom", AccentChoice.Custom, AppearanceSettings.DefaultAccentHex)
    ]
    public Task SetAccent_UpdatesPrimaryColorAndFlags(string parameter, AccentChoice accent, string primary) => WithViewModel(vm =>
    {
        vm.SetAccentCommand.Execute(parameter);

        Settings.Accent.ShouldBe(accent);
        vm.PrimaryHexValue.ShouldBe(primary);
        new[] { vm.IsAccentCyan, vm.IsAccentIndigo, vm.IsAccentCobalt, vm.IsAccentViolet, vm.IsAccentCustom }
            .Count(static f => f).ShouldBe(1);
        AppearanceService.ToHex(ColorOf(vm.PresetDark.Primary)).ShouldBe(primary);
    });

    [Fact]
    public Task SetAccent_CustomWithInvalidStoredHex_FallsBackToIndigo() => WithViewModel(static vm =>
    {
        AppearanceService.Instance.Update(static s =>
        {
            s.Accent = AccentChoice.Cyan;
            s.CustomAccentHex = "#12345G";
        });

        vm.SetAccentCommand.Execute("Custom");
        Settings.Accent.ShouldBe(AccentChoice.Indigo);

        vm.SetAccentCommand.Execute("Chartreuse");
        Settings.Accent.ShouldBe(AccentChoice.Indigo);
    });

    [Fact]
    public Task SetDensity_UpdatesSettingsAndIgnoresUnknown() => WithViewModel(static vm =>
    {
        vm.SetDensityCommand.Execute("Compact");
        vm.SetDensityCommand.Execute("Tiny");

        Settings.Density.ShouldBe(Density.Compact);
        vm.IsCompact.ShouldBeTrue();

        vm.SetDensityCommand.Execute("Comfortable");

        vm.IsComfortable.ShouldBeTrue();
    });

    [Fact]
    public Task CustomHex_ValidValue_SelectsCustomAccentUppercased() => WithViewModel(static vm =>
    {
        vm.CustomHex = "#a1b2c3";

        Settings.Accent.ShouldBe(AccentChoice.Custom);
        Settings.CustomAccentHex.ShouldBe("#A1B2C3");
        vm.CustomHex.ShouldBe("#A1B2C3");
        vm.PrimaryHexValue.ShouldBe("#A1B2C3");
    });

    [
        Theory,
        InlineData(""),
        InlineData("#abc"),
        InlineData("a1b2c3d"),
        InlineData("#a1b2cz"),
        InlineData("# 12345")
    ]
    public Task CustomHex_IncompleteOrInvalidValue_IsNotApplied(string value) => WithViewModel(vm =>
    {
        vm.CustomHex = value;

        Settings.Accent.ShouldBe(AccentChoice.Indigo);
        Settings.CustomAccentHex.ShouldBe(AppearanceSettings.DefaultAccentHex);
    });

    [
        Theory,
        InlineData(false, true, true, "Animations on", "Flow pulse"),
        InlineData(true, true, false, "Disabled by Reduce motion", "Reduce motion is on"),
        InlineData(true, false, false, "Disabled by Reduce motion", "Reduce motion is on"),
        InlineData(false, false, false, "Extra motions off", "Extra motions are off")
    ]
    public Task MotionToggles_UpdateSettingsAndPreviewText(
        bool reduce,
        bool extra,
        bool active,
        string status,
        string hint
    ) => WithViewModel(vm =>
    {
        vm.ReduceMotion = reduce;
        vm.ExtraMotions = extra;

        Settings.ReduceMotion.ShouldBe(reduce);
        Settings.ExtraMotions.ShouldBe(extra);
        vm.MotionPreviewActive.ShouldBe(active);
        vm.MotionPreviewInactive.ShouldBe(!active);
        vm.MotionPreviewStatus.ShouldBe(status);
        vm.MotionPreviewHint.ShouldStartWith(hint);
    });

    [
        Theory,
        InlineData("Light", ThemeMode.Light, ThemePreset.RivuletLight),
        InlineData("Dark", ThemeMode.Dark, ThemePreset.RivuletDark)
    ]
    public Task PreviewTheme_SwitchesModeAndPreset(string parameter, ThemeMode mode, ThemePreset preset) => WithViewModel(vm =>
    {
        vm.SetModeCommand.Execute("System");

        vm.PreviewThemeCommand.Execute(parameter);

        Settings.Mode.ShouldBe(mode);
        Settings.Preset.ShouldBe(preset);
    });

    [Fact]
    public Task Previews_UseEachPresetPaletteAndAccentSwatches() => WithViewModel(static vm =>
    {
        ColorOf(vm.PresetDark.Canvas).ShouldBe(Color.Parse("#0A0F16"));
        ColorOf(vm.PresetDark.Border).ShouldBe(Color.Parse("#253244"));
        ColorOf(vm.PresetDark.Flow).ShouldBe(Color.Parse("#3FC7E8"));
        ColorOf(vm.PresetLight.Canvas).ShouldBe(Color.Parse("#F4F7FB"));
        ColorOf(vm.PresetContrast.Canvas).ShouldBe(Color.Parse("#000000"));
        ColorOf(vm.CyanSwatch).ShouldBe(Color.Parse("#0FA4CA"));
        ColorOf(vm.CobaltSwatch).ShouldBe(Color.Parse("#2563EB"));
        ColorOf(vm.VioletSwatch).ShouldBe(Color.Parse("#6D5BD0"));
        ColorOf(vm.IndigoSwatch).ShouldBe(Color.Parse(AppearanceSettings.DarkIndigoAccentHex));

        vm.PreviewThemeCommand.Execute("Light");

        ColorOf(vm.IndigoSwatch).ShouldBe(Color.Parse(AppearanceSettings.DefaultAccentHex));
    });

    [Fact]
    public Task ExternalChange_RefreshesWithoutEchoingBackToService() => WithViewModel(static vm =>
    {
        var changes = 0;
        var notified = new List<string?>();
        vm.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        AppearanceService.Instance.Changed += OnChanged;
        try
        {
            AppearanceService.Instance.Update(static s =>
            {
                s.ReduceMotion = true;
                s.CustomAccentHex = "#445566";
            });
        }
        finally
        {
            AppearanceService.Instance.Changed -= OnChanged;
        }

        changes.ShouldBe(1);
        vm.ReduceMotion.ShouldBeTrue();
        vm.CustomHex.ShouldBe("#445566");
        Settings.Accent.ShouldBe(AccentChoice.Indigo);
        notified.ShouldContain(nameof(vm.MotionPreviewStatus));
        notified.ShouldContain(nameof(vm.ThemeSummary));
        return;

        void OnChanged() => changes++;
    });

    [Fact]
    public Task ResetToDefaults_RestoresViewModel() => WithViewModel(static vm =>
    {
        vm.SetPresetCommand.Execute("RivuletLight");
        vm.SetDensityCommand.Execute("Compact");

        vm.ResetToDefaultsCommand.Execute(null);

        vm.Mode.ShouldBe(ThemeMode.Dark);
        vm.Preset.ShouldBe(ThemePreset.RivuletDark);
        vm.Density.ShouldBe(Density.Comfortable);
        vm.CanvasHex.ShouldBe("#0A0F16");
    });

    [Fact]
    public Task Dispose_StopsFollowingService() => WithViewModel(static vm =>
    {
        vm.Dispose();

        AppearanceService.Instance.Update(static s => s.Density = Density.Compact);

        vm.Density.ShouldBe(Density.Comfortable);
    });
}
