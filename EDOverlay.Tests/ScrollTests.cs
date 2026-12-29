using EDOverlay.Core;
using EDOverlay.Vision;

namespace EDOverlay.Tests;

internal static partial class Program
{
    // The recording stays outside the repo. Use positive test quantities, with each
    // callsign in its label so two carriers selling the same goods cannot swap unnoticed.
    private static Preferences VideoSettings()
    {
        const string extra = """
        Bertrandite x 1 Tons - PTN TECHNOIR (W3H-T1X)
        Bertrandite x 1 Tons - P.T.N. BERTRANDITE (B8Q-W1F)
        Bertrandite x 1 Tons - PTN DOGBOY MAID CAFE (B9Z-G2M)
        Gallite x 1 Tons - P.T.N. RETTENBACH (B4J-LVK)
        Gallite x 1 Tons - PTN UNHANDLED TERROR (NZY-90J)
        Gold x 1 Tons - PTN TRIFLING GNOME (WFN-T4K)
        Silver x 1 Tons - P.T.N. SILVER (B8Q-WHJ)
        Indite x 1 Tons - P.T.N. LEGENDARY (GNM-G2Y)
        """;
        var board = Stock.Parse(StockText + "\n" + extra, "", Dock.Carriers, DateTimeOffset.UtcNow);
        return new Preferences(true, true, board with
        {
            Rows = board.Rows.Where(x => x.Callsign != "B3B-26K")
            .Select(x => x with { Commodity = x.Commodity + "/" + x.Callsign }).ToArray()
        });
    }

