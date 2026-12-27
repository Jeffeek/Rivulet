using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class OverviewViewModelTests
{
    private static OverviewGroup[] Groups(OverviewViewModel vm) => [vm.DataIo, vm.Databases, vm.Composition, vm.Observability, vm.Runtime];

    [Fact]
    public void Groups_ListEveryNonCorePackage()
    {
        var vm = new OverviewViewModel(static _ => { });

        Groups(vm).Select(static g => (g.Title, g.CountText, string.Join(",", g.Rows.Select(static r => r.Info.Key)))).ShouldBe(
        [
            ("DATA & I/O", "3 packages", "Csv,Http,IO"),
            ("DATABASES", "4 packages", "Sql,SqlServer,PostgreSql,MySql"),
            ("COMPOSITION", "2 packages", "Pipeline,Polly"),
            ("OBSERVABILITY", "2 packages", "Diagnostics,OpenTelemetry"),
            ("RUNTIME", "2 packages", "Hosting,Testing")
        ]);
        Groups(vm).Sum(static g => g.Rows.Count).ShouldBe(PackageCatalog.All.Count - 1);
    }

    [Fact]
    public void Commands_NavigateToRowPackageAndCore()
    {
        var visited = new List<string>();
        var vm = new OverviewViewModel(visited.Add);

        foreach (var row in Groups(vm).SelectMany(static g => g.Rows)) row.Command.Execute(null);
        vm.OpenCoreCommand.Execute(null);

        visited.ShouldBe(PackageCatalog.All.Where(static p => p.Key != "Core").GroupBy(static p => p.Group)
            .SelectMany(static g => g).Select(static p => p.Key).Append("Core"));
    }

    [Fact]
    public void Summary_ReflectsCatalogAndLibraryDefaults()
    {
        var vm = new OverviewViewModel(static _ => { });
        var defaults = new ParallelOptionsRivulet();

        vm.Core.ShouldBe(PackageCatalog.Core);
        vm.PackageCountText.ShouldBe($"{PackageCatalog.All.Count} packages");
        vm.CoreScenarioChips.ShouldBe(PackageCatalog.CoreScenarios);
        vm.ScenarioCountText.ShouldBe($"{vm.CoreScenarioChips.Count} scenarios");
        vm.FrameworksText.ShouldBe("net10.0 / net11.0");
        vm.IntroText.ShouldContain(PackageCatalog.VersionLabel);
        int.Parse(vm.DefaultMaxDegreeText, System.Globalization.CultureInfo.InvariantCulture).ShouldBe(defaults.MaxDegreeOfParallelism);
        int.Parse(vm.DefaultChannelCapacityText, System.Globalization.CultureInfo.InvariantCulture).ShouldBe(defaults.ChannelCapacity);
        vm.DefaultErrorModeText.ShouldBe(nameof(ErrorMode.FailFast));
    }
}
