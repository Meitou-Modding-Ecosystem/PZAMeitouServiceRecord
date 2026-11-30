// PZA's Service Record for Meitou. Author: PZA. Licence: GPLv3 or later.
// ServiceRecordApi: a small read-only API for other mods (Meitou-Modding-Ecosystem/RivalryCore#140), in the style of The Wasteland Remembers'
// WastelandApi: found by reflection, plain types only (strings, numbers, bools, lists of strings and string-keyed dictionaries), nothing
// throws, empty results when nothing is known. The contract: RivalryCore's docs/service-record.md.
//
//   static readonly Type? Sr = AppDomain.CurrentDomain.GetAssemblies()
//       .FirstOrDefault(a => a.GetName().Name == "PZAServiceRecord.Meitou")?.GetType("PZA.ServiceRecord.Meitou.ServiceRecordApi");
//
// Call it from the game thread (a system tick, a dialogue condition), like WastelandApi. Characters are named as the game shows them; when two
// characters share a name, the player's own comes first.
using Meitou.Simulation;
using PZA.ServiceRecord.Meitou.Aar;

namespace PZA.ServiceRecord.Meitou;

public static class ServiceRecordApi
{
    /// <summary>Goes up when something is added; nothing is removed and nothing changes meaning. Check <c>Version &gt;= n</c>.</summary>
    public const int Version = 1;

    /// <summary>A game is loaded and Service Record is running.</summary>
    public static bool Ready
    {
        get
        {
            try { return SrSystem.Active && SrSystem.CurrentWorld is not null; }
            catch { return false; }
        }
    }

    /// <summary>One character's combat record (see <see cref="Row"/> for the keys); empty when Service Record has none for that name.</summary>
    public static IReadOnlyDictionary<string, object> Stats(string character)
    {
        try
        {
            lock (SrSystem.Lock)
                return Find(character) is { } s ? Row(character, s) : Empty;
        }
        catch
        {
            return Empty;
        }
    }

    /// <summary>The character's rank as Service Record shows it (Recruit to Legend); empty when it has no record.</summary>
    public static string Rank(string character)
    {
        try
        {
            lock (SrSystem.Lock)
                return Find(character) is { } s ? SrRanks.Ladder[SrRanks.RankIndex(SrRanks.Merit(s))].Name : "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>This session's battle reports that began at or after <paramref name="since"/> game hours (Meitou's clock, the total hours
    /// since the game's day 0; 0 = all), oldest first. See <see cref="BattleRow"/> for the keys.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object>> Battles(double since)
    {
        try
        {
            lock (SrSystem.Lock)
            {
                var o = new List<IReadOnlyDictionary<string, object>>();
                foreach (var r in SrReports.Aar.Reports)
                {
                    if (o.Count >= MaxBattles) break;
                    if (since > 0 && !(r.GameH0 >= since)) continue;
                    o.Add(BattleRow(r, GameClock.HoursAt(r.T1, out double end) ? end : -1));
                }
                return o;
            }
        }
        catch
        {
            return [];
        }
    }

    /// <summary>At most this many battles in one answer (the session keeps fewer).</summary>
    public const int MaxBattles = 500;

    static readonly IReadOnlyDictionary<string, object> Empty = new Dictionary<string, object>();

    /// <summary>The record of the character of that name: the player's own first, then anyone the world knows.</summary>
    static Stats? Find(string? name)
    {
        if (string.IsNullOrEmpty(name) || SrSystem.CurrentWorld is not { } world) return null;
        var table = world.Characters;
        Stats? other = null;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Cold(slot) is not { } c || c.Name != name) continue;
            var s = SrSystem.Core.Find(SrBridge.Key(table.IdOf(slot))) ?? SrSave.Of(c.Stats);
            if (s is null) continue;
            if (c.IsPlayer) return s;
            other ??= s;
        }
        return other;
    }

    /// <summary>Text for other mods: no colour marks (the reports' own), never null (fuzz 2026-11-30: names went out unstripped).</summary>
    static string Plain(string? s) => s is null ? "" : Words.StripColour(s);

    static double D(double v) => double.IsFinite(v) && v >= 0 ? v : 0;

    static int I(int v) => v < 0 ? 0 : v;

    /// <summary>A record as the API's dictionary: counts as int, damage as double, text as string; never NaN or negative.</summary>
    public static Dictionary<string, object> Row(string name, Stats s)
    {
        double merit = D(SrRanks.Merit(s));
        int rank = SrRanks.RankIndex(merit);
        return new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["Name"] = name ?? "",
            ["Kills"] = I(s.Kills),
            ["KnockoutsDealt"] = I(s.KosDealt),
            ["KnockoutsSuffered"] = I(s.KosSuffered),
            ["TimesKnockedOut"] = I(s.TimesKO),
            ["LimbsTaken"] = I(s.LimbsRemoved),
            ["LimbsLost"] = I(s.LimbsLost),
            ["DamageDealt"] = D(s.Dealt),
            ["DamageTaken"] = D(s.Taken),
            ["BiggestHit"] = D(s.Biggest),
            ["BiggestHitOn"] = s.BiggestOn ?? "",
            ["OneHitKnockouts"] = I(s.OneHitKO),
            ["OneHitKills"] = I(s.OneHitKill),
            ["Fights"] = I(s.Fights),
            ["FriendlyFireHits"] = I(s.FfHits),
            ["FriendlyFireKnockouts"] = I(s.FfKOs),
            ["FriendlyFireDamage"] = D(s.FfDamage),
            ["Merit"] = merit,
            ["Rank"] = SrRanks.Ladder[Math.Clamp(rank, 0, SrRanks.Ladder.Length - 1)].Name,
            ["RankIndex"] = Math.Clamp(rank, 0, SrRanks.Ladder.Length - 1),
        };
    }

    /// <summary>A battle report as the API's dictionary. <paramref name="endHours"/>: when it ended in game hours, -1 when unknown.</summary>
    public static Dictionary<string, object> BattleRow(Report r, double endHours)
    {
        var ours = new List<string>();
        foreach (ulong id in r.Ours) ours.Add(Plain(r.Names.TryGetValue(id, out var n) ? n : ""));
        var enemies = new List<string>();
        foreach (ulong id in r.Enemies) enemies.Add(Plain(r.Names.TryGetValue(id, out var n) ? n : ""));
        double start = double.IsFinite(r.GameH0) && r.GameH0 >= 0 ? r.GameH0 : -1;
        return new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["Number"] = r.Number,
            ["StartHours"] = start,
            ["EndHours"] = double.IsFinite(endHours) && endHours >= 0 ? endHours : -1,
            ["Day"] = start >= 0 ? (int)Math.Min(GameClock.Day(start), int.MaxValue) : -1,
            ["Side"] = Plain(r.Side),
            ["Enemy"] = Plain(r.Enemy),
            ["Place"] = Plain(r.Place),
            ["PlaceOwner"] = Plain(r.PlaceOwner),
            ["Outcome"] = string.IsNullOrEmpty(r.Outcome) ? "unclear" : r.Outcome,
            ["Raid"] = r.Raid,
            ["EnemyCount"] = I(r.EnemyCount),
            ["EnemyDown"] = I(r.EnemyDown),
            ["OursCount"] = I(r.OursCount),
            ["OursDown"] = I(r.OursDown),
            ["OursDownByUs"] = I(r.OursDownByUs),
            ["Ours"] = (IReadOnlyList<string>)ours,
            ["Enemies"] = (IReadOnlyList<string>)enemies,
            ["Title"] = Plain(r.Title),
            ["Text"] = Words.StripColour(r.Text()),
        };
    }
}
