using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.Models;

public sealed class PackageCatalogTests
{
    [Fact]
    public void Packages_HaveUniqueKeysNamesAndCompleteText()
    {
        PackageCatalog.All.Select(static p => p.Key.ToUpperInvariant()).ShouldBeUnique();
        PackageCatalog.All.Select(static p => p.PackageName).ShouldBeUnique();
        PackageCatalog.All.ShouldContain(PackageCatalog.Core);
        foreach (var p in PackageCatalog.All)
        {
            p.PackageName.ShouldStartWith("Rivulet.");
            new[] { p.Key, p.NavLabel, p.Title, p.Description, p.Group }.ShouldAllBe(static s => !string.IsNullOrWhiteSpace(s));
        }
    }

    [Fact]
    public void Groups_ContainEveryNonCorePackageExactlyOnce()
    {
        PackageCatalog.Groups.Select(static g => g.Name).ShouldBeUnique();
        PackageCatalog.Groups.SelectMany(static g => g.Packages).ShouldBe(PackageCatalog.All.Where(static p => p != PackageCatalog.Core), true);
        foreach (var group in PackageCatalog.Groups)
            group.Packages.ShouldAllBe(p => p.Group == group.Name);
    }

    [Fact]
    public Task EveryPackage_HasAnIconAndAScreen() => Ui.Run(static () =>
    {
        var shell = new ShellViewModel();
        try
        {
            foreach (var package in PackageCatalog.All)
            {
                VectorAsset.Load(package.Key, 16).ShouldNotBeNull(package.Key);

                shell.Navigate(package.Key);

                shell.CurrentPage.ShouldBeAssignableTo<DemoViewModelBase>().ShouldNotBeNull().PackageKey.ShouldBe(package.Key);
            }
        }
        finally
        {
            shell.Deactivate();
        }
    });

    [Fact]
    public void Find_IgnoresCaseAndReturnsNullForUnknownKeys()
    {
        PackageCatalog.Find("sqlserver").ShouldNotBeNull().PackageName.ShouldBe("Rivulet.Sql.SqlServer");
        PackageCatalog.Find("nope").ShouldBeNull();
    }

    [
        Theory,
        InlineData("1.2.3+abc123", "1.2.3"),
        InlineData("1.2.3-beta.1", "1.2.3-beta.1"),
        InlineData(" ", ""),
        InlineData(null, "")
    ]
    public void TrimVersion_DropsBuildMetadata(string? informational, string expected) =>
        PackageCatalog.TrimVersion(informational).ShouldBe(expected);

    [Fact]
    public void Labels_DescribeTheReferencedLibrary()
    {
        PackageCatalog.VersionLabel.ShouldMatch(@"^v\d+\.\d+\.\d+[^+]*$");
        PackageCatalog.SupportedFrameworksText.Split(" / ").ShouldAllBe(static f => f.StartsWith("net", StringComparison.Ordinal));
        PackageCatalog.CoreScenarios.ShouldNotBeEmpty();
        PackageCatalog.CoreScenarios.ShouldBeUnique();
    }
}
