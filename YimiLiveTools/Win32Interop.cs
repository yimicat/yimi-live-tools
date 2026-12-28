using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace NumberCounter;

internal static class Native
{
    public const int WM_HOTKEY = 0x0312;
    public const int WM_APP = 0x8000;
    public const int WM_LBUTTONDBLCLK = 0x0203;
    public const int WM_RBUTTONUP = 0x0205;
    public const int WM_COMMAND = 0x0111;
    public const int WM_DESTROY = 0x0002;
    public const int WM_KEYDOWN = 0x0100;
    public const int WM_KEYUP = 0x0101;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_SYSKEYUP = 0x0105;
    public const int WH_KEYBOARD_LL = 13;
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern short GetKeyState(int nVirtKey);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
        IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("kernel32.dll")]
    public static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    public static extern IntPtr DefWindowProcW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, uint uIDNewItem, string lpNewItem);

    [DllImport("user32.dll")]
    public static extern int TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved,
        IntPtr hWnd, IntPtr prcRect);

    [DllImport("user32.dll")]
    public static extern bool DestroyMenu(IntPtr hMenu);

    // uxtheme 未文档化导出：用于刷新经典菜单主题，避免进程主题模式错配出现「白底白字」
    [DllImport("uxtheme.dll", EntryPoint = "#135", ExactSpelling = true)]
    public static extern int SetPreferredAppMode(int appMode);

    [DllImport("uxtheme.dll", EntryPoint = "#136", ExactSpelling = true)]
    public static extern void FlushMenuThemes();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    public delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WNDCLASSEXW
    {
        public uint cbSize; public uint style; public WndProc lpfnWndProc;
        public int cbClsExtra; public int cbWndExtra; public IntPtr hInstance;
        public IntPtr hIcon; public IntPtr hCursor; public IntPtr hbrBackground;
        public string? lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }
}

/// <summary>Win32 隐藏消息窗口：承载 WM_HOTKEY 与托盘回调，不干扰 WinUI 3 窗口消息循环。</summary>
internal sealed class Win32Host : IDisposable
{
    public event Action<int>? HotkeyReceived;
    public event Action<int>? TrayMessage;
    public event Action? TaskbarCreated;

    public IntPtr Handle { get; }
    private readonly Native.WndProc _proc;
    private static readonly Dictionary<IntPtr, Win32Host> Instances = new();
    private static readonly uint TaskbarCreatedMessage = Native.RegisterWindowMessageW("TaskbarCreated");
    private bool _disposed;

