using EDOverlay.Capture;
using EDOverlay.Vision;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EDOverlay.Tests;

internal static partial class Program
{
    // Live, local capture smoke test of our own non-activating window. No game required.
    private static int CaptureTest()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var w = new Window
        {
            Width = 272,
            Height = 118,
            WindowStyle = WindowStyle.None,
            ShowActivated = false,
            ShowInTaskbar = false,
            Background = new SolidColorBrush(Color.FromRgb(14, 101, 236)),
            Title = "ED Overlay capture check",
            ResizeMode = ResizeMode.NoResize
        };
        app.Startup += async (_, _) =>
        {
            try
            {
                w.Show();
                await Task.Delay(150);
                using var camera = new WindowSource(new WindowInteropHelper(w).Handle);
                var deadline = DateTime.UtcNow.AddSeconds(6);
                int passes = 0, width = 0, frames = 0;
                string lastFrame = "none";
                while (DateTime.UtcNow < deadline && passes < 2)
                {
                    await Task.Delay(50);
                    var frame = await camera.ReadAsync();
                    if (frame == null) continue;
                    frames++;
                    int i = (frame.Height / 2 * frame.Width + frame.Width / 2) * 4;
                    var (b, g, r) = (frame.Bytes[i], frame.Bytes[i + 1], frame.Bytes[i + 2]);
                    lastFrame = $"{frame.Width}x{frame.Height} RGB({r}, {g}, {b})";
                    if (passes == 0 && b > 180 && g > 60 && r < 50)
                    {
                        Console.WriteLine($"Captured blue {frame.Width}x{frame.Height}"); width = frame.Width;
                        passes++;
                        w.Width += 80; w.Background = new SolidColorBrush(Color.FromRgb(240, 110, 15));
                    }
                    else if (passes == 1 && frame.Width > width && r > 185 && b < 55)
                    {
                        Console.WriteLine($"Captured orange {frame.Width}x{frame.Height} after resize");
                        passes++;
                    }
                }
                if (passes != 2)
                    throw new Exception($"Capture failed after {passes} checks. Received {frames} frames. Last frame {lastFrame}. Check that the display is on.");
                var testTarget = camera.Window;
                var drawing = new OverlayWindow(() => testTarget);
                var bounds = GameWindow.Bounds(testTarget);
                var shape = new Shape(new(22, 38), new(175, 32), new(175, 54), new(23, 60));
                drawing.Present(testTarget, bounds, bounds.Width, bounds.Height, [new(shape, "INDITE")]);
                await Task.Delay(150);
                Check(drawing.Presenting && drawing.IsPassive, "Marking window did not stay visible and passive");
                var dpi = VisualTreeHelper.GetDpi(drawing);
                Check(Math.Abs(drawing.ActualWidth * dpi.DpiScaleX - bounds.Width) < 2, "Overlay pixel width");
                var shot = new RenderTargetBitmap(bounds.Width, bounds.Height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                shot.Render(drawing);
                var view = Pixels.FromBitmap(shot);
                int outline = 0, label = 0;
                for (int y = 0; y < view.Height; y++)
                    for (int x = 0; x < view.Width; x++)
                    {
                        int at = (y * view.Width + x) * 4;
                        if (view.Bytes[at + 2] < 160 || view.Bytes[at + 1] > 140) continue;
                        if (x < 176) outline++;
                        if (x > 195) label++;
                    }
                Check(outline > 200 && label > 30, "No visible red outline or connected label");
                Check(view.Bytes[(45 * view.Width + 80) * 4 + 3] == 0, "Selection is obscured by overlay");
                int visibilityChanges = 0;
                drawing.IsVisibleChanged += (_, _) => visibilityChanges++;
                for (int n = 0; n < 6; n++)
                {
                    var moved = new Shape(new(22, 38 + n), new(175, 32 + n), new(175, 54 + n), new(23, 60 + n));
                    drawing.Present(testTarget, bounds, bounds.Width, bounds.Height, [new(moved, "INDITE")]);
                    await Task.Delay(32);
                }
                Check(drawing.Presenting && drawing.IsPassive && visibilityChanges == 0,
                    "Updating red outlines must reuse the visible window without an intervening hide");
                testTarget = 0;
                await Task.Delay(150);
                Check(!drawing.Presenting && !drawing.IsVisible, "Focus loss failed to clear the overlay");
                drawing.Close();
                Console.WriteLine($"Passed {checks} live drawing checks.");
                app.Shutdown(0);
            }
            catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(1); }
        };
        return app.Run();
    }
}
