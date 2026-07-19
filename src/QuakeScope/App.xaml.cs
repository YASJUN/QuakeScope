using System.Windows;

namespace QuakeScope;

public partial class App : Application
{
    internal static string? CapturePath { get; private set; }
    internal static Size? CaptureSize { get; private set; }
    internal static bool DemoEew { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        for (var index = 0; index < e.Args.Length - 1; index++)
        {
            if (e.Args[index] == "--capture") CapturePath = e.Args[index + 1];
            if (e.Args[index] == "--size")
            {
                var parts = e.Args[index + 1].Split('x', 'X');
                if (parts.Length == 2 && double.TryParse(parts[0], out var width) &&
                    double.TryParse(parts[1], out var height))
                    CaptureSize = new Size(width, height);
            }
        }
        DemoEew = e.Args.Contains("--demo-eew", StringComparer.OrdinalIgnoreCase);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"应用遇到未处理错误：\n{args.Exception.Message}", "QuakeScope",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        base.OnStartup(e);
    }
}
