namespace EDOverlay.Vision;

// A small, polarity-independent description of the printed name and callsign.
// No distance, row icons, selection borders or commodity labels are sampled.
// Used only for carrying forward an exact OCR result within the open panel.
internal sealed class RowInk
{
    private const int Columns = 400, Steps = 17;
    private readonly float[] profile = new float[Columns];
    private readonly int end;
    internal bool HasText => end >= 32;
    internal RowInk(Pixels image, Shape box, bool selected)
    {
        const double left = .19, right = .77;
        double background = 0;
        if (selected)
        {
            for (int i = 0; i < 10; i++)
            {
                var p = box.Point(.793 + i * .005, .5);
                background += image.Sample(p.X, p.Y, 1) * .1;
            }
        }
        // Green has good contrast in both the amber and blue HUD palettes.
        // Integrate over the height of the text to tolerate perspective and baseline changes.
        for (int j = 0; j < Steps; j++)
        {
            double v = .17 + j * (.66 / (Steps - 1));
            var p = box.Point(left, v); var q = box.Point(right, v);
            double dx = (q.X - p.X) / Columns, dy = (q.Y - p.Y) / Columns;
            for (int i = 0; i < Columns; i++)
            {
                int value = image.Sample(p.X + i * dx, p.Y + i * dy, 1);
                profile[i] += (float)Math.Max(0, selected ? background - value - 24 : value - 49);
            }
        }
        float peak = profile.Max();
        if (peak < 165) return;
        for (int i = 0; i < Columns; i++)
            if (profile[i] > peak * .16f) end = i + 1;
    }

    internal double Similarity(RowInk other)
    {
        if (end < 32 || Math.Abs(other.end - end) > 8) return 0;
        double best = 0;
        // A projected row can move by fractions of a pixel. Test the exact
        // alignment first so an idle page only needs one dot product per row.
        ReadOnlySpan<int> offsets = [0, -1, 1, -2, 2, -3, 3, -4, 4, -5, 5, -6, 6, -7, 7, -8, 8];
        foreach (int d in offsets)
        {
            int low = d >> 1, high = (d + 1) >> 1;
            double a = 0, b = 0, ab = 0;
            double sa = 0, sb = 0, sab = 0;
            for (int i = 4; i < Math.Min(Columns - 4, end + 4); i++)
            {
                float v = profile[i], w = (other.profile[i + low] + other.profile[i + high]) * .5f;
                a += v * v; b += w * w; ab += v * w;
                if (i >= end - 60) { sa += v * v; sb += w * w; sab += v * w; }
            }
            if (a == 0 || b == 0 || sa == 0 || sb == 0) continue;
            best = Math.Max(best, Math.Min(ab / Math.Sqrt(a * b), sab / Math.Sqrt(sa * sb)));
            if (best > .99) break;
        }
        return best;
    }
}
