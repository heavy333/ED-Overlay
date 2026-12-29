using System.Text.Json;

namespace EDOverlay.Core;

internal enum MissionType { Mining, Massacre }

internal sealed record Mission(long Id, MissionType Type, string Title, string SourceFaction,
    string System, string Station, string Item, int Count, long Reward, DateTimeOffset Expiry,
    int Delivered = 0, bool Ready = false)
{
    internal bool IsHere(GameState game) => game.Docked && Station.Length != 0 && System.Length != 0 &&
        TextKey.System(Station) == TextKey.System(game.Station) && TextKey.System(System) == TextKey.System(game.System);
}

internal sealed record GameState(string System, string Station, bool Docked, bool InSession,
    Mission[] Missions, IReadOnlyDictionary<string, string> Carriers, bool UnknownMining = false, bool UnknownMassacre = false)
{
    internal static readonly GameState Empty = new("", "", false, false, [], new Dictionary<string, string>());
}

internal static class JsonField
{
    internal static string Str(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
    internal static long Num(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt64(out long v) ? v : 0;
    internal static bool Yes(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var b) && b.ValueKind == JsonValueKind.True;
    internal static DateTimeOffset Date(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var d) && d.ValueKind == JsonValueKind.String && d.TryGetDateTimeOffset(out var value) ? value : default;
}

// Single writer. Only detached snapshots cross into the capture and UI threads.
internal sealed class JournalReducer
{
    private sealed class Profile
    {
        public readonly Dictionary<long, Mission> Jobs = [];
        public readonly Dictionary<long, MissionType> Unknown = [];
        public readonly Dictionary<string, string> Carriers = new(StringComparer.Ordinal);
        public string System = "", Station = "";
        public long Address;
        public bool InSession;
        public void SetLocation(JsonElement e, bool dock)
        {
            string system = e.Str("StarSystem");
            long address = e.Num("SystemAddress");
            if (system.Length > 0 && system != System)
            {
                Carriers.Clear();
                System = system;
                Address = address;
            }
            if (address != 0) Address = address;
            Station = dock ? e.Str("StationName") : "";
            InSession = System.Length > 0;
        }
    }

    private readonly Dictionary<string, Profile> profiles = [];
    private Profile? current;
    public long Revision { get; private set; }
    public int InvalidLines { get; private set; }

    internal GameState Snapshot()
    {
        if (current is not { } p) return GameState.Empty;
        return new(p.System, p.Station, p.Station.Length != 0, p.InSession, [.. p.Jobs.Values],
            new Dictionary<string, string>(p.Carriers), p.Unknown.ContainsValue(MissionType.Mining),
            p.Unknown.ContainsValue(MissionType.Massacre));
    }

    internal void Apply(ReadOnlySpan<byte> line)
    {
        // Most historical records are scans, chat or loadouts. Skip them without retaining any fields.
        if (line.Length < 3) return;
        try
        {
            if (line.StartsWith("\uFEFF"u8)) line = line[3..];
            var reader = new Utf8JsonReader(line);
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals("event"u8)) continue;
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return;
                var type = reader.GetString()!;
                if (type is not ("Commander" or "LoadGame" or "Location" or "Docked" or "Undocked" or
                    "FSDJump" or "CarrierJump" or "Shutdown" or "Died" or "Fileheader" or "Missions" or
                    "MissionAccepted" or "MissionRedirected" or "MissionCompleted" or "MissionFailed" or
                    "MissionAbandoned" or "CargoDepot" or "FSSSignalDiscovered" or "StartJump" or "ClearSavedGame")) return;
                if (type == "FSSSignalDiscovered" && line.IndexOf("FleetCarrier"u8) < 0 && line.IndexOf("IsStation"u8) < 0) return;
                using var doc = JsonDocument.Parse(line.ToArray());
                Handle(type, doc.RootElement);
                return;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            InvalidLines++;
        }
    }

    private void Handle(string type, JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return;
        if (type == "Fileheader" && e.Num("part") <= 1) { current = null; Revision++; return; }
        if (type is "Commander" or "LoadGame")
        {
            var key = e.Str("FID");
            if (key.Length == 0) key = e.Str(type == "Commander" ? "Name" : "Commander");
            if (key.Length == 0) return;
            if (!profiles.TryGetValue(key, out var profile)) profiles[key] = profile = new();
            current = profile;
            current.InSession = false;
            current.Station = "";
            Revision++;
            return;
        }
        if (current is not { } p) return;
        long id = e.Num("MissionID");
        switch (type)
        {
            case "ClearSavedGame":
                p.Jobs.Clear(); p.Unknown.Clear(); p.Carriers.Clear(); p.InSession = false; p.Station = ""; break;
            case "Shutdown" or "Died":
                p.InSession = false; p.Station = ""; break;
            case "StartJump":
                if (e.Str("JumpType") != "Hyperspace") return;
                p.InSession = false; p.Station = ""; break;
            case "Location" or "FSDJump" or "CarrierJump" or "Docked":
                p.SetLocation(e, type == "Docked" || e.Yes("Docked")); break;
            case "Undocked":
                p.Station = ""; break;
            case "FSSSignalDiscovered":
                if (p.Address == 0 || p.Address != e.Num("SystemAddress") ||
                    (e.Str("SignalType") != "FleetCarrier" && !e.Yes("IsStation"))) return;
                var signal = TextKey.Normalize(e.Str("SignalName")).Trim();
                if (signal.Length < 9 || !Stock.ValidId(signal[^7..]) || signal[^8] != ' ') return;
                string call = signal[^7..], name = signal[..^8].Trim();
                if (p.Carriers.GetValueOrDefault(call) == name) return;
                p.Carriers[call] = name;
                break;
            case "Missions":
                if (!e.TryGetProperty("Active", out var a) || a.ValueKind != JsonValueKind.Array) return;
                var keep = new HashSet<long>();
                p.Unknown.Clear();
                foreach (string list in new[] { "Active", "Complete" })
                {
                    if (!e.TryGetProperty(list, out var values) || values.ValueKind != JsonValueKind.Array) continue;
                    foreach (var m in values.EnumerateArray())
                    {
                        if (m.ValueKind != JsonValueKind.Object) continue;
                        long key = m.Num("MissionID");
                        keep.Add(key);
                        if (p.Jobs.TryGetValue(key, out var existing))
                        {
                            if (list == "Complete") p.Jobs[key] = existing with { Ready = true };
                        }
                        else if (Kind(m.Str("Name")) is { } kind) p.Unknown[key] = kind;
                    }
                }
                foreach (var gone in p.Jobs.Keys.Where(k => !keep.Contains(k)).ToArray()) p.Jobs.Remove(gone);
                break;
            case "MissionAccepted":
                if (id <= 0 || Kind(e.Str("Name")) is not { } job) return;
                bool mining = job == MissionType.Mining;
                // Massacre DestinationStation is a target-side facility. Rewards are collected at the issuer.
                string destSystem = mining && e.Str("DestinationSystem") is { Length: > 0 } dst ? dst : p.System;
                string station = mining && e.Str("DestinationStation") is { Length: > 0 } port ? port : p.Station;
                string item = mining ? e.Str("Commodity_Localised") : e.Str("TargetFaction");
                if (mining && item.Length == 0) item = e.Str("Commodity").Trim('$', ';').Replace("_Name", "", StringComparison.OrdinalIgnoreCase);
                p.Jobs[id] = new(id, job, e.Str("LocalisedName"), e.Str("Faction"), destSystem, station,
                    item.ToUpperInvariant(), (int)e.Num(mining ? "Count" : "KillCount"), e.Num("Reward"), e.Date("Expiry"));
                p.Unknown.Remove(id);
                break;
            case "MissionRedirected":
                if (!p.Jobs.TryGetValue(id, out var old) || old.Type != MissionType.Mining) return;
                p.Jobs[id] = old with
                {
                    Station = e.Str("NewDestinationStation"),
                    System = e.Str("NewDestinationSystem") is { Length: > 0 } redirect ? redirect : old.System
                };
                break;
            case "CargoDepot":
                if (!p.Jobs.TryGetValue(id, out var cargo) || cargo.Type != MissionType.Mining ||
                    !e.TryGetProperty("ItemsDelivered", out _)) return;
                int delivered = (int)e.Num("ItemsDelivered");
                if (delivered < 0 || delivered > cargo.Count) return;
                p.Jobs[id] = cargo with { Delivered = delivered, Ready = cargo.Count > 0 && delivered == cargo.Count };
                break;
            case "MissionFailed" or "MissionAbandoned" or "MissionCompleted":
                p.Jobs.Remove(id); p.Unknown.Remove(id); break;
            default: return;
        }
        Revision++;
    }

    private static MissionType? Kind(string name) =>
        name.StartsWith("Mission_Mining", StringComparison.OrdinalIgnoreCase) ? MissionType.Mining :
        name.StartsWith("Mission_Massacre", StringComparison.OrdinalIgnoreCase) ? MissionType.Massacre : null;
}
