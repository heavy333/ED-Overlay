using System.Buffers;
using System.Runtime.CompilerServices;

namespace EDOverlay.Vision;

internal enum PanelKind { Navigation, Missions }
internal readonly record struct PointD(double X, double Y);
internal readonly record struct Shape(PointD TL, PointD TR, PointD BR, PointD BL)
{
    internal double Width => TR.X - TL.X;
    internal double Height => BL.Y - TL.Y;
    internal PointD Point(double u, double v) =>
        new((TL.X + (TR.X - TL.X) * u) * (1 - v) + (BL.X + (BR.X - BL.X) * u) * v,
            (TL.Y + (TR.Y - TL.Y) * u) * (1 - v) + (BL.Y + (BR.Y - BL.Y) * u) * v);
}

internal readonly record struct Band(double X, double Right, double Y, double YRight, double LeftHeight, double RightHeight, byte Color)
{
    public double Width => Right - X;
    public double Height => (LeftHeight + RightHeight) / 2;
    public double Aspect => Width / Height;
    public double Top(double x) => Y + (YRight - Y) * (x - X) / Width;
    public double Center(double x) => Top(x) + .5 * (LeftHeight + (RightHeight - LeftHeight) * (x - X) / Width);
    public Shape Shape => new(new(X, Y), new(Right, YRight), new(Right, YRight + RightHeight), new(X, Y + LeftHeight));
}

internal sealed record HudPanel(PanelKind Kind, Band Tab, Band Selected)
{
    public bool IsNavigation => Kind == PanelKind.Navigation;
    // The asymmetric row pitch follows the perspective of the holographic panel.
    // The highlighted row is measured anew, never used as a mission or carrier ID.
    public IEnumerable<(int Index, Shape Box)> Visible()
    {
        var b = Selected;
        double w = b.Width;
        var nav = IsNavigation;
        double pitchL = w * (nav ? .0422 : .0876);
        double pitchR = w * (nav ? .0372 : .0770);
        int limit = nav ? 11 : 6;
        for (int n = -limit; n <= limit; n++)
        {
            double rows = n * (1 - n * (nav ? .0012 : .0025));
            double dyL = rows * pitchL, dyR = rows * pitchR;
            double x = b.X + dyL * .068, xr = b.Right + dyR * .026;
            double y = b.Y + dyL, yr = b.YRight + dyR;
            double h = (n == 0 ? b.LeftHeight : pitchL * .92);
            double hr = (n == 0 ? b.RightHeight : pitchR * .92);
            var box = new Shape(new(x, y), new(xr, yr), new(xr + hr * .026, yr + hr), new(x + h * .068, y + h));
            var center = box.Point(.3, nav ? .5 : .294);
            var delta = (center.Y - Tab.Center(center.X)) / w;
            if (n != 0 && (delta < (nav ? .237 : .104) || delta > (nav ? .641 : .546))) continue;
            yield return (n, box);
        }
    }
}

internal static class PanelLocator
{
    // Identify flat active cells by hue and geometry. Erosion removes HUD rules, glow and text.
    // Failing to identify BOTH the active tab and the full-width row means no marks.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte Color(byte[] b, int offset)
    {
        int blue = b[offset], green = b[offset + 1], red = b[offset + 2];
        if (blue > 112 && blue - red > 76 && green - red > 45 && blue + 10 > green) return 1;
        if (red > 119 && red - blue > 82 && green - blue > 29 && red > green + 15) return 2;
        if (green > 113 && green - red > 49 && green - blue > 49) return 3;
        return 0;
    }

