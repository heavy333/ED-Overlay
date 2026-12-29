namespace EDOverlay.Vision;

internal static class Lines
{
    // Sample in the local coordinates of a perspective-projected HUD rectangle.
    // Bright lettering on dark rows and dark lettering on the native selection use opposite masks.
    internal static Gray Title(Pixels frame, HudPanel hud, int index, Shape row, int style = 0)
    {
        bool nav = hud.IsNavigation;
        if (nav && index == 0 && style == 1)
            return Extract(frame, row, .18, .75, .115, .875, 1800, hud.Selected.Color, 1);
        if (nav && index == 0 && style == 0 && hud.Selected.Color != 3)
        {
            // The dark callsign is rendered on a different luminance for amber and cyan.
            return hud.Selected.Color == 1
                ? Extract(frame, row, .18, .75, .08, .905, 3100, 1, 65)
                : Extract(frame, hud.Selected.Shape, .18, .75, .08, .905, 2300, 2, 90);
        }
        double start = nav ? .18 : .089;
        double end = nav ? .825 : .807;
        bool centered = !nav && CenteredTitle(frame, row, index == 0 ? hud.Selected.Color : 0);
        double y = nav ? .49 : centered ? .50 : .295;
        double half = nav ? .407 : centered ? .245 : .17;
        if (!nav && index == 0 && style < 2) style = 1 - style;
        int targetWidth = style == 0 ? 2160 : 2680;
        return Extract(frame, row, start, end, y - half, y + half, targetWidth, index == 0 ? hud.Selected.Color : 0, style);
    }
    internal static bool CenteredTitle(Pixels pixels, Shape row, int active)
    {
        // Completed massacre rows contain one centered line. Mining jobs have a separate
        // progress bar under the title. Compare the upper and lower portions of the title area.
        int upper = 0, lower = 0;
        for (int i = 0; i < 165; i++)
        {
            double u = .104 + i * .002;
            for (int j = 0; j < 5; j++)
            {
                var p = row.Point(u, .219 + j * .034);
                var q = row.Point(u, .445 + j * .034);
                if (IsText(p)) upper++;
                if (IsText(q)) lower++;
            }
        }
        return lower > 24 && lower > upper * 1.3;
        bool IsText(PointD point)
        {
            if (point.X < 0 || point.Y < 0 || point.X >= pixels.Width - 1 || point.Y >= pixels.Height - 1) return false;
            if (active == 0) return pixels.Sample(point.X, point.Y) > 80;
            return pixels.Sample(point.X, point.Y, active == 1 ? 0 : 2) < 100;
        }
    }
    internal static Gray Tab(Pixels frame, HudPanel hud) =>
        Extract(frame, hud.Tab.Shape, .135, .865, .09, .91, 565, hud.Tab.Color);
    internal static Gray Timer(Pixels frame, HudPanel hud, int index, Shape row) =>
        Extract(frame, row, .813, .982, .23, .77, 2520, index == 0 ? hud.Selected.Color : 0);
    internal static Gray Extract(Pixels frame, Shape box, double start, double end, double from, double to,
                                 int normalizedWidth, int active, int style = 0)
    {
        int width = Math.Max(1, (int)Math.Round((end - start) * normalizedWidth));
        int height = Math.Max(1, (int)Math.Round((to - from) * normalizedWidth * (box.Height / box.Width)));
        const int border = 12;
        var line = new Gray(width + border * 2, height + border * 2);
        int channel = active switch { 1 => 0, 2 => 2, 3 => 1, _ => -1 };
        for (int j = 0; j < height; j++)
        {
            double t = from + (j + .5) / height * (to - from);
            var left = box.Point(start, t);
            var right = box.Point(end, t);
            double dx = (right.X - left.X) / width, dy = (right.Y - left.Y) / width;
            int dest = (j + border) * line.Width + border;
            for (int i = 0; i < width; i++)
            {
                double x = left.X + i * dx, y = left.Y + i * dy;
                int value = frame.Sample(x, y, style > 1 ? -1 : channel);
                int contrast = active != 0
                    ? 128 + (value - (style == 0 ? 104 : 123)) * 3
                    : 128 - (value - (style == 0 ? 91 : 73)) * 3;
                if (style > 1) contrast = 128 + (value - style) * 4;
                line.Bytes[dest + i] = (byte)Math.Clamp(contrast, 0, 255);
            }
        }
        return line;
    }
}
