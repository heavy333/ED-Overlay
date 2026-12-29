using EDOverlay.Core;

namespace EDOverlay.Vision;

internal sealed record Mark(Shape Box, string? Commodity);
internal sealed record Analysis(Mark[] Marks, Mission[] Ambiguous, bool VerifiedTab)
{
    public static readonly Analysis None = new([], [], false);
}

internal static class Recognition
{
    internal static Analysis Read(Pixels frame, HudPanel hud, GameState game, StockBoard board, Ocr ocr,
                                  DateTimeOffset now, CancellationToken token = default,
                                  Action<Mark[]>? onCarriers = null, IReadOnlySet<int>? onlyRows = null)
    {
        token.ThrowIfCancellationRequested();
        string tab = TextKey.Compact(ocr.Read(Lines.Tab(frame, hud), 7, Ocr.Upper));
        var target = hud.IsNavigation ? "NAVIGATION" : "TRANSACTIONS";
        if (tab != target)
        {
            tab = TextKey.Compact(ocr.Read(Lines.Extract(frame, hud.Tab.Shape, .11, .89, .075, .925, 682, hud.Tab.Color, 1), 7, Ocr.Upper));
            if (tab != target) return Analysis.None;
        }
        List<Mark> marks = [];
        Mission[] ambiguous = [];
        // Read the selection first. Each row has its own projected crop and independent result.
        foreach (var (n, box) in hud.Visible().OrderBy(r => Math.Abs(r.Index)))
        {
            token.ThrowIfCancellationRequested();
            if (onlyRows != null && !onlyRows.Contains(n)) continue;
            if (box.TL.Y < 0 || box.TR.Y < 0 || box.BL.Y > frame.Height || box.BR.Y > frame.Height) continue;
            string text = ocr.Read(Lines.Title(frame, hud, n, box), 7, Ocr.Upper);
            if (hud.IsNavigation)
            {
                string? label = Stock.Label(text, board, game, now);
                if (label == null && (n == 0 || Stock.FindId(text).Length == 0 ||
                    board.Rows.Any(x => TextKey.Compact(text).Contains(TextKey.CarrierName(x.Name), StringComparison.Ordinal))))
                {
                    var alternateLine = Lines.Title(frame, hud, n, box, 1);
                    string alternate = ocr.Read(alternateLine, 7, Ocr.Upper);
                    label = Stock.Label(alternate, board, game, now);
                    if (label == null && n == 0)
                    {
                        token.ThrowIfCancellationRequested();
                        label = ReadSelectedCode(frame, hud, box, alternateLine, alternate, game, board, ocr, now);
                    }
                }
                if (label != null)
                {
                    marks.Add(new(box, label));
                    // Report exact hits as they arrive, even while the remaining rows are
                    // being scanned. The capture owner checks the frame generation first.
                    onCarriers?.Invoke([.. marks]);
                }
            }
            else
            {
                var match = ReadMission(frame, hud, n, box, text, game, ocr, now);
                if (match.Decision == Decision.Here) marks.Add(new(box, null));
                else if (match.Decision == Decision.Ambiguous && n == 0) ambiguous = match.Candidates;
            }
        }
        return new([.. marks], ambiguous, true);
    }

    // At the bottom of Navigation the smaller, inverted text can confuse whole-line
    // OCR. Read its final word separately only for a fully recognized carrier name.
    // Both the literal callsign and that name must agree with the same listing.
    private static string? ReadSelectedCode(Pixels frame, HudPanel hud, Shape box, Gray line, string text,
        GameState game, StockBoard board, Ocr ocr, DateTimeOffset now)
    {
        string title = TextKey.Compact(text);
        var candidates = board.Rows.Where(row => TextKey.CarrierName(row.Name) is { Length: >= 6 } name &&
            title.StartsWith(name, StringComparison.Ordinal) && title.Length - name.Length is >= 5 and <= 7).ToArray();
        if (candidates.Length == 0) return null;
        foreach (var (strip, scale, fraction) in Strips())
        {
            int width = (int)Math.Round(fraction * scale);
            int end = strip.Width - 1;
            for (; end > width; end--)
            {
                int ink = 0;
                for (int j = 0; j < strip.Height; j++)
                    if (strip.Bytes[j * strip.Width + end] < 110) ink++;
                if (ink >= 3) break;
            }
            if (end <= width || end + 3 > strip.Width) continue;
            var word = strip.Cut(end - width, 0, width + 3, strip.Height, 5);
            string id = ocr.Read(word, 7, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-");
            if (candidates.FirstOrDefault(x => x.Callsign == id) is { } listing)
                return Stock.Label(listing.Name + " " + id, board, game, now);
        }
        return null;

        IEnumerable<(Gray, int, double)> Strips()
        {
            yield return (line, 1800, .091);
            yield return (Lines.Extract(frame, box, .18, .75, .115, .875, 1480, hud.Selected.Color, 79), 1480, .10);
        }
    }

    internal static MissionMatch ReadMission(Pixels frame, HudPanel hud, int n, Shape box, string text,
                                             GameState game, Ocr ocr, DateTimeOffset now)
    {
        var match = MissionMatching.Check(text, game, now);
        var first = text;
        if (match.Decision == Decision.NoEvidence)
        {
            text = ocr.Read(Lines.Title(frame, hud, n, box, 1), 7, Ocr.Upper);
            match = MissionMatching.Check(text, game, now);
        }
        if (match.Decision == Decision.NoEvidence && n == 0 &&
            (text.Contains("UNITS") || first.Contains("UNITS")))
        {
            var progress = Lines.Extract(frame, box, .575, .722, .47, .86, 2800, hud.Selected.Color, hud.Selected.Color == 1 ? 76 : 0);
            var counter = ocr.Read(progress, 7, "0123456789/ ");
            match = MissionMatching.CheckCounter(first, counter, game, now);
            if (match.Decision == Decision.NoEvidence)
                match = MissionMatching.CheckCounter(text, counter, game, now);
        }
        if (match.Decision == Decision.NoEvidence && game.Missions.Any(m => m.Type == MissionType.Massacre))
        {
            // Complete rows have no progress bar. Faint gold text on gold can defeat
            // the brightness test, so read the centered title explicitly once.
            text = ocr.Read(Lines.Extract(frame, box, .09, .805, .23, .74, 2300, n == 0 ? hud.Selected.Color : 0), 7, Ocr.Upper);
            match = MissionMatching.Check(text, game, now);
        }
        if (match.Decision == Decision.Ambiguous)
        {
            var timer = ocr.Read(Lines.Timer(frame, hud, n, box), 7, Ocr.Upper);
            match = MissionMatching.Check(text, game, now, timer);
        }
        return match;
    }
}
