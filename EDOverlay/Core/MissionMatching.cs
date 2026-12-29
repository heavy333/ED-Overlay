namespace EDOverlay.Core;

internal enum Decision { NoEvidence, OtherStation, Ambiguous, Here }

internal readonly record struct MissionMatch(Decision Decision, Mission[] Candidates)
{
    internal static readonly MissionMatch None = new(Decision.NoEvidence, []);
}

internal static class MissionMatching
{
    private static readonly Regex MineralPattern = new(
        @"(?<!\d)(?<qty>[0-9]{1,5})\s*UN[I1LT]TS?\s+O[FPE]\s+(?<item>[A-Z]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static MissionMatch Check(string raw, GameState game, DateTimeOffset now, string? time = null)
    {
        if (!game.Docked || string.IsNullOrWhiteSpace(raw)) return MissionMatch.None;
        string title = TextKey.Words(TextKey.Normalize(raw).Replace(",", ""));
        var parsed = MineralPattern.Match(title);
        Mission[] jobs;
        if (parsed.Success)
        {
            if (game.UnknownMining || !title.StartsWith("MIN", StringComparison.Ordinal) ||
                !int.TryParse(parsed.Groups["qty"].Value, out int count) || count <= 0) return MissionMatch.None;
            var mineral = parsed.Groups["item"].Value;
            jobs = game.Missions.Where(m => m.Type == MissionType.Mining && m.Count == count &&
                SameMineral(m.Item, mineral)).ToArray();
        }
        else
        {
            if (game.UnknownMassacre || title.Length < 12) return MissionMatch.None;
            // Keep identical massacre titles together. A completed mission often replaces
            // the countdown with COMPLETE. Screen order is never used to break such ties.
            jobs = game.Missions.Where(m => m.Type == MissionType.Massacre && m.Title.Length > 0 &&
                TextKey.Compact(m.Title) == TextKey.Compact(title)).ToArray();
        }
        if (jobs.Length == 0) return MissionMatch.None;
        if (jobs.Length > 1 && time != null && jobs.All(m => m.Expiry != default) && TryCountdown(time, out var duration))
        {
            var possible = jobs.Where(m => Math.Abs((m.Expiry - now - duration).TotalSeconds) < 90).ToArray();
            if (possible.Length == 0) return MissionMatch.None;
            jobs = possible;
        }
        return Decide(jobs, game);
    }

    private static bool SameMineral(string journal, string read)
    {
        if (journal == read) return true;
        // A single imperfect letter in a long name is only considered with an exact unit count.
        if (read.Length < 6 || read.Length != journal.Length) return false;
        int errors = 0;
        for (int i = 0; i < read.Length; i++) if (journal[i] != read[i]) errors++;
        return errors == 1;
    }

    internal static MissionMatch CheckCounter(string title, string progress, GameState game, DateTimeOffset now)
    {
        // A second reading can resolve a broken digit in the selected row. Require the exact
        // mineral and a complete denominator. The numerator may include the progress bar.
        var denom = Regex.Match(progress, @"\/\s*(\d{2,5})\s*$");
        var text = TextKey.Words(title);
        var item = MineralPattern.Match(text);
        if (!denom.Success || !item.Success || !text.StartsWith("MIN", StringComparison.Ordinal) ||
            !game.Missions.Any(m => m.Type == MissionType.Mining && m.Item == item.Groups["item"].Value))
            return MissionMatch.None;
        var read = item.Groups["qty"];
        return Check(text[..read.Index] + denom.Groups[1].Value + text[(read.Index + read.Length)..], game, now);
    }

    private static MissionMatch Decide(Mission[] jobs, GameState game)
    {
        if (jobs.Length == 0) return MissionMatch.None;
        int here = jobs.Count(m => m.IsHere(game));
        return new(here == 0 ? Decision.OtherStation : here == jobs.Length ? Decision.Here : Decision.Ambiguous, jobs);
    }

    internal static bool TryCountdown(string text, out TimeSpan time)
    {
        time = default;
        string compact = TextKey.Compact(text);
        var match = Regex.Match(compact, @"^(?:(?<day>\d{1,2})D)?(?:(?<hour>\d{1,2})H)?(?<min>\d{1,2})MIN$");
        if (!match.Success) return false;
        int.TryParse(match.Groups["day"].Value, out int d);
        int.TryParse(match.Groups["hour"].Value, out int h);
        int.TryParse(match.Groups["min"].Value, out int m);
        if (h >= 24 || m >= 60) return false;
        time = new TimeSpan(d, h, m, 0);
        return true;
    }

    // A detail screen can supply an issuer, reward or hand-in station that the list omits.
    // Unknown or contradictory evidence never resolves a row.
    internal static MissionMatch Detail(string read, Mission[] candidates, GameState game)
    {
        if (!game.Docked || read.Length < 20 || candidates.Length < 2) return MissionMatch.None;
        string body = TextKey.Words(read);
        var compact = TextKey.Compact(read);
        if (!body.Contains("MISSION PROVIDER") && !body.Contains("MISSION GIVER") &&
            !body.Contains("DESTINATION") && !body.Contains("RETURN TO") && !body.Contains("REWARD"))
            return MissionMatch.None;
        if (!candidates.Any(m => TextKey.Compact(m.Title).Length > 12 && compact.Contains(TextKey.Compact(m.Title))))
            return MissionMatch.None;
        var jobs = candidates;
        bool narrowed = false;
        bool Filter(Func<Mission, bool> match)
        {
            var relevant = candidates.Where(match).ToHashSet();
            if (relevant.Count == 0 || relevant.Count == candidates.Length) return true;
            jobs = jobs.Where(relevant.Contains).ToArray();
            narrowed = true;
            return jobs.Length > 0;
        }
        bool Includes(string value) => value.Length >= 4 &&
            (" " + body + " ").Contains(" " + TextKey.Words(value) + " ", StringComparison.Ordinal);
        if (!Filter(m => Includes(m.Station))) return MissionMatch.None;
        if (body.Contains("MISSION PROVIDER") || body.Contains("MISSION GIVER"))
        {
            if (!Filter(m => Includes(m.SourceFaction))) return MissionMatch.None;
        }
        if (body.Contains("REWARD"))
        {
            string digits = Regex.Replace(read, @"(?<=\d)[., ](?=\d{3})", "");
            if (!Filter(m => m.Reward > 9999 && Regex.IsMatch(digits, @"(?<!\d)" + m.Reward.ToString(CultureInfo.InvariantCulture) + @"(?!\d)")))
                return MissionMatch.None;
        }
        return narrowed ? Decide(jobs, game) : MissionMatch.None;
    }
}
