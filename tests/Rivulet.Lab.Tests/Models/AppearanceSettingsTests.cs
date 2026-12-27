using System.Text.Json;
using Avalonia.Media;
using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class AppearanceSettingsTests
{
    [Fact]
    public void Defaults_AreDarkIndigoWithMotion()
    {
        var settings = new AppearanceSettings();

        settings.Mode.ShouldBe(ThemeMode.Dark);
        settings.Preset.ShouldBe(ThemePreset.RivuletDark);
        settings.Accent.ShouldBe(AccentChoice.Indigo);
        settings.Density.ShouldBe(Density.Comfortable);
        settings.ReduceMotion.ShouldBeFalse();
        settings.ExtraMotions.ShouldBeTrue();
        Color.TryParse(settings.CustomAccentHex, out _).ShouldBeTrue();
        Color.TryParse(AppearanceSettings.DarkIndigoAccentHex, out _).ShouldBeTrue();
    }

    [Fact]
    public void Json_StoresEnumsAsNamesAndRoundTrips()
    {
        var settings = new AppearanceSettings
        {
            Mode = ThemeMode.System,
            Preset = ThemePreset.HighContrast,
            Accent = AccentChoice.Violet,
            Density = Density.Compact,
            CustomAccentHex = "#112233",
            ReduceMotion = true,
            ExtraMotions = false
        };

        var json = JsonSerializer.Serialize(settings);

        json.ShouldContain("\"Mode\":\"System\"");
        json.ShouldContain("\"Preset\":\"HighContrast\"");
        json.ShouldContain("\"Accent\":\"Violet\"");
        json.ShouldContain("\"Density\":\"Compact\"");
        JsonSerializer.Deserialize<AppearanceSettings>(json).ShouldBeEquivalentTo(settings);
    }
}
