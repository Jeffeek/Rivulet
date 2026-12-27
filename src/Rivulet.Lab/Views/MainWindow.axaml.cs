using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rivulet.Lab.Controls;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Views;

/// <summary>Selects the single nav-item/nav-header template definitions by item type.</summary>
internal sealed class NavTemplateSelector : IDataTemplate
{
    public IDataTemplate? ItemTemplate { get; init; }
    public IDataTemplate? HeaderTemplate { get; init; }

    public bool Match(object? data) => data is NavItemViewModel or NavHeaderViewModel;

    public Control? Build(object? param) =>
        (param is NavHeaderViewModel ? HeaderTemplate : ItemTemplate)?.Build(param);
}

public sealed partial class MainWindow : Window
{
    private readonly ShellViewModel _vm = new();
    private readonly ObservableCollection<NavItemViewModel> _jumpResults = [];

    public MainWindow()
    {
        InitializeComponent();
        using (var iconStream = AssetLoader.Open(new Uri("avares://Rivulet.Lab/Assets/AppIcon.png")))
            Icon = new WindowIcon(iconStream);
        DataContext = _vm;

        NavItems.ItemTemplate = new NavTemplateSelector
        {
            ItemTemplate = Resources["NavItemTemplate"] as IDataTemplate,
            HeaderTemplate = Resources["NavHeaderTemplate"] as IDataTemplate
        };

        JumpList.ItemsSource = _jumpResults;
        JumpFilter.TextChanged += (_, _) =>
        {
            if (JumpOverlay.IsVisible) UpdateJumpResults();
        };
        JumpOverlay.PointerPressed += (_, e) =>
        {
            if (ReferenceEquals(e.Source, JumpOverlay)) CloseJumpPalette();
        };

        ApplyDensity();
        ApplyMotion();
        _vm.PropertyChanged += OnVmPropertyChanged;
        AppearanceService.Instance.Changed += ApplyAppearance;
        Closed += OnClosed;
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        KeyDown += OnKeyDown;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        AppearanceService.Instance.Attach(this.GetPlatformSettings() ?? Application.Current?.PlatformSettings);
        ApplyAppearance();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        AppearanceService.Instance.Changed -= ApplyAppearance;
        AppearanceService.Instance.Attach(null);
        _vm.Deactivate();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.CurrentPage))
            Dispatcher.UIThread.Post(AnimatePageIn, DispatcherPriority.Loaded);
    }

    private void AnimatePageIn()
    {
        if (PageHost is null) return;

        foreach (var tb in PageHost.GetVisualDescendants().OfType<TextBlock>().Where(static tb => tb.Classes.Contains("value")))
            Motion.SetFlashOnChange(tb, true);

        if (!MotionService.Enabled)
        {
            MotionService.Reset(PageHost);
            return;
        }

        MotionService.PlayEnter(PageHost, offsetY: 8, durationMs: MotionService.PageEnterMs);
    }

    private void ToggleJumpPalette()
    {
        if (JumpOverlay.IsVisible) CloseJumpPalette();
        else OpenJumpPalette();
    }

    private void OpenJumpPalette()
    {
        JumpFilter.Text = string.Empty;
        UpdateJumpResults();
        JumpOverlay.IsVisible = true;
        JumpFilter.Focus();
    }

    private void CloseJumpPalette()
    {
        JumpOverlay.IsVisible = false;
        _jumpResults.Clear();
        JumpList.SelectedIndex = -1;
        FocusManager.Focus(null);
    }

    private void UpdateJumpResults()
    {
        var query = JumpFilter.Text?.Trim() ?? string.Empty;
        _jumpResults.Clear();
        foreach (var entry in _vm.NavEntries.OfType<NavItemViewModel>().Append(_vm.AppearanceEntry).Where(entry => query.Length == 0 ||
                     entry.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                     entry.Key.Contains(query, StringComparison.OrdinalIgnoreCase)))
            _jumpResults.Add(entry);

        JumpList.SelectedIndex = _jumpResults.Count > 0 ? 0 : -1;
    }

    private void HandleJumpKey(KeyEventArgs e)
    {
        // ReSharper disable once SwitchStatementHandlesSomeKnownEnumValuesWithDefault
        switch (e.Key)
        {
            case Key.Escape:
                CloseJumpPalette();
                e.Handled = true;
                return;
            case Key.Enter:
                var selected = JumpList.SelectedItem as NavItemViewModel ?? _jumpResults.FirstOrDefault();
                if (selected is not null)
                {
                    CloseJumpPalette();
                    _vm.Navigate(selected.Key);
                }

                e.Handled = true;
                return;
            case Key.Up:
            case Key.Down:
                if (_jumpResults.Count == 0)
                {
                    e.Handled = true;
                    return;
                }

                var index = JumpList.SelectedIndex;
                if (e.Key == Key.Up) index = index <= 0 ? _jumpResults.Count - 1 : index - 1;
                else index = index < 0 || index >= _jumpResults.Count - 1 ? 0 : index + 1;
                JumpList.SelectedIndex = index;
                JumpList.ScrollIntoView(index);
                e.Handled = true;
                return;
            default:
                return;
        }
    }

    /// <summary>Chord shortcuts that must win over focused controls (buttons handle plain Enter/Space themselves).</summary>
    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        var modifiers = e.KeyModifiers;
        if (modifiers == KeyModifiers.Control && e.Key == Key.P)
        {
            ToggleJumpPalette();
            e.Handled = true;
            return;
        }

        if (JumpOverlay.IsVisible)
        {
            HandleJumpKey(e);
            return;
        }

        if (modifiers == KeyModifiers.Control && e.Key == Key.Enter && _vm.CurrentPage is DemoViewModelBase demo)
        {
            demo.PrimaryActionCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (modifiers != KeyModifiers.Control || e.Key != Key.R || _vm.CurrentPage is not AppearanceViewModel appearance)
            return;

        appearance.ResetToDefaultsCommand.Execute(null);
        e.Handled = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (JumpOverlay.IsVisible) return;

        var focused = e.Source as IInputElement ?? FocusManager.GetFocusedElement();
        var modifiers = e.KeyModifiers;

        if (_vm.CurrentPage is DemoViewModelBase vm)
        {
            // ReSharper disable once SwitchStatementMissingSomeEnumCasesNoDefault
            switch (e.Key)
            {
                case Key.Escape when modifiers == KeyModifiers.None && vm.IsRunning:
                    vm.Stop();
                    e.Handled = true;
                break;
                case Key.Space when modifiers == KeyModifiers.None && vm.IsRunning && !ConsumesKey(focused):
                    vm.PauseActionCommand.Execute(null);
                    e.Handled = true;
                break;
                case Key.R when modifiers == KeyModifiers.None && !IsTextEntry(focused):
                    vm.ResetCommand.Execute(null);
                    e.Handled = true;
                break;
            }

            return;
        }

        if (_vm.CurrentPage is not OverviewViewModel overview ||
            e.Key != Key.Enter || modifiers != KeyModifiers.None ||
            IsTextEntry(focused) || ConsumesKey(focused))
            return;

        overview.OpenCoreCommand.Execute(null);
        e.Handled = true;
    }

    private void ApplyDensity() =>
        Classes.Set("compact", AppearanceService.Instance.Settings.Density == Density.Compact);

    private void ApplyAppearance()
    {
        ApplyDensity();
        ApplyMotion();
    }

    private void ApplyMotion()
    {
        var enabled = AppearanceService.Instance.AnimationsEnabled;
        Classes.Set("motion", enabled);
        if (!enabled && PageHost is not null) MotionService.Reset(PageHost);
    }

    private static bool IsTextEntry(IInputElement? focused) =>
        HasAncestor<TextBox>(focused) || HasAncestor<NumericUpDown>(focused) || HasAncestor<ComboBox>(focused);

    private static bool ConsumesKey(IInputElement? focused) =>
        IsTextEntry(focused) || HasAncestor<Button>(focused) || HasAncestor<ToggleSwitch>(focused) ||
        HasAncestor<CheckBox>(focused) || HasAncestor<RadioButton>(focused) || HasAncestor<ListBoxItem>(focused);

    private static bool HasAncestor<T>(IInputElement? element)
        where T : Control
    {
        for (var visual = element as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is T)
                return true;
        }

        return element is T;
    }
}
