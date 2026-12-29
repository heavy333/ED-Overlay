using EDOverlay.Core;
using EDOverlay.Vision;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Threading;

namespace EDOverlay;

internal partial class MenuWindow : Window
{
    private readonly PreferenceStore store;
    private readonly Func<GameState> game;
    private readonly Func<IDataObject?> readClipboard;
    private readonly DispatcherTimer feedback = new() { Interval = TimeSpan.FromSeconds(2.4) };
    private bool closed;
    internal Preferences Current { get; private set; }
    internal event Action<Preferences>? Changed;

    internal MenuWindow(PreferenceStore store, Func<GameState> getGame, Func<IDataObject?>? read = null)
    {
        this.store = store; game = getGame;
        readClipboard = read ?? Clipboard.GetDataObject;
        Current = store.Load();
        InitializeComponent();
        Carrier.IsChecked = Current.CarrierFinder;
        Missions.IsChecked = Current.StationMissions;
        Carrier.Checked += SettingChanged;
        Carrier.Unchecked += SettingChanged;
        Missions.Checked += SettingChanged;
        Missions.Unchecked += SettingChanged;
        var importLabel = Import.Content;
        feedback.Tick += (_, _) => { feedback.Stop(); Import.Content = importLabel; };
        Carrier.ToolTip = "See what each carrier on your list sells as you scroll through Navigation.";
        Missions.ToolTip = "See which missions belong to the station where you're docked.";
        Carrier.ToolTipOpening += (_, _) =>
        {
            var state = game();
            Carrier.ToolTip = Current.Stock.Rows.Length == 0
                ? "Copy a stock list or screenshot, then click Import Carrier Stock."
                : Current.Stock.Stale(DateTimeOffset.UtcNow)
                    ? "This list has expired. Import a fresh copy to see carriers again."
                    : state.InSession && !Current.Stock.IsFor(state.System)
                        ? $"Your list is for {Current.Stock.System}. You're in {state.System}."
                        : "Scroll through Navigation. Look for red outlines and cargo names on the right.";
        };
        Missions.ToolTipOpening += (_, _) =>
        {
            var state = game();
            Missions.ToolTip = !state.InSession ? "Enter the game so ED Overlay can read your mission journal."
                : !state.Docked ? "Dock, then open Missions under Transactions."
                : state.UnknownMining || state.UnknownMassacre
                    ? "Some missions are missing from your journal. Those rows may stay blank."
                    : $"Open Missions under Transactions. Red outlines mark missions for {state.Station}.";
        };
        UpdateImportTip();
        Closed += (_, _) => { closed = true; feedback.Stop(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                if (!e.IsRepeat) OpenGuide();
            }
            else if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && Import.IsEnabled)
            {
                e.Handled = true;
                ImportClick(this, new RoutedEventArgs());
            }
        };
        SourceInitialized += (_, _) => Desktop.UseSquareCorners(this);
    }

    private void HelpClick(object sender, RoutedEventArgs e) => OpenGuide();

    private void OpenGuide()
    {
        if (closed) return;
        if (OwnedWindows.OfType<GuideWindow>().FirstOrDefault() is { } guide)
        {
            if (IsActive) guide.Activate();
            return;
        }
        new GuideWindow(this) { ShowActivated = IsActive }.Show();
    }

    private void UpdateImportTip()
    {
        string tip = "Copy a stock list or screenshot, then click here or press Ctrl+V. F1 shows an example.";
        if (Current.Stock.Rows.Length > 0)
        {
            string time = Current.Stock.Imported.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            int count = Current.Stock.Rows.Count(x => x.Tonnes > 0);
            tip += $"\n{Current.Stock.System} ({count} listing{(count == 1 ? "" : "s")} with stock)" +
                $"\nImported {time} local time. Lists expire after 24 hours.";
        }
        Import.ToolTip = tip;
    }
    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private bool Apply(Preferences p)
    {
        Current = p;
        Changed?.Invoke(p);
        return store.Save(p);
    }

    private void SettingChanged(object sender, RoutedEventArgs e)
    {
        if (!Apply(Current with { CarrierFinder = Carrier.IsChecked == true, StationMissions = Missions.IsChecked == true }))
            Notice("SETTINGS NOT SAVED");
    }

    internal void Notice(string text)
    {
        if (closed || !Import.IsEnabled) return;
        feedback.Stop();
        Import.Content = text;
        UIElementAutomationPeer.FromElement(Import)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        feedback.Start();
    }

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        if (closed || !Import.IsEnabled) return;
        Import.IsEnabled = false;
        feedback.Stop();
        Import.Content = "READING CLIPBOARD";
        string result;
        try
        {
            // Access occurs only in this button/keyboard handler on the UI's STA thread.
            // No clipboard monitoring, capture or changes to clipboard content.
            var source = readClipboard();
            var text = source?.GetData(DataFormats.UnicodeText) as string;
            var state = game();
            var now = DateTimeOffset.UtcNow;
            var board = string.IsNullOrWhiteSpace(text) ? StockBoard.Empty : Stock.Parse(text, state.InSession ? state.System : "", state.Carriers, now);
            if (board.Rows.Length == 0 && source?.GetDataPresent(DataFormats.Bitmap) == true)
            {
                var image = source.GetData(DataFormats.Bitmap) as System.Windows.Media.Imaging.BitmapSource;
                if (image != null)
                {
                    var pixels = Pixels.FromBitmap(image);
                    Import.Content = "READING STOCK";
                    board = await Task.Run(() =>
                    {
                        using var engine = new Ocr();
                        return BoardReader.Read(pixels, state, engine, now);
                    });
                }
            }
            if (closed) return;
            if (board.Rows.Length == 0)
            {
                result = (!state.InSession || state.System.Length == 0) && !string.IsNullOrEmpty(text) ?
                    "ADD THE SYSTEM NAME" : "COPY A LIST OR SCREENSHOT";
            }
            else
            {
                bool saved = Apply(Current with { Stock = board });
                UpdateImportTip();
                int count = board.Rows.Where(x => x.Tonnes > 0).Select(x => x.Callsign).Distinct().Count();
                result = !saved ? "LOADED BUT COULD NOT SAVE" :
                    count == 0 ? "NO STOCK ON THIS LIST" : $"LOADED {count} CARRIER{(count == 1 ? "" : "S")}";
            }
        }
        catch (COMException) { result = "CLIPBOARD BUSY. TRY AGAIN"; }
        catch (DllNotFoundException) { result = "OCR UNAVAILABLE. PASTE TEXT"; }
        catch (InvalidDataException) { result = "CROP THE IMAGE TO THE LIST"; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { result = "IMPORT FAILED. TRY AGAIN"; }
        finally { if (!closed) Import.IsEnabled = true; }
        Notice(result);
    }
}
