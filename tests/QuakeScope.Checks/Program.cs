using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using QuakeScope.Models;
using QuakeScope.Services;

namespace QuakeScope.Checks;

internal static class Program
{
    private static readonly Type Parser = typeof(Earthquake).Assembly.GetType("QuakeScope.Services.WolfxJsonParser")
        ?? throw new InvalidOperationException("WolfxJsonParser was not found.");

    [STAThread]
    private static int Main()
    {
        // Load application resources without Run/OnStartup, settings I/O, or live feeds.
        var application = new App();
        application.InitializeComponent();
        application.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        ThemeManager.Apply(AppThemeMode.Dark);
        var checks = new (string Name, Action Run)[]
        {
            ("A heartbeat cannot create an earthquake even if extra event fields are present", RejectHeartbeat),
            ("A payload from a different feed is rejected", RejectWrongType),
            ("Missing latitude cannot become an equatorial epicenter", RejectMissingLatitude),
            ("Missing longitude cannot become a prime-meridian epicenter", RejectMissingLongitude),
            ("An explicitly supplied equatorial coordinate remains valid", AcceptEquator),
            ("An explicitly supplied prime-meridian coordinate remains valid", AcceptPrimeMeridian),
            ("An ID-only cancellation remains valid", AcceptCancellation),
            ("Magnitude takes precedence over the deprecated spelling", PreferMagnitude),
            ("The deprecated spelling remains readable for older payloads", AcceptLegacyMagnitude),
            ("JMA training reports cannot produce real propagation waves", RejectTrainingWaves),
            ("JMA assumed hypocenters cannot produce propagation waves", RejectAssumptionWaves),
            ("An ordinary JMA report remains a usable wave source", AcceptReliableWaveSource),
            ("A null depth cannot produce propagation waves", RejectNullDepthWaves),
            ("An unknown depth cannot produce propagation waves", RejectUnknownDepthWaves),
            ("An older cached JMA report with zero depth cannot produce waves", RejectCachedUnknownDepth),
            ("A missing depth cannot produce propagation waves", RejectMissingDepthWaves),
            ("A JMA maximum-intensity-only report cannot produce propagation waves", RejectIntensityOnlyWaves),
            ("Unused history slots and invalid event times are skipped", SkipEmptyHistory),
            ("Unknown history latitude is not interpreted as zero", PreserveUnknownLatitude),
            ("Unknown history longitude is not interpreted as zero", PreserveUnknownLongitude),
            ("JMA history seconds and UTC+9 are preserved", PreserveHistoryTime),
            ("Both concurrent events keep their own identities", PreserveMultipleEvents),
            ("Malformed frames and non-object frames are ignored", RejectMalformedFrames),
            ("Unknown coordinates survive cache serialization without becoming zero", RoundTripUnknownCoordinates)
        }.Concat(MapChecks.All).Concat(WindowChecks.All).ToArray();

        var failures = 0;
        foreach (var (name, run) in checks)
        {
            try
            {
                run();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception exception)
            {
                failures++;
                Console.WriteLine($"FAIL {name}: {exception.GetBaseException().Message}");
            }
        }
        Console.WriteLine($"{checks.Length - failures}/{checks.Length} checks passed.");
        return failures == 0 ? 0 : 1;
    }

    private static void RejectHeartbeat() => Require(ParseWarning(Payload(("type", "heartbeat"))) is null,
        "Heartbeat was accepted as an EEW.");

    private static void RejectWrongType() => Require(ParseWarning(Payload(("type", "cenc_eew"))) is null,
        "A CENC frame was accepted by the JMA parser.");

    private static void RejectMissingLatitude() => Require(ParseWarning(Payload(("Latitude", null))) is null,
        "Missing latitude was accepted as 0.");

    private static void RejectMissingLongitude() => Require(ParseWarning(Payload(("Longitude", null))) is null,
        "Missing longitude was accepted as 0.");

    private static void AcceptEquator() => Require(ParseWarning(Payload(("Latitude", 0d), ("Longitude", 120d))) is { Latitude: 0, Longitude: 120 },
        "A valid epicenter on the equator was rejected.");

