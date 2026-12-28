using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class ShellViewModelTests
{
    private static Task WithShell(Action<ShellViewModel> body) => Ui.Run(() =>
    {
        var shell = new ShellViewModel();
        try
        {
            body(shell);
        }
        finally
        {
            shell.Deactivate();
        }
    });

    private static List<string> SelectedKeys(ShellViewModel shell) =>
        shell.NavEntries.OfType<NavItemViewModel>().Append(shell.AppearanceEntry)
            .Where(static e => e.IsSelected)
            .Select(static e => e.Key)
            .ToList();

    [Fact]
    public Task Constructor_BuildsGroupedNavigationAndOpensOverview() => WithShell(static shell =>
    {
        shell.CurrentPage.ShouldBeOfType<OverviewViewModel>();
        SelectedKeys(shell).ShouldBe(["Overview"]);
        ShellViewModel.VersionPill.ShouldBe(PackageCatalog.VersionLabel);
        ShellViewModel.VersionPill.ShouldStartWith("v");

        shell.NavEntries.Select(static e => e is NavHeaderViewModel header ? header.Title : ((NavItemViewModel)e).Key).ShouldBe(
        [
            "Overview", "Core",
            "DATA & I/O", "Csv", "Http", "IO",
            "DATABASES", "Sql", "SqlServer", "PostgreSql", "MySql",
            "COMPOSITION", "Pipeline", "Polly",
            "OBSERVABILITY", "Diagnostics", "OpenTelemetry",
            "RUNTIME", "Hosting", "Testing"
        ]);

        var overview = (NavItemViewModel)shell.NavEntries[0];
        overview.HasFallback.ShouldBeTrue();
        overview.FallbackIcon.ShouldNotBeNull();
        shell.AppearanceEntry.FallbackIcon.ShouldNotBeNull();
        ((NavItemViewModel)shell.NavEntries[1]).HasPackage.ShouldBeTrue();
    });

    [
        Theory,
        InlineData("Core", "Core", typeof(CoreViewModel)),
        InlineData("pipeline", "Pipeline", typeof(PipelineViewModel)),
        InlineData("Diagnostics", "Diagnostics", typeof(DiagnosticsViewModel)),
        InlineData("OpenTelemetry", "OpenTelemetry", typeof(OpenTelemetryViewModel)),
        InlineData("csv", "Csv", typeof(CsvViewModel)),
        InlineData("Http", "Http", typeof(HttpViewModel)),
        InlineData("io", "IO", typeof(IoViewModel)),
        InlineData("Sql", "Sql", typeof(SqlViewModel)),
        InlineData("SqlServer", "SqlServer", typeof(SqlServerViewModel)),
        InlineData("PostgreSql", "PostgreSql", typeof(PostgreSqlViewModel)),
        InlineData("MySql", "MySql", typeof(MySqlViewModel)),
        InlineData("Polly", "Polly", typeof(PollyViewModel)),
        InlineData("Hosting", "Hosting", typeof(HostingViewModel)),
        InlineData("Testing", "Testing", typeof(TestingViewModel)),
        InlineData("APPEARANCE", "Appearance", typeof(AppearanceViewModel)),
        InlineData("overview", "Overview", typeof(OverviewViewModel)),
        InlineData("nowhere", "Overview", typeof(OverviewViewModel)),
        InlineData("  ", "Overview", typeof(OverviewViewModel))
    ]
    public Task Navigate_ShowsPageAndSelectsItsEntry(string key, string selected, Type pageType) => WithShell(shell =>
    {
        shell.Navigate("Appearance");

        shell.Navigate(key);

        shell.CurrentPage.ShouldBeOfType(pageType);
        SelectedKeys(shell).ShouldBe([selected]);
        if (shell.CurrentPage is DemoViewModelBase demo) demo.PackageKey.ShouldBe(selected);
    });

    [Fact]
    public Task Navigate_KeepsDemoAndAppearanceStateBetweenVisits() => WithShell(static shell =>
    {
        shell.Navigate("Csv");
        var csv = shell.CurrentPage;
        shell.Navigate("Appearance");
        var appearance = shell.CurrentPage;
        var overview = new object?[2];
        shell.Navigate("Overview");
        overview[0] = shell.CurrentPage;

        shell.Navigate("Csv");
        shell.CurrentPage.ShouldBeSameAs(csv);
        shell.Navigate("Appearance");
        shell.CurrentPage.ShouldBeSameAs(appearance);
        shell.Navigate("Overview");
        overview[1] = shell.CurrentPage;

        overview[1].ShouldNotBeSameAs(overview[0]);
    });

    [Fact]
    public Task NavEntryCommands_NavigateAndRaisePropertyChanged() => WithShell(static shell =>
    {
        var changed = new List<string?>();
        shell.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        shell.NavEntries.OfType<NavItemViewModel>().Single(static e => e.Key == "Polly").Command.Execute(null);
        shell.CurrentPage.ShouldBeOfType<PollyViewModel>();

        shell.AppearanceEntry.Command.Execute(null);
        shell.CurrentPage.ShouldBeOfType<AppearanceViewModel>();

        changed.ShouldBe([nameof(shell.CurrentPage), nameof(shell.CurrentPage)]);
    });

    [Fact]
    public Task Navigate_AwayFromRunningDemo_StopsItsRefresh() => Ui.Run(static async () =>
    {
        var shell = new ShellViewModel();
        try
        {
            shell.Navigate("Hosting");
            var hosting = (HostingViewModel)shell.CurrentPage!;
            hosting.PrimaryActionCommand.Execute(null);
            await Ui.WaitUntil(() => hosting.Processed > 0);

            shell.Navigate("Overview");
            var processed = hosting.Processed;
            var uptime = hosting.UptimeText;

            // Long enough for several ticks, had the timer survived the navigation.
            await Task.Delay(DemoViewModelBase.TickIntervalMs * 12, TestContext.Current.CancellationToken);

            hosting.Processed.ShouldBe(processed);
            hosting.UptimeText.ShouldBe(uptime);
        }
        finally
        {
            shell.Deactivate();
        }
    });

    [Fact]
    public Task Navigate_ToTheShownRunningDemo_DoesNotRestartIt() => Ui.Run(static async () =>
    {
        var shell = new ShellViewModel();
        try
        {
            shell.Navigate("Hosting");
            var hosting = (HostingViewModel)shell.CurrentPage!;
            hosting.PrimaryActionCommand.Execute(null);
            await Ui.WaitUntil(() => hosting.Processed > 0);
            var processed = hosting.Processed;

            shell.Navigate("hosting");

            // A restart would have reset the counter synchronously.
            shell.CurrentPage.ShouldBeSameAs(hosting);
            hosting.Processed.ShouldBe(processed);
            SelectedKeys(shell).ShouldBe(["Hosting"]);
        }
        finally
        {
            shell.Deactivate();
        }
    });

    [Fact]
    public Task Deactivate_MidRun_WaitsForTheRunToCleanUp() => Ui.Run(static async () =>
    {
        var shell = new ShellViewModel();
        try
        {
            // The hosting demo only ends when canceled, so it is certainly mid-run here.
            shell.Navigate("Hosting");
            var hosting = (HostingViewModel)shell.CurrentPage!;
            hosting.PrimaryActionCommand.Execute(null);
            await Ui.WaitUntil(() => hosting.Processed > 0);

            // Leaving first: closing must also cover screens that are no longer shown.
            shell.Navigate("Overview");
            shell.Deactivate();

            hosting.RunCompletion.IsCompleted.ShouldBeTrue();
        }
        finally
        {
            shell.Deactivate();
        }
    });

    [Fact]
    public Task Deactivate_DisposesAppearancePage() => WithShell(static shell =>
    {
        shell.Navigate("Appearance");
        var first = (AppearanceViewModel)shell.CurrentPage!;

        shell.Deactivate();
        AppearanceService.Instance.Update(static s => s.Density = Density.Compact);

        first.Density.ShouldBe(Density.Comfortable);
        shell.Navigate("Appearance");
        shell.CurrentPage.ShouldNotBeSameAs(first);
    });
}
