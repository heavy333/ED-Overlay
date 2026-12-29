using EDOverlay.Core;
using EDOverlay.Vision;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EDOverlay.Tests;

internal static partial class Program
{
    // Perturb only the resolution and channel ordering of the supplied frames in memory.
    // These are stress tests. They cannot substitute for other native HUD settings.
    private static void LayoutTests(string dir)
    {
        using var engine = new Ocr();
        var now = DateTimeOffset.UtcNow;
        var board = Stock.Parse(StockText, "", Dock.Carriers, now);
        int problems = 0;
        foreach (var timestamp in new[] { "00-13-33", "03-37-49", "23-47-15" })
        {
            var name = Directory.GetFiles(dir, "Elite*T" + timestamp + "*.jpg").Single();
            var state = TestStack(timestamp == "03-37-49");
            var original = Bitmap(name);
            foreach (var (height, warm) in new[] { (1080, true), (1440, false), (2160, false), (1440, true) })
            {
                double scale = (double)height / original.PixelHeight;
                var frame = Pixels.FromBitmap(height == original.PixelHeight ? original :
                    new TransformedBitmap(original, new ScaleTransform(scale, scale)));
                if (warm)
                {
                    var p = frame.Bytes;
                    for (int i = 0; i < p.Length; i += 4)
                    {
                        if (p[i] < p[i + 2] + 45 || p[i + 1] < p[i + 2] + 30) continue;
                        (p[i], p[i + 2]) = (p[i + 2], p[i]);
                        p[i + 1] = (byte)(p[i + 1] * .83);
                    }
                }
                var panel = PanelLocator.Locate(frame);
                var result = panel == null ? Analysis.None : Recognition.Read(frame, panel, state, board, engine, now);
                var visible = panel?.Visible().ToArray() ?? [];
                var indexes = result.Marks.Select(mark => visible.Single(r => r.Box == mark.Box).Index).Order().ToArray();
                var expected = Expected[timestamp]!;
                bool matched = indexes.SequenceEqual(expected);
                Console.WriteLine($"{timestamp} {height}p {(warm ? "warm" : "original")} {result.VerifiedTab} [{string.Join(',', indexes)}] {(matched ? "OK" : "miss")}");
                if (!matched) problems++;
                Check(indexes.All(expected.Contains), "Incorrect mark after resolution or channel change");
            }
        }
        Check(problems == 0, "Missing marks in scaled or channel tests");
    }
}
