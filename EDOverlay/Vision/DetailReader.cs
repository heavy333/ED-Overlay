using EDOverlay.Core;

namespace EDOverlay.Vision;

internal static class DetailReader
{
    internal static Band? FindClose(Pixels pixels)
    {
        foreach (var b in PanelLocator.FindBands(pixels))
        {
            if (b.Width / pixels.Height is < .125 or > .29 || b.Aspect is < 4.7 or > 8.7 ||
               b.Y / pixels.Height is < .53 or > .92 || b.Right > pixels.Width * .60) continue;
            return b;
        }
        return null;
    }
    internal static string Read(Pixels frame, Band close, Ocr ocr)
    {
        var button = Lines.Extract(frame, close.Shape, .17, .83, .09, .91, 585, close.Color);
        if (TextKey.Compact(ocr.Read(button, 7, Ocr.Upper)) != "CLOSE") return "";
        double w = close.Width, x = close.X, y = close.Y;
        double slope = (close.YRight - y) / w;
        var box = new Shape(new(x - .36 * w, y - 2.36 * w), new(x + 3.96 * w, y - 2.36 * w + (slope + .071) * 4.32 * w),
                          new(x + 4.08 * w, y - .095 * w + slope * 4.08 * w), new(x - .16 * w, y - .095 * w - slope * .16 * w));
        if (box.TL.X < 0 || box.TR.Y < 0 || box.BR.X >= frame.Width || box.BL.Y >= frame.Height) return "";
        var details = Lines.Extract(frame, box, 0, 1, 0, 1, 2000, 0, 1);
        return ocr.Read(details, 11);
    }
}
