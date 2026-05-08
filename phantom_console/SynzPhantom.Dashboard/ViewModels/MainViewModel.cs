using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SynzPhantom.Dashboard.ViewModels;

/// <summary>
/// Root ViewModel — manages sidebar navigation state.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private string _currentView = "LiveMonitor";

    [ObservableProperty]
    private string _statusText = "SIMULATION MODE";

    [ObservableProperty]
    private bool _isConnected = false;

    [ObservableProperty]
    private LiveMonitorViewModel _liveMonitorVM;

    [ObservableProperty]
    private TrainingViewModel _trainingVM;

    [ObservableProperty]
    private DiagnosticsViewModel _diagnosticsVM;

    [ObservableProperty]
    private ModelInfoViewModel _modelInfoVM;

    public MainViewModel()
    {
        var config = new Core.Config.PhantomConfig();
        _liveMonitorVM = new LiveMonitorViewModel(config);
        _trainingVM = new TrainingViewModel(config);
        _diagnosticsVM = new DiagnosticsViewModel();
        _modelInfoVM = new ModelInfoViewModel(config);

        // Wire up live monitor → diagnostics forwarding
        _liveMonitorVM.OnResultReceived += result =>
        {
            _diagnosticsVM.AddResult(result);
        };
    }

    [RelayCommand]
    private void NavigateTo(string viewName)
    {
        CurrentView = viewName;
    }

    public void Cleanup()
    {
        LiveMonitorVM.Cleanup();
        TrainingVM.Cleanup();
    }
}
