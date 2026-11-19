using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuakeScope.Models;
using QuakeScope.Services;

namespace QuakeScope.Controls;

public sealed class SeismicMapControl : FrameworkElement
{
    private Brush OceanBrush = Brushes.Transparent;
    private Brush LandBrush = Brushes.Transparent;
    private Pen CoastPen = new(Brushes.Transparent, 0.8);
    private Pen GridPen = new(Brushes.Transparent, 0.65);
    private Brush GridTextBrush = Brushes.Transparent;
    private Brush LabelBrush = Brushes.Transparent;
    private Brush SelectedBrush = Brushes.White;
    private static readonly Brush MinorBrush = FrozenBrush("#4CC9B8");
    private static readonly Brush LightBrush = FrozenBrush("#E7C84B");
    private static readonly Brush StrongBrush = FrozenBrush("#FF974A");
    private static readonly Brush SevereBrush = FrozenBrush("#F25555");
    private Brush ChinaProvinceBrush = Brushes.Transparent;
    private Pen ChinaBoundaryPen = new(Brushes.Transparent, 0.8);
    private Brush JapanPrefectureBrush = Brushes.Transparent;
    private Pen JapanPrefecturePen = new(Brushes.Transparent, 0.8);
    private Pen JapanSeismicAreaPen = new(Brushes.Transparent, 0.45);
    private static readonly Pen PWavePen = FrozenPen("#4B9EFF", 2.2);
    private static readonly Pen SWavePen = FrozenPen("#FF5757", 3);
    private static readonly Brush PWaveTextBrush = FrozenBrush("#83BCFF");
    private static readonly Brush SWaveTextBrush = FrozenBrush("#FF8585");
    private static readonly Pen CencMarkerPen = FrozenPen("#43D1C1", 2.2);
    private static readonly Pen JmaMarkerPen = FrozenPen("#58A9FF", 2.2);
    private static readonly Pen SichuanMarkerPen = FrozenPen("#C18BFF", 2.2);
    private static readonly Pen CencWarningPen = FrozenPen("#43D1C1", 2.4);
    private static readonly Pen JmaWarningPen = FrozenPen("#58A9FF", 2.4);
    private static readonly Pen SichuanWarningPen = FrozenPen("#C18BFF", 2.4);

    private readonly List<List<GeoPoint>> _landPolygons = [];
    private readonly List<List<GeoPoint>> _chinaPolygons = [];
    private readonly List<List<GeoPoint>> _japanPrefecturePolygons = [];
    private readonly List<List<GeoPoint>> _japanSeismicAreaPolygons = [];
    private readonly Dictionary<Earthquake, Point> _markerPoints = [];
    private readonly Dictionary<(MapRegion Region, Size Size), DrawingGroup> _presetBaseMapCache = [];
    private readonly DispatcherTimer _animationTimer;
    private readonly TravelTimeCalculator _travelTimes = new();
    private IReadOnlyList<Earthquake> _earthquakes = [];
    private IReadOnlyList<Earthquake> _earlyWarnings = [];
    private UserLocation? _userLocation;
    private bool _showWaveLabels = true;
    private Earthquake? _selectedEarthquake;
    private MapBounds _bounds = MapBounds.EastAsia;
    private MapRegion _region = MapRegion.EastAsia;
    private Point? _dragStart;
    private MapTransform _dragTransform;
    private Earthquake? _pendingClick;
    private bool _isPanning;
    private DrawingGroup? _baseMapDrawing;
    private BitmapSource? _baseMapBitmap;
    private const double BaseMapPadding = 192;
    private MapBounds _baseMapBounds;
    private Size _baseMapSize;
    private double _baseMapDpi;
    private MapTransform _mapTransform;
    private MapBounds _transformBounds;
    private Size _transformSize;

    public event EventHandler<Earthquake?>? SelectedEarthquakeChanged;

