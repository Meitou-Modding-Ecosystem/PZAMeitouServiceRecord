// PZA's Service Record for Meitou. Author: PZA. Licence: GPLv3 or later.
// The Wasteland Remembers' titles on the Fighter page (RivalryCore#140): TWR keeps the squad's deeds and titles; Service Record only shows them.
// WastelandApi is found by reflection (assembly LivingWastelandMeitou, type LivingWasteland.MeitouMod.WastelandApi), as its docs ask:
// looked up from the tick, once per world; Titles(string character) is used only when its Version is 5 or more. Nothing here throws, and
// whatever comes back is read defensively (TitlesFrom): it is another mod's data.
using System.Collections;
using System.Reflection;

namespace PZA.ServiceRecord.Meitou;

public static class SrTwr
{
    /// <summary>At most this many titles per fighter, each at most this many characters (the page has room for a line or two).</summary>
    public const int MaxTitles = 12, MaxLength = 60;

    static MethodInfo? s_titles;
    static object? s_world;
    static bool s_looked;

    /// <summary>What the reader found (for the log and the offline check).</summary>
    public static string State = "not looked up";

    /// <summary>The fighter's titles from TWR (its own first, as TWR orders them); empty when TWR isn't there, is older than version 5, or
    /// doesn't know the name. Call from the tick.</summary>
    public static IReadOnlyList<(string Name, bool Squad)> Titles(object world, string name)
    {
        try
        {
            if (!ReferenceEquals(world, s_world) || !s_looked)
            {
                s_world = world;
                Find(null);
            }
            return s_titles is null || string.IsNullOrEmpty(name) ? [] : TitlesFrom(s_titles.Invoke(null, [name]));
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Looks WastelandApi up (or, for the offline check, uses <paramref name="api"/>) and keeps Titles when Version &gt;= 5.</summary>
    public static void Find(Type? api)
    {
        s_looked = true;
        s_titles = null;
        try
        {
            api ??= AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "LivingWastelandMeitou")
                ?.GetType("LivingWasteland.MeitouMod.WastelandApi");
            if (api is null) { State = "The Wasteland Remembers not loaded: no titles"; return; }
            int version = VersionOf(api);
            var m = api.GetMethod("Titles", BindingFlags.Public | BindingFlags.Static, [typeof(string)]);
            if (version < 5 || m is null) { State = $"The Wasteland Remembers' API is version {version}: titles need 5"; return; }
            s_titles = m;
            State = $"The Wasteland Remembers' API version {version}: titles shown on the Fighter page";
        }
        catch (Exception e)
        {
            State = "The Wasteland Remembers' API could not be read (" + e.GetType().Name + "): no titles";
        }
    }

    /// <summary>Version as WastelandApi gives it: a constant, a static field or a static property; 0 when there is none.</summary>
    static int VersionOf(Type api)
    {
        const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
        object? v = api.GetField("Version", F) is { } f ? (f.IsLiteral ? f.GetRawConstantValue() : f.GetValue(null))
            : api.GetProperty("Version", F)?.GetValue(null);
        return v is int i ? i : 0;
    }

    /// <summary>TWR's answer read defensively: any list of string-keyed dictionaries (or none) gives at most <see cref="MaxTitles"/> titles,
    /// each a trimmed name without control characters, at most <see cref="MaxLength"/> characters; rows without a usable Name are skipped;
    /// a title already listed is not listed again. Never throws.</summary>
    public static List<(string Name, bool Squad)> TitlesFrom(object? answer)
    {
        var o = new List<(string, bool)>();
        if (answer is not IEnumerable rows || answer is string) return o;
        try
        {
            int seen = 0;
            foreach (var row in rows)
            {
                if (o.Count >= MaxTitles || ++seen > 1000) break;
                object? name = null, squad = null;
                if (row is IReadOnlyDictionary<string, object> d) { d.TryGetValue("Name", out name); d.TryGetValue("Squad", out squad); }
                else if (row is IDictionary g) { name = g.Contains("Name") ? g["Name"] : null; squad = g.Contains("Squad") ? g["Squad"] : null; }
                if (Clean(name as string) is not { Length: > 0 } n || o.Exists(t => t.Item1 == n)) continue;
                o.Add((n, squad is true));
            }
        }
        catch
        {
            // a list that breaks while being read: keep what was read
        }
        return o;
    }

    /// <summary>A title fit for the page: no control characters, no colour marks, single spaces, trimmed, cut at MaxLength.</summary>
    static string? Clean(string? s)
    {
        if (s is null) return null;
        var b = new System.Text.StringBuilder(Math.Min(s.Length, MaxLength));
        bool space = false;
        foreach (char c in s)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c)) { space = b.Length > 0; continue; }
            if (char.IsSurrogate(c) || c == '^') continue;
            if (space) { if (b.Length >= MaxLength - 1) break; b.Append(' '); space = false; }
            if (b.Length >= MaxLength) break;
            b.Append(c);
        }
        return b.ToString();
    }
}
