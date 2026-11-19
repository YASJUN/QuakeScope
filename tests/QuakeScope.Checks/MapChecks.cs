using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuakeScope.Controls;
using QuakeScope.Models;
using QuakeScope.Services;

namespace QuakeScope.Checks;

internal static class MapChecks
{
    public static IEnumerable<(string Name, Action Run)> All =>
    [
        ("Map panning tracks pixels at 1440x900 without changing scale or jumping on release", () => PanTracksPixels(new Size(1440, 900))),
        ("Map panning tracks pixels at 1920x1080 without changing scale or jumping on release", () => PanTracksPixels(new Size(1920, 1080))),
        ("Dragging away and back restores the same geographic projection", PanRoundTrip),
        ("Panning within the padded area reuses the exact same raster cache", PanReusesRasterCache),
        ("Resizing during a drag ends the outdated drag transform", ResizeEndsPan),
        ("Resizing preserves equal horizontal and vertical Mercator scale", ResizePreservesAspectRatio),
        ("Unknown history coordinates create no clickable marker and cannot recenter the map", UnknownHistoryCoordinates),
        ("Changing the theme refreshes cached map pixels", ThemeRefreshesMap),
        ("Continuous panning beyond cache padding keeps every viewport edge covered", PaddedCacheCoversContinuousPan),
        ("Multiple EEWs retain separate clickable markers and stay out of history", MultipleWarnings),
        ("A training EEW adds neither a marker nor wave pixels", TrainingWarningIsNotDrawn)
    ];

    private static void PanTracksPixels(Size size)
    {
        var map = CreateMap(size);
        var before = Project(map, 115, 35);
        var scale = Scale(map);
        Call(map, "BeginPan", new Point(600, 400));
        Call(map, "PanTo", new Point(680, 440));
        var moved = Project(map, 115, 35);
        Near(moved.X - before.X, 80, "Horizontal movement differs from the pointer delta.");
        Near(moved.Y - before.Y, 40, "Vertical movement differs from the pointer delta.");
        Near(Scale(map), scale, "Panning changed the map scale.");
        Render(map);
        Call(map, "EndPan");
        Render(map);
        var released = Project(map, 115, 35);
        Near(released.X, moved.X, "The map jumped horizontally on release.");
        Near(released.Y, moved.Y, "The map jumped vertically on release.");
        Near(Scale(map), scale, "Releasing the pointer changed the map scale.");
    }

    private static void PanRoundTrip()
    {
        var map = CreateMap(new Size(1440, 900));
        var before = Project(map, 115, 35);
        var scale = Scale(map);
        Call(map, "BeginPan", new Point(600, 400));
        Call(map, "PanTo", new Point(680, 440));
        Call(map, "EndPan");
        Call(map, "BeginPan", new Point(600, 400));
        Call(map, "PanTo", new Point(520, 360));
        Call(map, "EndPan");
        Render(map);
        var after = Project(map, 115, 35);
        Near(after.X, before.X, "The round-trip longitude drifted.");
        Near(after.Y, before.Y, "The round-trip latitude drifted.");
        Near(Scale(map), scale, "The round-trip scale drifted.");
    }

    private static void ResizePreservesAspectRatio()
    {
        var map = CreateMap(new Size(1440, 900));
        foreach (var size in new[] { new Size(1440, 900), new Size(1920, 1080), new Size(1080, 700) })
        {
            map.Measure(size);
            map.Arrange(new Rect(size));
            // This latitude has the same Mercator world displacement as one degree longitude.
            var equalMercatorLatitude = Math.Atan(Math.Sinh(Math.PI / 180)) * 180 / Math.PI;
            var origin = Project(map, 115, 0);
            var horizontal = Project(map, 116, 0);
            var vertical = Project(map, 115, equalMercatorLatitude);
            Near(Math.Abs(horizontal.X - origin.X), Math.Abs(vertical.Y - origin.Y),
                $"Mercator X/Y scale differs at {size.Width}x{size.Height}.");
        }
    }