    public Win32Host()
    {
        _proc = WndProc;
        var hInst = Native.GetModuleHandle(null);
        var cls = new Native.WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<Native.WNDCLASSEXW>(),
            style = 0x0002,   // CS_DBLCLKS
            lpfnWndProc = _proc,
            hInstance = hInst,
            lpszClassName = "NumberCounterWin32Host_" + Guid.NewGuid().ToString("N"),
        };
        if (Native.RegisterClassExW(ref cls) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        Handle = Native.CreateWindowExW(0, cls.lpszClassName, "", 0, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        if (Handle == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        Instances[Handle] = this;
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (Instances.TryGetValue(hWnd, out var host))
        {
            if (msg == Native.WM_HOTKEY)
            {
                host.HotkeyReceived?.Invoke(wParam.ToInt32());
                return IntPtr.Zero;
            }
            if (msg == Native.WM_APP)
            {
                host.TrayMessage?.Invoke(lParam.ToInt32());
                return IntPtr.Zero;
            }
            if (TaskbarCreatedMessage != 0 && msg == TaskbarCreatedMessage)
            {
                host.TaskbarCreated?.Invoke();
                return IntPtr.Zero;
            }
            // 其它消息（尤其是弹出菜单的度量/初始化消息）必须交给默认处理，不能一律吞掉返回 0
        }
        return Native.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Instances.Remove(Handle);
        Native.DestroyWindow(Handle);
    }
}

/// <summary>快捷键字符串与虚拟键码互转，兼容旧版配置中的名称。</summary>
internal static class HotkeyUtil
{
    private static readonly Dictionary<string, uint> NameToVk = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<uint, string> VkToName = new();

    static HotkeyUtil()
    {
        for (int i = 0; i <= 9; i++)
        {
            Add(((char)('0' + i)).ToString(), (uint)(0x30 + i));       // D0..D9
            Add("Num" + i, (uint)(0x60 + i));                          // NumPad0..9
        }
        for (int i = 0; i < 26; i++)
            Add(((char)('A' + i)).ToString(), (uint)(0x41 + i));       // A..Z
        for (int i = 1; i <= 24; i++)
            Add("F" + i, (uint)(0x70 + i - 1));

        Add("+", 0xBB); Add("Oemplus", 0xBB);
        Add("-", 0xBD); Add("OemMinus", 0xBD);
        Add(",", 0xBC); Add("Oemcomma", 0xBC);
        Add(".", 0xBE); Add("OemPeriod", 0xBE);
        Add("/", 0xBF); Add("OemQuestion", 0xBF);
        Add(";", 0xBA); Add("OemSemicolon", 0xBA);
        Add("'", 0xDE); Add("OemQuotes", 0xDE);
        Add("[", 0xDB); Add("OemOpenBrackets", 0xDB);
        Add("]", 0xDD); Add("OemCloseBrackets", 0xDD);
        Add("\\", 0xDC); Add("OemBackslash", 0xDC);
        Add("`", 0xC0); Add("Oemtilde", 0xC0);
        Add("Num+", 0x6B); Add("Add", 0x6B);
        Add("Num-", 0x6D); Add("Subtract", 0x6D);
        Add("Num*", 0x6A); Add("Multiply", 0x6A);
        Add("Num/", 0x6F); Add("Divide", 0x6F);
        Add("Num.", 0x6E); Add("Decimal", 0x6E);
        Add("Space", 0x20);
        Add("Tab", 0x09);
        Add("Enter", 0x0D); Add("Return", 0x0D);
        Add("Esc", 0x1B); Add("Escape", 0x1B);
        Add("Backspace", 0x08); Add("Back", 0x08);
        Add("Del", 0x2E); Add("Delete", 0x2E);
        Add("Ins", 0x2D); Add("Insert", 0x2D);
        Add("Home", 0x24); Add("End", 0x23);
        Add("PgUp", 0x21); Add("PageUp", 0x21);
        Add("PgDn", 0x22); Add("PageDown", 0x22);
        Add("Up", 0x26); Add("Down", 0x28);
        Add("Left", 0x25); Add("Right", 0x27);
    }

    private static void Add(string name, uint vk)
    {
        NameToVk.TryAdd(name, vk);
        VkToName.TryAdd(vk, name);
    }

    public static bool IsModifierVk(uint vk) => vk is
        0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0x5D or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    public static bool IsWinPressed() =>
        (Native.GetKeyState(0x5B) & 0x8000) != 0 || (Native.GetKeyState(0x5C) & 0x8000) != 0;

    public static string Format(uint vk, bool ctrl, bool alt, bool shift, bool win)
    {
        if (IsModifierVk(vk)) return string.Empty;
        var sb = new StringBuilder();
        if (ctrl) sb.Append("Ctrl+");
        if (alt) sb.Append("Alt+");
        if (shift) sb.Append("Shift+");
        if (win) sb.Append("Win+");
        sb.Append(VkToName.TryGetValue(vk, out var n) ? n : $"VK{vk}");
        return sb.ToString();
    }

    public static bool TryParse(string? text, out uint modifiers, out uint vk)
    {
        modifiers = 0; vk = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+');
        var i = 0;
        for (; i < parts.Length; i++)
        {
            var t = parts[i].Trim();
            if (t.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || t.Equals("Control", StringComparison.OrdinalIgnoreCase))
                modifiers |= Native.MOD_CONTROL;
            else if (t.Equals("Alt", StringComparison.OrdinalIgnoreCase) || t.Equals("Menu", StringComparison.OrdinalIgnoreCase))
                modifiers |= Native.MOD_ALT;
            else if (t.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                modifiers |= Native.MOD_SHIFT;
            else if (t.Equals("Win", StringComparison.OrdinalIgnoreCase))
                modifiers |= Native.MOD_WIN;
            else break;
        }
        if (i >= parts.Length) return false;
        var keyName = string.Join("+", parts.Skip(i)).Trim();
        if (keyName.Length == 0) return false;
        if (!NameToVk.TryGetValue(keyName, out vk))
            return false;
        return !IsModifierVk(vk);
    }
}

internal sealed class HotkeyManager : IDisposable
{
    private readonly Win32Host _host;
    private readonly Dictionary<int, string> _counterByHotkeyId = new();
    private readonly Dictionary<string, int> _hotkeyIdByCounter = new();
    private readonly Dictionary<int, (uint Mods, uint Vk)> _registeredKey = new();
    private int _nextId = 1;
    private bool _disposed;

    public event Action<string>? HotkeyFired;

    public HotkeyManager(Win32Host host)
    {
        _host = host;
        _host.HotkeyReceived += OnHotkeyReceived;
    }

    private void OnHotkeyReceived(int id)
    {
        if (_counterByHotkeyId.TryGetValue(id, out var counterId))
            HotkeyFired?.Invoke(counterId);
    }

    public string? Register(string counterId, string hotkey)
    {
        if (_disposed) return "热键管理器已释放";
        Unregister(counterId);
        if (string.IsNullOrWhiteSpace(hotkey)) return null;
        if (!HotkeyUtil.TryParse(hotkey, out var modifiers, out var vk))
            return $"快捷键 [{hotkey}] 无法识别";
        // 按规范化后的 (修饰键, 虚拟键) 判重，避免 "+" 与 "Oemplus" 等同一物理键被重复注册
        foreach (var (id, otherCounter) in _counterByHotkeyId)
        {
            if (otherCounter == counterId) continue;
            if (_registeredKey.TryGetValue(id, out var existing) && existing.Mods == modifiers && existing.Vk == vk)
                return $"快捷键 [{hotkey}] 已被其他项占用";
        }
        var newId = _nextId++;
        if (!Native.RegisterHotKey(_host.Handle, newId, modifiers | Native.MOD_NOREPEAT, vk))
            return $"快捷键 [{hotkey}] 注册失败，可能已被系统或其他程序占用";
        _counterByHotkeyId[newId] = counterId;
        _hotkeyIdByCounter[counterId] = newId;
        _registeredKey[newId] = (modifiers, vk);
        return null;
    }

    public void Unregister(string counterId)
    {
        if (_disposed) return;
        if (!_hotkeyIdByCounter.Remove(counterId, out var id)) return;
        Native.UnregisterHotKey(_host.Handle, id);
        _counterByHotkeyId.Remove(id);
        _registeredKey.Remove(id);
    }

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var id in _hotkeyIdByCounter.Values)
            Native.UnregisterHotKey(_host.Handle, id);
        _hotkeyIdByCounter.Clear();
        _counterByHotkeyId.Clear();
        _registeredKey.Clear();
        _host.HotkeyReceived -= OnHotkeyReceived;
        _disposed = true;
    }
}

/// <summary>Win32 托盘图标与右键菜单。</summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    private const uint NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04;
    private const uint MF_STRING = 0x0000, MF_SEPARATOR = 0x0800;
    private const uint TPM_RETURNCMD = 0x0100, TPM_LEFTBUTTON = 0x0000;

