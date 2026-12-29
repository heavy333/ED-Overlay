using EDOverlay.Core;
using EDOverlay.Vision;

namespace EDOverlay.Tests;

internal static partial class Program
{
    // These are manually checked row offsets relative to the selected item, ONLY for verifying
    // the supplied regression snapshots. Production never identifies anything by a list index.
    private static readonly Dictionary<string, int[]?> Expected = new()
    {
        ["00-54-39"] = [2, 3, 5],
        ["00-54-43"] = null,
        ["00-55-39"] = [-4, -2, -1, 0],
        ["00-55-45"] = null,
        ["03-31-59"] = [-1, 0, 1, 2],
        ["03-32-05"] = null,
        ["03-32-41"] = [0, 1, 2, 3, 4],
        ["03-32-44"] = null,
        ["03-32-49"] = [-3, -2, -1, 0],
        ["03-32-51"] = null,
        ["03-37-12"] = [0, 1, 2, 3, 4],
        ["03-37-17"] = [],
        ["03-37-41"] = [-3, 0],
        ["03-37-45"] = [-4, -3, -1, 0],
        ["03-37-49"] = [-3, -2, -1, 0],
        ["03-40-00"] = [-4, -2, -1, 0],
        ["03-40-51"] = [-4, -3, 0],
        ["03-43-17"] = [-4, -3, -1, 0],
        ["23-47-15"] = [0, 1, 2, 3, 4, 5],
        ["23-47-23"] = [-4],
        ["23-47-29"] = [-2, -1],
        ["23-47-35"] = [-2, -1],
        ["23-47-39"] = [-4, -3, -1, 0],
        ["23-55-44"] = [-4, -3, -1, 0],
        ["23-57-52"] = [-4, -3, -1, 0],
        ["00-12-49"] = null,
        ["00-13-33"] = [0, 4, 8]
    };

    private static GameState TestStack(bool beforeClaim)
    {
        (int qty, string item)[] requirements = [
            (204,"GOLD"),(408,"SILVER"),(1112,"GALLITE"),(684,"BERTRANDITE"),(732,"BERTRANDITE"),
            (932,"INDITE"),(728,"INDITE"),(944,"BERTRANDITE"),(804,"INDITE"),(936,"INDITE"),
            (912,"BERTRANDITE"),(792,"INDITE"),(1100,"GALLITE"),(884,"INDITE"),(772,"GALLITE"),
            (872,"INDITE"),(1076,"GALLITE"),(968,"INDITE"),(992,"GALLITE"),(beforeClaim ? 848:984,"BERTRANDITE")
        ];
        return Dock with
        {
            Missions = requirements.Select(x => new Mission(x.qty, MissionType.Mining,
            $"Mine {x.qty} units of {x.item}", "Issuer", SystemName,
            x.qty is 684 or 728 or 944 or 912 or 792 or 1100 or 884 or 772 ? "Sei Point" : Port,
            x.item, x.qty, 50000000, DateTimeOffset.UtcNow.AddDays(6))).ToArray()
        };
    }