    internal static HudPanel? Locate(Pixels image, HudPanel? priorNavigation = null)
    {
        var bands = FindBands(image);
        foreach (var cell in bands.Where(b => b.Width >= image.Height * .38).OrderByDescending(b => b.Width))
        {
            bool nav = cell.Aspect is > 19 and < 34;
            if (!nav && cell.Aspect is < 10 or > 16.8) continue;
            var row = nav ? ExtendNavigation(cell, image) : cell;
            foreach (var tab in bands)
            {
                // Completed missions can be gold while the panel itself is cyan.
                if (tab.Color == 3 || (row.Color == 3 ? !nav : nav && tab.Color != row.Color) || tab.Aspect is < 4.5 or > 9.5 ||
                    tab.Width / row.Width is < .227 or > .353) continue;
                var relX = ((tab.X + tab.Right) * .5 - row.X) / row.Width;
                if (Math.Abs(relX - (nav ? .022 : .323)) > .075) continue;
                double x = row.X + row.Width * .30;
                double delta = (row.Center(x) - tab.Center(x)) / row.Width;
                if (delta < (nav ? .211 : .11) || delta > (nav ? .68 : .59)) continue;
                return new(nav ? PanelKind.Navigation : PanelKind.Missions, tab, row);
            }
        }
        // A thin line through the selection can split the band into pieces.
        // Require the tab AND a newly measured, filled cell at the old grid.
        // Never show a previous page on a timeout or on tab colour alone.
        if (priorNavigation is { IsNavigation: true } prior &&
            bands.Any(tab => SameTab(tab, prior.Tab)))
        {
            foreach (var (_, box) in prior.Visible())
            {
                var colour = SelectionColour(image, box);
                if (colour != prior.Tab.Color && colour != 3) continue;
                return prior with
                {
                    Selected = new(box.TL.X, box.TR.X, box.TL.Y, box.TR.Y,
                    box.Height, box.BR.Y - box.TR.Y, colour)
                };
            }
        }
        return null;
    }

    // At some scales the dark carrier icon divides the selection into two
    // components. Verify the filled left cell on the same sloping baseline.
    // Don't expand the general gap filter; that joins mission scrollbars.
    private static Band ExtendNavigation(Band b, Pixels image)
    {
        int left = (int)(b.X - b.Width * .22);
        if (left < 0) return b;
        int first = -1, solid = 0;
        double heightSlope = (b.RightHeight - b.LeftHeight) / b.Width;
        for (int x = left; x < b.X; x++)
        {
            double y = b.Top(x), h = b.LeftHeight + (x - b.X) * heightSlope;
            int votes = 0;
            for (int k = 1; k <= 5; k++)
            {
                int iy = (int)(y + h * k / 6);
                if ((uint)iy < image.Height && Color(image.Bytes, (iy * image.Width + x) * 4) == b.Color) votes++;
            }
            if (votes < 3) continue;
            if (first < 0) first = x;
            solid++;
        }
        double missing = b.X - first;
        if (first < 0 || missing < b.Width * .12 || missing > b.Width * .21 || solid < missing * .72) return b;
        return b with { X = first, Y = b.Top(first), LeftHeight = b.LeftHeight - missing * heightSlope };
    }

    internal static bool SameTab(Band a, Band b)
    {
        double epsilon = Math.Max(2, a.Width * .016);
        return a.Color == b.Color && Math.Abs(a.X - b.X) <= epsilon && Math.Abs(a.Right - b.Right) <= epsilon &&
            Math.Abs(a.Y - b.Y) <= epsilon && Math.Abs(a.YRight - b.YRight) <= epsilon;
    }

    private static byte SelectionColour(Pixels frame, Shape box)
    {
        Span<int> count = stackalloc int[4];
        count.Clear();
        for (int i = 0; i < 15; i++)
        {
            for (int j = 0; j < 5; j++)
            {
                var p = box.Point(.045 + .064 * i, .16 + .17 * j);
                if ((uint)(int)p.X >= frame.Width || (uint)(int)p.Y >= frame.Height) return 0;
                count[Color(frame.Bytes, ((int)p.Y * frame.Width + (int)p.X) * 4)]++;
            }
        }
        for (byte c = 1; c < count.Length; c++)
            if (count[c] >= 47) return c;
        return 0;
    }

