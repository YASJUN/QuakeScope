using System.Windows;
using QuakeScope.Models;
using QuakeScope.Services;

namespace QuakeScope;

public partial class App : Application
{
    internal static AppSettingsService SettingsService { get; } = new();
    internal static AppSettings Settings { get; set; } = new();
    internal static string? CapturePath { get; private set; }
    internal static Size? CaptureSize { get; private set; }
    internal static bool DemoEew { get; private set; }
    internal static bool CaptureMaximized { get; private set; }
    internal static string? CaptureSettingsPath { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        Settings = SettingsService.Load();
        for (var index = 0; index < e.Args.Length - 1; index++)
        {
            if (e.Args[index] == "--capture") CapturePath = e.Args[index + 1];
            if (e.Args[index] == "--capture-settings") CaptureSettingsPath = e.Args[index + 1];
            if (e.Args[index] == "--theme" && Enum.TryParse<AppThemeMode>(e.Args[index + 1], true, out var theme))
                Settings.Theme = theme;
            if (e.Args[index] == "--view" && Enum.TryParse<StartupMapView>(e.Args[index + 1], true, out var view))
                Settings.StartupView = view;
            if (e.Args[index] == "--size")
            {
                var parts = e.Args[index + 1].Split('x', 'X');
                if (parts.Length == 2 && double.TryParse(parts[0], out var width) &&
                    double.TryParse(parts[1], out var height))
                    CaptureSize = new Size(width, height);
            }
        }
        DemoEew = e.Args.Contains("--demo-eew", StringComparer.OrdinalIgnoreCase);
        CaptureMaximized = e.Args.Contains("--maximized", StringComparer.OrdinalIgnoreCase);
        if (CapturePath is not null || CaptureSettingsPath is not null) Settings.ShowUserLocation = false;
        ThemeManager.Apply(Settings.Theme);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"应用遇到未处理错误：\n{args.Exception.Message}", "QuakeScope",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        base.OnStartup(e);
    }
}
