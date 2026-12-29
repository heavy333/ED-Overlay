namespace EDOverlay.Core;

internal sealed record Listing(string Callsign, string Name, string Commodity, int Tonnes);
internal sealed record StockBoard(string System, DateTimeOffset Imported, Listing[] Rows, string? Checked = null)
{
    internal static readonly StockBoard Empty = new("", default, []);
    public bool IsFor(string system) => system.Length > 0 && TextKey.System(System) == TextKey.System(system);
    public bool Stale(DateTimeOffset now) => Imported > now.AddMinutes(2) || now - Imported >= TimeSpan.FromHours(24);
}

internal static class TextKey
{
    internal static string System(string text) => Regex.Replace(text.Trim().ToUpperInvariant(), @"\s+", " ");
    internal static string Words(string text) => Regex.Replace(text.ToUpperInvariant(), @"[^A-Z0-9]+", " ").Trim();
    internal static string Compact(string text) => Regex.Replace(text.ToUpperInvariant(), "[^A-Z0-9]", "");
    internal static string CarrierName(string name) => Compact(name);
    internal static string Normalize(string input) => input.Normalize(NormalizationForm.FormKC).ToUpperInvariant()
        .Replace('\u2013', '-').Replace('\u2014', '-').Replace('\u2212', '-').Replace('\u2011', '-').Replace('\u2010', '-')
        .Replace('\u00D7', 'X').Replace('\u200B', ' ').Replace('\u00A0', ' ');
}

internal static class Stock
{
    internal const int MaxCharacters = 128 * 1024;
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;
    private const string Cargo = @"[A-Z][A-Z0-9 .&'/-]{0,30}[A-Z0-9]";
    private const string Amount = @"(?<qty>\d{1,3}(?:[ ,\.]\d{3}){1,2}|\d{1,8})\s*(?:TONNES?|TONS?|T)";
    private const string Identifier = @"(?<id>[0-9A-Z]{3}\s*-\s*[0-9A-Z]{3})";
    private static readonly Regex CargoName = new(@"\A" + Cargo + @"\z", Options);
    // A structured row lets a player supply any cargo label without relying on a
    // particular carrier group. Require the delimiters to avoid marking chat text.
    private static readonly Regex ListRow = new(
        @"^(?<item>" + Cargo + @")\s+X\s+" + Amount + @"\s*-\s*(?<name>[^()]{2,55}?)\s*\(\s*" +
        Identifier + @"\s*\)(?:\s*-\s*LOW STOCK)?$", Options, TimeSpan.FromMilliseconds(100));
    // Existing mining boards allow looser punctuation and extra text from OCR.
    private static readonly Regex BoardRow = new(
        @"(?<![A-Z])(?<item>BERTRANDITE|GALLITE|GOLD|INDITE|SILVER)\s*[X:]?\s*" + Amount +
        @"\s*[-:|]?\s*(?<name>.{1,70}?)\s*[\[({<]?\s*" + Identifier + @"(?![0-9A-Z])",
        Options, TimeSpan.FromMilliseconds(100));
    private static readonly Regex SystemTitle = new(
        @"^(?:SYSTEM\s*[:\-]\s*)?(?<system>[A-Z0-9][A-Z0-9 .+'-]{0,60}\s[A-Z]{2}-[A-Z]\s[A-H]\d{1,4}(?:-\d{1,6})?)\s*$", Options);
    private static readonly Regex CheckTime = new(
        @"(?:STOCKS? (?:LAST )?CHECKED|AS OF)\s+(?<when>(?:\d{1,3}\s+(?:MINUTES?|SECONDS?|HOURS?) AGO|<T:\d+:[A-Z]>))", Options);
    private static readonly Regex Call = new(@"(?<![A-Z0-9])(?<id>[A-Z0-9]{3}\s*-\s*[A-Z0-9]{3})(?![A-Z0-9])", Options);
    // HUD OCR sometimes inserts a word gap next to narrow glyphs such as 1.
    // Require every character of the 3-3 callsign, including the separator.
    private static readonly Regex PrintedCall = new(
        @"(?<![A-Z0-9])(?<id>[A-Z0-9](?: *[A-Z0-9]){2} *-(?: *[A-Z0-9]){3})(?![A-Z0-9])", Options);
    public static bool ValidId(string id) => id.Length == 7 && Call.IsMatch(id);
    internal static bool ValidCargo(string item) => CargoName.IsMatch(item);
    public static string FindId(string raw)
    {
        var match = Call.Matches(raw);
        return match.Count == 1 ? Regex.Replace(match[0].Groups["id"].Value, @"\s", "") : "";
    }

