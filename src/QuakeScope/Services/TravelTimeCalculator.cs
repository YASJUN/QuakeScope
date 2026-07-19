using System.Globalization;
using System.IO;
using System.Windows;
using QuakeScope.Models;

namespace QuakeScope.Services;

public sealed class TravelTimeCalculator
{
    private readonly SortedDictionary<int, List<TravelRow>> _rowsByDepth = [];

    public TravelTimeCalculator()
    {
        LoadTable("/QuakeScope;component/Assets/tjma2001.txt");
        LoadTable("/QuakeScope;component/Assets/ttjb.txt");
        foreach (var rows in _rowsByDepth.Values)
            rows.Sort((left, right) => left.DistanceKm.CompareTo(right.DistanceKm));
    }

    public WaveRadii Calculate(double depthKm, double elapsedSeconds)
    {
        if (_rowsByDepth.Count == 0 || depthKm > 700 || elapsedSeconds <= 0)
            return new WaveRadii(0, 0);

        var depth = _rowsByDepth.Keys.MinBy(value => Math.Abs(value - depthKm));
        var rows = _rowsByDepth[depth];
        return new WaveRadii(
            InterpolateDistance(rows, elapsedSeconds, pWave: true),
            InterpolateDistance(rows, elapsedSeconds, pWave: false));
    }

    public WaveArrivalTimes CalculateArrivalTimes(double depthKm, double distanceKm)
    {
        if (_rowsByDepth.Count == 0 || depthKm > 700 || distanceKm < 0)
            return new WaveArrivalTimes(0, 0);
        var depth = _rowsByDepth.Keys.MinBy(value => Math.Abs(value - depthKm));
        var rows = _rowsByDepth[depth];
        return new WaveArrivalTimes(
            InterpolateTime(rows, distanceKm, pWave: true),
            InterpolateTime(rows, distanceKm, pWave: false));
    }

    private void LoadTable(string resourcePath)
    {
        var resource = Application.GetResourceStream(new Uri(resourcePath, UriKind.Relative));
        if (resource is null) return;

        using var reader = new StreamReader(resource.Stream);
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 6 ||
                !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pTime) ||
                !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var sTime) ||
                !int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var depth) ||
                !double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var distance))
            {
                continue;
            }

            if (!_rowsByDepth.TryGetValue(depth, out var rows))
            {
                rows = [];
                _rowsByDepth.Add(depth, rows);
            }
            rows.Add(new TravelRow(pTime, sTime, distance));
        }
    }

    private static double InterpolateDistance(IReadOnlyList<TravelRow> rows, double elapsedSeconds, bool pWave)
    {
        var lower = FindLastAtOrBefore(rows, elapsedSeconds, pWave);
        var upper = FindFirstAtOrAfter(rows, elapsedSeconds, pWave);
        if (lower is not null && upper is not null)
        {
            var lowerTime = lower.Value.Time(pWave);
            var upperTime = upper.Value.Time(pWave);
            if (Math.Abs(upperTime - lowerTime) < 0.0001) return lower.Value.DistanceKm;
            var fraction = (elapsedSeconds - lowerTime) / (upperTime - lowerTime);
            return lower.Value.DistanceKm + fraction * (upper.Value.DistanceKm - lower.Value.DistanceKm);
        }

        if (lower is not null)
        {
            var time = lower.Value.Time(pWave);
            return time <= 0 ? 0 : lower.Value.DistanceKm / time * elapsedSeconds;
        }
        return 0;
    }

    private static double InterpolateTime(IReadOnlyList<TravelRow> rows, double distanceKm, bool pWave)
    {
        if (rows.Count == 0) return 0;
        var upperIndex = 0;
        while (upperIndex < rows.Count && rows[upperIndex].DistanceKm < distanceKm) upperIndex++;
        if (upperIndex == 0) return rows[0].Time(pWave);
        if (upperIndex < rows.Count)
        {
            var lower = rows[upperIndex - 1];
            var upper = rows[upperIndex];
            if (Math.Abs(upper.DistanceKm - lower.DistanceKm) < 0.0001) return lower.Time(pWave);
            var fraction = (distanceKm - lower.DistanceKm) / (upper.DistanceKm - lower.DistanceKm);
            return lower.Time(pWave) + fraction * (upper.Time(pWave) - lower.Time(pWave));
        }

        var last = rows[^1];
        return last.DistanceKm <= 0 ? 0 : last.Time(pWave) / last.DistanceKm * distanceKm;
    }

    private static TravelRow? FindLastAtOrBefore(IReadOnlyList<TravelRow> rows, double target, bool pWave)
    {
        var low = 0;
        var high = rows.Count - 1;
        TravelRow? result = null;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (rows[middle].Time(pWave) <= target)
            {
                result = rows[middle];
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }
        return result;
    }

    private static TravelRow? FindFirstAtOrAfter(IReadOnlyList<TravelRow> rows, double target, bool pWave)
    {
        var low = 0;
        var high = rows.Count - 1;
        TravelRow? result = null;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (rows[middle].Time(pWave) >= target)
            {
                result = rows[middle];
                high = middle - 1;
            }
            else
            {
                low = middle + 1;
            }
        }
        return result;
    }

    private readonly record struct TravelRow(double PTime, double STime, double DistanceKm)
    {
        public double Time(bool pWave) => pWave ? PTime : STime;
    }
}

public readonly record struct WaveRadii(double PWaveKm, double SWaveKm);
public readonly record struct WaveArrivalTimes(double PWaveSeconds, double SWaveSeconds);

public static class EarlyWarningPolicy
{
    public static bool IsActive(Earthquake warning, DateTimeOffset now, TravelTimeCalculator calculator)
    {
        if (warning.Kind != EarthquakeKind.EarlyWarning || warning.IsCancelled ||
            warning.OriginTime == DateTimeOffset.MinValue || warning.OriginTime > now.AddSeconds(30))
            return false;

        if (warning.IsFinal && warning.ReportTime is { } finalReportTime)
            return now - finalReportTime <= TimeSpan.FromSeconds(180);

        var (maxSeconds, maxRadiusKm) = GetLimits(warning.Magnitude, warning.DepthKm);
        var elapsed = (now - warning.OriginTime).TotalSeconds;
        if (elapsed < 0 || elapsed > maxSeconds) return false;
        return calculator.Calculate(warning.DepthKm, elapsed).SWaveKm < maxRadiusKm;
    }

    public static (double MaxSeconds, double MaxRadiusKm) GetLimits(double magnitude, double depthKm)
    {
        var maxSeconds = magnitude >= 7 ? 420d : magnitude >= 6 ? 320d : 240d;
        var maxRadius = magnitude >= 7 ? 1200d : magnitude >= 6 ? 1000d : 800d;
        if (depthKm <= 30)
        {
            maxSeconds += 30;
            maxRadius += 100;
        }
        else if (depthKm >= 70)
        {
            maxSeconds -= 30;
            maxRadius -= 100;
        }
        return (maxSeconds, maxRadius);
    }
}
