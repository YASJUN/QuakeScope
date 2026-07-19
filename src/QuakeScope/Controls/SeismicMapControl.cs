using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using QuakeScope.Models;
using QuakeScope.Services;

namespace QuakeScope.Controls;

public sealed class SeismicMapControl : FrameworkElement
{
    private static readonly Brush OceanBrush = FrozenBrush("#08151C");
    private static readonly Brush LandBrush = FrozenBrush("#142630");
    private static readonly Pen CoastPen = FrozenPen("#2B4652", 0.8);
    private static readonly Pen GridPen = FrozenPen("#18303B", 0.65);
    private static readonly Brush GridTextBrush = FrozenBrush("#4E6874");
    private static readonly Brush LabelBrush = FrozenBrush("#8098A3");
    private static readonly Brush SelectedBrush = FrozenBrush("#FFFFFF");
    private static readonly Brush CencBrush = FrozenBrush("#43D1C1");
    private static readonly Brush JmaBrush = FrozenBrush("#58A9FF");
    private static readonly Brush SichuanBrush = FrozenBrush("#C18BFF");
    private static readonly Brush MinorBrush = FrozenBrush("#4CC9B8");
    private static readonly Brush LightBrush = FrozenBrush("#E7C84B");
    private static readonly Brush StrongBrush = FrozenBrush("#FF974A");
    private static readonly Brush SevereBrush = FrozenBrush("#F25555");
    private static readonly Brush ChinaProvinceBrush = FrozenBrush("#193039");
    private static readonly Pen ChinaBoundaryPen = FrozenPen("#4F6C77", 0.8);
    private static readonly Pen PWavePen = FrozenPen("#4B9EFF", 2.2);
    private static readonly Pen SWavePen = FrozenPen("#FF5757", 3);
    private static readonly Brush PWaveTextBrush = FrozenBrush("#83BCFF");
    private static readonly Brush SWaveTextBrush = FrozenBrush("#FF8585");

    private readonly List<List<GeoPoint>> _landPolygons = [];
    private readonly List<List<GeoPoint>> _chinaPolygons = [];
    private readonly Dictionary<Earthquake, Point> _markerPoints = [];
    private readonly DispatcherTimer _animationTimer;
    private readonly TravelTimeCalculator _travelTimes = new();
    private IReadOnlyList<Earthquake> _earthquakes = [];
    private IReadOnlyList<Earthquake> _earlyWarnings = [];
    private Earthquake? _selectedEarthquake;
    private MapBounds _bounds = MapBounds.EastAsia;
    private Point? _dragStart;
    private MapBounds _dragBounds;
    private DrawingGroup? _baseMapDrawing;
    private MapBounds _baseMapBounds;
    private Size _baseMapSize;

    public event EventHandler<Earthquake?>? SelectedEarthquakeChanged;

    public SeismicMapControl()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = Cursors.Cross;
        SnapsToDevicePixels = true;
        LoadLandGeometry();
        LoadGeoJsonResource("/QuakeScope;component/Assets/ChinaPRC.json", _chinaPolygons, 0.008);

