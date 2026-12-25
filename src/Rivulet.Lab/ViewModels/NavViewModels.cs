using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Rivulet.Lab.ViewModels;

public sealed class NavHeaderViewModel(string title) : ObservableObject
{
    public string Title { get; } = title;
}

public partial class NavItemViewModel : ObservableObject
{
    public NavItemViewModel(string key, string label, string? packageKey, Geometry? fallbackIcon, Action<string> navigate)
    {
        Key = key;
        Label = label;
        PackageKey = packageKey;
        FallbackIcon = fallbackIcon;
        Command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => navigate(key));
    }

    public string Key { get; }
    public string Label { get; }
    public string? PackageKey { get; }
    public Geometry? FallbackIcon { get; }
    public bool HasPackage => PackageKey is not null;
    public bool HasFallback => PackageKey is null;
    public System.Windows.Input.ICommand Command { get; }

    [ObservableProperty]
    private bool _isSelected;
}
