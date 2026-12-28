using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Rivulet.Lab.Models;

namespace Rivulet.Lab.ViewModels;

public sealed partial class ShellViewModel : ObservableObject
{
    private static readonly Geometry HomeIcon = Geometry.Parse("M10 20v-6h4v6h5v-8h3L12 3 2 12h3v8z");
    private static readonly Geometry PaletteIcon = Geometry.Parse("M12 3a9 9 0 0 0 0 18c.83 0 1.5-.67 1.5-1.5 0-.39-.15-.74-.39-1.01-.23-.26-.38-.61-.38-.99 0-.83.67-1.5 1.5-1.5H16c2.76 0 5-2.24 5-5 0-4.42-4.03-8-9-8zm-5.5 9c-.83 0-1.5-.67-1.5-1.5S5.67 9 6.5 9 8 9.67 8 10.5 7.33 12 6.5 12zm3-4C8.67 8 8 7.33 8 6.5S8.67 5 9.5 5s1.5.67 1.5 1.5S10.33 8 9.5 8zm5 0c-.83 0-1.5-.67-1.5-1.5S13.67 5 14.5 5s1.5.67 1.5 1.5S15.33 8 14.5 8zm3 4c-.83 0-1.5-.67-1.5-1.5S16.67 9 17.5 9s1.5.67 1.5 1.5-.67 1.5-1.5 1.5z");

    private const int CloseWaitMs = 1000;

    private readonly Dictionary<string, DemoViewModelBase> _demoCache = new(StringComparer.Ordinal);
    private AppearanceViewModel? _appearance;

    public ObservableCollection<object> NavEntries { get; } = [];
    public NavItemViewModel AppearanceEntry { get; }

    [ObservableProperty]
    private object? _currentPage;

    public static string VersionPill => PackageCatalog.VersionLabel;

    internal ShellViewModel()
    {
        BuildNavigation();
        AppearanceEntry = new NavItemViewModel("Appearance", "Appearance", null, PaletteIcon, Navigate);

        var start = Environment.GetCommandLineArgs().FirstOrDefault(static a => a.StartsWith("--screen=", StringComparison.OrdinalIgnoreCase))?[9..];
        Navigate(NormalizeKey(start));
    }

    private void BuildNavigation()
    {
        NavEntries.Add(new NavItemViewModel("Overview", "Overview", null, HomeIcon, Navigate));
        NavEntries.Add(new NavItemViewModel(PackageCatalog.Core.Key, PackageCatalog.Core.NavLabel, PackageCatalog.Core.Key, null, Navigate));

        foreach (var group in PackageCatalog.Groups)
        {
            NavEntries.Add(new NavHeaderViewModel(group.Name.ToUpperInvariant()));
            foreach (var package in group.Packages)
                NavEntries.Add(new NavItemViewModel(package.Key, package.NavLabel, package.Key, null, Navigate));
        }
    }

    public void Navigate(string key)
    {
        key = NormalizeKey(key);
        switch (CurrentPage)
        {
            // Re-selecting the shown demo must not cancel and restart its run.
            case DemoViewModelBase shown when string.Equals(shown.PackageKey, key, StringComparison.Ordinal):
                return;
            case DemoViewModelBase old:
                old.Deactivate();
            break;
        }

        foreach (var entry in NavEntries.OfType<NavItemViewModel>())
            entry.IsSelected = string.Equals(entry.Key, key, StringComparison.Ordinal);
        AppearanceEntry.IsSelected = string.Equals(key, "Appearance", StringComparison.Ordinal);

        CurrentPage = key switch
        {
            "Overview" => new OverviewViewModel(Navigate),
            "Appearance" => _appearance ??= new AppearanceViewModel(),
            _ => GetOrCreateDemo(key)
        };

        if (CurrentPage is DemoViewModelBase vm) vm.Activate();
    }

    public void Deactivate()
    {
        if (CurrentPage is DemoViewModelBase vm) vm.Deactivate();
        _appearance?.Dispose();
        _appearance = null;

        // Canceled runs delete their lab-temp folders in finally blocks; give them a moment so exiting does not strand them.
        try
        {
            Task.WaitAll([.. _demoCache.Values.Select(static v => v.RunCompletion)], CloseWaitMs);
        }
        catch
        {
            // Closing must never throw or block for long.
        }
    }

    private static string NormalizeKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "Overview";
        if (string.Equals(key, "Overview", StringComparison.OrdinalIgnoreCase)) return "Overview";
        if (string.Equals(key, "Appearance", StringComparison.OrdinalIgnoreCase)) return "Appearance";

        return PackageCatalog.Find(key)?.Key ?? "Overview";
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
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown screen key.")
        };
        _demoCache[key] = vm;
        return vm;
    }
}
