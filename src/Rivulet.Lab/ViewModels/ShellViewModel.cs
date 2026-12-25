using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public partial class ShellViewModel : ObservableObject
{
    private readonly Dictionary<string, DemoViewModelBase> _demoCache = new();
    private readonly Action<string> _navigate;

    public ObservableCollection<object> NavEntries { get; } = [];
    public NavItemViewModel AppearanceEntry { get; }

    [ObservableProperty]
    private object? _currentPage;

    [ObservableProperty]
    private string _currentKey = "Overview";

    public string VersionPill => "v2.2.1";

    public ShellViewModel()
    {
        _navigate = Navigate;
        BuildNavigation();
        AppearanceEntry = new NavItemViewModel("Appearance", "Appearance", null, Geometry.Parse("M12 3a9 9 0 0 0 0 18c.83 0 1.5-.67 1.5-1.5 0-.39-.15-.74-.39-1.01-.23-.26-.38-.61-.38-.99 0-.83.67-1.5 1.5-1.5H16c2.76 0 5-2.24 5-5 0-4.42-4.03-8-9-8zm-5.5 9c-.83 0-1.5-.67-1.5-1.5S5.67 9 6.5 9 8 9.67 8 10.5 7.33 12 6.5 12zm3-4C8.67 8 8 7.33 8 6.5S8.67 5 9.5 5s1.5.67 1.5 1.5S10.33 8 9.5 8zm5 0c-.83 0-1.5-.67-1.5-1.5S13.67 5 14.5 5s1.5.67 1.5 1.5S15.33 8 14.5 8zm3 4c-.83 0-1.5-.67-1.5-1.5S16.67 9 17.5 9s1.5.67 1.5 1.5-.67 1.5-1.5 1.5z"), _navigate);
        var start = Environment.GetCommandLineArgs()
            .FirstOrDefault(a => a.StartsWith("--screen=", StringComparison.OrdinalIgnoreCase))?[9..] ?? "Overview";
        Navigate(start);
    }

    private void BuildNavigation()
    {
        Geometry Home() => Geometry.Parse("M10 20v-6h4v6h5v-8h3L12 3 2 12h3v8z");

        NavEntries.Add(new NavItemViewModel("Overview", "Overview", null, Home(), _navigate));
        NavEntries.Add(new NavItemViewModel("Core", "Core", "Core", null, _navigate));

        NavEntries.Add(new NavHeaderViewModel("DATA & I/O"));
        NavEntries.Add(new NavItemViewModel("Csv", "CSV", "Csv", null, _navigate));
        NavEntries.Add(new NavItemViewModel("Http", "HTTP", "Http", null, _navigate));
        NavEntries.Add(new NavItemViewModel("IO", "File I/O", "IO", null, _navigate));

        NavEntries.Add(new NavHeaderViewModel("DATABASES"));
        NavEntries.Add(new NavItemViewModel("Sql", "SQL (ADO.NET)", "Sql", null, _navigate));
        NavEntries.Add(new NavItemViewModel("SqlServer", "SQL Server", "SqlServer", null, _navigate));
        NavEntries.Add(new NavItemViewModel("PostgreSql", "PostgreSQL", "PostgreSql", null, _navigate));
        NavEntries.Add(new NavItemViewModel("MySql", "MySQL", "MySql", null, _navigate));

        NavEntries.Add(new NavHeaderViewModel("COMPOSITION"));
        NavEntries.Add(new NavItemViewModel("Pipeline", "Pipeline", "Pipeline", null, _navigate));
        NavEntries.Add(new NavItemViewModel("Polly", "Polly", "Polly", null, _navigate));

        NavEntries.Add(new NavHeaderViewModel("OBSERVABILITY"));
        NavEntries.Add(new NavItemViewModel("Diagnostics", "Diagnostics", "Diagnostics", null, _navigate));
        NavEntries.Add(new NavItemViewModel("OpenTelemetry", "OpenTelemetry", "OpenTelemetry", null, _navigate));

        NavEntries.Add(new NavHeaderViewModel("RUNTIME"));
        NavEntries.Add(new NavItemViewModel("Hosting", "Hosting", "Hosting", null, _navigate));
        NavEntries.Add(new NavItemViewModel("Testing", "Testing", "Testing", null, _navigate));
    }

    public void Navigate(string key)
    {
        if (CurrentPage is DemoViewModelBase old) old.Deactivate();

        CurrentKey = key;
        foreach (var entry in NavEntries.OfType<NavItemViewModel>())
            entry.IsSelected = entry.Key == key;
        AppearanceEntry.IsSelected = key == "Appearance";

        CurrentPage = key switch
        {
            "Overview" => new OverviewViewModel(_navigate),
            "Appearance" => new AppearanceViewModel(),
            _ => GetOrCreateDemo(key)
        };

        if (CurrentPage is DemoViewModelBase vm) vm.Activate();
    }

    public void Deactivate()
    {
        if (CurrentPage is DemoViewModelBase vm) vm.Deactivate();
    }

    private DemoViewModelBase GetOrCreateDemo(string key)
    {
        if (_demoCache.TryGetValue(key, out var existing)) return existing;
        DemoViewModelBase vm = key switch
        {
            "Core" => new CoreViewModel(),
            "Pipeline" => new PipelineViewModel(),
            "Diagnostics" => new DiagnosticsViewModel(),
            "OpenTelemetry" => new OpenTelemetryViewModel(),
            "Csv" => new CsvViewModel(),
            "Http" => new HttpViewModel(),
            "IO" => new IoViewModel(),
            "Sql" => new SqlViewModel(),
            "SqlServer" => new SqlServerViewModel(),
            "PostgreSql" => new PostgreSqlViewModel(),
            "MySql" => new MySqlViewModel(),
            "Polly" => new PollyViewModel(),
            "Hosting" => new HostingViewModel(),
            "Testing" => new TestingViewModel(),
            _ => new PlaceholderViewModel(key)
        };
        _demoCache[key] = vm;
        return vm;
    }
}