    private static void Replay(string dir)
    {
        var files = Directory.GetFiles(dir, "Elite*.jpg").ToDictionary(fn => Path.GetFileName(fn)[20..28]);
        Pixels Get(string key) => Image(files[key]);
        using var engine = new Ocr();
        var now = DateTimeOffset.UtcNow;
        var stockFrame = Image(Directory.GetFiles(dir, "Discord*.jpg").Single());
        var board = BoardReader.Read(stockFrame, GameState.Empty, engine, now);
        Check(board.Rows.Length == 11 && board.System == SystemName, "Stock import from original image");
        Check(board.Rows.Select(x => x.Callsign).Order().SequenceEqual(new[]{"B3B-26K","B4J-LVK","B6T-60Q","B8Q-WHJ","B9Z-G2M",
            "GNM-G2Y","N8M-BVV","NZY-90J","W3H-46J","W3H-T1X","WFN-T4K"}.Order()), "Exactly the advertised callsigns");
        var cropped = new Pixels(659, 500, new byte[659 * 500 * 4]);
        for (int y = 0; y < cropped.Height; y++) Buffer.BlockCopy(stockFrame.Bytes, ((y + 320) * stockFrame.Width + 467) * 4, cropped.Bytes, y * 659 * 4, 659 * 4);
        var croppedBoard = BoardReader.Read(cropped, Dock, engine, now);
        Check(croppedBoard.Rows.Select(x => (x.Callsign, x.Commodity, x.Tonnes)).Order()
            .SequenceEqual(board.Rows.Select(x => (x.Callsign, x.Commodity, x.Tonnes)).Order()),
            "Cropped and full images should agree");
        // Keep the original quantities alongside the private reference frames.
        var expectedTonnes = File.ReadLines(Path.Combine(dir, "stock-tonnes.txt")).Select(int.Parse).Order();
        Check(board.Rows.Select(x => x.Tonnes).Order().SequenceEqual(expectedTonnes), "Stock quantity agreement");
        List<string> failures = [];
        List<long> times = [];
        int marked = 0, clear = 0, details = 0;
        foreach (var (time, wanted) in Expected)
        {
            var frame = Get(time);
            var sw = Stopwatch.StartNew();
            var hud = PanelLocator.Locate(frame);
            if (wanted == null)
            {
                if (hud != null) failures.Add($"{time} unexpected detection");
                clear++;
                if (time != "00-12-49" && DetailReader.FindClose(frame) is { } close)
                {
                    var detail = DetailReader.Read(frame, close, engine);
                    string station = time == "00-54-43" ? "SEI POINT" : "BISMARCK LEGACY";
                    if (detail.Contains("MISSION PROVIDER", StringComparison.OrdinalIgnoreCase) &&
                        detail.Contains(station, StringComparison.OrdinalIgnoreCase)) details++;
                }
                continue;
            }
            if (hud == null) { failures.Add($"{time} panel missed"); continue; }
            var state = TestStack(string.CompareOrdinal(time, "03-43-17") < 0);
            List<Mark[]> updates = [];
            var result = Recognition.Read(frame, hud, state, board, engine, now, onCarriers: updates.Add);
            var visible = hud.Visible().ToArray();
            var seen = result.Marks.Select(mark => visible.Single(r => r.Box == mark.Box).Index).Order().ToArray();
            if (!result.VerifiedTab || !wanted.SequenceEqual(seen))
                failures.Add($"{time} expected [{string.Join(',', wanted)}] saw [{string.Join(',', seen)}] verified={result.VerifiedTab}");
            if (hud.IsNavigation)
            {
                Check(result.Marks.Select(m => m.Commodity).SequenceEqual(["GALLITE", "INDITE", "INDITE"]), "Labels bound to their own rows");
                Check(updates.Select(x => x.Length).SequenceEqual([1, 2, 3]) &&
                      updates.All(u => result.Marks.Take(u.Length).SequenceEqual(u)), "Publish individual, immutable matches as the scan progresses");
            }
            else Check(result.Marks.All(m => m.Commodity == null), "No commodity labels in Transactions");
            times.Add(sw.ElapsedMilliseconds);
            marked += seen.Length;
        }
        Console.WriteLine($"{board.Rows.Length} stock entries, {times.Count} lists, {marked} marks, {clear} non-lists, {details} readable detail screens. Median {times.Order().ElementAt(times.Count / 2)} ms / list.");
        foreach (string issue in failures) Console.Error.WriteLine(issue);
        var afk = Path.Combine(dir, "Transactions-26.png");
        if (File.Exists(afk))
        {
            // The older screenshot is cropped below the tabs. Exercise its real title rows directly.
            var crop = Image(afk);
            var selection = new Band(25, 653, 101, 65, 51, 45, 2);
            var panel = new HudPanel(PanelKind.Missions, new Band(100, 270, -20, -25, 26, 24, 1), selection);
            var kill = new Mission(42, MissionType.Massacre, Pirates, "Group", SystemName, Port, "ANANA BROTHERHOOD", 63, 50000000, now.AddDays(1));
            var stacked = Dock with { Missions = [kill, kill with { Id = 43, Station = "Sei Point" }] };
            int read = 0;
            for (int i = 0; i < 4; i++)
            {
                if (i == 2) continue; // manually painted over, outside the capture requirements
                var box = panel.Visible().Single(r => r.Index == i).Box;
                var title = engine.Read(Lines.Title(crop, panel, i, box), 7, Ocr.Upper);
                var result = Recognition.ReadMission(crop, panel, i, box, title, stacked, engine, now);
                if (result.Decision == Decision.Ambiguous && result.Candidates.Length == 2) read++;
                else Console.WriteLine($"Cropped mission row {i} read {title}");
            }
            Console.WriteLine($"Massacre title crop {read}/3 unmodified complete rows.");
            Check(read == 3, "Massacre titles with mixed stations must remain ambiguous");
        }
        TestTracking(Get, board).GetAwaiter().GetResult();
        TestDetail(Get).GetAwaiter().GetResult();
        Check(details == 5, "Title and destination regions on supplied mission details");
        Check(failures.Count == 0, "Screenshot comparison failed");
    }

