using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuakeScope.Controls;
using QuakeScope.Models;
using QuakeScope.Services;

namespace QuakeScope;

public partial class MainWindow : Window
{
    private readonly WolfxApiClient _apiClient = new();
    private readonly WolfxRealtimeClient _realtimeClient = new();
    private readonly SnapshotCache _cache = new();
    private readonly TravelTimeCalculator _travelTimes = new();
    private readonly ObservableCollection<Earthquake> _filteredEvents = [];
    private readonly Dictionary<string, Earthquake> _warningEvents = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _warningTimer;
    private readonly CancellationTokenSource _shutdown = new();
    private AppSettings _settings = App.Settings.Clone();
    private List<Earthquake> _historyEvents = [];
    private List<Earthquake> _activeWarnings = [];
    private Earthquake? _displayedWarning;
    private bool _isRefreshing;
    private int _warningDisplayIndex;
    private int _warningTimerTicks;
    private MapRegion _activeRegion = MapRegion.EastAsia;

    public MainWindow()
    {
        InitializeComponent();
        if (App.CaptureSize is { } captureSize)
        {
            Width = Math.Max(MinWidth, captureSize.Width);
            Height = Math.Max(MinHeight, captureSize.Height);
        }
        if (App.CaptureMaximized) WindowState = WindowState.Maximized;

        EventList.ItemsSource = _filteredEvents;
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
        _refreshTimer.Tick += async (_, _) => await RefreshDataAsync(false);
        _warningTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _warningTimer.Tick += (_, _) =>
        {
            LocalClockText.Text = DateTimeOffset.Now.ToString("HH:mm:ss zzz");
            _warningTimerTicks++;
            UpdateActiveWarnings(_warningTimerTicks % 5 == 0);
        };
        ApplySettings(initial: true);
        LocalClockText.Text = DateTimeOffset.Now.ToString("HH:mm:ss zzz");

        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
        _realtimeClient.WarningReceived += RealtimeClient_WarningReceived;
        _realtimeClient.ConnectionCountChanged += RealtimeClient_ConnectionCountChanged;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var cached = await _cache.LoadAsync(_shutdown.Token);
        if (cached is { Earthquakes.Count: > 0 })
        {
            ImportSnapshot(cached.Earthquakes);
            ApplyFilters();
            UpdateSummary(cached.FetchedAt, true);
        }

        _realtimeClient.Start();
        _refreshTimer.Start();
        _warningTimer.Start();
        await RefreshDataAsync(true);

        if (App.DemoEew)
        {
            AddDemoWarnings();
            ApplyFilters();
            StatusText.Text = "演示模式 · 模拟预警不代表实际地震";
        }

        if (!string.IsNullOrWhiteSpace(App.CaptureSettingsPath))
        {
            var dialog = new SettingsWindow(_settings)
            {
                Owner = this,
                CapturePath = App.CaptureSettingsPath
            };
            dialog.ShowDialog();
            Close();
            return;
        }

        if (!string.IsNullOrWhiteSpace(App.CapturePath))
        {
            await Task.Delay(700);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            CaptureWindow(App.CapturePath);
            Close();
        }
    }

    private async void MainWindow_Closed(object? sender, EventArgs e)
    {
        _refreshTimer.Stop();
        _warningTimer.Stop();
        _shutdown.Cancel();
        _apiClient.Dispose();
        await _realtimeClient.DisposeAsync();
        _shutdown.Dispose();
    }

