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

public partial class MainWindow : Window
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

        MotionService.PlayEnter(PageHost, offsetY: 8, durationMs: 160);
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
            case Key.None:
            case Key.Cancel:
            case Key.Back:
            case Key.Tab:
            case Key.LineFeed:
            case Key.Clear:
            case Key.Pause:
            case Key.CapsLock:
            case Key.HangulMode:
            case Key.JunjaMode:
            case Key.FinalMode:
            case Key.KanjiMode:
            case Key.ImeConvert:
            case Key.ImeNonConvert:
            case Key.ImeAccept:
            case Key.ImeModeChange:
            case Key.Space:
            case Key.PageUp:
            case Key.PageDown:
            case Key.End:
            case Key.Home:
            case Key.Left:
            case Key.Right:
            case Key.Select:
            case Key.Print:
            case Key.Execute:
            case Key.Snapshot:
            case Key.Insert:
            case Key.Delete:
            case Key.Help:
            case Key.D0:
            case Key.D1:
            case Key.D2:
            case Key.D3:
            case Key.D4:
            case Key.D5:
            case Key.D6:
            case Key.D7:
            case Key.D8:
            case Key.D9:
            case Key.A:
            case Key.B:
            case Key.C:
            case Key.D:
            case Key.E:
            case Key.F:
            case Key.G:
            case Key.H:
            case Key.I:
            case Key.J:
            case Key.K:
            case Key.L:
            case Key.M:
            case Key.N:
            case Key.O:
            case Key.P:
            case Key.Q:
            case Key.R:
            case Key.S:
            case Key.T:
            case Key.U:
            case Key.V:
            case Key.W:
            case Key.X:
            case Key.Y:
            case Key.Z:
            case Key.LWin:
            case Key.RWin:
            case Key.Apps:
            case Key.Sleep:
            case Key.NumPad0:
            case Key.NumPad1:
            case Key.NumPad2:
            case Key.NumPad3:
            case Key.NumPad4:
            case Key.NumPad5:
            case Key.NumPad6:
            case Key.NumPad7:
            case Key.NumPad8:
            case Key.NumPad9:
            case Key.Multiply:
            case Key.Add:
            case Key.Separator:
            case Key.Subtract:
            case Key.Decimal:
            case Key.Divide:
            case Key.F1:
            case Key.F2:
            case Key.F3:
            case Key.F4:
            case Key.F5:
            case Key.F6:
            case Key.F7:
            case Key.F8:
            case Key.F9:
            case Key.F10:
            case Key.F11:
            case Key.F12:
            case Key.F13:
            case Key.F14:
            case Key.F15:
            case Key.F16:
            case Key.F17:
            case Key.F18:
            case Key.F19:
            case Key.F20:
            case Key.F21:
            case Key.F22:
            case Key.F23:
            case Key.F24:
            case Key.NumLock:
            case Key.Scroll:
            case Key.LeftShift:
            case Key.RightShift:
            case Key.LeftCtrl:
            case Key.RightCtrl:
            case Key.LeftAlt:
            case Key.RightAlt:
            case Key.BrowserBack:
            case Key.BrowserForward:
            case Key.BrowserRefresh:
            case Key.BrowserStop:
            case Key.BrowserSearch:
            case Key.BrowserFavorites:
            case Key.BrowserHome:
            case Key.VolumeMute:
            case Key.VolumeDown:
            case Key.VolumeUp:
            case Key.MediaNextTrack:
            case Key.MediaPreviousTrack:
            case Key.MediaStop:
            case Key.MediaPlayPause:
            case Key.LaunchMail:
            case Key.SelectMedia:
            case Key.LaunchApplication1:
            case Key.LaunchApplication2:
            case Key.OemSemicolon:
            case Key.OemPlus:
            case Key.OemComma:
            case Key.OemMinus:
            case Key.OemPeriod:
            case Key.OemQuestion:
            case Key.OemTilde:
            case Key.AbntC1:
            case Key.AbntC2:
            case Key.OemOpenBrackets:
            case Key.OemPipe:
            case Key.OemCloseBrackets:
            case Key.OemQuotes:
            case Key.Oem8:
            case Key.OemBackslash:
            case Key.ImeProcessed:
            case Key.System:
            case Key.OemAttn:
            case Key.OemFinish:
            case Key.DbeHiragana:
            case Key.DbeSbcsChar:
            case Key.DbeDbcsChar:
            case Key.OemBackTab:
            case Key.DbeNoRoman:
            case Key.CrSel:
            case Key.ExSel:
            case Key.EraseEof:
            case Key.Play:
            case Key.DbeNoCodeInput:
            case Key.NoName:
            case Key.DbeEnterDialogConversionMode:
            case Key.OemClear:
            case Key.DeadCharProcessed:
            case Key.FnLeftArrow:
            case Key.FnRightArrow:
            case Key.FnUpArrow:
            case Key.FnDownArrow:
            case Key.MediaHome:
            case Key.MediaChannelList:
            case Key.MediaChannelRaise:
            case Key.MediaChannelLower:
            case Key.MediaRecord:
            case Key.MediaRed:
            case Key.MediaGreen:
            case Key.MediaYellow:
            case Key.MediaBlue:
            case Key.MediaMenu:
            case Key.MediaMore:
            case Key.MediaOption:
            case Key.MediaInfo:
            case Key.MediaSearch:
            case Key.MediaSubtitle:
            case Key.MediaTvGuide:
            case Key.MediaPreviousChannel:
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
                case Key.None:
                case Key.Cancel:
                case Key.Back:
                case Key.Tab:
                case Key.LineFeed:
                case Key.Clear:
                case Key.Return:
                case Key.Pause:
                case Key.CapsLock:
                case Key.HangulMode:
                case Key.JunjaMode:
                case Key.FinalMode:
                case Key.KanjiMode:
                case Key.ImeConvert:
                case Key.ImeNonConvert:
                case Key.ImeAccept:
                case Key.ImeModeChange:
                case Key.PageUp:
                case Key.PageDown:
                case Key.End:
                case Key.Home:
                case Key.Left:
                case Key.Up:
                case Key.Right:
                case Key.Down:
                case Key.Select:
                case Key.Print:
                case Key.Execute:
                case Key.Snapshot:
                case Key.Insert:
                case Key.Delete:
                case Key.Help:
                case Key.D0:
                case Key.D1:
                case Key.D2:
                case Key.D3:
                case Key.D4:
                case Key.D5:
                case Key.D6:
                case Key.D7:
                case Key.D8:
                case Key.D9:
                case Key.A:
                case Key.B:
                case Key.C:
                case Key.D:
                case Key.E:
                case Key.F:
                case Key.G:
                case Key.H:
                case Key.I:
                case Key.J:
                case Key.K:
                case Key.L:
                case Key.M:
                case Key.N:
                case Key.O:
                case Key.P:
                case Key.Q:
                case Key.S:
                case Key.T:
                case Key.U:
                case Key.V:
                case Key.W:
                case Key.X:
                case Key.Y:
                case Key.Z:
                case Key.LWin:
                case Key.RWin:
                case Key.Apps:
                case Key.Sleep:
                case Key.NumPad0:
                case Key.NumPad1:
                case Key.NumPad2:
                case Key.NumPad3:
                case Key.NumPad4:
                case Key.NumPad5:
                case Key.NumPad6:
                case Key.NumPad7:
                case Key.NumPad8:
                case Key.NumPad9:
                case Key.Multiply:
                case Key.Add:
                case Key.Separator:
                case Key.Subtract:
                case Key.Decimal:
                case Key.Divide:
                case Key.F1:
                case Key.F2:
                case Key.F3:
                case Key.F4:
                case Key.F5:
                case Key.F6:
                case Key.F7:
                case Key.F8:
                case Key.F9:
                case Key.F10:
                case Key.F11:
                case Key.F12:
                case Key.F13:
                case Key.F14:
                case Key.F15:
                case Key.F16:
                case Key.F17:
                case Key.F18:
                case Key.F19:
                case Key.F20:
                case Key.F21:
                case Key.F22:
                case Key.F23:
                case Key.F24:
                case Key.NumLock:
                case Key.Scroll:
                case Key.LeftShift:
                case Key.RightShift:
                case Key.LeftCtrl:
                case Key.RightCtrl:
                case Key.LeftAlt:
                case Key.RightAlt:
                case Key.BrowserBack:
                case Key.BrowserForward:
                case Key.BrowserRefresh:
                case Key.BrowserStop:
                case Key.BrowserSearch:
                case Key.BrowserFavorites:
                case Key.BrowserHome:
                case Key.VolumeMute:
                case Key.VolumeDown:
                case Key.VolumeUp:
                case Key.MediaNextTrack:
                case Key.MediaPreviousTrack:
                case Key.MediaStop:
                case Key.MediaPlayPause:
                case Key.LaunchMail:
                case Key.SelectMedia:
                case Key.LaunchApplication1:
                case Key.LaunchApplication2:
                case Key.OemSemicolon:
                case Key.OemPlus:
                case Key.OemComma:
                case Key.OemMinus:
                case Key.OemPeriod:
                case Key.OemQuestion:
                case Key.OemTilde:
                case Key.AbntC1:
                case Key.AbntC2:
                case Key.OemOpenBrackets:
                case Key.OemPipe:
                case Key.OemCloseBrackets:
                case Key.OemQuotes:
                case Key.Oem8:
                case Key.OemBackslash:
                case Key.ImeProcessed:
                case Key.System:
                case Key.OemAttn:
                case Key.OemFinish:
                case Key.DbeHiragana:
                case Key.DbeSbcsChar:
                case Key.DbeDbcsChar:
                case Key.OemBackTab:
                case Key.DbeNoRoman:
                case Key.CrSel:
                case Key.ExSel:
                case Key.EraseEof:
                case Key.Play:
                case Key.DbeNoCodeInput:
                case Key.NoName:
                case Key.DbeEnterDialogConversionMode:
                case Key.OemClear:
                case Key.DeadCharProcessed:
                case Key.FnLeftArrow:
                case Key.FnRightArrow:
                case Key.FnUpArrow:
                case Key.FnDownArrow:
                case Key.MediaHome:
                case Key.MediaChannelList:
                case Key.MediaChannelRaise:
                case Key.MediaChannelLower:
                case Key.MediaRecord:
                case Key.MediaRed:
                case Key.MediaGreen:
                case Key.MediaYellow:
                case Key.MediaBlue:
                case Key.MediaMenu:
                case Key.MediaMore:
                case Key.MediaOption:
                case Key.MediaInfo:
                case Key.MediaSearch:
                case Key.MediaSubtitle:
                case Key.MediaTvGuide:
                case Key.MediaPreviousChannel:
                break;
                default:
                    throw new ArgumentOutOfRangeException();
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
