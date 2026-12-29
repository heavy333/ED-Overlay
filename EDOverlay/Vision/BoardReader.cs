using EDOverlay.Core;

namespace EDOverlay.Vision;

internal static class BoardReader
{
    internal static Gray Prepare(Pixels pixels, int scale = 2)
    {
        int count = 0, light = 0;
        for (int y = 0; y < pixels.Height; y += 8)
            for (int x = 0; x < pixels.Width; x += 8) { count++; if (pixels.Light(x, y) > 140) light++; }
        bool dark = light < count / 2;
        double factor = Math.Min(scale, Math.Sqrt(13_000_000.0 / (pixels.Width * pixels.Height)));
        int width = (int)(pixels.Width * factor), height = (int)(pixels.Height * factor);
        const int border = 14;
        Gray page = new(width + border * 2, height + border * 2);
        for (int y = 0; y < height; y++)
        {
            double sy = Math.Min(pixels.Height - 1.01, y / factor);
            int i = (y + border) * page.Width + border;
            for (int x = 0; x < width; x++)
            {
                double sx = Math.Min(pixels.Width - 1.01, x / factor);
                int l = pixels.Sample(sx, sy);
                if (dark) l = 255 - l;
                page.Bytes[i + x] = (byte)Math.Clamp((l - 120) * 2 + 120, 0, 255);
            }
        }
        return page;
    }

    internal static StockBoard Read(Pixels image, GameState game, Ocr engine, DateTimeOffset now)
    {
        if (image.Width < 80 || image.Height < 8) return StockBoard.Empty;
        var page = Prepare(image);
        string fallback = game.InSession ? game.System : "";
        var text = engine.Read(page, 11);
        var board = Stock.Parse(text, fallback, game.Carriers, now, true);
        // Sparse OCR sometimes splits a line between tonnage and callsign. Read the
        // same pixels as columns. Do not join adjacent text blocks on a busy screen.
        int amounts = Regex.Count(text, @"\b(?:TONS?|TONNES?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (amounts <= board.Rows.Length || board.System.Length == 0) return board;
        var columns = Stock.Parse(engine.Read(page, 4), board.System, game.Carriers, now, true);
        if (!columns.IsFor(board.System) || columns.Rows.Length <= board.Rows.Length) return board;
        bool consistent = board.Rows.All(a => columns.Rows.Any(b => a.Callsign == b.Callsign &&
            a.Commodity == b.Commodity && a.Tonnes == b.Tonnes));
        return consistent ? columns with { Checked = board.Checked ?? columns.Checked } : board;
    }
}
