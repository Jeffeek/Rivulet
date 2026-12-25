using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Rivulet.Lab.Services;

namespace Rivulet.Lab;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        AppearanceService.Instance.Load();
        AppearanceService.Instance.Apply();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new Views.MainWindow();
            AppearanceService.Instance.Changed += window.ApplyAppearance;
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) => window.Deactivate();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
