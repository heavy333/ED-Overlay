using EDOverlay.Vision;

namespace EDOverlay.Tests;

internal static partial class Program
{
    // Self-contained checks for identity and lifetime, independent of OCR accuracy.
    // Each number generates a different run of strokes in the name and callsign area.
    private static void RowContinuity()
    {
        Band tab = new(80, 305, 56, 54, 31, 29, 1);
        Band selected = new(175, 923, 248, 219, 30, 26, 1);
        var first = new HudPanel(PanelKind.Navigation, tab, selected);
        var grid = first.Visible().Select(v => v.Box).ToArray();
        const int tracked = 4;
        int[] page = Enumerable.Range(1, grid.Length).ToArray();
        Check(grid.Length == 10, "Ten fully visible test rows");
        var original = Make(page, 0, null);
        Check(original.StartRead().Count == page.Length, "New page needs recognition");
        Mark[] firstResult = [new(grid[tracked], "GOLD")];
        original.Accept(firstResult);
        Mark[] initial = original.Current([]);
        Check(initial.SequenceEqual(firstResult), "Initial row accepted");
        var selectionOnly = Make(page, tracked, original);
        Check(ReferenceEquals(selectionOnly.Current(initial), initial), "Inverted selection should keep the same marks");
        int[] shifted = [.. page.Skip(2), 41, 42];
        var below = Make(shifted, tracked, selectionOnly);
        var moved = below.Current(initial);
        Check(moved.Length == 1 && moved[0].Box == grid[tracked - 2], "A two-row jump moves the mark immediately");
        var changed = (int[])shifted.Clone();
        changed[tracked - 2] = 50;
        var replacement = Make(changed, tracked, below);
        Check(replacement.Current(moved).Length == 0, "One changed name removes its mark even if surrounding rows match");
        var blank = Make(new int[page.Length], 0, replacement);
        Check(blank.Current(moved).Length == 0 && blank.StartRead().Count == 0, "No marks or OCR work for empty rows");

        var pending = Make(page, 0, null);
        pending.StartRead();
        var duringRead = Make(shifted, 0, pending);
        pending.Accept([new(grid[0], "SILVER"), .. firstResult]);
        Check(duringRead.Current([]).SequenceEqual(moved), "Late results follow verified rows only");
        var jump = Make(Enumerable.Range(51, grid.Length).ToArray(), 0, duringRead);
        Check(jump.Current(moved).Length == 0, "Unrelated page does not inherit results");
        Check(Make(shifted, 0, jump).Current([]).SequenceEqual(moved), "Same-panel return validates stored text");
        Check(Make(shifted, 0, null).Current([]).Length == 0, "No cached labels after reset");
        var retry = Make(page, 0, null);
        retry.StartRead();
        retry.RetryUnverified();
        Check(retry.StartRead().Count == page.Length, "One retry when the opening tab is unreadable");
        retry.RetryUnverified();
        Check(retry.StartRead().Count == 0, "Unreadable tab should not continuously run OCR");

        NavigationPage Make(int[] ids, int index, NavigationPage? previous)
        {
            var box = grid[index];
            var band = new Band(box.TL.X, box.TR.X, box.TL.Y, box.TR.Y, box.Height, box.BR.Y - box.TR.Y, 1);
            var hud = index == 0 ? first : first with { Selected = band };
            Pixels frame = new(1040, 660, new byte[1040 * 660 * 4]);
            for (int n = 0; n < ids.Length; n++)
            {
                if (ids[n] == 0) continue;
                var random = new Random(ids[n]);
                var shape = grid[n];
                var strokes = Enumerable.Range(0, 248).Select(_ => random.Next(3) == 0).ToArray();
                for (int x = 0; x < (int)shape.Width; x++)
                {
                    int column = (int)(x * strokes.Length / shape.Width);
                    bool stroke = column is > 50 and < 136 && strokes[column];
                    var top = shape.Point(x / shape.Width, 0);
                    var bottom = shape.Point(x / shape.Width, 1);
                    for (int y = (int)Math.Ceiling(top.Y); y < (int)bottom.Y; y++)
                    {
                        bool ink = stroke && Math.Abs(y - (top.Y + bottom.Y) / 2) < 6;
                        frame.Bytes[(y * frame.Width + (int)top.X) * 4 + 1] = (byte)(ink ^ (n == index) ? 160 : 10);
                    }
                }
            }
            return new NavigationPage(frame, hud, previous);
        }
    }
}
