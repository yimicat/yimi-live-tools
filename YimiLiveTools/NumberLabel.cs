using System.Drawing;
using System.Drawing.Drawing2D;

namespace NumberCounter;

/// <summary>
/// 一个数字的数据与绘制逻辑。
/// 注意：不再继承 Control。所有数字由 NumberCanvas 在同一画布上统一绘制，
/// 避免多个透明子控件叠加时互相擦除（WinForms 透明背景会让父窗体重画其区域，
/// 从而把下层数字"挖空"）。
/// </summary>
internal sealed class NumberLabel : IDisposable
{
    public string Id { get; set; } = string.Empty;

    private int _value;
    private int _fontSize = 72;   // 必须与配置项默认字号一致
    private string _fontName = "Consolas";
    private Color _fontColor = Color.White;
    private Color _outlineColor = Color.FromArgb(235, 8, 8, 10);
    private int _outlineWidth = 3;

    // 绘制缓存：字体、测量结果与画刷按参数复用，避免每帧重复创建 GDI+ 对象
    private Font? _cachedFont;
    private string _cachedFontKeyName = string.Empty;
    private int _cachedFontKeySize = -1;
    private Size _measuredSize;
    private string? _measuredText;
    private string _measuredFontName = string.Empty;
    private int _measuredFontSize = -1;
    private int _measuredOutline = -1;
    private SolidBrush? _fillBrush;
    private Color _fillBrushColor;
    private SolidBrush? _outlineBrush;
    private Color _outlineBrushColor;
    private static readonly StringFormat DrawFormat = new()
    {
        Alignment = StringAlignment.Center,
        LineAlignment = StringAlignment.Center,
    };
    private static readonly Bitmap MeasureBitmap = new(1, 1);
    private static readonly Graphics MeasureGraphics = Graphics.FromImage(MeasureBitmap);

    public int X { get; set; }
    public int Y { get; set; }

    // 倒计时显示的时间文本；为 null 时按普通数字显示 Value
    private string? _displayText;
    public string? DisplayText
    {
        get => _displayText;
        set => _displayText = value;
    }

    private string Text => _displayText ?? _value.ToString();

    public int Value
    {
        get => _value;
        set => _value = value;
    }

    public int NumberFontSize
    {
        get => _fontSize;
        set => _fontSize = Math.Clamp(value, 8, 400);
    }

    public string NumberFontName
    {
        get => _fontName;
        set => _fontName = string.IsNullOrWhiteSpace(value) ? "Consolas" : value.Trim();
    }

    public Color NumberFontColor
    {
        get => _fontColor;
        set => _fontColor = value;
    }

    public Color NumberOutlineColor
    {
        get => _outlineColor;
        set => _outlineColor = value;
    }

    public int NumberOutlineWidth
    {
        get => _outlineWidth;
        set => _outlineWidth = Math.Clamp(value, 0, 20);
    }

    private Font GetFont()
    {
        var size = Math.Clamp(_fontSize, 8, 400);
        var name = string.IsNullOrWhiteSpace(_fontName) ? "Consolas" : _fontName;
        if (_cachedFont is not null && _cachedFontKeySize == size && _cachedFontKeyName == name)
            return _cachedFont;
        _cachedFont?.Dispose();
        try
        {
            _cachedFont = new Font(name, size, FontStyle.Bold, GraphicsUnit.Pixel);
        }
        catch
        {
            _cachedFont = new Font("Consolas", size, FontStyle.Bold, GraphicsUnit.Pixel);
        }
        _cachedFontKeyName = name;
        _cachedFontKeySize = size;
        return _cachedFont;
    }

    /// <summary>按当前数值+字体测量出所需矩形尺寸（与绘制用同一 StringFormat，避免裁字）。</summary>
    public Size MeasureSize()
    {
        var font = GetFont();
        var text = Text;
        if (_measuredText == text &&
            _measuredFontName == _cachedFontKeyName &&
            _measuredFontSize == _cachedFontKeySize &&
            _measuredOutline == _outlineWidth)
            return _measuredSize;

        var size = MeasureGraphics.MeasureString(text, font, PointF.Empty, DrawFormat);
        var d = Math.Max(1, _outlineWidth);
        var pad = d * 2 + 16;
        _measuredSize = new Size(
            Math.Max(24, (int)Math.Ceiling(size.Width) + pad),
            Math.Max(24, (int)Math.Ceiling(size.Height) + pad));
        _measuredText = text;
        _measuredFontName = _cachedFontKeyName;
        _measuredFontSize = _cachedFontKeySize;
        _measuredOutline = _outlineWidth;
        return _measuredSize;
    }

    /// <summary>该数字在显示窗口客户区中的矩形。</summary>
    public Rectangle Bounds()
    {
        var s = MeasureSize();
        return new Rectangle(X, Y, s.Width, s.Height);
    }

    public bool HitTest(Point clientPoint) => Bounds().Contains(clientPoint);

    private SolidBrush GetFillBrush()
    {
        if (_fillBrush is null || _fillBrushColor != _fontColor)
        {
            _fillBrush?.Dispose();
            _fillBrush = new SolidBrush(_fontColor);
            _fillBrushColor = _fontColor;
        }
        return _fillBrush;
    }

    private SolidBrush GetOutlineBrush()
    {
        if (_outlineBrush is null || _outlineBrushColor != _outlineColor)
        {
            _outlineBrush?.Dispose();
            _outlineBrush = new SolidBrush(_outlineColor);
            _outlineBrushColor = _outlineColor;
        }
        return _outlineBrush;
    }

    /// <summary>只绘制文字像素（描边+填充），不画任何背景块，因此不会擦除下层数字。</summary>
    public void Draw(Graphics g)
    {
        var rect = Bounds();
        var rf = new RectangleF(rect.X, rect.Y, rect.Width, rect.Height);
        var text = Text;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

        var font = GetFont();
        var sf = DrawFormat;

        var outlineBrush = GetOutlineBrush();
        var d = _outlineWidth;
        if (d > 0)
        {
            int[] offsets = { -d, 0, d };
            foreach (var dx in offsets)
            foreach (var dy in offsets)
            {
                if (dx == 0 && dy == 0) continue;
                g.DrawString(text, font, outlineBrush,
                    new RectangleF(rf.X + dx, rf.Y + dy, rf.Width, rf.Height), sf);
            }
        }
        g.DrawString(text, font, GetFillBrush(), rf, sf);
    }

    public void Dispose()
    {
        _cachedFont?.Dispose();
        _cachedFont = null;
        _fillBrush?.Dispose();
        _fillBrush = null;
        _outlineBrush?.Dispose();
        _outlineBrush = null;
    }
}