    private readonly Win32Host _host;
    private System.Drawing.Icon? _icon;
    private IntPtr _hIcon;
    private bool _added, _disposed;

    public event Action? ShowSettings;
    public event Action? ShowOverlay;
    public event Action? ExitApp;

    public TrayIcon(Win32Host host)
    {
        _host = host;
        _host.TrayMessage += OnTrayMessage;
        _host.TaskbarCreated += OnTaskbarCreated;
        try
        {
            if (Environment.ProcessPath is { } path)
            {
                _icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (_icon is not null) _hIcon = _icon.Handle;
            }
        }
        catch { }
        AddOrModify(NIM_ADD);
    }

    // 资源管理器重启后会广播 TaskbarCreated，需要重新注册托盘图标
    private void OnTaskbarCreated() => AddOrModify(NIM_ADD);

    private void AddOrModify(uint message)
    {
        var data = new Native.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
            hWnd = _host.Handle,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = Native.WM_APP,
            hIcon = _hIcon,
            szTip = "Yimi Live Tools",
        };
        if (Native.Shell_NotifyIconW(message, ref data) != 0)
            _added = message == NIM_ADD;
    }

    private void OnTrayMessage(int code)
    {
        if (code == Native.WM_LBUTTONDBLCLK)
            ShowSettings?.Invoke();
        else if (code == Native.WM_RBUTTONUP)
        {
            // Default=0 跟随系统主题；刷新菜单主题，避免白底白字看不见菜单文字
            try { Native.SetPreferredAppMode(0); Native.FlushMenuThemes(); } catch { }
            var menu = Native.CreatePopupMenu();
            Native.AppendMenuW(menu, MF_STRING, 1, "显示设置窗口");
            Native.AppendMenuW(menu, MF_STRING, 2, "显示显示窗口");
            Native.AppendMenuW(menu, MF_SEPARATOR, 0, "");
            Native.AppendMenuW(menu, MF_STRING, 3, "退出程序");
            Native.GetCursorPos(out var pt);
            // 托盘菜单弹出前需把宿主窗口设为前台，否则点击菜单外部时菜单不会自动关闭
            Native.SetForegroundWindow(_host.Handle);
            var cmd = Native.TrackPopupMenu(menu, TPM_RETURNCMD | TPM_LEFTBUTTON,
                pt.X, pt.Y, 0, _host.Handle, IntPtr.Zero);
            Native.DestroyMenu(menu);
            if (cmd == 1) ShowSettings?.Invoke();
            else if (cmd == 2) ShowOverlay?.Invoke();
            else if (cmd == 3) ExitApp?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.TrayMessage -= OnTrayMessage;
        _host.TaskbarCreated -= OnTaskbarCreated;
        if (_added) AddOrModify(NIM_DELETE);
        _icon?.Dispose();
    }
}
