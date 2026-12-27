using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rivulet.Lab.Controls;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;
using Rivulet.Lab.Views;

namespace Rivulet.Lab.Tests.Views;

public sealed class MainWindowTests
{
    private static Task WithWindow(Action<MainWindow, ShellViewModel> body) => Ui.Run(() =>
    {
        Ui.DisableMotion();
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            body(window, (ShellViewModel)window.DataContext!);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    });

    private static void Press(TopLevel window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static Border Overlay(Control window) => window.FindControl<Border>("JumpOverlay")!;

    private static ListBox JumpList(Control window) => window.FindControl<ListBox>("JumpList")!;

    private static TextBox JumpFilter(Control window) => window.FindControl<TextBox>("JumpFilter")!;

    private static ContentControl PageHost(Control window) => window.FindControl<ContentControl>("PageHost")!;

    private static IEnumerable<string> JumpKeys(Control window) =>
        JumpList(window).Items.Cast<NavItemViewModel>().Select(static e => e.Key).ToArray();

    private static void Filter(Control window, string query)
    {
        JumpFilter(window).Text = query;
        Dispatcher.UIThread.RunJobs();
    }

    private static CoreViewModel StartCoreRun(ShellViewModel shell)
    {
        shell.Navigate("Core");
        Dispatcher.UIThread.RunJobs();
        var core = (CoreViewModel)shell.CurrentPage!;
        core.PrimaryActionCommand.Execute(null);
        core.IsRunning.ShouldBeTrue();
        return core;
    }

    private static void FocusPageTextEntry(Control window)
    {
        var host = new TextBox();
        PageHost(window).Content = host;
        Dispatcher.UIThread.RunJobs();
        host.Focus().ShouldBeTrue();
    }

    [Fact]
    public Task Sidebar_RendersHeaderAndItemTemplates() => WithWindow(static (window, shell) =>
    {
        var items = window.FindControl<ItemsControl>("NavItems")!;

        var buttons = items.GetVisualDescendants().OfType<Button>().Where(static b => b.Classes.Contains("nav")).ToList();
        var headers = items.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.Classes.Contains("eyebrow")).ToList();

        buttons.Count.ShouldBe(shell.NavEntries.OfType<NavItemViewModel>().Count());
        headers.Select(static h => h.Text).ShouldBe(shell.NavEntries.OfType<NavHeaderViewModel>().Select(static h => h.Title));
        buttons.Where(static b => b.Classes.Contains("selected")).ShouldHaveSingleItem()
            .DataContext.ShouldBeSameAs(shell.NavEntries[0]);
        window.Icon.ShouldNotBeNull();
    });

    [Fact]
    public Task NavTemplateSelector_PicksTemplateByItemType() => Ui.Run(static () =>
    {
        var selector = new NavTemplateSelector
        {
            ItemTemplate = new FuncDataTemplate<object>(static (_, _) => new Button()),
            HeaderTemplate = new FuncDataTemplate<object>(static (_, _) => new TextBlock())
        };
        var header = new NavHeaderViewModel("H");
        var item = new NavItemViewModel("Csv", "CSV", "Csv", null, static _ => { });

        selector.Match(header).ShouldBeTrue();
        selector.Match(item).ShouldBeTrue();
        selector.Match("text").ShouldBeFalse();
        selector.Match(null).ShouldBeFalse();
        selector.Build(header).ShouldBeOfType<TextBlock>();
        selector.Build(item).ShouldBeOfType<Button>();
        new NavTemplateSelector().Build(item).ShouldBeNull();
    });

    [Fact]
    public Task AppearanceChanges_ToggleDensityAndMotionClassesUntilClosed() => Ui.Run(static () =>
    {
        AppearanceService.Instance.Update(static s => s.Density = Density.Compact);
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        window.Classes.ShouldContain("compact");
        window.Classes.ShouldContain("motion");

        PageHost(window).Opacity = 0.5;
        Ui.DisableMotion();
        window.Classes.ShouldNotContain("motion");
        PageHost(window).Opacity.ShouldBe(1);

        AppearanceService.Instance.Update(static s => s.Density = Density.Comfortable);
        window.Classes.ShouldNotContain("compact");

        window.Close();
        AppearanceService.Instance.Update(static s => s.Density = Density.Compact);

        window.Classes.ShouldNotContain("compact");
    });

