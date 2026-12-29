using EDOverlay.Core;
using EDOverlay.Vision;
using System.Windows;
using System.Windows.Interop;
using Windows.Graphics.Capture;

namespace EDOverlay;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--self-check"]) return SelfCheck();
        Desktop.Start(args is ["--minimized"]);
        return 0;
    }

    // Exercise the actual published bundle. No screen read, clipboard access, persistent
    // writes or foreground window is needed. Exit codes are listed in README.md.
    private static int SelfCheck()
    {
        try
        {
            using var ocr = new Ocr();
            if (Ocr.Version.Length == 0 || ocr.Read(new Gray(300, 90), 11).Length != 0) return 11;
        }
        catch (Exception) { return 11; }
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var isolated = new PreferenceStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            var window = new MenuWindow(isolated, () => GameState.Empty, () => null);
            _ = new WindowInteropHelper(window).EnsureHandle();
            var guide = new GuideWindow(window) { ShowActivated = false };
            _ = new WindowInteropHelper(guide).EnsureHandle();
            var overlay = new OverlayWindow();
            bool valid = overlay.IsPassive && window.Current == Preferences.Default && guide.GuideBody.Content != null;
            guide.Close();
            window.Close();
            overlay.Close();
            app.Shutdown();
            if (!valid) return 12;
        }
        catch (Exception) { return 12; }
        try { return GraphicsCaptureSession.IsSupported() ? 0 : 13; }
        catch (Exception) { return 13; }
    }
}
