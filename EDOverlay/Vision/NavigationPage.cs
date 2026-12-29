namespace EDOverlay.Vision;

// One capture-thread snapshot. The OCR thread sees a frozen set of row indices and
// its own frame. A result can follow a carrier only through a chain of matched rows.
internal sealed class NavigationPage
{
    private sealed class Entry
    {
        internal RowInk? ReadAt;
        internal string? Label;
        internal int Attempts;
        internal bool NeedsRead = true;
    }

    private sealed record Row(int Index, Shape Source, Shape Box, RowInk Ink, Entry Entry);
    private readonly Row[] rows;
    private readonly Queue<Row[]> visited;
    internal HudPanel Hud { get; }

    internal NavigationPage(Pixels frame, HudPanel hud, NavigationPage? previous)
    {
        Hud = hud;
        visited = previous?.visited ?? new();
        var visible = hud.Visible().ToArray();
        var last = previous?.rows ?? [];
        // Keep a fixed grid for selection-only movement. The measured edges of the blue
        // cell differ by a couple of pixels depending on the glyphs inside the cell.
        var boxes = visible.Select(r => Array.Find(last, old => Near(old.Box, r.Box))?.Box ?? r.Box).ToArray();
        var ink = boxes.Select((box, i) => new RowInk(frame, box, visible[i].Index == 0)).ToArray();
        var offset = Offset(ink, last);
        // A wrap or reverse scroll can bring a previously verified page back.
        // Keep only small text profiles within this open tab, never screen frames.
        Row[]? returning = null;
        if (offset != 0)
        {
            returning = visited.Reverse().FirstOrDefault(page => SamePage(ink, page));
            if (last.Any(r => r.Entry.Label != null))
            {
                visited.Enqueue(last);
                if (visited.Count > 64) visited.Dequeue();
            }
        }
        rows = new Row[visible.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            var (index, source) = visible[i];
            var slot = i + offset;
            var old = (uint)slot < last.Length ? last[slot] : null;
            Entry entry;
            if (old != null && ink[i].Similarity(old.Ink) >= .94 &&
                (old.Entry.ReadAt == null || ink[i].Similarity(old.Entry.ReadAt) >= .92))
            {
                entry = old.Entry;
                // Unresolved text can be clearer on a new background or at another angle.
                if (entry.Label == null && (slot != i || (old.Index == 0) != (index == 0)))
                    entry.NeedsRead = true;
            }
            else if (returning != null && returning[i].Entry is { Label: not null, ReadAt: { } sourceInk } cached &&
                ink[i].Similarity(sourceInk) >= .97)
                entry = cached;
            else entry = new();
            rows[i] = new Row(index, source, boxes[i], ink[i], entry);
        }
    }

    private static bool SamePage(RowInk[] next, Row[] page)
    {
        if (next.Length != page.Length) return false;
        int votes = 0;
        for (int i = 0; i < next.Length; i++)
        {
            if (next[i].Similarity(page[i].Ink) >= .97) votes++;
            if (votes > next.Length / 2) return true;
            if (votes + next.Length - i - 1 <= next.Length / 2) break;
        }
        return false;
    }

    private static bool Near(Shape a, Shape b)
    {
        double t = a.Width * .008;
        return Math.Abs(a.TL.X - b.TL.X) < t && Math.Abs(a.TR.X - b.TR.X) < t &&
            Math.Abs(a.TL.Y - b.TL.Y) < t && Math.Abs(a.TR.Y - b.TR.Y) < t;
    }

    // Reading the same slot number is insufficient. Require matching text on several
    // lines moving together, then recheck each individual name and callsign above.
    private static int Offset(RowInk[] next, Row[] last)
    {
        if (last.Length == 0) return 0;
        int none = last.Length;
        // A filter can reduce the list to a single carrier. Only keep that
        // isolated match at the same slot and with an almost identical profile.
        if (next.Count(x => x.HasText) == 1)
            return next.Where((x, i) => i < last.Length && x.Similarity(last[i].Ink) >= .98).Any() ? 0 : none;
        int best = none, leaders = 1;
        for (int k = 0; k < 2 * Math.Max(next.Length, last.Length) - 1; k++)
        {
            int shift = k % 2 == 0 ? k / 2 : -(k + 1) / 2;
            int start = Math.Max(0, -shift), end = Math.Min(next.Length, last.Length - shift);
            if (end - start < leaders) continue;
            int count = 0;
            for (int i = start; i < end; i++)
                if (next[i].Similarity(last[i + shift].Ink) >= .94) count++;
            if (count > next.Length / 2) return shift;
            if (count == leaders) best = none;
            else if (count > leaders) { leaders = count; best = shift; }
        }
        return best;
    }

    internal HashSet<int> StartRead()
    {
        HashSet<int> requested = [];
        foreach (var r in rows)
        {
            var e = r.Entry;
            if (!r.Ink.HasText || !e.NeedsRead || e.Label != null || e.Attempts >= 4) continue;
            requested.Add(r.Index);
            e.Attempts++;
            e.NeedsRead = false;
            e.ReadAt = r.Ink;
        }
        return requested;
    }

    internal void Accept(Mark[] hits)
    {
        foreach (var hit in hits)
        {
            var row = Array.Find(rows, r => r.Source == hit.Box);
            if (row != null) row.Entry.Label = hit.Commodity;
        }
    }

    internal void RetryUnverified()
    {
        // The tab itself can be blurry during the panel opening animation.
        // Allow one retry without requiring another scroll to trigger it.
        foreach (var row in rows)
            if (row.Entry.Attempts == 1 && row.Entry.Label == null) row.Entry.NeedsRead = true;
    }

    internal Mark[] Current(Mark[] prior)
    {
        int count = 0;
        foreach (var row in rows)
        {
            if (row.Entry.Label == null) continue;
            if (count >= prior.Length || prior[count].Box != row.Box || prior[count].Commodity != row.Entry.Label)
                return rows.Where(r => r.Entry.Label != null).Select(r => new Mark(r.Box, r.Entry.Label)).ToArray();
            count++;
        }
        return count == prior.Length ? prior : prior[..count];
    }
}
