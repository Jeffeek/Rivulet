namespace Rivulet.Lab.ViewModels;

public sealed class PlaceholderViewModel(string key) : DemoViewModelBase
{
    public override string PackageKey => key;
    public override string PackageLabel => "Rivulet." + key;
    public override string ScreenTitle => key + " demo";
    public override string ScreenSubtitle => "This package demo is being built.";
}