    private static void PanReusesRasterCache()
    {
        var map = CreateMap(new Size(1440, 900));
        Render(map);
        var before = Field(map, "_baseMapBitmap");
        Call(map, "BeginPan", new Point(600, 400));
        Call(map, "PanTo", new Point(680, 440));
        Render(map);
        Require(ReferenceEquals(before, Field(map, "_baseMapBitmap")), "Panning rebuilt the static map bitmap.");
        Call(map, "EndPan");
        Render(map);
        Require(ReferenceEquals(before, Field(map, "_baseMapBitmap")), "Releasing the pointer rebuilt the static map bitmap.");
    }

    private static void ResizeEndsPan()
    {
        var map = CreateMap(new Size(1440, 900));
        Call(map, "BeginPan", new Point(600, 400));
        Call(map, "PanTo", new Point(680, 440));
        map.Measure(new Size(1920, 1080));
        map.Arrange(new Rect(0, 0, 1920, 1080));
        var before = Project(map, 115, 35);
        Call(map, "PanTo", new Point(900, 600));
        Require(Field(map, "_dragStart") is null, "A transform from the old viewport remained active after resize.");
        var after = Project(map, 115, 35);
        Near((after - before).Length, 0, "The old drag moved the resized viewport.");
    }

    private static void UnknownHistoryCoordinates()
    {
        var map = CreateMap(new Size(1440, 900));
        var unknownLatitude = History("unknown-latitude", double.NaN, 120);
        var unknownLongitude = History("unknown-longitude", 35, double.NaN);
        var known = History("known", 35, 120);
        map.SetEarthquakes([unknownLatitude, unknownLongitude, known]);
        var before = Project(map, 115, 35);
        map.SelectEarthquake(unknownLatitude, center: true);
        map.SelectEarthquake(unknownLongitude, center: true);
        Render(map);
        var markers = Markers(map);
        Require(markers.Count == 1 && markers.ContainsKey(known), "Unknown coordinates produced a clickable marker.");
        var after = Project(map, 115, 35);
        Near(after.X, before.X, "Selecting an unknown epicenter moved longitude.");
        Near(after.Y, before.Y, "Selecting an unknown epicenter moved latitude.");
    }

    private static void ThemeRefreshesMap()
    {
        var map = CreateMap(new Size(720, 450));
        ThemeManager.Apply(AppThemeMode.Dark);
        map.ApplyTheme();
        var dark = Pixels(Render(map), map.RenderSize);
        ThemeManager.Apply(AppThemeMode.Light);
        map.ApplyTheme();
        var light = Pixels(Render(map), map.RenderSize);
        Require(!dark.SequenceEqual(light), "Theme changed but cached pixels did not.");
        var differentPixels = 0;
        for (var index = 0; index < dark.Length; index += 4)
            if (dark[index] != light[index] || dark[index + 1] != light[index + 1] || dark[index + 2] != light[index + 2])
                differentPixels++;
        Require(differentPixels > dark.Length / 8, "Theme refresh changed less than half the map pixels.");
        ThemeManager.Apply(AppThemeMode.Dark);
    }

    private static void PaddedCacheCoversContinuousPan()
    {
        var map = CreateMap(new Size(1440, 900));
        Render(map);
        Call(map, "BeginPan", new Point(600, 400));
        for (var index = 1; index <= 6; index++)
        {
            Call(map, "PanTo", new Point(600 + index * 80, 400 + index * 40));
            var drawing = Render(map);
            var images = ImageBounds(drawing, Matrix.Identity).ToList();
            Require(images.Any(bounds => Covers(bounds, new Rect(map.RenderSize))),
                $"Cached image left an uncovered edge after ({index * 80},{index * 40}) pixels of continuous dragging.");
        }
        Call(map, "EndPan");
    }

    private static void MultipleWarnings()
    {
        var map = CreateMap(new Size(1440, 900));
        var history = History("history", 33, 118);
        var first = Warning("same-id", "CENC EEW", 31, 103.4);
        var second = Warning("same-id", "JMA EEW", 36.1, 139.9);
        map.SetEarthquakes([history, first, second]);
        Render(map);
        Require(Markers(map).Count == 1 && Markers(map).ContainsKey(history), "EEWs leaked into historical map markers.");
        map.SetEarlyWarnings([first, second]);
        Render(map);
        var markers = Markers(map);
        Require(markers.Count == 3 && markers.ContainsKey(first) && markers.ContainsKey(second), "Concurrent EEWs lost independent clickable markers.");
        Require((markers[first] - markers[second]).Length > 36, "Independent epicenters collapsed to the same hit area.");
        Near((markers[first] - Project(map, first.Longitude, first.Latitude)).Length, 0, "First warning marker is at the wrong epicenter.");
        Near((markers[second] - Project(map, second.Longitude, second.Latitude)).Length, 0, "Second warning marker is at the wrong epicenter.");
    }

