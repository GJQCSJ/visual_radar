namespace VisualRadarOverlay.App;

public static class MainBootstrap
{
    public static RadarApplicationHost Create(AppConfig config)
    {
        return new RadarApplicationHost(config);
    }
}
