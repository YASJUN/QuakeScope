using System.Reflection;
using System.Windows.Controls;
using QuakeScope.Models;

namespace QuakeScope.Checks;

internal static class WindowChecks
{
    public static IEnumerable<(string Name, Action Run)> All =>
    [
        ("Concurrent warnings rotate independently and cancellation removes only its own source", ConcurrentWarnings),
        ("An uncertain report shows no invented propagation distances in its banner", UncertainBanner),
        ("A training report cannot enter the active warning pipeline", TrainingReport)
    ];

    private static void ConcurrentWarnings()
    {
        var window = new MainWindow();
        try
        {
            Require((bool)Call(window, "UpsertWarning", Warning("CENC EEW"))!, "First source was rejected.");
            Require((bool)Call(window, "UpsertWarning", Warning("JMA EEW"))!, "Second source with the same event ID was lost.");
            Call(window, "UpdateActiveWarnings", false);
            var banner = (Border)window.FindName("EewBanner");
            var first = (Earthquake)banner.DataContext;
            Call(window, "UpdateActiveWarnings", true);
            Require(!ReferenceEquals(first, banner.DataContext), "Switching did not display the other active warning.");
            Require(((ListBox)window.FindName("EventList")).Items.Count == 0, "EEWs appeared in the history list.");
            var cancellation = Warning("JMA EEW");
            cancellation.IsCancelled = true;
            Call(window, "UpsertWarning", cancellation);
            Call(window, "UpdateActiveWarnings", false);
            Require(((Earthquake)banner.DataContext).Source == "CENC EEW", "Cancellation removed another source's event.");
            Require(!((Button)window.FindName("NextWarningButton")).IsEnabled, "Event switching stayed enabled for one warning.");
        }
        finally { window.Close(); }
    }

    private static void UncertainBanner()
    {
        var window = new MainWindow();
        try
        {
            var warning = Warning("JMA EEW");
            warning.IsHypocenterUncertain = true;
            Call(window, "UpsertWarning", warning);
            Call(window, "UpdateActiveWarnings", false);
            var text = ((TextBlock)window.FindName("EewMetaText")).Text;
            Require(text.Contains("不估算") && !text.Contains("km"), "Uncertain data was displayed as physical wave distances.");
        }
        finally { window.Close(); }
    }

    private static void TrainingReport()
    {
        var window = new MainWindow();
        try
        {
            var warning = Warning("JMA EEW");
            warning.IsTraining = true;
            Require(!(bool)Call(window, "UpsertWarning", warning)!, "A training report entered the real warning pipeline.");
        }
        finally { window.Close(); }
    }

    private static Earthquake Warning(string source) => new()
    {
        EventId = "same-event-id", Source = source, Kind = EarthquakeKind.EarlyWarning,
        OriginTime = DateTimeOffset.Now.AddSeconds(-20), Location = "Test epicenter",
        Latitude = 35, Longitude = 139, DepthKm = 30, Magnitude = 5, ReportNumber = 1
    };

    private static object? Call(MainWindow window, string method, params object[] arguments) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, arguments);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
