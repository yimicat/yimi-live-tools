using System.Drawing;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NumberCounter;

internal sealed class CounterItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    // 行的自定义名称（列表内标识用，点击可重命名）；空则显示占位提示
    public string Name { get; set; } = string.Empty;
    public int Value { get; set; }
    public string Hotkey { get; set; } = string.Empty;
    public int FontSize { get; set; } = 72;
    // 字体名与颜色（ARGB 十六进制，如 #FFFFFFFF）。旧配置缺字段时保留下面的默认值。
    public string FontName { get; set; } = "Consolas";
    public string FontColor { get; set; } = "#FFFFFFFF";
    public string OutlineColor { get; set; } = "#FF08080A";
    public int OutlineWidth { get; set; } = 3;   // 描边粗度（像素偏移），0 表示无描边
    public int X { get; set; } = 24;
    public int Y { get; set; } = 24;

    // 倒计时扩展。IsCountdown=false 表示普通累加数字，保持旧配置兼容。
    public bool IsCountdown { get; set; }
    public int TotalSeconds { get; set; } = 300;   // 当前剩余总秒数（持久化，重启后继续）
    public int AddSeconds { get; set; } = 60;      // 快捷键触发时一次增加的秒数
    public bool CountdownRunning { get; set; }     // 是否正在自动递减（重启后自动继续）
    public long? DeadlineUtcTicks { get; set; }    // 运行中的目标时刻，重启后用真实时间校准
    // 倒计时归零时自动触发的快捷键（与某行已绑定的快捷键一致则执行该行的热键效果）；空表示不触发
    public string ZeroTriggerHotkey { get; set; } = string.Empty;
    // 是否在透明显示窗口中隐藏这一行（默认 false 即正常显示，旧配置兼容）
    public bool HiddenInOverlay { get; set; }

    // 运行期单调时钟截止（毫秒），避免用户修改系统时间导致倒计时跳变；不序列化
    [JsonIgnore] private long _monoDeadlineMs;
    [JsonIgnore] private bool _monoValid;

    private void EnsureMonotonic()
    {
        if (!CountdownRunning || !DeadlineUtcTicks.HasValue)
        {
            _monoValid = false;
            return;
        }
        if (_monoValid) return;
        var remainMs = (DeadlineUtcTicks.Value - DateTime.UtcNow.Ticks) / TimeSpan.TicksPerMillisecond;
        _monoDeadlineMs = Environment.TickCount64 + Math.Max(0, remainMs);
        _monoValid = true;
    }

    /// <summary>剩余秒数：运行中按单调时钟计算，暂停时用保存的总秒数。</summary>
    public int CurrentSeconds()
    {
        if (!IsCountdown) return 0;
        if (CountdownRunning && DeadlineUtcTicks.HasValue)
        {
            EnsureMonotonic();
            var remainMs = _monoDeadlineMs - Environment.TickCount64;
            var remain = (long)Math.Ceiling(remainMs / 1000.0);
            return (int)Math.Clamp(remain, 0, int.MaxValue);
        }
        return Math.Max(0, TotalSeconds);
    }

    public void StartCountdown()
    {
        CountdownRunning = true;
        DeadlineUtcTicks = DateTime.UtcNow.AddSeconds(TotalSeconds).Ticks;
        _monoDeadlineMs = Environment.TickCount64 + (long)TotalSeconds * 1000L;
        _monoValid = true;
    }

    public void PauseCountdown()
    {
        if (CountdownRunning && DeadlineUtcTicks.HasValue)
        {
            EnsureMonotonic();
            var remainMs = _monoDeadlineMs - Environment.TickCount64;
            TotalSeconds = (int)Math.Clamp((long)Math.Ceiling(remainMs / 1000.0), 0, int.MaxValue);
        }
        CountdownRunning = false;
        DeadlineUtcTicks = null;
        _monoValid = false;
    }

    /// <summary>保存前把单调时钟剩余时间回写到墙钟截止时刻，避免改系统时间后持久化数据失真。</summary>
    public void RefreshDeadlineForSave()
    {
        if (!IsCountdown || !CountdownRunning || !DeadlineUtcTicks.HasValue) return;
        EnsureMonotonic();
        var remainMs = Math.Max(0, _monoDeadlineMs - Environment.TickCount64);
        DeadlineUtcTicks = DateTime.UtcNow.Ticks + remainMs * TimeSpan.TicksPerMillisecond;
    }
}

