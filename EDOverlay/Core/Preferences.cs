using System.Text.Json;

namespace EDOverlay.Core;

internal sealed record Preferences(bool CarrierFinder, bool StationMissions, StockBoard Stock)
{
    internal static readonly Preferences Default = new(true, true, StockBoard.Empty);
}

internal sealed class PreferenceStore(string folder)
{
    private readonly string path = Path.Combine(folder, "preferences.json");
    internal Preferences Load()
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 256 * 1024) return Preferences.Default;
            var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(path));
            if (p == null) return Preferences.Default;
            var stock = p.Stock;
            if (stock is not { Rows.Length: <= 256, System.Length: > 0 and <= 96 } || stock.Stale(DateTimeOffset.UtcNow) ||
                stock.Rows.Any(x => x is not { Callsign.Length: 7, Name.Length: > 0 and <= 55, Commodity.Length: > 0 and <= 32, Tonnes: >= 0 and <= 25000 }
                                 || !Stock.ValidId(x.Callsign) ||
                                 !Stock.ValidCargo(x.Commodity)))
                return p with { Stock = StockBoard.Empty };
            return p;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { return Preferences.Default; }
    }

    internal bool Save(Preferences value)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string next = path + ".new";
            File.WriteAllBytes(next, JsonSerializer.SerializeToUtf8Bytes(value));
            File.Move(next, path, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return false; }
    }
}
