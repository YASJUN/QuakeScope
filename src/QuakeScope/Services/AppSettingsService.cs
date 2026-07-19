using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using QuakeScope.Models;

namespace QuakeScope.Services;

public sealed class AppSettingsService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QuakeScope", "settings.json");

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath)) return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath), Options) ?? new AppSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Settings remain active for the current session when persistence is unavailable.
        }
    }
}

public static class ThemeManager
{
    public static bool IsLightTheme { get; private set; }

    public static void Apply(AppThemeMode mode)
    {
        IsLightTheme = mode == AppThemeMode.Light || mode == AppThemeMode.System && SystemUsesLightTheme();
        var palette = IsLightTheme ? LightPalette : DarkPalette;
        foreach (var pair in palette)
        {
            var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(pair.Value);
            System.Windows.Application.Current.Resources[pair.Key] = new System.Windows.Media.SolidColorBrush(color);
        }
    }

    private static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch
        {
            return false;
        }
    }

    private static readonly IReadOnlyDictionary<string, string> DarkPalette = new Dictionary<string, string>
    {
        ["WindowBrush"] = "#091018", ["HeaderBrush"] = "#0E171F", ["PanelBrush"] = "#101923",
        ["CardBrush"] = "#15212C", ["CardHoverBrush"] = "#1A2A35", ["CardSelectedBrush"] = "#193038",
        ["LineBrush"] = "#243440", ["PrimaryTextBrush"] = "#F1F5F7", ["SecondaryTextBrush"] = "#91A2AE",
        ["ControlBrush"] = "#16232D", ["ControlHoverBrush"] = "#1C2D38", ["DetailBrush"] = "#0C151C",
        ["OverlayBrush"] = "#E6121C24", ["MapOceanBrush"] = "#08151C", ["MapLandBrush"] = "#142630",
        ["MapChinaBrush"] = "#193039", ["MapJapanBrush"] = "#182D37", ["MapGridBrush"] = "#18303B",
        ["MapCoastBrush"] = "#2B4652", ["MapBoundaryBrush"] = "#4F6C77", ["MapLabelBrush"] = "#8098A3"
    };

    private static readonly IReadOnlyDictionary<string, string> LightPalette = new Dictionary<string, string>
    {
        ["WindowBrush"] = "#EAF0F3", ["HeaderBrush"] = "#F8FAFB", ["PanelBrush"] = "#F3F7F8",
        ["CardBrush"] = "#FFFFFF", ["CardHoverBrush"] = "#EAF3F5", ["CardSelectedBrush"] = "#DDF3F0",
        ["LineBrush"] = "#C7D4DA", ["PrimaryTextBrush"] = "#17242B", ["SecondaryTextBrush"] = "#586C76",
        ["ControlBrush"] = "#FFFFFF", ["ControlHoverBrush"] = "#E7EFF2", ["DetailBrush"] = "#FFFFFF",
        ["OverlayBrush"] = "#E8FFFFFF", ["MapOceanBrush"] = "#D8E7EC", ["MapLandBrush"] = "#EFF3F4",
        ["MapChinaBrush"] = "#DCEAE8", ["MapJapanBrush"] = "#E3ECEF", ["MapGridBrush"] = "#B9CDD4",
        ["MapCoastBrush"] = "#98AEB7", ["MapBoundaryBrush"] = "#78969D", ["MapLabelBrush"] = "#536D77"
    };
}
