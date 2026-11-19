namespace QuakeScope.Models;

public enum EarthquakeKind
{
    History,
    EarlyWarning
}

public sealed class Earthquake
{
    public string EventId { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public EarthquakeKind Kind { get; set; }
    public DateTimeOffset OriginTime { get; set; }
    public DateTimeOffset? ReportTime { get; set; }
    public string Location { get; set; } = string.Empty;
    public double Magnitude { get; set; }
    public double DepthKm { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string Intensity { get; set; } = "未知";
    public string Info { get; set; } = string.Empty;
    public int? ReportNumber { get; set; }
    public bool IsFinal { get; set; }
    public bool IsCancelled { get; set; }
    public bool IsWarning { get; set; }
    public bool IsTraining { get; set; }
    public bool IsAssumption { get; set; }
    public bool IsHypocenterUncertain { get; set; }

    public bool HasReliableWaveSource => !IsTraining && !IsAssumption && !IsHypocenterUncertain &&
        !IsCancelled && OriginTime != DateTimeOffset.MinValue && double.IsFinite(DepthKm) && DepthKm >= 0 &&
        !(Source.StartsWith("JMA", StringComparison.OrdinalIgnoreCase) && DepthKm == 0) &&
        double.IsFinite(Latitude) && double.IsFinite(Longitude) &&
        Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180 &&
        (Math.Abs(Latitude) > 0.000001 || Math.Abs(Longitude) > 0.000001);

    public string MagnitudeText => $"M {Magnitude:0.0}";
    public string DepthText => DepthKm <= 0 ? "深度未知" : $"深度 {DepthKm:0} km";
    public string CoordinateText => double.IsFinite(Latitude) && double.IsFinite(Longitude)
        ? $"{FormatCoordinate(Latitude, true)}  {FormatCoordinate(Longitude, false)}" : "震源位置待定";
    public string LocalTimeText => OriginTime.LocalDateTime.ToString("MM-dd  HH:mm:ss");
    public string FullLocalTimeText => OriginTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss zzz");
    public string KindText => Kind == EarthquakeKind.EarlyWarning ? "地震预警" : "地震速报";
    public string IntensityText => string.IsNullOrWhiteSpace(Intensity) ? "未知" : Intensity;
    public string SourceShort => Source.Replace(" EEW", string.Empty, StringComparison.OrdinalIgnoreCase);
    public string ReportText => ReportNumber is null ? string.Empty : $"第 {ReportNumber} 报";

    private static string FormatCoordinate(double value, bool latitude)
    {
        var positive = latitude ? "N" : "E";
        var negative = latitude ? "S" : "W";
        return $"{Math.Abs(value):0.00}°{(value >= 0 ? positive : negative)}";
    }
}

public sealed record ApiLoadResult(
    IReadOnlyList<Earthquake> Earthquakes,
    IReadOnlyList<string> Errors,
    DateTimeOffset FetchedAt);

public sealed record CachedSnapshot(List<Earthquake> Earthquakes, DateTimeOffset FetchedAt);
