using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace NumberCounter;

public partial class App : Application
{
    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    // 与 app.manifest 的 PerMonitorV2 双保险：确保任何窗口创建前进程已 DPI 感知，避免 XAML 被位图拉伸模糊
    private static readonly IntPtr PerMonitorV2 = new IntPtr(-4);

    private Window? _window;

    public App()
    {
        SetProcessDpiAwarenessContext(PerMonitorV2);
        InitializeComponent();
        UnhandledException += (s, e) => WriteErrorLog(e.Exception);
    }

    private static void WriteErrorLog(Exception ex)
    {
        try
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "numbercounter_winui_error.txt");
            // 日志超过 512KB 时轮转一份旧文件，避免无限增长
            var info = new System.IO.FileInfo(path);
            if (info.Exists && info.Length > 512 * 1024)
            {
                var old = path + ".old";
                if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
                System.IO.File.Move(path, old);
            }
            System.IO.File.AppendAllText(path, $"[{DateTime.Now}] {ex}\n\n");
        }
        catch { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