    private static void TrainingWarningIsNotDrawn()
    {
        var map = CreateMap(new Size(720, 450));
        var before = Pixels(Render(map), map.RenderSize);
        var training = Warning("training", "JMA EEW", 35, 139);
        training.GetType().GetProperty("IsTraining")!.SetValue(training, true);
        map.SetEarlyWarnings([training]);
        var after = Pixels(Render(map), map.RenderSize);
        Require(Markers(map).Count == 0, "A training warning produced a clickable marker.");
        Require(before.SequenceEqual(after), "A training warning added real earthquake or wave pixels.");
    }

    private static SeismicMapControl CreateMap(Size size)
    {
        var map = new SeismicMapControl();
        map.Measure(size);
        map.Arrange(new Rect(size));
        map.SetRegion(MapRegion.EastAsia);
        return map;
    }

    private static Earthquake History(string id, double latitude, double longitude) => new()
    {
        EventId = id, Source = "CENC", Kind = EarthquakeKind.History,
        OriginTime = DateTimeOffset.Now.AddMinutes(-10), Location = id,
        Latitude = latitude, Longitude = longitude, DepthKm = 10, Magnitude = 4
    };

    private static Earthquake Warning(string id, string source, double latitude, double longitude) => new()
    {
        EventId = id, Source = source, Kind = EarthquakeKind.EarlyWarning,
        OriginTime = DateTimeOffset.Now.AddSeconds(-30), Location = id,
        Latitude = latitude, Longitude = longitude, DepthKm = 10, Magnitude = 5
    };

    private static Point Project(SeismicMapControl map, double longitude, double latitude) =>
        (Point)Call(map, "Project", longitude, latitude)!;

    private static double Scale(SeismicMapControl map)
    {
        var transform = Field(map, "_mapTransform");
        return (double)transform.GetType().GetProperty("Scale")!.GetValue(transform)!;
    }

    private static Dictionary<Earthquake, Point> Markers(SeismicMapControl map) =>
        (Dictionary<Earthquake, Point>)Field(map, "_markerPoints");

    private static object Field(object target, string name) =>
        (target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Missing field {name}.")).GetValue(target)!;

    private static object? Call(object target, string name, params object[] arguments) =>
        (target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Missing method {name}.")).Invoke(target, arguments);

    private static DrawingGroup Render(SeismicMapControl map)
    {
        var drawing = new DrawingGroup();
        using var context = drawing.Open();
        Call(map, "OnRender", context);
        return drawing;
    }

    private static byte[] Pixels(Drawing drawing, Size size)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) context.DrawDrawing(drawing);
        var width = (int)size.Width;
        var height = (int)size.Height;
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    private static IEnumerable<Rect> ImageBounds(Drawing drawing, Matrix parent)
    {
        if (drawing is ImageDrawing image)
        {
            yield return new MatrixTransform(parent).TransformBounds(image.Rect);
        }
        else if (drawing is DrawingGroup group)
        {
            var matrix = group.Transform?.Value ?? Matrix.Identity;
            matrix.Append(parent);
            foreach (var child in group.Children)
                foreach (var bounds in ImageBounds(child, matrix)) yield return bounds;
        }
    }

    private static bool Covers(Rect outer, Rect inner) => outer.Left <= inner.Left + 0.000001 &&
        outer.Top <= inner.Top + 0.000001 && outer.Right >= inner.Right - 0.000001 && outer.Bottom >= inner.Bottom - 0.000001;

    private static void Near(double actual, double expected, string message)
    {
        if (!double.IsFinite(actual) || Math.Abs(actual - expected) > 0.000001)
            throw new InvalidOperationException($"{message} Expected {expected:0.########}, actual {actual:0.########}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
