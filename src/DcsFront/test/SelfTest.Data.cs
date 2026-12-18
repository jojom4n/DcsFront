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

    // every key the file may name, filled with our own numbers
    const string Vocab = """
        { "id": "data-vocab", "name": "Vocabulary War", "map": "Caucasus", "date": "2013-06-01",
          "story": { "summary": "Everything named.", "opening": "o", "blue": "b", "red": "r" },
          "coalitions": { "red": ["Russia"], "blue": ["Georgia"] },
          "airports": { "red": ["Gudauta", "Sukhumi-Babushara"], "blue": ["Kutaisi", "Vaziani", "Tbilisi-Lochini"] },
          "axes": { "max": 2, "names": ["North", "South"] },
          "sam": { "red": ["SA-11", "SA-6"], "blue": ["Hawk", "NASAMS"] },
          "ground": { "red": ["RU-Mech", "RU-Armor"], "blue": ["US-Mech", "US-Armor"] },
          "squadrons": [ { "side": "Red", "name": "1st Guards", "type": "Su-27", "base": "Gudauta", "n": 9, "roles": ["CAP", "Escort"] },
                         { "side": "Blue", "name": "Vampire Bats", "type": "F-15C", "base": "Vaziani", "n": 12 },
                         { "side": "Blue", "name": "Deck Squadron", "carrier": true } ],
          "reinforcements": [ { "h": 12, "side": "Red", "kind": "Armor", "template": "RU-Armor", "at": "Sochi", "n": 2 } ],
          "airframeReinf": [ { "h": 20, "side": "Blue", "type": "F-16C_50", "name": "555th FS", "base": "Kutaisi", "n": 12 } ],
          "names": { "red": ["Ivanov", "Petrov"], "Georgia": ["Gelani", "Beridze"] },
          "rocket": [ { "side": "Red", "perDay": 3, "system": "Scud", "at": "Sukhumi", "n": 2 } ],
          "caps": [ { "name": "North", "ax": 0 }, { "name": "Coast", "side": "Blue", "at": "Poti" } ],
          "support": [ { "side": "Blue", "name": "Magic", "task": "AWACS", "alt": 9000 }, { "side": "Red", "name": "A-50", "task": "AWACS", "at": "Sukhumi" } ],
          "cargo": [ { "at": "Poti", "mun": 200, "pol": 600 } ],
          "held": [ { "place": "Zugdidi", "side": "Red" } ],
          "join": [ { "side": "Blue", "text": "Turkey joins the war." } ] }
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
        ("bad-era", "airframe Su-27 is not in service in 1930"),
        ("three-squadrons", "is given 3 squadrons, two at most"),
        ("bad-carrier", "embark on one carrier deck, two at most"),
        ("bad-place", "not a place in the road network"),
        ("unknown-airframe", "airframe XB-70 is not in the catalogue"),
        ("unknown-sam", "SAM system SA-99 is not in the catalogue"),
        ("bad-role", "is not a task of tasks.txt"),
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

    /// Every campaign file at hand (the shipped ones and a modder's own) starts and fights two hours.
    static void Starts(Action<bool, string> check)
    {
        foreach (var d in Decl.All().Where(d => !d.Id.StartsWith("data-") && Theater.Installed(d.Map)))
            try
            {
                var th = Theater.Get(d.Map);
                var err = Decl.Errors(d, th);
                if (err.Count > 0) { check(false, $"{d.Id}: will not start - {string.Join("; ", err)}"); continue; }
                var w = OrbatBuild.Create(th, 3, d.Id);
                War.Advance(w, w.Time.AddHours(2));
                check(w.Over == "" && w.Axes.All(a => FrontGeo.Front(w, a) != null) && w.Flights.Any(f => f.Side == w.Player) && w.Events.Count(e => e.Kind == "air") > 5,
                    $"{d.Id}: starts and fights ({w.Nodes.Count} places, {w.Axes.Count} axes, {w.Sqns.Count} squadrons, {w.Events.Count(e => e.Kind == "air")} air events in 2 h)");
            }
            catch (Exception e) { check(false, $"{d.Id}: building or two hours of war threw {e.GetType().Name}: {e.Message}"); }
    }

    internal static void Run(Action<bool, string> check)
    {
        Starts(check);
        var file = Write("data-test", Json);
        try
        {
            var d = Decl.Read(file);
            check(d.Id == "data-test" && d.Date == new DateTime(2008, 8, 8) && d.DeadlineDays == 30 && d.Objectives.Length == 2,
                $"declaration reads ({d.RedAir.Length + d.BlueAir.Length + d.NeutralAir.Length} airfields, {d.Objectives.Length} objectives, deadline {d.DeadlineDays} d)");
            check(Scenario.All.Any(x => x.Id == "data-test"), "declaration is offered in the campaign list");
            // the campaign list loads the map of every declaration, and loading a map switches the projection:
            // the map the war runs on must keep its own, or every basemap tile, relief height and place name of
            // it is computed with the coordinates of whichever campaign file was read last
            static (double X, double Z) Batumi() => Geo.ToXZ(41.618, 41.636);
            var th0 = Theater.Get("Caucasus"); var (bx0, bz0) = Batumi();
            int listed = Scenario.All.Count; var (bx1, bz1) = Batumi();
            double drift = Geo.Dist(bx0, bz0, bx1, bz1);
            check(listed > 1 && drift < 1000, $"{listed} campaigns listed, {th0.Map.Name} still projected (Batumi {drift / 1000:0.0} km off)");
            var (pla, plo) = Geo.ToLL(th0.PicBox!.Value.X0, th0.PicBox.Value.Z0);
            var (iMin, iMax) = (Tiles.Meta(th0).img is { } im) ? (im.MinZoom, im.MaxZoom) : (-1, -1);
            check(iMin >= 0 && plo is > 34 and < 47 && pla is > 39 and < 46,
                $"{th0.Map.Name}: DCS picture frame SW {plo:0.00}E {pla:0.00}N, served at zoom {iMin}-{iMax}");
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

            // every declared key has to reach the opening position
            Write("data-vocab", Vocab);
            var vs = Scenario.Get("data-vocab");
            check(Decl.Errors(Decl.Of("data-vocab")!, th).Count == 0, "the vocabulary campaign is startable");
            check(vs.Axes.Length <= 2 && vs.Axes[0].Name == "North",
                $"axes as declared ({vs.Axes.Length}: {string.Join(", ", vs.Axes.Select(a => a.Name))})");
            check(vs.Objs.Where(o => o.K == OK.Sam).All(o => new[] { "SA-11", "SA-6", "Hawk", "NASAMS" }.Contains(o.Sys)),
                $"air defence from the declared systems ({vs.Objs.Count(o => o.K == OK.Sam)} sites)");
            check(vs.Oob.All(u => u.K is not (UK.Mech or UK.Armor) || new[] { "RU-Mech", "RU-Armor", "US-Mech", "US-Armor" }.Contains(u.Tpl)),
                $"ground units from the declared templates ({vs.Oob.Length} units: {string.Join("/", vs.Oob.Select(u => u.Tpl).Distinct())})");
            int Id2(string name) => th.Bases.First(b => b.Name == name).Id;
            var gua = vs.Sqns.Where(q => q.Name == "1st Guards").Select(q => $"{q.N} {q.Roles} at {q.Base}").FirstOrDefault() ?? "none";
            var dec = vs.Sqns.Where(q => q.Name == "Deck Squadron").Select(q => q.Type).FirstOrDefault() ?? "none";
            check(vs.Sqns.Any(q => q.Name == "1st Guards" && q.N == 9 && q.Roles == "CAP,Escort" && q.Base == Id2("Gudauta")) && dec.Length > 0 && !Airframe.Helo(dec),
                $"declared squadrons stand where they are told ({gua}, deck: {dec})");
            check(vs.AirReinf.Any(a => a.Name == "555th FS" && a.Base == Id2("Kutaisi")) && vs.Reinf.Any(r => r.H == 12 && r.At == "Sochi" && r.Tpl == "RU-Armor"),
                $"air and ground reinforcements as declared ({vs.AirReinf.Length} squadrons, {vs.Reinf.Length} battalions)");
            var vw = OrbatBuild.Create(th, 5, "data-vocab");
            check(vw.Objs.Any(o => o.Kind == OK.Tel && o.Sys == "Scud" && o.Name == vw.S.Rockets[0].From) && vw.S.Rockets[0].PerDay == 3,
                $"the missile brigade stands and its launchers are found ({vw.Objs.Count(o => o.Kind == OK.Tel)} launchers, {vw.S.Rockets[0].PerDay} salvos a day)");
            check(vs.Caps.Any(c => c.Name == "Coast" && c.X != 0) && vs.Support.Any(s => s.Name == "A-50" && s.X != 0) && vs.Cargo(new Obj { Name = "Port Poti" }) == (200, 600),
                $"CAP tracks, orbits and port cargo as declared ({string.Join(",", vs.Caps.Select(c => $"{c.Name}:{c.X}"))}, {string.Join(",", vs.Support.Select(s => $"{s.Name}:{s.X}"))}, cargo {vs.Cargo(new Obj { Name = "Port Poti" })})");
            check(vs.Held.Any(h => h.At == "Zugdidi" && h.S == Side.Red) && vs.Join.Any(j => j.S == Side.Blue) && vs.Names["Georgia"][0] == "Gelani" && vs.RedNames[0] == "Ivanov",
                "held places, allies joining and name pools as declared");

            var dir = Path.Combine(AppContext.BaseDirectory, "test", "SelfTest.Data");
            foreach (var (name, want) in Faults)
            {
                var why = Reason(Path.Combine(dir, name + ".json"));
                if (why.Contains(want)) check(true, $"fixture {name} refused");
                else check(false, $"fixture {name} not refused for {want}: {why}");
            }
            foreach (var n in new[] { "data-test", "data-vocab", "nod", "broken" }) File.Delete(Path.Combine(Program.Dir, "campaigns", n + ".json"));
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
