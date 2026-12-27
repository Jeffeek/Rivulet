using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Core;
using Rivulet.Lab.Models;

namespace Rivulet.Lab.ViewModels;

public sealed class OverviewRow
{
    public OverviewRow(PackageInfo info, Action<string> navigate)
    {
        Info = info;
        Command = new RelayCommand(() => navigate(info.Key));
    }

    public PackageInfo Info { get; }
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
    private static readonly ParallelOptionsRivulet Defaults = new();

    public OverviewViewModel(Action<string> navigate)
    {
        OpenCoreCommand = new RelayCommand(() => navigate("Core"));
        DataIo = CreateGroup("Data & I/O", navigate);
        Databases = CreateGroup("Databases", navigate);
        Composition = CreateGroup("Composition", navigate);
        Observability = CreateGroup("Observability", navigate);
        Runtime = CreateGroup("Runtime", navigate);
    }

    public ICommand OpenCoreCommand { get; }
    public OverviewGroup DataIo { get; }
    public OverviewGroup Databases { get; }
    public OverviewGroup Composition { get; }
    public OverviewGroup Observability { get; }
    public OverviewGroup Runtime { get; }

    public static PackageInfo Core => PackageCatalog.Core;

    public static IReadOnlyList<string> CoreScenarioChips => PackageCatalog.CoreScenarios;

    public static string PackageCountText => CountText(PackageCatalog.All.Count, "package");
    public static string ScenarioCountText => CountText(PackageCatalog.CoreScenarios.Count, "scenario");
    public static string FrameworksText => PackageCatalog.SupportedFrameworksText;

    public static string IntroText => string.Create(
        CultureInfo.InvariantCulture,
        $"Inspect bounded concurrency, retry backoff, circuit breaking, and backpressure across Rivulet {PackageCatalog.VersionLabel}.");

    public static string DefaultMaxDegreeText => Defaults.MaxDegreeOfParallelism.ToString(CultureInfo.InvariantCulture);
    public static string DefaultChannelCapacityText => Defaults.ChannelCapacity.ToString(CultureInfo.InvariantCulture);
    public static string DefaultErrorModeText => Defaults.ErrorMode.ToString();

    private static OverviewGroup CreateGroup(string name, Action<string> navigate)
    {
        var group = PackageCatalog.Groups.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.Ordinal));
        var rows = group?.Packages.Select(p => new OverviewRow(p, navigate)).ToList() ?? [];
        return new OverviewGroup(name.ToUpperInvariant(), CountText(rows.Count, "package"), rows);
    }

    private static string CountText(int count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? "" : "s")}");
}