    public SeismicMapControl()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = Cursors.Cross;
        SnapsToDevicePixels = true;
        ApplyTheme();
        LoadLandGeometry();
        LoadGeoJsonResource("/QuakeScope;component/Assets/ChinaPRC.json", _chinaPolygons, 0.008);
        LoadGeoJsonResource(
            "/QuakeScope;component/Assets/japan-prefectures.json", _japanPrefecturePolygons, 0.003);
        LoadGeoJsonResource(
            "/QuakeScope;component/Assets/japan-seismic-areas.json", _japanSeismicAreaPolygons, 0.002);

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
        _earthquakes = earthquakes.Where(item => item.Kind == EarthquakeKind.History)
            .OrderBy(item => item.Magnitude)
            .ToList();
        InvalidateVisual();
    }

    public void SetEarlyWarnings(IEnumerable<Earthquake> warnings)
    {
        var next = warnings.Where(item => item.Kind == EarthquakeKind.EarlyWarning).ToList();
        if (_earlyWarnings.SequenceEqual(next)) return;
        _earlyWarnings = next;
        InvalidateVisual();
    }

    public void SetUserLocation(UserLocation? location)
    {
        _userLocation = location;
        InvalidateVisual();
    }

    public void SetShowWaveLabels(bool show)
    {
        _showWaveLabels = show;
        InvalidateVisual();
    }

    public void CenterOnLocation(UserLocation location)
    {
        EndPan();
        _bounds = MapBounds.Centered(location.Longitude, location.Latitude, 24, 16);
        InvalidateVisual();
    }

    public void ApplyTheme()
    {
        OceanBrush = ResourceBrush("MapOceanBrush", "#08151C");
        LandBrush = ResourceBrush("MapLandBrush", "#142630");
        CoastPen = new Pen(ResourceBrush("MapCoastBrush", "#2B4652"), 0.8);
        GridPen = new Pen(ResourceBrush("MapGridBrush", "#18303B"), 0.65);
        GridTextBrush = ResourceBrush("MapLabelBrush", "#4E6874");
        LabelBrush = ResourceBrush("MapLabelBrush", "#8098A3");
        SelectedBrush = ResourceBrush("PrimaryTextBrush", "#FFFFFF");
        ChinaProvinceBrush = ResourceBrush("MapChinaBrush", "#193039");
        ChinaBoundaryPen = new Pen(ResourceBrush("MapBoundaryBrush", "#4F6C77"), 0.8);
        JapanPrefectureBrush = ResourceBrush("MapJapanBrush", "#182D37");
        JapanPrefecturePen = new Pen(ResourceBrush("MapBoundaryBrush", "#718B96"), 0.8);
        JapanSeismicAreaPen = new Pen(ResourceBrush("MapCoastBrush", "#405A66"), 0.45);
        _presetBaseMapCache.Clear();
        _baseMapDrawing = null;
        _baseMapBitmap = null;
        InvalidateVisual();
    }

    public void SelectEarthquake(Earthquake? earthquake, bool center = false)
    {
        _selectedEarthquake = earthquake;
        if (center && earthquake is not null && WolfxJsonParser.HasUsableEpicenter(earthquake) &&
            !CoordinateIsVisible(earthquake.Longitude, earthquake.Latitude))
        {
            EndPan();
            var lonSpan = Math.Min(_bounds.LongitudeSpan, 55);
            var latSpan = Math.Min(_bounds.LatitudeSpan, 35);
            _bounds = MapBounds.Centered(earthquake.Longitude, earthquake.Latitude, lonSpan, latSpan);
        }
        InvalidateVisual();
    }

    public void SetRegion(MapRegion region)
    {
        EndPan();
        _region = region;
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

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        EndPan();
        base.OnRenderSizeChanged(sizeInfo);
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        context.DrawRectangle(OceanBrush, null, new Rect(RenderSize));
        if (ActualWidth <= 1 || ActualHeight <= 1) return;

        EnsureBaseMapDrawing();
        if (_baseMapDrawing is not null) DrawBaseMap(context);
        DrawEarthquakes(context);
        DrawEarlyWarnings(context);
        DrawUserLocation(context);
    }

    private void EnsureBaseMapDrawing()
    {
        var size = new Size(ActualWidth, ActualHeight);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (_baseMapDpi != dpi) _baseMapBitmap = null;
        _baseMapDpi = dpi;
        if (_baseMapDrawing is not null && _baseMapSize == size &&
            (_baseMapBounds == _bounds || BaseMapCoversViewport())) return;

        if (_presetBaseMapCache.Keys.Any(key => key.Size != size))
            _presetBaseMapCache.Clear();

        var isPreset = _bounds == BoundsForRegion(_region);
        var cacheKey = (_region, size);
        if (isPreset && _presetBaseMapCache.TryGetValue(cacheKey, out var cached))
        {
            _baseMapDrawing = cached;
            _baseMapBounds = _bounds;
            _baseMapSize = size;
            _baseMapBitmap = null;
            return;
        }

        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            DrawCoordinateGrid(context);
            DrawLand(context);
            DrawChinaBoundaries(context);
            DrawJapanBoundaries(context);
            DrawPlaceLabels(context);
        }
        drawing.Freeze();
        _baseMapDrawing = drawing;
        _baseMapBounds = _bounds;
        _baseMapSize = size;
        _baseMapBitmap = null;
        if (isPreset) _presetBaseMapCache[cacheKey] = drawing;
    }

    private bool BaseMapCoversViewport()
    {
        var matrix = BaseMapMatrix();
        if (Math.Abs(matrix.M11 - 1) > 0.000001) return false;
        var coverage = new MatrixTransform(matrix).TransformBounds(new Rect(-BaseMapPadding, -BaseMapPadding,
            ActualWidth + 2 * BaseMapPadding, ActualHeight + 2 * BaseMapPadding));
        return coverage.Contains(new Rect(RenderSize));
    }

    private void DrawBaseMap(DrawingContext context)
    {
        if (_baseMapBitmap is null)
        {
            // Rasterize once at display DPI. Panning reuses pixels instead of retessellating GeoJSON.
            // https://learn.microsoft.com/dotnet/desktop/wpf/advanced/optimizing-performance-2d-graphics-and-imaging
            var dpi = VisualTreeHelper.GetDpi(this);
            var width = ActualWidth + 2 * BaseMapPadding;
            var height = ActualHeight + 2 * BaseMapPadding;
            var scale = Math.Min(Math.Max(dpi.DpiScaleX, dpi.DpiScaleY), 8192 / Math.Max(width, height));
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new TranslateTransform(BaseMapPadding, BaseMapPadding));
                dc.DrawRectangle(OceanBrush, null, new Rect(-BaseMapPadding, -BaseMapPadding, width, height));
                dc.DrawDrawing(_baseMapDrawing);
                dc.Pop();
            }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale),
                (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            _baseMapBitmap = bitmap;
        }

        context.PushTransform(new MatrixTransform(BaseMapMatrix()));
        context.DrawImage(_baseMapBitmap, new Rect(-BaseMapPadding, -BaseMapPadding,
            _baseMapSize.Width + 2 * BaseMapPadding, _baseMapSize.Height + 2 * BaseMapPadding));
        context.Pop();
    }

    private Matrix BaseMapMatrix()
    {
        var oldTransform = MapTransform.Create(_baseMapBounds, _baseMapSize);
        EnsureMapTransform();
        var currentTransform = _mapTransform;
        var scale = currentTransform.Scale / oldTransform.Scale;
        var offsetX = (oldTransform.Left - currentTransform.Left) * currentTransform.Scale;
        var offsetY = (oldTransform.Top - currentTransform.Top) * currentTransform.Scale;
        return new Matrix(scale, 0, 0, scale, offsetX, offsetY);
    }

    private void DrawCoordinateGrid(DrawingContext context)
    {
        var visibleBounds = GetDrawingBounds();
        var longitudeStep = visibleBounds.LongitudeSpan > 200 ? 30 : visibleBounds.LongitudeSpan > 80 ? 10 : 5;
        var latitudeStep = visibleBounds.LatitudeSpan > 100 ? 20 : visibleBounds.LatitudeSpan > 45 ? 10 : 5;
        var typeface = new Typeface("Segoe UI");

        for (var lon = Math.Ceiling(visibleBounds.MinLongitude / longitudeStep) * longitudeStep;
             lon <= visibleBounds.MaxLongitude; lon += longitudeStep)
        {
            var x = Project(lon, visibleBounds.MinLatitude).X;
            context.DrawLine(GridPen, new Point(x, -BaseMapPadding), new Point(x, ActualHeight + BaseMapPadding));
            var text = MakeText($"{Math.Abs(lon):0}°{(lon >= 0 ? "E" : "W")}", typeface, 10, GridTextBrush);
            context.DrawText(text, new Point(x + 4, ActualHeight - 18));
        }

        for (var lat = Math.Ceiling(visibleBounds.MinLatitude / latitudeStep) * latitudeStep;
             lat <= visibleBounds.MaxLatitude; lat += latitudeStep)
        {
            var y = Project(visibleBounds.MinLongitude, lat).Y;
            context.DrawLine(GridPen, new Point(-BaseMapPadding, y), new Point(ActualWidth + BaseMapPadding, y));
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

    private void DrawJapanBoundaries(DrawingContext context)
    {
        DrawPolygons(context, _japanPrefecturePolygons, JapanPrefectureBrush, JapanPrefecturePen);
        if (_region == MapRegion.Japan || GetVisibleBounds().LongitudeSpan <= 42)
            DrawPolygons(context, _japanSeismicAreaPolygons, Brushes.Transparent, JapanSeismicAreaPen);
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
            if (!GetDrawingBounds().Contains(label.Longitude, label.Latitude)) continue;
            var point = Project(label.Longitude, label.Latitude);
            context.DrawEllipse(LabelBrush, null, point, 1.8, 1.8);
            var text = MakeText(label.Name, typeface, 10.5, LabelBrush);
            context.DrawText(text, new Point(point.X + 5, point.Y - 7));
        }
    }

    private void DrawEarthquakes(DrawingContext context)
    {
        _markerPoints.Clear();
        foreach (var earthquake in _earthquakes)
        {
            if (!WolfxJsonParser.HasUsableEpicenter(earthquake) ||
                !CoordinateIsVisible(earthquake.Longitude, earthquake.Latitude)) continue;
            var point = Project(earthquake.Longitude, earthquake.Latitude);
            _markerPoints[earthquake] = point;
            var radius = Math.Clamp(3.5 + earthquake.Magnitude * 1.3, 6, 15);
            var severityBrush = SeverityBrush(earthquake.Magnitude);
            context.DrawEllipse(severityBrush, SourcePen(earthquake.Source, warning: false), point, radius, radius);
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
            if (!warning.HasReliableWaveSource) continue;
            var elapsedSeconds = Math.Max(0, (now - warning.OriginTime).TotalSeconds);
            var radii = _travelTimes.Calculate(warning.DepthKm, elapsedSeconds);
            DrawWaveCircle(context, warning, radii.PWaveKm, PWavePen, PWaveTextBrush, "P");
            DrawWaveCircle(context, warning, radii.SWaveKm, SWavePen, SWaveTextBrush, "S");

            if (!CoordinateIsVisible(warning.Longitude, warning.Latitude)) continue;
            var point = Project(warning.Longitude, warning.Latitude);
            _markerPoints[warning] = point;
            context.DrawEllipse(SeverityBrush(warning.Magnitude), SourcePen(warning.Source, warning: true), point, 11, 11);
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
        if (!_showWaveLabels || !CoordinateIsVisible(labelPosition.Longitude, labelPosition.Latitude)) return;
        var labelPoint = Project(labelPosition.Longitude, labelPosition.Latitude);
        var text = MakeText($"{label} {radiusKm:0} km", new Typeface("Segoe UI Semibold"), 10, labelBrush);
        context.DrawRoundedRectangle(FrozenBrush("#D9091218"), null,
            new Rect(labelPoint.X - text.Width / 2 - 5, labelPoint.Y - 17, text.Width + 10, 16), 3, 3);
        context.DrawText(text, new Point(labelPoint.X - text.Width / 2, labelPoint.Y - 16));
    }

    private void DrawUserLocation(DrawingContext context)
    {
        if (_userLocation is not { } location ||
            !CoordinateIsVisible(location.Longitude, location.Latitude)) return;
        var point = Project(location.Longitude, location.Latitude);
        var halo = new SolidColorBrush(Color.FromArgb(52, 68, 210, 196));
        context.DrawEllipse(halo, null, point, 13, 13);
        context.DrawEllipse(OceanBrush, new Pen(FrozenBrush("#44D2C4"), 2.2), point, 6, 6);
        context.DrawEllipse(FrozenBrush("#44D2C4"), null, point, 2.3, 2.3);
        var text = MakeText(location.Name, new Typeface("Microsoft YaHei UI Semibold"), 10.5, SelectedBrush);
        var x = Math.Clamp(point.X + 10, 6, Math.Max(6, ActualWidth - text.Width - 12));
        var y = Math.Clamp(point.Y - 20, 6, Math.Max(6, ActualHeight - 22));
        context.DrawRoundedRectangle(ResourceBrush("OverlayBrush", "#E6121C24"), null,
            new Rect(x - 4, y - 2, text.Width + 8, 19), 3, 3);
        context.DrawText(text, new Point(x, y));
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
            new Typeface("Segoe UI Semibold"), 10.5, ResourceBrush("SecondaryTextBrush", "#BFD0D7"));
        var width = Math.Max(title.Width, subtitle.Width) + 18;
        var height = 48d;
        var x = Math.Clamp(point.X + radius + 8, 8, Math.Max(8, ActualWidth - width - 8));
        var y = Math.Clamp(point.Y - height / 2, 8, Math.Max(8, ActualHeight - height - 8));
        context.DrawRoundedRectangle(ResourceBrush("OverlayBrush", "#E6142028"),
            new Pen(ResourceBrush("MapBoundaryBrush", "#526C78"), 1),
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

        _pendingClick = hit.Key;
        BeginPan(position);
        Cursor = Cursors.SizeAll;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragStart is null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndPan(); return; }
        PanTo(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var selected = !_isPanning ? _pendingClick : null;
        EndPan();
        if (selected is not null)
        {
            _selectedEarthquake = selected;
            SelectedEarthquakeChanged?.Invoke(this, selected);
            InvalidateVisual();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndPan();
    }

    private void BeginPan(Point position)
    {
        EnsureMapTransform();
        _dragStart = position;
        _dragTransform = _mapTransform;
        _isPanning = false;
    }

    private void PanTo(Point position)
    {
        if (_dragStart is not { } start) return;
        if (_dragTransform.Width != ActualWidth || _dragTransform.Height != ActualHeight)
        {
            EndPan();
            return;
        }
        var delta = position - start;
        if (!_isPanning && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _isPanning = true;
        _mapTransform = _dragTransform.Pan(delta);
        _bounds = _mapTransform.ViewportBounds;
        _transformBounds = _bounds;
        _transformSize = RenderSize;
        InvalidateVisual();
    }

    private void EndPan()
    {
        if (_dragStart is null) return;
        _dragStart = null;
        _pendingClick = null;
        _isPanning = false;
        Cursor = Cursors.Cross;
        if (IsMouseCaptured) ReleaseMouseCapture();
        // The padded cache remains valid after release; rebuild only when its coverage is exhausted.
        InvalidateVisual();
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
        EndPan();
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
        EnsureMapTransform();
        return _mapTransform.Project(longitude, latitude);
    }

    private GeoPoint Unproject(Point point)
    {
        EnsureMapTransform();
        return _mapTransform.Unproject(point);
    }

    private void EnsureMapTransform()
    {
        var size = new Size(ActualWidth, ActualHeight);
        if (_transformBounds == _bounds && _transformSize == size && _mapTransform.Scale > 0) return;
        _mapTransform = MapTransform.Create(_bounds, size);
        _transformBounds = _bounds;
        _transformSize = size;
    }

    private MapBounds GetVisibleBounds()
    {
        EnsureMapTransform();
        return _mapTransform.VisibleBounds;
    }

    private MapBounds GetDrawingBounds()
    {
        EnsureMapTransform();
        var topLeft = _mapTransform.Unproject(new Point(-BaseMapPadding, -BaseMapPadding));
        var bottomRight = _mapTransform.Unproject(new Point(ActualWidth + BaseMapPadding, ActualHeight + BaseMapPadding));
        return new MapBounds(topLeft.Longitude, bottomRight.Longitude, bottomRight.Latitude, topLeft.Latitude);
    }

    private bool CoordinateIsVisible(double longitude, double latitude) =>
        GetVisibleBounds().Contains(longitude, latitude);

    private bool PolygonMayBeVisible(IReadOnlyCollection<GeoPoint> polygon)
    {
        var visibleBounds = GetDrawingBounds();
        var minLon = polygon.Min(point => point.Longitude);
        var maxLon = polygon.Max(point => point.Longitude);
        var minLat = polygon.Min(point => point.Latitude);
        var maxLat = polygon.Max(point => point.Latitude);
        return maxLon >= visibleBounds.MinLongitude && minLon <= visibleBounds.MaxLongitude &&
               maxLat >= visibleBounds.MinLatitude && minLat <= visibleBounds.MaxLatitude;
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
                    properties.TryGetProperty("name", out var name) && name.GetString() is "China" or "Japan")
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

    private static Pen SourcePen(string source, bool warning)
    {
        if (source.Contains("JMA", StringComparison.OrdinalIgnoreCase))
            return warning ? JmaWarningPen : JmaMarkerPen;
        if (source.Contains("四川", StringComparison.OrdinalIgnoreCase))
            return warning ? SichuanWarningPen : SichuanMarkerPen;
        return warning ? CencWarningPen : CencMarkerPen;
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

    private static Brush ResourceBrush(string key, string fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? FrozenBrush(fallback);

    private static Pen FrozenPen(string color, double thickness)
    {
        var pen = new Pen(FrozenBrush(color), thickness);
        pen.Freeze();
        return pen;
    }

    private readonly record struct GeoPoint(double Longitude, double Latitude);

    private static MapBounds BoundsForRegion(MapRegion region) => region switch
    {
        MapRegion.China => MapBounds.China,
        MapRegion.Japan => MapBounds.Japan,
        MapRegion.World => MapBounds.World,
        _ => MapBounds.EastAsia
    };

    private readonly record struct MapTransform(double Left, double Top, double Scale, double Width, double Height)
    {
        public static MapTransform Create(MapBounds bounds, Size size)
        {
            var width = Math.Max(1, size.Width);
            var height = Math.Max(1, size.Height);
            var minX = LongitudeToWorldX(bounds.MinLongitude);
            var maxX = LongitudeToWorldX(bounds.MaxLongitude);
            var topY = LatitudeToWorldY(bounds.MaxLatitude);
            var bottomY = LatitudeToWorldY(bounds.MinLatitude);
            var requestedWidth = Math.Max(0.00001, maxX - minX);
            var requestedHeight = Math.Max(0.00001, bottomY - topY);
            var scale = Math.Min(width / requestedWidth, height / requestedHeight);
            var visibleWidth = width / scale;
            var visibleHeight = height / scale;
            var centerX = (minX + maxX) / 2;
            var centerY = (topY + bottomY) / 2;
            return new MapTransform(centerX - visibleWidth / 2, centerY - visibleHeight / 2, scale, width, height);
        }

        public Point Project(double longitude, double latitude) => new(
            (LongitudeToWorldX(longitude) - Left) * Scale,
            (LatitudeToWorldY(latitude) - Top) * Scale);

        public GeoPoint Unproject(Point point) => new(
            WorldXToLongitude(Left + point.X / Scale),
            WorldYToLatitude(Top + point.Y / Scale));

        public MapTransform Pan(Vector delta)
        {
            var worldWidth = Width / Scale;
            var worldHeight = Height / Scale;
            var left = worldWidth >= 1 ? (1 - worldWidth) / 2 : Math.Clamp(Left - delta.X / Scale, 0, 1 - worldWidth);
            var top = worldHeight >= 1 ? (1 - worldHeight) / 2 : Math.Clamp(Top - delta.Y / Scale, 0, 1 - worldHeight);
            return new MapTransform(left, top, Scale, Width, Height);
        }

        public MapBounds ViewportBounds
        {
            get
            {
                var topLeft = Unproject(new Point(0, 0));
                var bottomRight = Unproject(new Point(Width, Height));
                return new MapBounds(topLeft.Longitude, bottomRight.Longitude, bottomRight.Latitude, topLeft.Latitude);
            }
        }

        public MapBounds VisibleBounds
        {
            get
            {
                var minLongitude = Math.Max(-180, WorldXToLongitude(Left));
                var maxLongitude = Math.Min(180, WorldXToLongitude(Left + Width / Scale));
                var maxLatitude = Math.Min(85, WorldYToLatitude(Top));
                var minLatitude = Math.Max(-85, WorldYToLatitude(Top + Height / Scale));
                return new MapBounds(minLongitude, maxLongitude, minLatitude, maxLatitude);
            }
        }

        private static double LongitudeToWorldX(double longitude) => (longitude + 180) / 360;
        private static double WorldXToLongitude(double x) => x * 360 - 180;

        private static double LatitudeToWorldY(double latitude)
        {
            var clamped = Math.Clamp(latitude, -85.05112878, 85.05112878);
            var radians = clamped * Math.PI / 180;
            return (1 - Math.Log(Math.Tan(radians) + 1 / Math.Cos(radians)) / Math.PI) / 2;
        }

        private static double WorldYToLatitude(double y)
        {
            var radians = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y)));
            return radians * 180 / Math.PI;
        }
    }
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
