using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuakeScope.Models;
using QuakeScope.Services;

namespace QuakeScope;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _original;
    private bool _initializing = true;
    private bool _saved;

    public AppSettings ResultSettings { get; private set; }
    internal string? CapturePath { get; init; }

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _original = settings.Clone();
        ResultSettings = settings.Clone();
        LoadSettings(ResultSettings);
        _initializing = false;
        Closing += (_, _) =>
        {
            if (!_saved) ThemeManager.Apply(_original.Theme);
        };
        Loaded += CaptureIfRequested;
    }

    private void LoadSettings(AppSettings settings)
    {
        SystemThemeButton.IsChecked = settings.Theme == AppThemeMode.System;
        DarkThemeButton.IsChecked = settings.Theme == AppThemeMode.Dark;
        LightThemeButton.IsChecked = settings.Theme == AppThemeMode.Light;
        LocationPresetBox.SelectedIndex = 0;
        LocationNameBox.Text = settings.LocationName;
        LatitudeBox.Text = settings.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
        LongitudeBox.Text = settings.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
        ShowLocationCheckBox.IsChecked = settings.ShowUserLocation;
        SelectByTag(StartupViewBox, settings.StartupView.ToString());
        SelectByTag(RefreshIntervalBox, settings.RefreshIntervalSeconds.ToString(CultureInfo.InvariantCulture));
        WaveLabelsCheckBox.IsChecked = settings.ShowWaveLabels;
        AutoFocusCheckBox.IsChecked = settings.AutoFocusEarlyWarning;
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        ThemeManager.Apply(SelectedTheme());
    }

    private void LocationPreset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || LocationPresetBox.SelectedItem is not ComboBoxItem item) return;
        var preset = item.Tag?.ToString() switch
        {
            "Tokyo" => ("东京", 35.6812, 139.7671),
            "Beijing" => ("北京", 39.9042, 116.4074),
            "Shanghai" => ("上海", 31.2304, 121.4737),
            "Chengdu" => ("成都", 30.5728, 104.0668),
            "Taipei" => ("台北", 25.0330, 121.5654),
            _ => default
        };
        if (string.IsNullOrEmpty(preset.Item1)) return;
        LocationNameBox.Text = preset.Item1;
        LatitudeBox.Text = preset.Item2.ToString("0.####", CultureInfo.InvariantCulture);
        LongitudeBox.Text = preset.Item3.ToString("0.####", CultureInfo.InvariantCulture);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryCoordinate(LatitudeBox.Text, out var latitude) || latitude is < -90 or > 90 ||
            !TryCoordinate(LongitudeBox.Text, out var longitude) || longitude is < -180 or > 180)
        {
            ValidationText.Text = "请输入有效坐标：纬度 -90 至 90，经度 -180 至 180。";
            ValidationText.Visibility = Visibility.Visible;
            return;
        }

        ResultSettings.Theme = SelectedTheme();
        ResultSettings.LocationName = string.IsNullOrWhiteSpace(LocationNameBox.Text) ? "我的位置" : LocationNameBox.Text.Trim();
        ResultSettings.Latitude = latitude;
        ResultSettings.Longitude = longitude;
        ResultSettings.ShowUserLocation = ShowLocationCheckBox.IsChecked == true;
        ResultSettings.StartupView = SelectedEnum(StartupViewBox, StartupMapView.EastAsia);
        ResultSettings.RefreshIntervalSeconds = SelectedInt(RefreshIntervalBox, 90);
        ResultSettings.ShowWaveLabels = WaveLabelsCheckBox.IsChecked == true;
        ResultSettings.AutoFocusEarlyWarning = AutoFocusCheckBox.IsChecked == true;
        ThemeManager.Apply(ResultSettings.Theme);
        _saved = true;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private async void CaptureIfRequested(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(CapturePath)) return;
        await Task.Delay(250);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var width = Math.Max(1, (int)RootGrid.ActualWidth);
        var height = Math.Max(1, (int)RootGrid.ActualHeight);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(RootGrid);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(CapturePath)!);
        using var stream = File.Create(CapturePath);
        encoder.Save(stream);
        Close();
    }

    private AppThemeMode SelectedTheme() => LightThemeButton.IsChecked == true
        ? AppThemeMode.Light
        : SystemThemeButton.IsChecked == true ? AppThemeMode.System : AppThemeMode.Dark;

    private static bool TryCoordinate(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);

    private static T SelectedEnum<T>(ComboBox box, T fallback) where T : struct, Enum =>
        box.SelectedItem is ComboBoxItem item && Enum.TryParse<T>(item.Tag?.ToString(), out var value) ? value : fallback;

    private static int SelectedInt(ComboBox box, int fallback) =>
        box.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out var value) ? value : fallback;

    private static void SelectByTag(ComboBox box, string tag)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Tag?.ToString() == tag)
                           ?? box.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }
}