        _animationTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _animationTimer.Tick += (_, _) =>
        {
            if (_earlyWarnings.Count > 0) InvalidateVisual();
        };
        Loaded += (_, _) => _animationTimer.Start();
        Unloaded += (_, _) => _animationTimer.Stop();
    }

    public void SetEarthquakes(IEnumerable<Earthquake> earthquakes)
    {
        _earthquakes = earthquakes.Where(item => item.Kind == EarthquakeKind.History).ToList();
        InvalidateVisual();
    }

    public void SetEarlyWarnings(IEnumerable<Earthquake> warnings)
    {
        _earlyWarnings = warnings.Where(item => item.Kind == EarthquakeKind.EarlyWarning).ToList();
        InvalidateVisual();
    }

    public void SelectEarthquake(Earthquake? earthquake, bool center = false)
    {
        _selectedEarthquake = earthquake;
        if (center && earthquake is not null && !_bounds.Contains(earthquake.Longitude, earthquake.Latitude))
        {
            var lonSpan = Math.Min(_bounds.LongitudeSpan, 55);
            var latSpan = Math.Min(_bounds.LatitudeSpan, 35);
            _bounds = MapBounds.Centered(earthquake.Longitude, earthquake.Latitude, lonSpan, latSpan);
        }
        InvalidateVisual();
    }

    public void SetRegion(MapRegion region)
    {
        _bounds = region switch
        {
            MapRegion.China => MapBounds.China,
            MapRegion.Japan => MapBounds.Japan,
            MapRegion.World => MapBounds.World,
            _ => MapBounds.EastAsia
        };
        InvalidateVisual();
    }

    public void Zoom(double factor) => ZoomAt(factor, new Point(ActualWidth / 2, ActualHeight / 2));

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        context.DrawRectangle(OceanBrush, null, new Rect(RenderSize));
        if (ActualWidth <= 1 || ActualHeight <= 1) return;

        EnsureBaseMapDrawing();
        if (_baseMapDrawing is not null) context.DrawDrawing(_baseMapDrawing);
        DrawEarthquakes(context);
        DrawEarlyWarnings(context);
    }

    private void EnsureBaseMapDrawing()
    {
        var size = new Size(ActualWidth, ActualHeight);
        if (_baseMapDrawing is not null && _baseMapBounds == _bounds && _baseMapSize == size) return;

        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            DrawCoordinateGrid(context);
            DrawLand(context);
            DrawChinaBoundaries(context);
            DrawPlaceLabels(context);
        }
        drawing.Freeze();
        _baseMapDrawing = drawing;
        _baseMapBounds = _bounds;
        _baseMapSize = size;
    }

    private void DrawCoordinateGrid(DrawingContext context)
    {
        var longitudeStep = _bounds.LongitudeSpan > 200 ? 30 : _bounds.LongitudeSpan > 80 ? 10 : 5;
        var latitudeStep = _bounds.LatitudeSpan > 100 ? 20 : _bounds.LatitudeSpan > 45 ? 10 : 5;
        var typeface = new Typeface("Segoe UI");

        for (var lon = Math.Ceiling(_bounds.MinLongitude / longitudeStep) * longitudeStep;
             lon <= _bounds.MaxLongitude; lon += longitudeStep)
        {
            var x = Project(lon, _bounds.MinLatitude).X;
            context.DrawLine(GridPen, new Point(x, 0), new Point(x, ActualHeight));
            var text = MakeText($"{Math.Abs(lon):0}°{(lon >= 0 ? "E" : "W")}", typeface, 10, GridTextBrush);
            context.DrawText(text, new Point(x + 4, ActualHeight - 18));
        }

        for (var lat = Math.Ceiling(_bounds.MinLatitude / latitudeStep) * latitudeStep;
             lat <= _bounds.MaxLatitude; lat += latitudeStep)
        {
            var y = Project(_bounds.MinLongitude, lat).Y;
            context.DrawLine(GridPen, new Point(0, y), new Point(ActualWidth, y));
            var text = MakeText($"{Math.Abs(lat):0}°{(lat >= 0 ? "N" : "S")}", typeface, 10, GridTextBrush);
            context.DrawText(text, new Point(7, y + 3));
        }
    }

    private void DrawLand(DrawingContext context)
    {
        DrawPolygons(context, _landPolygons, LandBrush, CoastPen);
    }

    private void DrawChinaBoundaries(DrawingContext context)
    {
        DrawPolygons(context, _chinaPolygons, ChinaProvinceBrush, ChinaBoundaryPen);
    }

    private void DrawPolygons(DrawingContext context, IEnumerable<List<GeoPoint>> polygons, Brush fill, Pen border)
    {
        foreach (var polygon in polygons)
        {
            if (polygon.Count < 3 || !PolygonMayBeVisible(polygon)) continue;
            var geometry = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (var sink = geometry.Open())
            {
                sink.BeginFigure(Project(polygon[0].Longitude, polygon[0].Latitude), true, true);
                var points = polygon.Skip(1)
                    .Select(point => Project(WrapLongitude(point.Longitude), point.Latitude))
                    .ToList();
                sink.PolyLineTo(points, true, false);
            }
            geometry.Freeze();
            context.DrawGeometry(fill, border, geometry);
        }
    }

    private void DrawPlaceLabels(DrawingContext context)
    {
        var labels = new (string Name, double Longitude, double Latitude)[]
        {
            ("北京", 116.41, 39.90), ("成都", 104.07, 30.67), ("上海", 121.47, 31.23),
            ("台北", 121.56, 25.04), ("东京", 139.69, 35.68), ("大阪", 135.50, 34.69),
            ("札幌", 141.35, 43.06), ("福冈", 130.40, 33.59), ("首尔", 126.98, 37.57)
        };
        var typeface = new Typeface("Microsoft YaHei UI");
        foreach (var label in labels)
        {
            if (!_bounds.Contains(label.Longitude, label.Latitude)) continue;
            var point = Project(label.Longitude, label.Latitude);
            context.DrawEllipse(LabelBrush, null, point, 1.8, 1.8);
            var text = MakeText(label.Name, typeface, 10.5, LabelBrush);
            context.DrawText(text, new Point(point.X + 5, point.Y - 7));
        }
    }

    private void DrawEarthquakes(DrawingContext context)
    {
        _markerPoints.Clear();
        foreach (var earthquake in _earthquakes.OrderBy(item => item.Magnitude))
        {
            if (!_bounds.Contains(earthquake.Longitude, earthquake.Latitude)) continue;
            var point = Project(earthquake.Longitude, earthquake.Latitude);
            _markerPoints[earthquake] = point;
            var radius = Math.Clamp(3.5 + earthquake.Magnitude * 1.3, 6, 15);
            var severityBrush = SeverityBrush(earthquake.Magnitude);
            var sourcePen = new Pen(SourceBrush(earthquake.Source), 2.2);
            sourcePen.Freeze();

            context.DrawEllipse(severityBrush, sourcePen, point, radius, radius);
            if (ReferenceEquals(earthquake, _selectedEarthquake))
            {
                context.DrawEllipse(null, new Pen(SelectedBrush, 2), point, radius + 5, radius + 5);
                DrawMarkerLabel(context, earthquake, point, radius);
            }
        }
    }

    private void DrawEarlyWarnings(DrawingContext context)
    {
        var now = DateTimeOffset.Now;
        foreach (var warning in _earlyWarnings.OrderBy(item => item.OriginTime))
        {
            var elapsedSeconds = Math.Max(0, (now - warning.OriginTime).TotalSeconds);
            var radii = _travelTimes.Calculate(warning.DepthKm, elapsedSeconds);
            DrawWaveCircle(context, warning, radii.PWaveKm, PWavePen, PWaveTextBrush, "P");
            DrawWaveCircle(context, warning, radii.SWaveKm, SWavePen, SWaveTextBrush, "S");

            if (!_bounds.Contains(warning.Longitude, warning.Latitude)) continue;
            var point = Project(warning.Longitude, warning.Latitude);
            _markerPoints[warning] = point;
            var sourcePen = new Pen(SourceBrush(warning.Source), 2.4);
            sourcePen.Freeze();
            context.DrawEllipse(SeverityBrush(warning.Magnitude), sourcePen, point, 11, 11);
            context.DrawLine(new Pen(SelectedBrush, 1.5), new Point(point.X - 16, point.Y), new Point(point.X + 16, point.Y));
            context.DrawLine(new Pen(SelectedBrush, 1.5), new Point(point.X, point.Y - 16), new Point(point.X, point.Y + 16));

            if (ReferenceEquals(warning, _selectedEarthquake))
            {
                context.DrawEllipse(null, new Pen(SelectedBrush, 2), point, 18, 18);
                DrawMarkerLabel(context, warning, point, 18);
            }
        }
    }

    private void DrawWaveCircle(
        DrawingContext context, Earthquake warning, double radiusKm, Pen pen, Brush labelBrush, string label)
    {
        if (radiusKm <= 0.5) return;
        var geometry = new StreamGeometry();
        using (var sink = geometry.Open())
        {
            var first = DestinationPoint(warning.Latitude, warning.Longitude, radiusKm, 0);
            sink.BeginFigure(Project(first.Longitude, first.Latitude), false, true);
            var points = new List<Point>(72);
            for (var bearing = 5; bearing < 360; bearing += 5)
            {
                var destination = DestinationPoint(warning.Latitude, warning.Longitude, radiusKm, bearing);
                points.Add(Project(destination.Longitude, destination.Latitude));
            }
            sink.PolyLineTo(points, true, false);
        }
        geometry.Freeze();
        context.DrawGeometry(null, pen, geometry);

        var labelBearing = label == "P" ? 315 : 45;
        var labelPosition = DestinationPoint(warning.Latitude, warning.Longitude, radiusKm, labelBearing);
        if (!_bounds.Contains(labelPosition.Longitude, labelPosition.Latitude)) return;
        var labelPoint = Project(labelPosition.Longitude, labelPosition.Latitude);
        var text = MakeText($"{label} {radiusKm:0} km", new Typeface("Segoe UI Semibold"), 10, labelBrush);
        context.DrawRoundedRectangle(FrozenBrush("#D9091218"), null,
            new Rect(labelPoint.X - text.Width / 2 - 5, labelPoint.Y - 17, text.Width + 10, 16), 3, 3);
        context.DrawText(text, new Point(labelPoint.X - text.Width / 2, labelPoint.Y - 16));
    }

    private static GeoPoint DestinationPoint(double latitude, double longitude, double distanceKm, double bearingDegrees)
    {
        const double earthRadiusKm = 6371.0088;
        var angularDistance = distanceKm / earthRadiusKm;
        var bearing = DegreesToRadians(bearingDegrees);
        var latitudeRadians = DegreesToRadians(latitude);
        var longitudeRadians = DegreesToRadians(longitude);
        var destinationLatitude = Math.Asin(
            Math.Sin(latitudeRadians) * Math.Cos(angularDistance) +
            Math.Cos(latitudeRadians) * Math.Sin(angularDistance) * Math.Cos(bearing));
        var destinationLongitude = longitudeRadians + Math.Atan2(
            Math.Sin(bearing) * Math.Sin(angularDistance) * Math.Cos(latitudeRadians),
            Math.Cos(angularDistance) - Math.Sin(latitudeRadians) * Math.Sin(destinationLatitude));
        var normalizedLongitude = (RadiansToDegrees(destinationLongitude) + 540) % 360 - 180;
        return new GeoPoint(normalizedLongitude, RadiansToDegrees(destinationLatitude));
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180;
    private static double RadiansToDegrees(double radians) => radians * 180 / Math.PI;

    private void DrawMarkerLabel(DrawingContext context, Earthquake earthquake, Point point, double radius)
    {
        var title = MakeText(earthquake.Location, new Typeface("Microsoft YaHei UI"), 12, SelectedBrush);
        var subtitleText = earthquake.Kind == EarthquakeKind.EarlyWarning
            ? $"EEW · {earthquake.MagnitudeText} · +{Math.Max(0, (DateTimeOffset.Now - earthquake.OriginTime).TotalSeconds):0}s"
            : $"{earthquake.MagnitudeText}  ·  {earthquake.LocalTimeText}";
        var subtitle = MakeText(subtitleText,
            new Typeface("Segoe UI Semibold"), 10.5, FrozenBrush("#BFD0D7"));
        var width = Math.Max(title.Width, subtitle.Width) + 18;
        var height = 48d;
        var x = Math.Clamp(point.X + radius + 8, 8, Math.Max(8, ActualWidth - width - 8));
        var y = Math.Clamp(point.Y - height / 2, 8, Math.Max(8, ActualHeight - height - 8));
        context.DrawRoundedRectangle(FrozenBrush("#E6142028"), FrozenPen("#526C78", 1),
            new Rect(x, y, width, height), 5, 5);
        context.DrawText(title, new Point(x + 9, y + 6));
        context.DrawText(subtitle, new Point(x + 9, y + 27));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var position = e.GetPosition(this);
        var hit = _markerPoints
            .Select(pair => (pair.Key, Distance: (pair.Value - position).Length))
            .Where(item => item.Distance <= 18)
            .OrderBy(item => item.Distance)
            .FirstOrDefault();

        if (hit.Key is not null)
        {
            _selectedEarthquake = hit.Key;
            SelectedEarthquakeChanged?.Invoke(this, hit.Key);
            InvalidateVisual();
            return;
        }

        _dragStart = position;
        _dragBounds = _bounds;
        Cursor = Cursors.SizeAll;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragStart is null || e.LeftButton != MouseButtonState.Pressed) return;
        var position = e.GetPosition(this);
        var delta = position - _dragStart.Value;
        var lonDelta = -delta.X / ActualWidth * _dragBounds.LongitudeSpan;
        var latDelta = delta.Y / ActualHeight * _dragBounds.LatitudeSpan;
        _bounds = _dragBounds.Offset(lonDelta, latDelta);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _dragStart = null;
        Cursor = Cursors.Cross;
        ReleaseMouseCapture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        ZoomAt(e.Delta > 0 ? 0.78 : 1.28, e.GetPosition(this));
        e.Handled = true;
    }

    private void ZoomAt(double factor, Point anchor)
    {
        if (ActualWidth <= 1 || ActualHeight <= 1) return;
        var coordinate = Unproject(anchor);
        var newLonSpan = Math.Clamp(_bounds.LongitudeSpan * factor, 4, 360);
        var newLatSpan = Math.Clamp(_bounds.LatitudeSpan * factor, 3, 155);
        var xRatio = anchor.X / ActualWidth;
        var yRatio = anchor.Y / ActualHeight;
        _bounds = new MapBounds(
            coordinate.Longitude - newLonSpan * xRatio,
            coordinate.Longitude + newLonSpan * (1 - xRatio),
            coordinate.Latitude - newLatSpan * (1 - yRatio),
            coordinate.Latitude + newLatSpan * yRatio).Clamp();
        InvalidateVisual();
    }

    private Point Project(double longitude, double latitude)
    {
        var x = (longitude - _bounds.MinLongitude) / _bounds.LongitudeSpan * ActualWidth;
        var y = (_bounds.MaxLatitude - latitude) / _bounds.LatitudeSpan * ActualHeight;
        return new Point(x, y);
    }

    private GeoPoint Unproject(Point point) => new(
        _bounds.MinLongitude + point.X / ActualWidth * _bounds.LongitudeSpan,
        _bounds.MaxLatitude - point.Y / ActualHeight * _bounds.LatitudeSpan);

    private bool PolygonMayBeVisible(IReadOnlyCollection<GeoPoint> polygon)
    {
        var minLon = polygon.Min(point => point.Longitude);
        var maxLon = polygon.Max(point => point.Longitude);
        var minLat = polygon.Min(point => point.Latitude);
        var maxLat = polygon.Max(point => point.Latitude);
        return maxLon >= _bounds.MinLongitude && minLon <= _bounds.MaxLongitude &&
               maxLat >= _bounds.MinLatitude && minLat <= _bounds.MaxLatitude;
    }

    private void LoadLandGeometry()
    {
        LoadGeoJsonResource("/QuakeScope;component/Assets/countries.geo.json", _landPolygons, 0, excludeChina: true);
    }

    private void LoadGeoJsonResource(
        string resourcePath, List<List<GeoPoint>> target, double minimumStep, bool excludeChina = false)
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri(resourcePath, UriKind.Relative));
            if (resource is null) return;
            using var document = JsonDocument.Parse(resource.Stream);
            foreach (var feature in document.RootElement.GetProperty("features").EnumerateArray())
            {
                if (excludeChina && feature.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("name", out var name) && name.GetString() == "China")
                    continue;
                var geometry = feature.GetProperty("geometry");
                if (geometry.ValueKind == JsonValueKind.Null) continue;
                var type = geometry.GetProperty("type").GetString();
                var coordinates = geometry.GetProperty("coordinates");
                if (type == "Polygon") AddPolygon(coordinates, target, minimumStep);
                else if (type == "MultiPolygon")
                    foreach (var polygon in coordinates.EnumerateArray()) AddPolygon(polygon, target, minimumStep);
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            // The data layer remains usable even if an embedded map asset is unavailable.
        }
    }

    private static void AddPolygon(JsonElement polygon, List<List<GeoPoint>> target, double minimumStep)
    {
        foreach (var ring in polygon.EnumerateArray())
        {
            var points = new List<GeoPoint>();
            GeoPoint? previous = null;
            foreach (var coordinate in ring.EnumerateArray())
            {
                var values = coordinate.EnumerateArray().ToArray();
                if (values.Length < 2) continue;
                var point = new GeoPoint(values[0].GetDouble(), values[1].GetDouble());
                if (previous is not null && minimumStep > 0 &&
                    Math.Abs(point.Longitude - previous.Value.Longitude) < minimumStep &&
                    Math.Abs(point.Latitude - previous.Value.Latitude) < minimumStep)
                    continue;
                points.Add(point);
                previous = point;
            }
            if (points.Count >= 3) target.Add(points);
        }
    }

    private static double WrapLongitude(double longitude) => longitude;

    private static Brush SourceBrush(string source)
    {
        if (source.Contains("JMA", StringComparison.OrdinalIgnoreCase)) return JmaBrush;
        if (source.Contains("四川", StringComparison.OrdinalIgnoreCase)) return SichuanBrush;
        return CencBrush;
    }

    private static Brush SeverityBrush(double magnitude) => magnitude switch
    {
        >= 6 => SevereBrush,
        >= 5 => StrongBrush,
        >= 3.5 => LightBrush,
        _ => MinorBrush
    };

    private FormattedText MakeText(string text, Typeface typeface, double size, Brush brush) =>
        new(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            typeface, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static SolidColorBrush FrozenBrush(string color)
    {
        var value = color.StartsWith('#') && color.Length == 9
            ? Color.FromArgb(
                Convert.ToByte(color.Substring(1, 2), 16),
                Convert.ToByte(color.Substring(3, 2), 16),
                Convert.ToByte(color.Substring(5, 2), 16),
                Convert.ToByte(color.Substring(7, 2), 16))
            : (Color)ColorConverter.ConvertFromString(color);
        var brush = new SolidColorBrush(value);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(string color, double thickness)
    {
        var pen = new Pen(FrozenBrush(color), thickness);
        pen.Freeze();
        return pen;
    }

    private readonly record struct GeoPoint(double Longitude, double Latitude);
}

public enum MapRegion
{
    EastAsia,
    China,
    Japan,
    World
}

internal readonly record struct MapBounds(
    double MinLongitude, double MaxLongitude, double MinLatitude, double MaxLatitude)
{
    public static MapBounds EastAsia => new(70, 160, 10, 60);
    public static MapBounds China => new(72, 137, 16, 55);
    public static MapBounds Japan => new(122, 153, 24, 47);
    public static MapBounds World => new(-180, 180, -65, 85);
    public double LongitudeSpan => MaxLongitude - MinLongitude;
    public double LatitudeSpan => MaxLatitude - MinLatitude;

    public bool Contains(double longitude, double latitude) => longitude >= MinLongitude && longitude <= MaxLongitude &&
        latitude >= MinLatitude && latitude <= MaxLatitude;

    public MapBounds Offset(double longitude, double latitude) =>
        new MapBounds(MinLongitude + longitude, MaxLongitude + longitude,
            MinLatitude + latitude, MaxLatitude + latitude).Clamp();

    public MapBounds Clamp()
    {
        var minLat = Math.Max(-85, MinLatitude);
        var maxLat = Math.Min(85, MaxLatitude);
        if (minLat == -85) maxLat = minLat + LatitudeSpan;
        if (maxLat == 85) minLat = maxLat - LatitudeSpan;
        return new MapBounds(Math.Max(-180, MinLongitude), Math.Min(180, MaxLongitude), minLat, maxLat);
    }

    public static MapBounds Centered(double longitude, double latitude, double longitudeSpan, double latitudeSpan) =>
        new MapBounds(longitude - longitudeSpan / 2, longitude + longitudeSpan / 2,
            latitude - latitudeSpan / 2, latitude + latitudeSpan / 2).Clamp();
}