    private async Task RefreshDataAsync(bool initial)
    {
        if (_isRefreshing) return;
        _isRefreshing = true;
        RefreshButton.IsEnabled = false;
        StatusText.Text = initial ? "正在连接 Wolfx 数据源…" : "正在刷新数据…";
        try
        {
            var result = await _apiClient.FetchAsync(_shutdown.Token);
            if (result.Earthquakes.Count > 0)
            {
                var histories = result.Earthquakes.Where(item => item.Kind == EarthquakeKind.History).ToList();
                if (histories.Count > 0) _historyEvents = histories;
                foreach (var warning in result.Earthquakes.Where(item => item.Kind == EarthquakeKind.EarlyWarning))
                    UpsertWarning(warning);
                PruneExpiredWarnings();

                var snapshot = _historyEvents.Concat(_warningEvents.Values).ToList();
                await _cache.SaveAsync(new CachedSnapshot(snapshot, result.FetchedAt), _shutdown.Token);
                ApplyFilters();
                UpdateSummary(result.FetchedAt, false);
                StatusText.Text = result.Errors.Count == 0
                    ? $"已同步 {_historyEvents.Count} 条历史速报"
                    : $"部分数据源暂不可用，已显示 {_historyEvents.Count} 条历史速报";
            }
            else
            {
                var cached = await _cache.LoadAsync(_shutdown.Token);
                if (cached is { Earthquakes.Count: > 0 })
                {
                    ImportSnapshot(cached.Earthquakes);
                    ApplyFilters();
                    UpdateSummary(cached.FetchedAt, true);
                    StatusText.Text = "网络不可用，正在显示本地缓存";
                }
                else
                {
                    StatusText.Text = "无法读取 Wolfx 数据，请检查网络后重试";
                }
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            StatusText.Text = $"刷新失败：{exception.Message}";
        }
        finally
        {
            _isRefreshing = false;
            if (!_shutdown.IsCancellationRequested) RefreshButton.IsEnabled = true;
        }
    }

    private void ImportSnapshot(IEnumerable<Earthquake> earthquakes)
    {
        _historyEvents = earthquakes.Where(item => item.Kind == EarthquakeKind.History).ToList();
        foreach (var warning in earthquakes.Where(item => item.Kind == EarthquakeKind.EarlyWarning))
            UpsertWarning(warning);
        PruneExpiredWarnings();
    }

    private bool UpsertWarning(Earthquake warning)
    {
        if (warning.IsTraining || string.IsNullOrWhiteSpace(warning.EventId) ||
            !warning.IsCancelled && (!WolfxJsonParser.HasUsableEpicenter(warning) ||
                                     warning.OriginTime == DateTimeOffset.MinValue))
            return false;
        var key = WarningKey(warning);
        if (warning.IsCancelled)
        {
            _warningEvents.Remove(key);
            return true;
        }

        if (_warningEvents.TryGetValue(key, out var current) &&
            current.ReportNumber is { } currentNumber && warning.ReportNumber is { } newNumber &&
            currentNumber > newNumber)
            return false;
        _warningEvents[key] = warning;
        return true;
    }

    private void PruneExpiredWarnings()
    {
        var now = DateTimeOffset.Now;
        foreach (var key in _warningEvents
                     .Where(pair => !EarlyWarningPolicy.IsActive(pair.Value, now, _travelTimes))
                     .Select(pair => pair.Key)
                     .ToList())
            _warningEvents.Remove(key);
    }

    private static string WarningKey(Earthquake warning) => $"{warning.Source}|{warning.EventId}";

    private void ApplyFilters()
    {
        if (!IsLoaded && EventList is null) return;
        var selected = EventList.SelectedItem as Earthquake;
        var source = (SourceFilter.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All";
        var search = SearchBox.Text.Trim();
        var minMagnitude = MagnitudeSlider.Value;

        IEnumerable<Earthquake> query = _historyEvents;
        if (source != "All") query = query.Where(item => item.Source.Contains(source, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(item => item.Location.Contains(search, StringComparison.CurrentCultureIgnoreCase));
        query = query.Where(item => item.Magnitude >= minMagnitude)
            .OrderByDescending(item => item.OriginTime);

        _filteredEvents.Clear();
        foreach (var earthquake in query) _filteredEvents.Add(earthquake);
        EmptyState.Visibility = _filteredEvents.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SeismicMap.SetEarthquakes(_filteredEvents);

        if (selected is not null)
            EventList.SelectedItem = _filteredEvents.FirstOrDefault(item =>
                item.EventId == selected.EventId && item.Source == selected.Source);
        if (EventList.SelectedItem is null && _filteredEvents.Count > 0)
            EventList.SelectedItem = _filteredEvents[0];
        UpdateActiveWarnings(false);
    }

    private void UpdateSummary(DateTimeOffset fetchedAt, bool cached)
    {
        RecordCountText.Text = _historyEvents.Count.ToString();
        StrongestText.Text = _historyEvents.Count == 0 ? "--" : $"M {_historyEvents.Max(item => item.Magnitude):0.0}";
        UpdatedText.Text = cached
            ? $"缓存于 {fetchedAt.LocalDateTime:HH:mm:ss}"
            : $"更新于 {fetchedAt.LocalDateTime:HH:mm:ss}";
        UpdateActiveWarnings(false);
    }

    private void UpdateActiveWarnings(bool rotate)
    {
        PruneExpiredWarnings();
        _activeWarnings = _warningEvents.Values
            .OrderByDescending(item => item.OriginTime)
            .ThenByDescending(item => item.Magnitude)
            .ToList();
        SeismicMap.SetEarlyWarnings(_activeWarnings);

        if (_activeWarnings.Count == 0)
        {
            _displayedWarning = null;
            _warningDisplayIndex = 0;
            EewBanner.Visibility = Visibility.Collapsed;
            return;
        }

        if (rotate) _warningDisplayIndex++;
        _warningDisplayIndex %= _activeWarnings.Count;
        _displayedWarning = _activeWarnings[_warningDisplayIndex];
        var elapsed = Math.Max(0, (DateTimeOffset.Now - _displayedWarning.OriginTime).TotalSeconds);
        EewBanner.DataContext = _displayedWarning;
        var prefix = _displayedWarning.EventId.StartsWith("DEMO-", StringComparison.Ordinal) ? "演示" : "EEW";
        EewStateText.Text = $"{prefix} {_warningDisplayIndex + 1}/{_activeWarnings.Count}";
        NextWarningButton.IsEnabled = _activeWarnings.Count > 1;
        var locationStatus = BuildUserLocationStatus(_displayedWarning, elapsed);
        if (_displayedWarning.HasReliableWaveSource)
        {
            var radii = _travelTimes.Calculate(_displayedWarning.DepthKm, elapsed);
            EewMetaText.Text = $"+{elapsed:0}s · P 波 {radii.PWaveKm:0} km · S 波 {radii.SWaveKm:0} km{locationStatus}";
        }
        else EewMetaText.Text = locationStatus.TrimStart(' ', '·');
        EewBanner.Visibility = Visibility.Visible;
    }

    private void RealtimeClient_WarningReceived(object? sender, Earthquake warning)
    {
        Dispatcher.Invoke(() =>
        {
            var isNew = !_warningEvents.ContainsKey(WarningKey(warning));
            var accepted = UpsertWarning(warning);
            if (!accepted) return;
            UpdateActiveWarnings(false);
            if (isNew && warning.HasReliableWaveSource && _settings.AutoFocusEarlyWarning)
                SeismicMap.SelectEarthquake(warning, true);
            StatusText.Text = warning.IsCancelled
                ? $"{warning.Source} 已取消事件 {warning.EventId}"
                : $"收到 {warning.Source} 实时更新 · {warning.Location}";
        });
    }

    private void RealtimeClient_ConnectionCountChanged(object? sender, int count)
    {
        Dispatcher.Invoke(() =>
        {
            LiveDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(count > 0 ? "#44D2C4" : "#62737D"));
            LiveStatusText.Text = count > 0 ? $"{count}/3 实时源在线" : "实时源重连中";
        });
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshDataAsync(false);

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _settings = dialog.ResultSettings;
            App.Settings = _settings.Clone();
            App.SettingsService.Save(App.Settings);
            ApplySettings(initial: false);
            StatusText.Text = "设置已保存";
        }
        else
        {
            ThemeManager.Apply(_settings.Theme);
            SeismicMap.ApplyTheme();
        }
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsInitialized && EventList is not null) ApplyFilters();
    }

    private void Region_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string regionName } ||
            !Enum.TryParse<MapRegion>(regionName, out var region)) return;
        _activeRegion = region;
        SeismicMap.SetRegion(region);
    }

    private void EventList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EventList.SelectedItem is Earthquake earthquake)
            SeismicMap.SelectEarthquake(earthquake);
    }

    private void SeismicMap_SelectedEarthquakeChanged(object? sender, Earthquake? earthquake)
    {
        if (earthquake is not { Kind: EarthquakeKind.History })
        {
            EventList.SelectedItem = null;
            return;
        }
        EventList.SelectedItem = earthquake;
        EventList.ScrollIntoView(earthquake);
    }

    private void LocateSelected_Click(object sender, RoutedEventArgs e)
    {
        if (EventList.SelectedItem is Earthquake earthquake) SeismicMap.SelectEarthquake(earthquake, true);
    }

    private void LocateEew_Click(object sender, RoutedEventArgs e)
    {
        if (_displayedWarning is not null) SeismicMap.SelectEarthquake(_displayedWarning, true);
    }

    private void NextWarning_Click(object sender, RoutedEventArgs e) => UpdateActiveWarnings(true);

    private void LocateUser_Click(object sender, RoutedEventArgs e)
    {
        if (_settings.ShowUserLocation) SeismicMap.CenterOnLocation(CurrentUserLocation());
    }

    private void ApplySettings(bool initial)
    {
        ThemeManager.Apply(_settings.Theme);
        SeismicMap.ApplyTheme();
        _refreshTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(_settings.RefreshIntervalSeconds, 30, 600));
        SeismicMap.SetShowWaveLabels(_settings.ShowWaveLabels);
        SeismicMap.SetUserLocation(_settings.ShowUserLocation ? CurrentUserLocation() : null);
        UserLocationButton.Visibility = _settings.ShowUserLocation ? Visibility.Visible : Visibility.Collapsed;

        if (!initial) return;
        var region = _settings.StartupView switch
        {
            StartupMapView.China => MapRegion.China,
            StartupMapView.Japan => MapRegion.Japan,
            StartupMapView.World => MapRegion.World,
            _ => MapRegion.EastAsia
        };
        _activeRegion = region;
        SeismicMap.SetRegion(region);
        SelectRegionButton(region);
        if (_settings.StartupView == StartupMapView.UserLocation)
            SeismicMap.CenterOnLocation(CurrentUserLocation());
    }

    private UserLocation CurrentUserLocation() =>
        new(_settings.LocationName, _settings.Latitude, _settings.Longitude);

    private string BuildUserLocationStatus(Earthquake warning, double elapsedSeconds)
    {
        if (!warning.HasReliableWaveSource) return " · 震源未确定，暂不估算波圈和到达时间";
        if (!_settings.ShowUserLocation) return string.Empty;
        var distance = HaversineKm(
            warning.Latitude, warning.Longitude, _settings.Latitude, _settings.Longitude);
        var arrival = _travelTimes.CalculateArrivalTimes(warning.DepthKm, distance);
        var remaining = arrival.SWaveSeconds - elapsedSeconds;
        var arrivalText = remaining > 0.5 ? $"S波约 {remaining:0} 秒后到达" : "S波预计已到达";
        return $" · 距{_settings.LocationName} {distance:0} km · {arrivalText}";
    }

    private void SelectRegionButton(MapRegion region)
    {
        EastAsiaRegion.IsChecked = region == MapRegion.EastAsia;
        ChinaRegion.IsChecked = region == MapRegion.China;
        JapanRegion.IsChecked = region == MapRegion.Japan;
        WorldRegion.IsChecked = region == MapRegion.World;
    }

    private static double HaversineKm(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        const double earthRadiusKm = 6371.0088;
        var lat1 = latitude1 * Math.PI / 180;
        var lat2 = latitude2 * Math.PI / 180;
        var deltaLat = (latitude2 - latitude1) * Math.PI / 180;
        var deltaLon = (longitude2 - longitude1) * Math.PI / 180;
        var value = Math.Sin(deltaLat / 2) * Math.Sin(deltaLat / 2) +
                    Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(deltaLon / 2) * Math.Sin(deltaLon / 2);
        return earthRadiusKm * 2 * Math.Atan2(Math.Sqrt(value), Math.Sqrt(1 - value));
    }

    private void AddDemoWarnings()
    {
        var now = DateTimeOffset.Now;
        UpsertWarning(new Earthquake
        {
            EventId = "DEMO-CENC-1",
            Source = "CENC EEW",
            Kind = EarthquakeKind.EarlyWarning,
            OriginTime = now.AddSeconds(-36),
            ReportTime = now.AddSeconds(-5),
            Location = "四川阿坝州汶川县",
            Magnitude = 6.3,
            DepthKm = 12,
            Latitude = 31.0,
            Longitude = 103.4,
            Intensity = "7",
            ReportNumber = 3,
            IsWarning = true
        });
        UpsertWarning(new Earthquake
        {
            EventId = "DEMO-JMA-2",
            Source = "JMA EEW",
            Kind = EarthquakeKind.EarlyWarning,
            OriginTime = now.AddSeconds(-21),
            ReportTime = now.AddSeconds(-3),
            Location = "茨城县南部",
            Magnitude = 5.4,
            DepthKm = 40,
            Latitude = 36.1,
            Longitude = 139.9,
            Intensity = "5弱",
            ReportNumber = 2,
            IsWarning = true
        });
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SeismicMap.Zoom(0.75);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SeismicMap.Zoom(1.3);
    private void ResetMap_Click(object sender, RoutedEventArgs e) => SeismicMap.SetRegion(_activeRegion);

    private void CaptureWindow(string path)
    {
        var width = Math.Max(1, (int)RootGrid.ActualWidth);
        var height = Math.Max(1, (int)RootGrid.ActualHeight);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(RootGrid);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
