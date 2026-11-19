using System.Globalization;
using System.Text.Json;
using QuakeScope.Models;

namespace QuakeScope.Services;

internal static class WolfxJsonParser
{
    private static readonly string[] Formats =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy/MM/dd HH:mm:ss", "yyyy/MM/dd HH:mm", "yyyy-MM-dd HH:mm"
    ];

    public static IReadOnlyList<Earthquake> ParseEarthquakeList(string source, string json)
    {
        using var document = JsonDocument.Parse(json);
        var result = new List<Earthquake>();
        if (document.RootElement.ValueKind != JsonValueKind.Object) return result;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (!property.Name.StartsWith("No", StringComparison.OrdinalIgnoreCase) ||
                property.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var item = property.Value;
            var earthquake = source == "JMA" ? ParseJmaHistory(item) : ParseCencHistory(item);
            if (earthquake.OriginTime != DateTimeOffset.MinValue &&
                !string.IsNullOrWhiteSpace(earthquake.Location)) result.Add(earthquake);
        }

        return result.OrderByDescending(item => item.OriginTime).ToList();
    }

    public static Earthquake? TryParseEarlyWarning(string source, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var item = document.RootElement;
            if (item.ValueKind != JsonValueKind.Object) return null;
            var isJma = source.Contains("JMA", StringComparison.OrdinalIgnoreCase);
            var expectedType = isJma ? "jma_eew" : source.Contains("四川", StringComparison.Ordinal) ? "sc_eew" : "cenc_eew";
            var type = Text(item, "type");
            if (!string.IsNullOrEmpty(type) && !string.Equals(type, expectedType, StringComparison.Ordinal)) return null;
            var warning = new Earthquake
            {
                EventId = Text(item, "EventID", "ID"),
                Source = source,
                Kind = EarthquakeKind.EarlyWarning,
                OriginTime = ParseTime(Text(item, "OriginTime"), isJma ? 9 : 8),
                ReportTime = ParseNullableTime(Text(item, "AnnouncedTime", "ReportTime"), isJma ? 9 : 8),
                Location = Text(item, "Hypocenter", "HypoCenter", "location"),
                Magnitude = Number(item, "Magnitude", "Magunitude"),
                DepthKm = Number(item, "Depth"),
                Latitude = Coordinate(item, "Latitude"),
                Longitude = Coordinate(item, "Longitude"),
                Intensity = Text(item, "MaxIntensity", "Intensity"),
                Info = Text(item, "Title"),
                ReportNumber = Integer(item, "Serial", "ReportNum"),
                IsFinal = Boolean(item, "isFinal"),
                IsCancelled = Boolean(item, "isCancel"),
                IsWarning = isJma ? Boolean(item, "isWarn") : Number(item, "MaxIntensity") >= 5,
                IsTraining = Boolean(item, "isTraining"),
                IsAssumption = Boolean(item, "isAssumption"),
                IsHypocenterUncertain = !double.TryParse(Text(item, "Depth"), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var depth) || !double.IsFinite(depth) || depth < 0 ||
                    isJma && (depth == 0 || Text(item, "CodeType").Contains("最大予測震度のみ", StringComparison.Ordinal))
            };

            if (string.IsNullOrWhiteSpace(warning.EventId)) return null;
            if (warning.IsCancelled) return warning;
            return HasUsableEpicenter(warning) && warning.OriginTime != DateTimeOffset.MinValue
                ? warning
                : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static bool HasUsableEpicenter(Earthquake warning) =>
        double.IsFinite(warning.Latitude) && double.IsFinite(warning.Longitude) &&
        warning.Latitude is >= -90 and <= 90 && warning.Longitude is >= -180 and <= 180 &&
        (Math.Abs(warning.Latitude) > 0.000001 || Math.Abs(warning.Longitude) > 0.000001);

    private static Earthquake ParseJmaHistory(JsonElement item) => new()
    {
        EventId = Text(item, "EventID"),
        Source = "JMA",
        Kind = EarthquakeKind.History,
        OriginTime = ParseTime(Text(item, "time_full", "time"), 9),
        Location = Text(item, "location"),
        Magnitude = Number(item, "magnitude"),
        DepthKm = NumberFromText(item, "depth"),
        Latitude = Coordinate(item, "latitude"),
        Longitude = Coordinate(item, "longitude"),
        Intensity = Text(item, "shindo"),
        Info = Text(item, "info", "Title")
    };

    private static Earthquake ParseCencHistory(JsonElement item) => new()
    {
        EventId = Text(item, "EventID"),
        Source = "CENC",
        Kind = EarthquakeKind.History,
        OriginTime = ParseTime(Text(item, "time"), 8),
        ReportTime = ParseNullableTime(Text(item, "ReportTime"), 8),
        Location = Text(item, "placeName", "location"),
        Magnitude = Number(item, "magnitude"),
        DepthKm = Number(item, "depth"),
        Latitude = Coordinate(item, "latitude"),
        Longitude = Coordinate(item, "longitude"),
        Intensity = Text(item, "intensity"),
        Info = Text(item, "type")
    };

    private static string Text(JsonElement item, params string[] names)
    {
        foreach (var name in names)
        {
            if (!item.TryGetProperty(name, out var value)) continue;
            if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;
            var text = value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString();
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }
        return string.Empty;
    }

    private static double Number(JsonElement item, params string[] names)
    {
        var text = Text(item, names);
        return double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    private static double Coordinate(JsonElement item, string name) =>
        double.TryParse(Text(item, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
        double.IsFinite(value) ? value : double.NaN;

    private static double NumberFromText(JsonElement item, params string[] names)
    {
        var text = new string(Text(item, names).Where(character => char.IsDigit(character) || character is '.' or '-').ToArray());
        return double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    private static int? Integer(JsonElement item, params string[] names)
    {
        var text = Text(item, names);
        return int.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static bool Boolean(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => bool.TryParse(value.GetString(), out var result) && result,
            _ => false
        };

    private static DateTimeOffset ParseTime(string text, int utcOffsetHours)
    {
        if (DateTime.TryParseExact(text, Formats, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out var parsed))
        {
            return new DateTimeOffset(parsed, TimeSpan.FromHours(utcOffsetHours));
        }
        return DateTimeOffset.MinValue;
    }

    private static DateTimeOffset? ParseNullableTime(string text, int utcOffsetHours) =>
        string.IsNullOrWhiteSpace(text) ? null : ParseTime(text, utcOffsetHours);
}
