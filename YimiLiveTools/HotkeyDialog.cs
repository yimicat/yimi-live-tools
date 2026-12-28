using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace NumberCounter;

/// <summary>录入全局快捷键的 WinUI 3 默认风格对话框（确认 / 取消）。</summary>
internal sealed class HotkeyDialog : ContentDialog, IDisposable
{
    private readonly Native.LowLevelKeyboardProc _hookProc;

    private readonly TextBlock _label;
    private readonly HashSet<uint> _modsDown = new();
    private IntPtr _hook = IntPtr.Zero;
    private bool _disposed;
    private string _value;

    public string Value => _value;

    public HotkeyDialog(string initial)
    {
        _value = initial ?? string.Empty;
        Title = "设置快捷键";
        PrimaryButtonText = "确认";
        SecondaryButtonText = "取消";
        DefaultButton = ContentDialogButton.Primary;

        _label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 6, 0),
            Foreground = UiTheme.TryBrush("UiPrimaryTextBrush"),
        };
        var corner = Application.Current.Resources.TryGetValue("ControlCornerRadius", out var c) && c is CornerRadius cr
            ? cr
            : new CornerRadius(4);
        var box = new Border
        {
            Background = UiTheme.TryBrush("UiInputFillBrush"),
            BorderBrush = UiTheme.TryBrush("UiAccentBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = corner,
            Height = 32,
            Margin = new Thickness(0, 0, 0, 10),
            Child = _label,
        };
        var tip = new TextBlock
        {
            Text = "请按下要绑定的按键组合；Delete / Backspace 清空，Esc 或“取消”放弃修改。",
            Foreground = UiTheme.TryBrush("UiSecondaryTextBrush"),
            TextWrapping = TextWrapping.Wrap,
        };
        var panel = new StackPanel { Orientation = Orientation.Vertical, MinWidth = 320 };
        panel.Children.Add(box);
        panel.Children.Add(tip);
        Content = panel;

        AddHandler(KeyDownEvent, (KeyEventHandler)OnXamlKeyDown, true);
        Closed += (_, _) => UninstallHook();
        _hookProc = OnLowLevelKey;
        UpdateLabel();
        InstallHook();
    }

    private void InstallHook()
    {
        if (_hook != IntPtr.Zero || _disposed) return;
        _hook = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, _hookProc, Native.GetModuleHandle(null), 0);
    }

    private void UninstallHook()
    {
        if (_hook == IntPtr.Zero) return;
        Native.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _modsDown.Clear();
    }

    public void Dispose()
    {
        _disposed = true;
        UninstallHook();
    }

    private static bool IsCtrl(uint vk) => vk is 0x11 or 0xA2 or 0xA3;
    private static bool IsAlt(uint vk) => vk is 0x12 or 0xA4 or 0xA5;
    private static bool IsShift(uint vk) => vk is 0x10 or 0xA0 or 0xA1;
    private static bool IsWin(uint vk) => vk is 0x5B or 0x5C;

    private static bool IsDialogControl(uint vk, bool alt) =>
        vk is 0x1B or 0x0D or 0x20 or 0x09 || (alt && vk == 0x73);

    private IntPtr OnLowLevelKey(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var next = () => Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        if (nCode < 0) return next();

        int msg = wParam.ToInt32();
        if (msg != Native.WM_KEYDOWN && msg != Native.WM_SYSKEYDOWN &&
            msg != Native.WM_KEYUP && msg != Native.WM_SYSKEYUP)
            return next();

        var info = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
        uint vk = info.vkCode;
        bool down = msg is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;

        if (HotkeyUtil.IsModifierVk(vk))
        {
            if (down) _modsDown.Add(vk); else _modsDown.Remove(vk);
            return next();
        }
        if (!down) return next();

        bool ctrl = _modsDown.Any(IsCtrl);
        bool alt = _modsDown.Any(IsAlt);
        bool shift = _modsDown.Any(IsShift);
        bool win = _modsDown.Any(IsWin);
        if (IsDialogControl(vk, alt)) return next();

        ApplyKey(vk, ctrl, alt, shift, win);
        return new IntPtr(1);
    }

    private void OnXamlKeyDown(object sender, KeyRoutedEventArgs e)
    {
        uint vk = (uint)e.Key;
        bool ctrl = (Native.GetKeyState(0x11) & 0x8000) != 0;
        bool alt = (Native.GetKeyState(0x12) & 0x8000) != 0;
        bool shift = (Native.GetKeyState(0x10) & 0x8000) != 0;
        bool win = HotkeyUtil.IsWinPressed();
        if (IsDialogControl(vk, alt) || HotkeyUtil.IsModifierVk(vk)) return;
        e.Handled = true;
        ApplyKey(vk, ctrl, alt, shift, win);
    }

    private void ApplyKey(uint vk, bool ctrl, bool alt, bool shift, bool win)
    {
        if (vk is 0x2E or 0x08)
        {
            _value = string.Empty;
        }
        else
        {
            _value = HotkeyUtil.Format(vk, ctrl, alt, shift, win);
        }
        UpdateLabel();
    }

    private void UpdateLabel() =>
        _label.Text = string.IsNullOrWhiteSpace(_value) ? "请按键…" : _value;
}
