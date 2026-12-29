using EDOverlay.Core;

namespace EDOverlay.Vision;

// One capture owner, one reusable OCR engine, at most one outstanding read.
// No queued frames. A generation change invalidates late work even if selection wraps around.
internal sealed class Tracking : IAsyncDisposable
{
    private sealed record Work(Analysis? List, Decision Detail = Decision.NoEvidence);
    private sealed record PendingDetail(PanelStamp Original, Mission[] Candidates, long Until, bool Opened = false, bool Here = false);

    private Ocr? engine;
    private byte[]? copy;
    private CancellationTokenSource? readToken;
    private Task<Work>? read;
    private Mark[]? partialCarriers;
    private long generation, readingGeneration, stableSince;
    private GameState? state;
    private Preferences? preferences;
    private PanelStamp? stamp;
    private NavigationPage? navigation, readingPage;
    private PendingDetail? ticket;
    private Band? close;
    private bool finished, strict;
    internal Mark[] Marks { get; private set; } = [];
    internal bool Busy => read != null;

    internal void Reset()
    {
        if (stamp != null || navigation != null || close != null || Marks.Length > 0) Invalidate();
        ticket = null;
        state = null;
        // Release the prior game image when the panel closes, the window loses
        // focus or context changes. An outstanding read owns its own reference.
        copy = null;
    }

    private void Invalidate()
    {
        stamp = null;
        navigation = readingPage = null;
        close = null;
        generation++;
        readToken?.Cancel();
        stableSince = Environment.TickCount64;
        Marks = [];
        finished = false;
        strict = false;
    }

    internal void Step(Pixels pixels, GameState game, Preferences settings, bool missionsAllowed, bool newFrame)
    {
        long now = Environment.TickCount64;
        bool context = !ReferenceEquals(state, game) || !ReferenceEquals(preferences, settings);
        if (context)
        {
            Reset();
            state = game;
            preferences = settings;
        }
        if (ticket is { } pending && now > pending.Until) ticket = null;
        if (newFrame || context)
        {
            var hud = PanelLocator.Locate(pixels, navigation?.Hud);
            if (hud != null)
            {
                if (hud.IsNavigation ? !settings.CarrierFinder || !settings.Stock.IsFor(game.System) ||
                        settings.Stock.Stale(DateTimeOffset.UtcNow) || settings.Stock.Rows.Length == 0
                    : !settings.StationMissions || !game.Docked || !missionsAllowed)
                { Reset(); return; }
                if (hud.IsNavigation)
                {
                    if (navigation == null || !PanelLocator.SameTab(hud.Tab, navigation.Hud.Tab)) Invalidate();
                    ticket = null;
                    navigation = new NavigationPage(pixels, hud, navigation);
                }
                else
                {
                    var candidate = new PanelStamp(pixels, hud);
                    if (stamp == null || !stamp.Similar(candidate, strict))
                    {
                        bool retain = ticket is { Opened: true, Here: true } t && t.Original.Similar(candidate, true);
                        Invalidate();
                        if (!retain) ticket = null;
                        stamp = candidate;
                        strict = retain;
                    }
                }
            }
            else
            {
                if (stamp != null || navigation != null) Invalidate();
                // Only inspect a user-opened detail after a verified ambiguous selection.
                if (ticket != null && game.Docked && missionsAllowed)
                {
                    var found = DetailReader.FindClose(pixels);
                    if (found is { } b && (!close.HasValue || Math.Abs(close.Value.X - b.X) > 4 || Math.Abs(close.Value.Y - b.Y) > 4))
                    {
                        Invalidate();
                        close = b;
                        ticket = ticket with { Opened = true, Here = false, Until = now + 60000 };
                    }
                    else if (found == null && close != null) Invalidate();
                }
            }
        }
        if (stamp != null && !missionsAllowed || navigation != null && settings.Stock.Stale(DateTimeOffset.UtcNow))
        { Reset(); return; }

        if (readingPage != null && readingGeneration == generation && Interlocked.Exchange(ref partialCarriers, null) is { } progress)
            readingPage.Accept(progress);
        if (read is { IsCompleted: true } job)
        {
            read = null;
            partialCarriers = null;
            readToken!.Dispose(); readToken = null;
            if (!job.IsCanceled)
            {
                var response = job.GetAwaiter().GetResult();
                if (generation == readingGeneration)
                {
                    finished = navigation == null;
                    if (readingPage != null)
                    {
                        if (response.List is { VerifiedTab: true } navResult) readingPage.Accept(navResult.Marks);
                        else
                        {
                            readingPage.RetryUnverified();
                            stableSince = now;
                        }
                    }
                    else if (response.List is { } result && stamp != null)
                    {
                        Marks = result.Marks;
                        if (result.Ambiguous.Length > 0)
                        {
                            if (strict && ticket is { Here: true } d &&
                               d.Candidates.Select(x => x.Id).SequenceEqual(result.Ambiguous.Select(x => x.Id)) &&
                               d.Original.Similar(stamp, true))
                            {
                                Marks = [.. Marks, new(stamp.Panel.Selected.Shape, null)];
                            }
                            ticket = new(stamp, result.Ambiguous, now + 30000);
                        }
                        else ticket = null;
                    }
                    else if (close != null && ticket != null)
                        ticket = ticket with { Here = response.Detail == Decision.Here };
                }
            }
            readingPage = null;
        }
        if (navigation != null) Marks = navigation.Current(Marks);
        if (finished || read != null || (navigation == null && stamp == null && close == null) ||
            now - stableSince < (close == null ? 40 : 135)) return;
        var requested = navigation?.StartRead();
        if (requested is { Count: 0 }) return;
        // Keep a private buffer while capture continues overwriting its own memory.
        if (copy == null || copy.Length != pixels.Bytes.Length) copy = GC.AllocateUninitializedArray<byte>(pixels.Bytes.Length);
        Buffer.BlockCopy(pixels.Bytes, 0, copy, 0, copy.Length);
        var frame = new Pixels(pixels.Width, pixels.Height, copy);
        readToken = new();
        var token = readToken.Token;
        readingPage = navigation;
        var list = navigation?.Hud ?? stamp?.Panel;
        var button = close;
        var detail = ticket;
        readingGeneration = generation;
        partialCarriers = null;
        read = Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            engine ??= new Ocr();
            if (list != null) return new Work(Recognition.Read(frame, list, game, settings.Stock, engine, DateTimeOffset.UtcNow, token,
                hits => Volatile.Write(ref partialCarriers, hits), requested));
            if (button == null || detail == null) return new Work(null);
            var text = DetailReader.Read(frame, button.Value, engine);
            return new Work(null, MissionMatching.Detail(text, detail.Candidates, game).Decision);
        }, token);
    }

    public async ValueTask DisposeAsync()
    {
        readToken?.Cancel();
        try { if (read != null) await read; }
        catch (OperationCanceledException) { }
        finally { readToken?.Dispose(); engine?.Dispose(); }
    }
}
