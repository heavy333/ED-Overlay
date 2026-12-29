using System.Numerics;

namespace EDOverlay.Vision;

// Mission details can disambiguate identical titles only on the same list and selection.
// Navigation uses per-row continuity instead, in NavigationPage.
internal sealed class PanelStamp
{
    internal HudPanel Panel { get; }
    private const int Columns = 256;
    private const int Rows = 10;
    private const int Words = Columns * Rows / 64;
    private readonly ulong[] bits;
    private readonly int scroll;
    private readonly int first;
    internal PanelStamp(Pixels frame, HudPanel hud)
    {
        Panel = hud;
        var rows = hud.Visible().ToArray();
        first = rows[0].Index;
        bits = new ulong[rows.Length * Words];
        int offset = 0;
        foreach (var (index, box) in rows)
        {
            int channel = hud.Selected.Color == 1 ? 0 : 2;
            for (int j = 0; j < Rows; j++)
            {
                double y = .147 + j * .069;
                var p = box.Point(.092, y); var q = box.Point(.785, y);
                double dx = (q.X - p.X) / Columns, dy = (q.Y - p.Y) / Columns;
                for (int i = 0; i < Columns; i++, offset++)
                {
                    int xx = (int)(p.X + dx * i), yy = (int)(p.Y + dy * i);
                    if ((uint)xx >= frame.Width || (uint)yy >= frame.Height) continue;
                    int at = (yy * frame.Width + xx) * 4;
                    if (index == 0 ? frame.Bytes[at + channel] < 95 : frame.Luma(at) > 85)
                        bits[offset >> 6] |= 1UL << (offset & 63);
                }
            }
        }
        scroll = ScrollCenter(frame, hud);
    }

    private static int ScrollCenter(Pixels f, HudPanel h)
    {
        // The narrow coloured strip at the right changes even when adjacent completed
        // massacre missions have identical titles. Ignore isolated glints in the cockpit.
        var b = h.Selected;
        int bottom = Math.Min(f.Height - 1, (int)(h.Tab.YRight + b.Width * .66));
        int longest = 0, best = -1, run = 0;
        for (int y = Math.Max(0, (int)(h.Tab.YRight + b.Width * .085)); y < bottom; y++)
        {
            int x = (int)(b.Right + (y - b.YRight) * .026 + b.Width * .013);
            int bright = 0;
            for (int i = Math.Max(0, x - (int)(b.Width * .008)); i < Math.Min(f.Width, x + (int)(b.Width * .008)); i++)
            {
                int s = (y * f.Width + i) * 4;
                int r = f.Bytes[s + 2], g = f.Bytes[s + 1], blue = f.Bytes[s];
                if (h.Tab.Color == 1 ? blue > 105 && blue - r > 85 : r > 140 && r - blue > 75 && g > 40) bright++;
            }
            if (bright >= Math.Max(1, b.Width / 400)) run++; else run = 0;
            if (run > longest) { longest = run; best = y - run / 2; }
        }
        return longest > b.Width * .035 ? best : -1;
    }

    internal bool Similar(PanelStamp b, bool strict = false)
    {
        if (Panel.Kind != b.Panel.Kind || first != b.first || bits.Length != b.bits.Length ||
            Panel.Selected.Color != b.Panel.Selected.Color || Panel.Tab.Color != b.Panel.Tab.Color) return false;
        double tolerance = Math.Max(1.7, Panel.Selected.Width * .004);
        if (!Near(Panel.Selected, b.Panel.Selected, tolerance) || !Near(Panel.Tab, b.Panel.Tab, tolerance + 1)) return false;
        if (Math.Abs(scroll - b.scroll) > tolerance * 2 && (strict || (scroll >= 0 && b.scroll >= 0))) return false;
        for (int offset = 0; offset < bits.Length; offset += Words)
        {
            int changed = 0, ink = 0;
            for (int i = offset; i < offset + Words; i++)
            {
                changed += BitOperations.PopCount(bits[i] ^ b.bits[i]);
                ink += BitOperations.PopCount(bits[i] | b.bits[i]);
            }
            if (changed > Math.Max(11, ink * (strict ? .09 : .26))) return false;
        }
        return true;
    }

    private static bool Near(Band a, Band b, double t) =>
        Math.Abs(a.X - b.X) <= t && Math.Abs(a.Right - b.Right) <= t && Math.Abs(a.Y - b.Y) <= t && Math.Abs(a.YRight - b.YRight) <= t;
}
