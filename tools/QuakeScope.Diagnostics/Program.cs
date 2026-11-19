using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuakeScope;
using QuakeScope.Controls;
using QuakeScope.Models;
using QuakeScope.Services;

internal static class Program
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Type MapType = typeof(SeismicMapControl);

    [STAThread]
    private static void Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        ThemeManager.Apply(AppThemeMode.Dark);
        var composition = args.Contains("--composition");
        var frameCount = args.Contains("--quick") ? 50 : 160;
        var blank = args.Contains("--blank");
        var results = new List<object>();
        foreach (var (width, height, region, warnings) in new[]
                 { (1440, 900, MapRegion.EastAsia, false), (1920, 1080, MapRegion.Japan, true) })
        {
            var map = new SeismicMapControl();
            map.Measure(new Size(width, height));
            map.Arrange(new Rect(0, 0, width, height));
            map.SetRegion(region);
            var random = new Random(42);
            map.SetEarthquakes(Enumerable.Range(0, blank ? 0 : 100).Select(i => new Earthquake
            {
                EventId = $"fixture-{i}", Source = i % 2 == 0 ? "JMA" : "CENC",
                Kind = EarthquakeKind.History, OriginTime = DateTimeOffset.UtcNow.AddMinutes(-i),
                Longitude = 100 + random.NextDouble() * 45, Latitude = 20 + random.NextDouble() * 30,
                Magnitude = 2 + random.NextDouble() * 5, Location = $"测试震中 {i}"
            }));
            var warningFixtures = warnings && !blank ? new[]
            {
                Warning("demo-1", 139.9, 36.1, 40, 21), Warning("demo-2", 135.5, 34.7, 15, 36)
            } : [];
            map.SetEarlyWarnings(warningFixtures);

            var visual = new DrawingVisual();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            var render = MapType.GetMethod("OnRender", Private)!;
            void Frame()
            {
                using (var dc = visual.RenderOpen()) render.Invoke(map, [dc]);
                bitmap.Clear();
                bitmap.Render(visual);
            }

            Frame();
            var initialBounds = MapType.GetField("_bounds", Private)!.GetValue(map)!;
            var boundsType = initialBounds.GetType();
            var offset = boundsType.GetMethod("Offset")!;
            var begin = MapType.GetMethod("BeginPan", Private);
            var pan = MapType.GetMethod("PanTo", Private);
            var end = MapType.GetMethod("EndPan", Private);
            var legacyTransformType = MapType.GetNestedType("MapTransform", BindingFlags.NonPublic)!;
            var legacyTransform = legacyTransformType.GetMethod("Create")!.Invoke(null, [initialBounds, new Size(width, height)])!;
            var legacyUnproject = legacyTransformType.GetMethod("Unproject")!;
            var startCoordinate = legacyUnproject.Invoke(legacyTransform, [new Point(width / 2d, height / 2d)])!;
            var coordinateType = startCoordinate.GetType();
            double Longitude(object coordinate) => (double)coordinateType.GetProperty("Longitude")!.GetValue(coordinate)!;
            double Latitude(object coordinate) => (double)coordinateType.GetProperty("Latitude")!.GetValue(coordinate)!;
            if (begin is not null) begin.Invoke(map, [new Point(width / 2d, height / 2d)]);
            else MapType.GetField("_dragStart", Private)!.SetValue(map, new Point(width / 2d, height / 2d));

            void Move(int i)
            {
                for (var index = 0; index < warningFixtures.Length; index++)
                    warningFixtures[index].OriginTime = DateTimeOffset.UtcNow.AddSeconds(index == 0 ? -21 : -36);
                var phase = i * Math.PI / 40;
                if (pan is not null) pan.Invoke(map, [new Point(width / 2d + 80 * Math.Sin(phase), height / 2d + 40 * Math.Cos(phase))]);
                else
                {
                    var coordinate = legacyUnproject.Invoke(legacyTransform,
                        [new Point(width / 2d + 80 * Math.Sin(phase), height / 2d + 40 * Math.Cos(phase))])!;
                    MapType.GetField("_bounds", Private)!.SetValue(map, offset.Invoke(initialBounds,
                        [Longitude(startCoordinate) - Longitude(coordinate), Latitude(startCoordinate) - Latitude(coordinate)]));
                }
                map.InvalidateVisual();
            }

            if (composition)
            {
                // Uses this process's own WPF window; no synthetic desktop input or external data.
                var window = new Window { Width = width, Height = height, Content = map, Title = "QuakeScope rendering benchmark",
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false };
                var dispatcherFrame = new DispatcherFrame();
                var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
                timeout.Tick += (_, _) => { dispatcherFrame.Continue = false; timeout.Stop(); };
                var intervals = new List<double>();
                var frameIndex = 0;
                TimeSpan? previous = null;
                EventHandler? handler = null;
                handler = (_, e) =>
                {
                    var time = ((RenderingEventArgs)e).RenderingTime;
                    if (previous == time) return;
                    if (previous is { } last && frameIndex >= 20) intervals.Add((time - last).TotalMilliseconds);
                    previous = time;
                    Move(frameIndex++);
                    if (frameIndex < frameCount) return;
                    CompositionTarget.Rendering -= handler;
                    dispatcherFrame.Continue = false;
                };
                window.Show();
                window.UpdateLayout();
                if (end is not null) end.Invoke(map, null);
                if (begin is not null) begin.Invoke(map, [new Point(map.ActualWidth / 2, map.ActualHeight / 2)]);
                CompositionTarget.Rendering += handler;
                timeout.Start();
                Dispatcher.PushFrame(dispatcherFrame);
                timeout.Stop();
                CompositionTarget.Rendering -= handler;
                window.Close();
                if (intervals.Count == 0) throw new InvalidOperationException("No WPF composition callbacks were observed.");
                intervals.Sort();
                if (frameIndex != frameCount) throw new TimeoutException($"Only {frameIndex}/{frameCount} frames completed.");
                results.Add(new { size = $"{width}x{height}", viewportWidth = map.ActualWidth, viewportHeight = map.ActualHeight,
                    region = region.ToString(), frames = intervals.Count,
                    medianMs = intervals[intervals.Count / 2], p95Ms = intervals[(int)(intervals.Count * .95)],
                    callbackFps = 1000 / intervals.Average(), measurement = "WPF CompositionTarget.Rendering callback intervals, not GPU presentation timestamps" });
                if (end is not null) end.Invoke(map, null);
                continue;
            }

            var timings = new List<double>();
            var recording = new List<double>();
            long allocated = 0;
            for (var i = 0; i < frameCount; i++)
            {
                Move(i);
                var before = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                using (var dc = visual.RenderOpen()) render.Invoke(map, [dc]);
                var recordMs = watch.Elapsed.TotalMilliseconds;
                bitmap.Clear();
                bitmap.Render(visual);
                watch.Stop();
                if (i < 20) continue;
                timings.Add(watch.Elapsed.TotalMilliseconds);
                recording.Add(recordMs);
                allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            timings.Sort();
            recording.Sort();
            results.Add(new
            {
                size = $"{width}x{height}", region = region.ToString(), earthquakeCount = 100,
                warningCount = warnings ? 2 : 0, frames = timings.Count,
                medianMs = timings[timings.Count / 2], p95Ms = timings[(int)(timings.Count * .95)],
                recordingMedianMs = recording[recording.Count / 2], allocatedBytesPerFrame = allocated / timings.Count,
                measurement = "WPF DrawingContext recording + synchronous RenderTargetBitmap raster; not display FPS"
            });
            if (end is not null) end.Invoke(map, null);
            else MapType.GetField("_dragStart", Private)!.SetValue(map, null);
            Frame();
        }
        var json = JsonSerializer.Serialize(new { timestamp = DateTimeOffset.Now, renderTier = RenderCapability.Tier >> 16, results },
            new JsonSerializerOptions { WriteIndented = true });
        Console.WriteLine(json);
        if (args.LastOrDefault() is { } output && !output.StartsWith("--"))
        {
            var path = Path.GetFullPath(output);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json);
        }
        app.Shutdown();
    }

    private static Earthquake Warning(string id, double lon, double lat, double depth, int seconds) => new()
    {
        EventId = id, Source = "JMA EEW", Kind = EarthquakeKind.EarlyWarning,
        OriginTime = DateTimeOffset.UtcNow.AddSeconds(-seconds), Longitude = lon, Latitude = lat,
        DepthKm = depth, Magnitude = 5.4, Location = "演示预警"
    };
}
