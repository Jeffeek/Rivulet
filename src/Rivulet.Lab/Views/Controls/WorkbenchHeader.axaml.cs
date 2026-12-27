using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using Rivulet.Lab.Services;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Views.Controls;

public sealed partial class WorkbenchHeader : UserControl
{
    private DemoViewModelBase? _vm;

    public WorkbenchHeader()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += (_, _) => Detach();
        AttachedToVisualTree += (_, _) => Attach();
    }

    private void Attach()
    {
        if (_vm is not null) return;

        _vm = DataContext as DemoViewModelBase;
        if (_vm is not null) _vm.PropertyChanged += OnVmPropertyChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        Detach();
        Attach();
    }

    private void Detach()
    {
        if (_vm is null) return;

        _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = null;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!MotionService.Enabled) return;

        switch (e.PropertyName)
        {
            case nameof(DemoViewModelBase.IsRunning):
            {
                MotionService.PulseOnce(PrimaryButton, 0, MotionService.HeaderPulseMs);
                if (_vm?.IsRunning == true)
                {
                    Dispatcher.UIThread.Post(() =>
                        {
                            if (_vm?.IsRunning == true)
                                MotionService.PlayEnter(StatePill, offsetY: 4, durationMs: MotionService.HeaderPulseMs);
                        },
                        DispatcherPriority.Background);
                }

                break;
            }
            case nameof(DemoViewModelBase.IsPaused):
                MotionService.PulseOnce(PauseButton, 0, MotionService.HeaderPulseMs);
            break;
        }
    }
}
