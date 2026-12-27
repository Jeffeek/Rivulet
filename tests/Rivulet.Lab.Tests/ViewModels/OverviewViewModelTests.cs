using System.Globalization;
using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class OverviewViewModelTests
{
    private static IEnumerable<OverviewGroup> Groups(OverviewViewModel vm) => [vm.DataIo, vm.Databases, vm.Composition, vm.Observability, vm.Runtime];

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
        var defaults = new ParallelOptionsRivulet();

        OverviewViewModel.Core.ShouldBe(PackageCatalog.Core);
        OverviewViewModel.PackageCountText.ShouldBe($"{PackageCatalog.All.Count} packages");
        OverviewViewModel.CoreScenarioChips.ShouldBe(PackageCatalog.CoreScenarios);
        OverviewViewModel.ScenarioCountText.ShouldBe($"{OverviewViewModel.CoreScenarioChips.Count} scenarios");
        OverviewViewModel.FrameworksText.ShouldBe("net10.0 / net11.0");
        OverviewViewModel.IntroText.ShouldContain(PackageCatalog.VersionLabel);
        int.Parse(OverviewViewModel.DefaultMaxDegreeText, CultureInfo.InvariantCulture).ShouldBe(defaults.MaxDegreeOfParallelism);
        int.Parse(OverviewViewModel.DefaultChannelCapacityText, CultureInfo.InvariantCulture).ShouldBe(defaults.ChannelCapacity);
        OverviewViewModel.DefaultErrorModeText.ShouldBe(nameof(ErrorMode.FailFast));
    }
}
