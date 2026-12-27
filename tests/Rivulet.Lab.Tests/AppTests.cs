using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;
using Rivulet.Lab.Views;

namespace Rivulet.Lab.Tests;

public sealed class AppTests
{
    [Fact]
    public Task Startup_AppliesThemeResources() => Ui.Run(static () =>
    {
        Application.Current.ShouldBeOfType<App>();
        Application.Current.Resources["PrimaryBrush"].ShouldBeOfType<SolidColorBrush>();
    });

    [Fact]
    public Task MainWindow_ShowsOverviewAndRendersFrame() => Ui.Run(static () =>
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        ((ShellViewModel)window.DataContext!).CurrentPage.ShouldBeOfType<OverviewViewModel>();
        window.CaptureRenderedFrame().ShouldNotBeNull();

        window.Close();
    });

    [Fact]
    public Task CoreRun_CompletesOnDispatcherTimer() => Ui.Run(static async () =>
    {
        var vm = new CoreViewModel();
        vm.PrimaryActionCommand.Execute(null);
        vm.IsRunning.ShouldBeTrue();

        await Ui.WaitUntil(() => !vm.IsRunning);

        vm.StateText.ShouldBe("Idle");
    });

    [Fact]
    public void Settings_AreRedirectedAwayFromUserProfile() =>
        AppearanceService.SettingsPath.ShouldStartWith(Path.GetTempPath());
}
