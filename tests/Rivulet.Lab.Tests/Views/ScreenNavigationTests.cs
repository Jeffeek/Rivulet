using Avalonia.Controls;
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
    [Theory, InlineData("Overview", typeof(OverviewView)), InlineData("Appearance", typeof(AppearanceView)), InlineData("Core", typeof(CoreView)),
     InlineData("Pipeline", typeof(PipelineView)), InlineData("Diagnostics", typeof(DiagnosticsView)),
     InlineData("OpenTelemetry", typeof(OpenTelemetryView)), InlineData("Csv", typeof(CsvView)), InlineData("Http", typeof(HttpView)),
     InlineData("IO", typeof(IoView)), InlineData("Sql", typeof(SqlView)), InlineData("SqlServer", typeof(SqlServerView)),
     InlineData("PostgreSql", typeof(PostgreSqlView)), InlineData("MySql", typeof(MySqlView)), InlineData("Polly", typeof(PollyView)),
     InlineData("Hosting", typeof(HostingView)), InlineData("Testing", typeof(TestingView))]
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
            sink.Errors.ShouldBeEmpty();
        }
        finally
        {
            window?.Close();
            Dispatcher.UIThread.RunJobs();
            Logger.Sink = previous;
        }
    });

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
