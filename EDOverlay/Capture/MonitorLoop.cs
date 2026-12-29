using EDOverlay.Core;
using EDOverlay.Vision;

namespace EDOverlay.Capture;

internal sealed class MonitorLoop
{
    private readonly OverlayWindow overlay;
    private readonly MenuWindow menu;
    private readonly string folder;
    private readonly JournalTail tail;
    private volatile Preferences settings;
    private volatile GameState game = GameState.Empty;
    private Mark[] shown = [];
    private string? lastError;
    public GameState Game => game;

    internal MonitorLoop(MenuWindow controls, OverlayWindow drawing, string journalFolder)
    {
        menu = controls; overlay = drawing; folder = journalFolder;
        tail = new JournalTail(folder);
        settings = menu.Current;
        controls.Changed += p => { settings = p; drawing.Clear(); };
    }

    private void Hide()
    {
        if (shown.Length == 0) return;
        shown = [];
        if (!overlay.Dispatcher.HasShutdownStarted) overlay.Dispatcher.InvokeAsync(overlay.Clear);
    }

    private void Warn(string message)
    {
        if (lastError == message || menu.Dispatcher.HasShutdownStarted) return;
        lastError = message;
        menu.Dispatcher.InvokeAsync(() => menu.Notice(message));
    }

    internal async Task Run(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await Monitor(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Hide();
                Warn(e switch
                {
                    DllNotFoundException or EntryPointNotFoundException or BadImageFormatException => "OCR LIBRARY MISSING",
                    IOException or UnauthorizedAccessException => "CHECK JOURNAL ACCESS",
                    _ => "RETRYING GAME CAPTURE"
                });
                await Task.Delay(2500, stop);
            }
        }
        Hide();
    }

    private async Task Monitor(CancellationToken stop)
    {
        long nextPoll = 0, nextFocus = 0;
        nint target = 0;
        WindowSource? camera = null;
        Pixels? frame = null;
        var bounds = default(PixelBounds);
        await using var tracker = new Tracking();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                long tick = Environment.TickCount64;
                if (tick >= nextPoll)
                {
                    if (tail.Poll(stop)) game = tail.Game;
                    nextPoll = tick + 750;
                }
                var cfg = settings;
                bool carrier = cfg.CarrierFinder && cfg.Stock.IsFor(game.System) &&
                    cfg.Stock.Rows.Length > 0 && !cfg.Stock.Stale(DateTimeOffset.UtcNow);
                bool station = cfg.StationMissions && game.Docked && game.Missions.Length > 0;
                bool use = game.InSession && (carrier || station);
                if (use && (tick >= nextFocus || GameWindow.GetForegroundWindow() != target))
                {
                    target = GameWindow.ForegroundGame();
                    nextFocus = tick + 1000;
                }
                if (!use) target = 0;
                var status = target != 0 ? PanelStatus.Read(folder) : default;
                bool active = status.Open && (carrier || (station && status.Docked));
                if (camera != null && (!active || target != camera.Window || camera.Closed))
                {
                    Hide(); tracker.Reset();
                    camera.Dispose(); camera = null; frame = null;
                }
                if (!active)
                {
                    await Task.Delay(!use || target == 0 ? 310 : 100, stop);
                    continue;
                }

                camera ??= new WindowSource(target);
                var rect = GameWindow.Bounds(target);
                if (!rect.Equals(bounds))
                {
                    Hide(); tracker.Reset(); frame = null; bounds = rect;
                }
                var fresh = await camera.ReadAsync();
                if (fresh != null) frame = fresh;
                if (frame == null || GameWindow.GetForegroundWindow() != target ||
                   Math.Abs(bounds.Width - frame.Width) > 16 || Math.Abs(bounds.Height - frame.Height) > 16)
                {
                    Hide(); tracker.Reset(); frame = null;
                }
                else
                {
                    tracker.Step(frame, game, cfg, status.Docked, fresh != null);
                    var marks = tracker.Marks;
                    if (marks.Length == 0 || !ReferenceEquals(cfg, settings)) Hide();
                    else
                    {
                        overlay.Pulse();
                        if (!ReferenceEquals(marks, shown) || !overlay.Presenting)
                        {
                            shown = marks;
                            var h = target; var b = bounds; int w = frame.Width, height = frame.Height;
                            if (!overlay.Dispatcher.HasShutdownStarted)
                                await overlay.Dispatcher.InvokeAsync(() =>
                                {
                                    if (ReferenceEquals(cfg, settings) && !stop.IsCancellationRequested)
                                        overlay.Present(h, b, w, height, marks);
                                });
                        }
                    }
                    lastError = null;
                }
                await Task.Delay((int)Math.Clamp(48 - (Environment.TickCount64 - tick), 10, 48), stop);
            }
        }
        finally { Hide(); camera?.Dispose(); }
    }
}
