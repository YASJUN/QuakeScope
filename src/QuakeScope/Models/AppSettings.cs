namespace QuakeScope.Models;

public enum AppThemeMode
{
    System,
    Dark,
    Light
}

public enum StartupMapView
{
    EastAsia,
    China,
    Japan,
    World,
    UserLocation
}

public sealed class AppSettings
{
    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;
    public StartupMapView StartupView { get; set; } = StartupMapView.EastAsia;
    public bool ShowUserLocation { get; set; }
    public string LocationName { get; set; } = "我的位置";
    public double Latitude { get; set; } = 35.6812;
    public double Longitude { get; set; } = 139.7671;
    public int RefreshIntervalSeconds { get; set; } = 90;
    public bool ShowWaveLabels { get; set; } = true;
    public bool AutoFocusEarlyWarning { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}

public readonly record struct UserLocation(string Name, double Latitude, double Longitude);
