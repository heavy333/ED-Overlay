using EDOverlay.Core;
using EDOverlay.Vision;

namespace EDOverlay.Tests;

internal static partial class Program
{
    private const string SystemName = "COL 285 SECTOR VF-E C12-5";
    private const string Port = "Bismarck Legacy";
    private const string Pirates = "Kill Anana Brotherhood faction Pirates";
    // Sample amounts only. The in-game callsigns also exercise the optional local OCR replays.
    private const string StockText = """
        ## COL 285 SECTOR VF-E C12-5
        BISMARCK LEGACY
        Gallite x 12,345 Tons - **P.T.N. N PLUS ONE (B6T-60Q)**
        Indite x 1,234 Tons - P.T.N. MONEY PRINTER (W3H-46J)
        Indite x 20,000 Tons - PTN USER TERROR (N8M-BVV)
        SEI POINT
        Gallite x 100 Tons - P.T.N. RACE CONDITION (B3B-26K) - LOW STOCK
        Carrier stocks last checked 5 minutes ago
        """;

    private static readonly GameState Dock = new(SystemName, Port, true, true, [], new Dictionary<string, string>
    {
        ["B3B-26T"] = "P.T.N. EXTERNAL BACKUP",
        ["B3B-26K"] = "P.T.N. RACE CONDITION",
        ["B6T-60Q"] = "P.T.N. N PLUS ONE",
        ["N8M-BVV"] = "PTN USER TERROR",
        ["W3H-46J"] = "P.T.N. MONEY PRINTER"
    });

    private static void CoreTests()
    {
        using (var engine = new Ocr())
        {
            Check(Ocr.Version.StartsWith("5.5.6", StringComparison.Ordinal), "Incorrect version of Tesseract");
            Check(!engine.IsInvalid && engine.Read(new Gray(300, 90), 11).Trim() == "", "Bundled English OCR failed");
        }
        Check(PanelLocator.Locate(new Pixels(800, 600, new byte[800 * 600 * 4])) == null, "Blank window was recognized");
        var root = Directory.CreateTempSubdirectory("EDOverlay-tests-");
        try
        {
            StockTests(root.FullName);
            RowContinuity();
            MissionTests();
            JournalTests(root.FullName);
        }
        finally { root.Delete(true); }
    }

