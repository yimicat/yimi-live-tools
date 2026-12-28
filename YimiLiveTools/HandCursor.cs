using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace NumberCounter;

/// <summary>
/// 统一给按钮设置「手型」悬停光标：仅 IsEnabled 的按钮悬停时显示手型，移出或被禁用时恢复箭头。
/// WinUI 3 按钮默认是箭头光标，ProtectedCursor 的 setter 非 public，这里通过反射调用官方属性，避免替换全部按钮类型。
/// </summary>
internal static class HandCursor
{
    private static readonly PropertyInfo? CursorProp =
        typeof(UIElement).GetProperty("ProtectedCursor",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly MethodInfo? CursorSetter = CursorProp?.GetSetMethod(true);

    private static InputSystemCursor? _hand;
    private static InputSystemCursor? _arrow;
    private static readonly ConditionalWeakTable<Button, object> Hooked = new();

    public static void ApplyAll(DependencyObject root)
    {
        if (root is null) return;
        if (root is Button btn) Hook(btn);
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            ApplyAll(VisualTreeHelper.GetChild(root, i));
    }

    /// <summary>对话框不在主窗口视觉树里，需在 Opened（模板按钮已生成）后挂接。</summary>
    public static void ApplyDialog(ContentDialog dialog)
    {
        ApplyAll(dialog);
        dialog.Opened += (_, _) => dialog.DispatcherQueue.TryEnqueue(() => ApplyAll(dialog));
    }

    private static void Hook(Button btn)
    {
        if (Hooked.TryGetValue(btn, out _)) return;
        Hooked.Add(btn, new object());

        // 用 AddHandler 且 handledEventsToo=true，同时覆盖按钮模板内部子元素冒泡上来的事件
        btn.AddHandler(UIElement.PointerEnteredEvent,
            new PointerEventHandler((_, _) => SetCursor(btn, btn.IsEnabled)), true);
        btn.AddHandler(UIElement.PointerMovedEvent,
            new PointerEventHandler((_, _) => SetCursor(btn, btn.IsEnabled)), true);
        btn.AddHandler(UIElement.PointerExitedEvent,
            new PointerEventHandler((_, e) =>
            {
                // 子元素之间的移动也会冒泡 PointerExited，只有指针真正离开按钮范围才恢复箭头
                if (!IsInside(btn, e)) SetCursor(btn, false);
            }), true);
        btn.IsEnabledChanged += (_, _) =>
        {
            if (!btn.IsEnabled) SetCursor(btn, false);
        };
    }

    private static bool IsInside(Button btn, PointerRoutedEventArgs e)
    {
        try
        {
            var p = e.GetCurrentPoint(btn).Position;
            return p.X >= 0 && p.Y >= 0 && p.X <= btn.ActualWidth && p.Y <= btn.ActualHeight;
        }
        catch
        {
            return false;
        }
    }

    private static void SetCursor(Button btn, bool hand)
    {
        if (CursorSetter is null || CursorProp is null) return;
        try
        {
            var desired = hand
                ? _hand ??= InputSystemCursor.Create(InputSystemCursorShape.Hand)
                : _arrow ??= InputSystemCursor.Create(InputSystemCursorShape.Arrow);
            // 已是目标光标则不重复设置，避免鼠标移动时频繁反射赋值
            if (ReferenceEquals(CursorProp.GetValue(btn), desired)) return;
            CursorSetter.Invoke(btn, new object[] { desired });
        }
        catch
        {
            // 光标设置失败不影响按钮功能
        }
    }
}
