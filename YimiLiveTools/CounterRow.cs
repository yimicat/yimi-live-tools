using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI;

namespace NumberCounter;

internal sealed class CounterRow : UserControl
{
    // 表头与数据行共用列宽，保证严格对齐（第 5 列为倒计时归零触发快捷键）
    public static readonly int[] ColWidths = { 132, 92, 128, 84, 84, 150, 128, 76, 140, 72, 72, 76, 226 };
    // 沿用 WinUI 3 默认控件高度（32 DIP），避免在高 DPI 屏上显得过大
    private const double ControlHeight = 32;

    private readonly TextBlock _indexLabel;
    private readonly TextBlock _nameText;
    private readonly TextBox _nameBox;
    private bool _nameEditing;
    private Border? _nameCellHost;
    private readonly TextBlock _valueLabel;
    private readonly Border _root;
    private readonly Func<string[]> _fontProvider;
    private bool _suppress;
    private bool _fontsLoaded;

    public CounterItem Item { get; }
    public HotkeyField Hotkey { get; }
    public HotkeyField ZeroHotkey { get; }
    public NumberBox FontSizeBox { get; }
    public NumberBox DurationBox { get; }
    public NumberBox IncrementBox { get; }
    public NumberBox OutlineWidthBox { get; }
    public ComboBox FontBox { get; }
    public Button FontColorButton { get; }
    public Button OutlineColorButton { get; }
    public ToggleSwitch DisplaySwitch { get; }

    public event Action<CounterRow>? HotkeyChanged;
    public event Action<CounterRow>? ZeroHotkeyChanged;
    public event Action<CounterRow>? DisplayToggled;
    public event Action<CounterRow>? ResetRequested;
    public event Action<CounterRow>? RemoveRequested;
    public event Action<CounterRow>? GeometryChanged;
    public event Action<CounterRow>? AppearanceChanged;
    public event Action<CounterRow>? CountdownChanged;
    public event Action<CounterRow, string>? NameChanged;
    // 下拉框展开期间字体文本变化（如方向键上下移动高亮）→ 实时预览字体，不直接改配置
    public event Action<CounterRow, string>? FontPreviewChanged;
    // 下拉框关闭 → 结束预览（未提交的预览要还原为已保存字体）
    public event Action<CounterRow>? FontPreviewEnded;

    private int _index;
    public int Index
    {
        get => _index;
        set
        {
            _index = value;
            _indexLabel.Text = Item.IsCountdown ? "倒计时" : "数字";
            if (string.IsNullOrWhiteSpace(Item.Name) && !_nameEditing)
                RefreshNameText(Item.Name);
        }
    }

    private string DefaultName => $"{(Item.IsCountdown ? "倒计时" : "数字")} {(_index > 0 ? _index : 1)}";

    public string NameValue => string.IsNullOrEmpty(Item.Name) ? string.Empty : Item.Name;
    public bool IsNameEditing => _nameEditing;
    public TextBox NameEditBox => _nameBox;
    public void CommitNameEdit() => CommitName(true);

    public string HotkeyText => Hotkey.Value;
    public string ZeroHotkeyText => ZeroHotkey.Value;
    public string FontName => !string.IsNullOrWhiteSpace(FontBox.Text)
        ? FontBox.Text.Trim()
        : FontBox.SelectedItem?.ToString()?.Trim() ?? "Consolas";