    private static void StockTests(string directory)
    {
        var time = DateTimeOffset.UtcNow;
        StockBoard Parse(string input, string fallback = "") => Stock.Parse(input, fallback, Dock.Carriers, time);
        Check(Parse("Gold \u00D7 21 tons \u2014 Example (AAA-123)", "Sol").Rows is [{ Tonnes: 21 }],
            "Punctuation in copied stock lists");
        var board = Parse(StockText);
        Check(board.Rows.Length == 4 && board.IsFor(SystemName.ToLowerInvariant()), "System heading and stock listings");
        Check(board.Rows[0].Tonnes == 12345 && board.Rows[1].Tonnes == 1234 && board.Checked == "5 MINUTES AGO", "Quantity and board freshness");
        string? Find(string title) => Stock.Label(title, board, Dock, time);
        Check(Find("< P.T.N. N PLUS ONE b6t-60q >") == "GALLITE", "Highlighted navigation row");
        Check(Find("W3H-46J") == "INDITE" && Find("N8M-BVV") == "INDITE", "Multiple suppliers");
        Check(Find("P.T.N. MONEY PRINTER W3H-4 6J") == "INDITE", "OCR word gap inside exact callsign");
        Check(Find("W3H-4 6J B6T-6 0Q") == null && Find("W3H-4 6") == null, "Ambiguous or incomplete words");
        Check(Find("B3B-26K") == "GALLITE", "Low positive stock");
        Check(Find("P.T.N. EXTERNAL BACKUP B3B-26T") == null, "Near-identical callsign");
        Check(Find("P.T.N. EXTERNAL BACKUP B3B-26K") == null, "Conflicting journal name");
        Check(Find("P.T.N. N PLUS ONE B6T-6OQ") == null, "No visually similar ID guessing");
        Check(Find("P.T.N. BERTRANDITE") == null && Find("B6T-60Q B3B-26K") == null, "No name or ambiguous ID fallback");
        Check(Stock.Label("N8M-BVV", board, Dock with { System = "Sol" }, time) == null, "Wrong system");
        Check(Stock.Label("N8M-BVV", board, Dock, time.AddDays(1)) == null, "Expired board");
        Check(Stock.Label("N8M-BVV", board, Dock, time.AddMinutes(-3)) == null, "Future import");
        string one = "Gold x 21 tonnes - Example (AAA-123)";
        Check(Parse(one).Rows.Length == 0 && Parse(one, "Sol").IsFor("SOL"), "Headerless board uses known system only");
        Check(Parse("System: Sol\n" + one).Rows.Length == 1, "Explicit named system");
        Check(Parse(StockText + "\nSystem: Sol\n" + one).Rows.Length == 0, "Mixed systems");
        Check(Parse(one + "\n" + one, "Sol").Rows.Length == 1, "Repeated input");
        Check(Parse(one + "\n" + one.Replace("21", "24"), "Sol").Rows.Length == 0, "Conflicting quantities");
        Check(Parse(one.Replace("21", "25001"), "Sol").Rows.Length == 0, "Impossible quantity");
        Check(Parse("Gold - 69.5k\nABC-123\n" + new string('A', Stock.MaxCharacters), "Sol").Rows.Length == 0, "Non-board data");
        Check(Parse("Indite x 203 Tons - Incomplete (BBB-", "Sol").Rows.Length == 0, "Cropped row");
        var zero = Parse(one.Replace("21", "0"), SystemName);
        Check(zero.Rows.Length == 1 && Stock.Label("AAA-123", zero, Dock, time) == null, "Zero stock clears old availability");
        var several = Parse(one + "\n" + one.Replace("Gold", "Silver"), SystemName);
        Check(Stock.Label("AAA-123", several, Dock, time) == "GOLD / SILVER", "Combined cargo in one row");
        var store = new PreferenceStore(directory);
        Check(store.Load() == Preferences.Default, "New install defaults");
        const string personal = """
            System: Sol
            Tritium x 500 t - Wayfarer (ABC-123)
            Water Purifiers x 1,200 t - Horizon (XYZ-789)
            Meta-Alloys x 8 t - Wayfarer (ABC-123)
            """;
        var custom = Parse(personal);
        var sol = Dock with { System = "Sol" };
        Check(custom.Rows.Length == 3 && custom.IsFor("SOL"), "Personal carrier list with no group identifier");
        Check(Stock.Label("Wayfarer ABC-123", custom, sol, time) == "TRITIUM / META-ALLOYS", "Custom cargo and hyphenated label");
        Check(Stock.Label("Horizon XYZ-789", custom, sol, time) == "WATER PURIFIERS" && custom.Rows[1].Tonnes == 1200, "Multi-word cargo");
        Check(Stock.Label("Horizon XYZ-789", custom, Dock, time) == null, "Custom lists respect the system");
        Check(Stock.Parse(personal, "", sol.Carriers, time, true).Rows.SequenceEqual(custom.Rows), "Structured text from OCR");
        Check(Parse("Tritium x 42 t - Wayfarer (ABC-123)", "Sol").Rows.Length == 1, "Custom list with journal fallback");
        Check(Parse("Tritium 42 Wayfarer ABC-123", "Sol").Rows.Length == 0, "Arbitrary chat should not be a stock entry");
        Check(Parse("Tritium x 50 t - Wayfarer (ABC-123) (XYZ-789)", "Sol").Rows.Length == 0, "Reject ambiguous custom IDs");
        Check(Parse("Tritium x 25001 t - Wayfarer (ABC-123)", "Sol").Rows.Length == 0, "Custom quantities are bounded");
        Check(Parse("Tritium x 0 t - Wayfarer (ABC-123)", "Sol").Rows is [{ Tonnes: 0 }], "Custom zero stock clears a listing");
        Check(!Stock.ValidCargo("GOLD\nSILVER") && !Stock.ValidCargo(new string('A', 33)), "One safe, bounded cargo label");
        Check(store.Save(new(true, true, custom)) && store.Load().Stock.Rows.SequenceEqual(custom.Rows), "Custom list survives a restart");
        Check(Parse("Silver: 30 tonnes | Horizon [XYZ-789] - LOW STOCK", "Sol").Rows.Length == 1, "Existing loose mining board format");
        Check(store.Save(new(false, true, board)), "Persisted settings");
        var restored = store.Load();
        Check(!restored.CarrierFinder && restored.StationMissions && restored.Stock.Rows.SequenceEqual(board.Rows), "Settings restore");
        Check(store.Save(new(false, false, board with { Imported = time.AddDays(-2) })) &&
            store.Load() is { CarrierFinder: false, StationMissions: false, Stock.Rows.Length: 0 }, "Expired saved listings");
        File.WriteAllText(Path.Combine(directory, "preferences.json"), "{bad}");
        Check(store.Load() == Preferences.Default, "Bad settings recovery");
    }

