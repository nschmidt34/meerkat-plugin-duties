using CommunityToolkit.Mvvm.ComponentModel;

namespace Meerkat.Plugins.Duties.ViewModels;

/// <summary>One item on the tab.</summary>
public sealed partial class DutyViewModel(string id) : ObservableObject
{
    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _stateText = string.Empty;

    [ObservableProperty]
    private string? _checkedText;

    [ObservableProperty]
    private bool _isError;

    [ObservableProperty]
    private bool _isWarning;

    [ObservableProperty]
    private bool _isOk;

    [ObservableProperty]
    private bool _canCheck;

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private bool _canRun;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private bool _isAsking;

    [ObservableProperty]
    private string? _question;

    [ObservableProperty]
    private string _commandText = string.Empty;

    [ObservableProperty]
    private string? _output;

    [ObservableProperty]
    private string? _runText;

    [ObservableProperty]
    private bool _isRunProblem;

    [ObservableProperty]
    private bool _canDismiss;

    public string Id { get; } = id;
}