internal static class TimeFormat
{
    /// <summary>把秒数格式化为 H:MM:SS 或 MM:SS（超过 1 小时显示小时）。</summary>
    public static string Format(int totalSeconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        var hours = (int)ts.TotalHours;
        return hours > 0
            ? $"{hours}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{ts.Minutes:00}:{ts.Seconds:00}";
    }
}

internal static class ColorUtil
{
    public static Color Parse(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var s = hex.Trim().TrimStart('#');
        try
        {
            if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
                return Color.FromArgb(unchecked((int)argb));
            if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                return Color.FromArgb(255, Color.FromArgb((int)rgb));
        }
        catch
        {
            // 非法颜色值回退到默认值
        }
        return fallback;
    }

    public static string ToHex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Windows.UI.Color ParseUi(string? hex, Windows.UI.Color fallback)
    {
        var c = Parse(hex, Color.FromArgb(fallback.A, fallback.R, fallback.G, fallback.B));
        return new Windows.UI.Color { A = c.A, R = c.R, G = c.G, B = c.B };
    }

    public static string ToHex(Windows.UI.Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}

internal sealed class AppConfig
{
    public int OverlayWidth { get; set; } = 640;
    public int OverlayHeight { get; set; } = 320;
    public int OverlayX { get; set; } = 80;
    public int OverlayY { get; set; } = 80;
    public bool AlwaysOnTop { get; set; } = true;
    public bool ShowOverlay { get; set; } = true;
    public List<CounterItem> Items { get; set; } = new();
}

internal static class ConfigStore
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "NumberCounter");

    private static readonly string File = Path.Combine(Dir, "config.json");
    private static readonly string BackupFile = Path.Combine(Dir, "config.bak");
    private static readonly string TempFile = Path.Combine(Dir, "config.tmp");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static AppConfig Load()
    {
        if (TryLoad(File, out var cfg)) return cfg;

        // 主配置损坏/无法读取：保留损坏副本，再尝试从备份恢复
        if (System.IO.File.Exists(File))
        {
            try
            {
                var corrupt = Path.Combine(Dir, $"config.corrupt-{DateTime.Now:yyyyMMdd_HHmmss}.json");
                System.IO.File.Copy(File, corrupt, overwrite: true);
            }
            catch
            {
                // 备份损坏文件失败不影响启动
            }
        }
        if (TryLoad(BackupFile, out var backup))
        {
            // 立即用备份修复主配置，避免下一次保存把损坏的主文件顶进 config.bak
            try
            {
                System.IO.File.Copy(BackupFile, File, overwrite: true);
            }
            catch
            {
                // 修复失败仍返回备份内容，保证本次正常运行
            }
            return backup;
        }

        return new AppConfig();
    }

    private static bool TryLoad(string path, out AppConfig config)
    {
        config = null!;
        try
        {
            if (!System.IO.File.Exists(path)) return false;
            var json = System.IO.File.ReadAllText(path);
            var cfg = JsonSerializer.Deserialize<AppConfig>(json, Options);
            if (cfg is null) return false;
            cfg.Items ??= new List<CounterItem>();
            config = cfg;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void Save(AppConfig config)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            foreach (var item in config.Items)
                item.RefreshDeadlineForSave();
            var json = JsonSerializer.Serialize(config, Options);
            System.IO.File.WriteAllText(TempFile, json);

            if (System.IO.File.Exists(File))
            {
                try
                {
                    // 同卷原子替换，并把旧文件保留为 config.bak
                    System.IO.File.Replace(TempFile, File, BackupFile, ignoreMetadataErrors: true);
                }
                catch (IOException)
                {
                    System.IO.File.Move(TempFile, File, overwrite: true);
                }
                catch (UnauthorizedAccessException)
                {
                    System.IO.File.Move(TempFile, File, overwrite: true);
                }
            }
            else
            {
                System.IO.File.Move(TempFile, File, overwrite: true);
            }
        }
        catch
        {
            // 保存失败时静默处理，保证计数功能不受影响
        }
    }

    public static string ConfigPath => File;
}