    [Fact]
    public Task Close_DeactivatesShell() => Ui.Run(static () =>
    {
        var window = new MainWindow();
        window.Show();
        var shell = (ShellViewModel)window.DataContext!;
        shell.Navigate("Appearance");
        Dispatcher.UIThread.RunJobs();
        var appearance = (AppearanceViewModel)shell.CurrentPage!;

        window.Close();
        AppearanceService.Instance.Update(static s => s.Density = Density.Compact);

        appearance.Density.ShouldBe(Density.Comfortable);
    });

    [Fact]
    public Task PageChange_MotionDisabled_RestoresPageAndMarksValueTexts() => WithWindow(static (window, shell) =>
    {
        PageHost(window).Opacity = 0.3;

        shell.Navigate("Core");
        Dispatcher.UIThread.RunJobs();

        PageHost(window).Opacity.ShouldBe(1);
        PageHost(window).RenderTransform.ShouldBeNull();
        var values = PageHost(window).GetVisualDescendants().OfType<TextBlock>().Where(static t => t.Classes.Contains("value")).ToList();
        values.ShouldNotBeEmpty();
        values.ShouldAllBe(static t => Motion.GetFlashOnChange(t));
    });

    [Fact]
    public Task PageChange_MotionEnabled_FadesPageBackIn() => Ui.Run(static async () =>
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var shell = (ShellViewModel)window.DataContext!;
            Dispatcher.UIThread.RunJobs();
            PageHost(window).Opacity = 0.3;

            shell.Navigate("Polly");
            Dispatcher.UIThread.RunJobs();

            // The enter animation attaches a slide transform and fades back to full opacity.
            PageHost(window).RenderTransform.ShouldBeOfType<TranslateTransform>();
            await Ui.WaitUntil(() => Math.Abs(PageHost(window).Opacity - 1) < 0.001);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task CtrlP_TogglesPaletteListingEveryScreen() => WithWindow(static (window, shell) =>
    {
        Press(window, Key.P, RawInputModifiers.Control);

        Overlay(window).IsVisible.ShouldBeTrue();
        JumpFilter(window).IsFocused.ShouldBeTrue();
        JumpKeys(window).ShouldBe(shell.NavEntries.OfType<NavItemViewModel>().Append(shell.AppearanceEntry).Select(static e => e.Key));
        JumpList(window).SelectedIndex.ShouldBe(0);

        Press(window, Key.P, RawInputModifiers.Control);

        Overlay(window).IsVisible.ShouldBeFalse();
        JumpList(window).ItemCount.ShouldBe(0);
    });

    [
        Theory,
        InlineData("sql", "Sql,SqlServer,PostgreSql,MySql"),
        InlineData("  POLLY ", "Polly"),
        InlineData("file i", "IO"),
        InlineData("opentelemetry", "OpenTelemetry"),
        InlineData("zzz", "")
    ]
    public Task Palette_Filter_MatchesLabelOrKey(string query, string expected) => WithWindow((window, _) =>
    {
        Press(window, Key.P, RawInputModifiers.Control);

        Filter(window, query);

        string.Join(",", JumpKeys(window)).ShouldBe(expected);
        JumpList(window).SelectedIndex.ShouldBe(expected.Length == 0 ? -1 : 0);
    });

    [Fact]
    public Task Palette_UpDown_MovesSelectionAndWraps() => WithWindow(static (window, _) =>
    {
        Press(window, Key.P, RawInputModifiers.Control);
        var list = JumpList(window);
        var last = list.ItemCount - 1;

        Press(window, Key.Down);
        list.SelectedIndex.ShouldBe(1);
        Press(window, Key.Up);
        list.SelectedIndex.ShouldBe(0);
        Press(window, Key.Up);
        list.SelectedIndex.ShouldBe(last);
        Press(window, Key.Down);
        list.SelectedIndex.ShouldBe(0);
    });

    [Fact]
    public Task Palette_WithoutResults_KeepsPageOnArrowsAndEnter() => WithWindow(static (window, shell) =>
    {
        var page = shell.CurrentPage;
        Press(window, Key.P, RawInputModifiers.Control);
        Filter(window, "zzz");

        Press(window, Key.Down);
        Press(window, Key.Up);
        Press(window, Key.Enter);

        Overlay(window).IsVisible.ShouldBeTrue();
        JumpList(window).SelectedIndex.ShouldBe(-1);
        shell.CurrentPage.ShouldBeSameAs(page);
    });

    [
        Theory,
        InlineData("polly", 0, typeof(PollyViewModel)),
        InlineData("", 1, typeof(CoreViewModel)),
        InlineData("appear", 0, typeof(AppearanceViewModel))
    ]
    public Task Palette_Enter_OpensSelectedScreen(string query, int downs, Type pageType) => WithWindow((window, shell) =>
    {
        Press(window, Key.P, RawInputModifiers.Control);
        Filter(window, query);
        for (var i = 0; i < downs; i++) Press(window, Key.Down);

        Press(window, Key.Enter);

        shell.CurrentPage.ShouldBeOfType(pageType);
        Overlay(window).IsVisible.ShouldBeFalse();
    });

    [Fact]
    public Task Palette_Escape_ClosesWithoutNavigating() => WithWindow(static (window, shell) =>
    {
        var page = shell.CurrentPage;
        Press(window, Key.P, RawInputModifiers.Control);

        Press(window, Key.Escape);

        Overlay(window).IsVisible.ShouldBeFalse();
        JumpFilter(window).IsFocused.ShouldBeFalse();
        shell.CurrentPage.ShouldBeSameAs(page);
    });

    [Fact]
    public Task Palette_ClickOnBackdrop_ClosesButClickOnCardDoesNot() => WithWindow(static (window, _) =>
    {
        Press(window, Key.P, RawInputModifiers.Control);
        var filter = JumpFilter(window);
        var inside = filter.TranslatePoint(new Point(filter.Bounds.Width / 2, filter.Bounds.Height / 2), window)!.Value;

        window.MouseDown(inside, MouseButton.Left);
        window.MouseUp(inside, MouseButton.Left);
        Overlay(window).IsVisible.ShouldBeTrue();

        window.MouseDown(new Point(5, 5), MouseButton.Left);
        window.MouseUp(new Point(5, 5), MouseButton.Left);

        Overlay(window).IsVisible.ShouldBeFalse();
    });

    [Fact]
    public Task Palette_Open_SuppressesScreenShortcuts() => WithWindow(static (window, shell) =>
    {
        shell.Navigate("Core");
        var core = (CoreViewModel)shell.CurrentPage!;
        core.Completed = 5;
        Press(window, Key.P, RawInputModifiers.Control);

        // Focus a list row: from the filter box, R would be ignored as typing anyway.
        JumpList(window).ContainerFromIndex(0).ShouldNotBeNull().Focus().ShouldBeTrue();
        Press(window, Key.R);
        core.Completed.ShouldBe(5);

        // Ctrl+Enter picks the palette entry instead of starting the demo.
        Press(window, Key.Enter, RawInputModifiers.Control);
        core.IsRunning.ShouldBeFalse();
    });

    [Fact]
    public Task CtrlEnter_TogglesDemoRunEvenFromTextEntry() => WithWindow(static (window, shell) =>
    {
        shell.Navigate("Core");
        var core = (CoreViewModel)shell.CurrentPage!;
        FocusPageTextEntry(window);

        Press(window, Key.Enter, RawInputModifiers.Control);
        core.IsRunning.ShouldBeTrue();

        Press(window, Key.Enter, RawInputModifiers.Control);
        core.IsRunning.ShouldBeFalse();
    });

    [
        Theory,
        InlineData("Overview"),
        InlineData("Appearance")
    ]
    public Task CtrlEnter_OutsideDemoScreens_DoesNotNavigate(string key) => WithWindow((window, shell) =>
    {
        shell.Navigate(key);
        var page = shell.CurrentPage;

        Press(window, Key.Enter, RawInputModifiers.Control);

        shell.CurrentPage.ShouldBeSameAs(page);
    });

    [Fact]
    public Task CtrlR_ResetsAppearanceOnlyOnAppearanceScreen() => WithWindow(static (window, shell) =>
    {
        AppearanceService.Instance.Update(static s => s.Density = Density.Compact);

        Press(window, Key.R, RawInputModifiers.Control);
        AppearanceService.Instance.Settings.Density.ShouldBe(Density.Compact);

        shell.Navigate("Appearance");
        Press(window, Key.R);
        AppearanceService.Instance.Settings.Density.ShouldBe(Density.Compact);

        Press(window, Key.R, RawInputModifiers.Control);
        AppearanceService.Instance.Settings.Density.ShouldBe(Density.Comfortable);
    });

    [Fact]
    public Task Escape_StopsRunningDemoOnlyWithoutModifiers() => WithWindow(static (window, shell) =>
    {
        var core = StartCoreRun(shell);

        Press(window, Key.Escape, RawInputModifiers.Shift);
        core.IsRunning.ShouldBeTrue();

        Press(window, Key.Escape);
        core.IsRunning.ShouldBeFalse();
    });

    [Fact]
    public Task Space_PausesAndResumesRunningDemo() => WithWindow(static (window, shell) =>
    {
        var core = StartCoreRun(shell);

        Press(window, Key.Space);
        core.IsPaused.ShouldBeTrue();

        Press(window, Key.Space);
        core.IsPaused.ShouldBeFalse();
        core.IsRunning.ShouldBeTrue();
        core.Stop();
    });

    [Fact]
    public Task Space_IdleDemoOrFocusedTextEntry_DoesNotPause() => WithWindow(static (window, shell) =>
    {
        shell.Navigate("Core");
        Press(window, Key.Space);
        ((CoreViewModel)shell.CurrentPage!).IsPaused.ShouldBeFalse();

        var core = StartCoreRun(shell);
        FocusPageTextEntry(window);
        Press(window, Key.Space);

        core.IsPaused.ShouldBeFalse();
        core.Stop();
    });

    [Fact]
    public Task R_ResetsDemoUnlessModifiedOrTyping() => WithWindow(static (window, shell) =>
    {
        shell.Navigate("Core");
        var core = (CoreViewModel)shell.CurrentPage!;
        core.Completed = 5;

        Press(window, Key.R, RawInputModifiers.Shift);
        core.Completed.ShouldBe(5);

        Press(window, Key.R);
        core.Completed.ShouldBe(0);

        core.Completed = 7;
        FocusPageTextEntry(window);
        Press(window, Key.R);

        core.Completed.ShouldBe(7);
    });

    [Fact]
    public Task Enter_OnOverview_OpensCore() => WithWindow(static (window, shell) =>
    {
        Press(window, Key.Enter, RawInputModifiers.Shift);
        shell.CurrentPage.ShouldBeOfType<OverviewViewModel>();

        Press(window, Key.Enter);

        shell.CurrentPage.ShouldBeOfType<CoreViewModel>();
    });

    [Fact]
    public Task Enter_OnOverviewWithTextEntryFocused_StaysOnOverview() => WithWindow(static (window, shell) =>
    {
        FocusPageTextEntry(window);

        Press(window, Key.Enter);

        shell.CurrentPage.ShouldBeOfType<OverviewViewModel>();
    });

    [Fact]
    public Task Enter_OnOverviewWithButtonFocused_ActivatesThatButtonInstead() => WithWindow(static (window, shell) =>
    {
        var csv = window.GetVisualDescendants().OfType<Button>()
            .Single(static b => b.DataContext is NavItemViewModel { Key: "Csv" } && b.Classes.Contains("nav"));
        csv.Focus().ShouldBeTrue();

        Press(window, Key.Enter);

        shell.CurrentPage.ShouldBeOfType<CsvViewModel>();
    });
}
