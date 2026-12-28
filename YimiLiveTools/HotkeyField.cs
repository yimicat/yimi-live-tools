using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace NumberCounter;

/// <summary>快捷键文本显示控件：点击后弹出 HotkeyDialog 录入，确认后更新快捷键。</summary>
internal sealed class HotkeyField : UserControl
{
    private readonly TextBlock _label;
    private string _value = string.Empty;

    public event Action? ValueChanged;

    public string Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            UpdateVisual();
        }
    }

    public void SetHotkey(string value) => Value = value;

    public HotkeyField()
    {
        IsTabStop = true;
        _label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
        };
        Content = _label;
        PointerPressed += async (_, _) => await OpenDialogAsync();
        KeyDown += async (_, e) =>
        {
            if (e.Key == VirtualKey.Enter || e.Key == VirtualKey.Space)
            {
                e.Handled = true;
                await OpenDialogAsync();
            }
        };
        UpdateVisual();
    }

    private void UpdateVisual()
    {
        var empty = string.IsNullOrWhiteSpace(_value);
        _label.Text = empty ? "未设置" : _value;
        _label.Foreground = UiTheme.TryBrush(empty ? "UiSecondaryTextBrush" : "UiPrimaryTextBrush");
    }

    private async Task OpenDialogAsync()
    {
        if (XamlRoot is null) return;
        using var dialog = new HotkeyDialog(_value) { XamlRoot = XamlRoot };
        HandCursor.ApplyDialog(dialog);
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary || dialog.Value == _value) return;

        Value = dialog.Value;
        ValueChanged?.Invoke();
    }
}