    private static void AcceptPrimeMeridian() => Require(ParseWarning(Payload(("Latitude", 12d), ("Longitude", 0d))) is { Latitude: 12, Longitude: 0 },
        "A valid epicenter on the prime meridian was rejected.");

    private static void AcceptCancellation() => Require(ParseWarning("""{"EventID":"20261119000001","isCancel":true}""") is { IsCancelled: true },
        "An ID-only cancellation was rejected.");

    private static void PreferMagnitude() => Require(ParseWarning(Payload(("Magnitude", 6.1d), ("Magunitude", 2d))) is { Magnitude: 6.1 },
        "The current Magnitude field did not take precedence.");

    private static void AcceptLegacyMagnitude() => Require(ParseWarning(Payload(("Magnitude", null), ("Magunitude", 5.3d))) is { Magnitude: 5.3 },
        "The legacy Magunitude field was not parsed.");

    private static void RejectTrainingWaves()
    {
        var warning = ParseWarning(Payload(("isTraining", true))) ?? throw new InvalidOperationException("The report was lost instead of preserving its training state.");
        Require(Flag(warning, "IsTraining"), "The isTraining flag was not preserved.");
        Require(!Flag(warning, "HasReliableWaveSource"), "A training report was allowed to produce real propagation waves.");
    }

    private static void RejectAssumptionWaves()
    {
        var warning = ParseWarning(Payload(("isAssumption", true))) ?? throw new InvalidOperationException("The report was lost instead of preserving its assumption state.");
        Require(Flag(warning, "IsAssumption"), "The isAssumption flag was not preserved.");
        Require(!Flag(warning, "HasReliableWaveSource"), "An assumed hypocenter was allowed to produce propagation waves.");
    }

    private static void AcceptReliableWaveSource()
    {
        var warning = ParseWarning(Payload()) ?? throw new InvalidOperationException("An ordinary EEW was rejected.");
        Require(Flag(warning, "HasReliableWaveSource"), "An ordinary EEW is no longer a usable wave source.");
    }

    private static void RejectNullDepthWaves()
    {
        var json = JsonNode.Parse(Payload())!.AsObject();
        json["Depth"] = null;
        RequireUnreliableWaveSource(json.ToJsonString(), "A JSON-null depth became a reliable wave source.");
    }

    private static void RejectUnknownDepthWaves() => RequireUnreliableWaveSource(Payload(("Depth", "unknown")),
        "An unknown depth became a reliable wave source.");

    private static void RejectCachedUnknownDepth()
    {
        var report = new Earthquake { Source = "JMA EEW", OriginTime = DateTimeOffset.Now,
            Latitude = 35, Longitude = 139, DepthKm = 0 };
        Require(!report.HasReliableWaveSource, "An older cached unknown JMA depth was used for propagation.");
    }

    private static void RejectMissingDepthWaves() => RequireUnreliableWaveSource(Payload(("Depth", null)),
        "A missing depth became a reliable wave source.");

    private static void RejectIntensityOnlyWaves() => RequireUnreliableWaveSource(
        Payload(("CodeType", "最大予測震度のみの緊急地震速報")), "A maximum-intensity-only report became a reliable wave source.");

    private static void RequireUnreliableWaveSource(string json, string message)
    {
        var warning = ParseWarning(json) ?? throw new InvalidOperationException("An uncertain report was discarded instead of preserving its state.");
        Require(!Flag(warning, "HasReliableWaveSource"), message);
    }

    private static void SkipEmptyHistory()
    {
        const string json = """{"No1":{"EventID":"20261119000001","time_full":"2026/11/19 09:30:12","location":"Test","magnitude":"4.2","latitude":"35.6","longitude":"139.7"},"No2":{},"No3":"","No4":{"time":"not-a-date","latitude":"35.6","longitude":"139.7"}}""";
        Require(ParseHistory(json).Count == 1, "Empty slots or invalid event times were retained.");
    }

