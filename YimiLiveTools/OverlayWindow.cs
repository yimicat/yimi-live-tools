using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NumberCounter;

/// <summary>
/// 置顶透明显示窗口（纯 Win32 + WS_EX_LAYERED + UpdateLayeredWindow）。
/// 32bpp ARGB 离屏位图逐像素 alpha 透明，抗锯齿边缘无品红彩边。
/// 不依赖 WinForms，由 WinUI 3 应用主线程消息泵驱动。
/// </summary>
internal sealed class OverlayWindow : IDisposable
{
    #region Win32
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; public POINT(int x, int y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int CX; public int CY; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint Size; public int Width; public int Height; public ushort Planes; public ushort BitCount;
        public uint Compression; public uint SizeImage; public int XPelsPerMeter; public int YPelsPerMeter;
        public uint ClrUsed; public uint ClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO { public BITMAPINFOHEADER Header; }

    private const byte AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;
    private const uint ULW_ALPHA = 0x00000002;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_EX_LAYERED = 0x00080000;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_NOACTIVATE = 0x08000000;
    private const int SW_SHOW = 5, SW_HIDE = 0;
    private const int SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_NOZORDER = 0x0004;
    private const IntPtr HWND_TOPMOST = (IntPtr)(-1);
    private const IntPtr HWND_NOTOPMOST = (IntPtr)(-2);

    private const int WM_SIZE = 0x0005;
    private const int WM_TIMER = 0x011B;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_SHOWWINDOW = 0x0018;
    private const int WM_DESTROY = 0x0002;
    private const int WM_CAPTURECHANGED = 0x0215;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
        ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc,
        uint crKey, ref BLENDFUNCTION blend, uint dwFlags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteDC(IntPtr hDC);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(IntPtr hDC, ref BITMAPINFO bmi, uint usage,
        out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref Native.WNDCLASSEXW lpwcx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
        IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);
    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    #endregion

    private static readonly Dictionary<IntPtr, OverlayWindow> Instances = new();
    private readonly Native.WndProc _proc;
    private readonly IntPtr _hwnd;
    private readonly Dictionary<string, NumberLabel> _labels = new();
    private readonly object _renderLock = new();
    private bool _disposed;
    private bool _captured;
    private bool _suppressRender;

    public event Action<string, int, int>? NumberPositionChanged;
    public event Action<string, int>? NumberFontSizeChanged;
    public event Action<int, int>? WindowPositionChanged;
    public event Action? HiddenByUser;

    // 分层绘制资源
    private readonly IntPtr _screenDC, _memDC;
    private IntPtr _hBitmap, _oldBitmap, _dibBits;
    private Bitmap? _backBuffer;
    private int _bufferW, _bufferH;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _hoverTimer;

    // 交互状态
    private bool _windowDragging, _handleDragging, _handleHover, _handleVisible;
    private Point _windowDragStart, _windowStartLocation, _handleDragStart, _handleWindowStart;
    private NumberLabel? _dragTarget;
    private Point _numberDragStart, _numberStartLocation;

    private static readonly Color HandleNormal = Color.FromArgb(62, 62, 70);
    private static readonly Color HandleHover = Color.FromArgb(105, 105, 115);

    private Size ClientSize => new(_bufferW, _bufferH);
    private Rectangle Bounds
    {
        get
        {
            GetWindowRect(_hwnd, out var r);
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }
    }
    private Rectangle HandleRect => new(Math.Max(4, (_bufferW - 58) / 2), 4, 58, 20);

    public OverlayWindow(AppConfig config)
    {
        _proc = WndProc;
        var hInst = GetModuleHandle(null);
        var cls = new Native.WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<Native.WNDCLASSEXW>(),
            style = 0x0008,   // CS_DBLCLKS（双击隐藏依赖该窗口类样式）
            lpfnWndProc = _proc,
            hInstance = hInst,
            lpszClassName = "NumberCounterOverlay_" + Guid.NewGuid().ToString("N"),
        };
        if (RegisterClassExW(ref cls) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        var exStyle = WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | (config.AlwaysOnTop ? WS_EX_TOPMOST : 0);
        _hwnd = CreateWindowExW(exStyle, cls.lpszClassName, "Yimi Live Tools - 显示窗口",
            WS_POPUP, config.OverlayX, config.OverlayY, config.OverlayWidth, config.OverlayHeight,
            IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        Instances[_hwnd] = this;

        _screenDC = GetDC(IntPtr.Zero);
        _memDC = CreateCompatibleDC(_screenDC);
        _backBuffer = CreateBuffer(config.OverlayWidth, config.OverlayHeight, out _hBitmap, out _dibBits);
        _oldBitmap = SelectObject(_memDC, _hBitmap);
        _bufferW = config.OverlayWidth;
        _bufferH = config.OverlayHeight;

        // 悬停检测用 DispatcherQueueTimer（WinUI 消息循环会吞掉 SetTimer 的 WM_TIMER），
        // 仅在窗口可见时运行，隐藏时停止，避免空转唤醒
        _hoverTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(60);
        _hoverTimer.Tick += (_, _) => HoverTick();
        if (config.ShowOverlay) Show();
    }

    private static Bitmap CreateBuffer(int w, int h, out IntPtr hBitmap, out IntPtr bits)
    {
        var bi = new BITMAPINFO();
        bi.Header.Size = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
        bi.Header.Width = w;
        bi.Header.Height = -h;
        bi.Header.Planes = 1;
        bi.Header.BitCount = 32;
        bi.Header.Compression = 0;
        hBitmap = CreateDIBSection(IntPtr.Zero, ref bi, 0, out bits, IntPtr.Zero, 0);
        return new Bitmap(w, h, w * 4, PixelFormat.Format32bppArgb, bits);
    }

    private void EnsureBufferSize(int w, int h)
    {
        if (w <= 0 || h <= 0) return;
        if (_bufferW == w && _bufferH == h) return;
        lock (_renderLock)
        {
            // 先释放引用 DIB 内存的托管 Bitmap，再恢复旧位图并删除 DIB 对象
            _backBuffer?.Dispose();
            _backBuffer = null;
            SelectObject(_memDC, _oldBitmap);
            DeleteObject(_hBitmap);
            _backBuffer = CreateBuffer(w, h, out _hBitmap, out _dibBits);
            _oldBitmap = SelectObject(_memDC, _hBitmap);
            _bufferW = w;
            _bufferH = h;
        }
    }

    public bool Visible => IsWindowVisible(_hwnd);
    public void Show()
    {
        ShowWindow(_hwnd, SW_SHOW);
        StartHoverTimer();
        Commit();
        Render();
    }
    public void Hide()
    {
        ShowWindow(_hwnd, SW_HIDE);
        StopHoverTimer();
        _handleVisible = false;
        _handleHover = false;
    }

    private void StartHoverTimer()
    {
        if (!_hoverTimer.IsRunning) _hoverTimer.Start();
    }
    private void StopHoverTimer() => _hoverTimer.Stop();

    private void SetTopMost(bool topMost) =>
        SetWindowPos(_hwnd, topMost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    private void SetWindowSize(int w, int h)
    {
        SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, w, h, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
        EnsureBufferSize(w, h);
        Render();
    }

    public void ApplyConfig(AppConfig config)
    {
        if (ClientSize.Width != config.OverlayWidth || ClientSize.Height != config.OverlayHeight)
            SetWindowSize(config.OverlayWidth, config.OverlayHeight);
        SetTopMost(config.AlwaysOnTop);
    }

    #region 绘制
    private void Render()
    {
        if (_suppressRender) return;
        if (_backBuffer is null || !Visible) return;
        lock (_renderLock)
        {
            using (var g = Graphics.FromImage(_backBuffer))
            {
                g.Clear(Color.Transparent);
                using var pen = new Pen(Color.FromArgb(220, 20, 20, 20), 2f);
                g.DrawRectangle(pen, new Rectangle(1, 1, _bufferW - 2, _bufferH - 2));
                foreach (var label in _labels.Values)
                    label.Draw(g);
                if (_handleVisible)
                    DrawHandle(g);
            }
            Commit();
        }
    }

    private void DrawHandle(Graphics g)
    {
        var r = HandleRect;
        using var bg = new SolidBrush(_handleHover ? HandleHover : HandleNormal);
        g.FillRectangle(bg, r);
        using var pen = new Pen(Color.FromArgb(210, 210, 218), 1.6f);
        for (var i = 0; i < 3; i++)
        {
            var y = r.Y + 6 + i * 4;
            g.DrawLine(pen, r.X + 18, y, r.Right - 18, y);
        }
    }

    private void Commit()
    {
        GetWindowRect(_hwnd, out var r);
        var pptDst = new POINT(r.Left, r.Top);
        var size = new SIZE { CX = _bufferW, CY = _bufferH };
        var pptSrc = new POINT(0, 0);
        var blend = new BLENDFUNCTION
        {
            BlendOp = AC_SRC_OVER, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA
        };
        UpdateLayeredWindow(_hwnd, _screenDC, ref pptDst, ref size, _memDC, ref pptSrc, 0, ref blend, ULW_ALPHA);
    }
    #endregion

    #region 数据接口
    public void AddOrUpdate(CounterItem item)
    {
        // 被单选开关隐藏的行不在显示窗口绘制；X/Y 等参数仍保留在配置里，取消隐藏后原位恢复
        if (item.HiddenInOverlay)
        {
            Remove(item.Id);
            return;
        }
        if (!_labels.TryGetValue(item.Id, out var label))
        {
            label = new NumberLabel { Id = item.Id };
            _labels[item.Id] = label;
        }
        label.Value = item.Value;
        label.DisplayText = item.IsCountdown ? TimeFormat.Format(item.CurrentSeconds()) : null;
        label.NumberFontSize = item.FontSize;
        label.NumberFontName = item.FontName;
        label.NumberFontColor = ColorUtil.Parse(item.FontColor, Color.White);
        label.NumberOutlineColor = ColorUtil.Parse(item.OutlineColor, Color.FromArgb(235, 8, 8, 10));
        label.NumberOutlineWidth = item.OutlineWidth;
        label.X = item.X;
        label.Y = item.Y;
        Render();
    }

    // 字体下拉框方向键实时预览：只临时改显示窗口的字体，不改配置、不触发落盘
    public void PreviewFont(string id, string fontName)
    {
        if (string.IsNullOrWhiteSpace(fontName)) return;
        if (!_labels.TryGetValue(id, out var label)) return;
        label.NumberFontName = fontName.Trim();
        Render();
    }

    public void UpdateCountdownText(string id, string text)
    {
        if (!_labels.TryGetValue(id, out var label)) return;
        if (label.DisplayText == text) return;
        label.DisplayText = text;
        Render();
    }

    public void Remove(string id)
    {
        if (!_labels.Remove(id, out var label)) return;
        label.Dispose();
        Render();
    }

    public void SyncAll(AppConfig config)
    {
        var ids = config.Items.Select(i => i.Id).ToHashSet();
        foreach (var id in _labels.Keys.Except(ids).ToList())
            Remove(id);
        // 批量同步时只重绘一次，避免启动时按条目数重复整窗绘制
        _suppressRender = true;
        try
        {
            foreach (var item in config.Items)
                AddOrUpdate(item);
        }
        finally
        {
            _suppressRender = false;
        }
        Render();
    }

    private string? IdOf(NumberLabel label) =>
        _labels.FirstOrDefault(kv => ReferenceEquals(kv.Value, label)).Key;

    private NumberLabel? HitTest(Point p)
    {
        foreach (var label in _labels.Values.Reverse())
            if (label.HitTest(p)) return label;
        return null;
    }
    #endregion

    #region 消息与交互
    private static int LoWord(IntPtr l) => unchecked((short)(l.ToInt32() & 0xFFFF));
    private static int HiWord(IntPtr l) => unchecked((short)((l.ToInt32() >> 16) & 0xFFFF));

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_SIZE:
                EnsureBufferSize(LoWord(lParam), HiWord(lParam));
                Render();
                return IntPtr.Zero;
            case WM_SHOWWINDOW:
                if (wParam != IntPtr.Zero)
                {
                    StartHoverTimer();
                    Render();
                }
                else
                {
                    StopHoverTimer();
                }
                return IntPtr.Zero;
            case WM_TIMER:
                return IntPtr.Zero;
            case WM_LBUTTONDOWN:
                OnLeftDown(new Point(LoWord(lParam), HiWord(lParam)));
                return IntPtr.Zero;
            case WM_MOUSEMOVE:
                OnMouseMove(new Point(LoWord(lParam), HiWord(lParam)));
                return IntPtr.Zero;
            case WM_LBUTTONUP:
                EndDrag();
                return IntPtr.Zero;
            case WM_CAPTURECHANGED:
                // 捕获被系统夺走（如 Alt+Tab）时结束拖拽并落盘最终位置
                if (_captured)
                {
                    _captured = false;
                    EndDrag();
                }
                return IntPtr.Zero;
            case WM_MOUSEWHEEL:
                var pt = new POINT(LoWord(lParam), HiWord(lParam));
                ScreenToClient(_hwnd, ref pt);
                OnWheel(HiWord(wParam), new Point(pt.X, pt.Y));
                return IntPtr.Zero;
            case WM_LBUTTONDBLCLK:
                if (HitTest(new Point(LoWord(lParam), HiWord(lParam))) is null &&
                    !(_handleVisible && HandleRect.Contains(new Point(LoWord(lParam), HiWord(lParam)))))
                {
                    Hide();
                    // 通知设置窗口同步隐藏状态并保存，重启后不再自动出现
                    HiddenByUser?.Invoke();
                }
                return IntPtr.Zero;
            case WM_DESTROY:
                StopHoverTimer();
                return IntPtr.Zero;
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void HoverTick()
    {
        if (!Visible) return;
        Native.GetCursorPos(out var cur);
        var client = PointToClient(new Point(cur.X, cur.Y));
        var overWindow = ClientRectangle.Contains(client);
        var overHandle = _handleVisible && HandleRect.Contains(client);
        var dragging = _windowDragging || _handleDragging || _dragTarget is not null;

        var newVisible = dragging || overWindow;
        var newHover = overHandle || _handleDragging;
        if (newVisible != _handleVisible || newHover != _handleHover)
        {
            _handleVisible = newVisible;
            _handleHover = newHover;
            Render();
        }
    }

    private Rectangle ClientRectangle => new(0, 0, _bufferW, _bufferH);
    private Point PointToClient(Point screen)
    {
        GetWindowRect(_hwnd, out var r);
        return new Point(screen.X - r.Left, screen.Y - r.Top);
    }
    private static Point MousePosition
    {
        get { Native.GetCursorPos(out var p); return new Point(p.X, p.Y); }
    }

    private void OnLeftDown(Point loc)
    {
        if (_handleVisible && HandleRect.Contains(loc))
        {
            _handleDragging = true;
            _handleDragStart = MousePosition;
            GetWindowRect(_hwnd, out var r);
            _handleWindowStart = new Point(r.Left, r.Top);
            BeginCapture();
            return;
        }
        var target = HitTest(loc);
        if (target is not null)
        {
            _dragTarget = target;
            _numberDragStart = MousePosition;
            _numberStartLocation = new Point(target.X, target.Y);
        }
        else
        {
            _windowDragging = true;
            _windowDragStart = MousePosition;
            GetWindowRect(_hwnd, out var r);
            _windowStartLocation = new Point(r.Left, r.Top);
        }
        BeginCapture();
    }

    private void BeginCapture()
    {
        if (_captured) return;
        _captured = true;
        SetCapture(_hwnd);
    }

    private void OnMouseMove(Point loc)
    {
        if (_handleDragging)
        {
            var p = MousePosition;
            SetWindowPos(_hwnd, IntPtr.Zero,
                _handleWindowStart.X + p.X - _handleDragStart.X,
                _handleWindowStart.Y + p.Y - _handleDragStart.Y,
                0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            Commit();
        }
        else if (_dragTarget is not null)
        {
            var s = _dragTarget.MeasureSize();
            var p = MousePosition;
            var dx = p.X - _numberDragStart.X;
            var dy = p.Y - _numberDragStart.Y;
            _dragTarget.X = Math.Clamp(_numberStartLocation.X + dx, 0, Math.Max(0, _bufferW - s.Width));
            _dragTarget.Y = Math.Clamp(_numberStartLocation.Y + dy, 0, Math.Max(0, _bufferH - s.Height));
            // 拖动过程中只重绘，位置在松手时统一写盘，避免每移动 1 像素就保存一次配置
            Render();
        }
        else if (_windowDragging)
        {
            var p = MousePosition;
            SetWindowPos(_hwnd, IntPtr.Zero,
                _windowStartLocation.X + p.X - _windowDragStart.X,
                _windowStartLocation.Y + p.Y - _windowDragStart.Y,
                0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            Commit();
        }
    }

    /// <summary>结束拖拽：释放鼠标捕获，并在松手后只触发一次位置变更事件。</summary>
    private void EndDrag()
    {
        var target = _dragTarget;
        var targetId = target is null ? null : IdOf(target);
        var movedWindow = _windowDragging || _handleDragging;
        var active = movedWindow || target is not null;

        _handleDragging = false;
        _dragTarget = null;
        _windowDragging = false;

        if (_captured)
        {
            _captured = false;
            ReleaseCapture();
        }
        if (!active) return;

        Render();
        if (target is not null && targetId is not null)
            NumberPositionChanged?.Invoke(targetId, target.X, target.Y);
        if (movedWindow)
        {
            GetWindowRect(_hwnd, out var r);
            WindowPositionChanged?.Invoke(r.Left, r.Top);
        }
    }

    private void OnWheel(int delta, Point loc)
    {
        var target = HitTest(loc);
        if (target is null) return;
        target.NumberFontSize += delta > 0 ? 6 : -6;
        var id = IdOf(target);
        Render();
        if (id is not null) NumberFontSizeChanged?.Invoke(id, target.NumberFontSize);
    }
    #endregion

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopHoverTimer();
        Instances.Remove(_hwnd);
        DestroyWindow(_hwnd);
        _backBuffer?.Dispose();
        _backBuffer = null;
        SelectObject(_memDC, _oldBitmap);
        DeleteObject(_hBitmap);
        foreach (var label in _labels.Values)
            label.Dispose();
        _labels.Clear();
        DeleteDC(_memDC);
        ReleaseDC(IntPtr.Zero, _screenDC);
    }
}
