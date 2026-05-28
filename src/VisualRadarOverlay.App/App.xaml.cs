using System.Windows;

namespace VisualRadarOverlay.App;

public partial class App : Application
{
    private RadarRuntimeController? _runtimeController;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var config = AppConfig.CreateDefault();
        _runtimeController = new RadarRuntimeController(config);

        var controlWindow = new ControlWindow(_runtimeController, config);
        MainWindow = controlWindow;
        controlWindow.Show();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_runtimeController is not null)
        {
            await _runtimeController.DisposeAsync();
        }

        base.OnExit(e);
    }
}