    private static void PreserveUnknownLatitude()
    {
        var item = ParseHistory(HistoryPayload("unknown", "120" )).Single();
        Require(!HasUsableEpicenter(item), "An unknown latitude became a valid (0,120) epicenter.");
    }

    private static void PreserveUnknownLongitude()
    {
        var item = ParseHistory(HistoryPayload("12", "unknown")).Single();
        Require(!HasUsableEpicenter(item), "An unknown longitude became a valid (12,0) epicenter.");
    }

    private static void PreserveHistoryTime()
    {
        var item = ParseHistory(HistoryPayload("35.6", "139.7")).Single();
        Require(item.OriginTime == new DateTimeOffset(2026, 11, 19, 9, 30, 12, TimeSpan.FromHours(9)),
            "The JMA origin time lost seconds or its documented UTC+9 offset.");
    }

    private static void PreserveMultipleEvents()
    {
        var first = ParseWarning(Payload(("EventID", "A")))!;
        var second = ParseWarning(Payload(("EventID", "B")))!;
        Require(first.EventId == "A" && second.EventId == "B", "Concurrent EEW identities were collapsed.");
    }

    private static void RejectMalformedFrames()
    {
        foreach (var value in new[] { "not-json", "[]", "null", "123", "{}" })
            Require(ParseWarning(value) is null, $"Invalid frame was accepted: {value}");
    }

    private static void RoundTripUnknownCoordinates()
    {
        var options = (JsonSerializerOptions)typeof(SnapshotCache)
            .GetField("Options", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var snapshot = new CachedSnapshot([new Earthquake { Latitude = double.NaN, Longitude = 120 }], DateTimeOffset.Now);
        var restored = JsonSerializer.Deserialize<CachedSnapshot>(JsonSerializer.Serialize(snapshot, options), options)!;
        Require(double.IsNaN(restored.Earthquakes.Single().Latitude), "The cache replaced an unknown coordinate with a real number.");
    }

    private static Earthquake? ParseWarning(string json) =>
        (Earthquake?)Invoke("TryParseEarlyWarning", "JMA EEW", json);

    private static IReadOnlyList<Earthquake> ParseHistory(string json) =>
        (IReadOnlyList<Earthquake>)Invoke("ParseEarthquakeList", "JMA", json)!;

    private static bool HasUsableEpicenter(Earthquake earthquake) =>
        (bool)Invoke("HasUsableEpicenter", earthquake)!;

    private static object? Invoke(string method, params object[] arguments) =>
        (Parser.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Missing parser method {method}.")).Invoke(null, arguments);

    private static bool Flag(Earthquake earthquake, string name) =>
        typeof(Earthquake).GetProperty(name)?.GetValue(earthquake) as bool?
        ?? throw new InvalidOperationException($"Missing Earthquake.{name} property.");

    private static string Payload(params (string Name, object? Value)[] changes)
    {
        var fields = new Dictionary<string, object?>
        {
            ["type"] = "jma_eew", ["EventID"] = "20261119000001", ["Serial"] = 2,
            ["OriginTime"] = "2026/11/19 09:30:12", ["AnnouncedTime"] = "2026/11/19 09:30:18",
            ["Hypocenter"] = "Test epicenter", ["Latitude"] = 35.6, ["Longitude"] = 139.7,
            ["Magnitude"] = 5.2, ["Depth"] = 30, ["MaxIntensity"] = "4", ["isWarn"] = false,
            ["isTraining"] = false, ["isAssumption"] = false, ["isFinal"] = false, ["isCancel"] = false
        };
        foreach (var (name, value) in changes)
        {
            if (value is null) fields.Remove(name);
            else fields[name] = value;
        }
        return JsonSerializer.Serialize(fields);
    }

    private static string HistoryPayload(string latitude, string longitude) => JsonSerializer.Serialize(new
    {
        No1 = new { EventID = "20261119000001", time_full = "2026/11/19 09:30:12", time = "2026/11/19 09:30", location = "Test epicenter", magnitude = "4.2", latitude, longitude }
    });

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
