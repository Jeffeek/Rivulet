using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;
using Rivulet.Lab.Views;

namespace Rivulet.Lab.Tests.Views;

public sealed class ScreenNavigationTests
{
    [
        Theory,
        InlineData("Overview", typeof(OverviewView)),
        InlineData("Appearance", typeof(AppearanceView)),
        InlineData("Core", typeof(CoreView)),
        InlineData("Pipeline", typeof(PipelineView)),
        InlineData("Diagnostics", typeof(DiagnosticsView)),
        InlineData("OpenTelemetry", typeof(OpenTelemetryView)),
        InlineData("Csv", typeof(CsvView)),
        InlineData("Http", typeof(HttpView)),
        InlineData("IO", typeof(IoView)),
        InlineData("Sql", typeof(SqlView)),
        InlineData("SqlServer", typeof(SqlServerView)),
        InlineData("PostgreSql", typeof(PostgreSqlView)),
        InlineData("MySql", typeof(MySqlView)),
        InlineData("Polly", typeof(PollyView)),
        InlineData("Hosting", typeof(HostingView)),
        InlineData("Testing", typeof(TestingView))
    ]
    public Task Navigate_RealizesViewRendersAndLogsNoBindingErrors(string key, Type viewType) => Ui.Run(() =>
    {
        Ui.DisableMotion();
        var previous = Logger.Sink;
        var sink = new BindingSink();
        Logger.Sink = sink;
        MainWindow? window = null;
        try
        {
            window = new MainWindow();
            window.Show();
            var shell = (ShellViewModel)window.DataContext!;
            var entry = shell.NavEntries.OfType<NavItemViewModel>().Append(shell.AppearanceEntry).Single(e => e.Key == key);

            entry.Command.Execute(null);
            Dispatcher.UIThread.RunJobs();

            var view = window.FindControl<ContentControl>("PageHost")!.GetVisualDescendants().OfType<UserControl>()
                .First(v => v.GetType() == viewType);
            view.DataContext.ShouldBeSameAs(shell.CurrentPage);
            view.Bounds.Width.ShouldBeGreaterThan(0);
            view.Bounds.Height.ShouldBeGreaterThan(0);
            window.CaptureRenderedFrame().ShouldNotBeNull();
            view.GetVisualDescendants().OfType<ComboBox>().ShouldAllBe(static c => c.ItemCount > 0 && c.SelectedItem != null);
            sink.Errors.ShouldBeEmpty();
        }
        finally
        {
            window?.Close();
            Dispatcher.UIThread.RunJobs();
            Logger.Sink = previous;
        }
    });

    [
        Theory,
        InlineData("PostgreSql"),
        InlineData("MySql")
    ]
    public Task ColumnMappingTab_ListsParsedColumns(string key) => Ui.Run(() =>
    {
        DemoViewModelBase vm = key == "MySql" ? new MySqlViewModel { Table = "orders (sku)" } : new PostgreSqlViewModel { Table = "orders (sku)" };
        Control view = key == "MySql" ? new MySqlView() : new PostgreSqlView();
        view.DataContext = vm;

        return Ui.Host(
            view,
            _ =>
            {
                SelectTab(view, "Column mapping");

                Texts(view).ShouldContain(key == "MySql" ? "csv.sku" : "source.sku");
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task PollyEmptyTabs_ShowPlaceholders() => Ui.Run(static () =>
    {
        var view = new PollyView { DataContext = new PollyViewModel() };

        return Ui.Host(
            view,
            _ =>
            {
                SelectTab(view, "Events");
                Texts(view).ShouldContain("No events yet — run the demo.");
                SelectTab(view, "Output");
                Texts(view).ShouldContain("No output yet — run the demo.");
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task PipelineStage_ShowsDrainedDotOnlyWhenDrained() => Ui.Run(static () =>
    {
        var vm = new PipelineViewModel();
        var view = new PipelineView { DataContext = vm };

        return Ui.Host(
            view,
            _ =>
            {
                DrainedDots().ShouldBe(0);
                vm.Stages[0].IsDrained = true;
                Dispatcher.UIThread.RunJobs();
                DrainedDots().ShouldBe(1);
                return Task.CompletedTask;
            });

        int DrainedDots() => view.GetVisualDescendants().OfType<Ellipse>()
            .Count(static e => e.IsEffectivelyVisible && ToolTip.GetTip(e) as string == "Drained");
    });

    private static void SelectTab(Visual view, string header)
    {
        var tabs = view.GetVisualDescendants().OfType<TabControl>().Single();
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => t.Header as string == header);
        Dispatcher.UIThread.RunJobs();
    }

    private static IEnumerable<string?> Texts(Visual view) =>
        view.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text);

    private sealed class BindingSink : ILogSink
    {
        public List<string> Errors { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area == LogArea.Binding;

        public void Log(
            LogEventLevel level,
            string area,
            object? source,
            string messageTemplate
        )
        {
            if (IsEnabled(level, area)) Errors.Add($"{source?.GetType().Name}: {messageTemplate}");
        }

        public void Log(
            LogEventLevel level,
            string area,
            object? source,
            string messageTemplate,
            params object?[] propertyValues
        )
        {
            if (IsEnabled(level, area)) Errors.Add($"{source?.GetType().Name}: {messageTemplate} [{string.Join(", ", propertyValues)}]");
        }
    }
}
