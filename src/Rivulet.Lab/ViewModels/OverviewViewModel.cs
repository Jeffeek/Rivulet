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
    public OverviewViewModel(Action<string> navigate)
    {
        OpenCoreCommand = new RelayCommand(() => navigate("Core"));
        DataIo = CreateGroup("Data & I/O", navigate);
        Databases = CreateGroup("Databases", navigate);
        Composition = CreateGroup("Composition", navigate);
        Observability = CreateGroup("Observability", navigate);
        Runtime = CreateGroup("Runtime", navigate);

        var defaults = new ParallelOptionsRivulet();
        DefaultMaxDegreeText = defaults.MaxDegreeOfParallelism.ToString(CultureInfo.InvariantCulture);
        DefaultChannelCapacityText = defaults.ChannelCapacity.ToString(CultureInfo.InvariantCulture);
        DefaultErrorModeText = defaults.ErrorMode.ToString();
    }

    public ICommand OpenCoreCommand { get; }
    public OverviewGroup DataIo { get; }
    public OverviewGroup Databases { get; }
    public OverviewGroup Composition { get; }
    public OverviewGroup Observability { get; }
    public OverviewGroup Runtime { get; }

    // ReSharper disable MemberCanBeMadeStatic.Global
    public PackageInfo Core => PackageCatalog.Core;

    public IReadOnlyList<string> CoreScenarioChips => PackageCatalog.CoreScenarios;

    public string PackageCountText => CountText(PackageCatalog.All.Count, "package");
    public string ScenarioCountText => CountText(PackageCatalog.CoreScenarios.Count, "scenario");
    public string FrameworksText => PackageCatalog.SupportedFrameworksText;

    public string IntroText => string.Create(
        CultureInfo.InvariantCulture,
        $"Inspect bounded concurrency, retry backoff, circuit breaking, and backpressure across Rivulet {PackageCatalog.VersionLabel}.");

    // ReSharper restore MemberCanBeMadeStatic.Global

    public string DefaultMaxDegreeText { get; }
    public string DefaultChannelCapacityText { get; }
    public string DefaultErrorModeText { get; }

    private static OverviewGroup CreateGroup(string name, Action<string> navigate)
    {
        var group = PackageCatalog.Groups.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.Ordinal));
        var rows = group?.Packages.Select(p => new OverviewRow(p, navigate)).ToList() ?? [];
        return new OverviewGroup(name.ToUpperInvariant(), CountText(rows.Count, "package"), rows);
    }

    private static string CountText(int count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? "" : "s")}");
}