    // Never repair a callsign using the name. The same carrier name can be reused.
    // A known name indicating a different carrier is grounds for rejecting an OCR read.
    private static bool Contradicted(string id, string name, IReadOnlyDictionary<string, string> carriers)
    {
        if (carriers.Count == 0) return false;
        string key = TextKey.CarrierName(name);
        return key.Length >= 6 &&
               (!carriers.TryGetValue(id, out var actual) || key != TextKey.CarrierName(actual)) &&
               carriers.Values.Any(value => key == TextKey.CarrierName(value));
    }

    internal static StockBoard Parse(string input, string fallbackSystem, IReadOnlyDictionary<string, string> carriers,
                                     DateTimeOffset now, bool fromImage = false)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > MaxCharacters) return StockBoard.Empty;
        var normalized = TextKey.Normalize(input).Replace("*", "").Replace("\u0060", "").Replace("\r", "");
        var listings = new Dictionary<(string, string), Listing>();
        var conflicts = new HashSet<(string, string)>();
        var systems = new HashSet<string>();
        var check = CheckTime.Match(normalized);
        foreach (var raw in normalized.Split('\n'))
        {
            var line = raw.Trim(' ', '\t', '#', '>', '|', '\u2022');
            if (line.Length == 0 || line.Length > 1024) continue;
            var heading = SystemTitle.Match(line);
            if (heading.Success) { systems.Add(TextKey.System(heading.Groups["system"].Value)); continue; }
            if (Regex.IsMatch(line, @"^SYSTEM\s*:\s*[\w .+'-]{2,64}$"))
            {
                systems.Add(TextKey.System(line[(line.IndexOf(':') + 1)..]));
                continue;
            }
            var m = ListRow.Match(line);
            if (!m.Success)
            {
                var matches = BoardRow.Matches(line);
                if (matches.Count != 1) continue;
                m = matches[0];
            }
            if (Call.Matches(line).Count != 1) continue;
            var item = Regex.Replace(m.Groups["item"].Value, " +", " ");
            var name = m.Groups["name"].Value.Trim(' ', '-', '|', '(', '[', '<', '#', ':');
            if (name.Length is < 2 or > 55 || name.Contains("TONS ") || name.Contains('(')) continue;
            if (!int.TryParse(Regex.Replace(m.Groups["qty"].Value, @"\D", ""), out int count) || count > 25000) continue;
            var id = Regex.Replace(m.Groups["id"].Value, @"\s", "");
            if (fromImage && Contradicted(id, name, carriers)) continue;
            var key = (id, item);
            if (listings.TryGetValue(key, out var prev) && (prev.Tonnes != count || TextKey.CarrierName(prev.Name) != TextKey.CarrierName(name)))
                conflicts.Add(key);
            listings[key] = new(id, name, item, count);
        }
        if (systems.Count > 1 || listings.Count > 256) return StockBoard.Empty;
        var system = systems.SingleOrDefault() ?? TextKey.System(fallbackSystem);
        if (system.Length == 0) return StockBoard.Empty;
        var rows = listings.Where(x => !conflicts.Contains(x.Key)).Select(x => x.Value).ToArray();
        return new(system, now, rows, check.Success ? check.Groups["when"].Value : null);
    }

    internal static string? Label(string raw, StockBoard board, GameState game, DateTimeOffset now)
    {
        if (board.Rows.Length == 0 || !board.IsFor(game.System) || board.Stale(now)) return null;
        var text = TextKey.Normalize(raw);
        var matches = PrintedCall.Matches(text);
        if (matches.Count != 1) return null;
        var id = matches[0].Value.Replace(" ", "");
        if (!board.Rows.Any(x => x.Callsign == id)) return null;
        var idStart = matches[0].Index;
        var readName = text[..idStart].Trim(' ', '<', '>', '[', ']', '\u00AB', '\u00BB', '(', ')', '|');
        if (Contradicted(id, readName, game.Carriers)) return null;
        var goods = board.Rows.Where(x => x.Callsign == id && x.Tonnes > 0)
                              .Select(x => x.Commodity).Distinct().ToArray();
        return goods.Length == 0 ? null : string.Join(" / ", goods);
    }
}