    public CounterRow(CounterItem item, Func<string[]> fontNamesProvider)
    {
        Item = item;
        _fontProvider = fontNamesProvider;
        var grid = new Grid();
        foreach (var w in ColWidths)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });

        _root = new Border
        {
            BorderBrush = UiTheme.TryBrush("UiDividerBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid,
            Height = 52,
        };
        Content = _root;

        _indexLabel = new TextBlock
        {
            Text = item.IsCountdown ? "倒计时" : "数字",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
        };
        _valueLabel = new TextBlock
        {
            Text = item.IsCountdown ? TimeFormat.Format(item.CurrentSeconds()) : item.Value.ToString(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };

        DurationBox = MakeNumberBox(1, 86400, item.TotalSeconds, item.IsCountdown);
        IncrementBox = MakeNumberBox(1, 86400, item.AddSeconds, item.IsCountdown);
        Hotkey = new HotkeyField { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
        ZeroHotkey = new HotkeyField { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
        FontSizeBox = MakeNumberBox(8, 400, item.FontSize, true);
        OutlineWidthBox = MakeNumberBox(0, 20, item.OutlineWidth, true);

        FontBox = new ComboBox
        {
            IsEditable = true,
            Height = 32,
            MinHeight = 32,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0),
        };
        // 启动时只放入当前字体，首次展开下拉列表再枚举全部系统字体
        var initialFont = string.IsNullOrWhiteSpace(item.FontName) ? "Consolas" : item.FontName;
        FontBox.Items.Add(initialFont);
        FontBox.SelectedItem = initialFont;
        FontBox.DropDownOpened += OnFontDropDownOpened;

        FontColorButton = MakeColorButton(ColorUtil.ParseUi(item.FontColor, UiColor.FromArgb(255,255,255,255)),
            () => { if (!_suppress) AppearanceChanged?.Invoke(this); });
        OutlineColorButton = MakeColorButton(ColorUtil.ParseUi(item.OutlineColor, UiColor.FromArgb(235, 8, 8, 10)),
            () => { if (!_suppress) AppearanceChanged?.Invoke(this); });

        var resetBtn = new Button
        {
            Content = "清零",
            Width = 54,
            Height = ControlHeight,
            Margin = new Thickness(2, 0, 2, 0),
        };
        var delBtn = new Button
        {
            Content = "删除",
            Width = 54,
            Height = ControlHeight,
            Margin = new Thickness(2, 0, 2, 0),
        };
        ApplyDangerColors(delBtn);
        // 显示/隐藏开关：开 = 在显示窗口显示，关 = 隐藏（沿用 WinUI 3 默认 ToggleSwitch 样式）
        DisplaySwitch = new ToggleSwitch
        {
            IsOn = !item.HiddenInOverlay,
            OnContent = "显示",
            OffContent = "隐藏",
            MinWidth = 0,
            Width = 104,
            Height = ControlHeight,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 4, 0),
        };
        ToolTipService.SetToolTip(DisplaySwitch, "控制这一行是否在显示窗口里显示");
        var actionPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0),
        };
        actionPanel.Children.Add(DisplaySwitch);
        actionPanel.Children.Add(resetBtn);
        actionPanel.Children.Add(delBtn);

        // 第 0 列：名称（点击文本切换为输入框，Enter/失焦保存，Esc 取消）
        _nameText = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 4, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        RefreshNameText(item.Name);
        _nameBox = new TextBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0),
            Visibility = Visibility.Collapsed,
        };
        var nameHost = new Border
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = _nameText,
                    };
        ToolTipService.SetToolTip(nameHost, "点击重命名这一行");
        // 用 Grid 叠放文本与输入框，避免切换时列宽跳动
        var nameCell = new Grid();
        nameCell.Children.Add(nameHost);
        nameCell.Children.Add(_nameBox);
        // 编辑时点击区域不应盖住输入框：切换 nameHost 的 IsHitTestVisible
        nameHost.Tapped += (_, _) => BeginNameEdit();

        Place(grid, nameCell, 0);
        Place(grid, _indexLabel, 1);
        Place(grid, _valueLabel, 2);
        Place(grid, DurationBox, 3);
        Place(grid, IncrementBox, 4);
        Place(grid, Hotkey, 5);
        Place(grid, ZeroHotkey, 6);
        Place(grid, FontSizeBox, 7);
        Place(grid, FontBox, 8);
        Place(grid, FontColorButton, 9);
        Place(grid, OutlineColorButton, 10);
        Place(grid, OutlineWidthBox, 11);
        Place(grid, actionPanel, 12);

        _nameCellHost = nameHost;
        _nameBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                CommitName(true);
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.Escape)
            {
                CommitName(false);
                e.Handled = true;
            }
        };
        _nameBox.LostFocus += (_, _) => CommitName(true);

        // 初值设定完成后再绑定事件，避免初始化误触发保存
        Hotkey.SetHotkey(item.Hotkey);
        ZeroHotkey.SetHotkey(item.ZeroTriggerHotkey);
        Hotkey.ValueChanged += () => { if (!_suppress) HotkeyChanged?.Invoke(this); };
        ZeroHotkey.ValueChanged += () => { if (!_suppress) ZeroHotkeyChanged?.Invoke(this); };
        DisplaySwitch.Toggled += (_, _) => { if (!_suppress) DisplayToggled?.Invoke(this); };
        resetBtn.Click += (_, _) => ResetRequested?.Invoke(this);
        delBtn.Click += (_, _) => RemoveRequested?.Invoke(this);
        FontSizeBox.ValueChanged += (_, _) => { if (!_suppress) GeometryChanged?.Invoke(this); };
        FontBox.SelectionChanged += (_, _) => { if (!_suppress) AppearanceChanged?.Invoke(this); };
        FontBox.TextSubmitted += (_, _) => { if (!_suppress) AppearanceChanged?.Invoke(this); };
        // 下拉框展开期间由本行接管 Up/Down/Enter：IsEditable 的 ComboBox 原生方向键会改文本却不提交选中项，
        // 且内部索引与文本易错位（实测第 2 次 Down 会跳项并直接提交）。统一在这里维护索引并驱动预览。
        // PreviewKeyDown 为隧道事件，先于 ComboBox 内部 KeyDown 处理触发，可用 Handled=true 真正拦截
        FontBox.PreviewKeyDown += OnFontNavPreviewKeyDown;
        FontBox.DropDownOpened += (_, _) => OnFontNavDropDownOpened();
        FontBox.DropDownClosed += (_, _) =>
        {
            _fontNavIndex = -1;
            FontPreviewEnded?.Invoke(this);
        };
        OutlineWidthBox.ValueChanged += (_, _) => { if (!_suppress) AppearanceChanged?.Invoke(this); };
        DurationBox.ValueChanged += (_, _) => { if (!_suppress) CountdownChanged?.Invoke(this); };
        IncrementBox.ValueChanged += (_, _) => { if (!_suppress) CountdownChanged?.Invoke(this); };
    }

    private int _fontNavIndex = -1;

    private void RefreshNameText(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            _nameText.Text = DefaultName;
            _nameText.ClearValue(TextBlock.ForegroundProperty);
        }
        else
        {
            _nameText.Text = name;
            _nameText.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    private void BeginNameEdit()
    {
        if (_nameEditing) return;
        _nameEditing = true;
        _nameBox.Text = Item.Name;
        _nameBox.PlaceholderText = DefaultName;
        _nameText.Visibility = Visibility.Collapsed;
        if (_nameCellHost is not null)
        {
            _nameCellHost.Visibility = Visibility.Collapsed;
            _nameCellHost.IsHitTestVisible = false;
        }
        _nameBox.Visibility = Visibility.Visible;
        _nameBox.Focus(FocusState.Programmatic);
        _nameBox.SelectAll();
    }

    private void CommitName(bool apply)
    {
        if (!_nameEditing) return;
        _nameEditing = false;
        var newName = apply ? _nameBox.Text.Trim() : Item.Name;
        _nameBox.Visibility = Visibility.Collapsed;
        if (_nameCellHost is not null)
        {
            _nameCellHost.Visibility = Visibility.Visible;
            _nameCellHost.IsHitTestVisible = true;
        }
        _nameText.Visibility = Visibility.Visible;
        RefreshNameText(newName);
        if (apply && !string.Equals(newName, Item.Name, StringComparison.Ordinal))
            NameChanged?.Invoke(this, newName);
    }

    private void OnFontNavDropDownOpened()
    {
        _fontNavIndex = FindFontIndex(FontName);
    }

    private int FindFontIndex(string name)
    {
        for (var i = 0; i < FontBox.Items.Count; i++)
        {
            if (string.Equals(FontBox.Items[i]?.ToString(), name, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return 0;
    }

    private void OnFontNavPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!FontBox.IsDropDownOpen || FontBox.Items.Count == 0) return;
        if (e.Key is VirtualKey.Up or VirtualKey.Down)
        {
            var delta = e.Key == VirtualKey.Down ? 1 : -1;
            var idx = _fontNavIndex < 0 ? FindFontIndex(FontName) : _fontNavIndex;
            _fontNavIndex = Math.Clamp(idx + delta, 0, FontBox.Items.Count - 1);
            var name = FontBox.Items[_fontNavIndex]?.ToString() ?? string.Empty;
            // 预览阶段只改文本框文字，不改 SelectedItem，避免触发 ComboBox 内部选中提交
            RunSuppressed(() => FontBox.Text = name);
            FontPreviewChanged?.Invoke(this, name);
            e.Handled = true;
        }
        else if (e.Key is VirtualKey.Enter)
        {
            // 先提交当前预览字体再关闭下拉框，避免 DropDownClosed 的还原逻辑把它改回旧字体
            var idx = Math.Clamp(_fontNavIndex < 0 ? 0 : _fontNavIndex, 0, FontBox.Items.Count - 1);
            var committed = FontBox.Items[idx]?.ToString() ?? FontName;
            RunSuppressed(() =>
            {
                FontBox.SelectedItem = FontBox.Items[idx];
                FontBox.Text = committed;
            });
            AppearanceChanged?.Invoke(this);
            FontBox.IsDropDownOpen = false;
            e.Handled = true;
        }
        else if (e.Key is VirtualKey.Escape)
        {
            // 放弃本次预览：恢复为已保存字体并收起下拉框（不提交配置）
            var saved = Item.FontName;
            RunSuppressed(() => FontBox.Text = saved);
            FontBox.IsDropDownOpen = false;
            FontPreviewChanged?.Invoke(this, saved);
            e.Handled = true;
        }
    }

    private void OnFontDropDownOpened(object? sender, object e)
    {
        if (_fontsLoaded) return;
        _fontsLoaded = true;
        var current = FontName;
        var fonts = _fontProvider();
        RunSuppressed(() =>
        {
            FontBox.Items.Clear();
            foreach (var name in fonts) FontBox.Items.Add(name);
            if (!FontBox.Items.Contains(current)) FontBox.Items.Add(current);
            FontBox.SelectedItem = current;
        });
    }

    private static void Place(Grid grid, FrameworkElement child, int column)
    {
        Grid.SetColumn(child, column);
        grid.Children.Add(child);
    }

    private static NumberBox MakeNumberBox(double min, double max, double value, bool enabled) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = Math.Clamp(value, min, max),
        IsEnabled = enabled,
        Height = ControlHeight,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(2, 0, 2, 0),
        SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
    };

    // 删除按钮用 Fluent 危险红，仅覆盖默认按钮模板的颜色资源，圆角/内边距/字体等仍沿用 WinUI 3 默认样式
    private static void ApplyDangerColors(Button btn)
    {
        static SolidColorBrush Brush(byte r, byte g, byte b) => new(UiColor.FromArgb(255, r, g, b));
        var white = Brush(255, 255, 255);
        var red = Brush(196, 43, 28);        // 常态 #C42B1C
        var redHover = Brush(176, 39, 26);   // 悬停 #B0271A
        var redPressed = Brush(153, 34, 23); // 按下 #992217
        var redDisabled = Brush(110, 82, 79);
        var disabledText = Brush(230, 230, 230);

        btn.Resources["ButtonBackground"] = red;
        btn.Resources["ButtonBackgroundPointerOver"] = redHover;
        btn.Resources["ButtonBackgroundPressed"] = redPressed;
        btn.Resources["ButtonBackgroundDisabled"] = redDisabled;
        btn.Resources["ButtonForeground"] = white;
        btn.Resources["ButtonForegroundPointerOver"] = white;
        btn.Resources["ButtonForegroundPressed"] = white;
        btn.Resources["ButtonForegroundDisabled"] = disabledText;
        btn.Resources["ButtonBorderBrush"] = red;
        btn.Resources["ButtonBorderBrushPointerOver"] = redHover;
        btn.Resources["ButtonBorderBrushPressed"] = redPressed;
        btn.Resources["ButtonBorderBrushDisabled"] = redDisabled;
    }

    private static Button MakeColorButton(Color color, Action onPicked)
    {
        var btn = new Button
        {
            Width = 40,
            Height = ControlHeight,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0),
            // 色块背景展示用户所选颜色，其余外观沿用 WinUI 3 默认按钮
            Background = new SolidColorBrush(color),
            BorderBrush = UiTheme.TryBrush("UiDividerBrush"),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        var picker = new ColorPicker { Color = color, IsAlphaEnabled = false, Margin = new Thickness(10) };
        var ok = new Button { Content = "确定", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
        var panel = new StackPanel { Orientation = Orientation.Vertical };
        panel.Children.Add(picker);
        panel.Children.Add(ok);
        var flyout = new Flyout { Content = panel };
        btn.Flyout = flyout;
        ok.Click += (_, _) =>
        {
            var c = picker.Color;
            btn.Background = new SolidColorBrush(c);
            flyout.Hide();
            onPicked();
        };
        return btn;
    }

    public void SetValue(int value) =>
        _valueLabel.Text = Item.IsCountdown ? TimeFormat.Format(value) : value.ToString();

    public void SetSeconds(int seconds) => _valueLabel.Text = TimeFormat.Format(seconds);

    public void SetDuration(int seconds) => RunSuppressed(() => DurationBox.Value = Math.Clamp(seconds, (double)DurationBox.Minimum, (double)DurationBox.Maximum));

    public void SetIncrement(int seconds) => RunSuppressed(() => IncrementBox.Value = Math.Clamp(seconds, (double)IncrementBox.Minimum, (double)IncrementBox.Maximum));

    public void SetHotkey(string hotkey) => RunSuppressed(() => Hotkey.SetHotkey(hotkey));

    public void SetZeroHotkey(string hotkey) => RunSuppressed(() => ZeroHotkey.SetHotkey(hotkey));

    public void SetFontName(string fontName) => RunSuppressed(() => FontBox.Text = fontName);

    private void RunSuppressed(Action action)
    {
        _suppress = true;
        try { action(); }
        finally { _suppress = false; }
    }

    public Color CurrentFontColor => ((SolidColorBrush)FontColorButton.Background).Color;
    public Color CurrentOutlineColor => ((SolidColorBrush)OutlineColorButton.Background).Color;
}
