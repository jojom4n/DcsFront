// Self-test: a campaign written as a file (campaigns\*.json) - read, listed, validated, built into an opening position
// Depends on: orbat/Decl.cs, Auto.For with a declaration, OrbatBuild for the objectives.

namespace DcsFront;

internal static class DataTest
{
    const string Json = """
        { "id": "data-test", "name": "Data Test War", "map": "Caucasus", "date": "2008-08-08",
          "story": { "summary": "A war written as a file.", "opening": "Red attacks across the front.", "blue": "Blue defends", "red": "Red attacks" },
          "coalitions": { "red": ["Russia"], "blue": ["Georgia"] },
          "airports": { "red": ["Gudauta", "Sukhumi-Babushara"], "blue": ["Kutaisi", "Vaziani", "Tbilisi-Lochini"], "neutral": ["Kobuleti"] },
          "objectives": [{ "kind": "capture", "target": "Gudauta", "side": "Blue" }, { "kind": "hold", "target": "Tbilisi", "side": "Blue", "hours": 48 }],
          "deadlineDays": 30 }
        """;

    // One file per rule in test\SelfTest.Data: each must be refused, and the message must name the rule.
    // They are fixtures, not campaigns, so they sit outside campaigns\ and never reach the campaign list.
    static readonly (string Name, string Want)[] Faults =
    [
        ("broken-json", "unreadable JSON"),
        ("no-id", "key id is missing"),
        ("no-date", "key date is missing"),
        ("bad-date", "is not yyyy-MM-dd"),
        ("unknown-key", "tanks is not known"),
        ("name-mismatch", "does not match the file name"),
        ("one-airfield", "at least two airfields"),
        ("bad-coalitions", "at least one country"),
        ("bad-objective", "objectives.kind siege is not one of"),
        ("bad-side", "objectives.side must be Red or Blue"),
        ("unknown-map", "is not installed"),
        ("same-side", "front line cannot be derived"),
    ];

    /// Why this file will not start: the read error, or the build errors, empty when it is fine.
    static string Reason(string file)
    {
        try { return string.Join("; ", Decl.Errors(Decl.Read(file))); }
        catch (Exception e) { return e.Message; }
    }

    static string Write(string name, string body)
    {
        var dir = Path.Combine(Program.Dir, "campaigns");
        Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, name + ".json");
        File.WriteAllText(f, body);
        return f;
    }

    internal static void Run(Action<bool, string> check)
    {
        var file = Write("data-test", Json);
        try
        {
            var d = Decl.Read(file);
            check(d.Id == "data-test" && d.Date == new DateTime(2008, 8, 8) && d.DeadlineDays == 30 && d.Objectives.Length == 2,
                $"declaration reads ({d.RedAir.Length + d.BlueAir.Length + d.NeutralAir.Length} airfields, {d.Objectives.Length} objectives, deadline {d.DeadlineDays} d)");
            check(Scenario.All.Any(x => x.Id == "data-test"), "declaration is offered in the campaign list");
            var th = Theater.Get("Caucasus");
            var err = Decl.Errors(d, th);
            check(err.Count == 0, err.Count == 0 ? "declaration builds from the declared airfields" : string.Join("; ", err));

            var set = Scenario.Get("data-test");
            int Id(string name) => th.Bases.First(b => b.Name == name).Id;
            var blue = new[] { "Kutaisi", "Vaziani", "Tbilisi-Lochini" }.Select(Id).ToHashSet();
            var red = new[] { "Gudauta", "Sukhumi-Babushara" }.Select(Id).ToHashSet();
            check(set.BlueBases.Length == blue.Count && set.BlueBases.All(blue.Contains) && !set.BlueBases.Any(red.Contains)
                  && set.Neutral.Length == 1 && set.Neutral[0] == Id("Kobuleti"),
                $"airfields follow the declaration (blue {set.BlueBases.Length}, neutral {set.Neutral.Length}, red {red.Count} held by Red)");
            check(set.Sqns.Length > 0 && set.Sqns.All(q => q.S == Side.Red ? red.Contains(q.Base) : blue.Contains(q.Base))
                  && set.RedC == "Russia" && set.BlueC == "Georgia" && set.RedIds.SequenceEqual([0]) && set.BlueIds.SequenceEqual([16]),
                $"{set.Sqns.Length} squadrons on the declared airfields, coalitions {set.RedC}/{set.BlueC}");

            var w = OrbatBuild.Create(th, 7, "data-test");
            check(w.Goals.Count == 2 && w.DeadlineDays == 30 && w.Goals.All(g => g.For == Side.Blue) && w.Goals.First(g => g.Kind == "hold").Hours == 48,
                $"objectives reach the world ({w.Goals.Count} goals, deadline {w.DeadlineDays} d)");
            check(w.Nodes.Count > 100 && w.Objs.Count > 20 && w.Units.Count >= 10 * w.S.Axes.Length,
                $"opening position built from the file ({w.Nodes.Count} places, {w.Objs.Count} targets, {w.Units.Count} units on {w.S.Axes.Length} axes)");

            var nd = Decl.Read(Write("nod", """{ "id": "nod", "name": "x", "map": "Caucasus", "date": "2001-03-04", "story": { "summary": "s", "opening": "o", "blue": "b", "red": "r" }, "coalitions": { "red": ["Russia"], "blue": ["Georgia"] }, "airports": { "red": ["Gudauta", "Nowhere Field"], "blue": ["Kutaisi", "Vaziani"] } }"""));
            var ne = Decl.Errors(nd, th);
            check(ne.Any(e => e.Contains("Nowhere Field")), $"an unknown airfield is reported by name ({ne.FirstOrDefault()})");

            var dir = Path.Combine(AppContext.BaseDirectory, "test", "SelfTest.Data");
            foreach (var (name, want) in Faults)
            {
                var why = Reason(Path.Combine(dir, name + ".json"));
                if (why.Contains(want)) check(true, $"fixture {name} refused");
                else check(false, $"fixture {name} not refused for {want}: {why}");
            }
            foreach (var n in new[] { "data-test", "nod", "broken" }) File.Delete(Path.Combine(Program.Dir, "campaigns", n + ".json"));
        }
        catch (Exception e) { check(false, $"declaration test threw {e.GetType().Name}: {e.Message}"); }
        finally { if (File.Exists(file)) File.Delete(file); }
    }

    /// `--data [folder]`: validate campaign files where they are, one line each; the exit code counts the bad ones.
    internal static int Validate(string dir)
    {
        if (!Directory.Exists(dir)) { Console.WriteLine($"ERROR {dir} does not exist"); return 1; }
        Console.WriteLine($"checking {dir}");
        int bad = 0;
        foreach (var f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var why = Reason(f);
            if (why.Length == 0) { Console.WriteLine($"OK {Path.GetFileName(f)}"); continue; }
            bad++;
            foreach (var line in why.Split("; ")) Console.WriteLine($"ERROR {Path.GetFileName(f)}: {line}");
        }
        return bad;
    }
}
