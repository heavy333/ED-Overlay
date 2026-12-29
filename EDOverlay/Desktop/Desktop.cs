using EDOverlay.Capture;
using EDOverlay.Core;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace EDOverlay;

internal static class Desktop
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int bytes);

    internal static void UseSquareCorners(Window window)
    {
        // Prefer a square frame on Windows 11. Earlier builds ignore this attribute.
        int preference = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 33, ref preference, sizeof(int));
    }

    internal static void Start(bool minimized)
    {
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\EDOverlay.Show.1", out bool primary);
        if (!primary) { if (!minimized) show.Set(); return; }
        using var stop = new CancellationTokenSource();
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        string storage = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EDOverlay");
        MonitorLoop? service = null;
        var menu = new MenuWindow(new PreferenceStore(storage), () => service?.Game ?? GameState.Empty);
        if (minimized)
        {
            menu.ShowActivated = false;
            menu.WindowState = WindowState.Minimized;
        }
        app.MainWindow = menu;
        var overlay = new OverlayWindow();
        service = new MonitorLoop(menu, overlay, JournalTail.DefaultFolder());
        var activate = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        activate.Tick += (_, _) =>
        {
            if (!show.WaitOne(0)) return;
            menu.WindowState = WindowState.Normal;
            menu.Activate();
        };
        activate.Start();
        var running = Task.Run(() => service.Run(stop.Token));
        menu.Closing += (_, _) =>
        {
            stop.Cancel();
            activate.Stop();
            overlay.Clear();
        };
        app.Run(menu);
        stop.Cancel();
        try { running.WaitAsync(TimeSpan.FromSeconds(4)).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        catch (TimeoutException) { }
    }
}
