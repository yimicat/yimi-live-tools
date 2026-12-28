using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace NumberCounter;

internal sealed class CounterRow : UserControl
{
    // 表头与数据行共用列宽，保证严格对齐
    public static readonly int[] ColWidths = { 92, 128, 84, 84, 168, 76, 140, 72, 72, 76, 120 };
    // 沿用 WinUI 3 默认控件高度（32 DIP），避免在高 DPI 屏上显得过大
    private const double ControlHeight = 32;

    private readonly TextBlock _indexLabel;
    private readonly TextBlock _valueLabel;
    private readonly Border _root;
    private readonly Func<string[]> _fontProvider;
    private bool _suppress;
    private bool _fontsLoaded;

    public CounterItem Item { get; }
    public HotkeyField Hotkey { get; }
    public NumberBox FontSizeBox { get; }
    public NumberBox DurationBox { get; }
    public NumberBox IncrementBox { get; }
    public NumberBox OutlineWidthBox { get; }
    public ComboBox FontBox { get; }
    public Button FontColorButton { get; }
    public Button OutlineColorButton { get; }

    public event Action<CounterRow>? HotkeyChanged;
    public event Action<CounterRow>? ResetRequested;
    public event Action<CounterRow>? RemoveRequested;
    public event Action<CounterRow>? GeometryChanged;
    public event Action<CounterRow>? AppearanceChanged;
    public event Action<CounterRow>? CountdownChanged;

    private int _index;
    public int Index
    {
        get => _index;
        set
        {
            _index = value;
            _indexLabel.Text = $"{(Item.IsCountdown ? "倒计时" : "数字")} {value}";
        }
    }

    public string HotkeyText => Hotkey.Value;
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
            Text = item.IsCountdown ? "倒计时 1" : "数字 1",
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
        var actionPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actionPanel.Children.Add(resetBtn);
        actionPanel.Children.Add(delBtn);

        Place(grid, _indexLabel, 0);
        Place(grid, _valueLabel, 1);
        Place(grid, DurationBox, 2);
        Place(grid, IncrementBox, 3);
        Place(grid, Hotkey, 4);
        Place(grid, FontSizeBox, 5);
        Place(grid, FontBox, 6);
        Place(grid, FontColorButton, 7);
        Place(grid, OutlineColorButton, 8);
        Place(grid, OutlineWidthBox, 9);
        Place(grid, actionPanel, 10);

        // 初值设定完成后再绑定事件，避免初始化误触发保存
        Hotkey.SetHotkey(item.Hotkey);
        Hotkey.ValueChanged += () => { if (!_suppress) HotkeyChanged?.Invoke(this); };
        resetBtn.Click += (_, _) => ResetRequested?.Invoke(this);
        delBtn.Click += (_, _) => RemoveRequested?.Invoke(this);
        FontSizeBox.ValueChanged += (_, _) => { if (!_suppress) GeometryChanged?.Invoke(this); };
        FontBox.SelectionChanged += (_, _) => { if (!_suppress) AppearanceChanged?.Invoke(this); };
        FontBox.TextSubmitted += (_, _) => { if (!_suppress) AppearanceChanged?.Invoke(this); };
        OutlineWidthBox.ValueChanged += (_, _) => { if (!_suppress) AppearanceChanged?.Invoke(this); };
        DurationBox.ValueChanged += (_, _) => { if (!_suppress) CountdownChanged?.Invoke(this); };
        IncrementBox.ValueChanged += (_, _) => { if (!_suppress) CountdownChanged?.Invoke(this); };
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

    private void RunSuppressed(Action action)
    {
        _suppress = true;
        try { action(); }
        finally { _suppress = false; }
    }

    public Color CurrentFontColor => ((SolidColorBrush)FontColorButton.Background).Color;
    public Color CurrentOutlineColor => ((SolidColorBrush)OutlineColorButton.Background).Color;
}