    private static void MissionTests()
    {
        var now = DateTimeOffset.UtcNow;
        var a = new Mission(11, MissionType.Mining, "Mine 684 units of Bertrandite", "A Group", SystemName, Port, "BERTRANDITE", 684, 50000000, now.AddDays(6));
        var b = a with { Id = 12, Station = "Sei Point", Expiry = now.AddDays(6).AddMinutes(3) };
        var c = new Mission(13, MissionType.Massacre, Pirates, "Union of Stars", SystemName, Port, "ANANA BROTHERHOOD", 48, 31234567, now.AddHours(5));
        var d = c with { Id = 14, Station = "Sei Point", SourceFaction = "Reform Group", Reward = 34321000, Expiry = now.AddHours(7) };
        var g = Dock with { Missions = [a, c] };
        Decision Match(string title, GameState? state = null, string? time = null) => MissionMatching.Check(title, state ?? g, now, time).Decision;
        Check(Match(a.Title) == Decision.Here && Match(Pirates) == Decision.Here, "Station accepts mining and massacre");
        Check(Match(a.Title, g with { Docked = false }) == Decision.NoEvidence, "No in-flight mission marks");
        Check(Match(a.Title, g with { System = "Sol" }) == Decision.OtherStation, "Station with same name in another system");
        Check(Match("Mine 648 units of Bertrandite") == Decision.NoEvidence, "Missing quantity");
        Check(Match("Mine 684 units of Indite") == Decision.NoEvidence, "Wrong material");
        Check(Match(Pirates, g with { UnknownMassacre = true }) == Decision.NoEvidence, "Unknown mission history");
        Check(Match(a.Title, g with { UnknownMining = true }) == Decision.NoEvidence, "Unknown mining mission");
        Check(Match(a.Title, g with { Missions = [a, b] }) == Decision.Ambiguous, "Conflicting equal mining jobs");
        Check(MissionMatching.CheckCounter("Mine 884 units of Bertrandite", "0 / 684", g, now).Decision == Decision.Here, "Independent counter");
        Check(MissionMatching.CheckCounter("Mine 884 units of Bertrandite", "684", g, now).Decision == Decision.NoEvidence, "No partial counter");
        g = g with { Missions = [c, d] };
        Check(Match(Pirates, g, "COMPLETE") == Decision.Ambiguous, "Unknown return station stays unmarked");
        Check(Match(Pirates, g, "4H 59MIN") == Decision.Here, "Unique visible timer");
        Check(Match(Pirates, g, "6H 59MIN") == Decision.OtherStation, "Timer identifies different station");
        Check(Match(Pirates, g, "3H 59MIN") == Decision.NoEvidence, "Contradictory countdown");
        Check(Match(Pirates, g with { Missions = [c, d with { Station = Port }] }) == Decision.Here, "Both identical jobs return here");
        Check(Match(Pirates, g with { Missions = [c, d with { Expiry = c.Expiry }] }, "5H 0MIN") == Decision.Ambiguous, "Identical timers");
        Decision Detail(string extra) => MissionMatching.Detail(Pirates + "\n" + extra, [c, d], g).Decision;
        Check(Detail("MISSION PROVIDER\nUnion of Stars") == Decision.Here, "Confirmed issuer");
        Check(Detail("Reward 31,234,567 CR") == Decision.Here, "Confirmed reward");
        Check(Detail("Return to Sei Point") == Decision.OtherStation, "Other hand-in station");
        Check(Detail("MISSION PROVIDER Union of Stars\nReturn to Sei Point") == Decision.NoEvidence, "Conflicting detail evidence");
        Check(Detail("REWARD 30,999,999 CR") == Decision.NoEvidence, "Unmatched detail evidence");
        Check(MissionMatching.Detail("Some unrelated mission\nReturn to Bismarck Legacy", [c, d], g).Decision == Decision.NoEvidence,
              "Unrelated detail");
    }

