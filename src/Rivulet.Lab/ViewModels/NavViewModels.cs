using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Rivulet.Lab.ViewModels;

public sealed class NavHeaderViewModel(string title) : ObservableObject
{
    public string Title { get; } = title;
}

public sealed partial class NavItemViewModel(string key,
    string label,
    string? packageKey,
    Geometry? fallbackIcon,
    Action<string> navigate
) : ObservableObject
{
    public string Key { get; } = key;
    public string Label { get; } = label;
    public string? PackageKey { get; } = packageKey;
    public Geometry? FallbackIcon { get; } = fallbackIcon;
    public bool HasPackage => PackageKey is not null;
    public bool HasFallback => PackageKey is null;
    public System.Windows.Input.ICommand Command { get; } = new CommunityToolkit.Mvvm.Input.RelayCommand(() => navigate(key));

    [ObservableProperty]
    private bool _isSelected;
}