    private static async Task TestDetail(Func<string, Pixels> get)
    {
        var state = TestStack(true);
        var original = state.Missions.Single(m => m.Count == 848) with { SourceFaction = "Flat Galaxy Society", Expiry = default };
        var duplicate = original with { Id = 10848, Station = "Sei Point", SourceFaction = "Other Group" };
        state = state with { Missions = [.. state.Missions.Where(m => m.Count is not (848 or 992)), original, duplicate] };
        var list = get("03-40-00");
        var detail = get("03-32-05");
        var selected = PanelLocator.Locate(list)!.Selected.Shape;
        await using var tracker = new Tracking();
        async Task ReadOnce(Pixels frame)
        {
            tracker.Step(frame, state, Preferences.Default, true, true);
            await Task.Delay(170);
            tracker.Step(frame, state, Preferences.Default, true, true);
            Check(tracker.Busy, "No pending recognition task");
            var elapsed = Stopwatch.StartNew();
            while (tracker.Busy && elapsed.ElapsedMilliseconds < 8000)
            {
                await Task.Delay(30);
                tracker.Step(frame, state, Preferences.Default, true, false);
            }
            Check(!tracker.Busy, "Timeout recognizing detail");
        }
        bool SelectedMarked() => tracker.Marks.Any(m => Math.Abs(m.Box.TL.Y - selected.TL.Y) < 3);
        await ReadOnce(list);
        Check(!SelectedMarked(), "Contradictory candidate stations must suppress the selected row");
        await ReadOnce(detail);
        Check(tracker.Marks.Length == 0, "No marks over detail page");
        await ReadOnce(list);
        Check(SelectedMarked(), "The user's detail confirms the ambiguous selection on return");
        tracker.Reset();
        await ReadOnce(list);
        Check(!SelectedMarked(), "An old detail cannot survive panel closure");
    }

    private static async Task TestTracking(Func<string, Pixels> get, StockBoard board)
    {
        var state = TestStack(true);
        var settings = new Preferences(true, true, board);
        var nav = get("00-13-33"); var missions = get("03-37-49"); var next = get("03-37-45");
        var same = get("03-32-49");
        var a = new PanelStamp(missions, PanelLocator.Locate(missions)!);
        Check(a.Similar(new PanelStamp(same, PanelLocator.Locate(same)!)), "Similar layout after a pause");
        Check(!a.Similar(new PanelStamp(next, PanelLocator.Locate(next)!)), "Scroll detection");
        await using var tracker = new Tracking();
        async Task Read(Pixels frame)
        {
            var sw = Stopwatch.StartNew();
            do
            {
                tracker.Step(frame, state, settings, true, true);
                await Task.Delay(20);
            } while (sw.ElapsedMilliseconds < 5000 && (tracker.Marks.Length == 0 || tracker.Busy));
        }
        await Read(nav);
        Check(tracker.Marks.Length == 3, "Asynchronous carrier markings");
        tracker.Step(missions, state, settings, true, true);
        Check(tracker.Marks.Length == 0, "Clear on changing tabs");
        await Task.Delay(70);
        tracker.Step(missions, state, settings, true, true);
        Check(tracker.Busy, "Read launched after stable interval");
        tracker.Step(next, state, settings, true, true);
        Check(tracker.Marks.Length == 0, "Obsolete read cancelled");
        await Read(next);
        Check(tracker.Marks.Length == 4, "Refreshed matching rows");
        tracker.Step(next, state, settings, false, false);
        Check(tracker.Marks.Length == 0, "Undocking clears static frame");
        await Read(missions);
        Check(tracker.Marks.Length == 4, "Reopen list");
        tracker.Step(missions, state, settings with { StationMissions = false }, true, false);
        Check(tracker.Marks.Length == 0, "Disable clears existing marks");
        tracker.Step(nav, state, settings with { CarrierFinder = false }, true, true);
        Check(tracker.Marks.Length == 0 && !tracker.Busy, "Carrier switch disabled");
        tracker.Reset();
        tracker.Step(nav, state, settings, true, true);
        await Task.Delay(55);
        tracker.Step(nav, state, settings, true, true);
        Check(tracker.Busy, "Pending carrier job");
        var noList = get("00-12-49");
        tracker.Step(noList, state, settings, true, true);
        await Task.Delay(250);
        tracker.Step(noList, state, settings, true, false);
        Check(tracker.Marks.Length == 0, "Background carrier progress must not survive panel exit");
    }
}