    private static void JournalTests(string directory)
    {
        var path = Path.Combine(directory, "Journal.2026-01-01T120000.01.log");
        var status = Path.Combine(directory, "Status.json");
        var tail = new JournalTail(directory);
        Check(!tail.Poll() && !PanelStatus.Read(directory).Open, "Wait for missing game");
        File.WriteAllText(status, """{"GuiFocus":2,"Flags":1}""");
        Check(PanelStatus.Read(directory) == new PanelStatus(true, true), "External panel and docked flags");
        File.WriteAllText(status, """{"GuiFocus":1,"Flags":0}""");
        Check(!PanelStatus.Read(directory).Open, "Wrong panel");
        File.WriteAllText(status, "{");
        Check(!PanelStatus.Read(directory).Open, "Incomplete status is closed");
        void Append(string json) => File.AppendAllText(path, json + "\r\n");
        Append("""
            {"event":"Fileheader","part":1}
            {"event":"Commander","FID":"one"}
            {"event":"LoadGame","FID":"one"}
            {"event":"Location","Docked":true,"StarSystem":"Sol","StationName":"Port A","SystemAddress":100}
            {"event":"FSSSignalDiscovered","SignalType":"FleetCarrier","SystemAddress":100,"SignalName":"One AAA-123"}
            {"event":"FSSSignalDiscovered","SignalType":"FleetCarrier","SystemAddress":200,"SignalName":"Other BBB-456"}
            {"event":"MissionAccepted","MissionID":10,"Name":"Mission_MiningWing","LocalisedName":"Mine 732 units of Bertrandite","Count":732,"Commodity_Localised":"Bertrandite","DestinationStation":"Port A","DestinationSystem":"Sol"}
            {"event":"MissionAccepted","MissionID":11,"Name":"Mission_MassacreWing","LocalisedName":"Kill Anana Brotherhood faction Pirates","TargetFaction":"Anana Brotherhood","KillCount":48,"DestinationStation":"Target base","DestinationSystem":"Enemy system"}
            {"event":"CargoDepot","MissionID":10,"ItemsDelivered":384}
            """);
        Check(tail.Poll() && tail.Game.Missions.Length == 2 && !tail.Poll(), "Initial history read and idle poll");
        Check(tail.Game.Missions.All(m => m.IsHere(tail.Game)) && tail.Game.Missions.Single(m => m.Id == 11).Count == 48,
              "Massacre issuer overrides target-side facility");
        Check(tail.Game.Carriers.Count == 1 && tail.Game.Carriers.ContainsKey("AAA-123"), "Carriers limited to present system");
        Check(tail.Game.Missions.Single(m => m.Id == 10) is { Delivered: 384, Ready: false }, "Partial delivery");
        File.AppendAllText(path, """{"event":"CargoDepot","MissionID":10,"ItemsDelivered":""");
        Check(!tail.Poll(), "Partial record waits for line ending");
        Append("732}");
        Check(tail.Poll() && tail.Game.Missions.Single(m => m.Id == 10) is { Delivered: 732, Ready: true }, "Delivered stack retained before payout");
        Append("""
            {"event":"Shutdown"}
            {"event":"Commander","FID":"two"}
            {"event":"Location","Docked":true,"StarSystem":"Sol","StationName":"Port A"}
            """);
        Check(tail.Poll() && tail.Game.Missions.Length == 0 && tail.Game.Carriers.Count == 0, "Commander separation");
        path = Path.Combine(directory, "Journal.2026-01-02T000000.01.log");
        Append("""
            {"event":"Fileheader","part":1}
            {"event":"LoadGame","FID":"one"}
            {"event":"Missions","Active":[{"MissionID":11,"Name":"Mission_MassacreWing"},{"MissionID":99,"Name":"Mission_MassacreWing"}],"Complete":[{"MissionID":10,"Name":"Mission_MiningWing"}]}
            {"event":"Location","Docked":true,"StarSystem":"Sol","StationName":"Port A","SystemAddress":100}
            """);
        Check(tail.Poll() && tail.Game.Missions.Length == 2 && tail.Game.Missions.Any(m => m.Ready) && tail.Game.UnknownMassacre,
              "Rotation, relog and incomplete history");
        Append("""
            {"event":"MissionCompleted","MissionID":10}
            {"event":"MissionFailed","MissionID":99}
            {INVALID}
            {"event":"Undocked"}
            """);
        Check(tail.Poll() && !tail.Game.Docked && tail.Game.Missions.Single().Id == 11 && !tail.Game.UnknownMassacre &&
              tail.InvalidLines == 1, "Claim and malformed record recovery");
        Append("""
            {"event":"MissionAbandoned","MissionID":11}
            {"event":"FSDJump","StarSystem":"Other","SystemAddress":200}
            """);
        Check(tail.Poll() && tail.Game.Missions.Length == 0 && tail.Game.Carriers.Count == 0, "Jump clears ship signals");
        Append("""{"event":"Shutdown"}""");
        Check(tail.Poll() && !tail.Game.InSession, "Shutdown");
        File.WriteAllText(path, """{"event":"Fileheader","part":1}""" + "\n");
        Check(tail.Poll() && tail.Game == GameState.Empty, "Truncation rebuild");
    }
}
