using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Views;

public sealed partial class PipelineView : UserControl
{
    private const double StageCardWidth = 172;
    private const double StageArrowWidth = 34;
    private const double StageItemSpacing = 4;

    private PipelineViewModel? _vm;
    private bool _attached;
    private bool _subscribed;

    public PipelineView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) =>
        {
            _attached = true;
            Subscribe();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _attached = false;
            Unsubscribe();
        };
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        Unsubscribe();
        _vm = DataContext as PipelineViewModel;
        if (_attached) Subscribe();
    }

    private void Subscribe()
    {
        if (_vm is null || _subscribed) return;

        _subscribed = true;
        _vm.Stages.CollectionChanged += OnStagesChanged;
        _vm.PropertyChanged += OnVmPropertyChanged;
        ScrollToSelectedStage();
    }

    private void Unsubscribe()
    {
        if (_vm is null || !_subscribed) return;

        _subscribed = false;
        _vm.Stages.CollectionChanged -= OnStagesChanged;
        _vm.PropertyChanged -= OnVmPropertyChanged;
    }

    private void OnStagesChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScrollToSelectedStage();

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PipelineViewModel.SelectedStageName))
            ScrollToSelectedStage();
    }

    private void ScrollToSelectedStage() => Dispatcher.UIThread.Post(ScrollToSelectedStageCore, DispatcherPriority.Loaded);

    private void ScrollToSelectedStageCore()
    {
        if (_vm is null || _vm.Stages.Count == 0) return;

        var selectedIndex = 0;
        for (var i = 0; i < _vm.Stages.Count; i++)
        {
            if (_vm.Stages[i].Name != _vm.SelectedStageName)
                continue;

            selectedIndex = i;
            break;
        }

        var viewport = StageFlowScroll.Viewport.Width;
        var extent = StageFlowScroll.Extent.Width;
        var maxOffset = Math.Max(0, extent - viewport);
        if (maxOffset <= 0)
        {
            StageFlowScroll.Offset = new Vector(0, 0);
            return;
        }

        const double pitch = StageCardWidth + StageArrowWidth + StageItemSpacing;
        var cardStart = selectedIndex * pitch;
        var target = cardStart + (StageCardWidth / 2.0) - (viewport / 2.0);
        StageFlowScroll.Offset = new Vector(Math.Clamp(target, 0, maxOffset), 0);
    }
}