    internal static List<Band> FindBands(Pixels image)
    {
        var bands = new List<Band>();
        int h = image.Height, w = image.Width;
        if (h < 500 || w < 760) return bands;
        int step = Math.Max(1, (int)Math.Round(h / 540.0));
        int left = Math.Max(4, w / 2 - (int)(h * .83)), right = Math.Min(w - 4, w / 2 + (int)(h * .71));
        int top = Math.Max(4, h / 12), bottom = h - 5;
        int cols = (right - left) / step + 2, rows = (bottom - top) / step + 2;
        int radius = Math.Max(1, h / 500);
        int count = rows * cols;
        byte[] mask = ArrayPool<byte>.Shared.Rent(count);
        int[] queue = ArrayPool<int>.Shared.Rent(count);
        try
        {
            Array.Clear(mask, 0, count);
            for (int y = 1; y < rows - 1; y++)
            {
                int i = ((top + (y - 1) * step) * w + left) * 4;
                int off = w * 4 * radius;
                for (int x = 1; x < cols - 1; x++, i += 4 * step)
                {
                    byte color = Color(image.Bytes, i);
                    if (color == 0 || Color(image.Bytes, i - off) != color || Color(image.Bytes, i + off) != color) continue;
                    int at = y * cols + x;
                    mask[at] = color;
                    if (mask[at - 1] == 0 && x > 3)
                    {
                        if (mask[at - 2] == color) mask[at - 1] = color;
                        else if (mask[at - 3] == color) mask[at - 2] = mask[at - 1] = color;
                    }
                }
            }

            var yMin = new int[cols]; var yMax = new int[cols];
            for (int index = cols; index < (rows - 1) * cols; index++)
            {
                byte c = mask[index];
                if (c == 0) continue;
                int size = 1, minX = cols, maxX = 0, minY = rows, maxY = 0;
                queue[0] = index; mask[index] = 0;
                for (int t = 0; t < size; t++)
                {
                    int s = queue[t], x = s % cols, y = s / cols;
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                    if (mask[s - 1] == c) { mask[s - 1] = 0; queue[size++] = s - 1; }
                    if (mask[s + 1] == c) { mask[s + 1] = 0; queue[size++] = s + 1; }
                    if (mask[s - cols] == c) { mask[s - cols] = 0; queue[size++] = s - cols; }
                    if (mask[s + cols] == c) { mask[s + cols] = 0; queue[size++] = s + cols; }
                }
                int span = maxX - minX + 1;
                if (span * step < h * .112 || span * step > h * .98 || (maxY - minY) * step > h * .215 ||
                    size < span * 2 || size < 260) continue;
                Array.Fill(yMin, rows, minX, span);
                Array.Fill(yMax, 0, minX, span);
                for (int j = 0; j < size; j++)
                {
                    int x = queue[j] % cols, y = queue[j] / cols;
                    yMin[x] = Math.Min(yMin[x], y); yMax[x] = Math.Max(yMax[x], y);
                }
                int pad = span / 35 + 1;
                var a = Fit(yMin, minX, maxX, pad);
                var b = Fit(yMax, minX, maxX, pad);
                double l = left + (minX - 1) * step - step * .5, r = left + (maxX - 1) * step + step * .5;
                double tl = top + (a.left - 1.5) * step - radius, tr = top + (a.right - 1.5) * step - radius;
                double bl = top + (b.left - .5) * step + radius, br = top + (b.right - .5) * step + radius;
                if (bl - tl < h * .014 || br - tr < h * .012 || Math.Abs((tr - tl) / (r - l)) > .25 ||
                    Math.Abs((br - bl) / (r - l)) > .25 || (bl - tl) / (br - tr) is < .73 or > 1.53 ||
                    size * step * step < (r - l) * ((bl - tl + br - tr) * .5 - 2 * radius) * .40) continue;
                bands.Add(new(l, r, tl, tr, bl - tl, br - tr, c));
            }
        }
        finally { ArrayPool<byte>.Shared.Return(mask); ArrayPool<int>.Shared.Return(queue); }
        return bands;
    }

    // Reject text holes and slivers attached to the selection before refining the two edges.
    private static (double left, double right) Fit(int[] ys, int min, int max, int pad)
    {
        int width = max - min;
        int mid = (min + max) / 2;
        double slope = 0, intercept = 0;
        for (int iter = 0; iter < 3; iter++)
        {
            double sx = 0, sy = 0, sxx = 0, sxy = 0, n = 0;
            for (int i = min + pad; i <= max - pad; i++)
            {
                double x = i - mid, y = ys[i];
                if (iter > 0 && Math.Abs(y - intercept - slope * x) > (iter == 1 ? 2.5 : 1.6)) continue;
                sx += x; sy += y; sxx += x * x; sxy += x * y; n++;
            }
            if (n < width * .3 || n * sxx == sx * sx) break;
            slope = (n * sxy - sx * sy) / (n * sxx - sx * sx);
            intercept = (sy - slope * sx) / n;
        }
        return (intercept + (min - mid) * slope, intercept + (max - mid) * slope);
    }
}
