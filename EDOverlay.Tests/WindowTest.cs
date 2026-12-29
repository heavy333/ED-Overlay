using EDOverlay.Core;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace EDOverlay.Tests;

internal static partial class Program
{
    private static void SaveImage(Visual element, int w, int h, string path, double dpi = 96)
    {
        var target = new RenderTargetBitmap((int)Math.Ceiling(w * dpi / 96), (int)Math.Ceiling(h * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        target.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var s = File.Create(path);
        encoder.Save(s);
    }

    private static async Task ClickButton(Button control)
    {
        var peer = new ButtonAutomationPeer(control);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
        await control.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static void PressKey(Window window, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        window.RaiseEvent(e);
        Check(e.Handled, $"Shortcut {key} was not handled.");
    }

    private static async Task CheckGuide(MenuWindow menu, string path)
    {
        var before = menu.Current;
        var target = new Point(349, 20);
        Check(menu.ActualWidth == 430 && menu.ActualHeight == 187 &&
              menu.InputHitTest(target) is DependencyObject hit &&
              (hit == menu.Help || menu.Help.IsAncestorOf(hit)) && WindowChrome.GetIsHitTestVisibleInChrome(menu.Help),
              "Guide button hit area in the caption");
        var help = new ButtonAutomationPeer(menu.Help);
        Check(help.GetName() == "How to use ED Overlay" && help.GetAcceleratorKey() == "F1",
              "Guide button name and shortcut");

        await ClickButton(menu.Help);
        var guide = menu.OwnedWindows.OfType<GuideWindow>().Single();
        Check(guide.IsVisible && !guide.ShowInTaskbar && menu.IsEnabled && guide.ActualHeight > 200,
              "Guide should be owned by the menu and have no extra taskbar button");
        var sample = Stock.Parse(guide.StockExample.Text, "", Dock.Carriers, DateTimeOffset.UtcNow);
        Check(sample.IsFor("LHS 20") && sample.Rows is [{ Commodity: "TRITIUM", Callsign: "ABC-123", Tonnes: 500 }],
              "Example displayed in the guide must be valid clipboard input");
        Console.WriteLine($"Guide {guide.ActualWidth} x {guide.ActualHeight}, scrollable height {guide.GuideBody.ScrollableHeight}");
        SaveImage(guide, (int)Math.Ceiling(guide.ActualWidth), (int)Math.Ceiling(guide.ActualHeight), Path.Combine(path, "guide.png"));
        SaveImage(guide, (int)Math.Ceiling(guide.ActualWidth), (int)Math.Ceiling(guide.ActualHeight), Path.Combine(path, "guide-150.png"), 144);
        await ClickButton(menu.Help);
        Check(menu.OwnedWindows.OfType<GuideWindow>().Single() == guide, "Guide opened twice");

        guide.MaxWidth = 430;
        guide.MaxHeight = 350;
        await Task.Delay(150);
        guide.GuideBody.ScrollToEnd();
        await Task.Delay(100);
        var bottom = guide.Done.TranslatePoint(new Point(0, guide.Done.ActualHeight), guide).Y;
        Check(guide.ActualHeight <= 350 && guide.GuideBody.VerticalOffset > 0 &&
              guide.GuideBody.VerticalOffset >= guide.GuideBody.ScrollableHeight - 1 && bottom <= guide.ActualHeight,
              "Guide text should scroll on short displays with close control visible");
        SaveImage(guide, (int)Math.Ceiling(guide.ActualWidth), (int)Math.Ceiling(guide.ActualHeight), Path.Combine(path, "guide-small.png"));
        await ClickButton(guide.Done);
        Check(!guide.IsVisible && menu.IsVisible, "Close Guide must leave the app running");

        PressKey(menu, Key.F1);
        guide = menu.OwnedWindows.OfType<GuideWindow>().Single();
        PressKey(guide, Key.Escape);
        Check(!guide.IsVisible && menu.IsVisible, "Escape should return to menu");
        await ClickButton(menu.Help);
        await ClickButton(menu.OwnedWindows.OfType<GuideWindow>().Single().CloseGuide);
        Check(menu.OwnedWindows.Count == 0 && menu.Current == before, "Guide changed preferences or did not close");
    }

    private static int WindowTest(string path, string? stockImage)
    {
        Directory.CreateDirectory(path);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Console.Error.WriteLine(e.Exception); Environment.Exit(1); };
        var store = new PreferenceStore(Path.Combine(path, "settings"));
        if (!store.Save(Preferences.Default)) throw new InvalidOperationException("Failed to prepare temporary preferences.");
        int reads = 0;
        var source = new DataObject();
        var window = new MenuWindow(store, () => Dock, () => { reads++; return source; }) { ShowActivated = false, ShowInTaskbar = false };
        var overlay = new OverlayWindow();
        app.Startup += async (_, _) =>
        {
            window.Show();
            await Task.Delay(320);
            Console.WriteLine($"Size {window.ActualWidth} x {window.ActualHeight}, overlay passive {overlay.IsPassive}, import {window.Import.Content}");
            if (!overlay.IsPassive || !window.Current.CarrierFinder || !window.Current.StationMissions) throw new Exception("Wrong defaults or overlay style");
            SaveImage(window, 430, 187, Path.Combine(path, "menu.png"));
            SaveImage(window, 430, 187, Path.Combine(path, "menu-150.png"), 144);
            await CheckGuide(window, path);
            var ui = new ToggleButtonAutomationPeer(window.Missions);
            ((IToggleProvider)ui.GetPattern(PatternInterface.Toggle)!).Toggle();
            await Task.Delay(100);
            if (!window.Current.CarrierFinder || window.Current.StationMissions || store.Load().StationMissions)
                throw new Exception("Toggle failed to persist");
            Check(reads == 0, "Clipboard access without user action");
            async Task Invoke()
            {
                var button = new ButtonAutomationPeer(window.Import);
                var before = reads;
                ((IInvokeProvider)button.GetPattern(PatternInterface.Invoke)!).Invoke();
                var sw = Stopwatch.StartNew();
                do { await Task.Delay(50); }
                while ((reads == before || !window.Import.IsEnabled) && sw.ElapsedMilliseconds < 20000);
                Check(window.Import.IsEnabled && reads == before + 1, "One-shot import");
            }
            source.SetText("System: LHS 20\nTritium x 500 t - Wayfarer (ABC-123)");
            await Invoke();
            Check(store.Load().Stock.Rows is [{ Commodity: "TRITIUM" }] &&
                  window.Import.Content.ToString() == "LOADED 1 CARRIER", "Personal list via actual import button");
            Check(window.Import.ToolTip is string tip && tip.Contains("LHS 20") && tip.Contains("1 listing ") &&
                  tip.All(char.IsAscii), "System and time in the stock tooltip");
            source.SetText("System: LHS 20\nIndite x 1,200 t - Wayfarer (ABC-123)\nGold x 800 t - Horizon (XYZ-789)\nTritium x 500 t - Wayfarer (ABC-123)");
            await Invoke();
            Check(window.Current.Stock.Rows.Length == 3 && window.Import.Content.ToString() == "LOADED 2 CARRIERS" &&
                  Stock.Label("Wayfarer ABC-123", window.Current.Stock, Dock with { System = "LHS 20" }, DateTimeOffset.UtcNow) == "INDITE / TRITIUM",
                  "Count each carrier once in the README example");
            source.SetText(StockText);
            await Invoke();
            Check(store.Load().Stock.Rows.Length == 4 && window.Import.Content.ToString() == "LOADED 4 CARRIERS",
                "Text import into the actual menu");
            if (stockImage != null)
            {
                source = new DataObject();
                source.SetImage(Bitmap(stockImage));
                await Invoke();
                Check(store.Load().Stock.Rows.Length == 11 && window.Import.Content.ToString() == "LOADED 11 CARRIERS",
                    "Image import into the actual menu");
            }
            await Task.Delay(80);
            SaveImage(window, 430, 187, Path.Combine(path, "menu-mixed.png"));
            var good = window.Current;
            source = new DataObject();
            source.SetText("This message contains no stock listings");
            await Invoke();
            Check(good == window.Current && store.Load().Stock.Rows.SequenceEqual(good.Stock.Rows),
                "Invalid import lost previous stock");
            var other = new ToggleButtonAutomationPeer(window.Carrier);
            ((IToggleProvider)other.GetPattern(PatternInterface.Toggle)!).Toggle();
            await Task.Delay(2500);
            Check(!window.Current.CarrierFinder && !window.Current.StationMissions &&
                  !store.Load().CarrierFinder && window.Import.Content.ToString() == "IMPORT CARRIER STOCK",
                  "Both disabled or feedback reset");
            await ClickButton(window.Help);
            var guide = window.OwnedWindows.OfType<GuideWindow>().Single();
            window.Close();
            Check(!guide.IsVisible, "Guide left open after owner exited");
            Console.WriteLine($"Passed {checks} menu checks, including guide, import, saving and failure recovery.");
            overlay.Close();
            app.Shutdown(0);
        };
        return app.Run();
    }
}
