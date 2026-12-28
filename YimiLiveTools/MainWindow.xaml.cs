using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace NumberCounter;

public sealed partial class MainWindow : Window
{
    private readonly AppConfig _config;
    private readonly Win32Host _host;
    private readonly OverlayWindow _overlay;
    private readonly HotkeyManager _hotkeys;
    private readonly TrayIcon _tray;
    private readonly DispatcherQueueTimer _countdownTimer;
    private readonly Dictionary<string, CounterRow> _rows = new();
    private readonly Lazy<string[]> _fontNames;
    private bool _suppressEvents;
    private bool _exiting;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private static readonly string[] Titles =
        { "编号", "数值", "时长", "增量", "快捷键", "字号", "字体", "字色", "描边色", "粗度", "操作" };

    public MainWindow()
    {
        InitializeComponent();
        _config = ConfigStore.Load();
        // 系统字体枚举开销较大，延迟到首次展开字体下拉列表时再加载
        _fontNames = new Lazy<string[]>(LoadFontNames);

        // DPI 感知后 GetDpiForWindow 返回真实 DPI；AppWindow.Resize 按物理像素设置，
        // 因此将 XAML 的 1200x660 DIP 换算为物理像素，既保证列不被裁切也避免 DWM 拉伸模糊
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1200 * scale), (int)(660 * scale)));

        _host = new Win32Host();
        _overlay = new OverlayWindow(_config);
        _hotkeys = new HotkeyManager(_host) { };
        _tray = new TrayIcon(_host);

        _hotkeys.HotkeyFired += OnHotkeyFired;
        _overlay.NumberPositionChanged += OnOverlayPositionChanged;
        _overlay.NumberFontSizeChanged += OnOverlayFontSizeChanged;
        _overlay.WindowPositionChanged += OnOverlayWindowPositionChanged;
        _overlay.HiddenByUser += OnOverlayHiddenByUser;
        _tray.ShowSettings += ShowSettings;
        _tray.ShowOverlay += () =>
        {
            _overlay.Show();
            _config.ShowOverlay = true;
            ToggleOverlayBtn.Content = "隐藏显示窗口";
            Save();
        };
        _tray.ExitApp += ExitApp;

        _countdownTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _countdownTimer.Interval = TimeSpan.FromMilliseconds(250);
        _countdownTimer.Tick += CountdownTimer_Tick;
        _countdownTimer.Start();

        BuildHeader();

        WidthBox.Value = _config.OverlayWidth;
        HeightBox.Value = _config.OverlayHeight;
        TopMostCheck.IsChecked = _config.AlwaysOnTop;
        ToggleOverlayBtn.Content = _config.ShowOverlay ? "隐藏显示窗口" : "显示显示窗口";

        ApplySizeBtn.Click += (_, _) =>
        {
            _config.OverlayWidth = IntValue(WidthBox, _config.OverlayWidth);
            _config.OverlayHeight = IntValue(HeightBox, _config.OverlayHeight);
            _overlay.ApplyConfig(_config);
            Save();
        };
        TopMostCheck.Checked += (_, _) => { _config.AlwaysOnTop = true; _overlay.ApplyConfig(_config); Save(); };
        TopMostCheck.Unchecked += (_, _) => { _config.AlwaysOnTop = false; _overlay.ApplyConfig(_config); Save(); };
        ToggleOverlayBtn.Click += (_, _) =>
        {
            if (_overlay.Visible)
            {
                _overlay.Hide();
                ToggleOverlayBtn.Content = "显示显示窗口";
                _config.ShowOverlay = false;
            }
            else
            {
                _overlay.Show();
                ToggleOverlayBtn.Content = "隐藏显示窗口";
                _config.ShowOverlay = true;
            }
            Save();
        };

        AddNumberBtn.Click += (_, _) => AddCounter();
        AddCountdownBtn.Click += (_, _) => AddCountdown();
        ResetAllBtn.Click += (_, _) => ResetAllCounters();

        // WinUI 3 点关闭按钮 = 隐藏到托盘，保持热键与显示窗口继续工作
        AppWindow.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;
            Save();
            AppWindow.Hide();
        };

        foreach (var item in _config.Items)
            CreateRow(item);
        Renumber();

        _overlay.SyncAll(_config);
        RegisterAllHotkeys();
    }

    private static string[] LoadFontNames()
    {
        try
        {
            return System.Drawing.FontFamily.Families.Select(f => f.Name)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch
        {
            return new[] { "Consolas", "Arial", "Microsoft YaHei UI", "Segoe UI", "Times New Roman" };
        }
    }

    private void BuildHeader()
    {
        var x = 0;
        for (var i = 0; i < Titles.Length; i++)
        {
            var tb = new TextBlock
            {
                Text = Titles[i],
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = UiTheme.TryBrush("UiSecondaryTextBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
            };
            Grid.SetColumn(tb, i);
            HeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CounterRow.ColWidths[i]) });
            HeaderGrid.Children.Add(tb);
            x += CounterRow.ColWidths[i];
        }
        _ = x;
    }

    private static int IntValue(NumberBox box, int fallback) =>
        box.Value is double d && !double.IsNaN(d) ? (int)Math.Round(d) : fallback;

    private void CreateRow(CounterItem item)
    {
        var row = new CounterRow(item, () => _fontNames.Value);
        row.HotkeyChanged += OnRowHotkeyChanged;
        row.ResetRequested += OnRowReset;
        row.RemoveRequested += OnRowRemove;
        row.GeometryChanged += OnRowGeometryChanged;
        row.AppearanceChanged += OnRowAppearanceChanged;
        row.CountdownChanged += OnRowCountdownChanged;
        _rows[item.Id] = row;
        RowsPanel.Children.Add(row);
        row.Index = RowsPanel.Children.Count;
    }

    private void Renumber()
    {
        var i = 1;
        foreach (var row in RowsPanel.Children.OfType<CounterRow>())
            row.Index = i++;
    }

    private void AddCounter()
    {
        var index = _config.Items.Count;
        var item = new CounterItem
        {
            X = 20 + (index % 5) * 110,
            Y = 20 + (index / 5) * 110,
            FontSize = 72,
        };
        _config.Items.Add(item);
        CreateRow(item);
        Renumber();
        _overlay.AddOrUpdate(item);
        Save();
    }

    private void AddCountdown()
    {
        var index = _config.Items.Count;
        var item = new CounterItem
        {
            IsCountdown = true,
            TotalSeconds = 300,
            AddSeconds = 60,
            CountdownRunning = false,
            X = 20 + (index % 5) * 130,
            Y = 20 + (index / 5) * 110,
            FontSize = 64,
            FontName = "Consolas",
        };
        _config.Items.Add(item);
        CreateRow(item);
        Renumber();
        _overlay.AddOrUpdate(item);
        Save();
    }

    private void OnRowHotkeyChanged(CounterRow row)
    {
        if (_suppressEvents) return;
        var item = row.Item;
        var old = item.Hotkey;
        var value = row.HotkeyText;
        item.Hotkey = value;
        var error = _hotkeys.Register(item.Id, value);
        if (error is not null)
        {
            item.Hotkey = old;
            _suppressEvents = true;
            row.SetHotkey(old);
            _suppressEvents = false;
            ShowMessage(error, "快捷键设置失败");
            return;
        }
        Save();
    }

    private void OnRowReset(CounterRow row)
    {
        var item = row.Item;
        if (item.IsCountdown)
        {
            item.PauseCountdown();
            item.TotalSeconds = 0;
            row.SetSeconds(0);
        }
        else
        {
            item.Value = 0;
            row.SetValue(0);
        }
        _overlay.AddOrUpdate(item);
        Save();
    }

    private void ResetAllCounters()
    {
        foreach (var item in _config.Items)
        {
            if (item.IsCountdown)
            {
                item.PauseCountdown();
                item.TotalSeconds = 0;
                if (_rows.TryGetValue(item.Id, out var r2)) r2.SetSeconds(0);
            }
            else
            {
                item.Value = 0;
                if (_rows.TryGetValue(item.Id, out var row)) row.SetValue(0);
            }
            _overlay.AddOrUpdate(item);
        }
        Save();
    }

    private void OnRowRemove(CounterRow row)
    {
        _hotkeys.Unregister(row.Item.Id);
        _config.Items.Remove(row.Item);
        _rows.Remove(row.Item.Id);
        _overlay.Remove(row.Item.Id);
        RowsPanel.Children.Remove(row);
        Renumber();
        Save();
    }

    private void OnRowGeometryChanged(CounterRow row)
    {
        var item = row.Item;
        item.FontSize = IntValue(row.FontSizeBox, item.FontSize);
        _overlay.AddOrUpdate(item);
        Save();
    }

    private void OnRowAppearanceChanged(CounterRow row)
    {
        var item = row.Item;
        item.FontName = row.FontName;
        item.FontColor = ColorUtil.ToHex(row.CurrentFontColor);
        item.OutlineColor = ColorUtil.ToHex(row.CurrentOutlineColor);
        item.OutlineWidth = IntValue(row.OutlineWidthBox, item.OutlineWidth);
        _overlay.AddOrUpdate(item);
        Save();
    }

    private void OnRowCountdownChanged(CounterRow row)
    {
        var item = row.Item;
        if (!item.IsCountdown) return;
        item.PauseCountdown();
        item.TotalSeconds = IntValue(row.DurationBox, item.TotalSeconds);
        item.AddSeconds = IntValue(row.IncrementBox, item.AddSeconds);
        row.SetSeconds(item.TotalSeconds);
        _overlay.AddOrUpdate(item);
        Save();
    }

    private void OnOverlayWindowPositionChanged(int x, int y)
    {
        _config.OverlayX = x;
        _config.OverlayY = y;
        Save();
    }

    private void OnOverlayHiddenByUser()
    {
        _config.ShowOverlay = false;
        ToggleOverlayBtn.Content = "显示显示窗口";
        Save();
    }

    private void OnOverlayPositionChanged(string id, int x, int y)
    {
        var item = _config.Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return;
        item.X = x;
        item.Y = y;
        Save();
    }

    private void OnOverlayFontSizeChanged(string id, int size)
    {
        var item = _config.Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return;
        item.FontSize = size;
        if (_rows.TryGetValue(id, out var row))
        {
            _suppressEvents = true;
            row.FontSizeBox.Value = Math.Clamp(size, (double)row.FontSizeBox.Minimum, (double)row.FontSizeBox.Maximum);
            _suppressEvents = false;
        }
        Save();
    }

    private void OnHotkeyFired(string counterId)
    {
        var item = _config.Items.FirstOrDefault(i => i.Id == counterId);
        if (item is null) return;

        if (item.IsCountdown)
        {
            var seconds = item.CurrentSeconds() + item.AddSeconds;
            item.TotalSeconds = seconds;
            item.StartCountdown();
            if (_rows.TryGetValue(counterId, out var cdRow))
                cdRow.SetSeconds(seconds);
            _overlay.AddOrUpdate(item);
        }
        else
        {
            item.Value++;
            if (_rows.TryGetValue(counterId, out var row))
                row.SetValue(item.Value);
            _overlay.AddOrUpdate(item);
        }
        Save();
    }

    private void CountdownTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        var reachedZero = false;
        foreach (var item in _config.Items)
        {
            if (!item.IsCountdown || !item.CountdownRunning) continue;
            var seconds = item.CurrentSeconds();
            if (_rows.TryGetValue(item.Id, out var row))
                row.SetSeconds(seconds);
            _overlay.UpdateCountdownText(item.Id, TimeFormat.Format(seconds));
            if (seconds <= 0)
            {
                item.PauseCountdown();
                reachedZero = true;
            }
        }
        if (reachedZero) Save();
    }

    private void RegisterAllHotkeys()
    {
        var failed = new List<string>();
        foreach (var item in _config.Items)
        {
            if (string.IsNullOrWhiteSpace(item.Hotkey)) continue;
            var error = _hotkeys.Register(item.Id, item.Hotkey);
            if (error is not null) failed.Add($"{item.Hotkey}: {error}");
        }
        if (failed.Count > 0)
            ShowMessage(string.Join("\n", failed), "部分快捷键注册失败");
    }

    private async void ShowMessage(string message, string title)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "确定",
            XamlRoot = Content.XamlRoot,
        };
        try { await dialog.ShowAsync(); } catch { }
    }

    private void ShowSettings()
    {
        AppWindow.Show();
        Activate();
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _countdownTimer.Stop();
        // 运行中的倒计时保留运行态与截止时刻，重启后按真实时间继续倒数
        Save();
        _tray.Dispose();
        _hotkeys.Dispose();
        _overlay.Dispose();
        _host.Dispose();
        Microsoft.UI.Xaml.Application.Current.Exit();
    }

    private void Save() => ConfigStore.Save(_config);
}
