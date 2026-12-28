using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace NumberCounter;

internal static class UiColor
{
    public static Windows.UI.Color FromArgb(byte a, byte r, byte g, byte b) =>
        new Windows.UI.Color { A = a, R = r, G = g, B = b };
}

internal static class UiTheme
{
    /// <summary>取 App.xaml 暴露的 WinUI 3 默认主题刷，找不到则返回 null 保持控件默认样式。</summary>
    public static Brush? TryBrush(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) ? value as Brush : null;
}
