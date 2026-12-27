using Avalonia.Media;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class NavViewModelsTests
{
    [Fact]
    public void NavHeader_ExposesTitle() => new NavHeaderViewModel("DATABASES").Title.ShouldBe("DATABASES");

    [Fact]
    public void NavItem_WithPackage_UsesPackageIconAndNavigatesToKey()
    {
        var visited = new List<string>();
        var item = new NavItemViewModel("Csv", "CSV", "Csv", null, visited.Add);

        item.Command.Execute(null);

        visited.ShouldBe(["Csv"]);
        item.Label.ShouldBe("CSV");
        item.PackageKey.ShouldBe("Csv");
        item.HasPackage.ShouldBeTrue();
        item.HasFallback.ShouldBeFalse();
    }

    [Fact]
    public Task NavItem_WithoutPackage_UsesFallbackIcon() => Ui.Run(static () =>
    {
        var icon = Geometry.Parse("M0 0h1v1z");

        var item = new NavItemViewModel("Overview", "Overview", null, icon, static _ => { });

        item.HasPackage.ShouldBeFalse();
        item.HasFallback.ShouldBeTrue();
        item.FallbackIcon.ShouldBeSameAs(icon);
    });

    [Fact]
    public void NavItem_IsSelected_RaisesPropertyChanged()
    {
        var item = new NavItemViewModel("Csv", "CSV", "Csv", null, static _ => { });
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.IsSelected = true;
        item.IsSelected = true;

        changed.ShouldBe([nameof(item.IsSelected)]);
    }
}
