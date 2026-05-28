using System.Threading;

namespace VisualRadarOverlay.App;

public sealed class RadarRuntimeController : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private RadarApplicationHost? _host;
    private AppConfig _lastConfig;

    public RadarRuntimeController(AppConfig initialConfig)
    {
        _lastConfig = initialConfig;
    }

    public bool IsRunning => _host is not null;

    public string DebugOutputDirectory => _lastConfig.DebugOutputDirectory;

    public string GetStatusText()
    {
        return _host?.GetStatusText() ?? "runtime stopped";
    }

    public async Task StartAsync(AppConfig config)
    {
        await _gate.WaitAsync();
        try
        {
            if (_host is not null)
            {
                await StopCoreAsync();
            }

            var host = MainBootstrap.Create(config);
            host.Start();
            _host = host;
            _lastConfig = config;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await StopCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _gate.Dispose();
    }

    private async Task StopCoreAsync()
    {
        var host = _host;
        _host = null;

        if (host is not null)
        {
            await host.DisposeAsync();
        }
    }
}
