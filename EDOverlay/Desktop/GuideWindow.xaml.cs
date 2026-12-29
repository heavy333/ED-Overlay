using EDOverlay.Capture;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace EDOverlay;

internal partial class GuideWindow : Window
{
    internal GuideWindow(MenuWindow owner)
    {
        InitializeComponent();
        Owner = owner;
        FitToMonitor(owner, VisualTreeHelper.GetDpi(owner));
        SourceInitialized += (_, _) => Desktop.UseSquareCorners(this);
        DpiChanged += (_, e) => FitToMonitor(this, e.NewDpi);
        Loaded += (_, _) => FocusManager.SetFocusedElement(this, GuideBody);
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private void GuideKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    // CenterOwner positions the guide. Limit its size to the same monitor's usable
    // area so that the instructions can scroll without hiding the close controls.
    private void FitToMonitor(Window window, DpiScale dpi)
    {
        const int nearest = 2;
        var monitor = MonitorFromWindow(new WindowInteropHelper(window).Handle, nearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (GetMonitorInfo(monitor, ref info))
        {
            MaxWidth = Math.Floor(info.Work.Width / dpi.DpiScaleX);
            MaxHeight = Math.Floor(info.Work.Height / dpi.DpiScaleY);
        }
        else
        {
            MaxWidth = SystemParameters.WorkArea.Width;
            MaxHeight = SystemParameters.WorkArea.Height;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size;
        internal PixelBounds Monitor, Work;
        internal uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, int flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
