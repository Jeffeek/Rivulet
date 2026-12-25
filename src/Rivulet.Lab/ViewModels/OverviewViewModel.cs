using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Models;

namespace Rivulet.Lab.ViewModels;

public sealed class OverviewRow
{
    public OverviewRow(PackageInfo info, string rightText, Action<string> navigate)
    {
        Info = info;
        RightText = rightText;
        Command = new RelayCommand(() => navigate(info.Key));
    }

    public PackageInfo Info { get; }
    public string RightText { get; }
    public bool HasRightText => !string.IsNullOrEmpty(RightText);
    public ICommand Command { get; }
}

public sealed class OverviewGroup(string title, string countText, IEnumerable<OverviewRow> rows)
{
    public string Title { get; } = title;
    public string CountText { get; } = countText;
    public IReadOnlyList<OverviewRow> Rows { get; } = rows.ToList();
}

public sealed class OverviewViewModel
{
    public OverviewViewModel(Action<string> navigate)
    {
        OpenCoreCommand = new RelayCommand(() => navigate("Core"));
        DataIo = new OverviewGroup("DATA & I/O", "3 packages",
        [
            new OverviewRow(PackageCatalog.Find("Csv")!, "3 presets", navigate),
            new OverviewRow(PackageCatalog.Find("Http")!, "4 presets", navigate),
            new OverviewRow(PackageCatalog.Find("IO")!, "3 presets", navigate)
        ]);
        Databases = new OverviewGroup("DATABASES", "4 packages",
        [
            new OverviewRow(PackageCatalog.Find("Sql")!, "", navigate),
            new OverviewRow(PackageCatalog.Find("SqlServer")!, "", navigate),
            new OverviewRow(PackageCatalog.Find("PostgreSql")!, "", navigate),
            new OverviewRow(PackageCatalog.Find("MySql")!, "", navigate)
        ]);
        Composition = new OverviewGroup("COMPOSITION, OBSERVABILITY & RUNTIME", "6 packages",
        [
            new OverviewRow(PackageCatalog.Find("Pipeline")!, "", navigate),
            new OverviewRow(PackageCatalog.Find("Polly")!, "", navigate),
            new OverviewRow(PackageCatalog.Find("Diagnostics")!, "", navigate),
            new OverviewRow(PackageCatalog.Find("OpenTelemetry")!, "", navigate),
            new OverviewRow(PackageCatalog.Find("Hosting")!, "", navigate),
            new OverviewRow(PackageCatalog.Find("Testing")!, "", navigate)
        ]);
    }

    public ICommand OpenCoreCommand { get; }
    public OverviewGroup DataIo { get; }
    public OverviewGroup Databases { get; }
    public OverviewGroup Composition { get; }
    public IReadOnlyList<string> CorePresets { get; } = ["Retry storm (120 items)", "AIMD (1-16 workers)", "Circuit breaker"];
    public IReadOnlyList<string> CoreScenarioChips { get; } = ["Retry storm (120 items)", "AIMD (1-16 workers)", "Circuit breaker"];
}
