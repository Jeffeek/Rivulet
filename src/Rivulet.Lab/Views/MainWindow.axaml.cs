using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rivulet.Lab.Controls;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Views;

public partial class MainWindow : Window
{
    private readonly ShellViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        using (var iconStream = AssetLoader.Open(new Uri("avares://Rivulet.Lab/Assets/AppIcon.png")))
            Icon = new WindowIcon(iconStream);
        DataContext = _vm;
        ApplyDensity();
        ApplyMotion();
        _vm.PropertyChanged += OnVmPropertyChanged;
        Closed += (_, _) => _vm.Deactivate();
        KeyDown += OnKeyDown;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.CurrentPage))
            Dispatcher.UIThread.Post(AnimatePageIn, DispatcherPriority.Loaded);
    }

    private void AnimatePageIn()
    {
        if (PageHost is null) return;
        foreach (var tb in PageHost.GetVisualDescendants().OfType<TextBlock>())
        {
            if (tb.Classes.Contains("value")) Motion.SetFlashOnChange(tb, true);
        }
        if (!MotionService.Enabled)
        {
            PageHost.Opacity = 1;
            if (PageHost.RenderTransform is TranslateTransform tt) tt.Y = 0;
            return;
        }
        MotionService.PlayEnter(PageHost, offsetY: 8, durationMs: 160);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var focusedIsText = FocusManager?.GetFocusedElement() is TextBox;
        if (_vm.CurrentPage is DemoViewModelBase vm && !focusedIsText)
        {
            if (e.Key == Key.Escape && vm.IsRunning)
            {
                vm.Stop();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                vm.PrimaryActionCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Space && vm.IsRunning)
            {
                vm.PauseActionCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.R && e.KeyModifiers == KeyModifiers.None)
            {
                vm.ResetCommand.Execute(null);
                e.Handled = true;
            }
        }
        else if (_vm.CurrentPage is AppearanceViewModel appearance && e.Key == Key.R && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            appearance.ResetToDefaultsCommand.Execute(null);
            e.Handled = true;
        }
    }

    public void Deactivate() => _vm.Deactivate();

    public void ApplyDensity() =>
        Classes.Set("compact", AppearanceService.Instance.Settings.Density == Density.Compact);

    public void ApplyAppearance()
    {
        ApplyDensity();
        ApplyMotion();
    }

    private void ApplyMotion()
    {
        var enabled = AppearanceService.Instance.AnimationsEnabled;
        Classes.Set("motion", enabled);
        if (!enabled && PageHost is not null)
        {
            PageHost.Opacity = 1;
            if (PageHost.RenderTransform is TranslateTransform tt) tt.Y = 0;
        }
    }
}
