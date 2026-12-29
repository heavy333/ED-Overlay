using EDOverlay.Capture;
using EDOverlay.Vision;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace EDOverlay;

// The window owns only vector marks. WGC captures Elite's HWND, never this surface.
internal sealed class OverlayWindow : Window
{
    internal const int RequiredStyles = 0x08000000 | 0x80 | 0x20; // NOACTIVATE | TOOLWINDOW | TRANSPARENT
    private readonly DispatcherTimer guard;
    private readonly Func<nint> foreground;
    private readonly nint handle;
    private nint target;
    private PixelBounds bounds;
    private Mark[] marks = [];
    private double sx = 1, sy = 1;
    private long heartbeat;
    private volatile bool presenting;
    internal bool Presenting => presenting;

    internal OverlayWindow(Func<nint>? foregroundWindow = null)
    {
        foreground = foregroundWindow ?? GameWindow.GetForegroundWindow;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Focusable = false;
        IsHitTestVisible = false;
        ShowActivated = false;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Width = 1; Height = 1;
        handle = new WindowInteropHelper(this).EnsureHandle();
        nint flags = GetWindowLongPtrW(handle, -20);
        SetWindowLongPtrW(handle, -20, flags | RequiredStyles);
        if (!IsPassive) throw new InvalidOperationException("Click-through window style could not be applied.");
        guard = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(33) };
        guard.Tick += (_, _) =>
        {
            if (foreground() != target || !bounds.Equals(GameWindow.Bounds(target)) ||
                Environment.TickCount64 - Interlocked.Read(ref heartbeat) > 600)
                Clear();
        };
        Closed += (_, _) => guard.Stop();
    }

    internal bool IsPassive => (GetWindowLongPtrW(handle, -20) & RequiredStyles) == RequiredStyles;
    internal void Pulse() => Interlocked.Exchange(ref heartbeat, Environment.TickCount64);
    internal void Clear()
    {
        presenting = false;
        guard.Stop();
        target = 0;
        marks = [];
        if (IsVisible) Hide();
    }

    internal void Present(nint hwnd, PixelBounds rect, int width, int height, Mark[] draw)
    {
        if (draw.Length == 0 || width == 0 || height == 0 || hwnd == 0 || foreground() != hwnd ||
            !GameWindow.Bounds(hwnd).Equals(rect) || Math.Abs(rect.Width - width) > 16 || Math.Abs(rect.Height - height) > 16)
        { Clear(); return; }
        // Keep the same transparent surface throughout a scroll. Repositioning a
        // topmost window on every change can disturb z order and composition.
        bool position = !IsVisible || hwnd != target || !rect.Equals(bounds);
        target = hwnd;
        bounds = rect;
        marks = draw;
        if (!IsVisible) Show();
        if (!IsPassive || (position && !SetWindowPos(handle, new nint(-1), rect.Left, rect.Top, rect.Width, rect.Height, 0x0010 | 0x0040)))
        { Clear(); return; }
        sx = (double)rect.Width / width; sy = (double)rect.Height / height;
        presenting = true;
        Pulse();
        guard.Start();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (marks.Length == 0) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        dc.PushTransform(new ScaleTransform(sx / dpi.DpiScaleX, sy / dpi.DpiScaleY));
        Artwork.Draw(dc, marks);
        dc.Pop();
    }

    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint h, int index, nint value);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint h, nint order, int x, int y, int w, int height, uint flags);
}

internal static class Artwork
{
    private static readonly Brush Red = Frozen(Color.FromRgb(255, 54, 49));
    private static readonly Brush Text = Frozen(Color.FromRgb(255, 92, 76));
    private static readonly Brush Black = Frozen(Color.FromArgb(211, 8, 2, 2));
    private static readonly Typeface Font = new(new FontFamily("Bahnschrift, Segoe UI"),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static SolidColorBrush Frozen(Color color)
    {
        var b = new SolidColorBrush(color); b.Freeze(); return b;
    }

    internal static void Draw(DrawingContext dc, IEnumerable<Mark> rows)
    {
        foreach (var mark in rows)
        {
            var b = mark.Box;
            double scale = Math.Clamp(b.Width / 730, .68, 3.8);
            var fine = new Pen(Red, Math.Max(1.35, 1.8 * scale));
            var halo = new Pen(Black, Math.Max(2.4, 3.3 * scale));
            var shape = new StreamGeometry();
            using (var ctx = shape.Open())
            {
                ctx.BeginFigure(new(b.TL.X, b.TL.Y), false, true);
                ctx.LineTo(new(b.TR.X, b.TR.Y), true, false);
                ctx.LineTo(new(b.BR.X, b.BR.Y), true, false);
                ctx.LineTo(new(b.BL.X, b.BL.Y), true, false);
            }
            shape.Freeze();
            dc.DrawGeometry(null, halo, shape);
            dc.DrawGeometry(null, fine, shape);
            if (string.IsNullOrEmpty(mark.Commodity)) continue;
            var anchor = b.Point(1, .5);
            // Leave Elite's distance and scrollbar intact. Keep the leader and label on one row.
            Point start = new(anchor.X + 11 * scale, anchor.Y), end = new(anchor.X + 24 * scale, anchor.Y);
            dc.DrawLine(halo, start, end);
            dc.DrawLine(fine, start, end);
            var text = new FormattedText(mark.Commodity, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Font, Math.Max(12, 15 * scale), Text, 1);
            double pad = 4 * scale;
            var pos = new Point(end.X + pad, Math.Round(end.Y - text.Height * .5));
            dc.DrawRectangle(Black, null, new(end.X, pos.Y - scale, text.Width + 2 * pad, text.Height + 2 * scale));
            dc.DrawText(text, pos);
        }
    }
}