    private static IEnumerable<(int Index, Pixels Frame)> VideoFrames(string file, int every = 3)
    {
        const int x = 340, y = 242, w = 1180, h = 620;
        ProcessStartInfo options = new("ffmpeg.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "-nostdin", "-protocol_whitelist", "file,pipe", "-v", "error", "-threads", "2", "-i", Path.GetFullPath(file), "-an",
            "-filter_threads", "1", "-vf", $"select=not(mod(n\\,{every})),crop={w}:{h}:{x}:{y}", "-fps_mode", "passthrough",
            "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1" }) options.ArgumentList.Add(a);
        using var decoder = Process.Start(options)!;
        using var input = decoder.StandardOutput.BaseStream;
        var cropped = new byte[w * h * 4];
        Pixels image = new(1920, 1080, new byte[1920 * 1080 * 4]);
        for (int i = 0; ; i += every)
        {
            int read = input.Read(cropped, 0, cropped.Length);
            if (read == 0) break;
            input.ReadExactly(cropped, read, cropped.Length - read);
            for (int line = 0; line < h; line++)
                Buffer.BlockCopy(cropped, line * w * 4, image.Bytes, ((line + y) * image.Width + x) * 4, w * 4);
            yield return (i, image);
        }
        decoder.WaitForExit();
        Check(decoder.ExitCode == 0, "Video decode failed");
    }

    private static int FirstFullRow(int i)
    {
        // Manually identified list transitions. The last jump wraps to Bismarck Legacy.
        ReadOnlySpan<int> shifts = [249, 267, 282, 315, 336, 354, 371, 393, 410, 440, 463, 487, 505, 533, 548, 563, 578, 593, 606, 623, 645,
                        659, 685, 703, 717, 743, 756, 785, 801, 815, 846, 861, 877, 894, 906, 922, 959, 976, 992];
        if (i >= 1007) return 0;
        int offset = 0;
        while (offset < shifts.Length && shifts[offset] <= i) offset++;
        return offset;
    }

    private static async Task ScrollTest(string video, string mode)
    {
        if (!File.Exists(video)) throw new FileNotFoundException("Missing local regression clip", video);
        int every = mode switch { "play" => 3, "full" => 1, _ => throw new ArgumentException("Expected play or full") };
        var settings = VideoSettings();
        Dictionary<int, string> expected = new()
        {
            [3] = "BERTRANDITE/W3H-T1X",
            [5] = "INDITE/W3H-46J",
            [7] = "BERTRANDITE/B8Q-W1F",
            [8] = "INDITE/N8M-BVV",
            [13] = "GALLITE/B6T-60Q",
            [19] = "BERTRANDITE/B9Z-G2M",
            [23] = "GALLITE/B4J-LVK",
            [30] = "INDITE/GNM-G2Y",
            [38] = "GOLD/WFN-T4K",
            [40] = "GALLITE/NZY-90J",
            [41] = "SILVER/B8Q-WHJ"
        };
        Check(settings.Stock.Rows.Length == expected.Count, "Regression stock fixture");
        await using var tracker = new Tracking();
        Stopwatch clock = new();
        HashSet<int> seen = [], prior = [];
        List<string> errors = [];
        int polls = 0, painted = 0, visible = 0, hits = 0, lost = 0;
        var times = new List<double>();
        int lastOffset = -1;
        Mark[]? lastMarks = null;
        int redraws = 0;
        foreach (var (i, frame) in VideoFrames(video, every))
        {
            if (!clock.IsRunning) clock.Start();
            int wait = i * 1000 / 60 - (int)clock.ElapsedMilliseconds;
            if (wait > 0) await Task.Delay(wait);
            var begin = Stopwatch.GetTimestamp();
            tracker.Step(frame, Dock, settings, true, true);
            times.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
            int offset = FirstFullRow(i);
            HashSet<int> active = [];
            // Independent on-screen bounds from the video. The first scroll reveals
            // the rest of the final partial row, moving the grid by about 13 pixels.
            double y = offset == 0 ? 492 : 511;
            foreach (var mark in tracker.Marks)
            {
                int slot = (int)Math.Round((mark.Box.TL.Y - y) / 31.7);
                int absolute = offset + slot;
                if (slot is < 0 or >= 10 || Math.Abs(mark.Box.TL.Y - (y + 31.7 * slot)) > 6 ||
                    !expected.TryGetValue(absolute, out var label) || label != mark.Commodity ||
                    !active.Add(absolute))
                    errors.Add($"Frame {i}: incorrect {mark.Commodity} on row {absolute}, y={mark.Box.TL.Y:F1}");
                if (!prior.Contains(absolute))
                    Console.WriteLine($"Frame {i}: acquired {mark.Commodity}, slot {slot}");
                seen.Add(absolute);
                hits++;
            }
            if (lastOffset == offset && prior.SetEquals(active) && active.Count > 0 && !ReferenceEquals(tracker.Marks, lastMarks))
                redraws++;
            lastMarks = tracker.Marks;
            lastOffset = offset;
            foreach (int row in expected.Keys.Where(k => k >= offset && k < offset + 10))
            {
                visible++;
                if (prior.Contains(row) && !active.Contains(row))
                {
                    errors.Add($"Frame {i}: lost visible {expected[row]}");
                    lost++;
                }
            }
            if (active.Count > 0) painted++;
            prior = active;
            polls++;
        }
        times.Sort();
        Console.WriteLine($"{polls} samples, {painted} with marks. {seen.Count} different hits, {hits}/{visible} carrier observations, {lost} drops, {redraws} redundant redraws, {errors.Count} errors.");
        Console.WriteLine($"Capture-thread median {times[times.Count / 2]:F2}ms, p95 {times[times.Count * 95 / 100]:F2}ms. Replay {clock.ElapsedMilliseconds}ms.");
        foreach (string error in errors.Take(12)) Console.Error.WriteLine(error);
        Check(polls == (1300 + every - 1) / every, "Incorrect reference video length");
        Check(errors.Count == 0, "Incorrect or disappearing marks");
        Check(seen.SetEquals(expected.Keys), "Some carriers were never detected");
        Check(redraws == 0, "Selection-only movements must not invalidate unchanged drawing");
        tracker.Reset();
        Check(tracker.Marks.Length == 0, "No marks survive closing the panel");
    }
}
