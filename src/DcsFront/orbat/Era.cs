namespace DcsFront;

/// The era table (embedded era.txt): which asset was in service in which years. A campaign declaration
/// names a date, and everything the order of battle may field has to be inside its window - airframes,
/// ground vehicles, SAM systems, hulls. Unknown names are allowed (the catalogue is wider than the table)
/// but land in `Unknown`, which the self-test reports: an asset nobody dated is a hole in the era model.
internal static class Era
{
    internal record Span(int From, int To, string Source);

    /// "kind\tname" -> span, as read from era.txt
    static readonly Dictionary<string, Span> Table = Read();
    internal static int Count => Table.Count;

    static Dictionary<string, Span> Read()
    {
        using var s = new StreamReader(typeof(Era).Assembly.GetManifestResourceStream("era.txt")!);
        var r = new Dictionary<string, Span>();
        foreach (var l in s.ReadToEnd().Split('\n'))
        {
            if (l.Length == 0 || l[0] == '#') continue;
            var f = l.TrimEnd('\r').Split('\t');
            if (f.Length < 5) continue;
            r[f[0] + "\t" + f[1]] = new Span(int.Parse(f[2]), int.Parse(f[3]), f[4]);
        }
        return r;
    }

    /// Names the table has no row for, collected while the order of battle is built (one entry per kind+name).
    public static readonly HashSet<string> Unknown = [];

    /// The service window of an asset; an untabled name is treated as timeless and recorded.
    internal static Span Of(string kind, string name)
    {
        if (Table.TryGetValue(kind + "\t" + name, out var sp)) return sp;
        Unknown.Add(kind + "\t" + name);
        return new Span(1900, 9999, "untabled");
    }

    /// In service on this date?
    internal static bool In(string kind, string name, DateTime date) { var s = Of(kind, name); return date.Year >= s.From && date.Year <= s.To; }

    /// The subset of `names` that can be fielded on this date, in the order given.
    internal static string[] InEra(string kind, DateTime date, IEnumerable<string> names)
        => [.. names.Where(n => In(kind, n, date))];
}
