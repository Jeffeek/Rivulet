using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Rivulet.Lab.Models;

/// <summary>Shared state for file rows displayed in the CSV and IO workbenches.</summary>
public abstract partial class FileStateRow(string name) : ObservableObject
{
    [ObservableProperty]
    private string _stateText = "Queued";
    [ObservableProperty]
    private bool _isActive;
    [ObservableProperty]
    private bool _isQueued = true;
    [ObservableProperty]
    private bool _isDone;

    public string Name { get; } = name;
}

/// <summary>Shared state for worker-lane rows displayed in the CSV and IO workbenches.</summary>
public abstract partial class WorkerLaneRow(string name) : ObservableObject
{
    [ObservableProperty]
    private string _file = "—";
    [ObservableProperty]
    private string _stateText = "Idle";
    [ObservableProperty]
    private double _progress;
    [ObservableProperty]
    private bool _isWarn;
    [ObservableProperty]
    private bool _isActive;

    public string Name { get; } = name;
    public string ProgressText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", Progress);
    public string Label => $"{Name} · {File}";

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnProgressChanged(double value) => OnPropertyChanged(nameof(ProgressText));

    partial void OnStateTextChanged(string value)
    {
        if (File == "—")
            OnPropertyChanged(nameof(Label));
    }

    partial void OnFileChanged(string value) => OnPropertyChanged(nameof(Label));
    // ReSharper restore UnusedParameterInPartialMethod
}
