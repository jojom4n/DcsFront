using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DcsFront;

/// A campaign the way a modder writes it: one JSON file, campaigns\<id>.json next to the executable or in
/// <data>\campaigns. The file says who fights, where, with which airfields and about what; where the units
/// stand stays ours - Auto.For builds the opening position from the declared airports (Auto.cs).
public sealed class Decl
{
    public string Id = "", Name = "", Map = "";
    public DateTime Date = new(2000, 1, 1);                 // what year the war starts in: the era table dates the assets with it
    public string Summary = "", Opening = "", BlueText = "", RedText = "";
    public string[] RedC = [], BlueC = [];                  // DCS country names (Mission.Countries); first of each is the main one
    public string[] RedAir = [], BlueAir = [], NeutralAir = [];     // airfields by the name the map gives them (Base.Name)
    public string Source = "";                              // the file this came from
    public (string Kind, string Target, Side For, int Hours)[] Objectives = [];
    public int DeadlineDays = 21;

    // what else the file may name: the order of battle by name, the tracks to fly, the logistics of the ports.
    // Where they stand stays ours; only what exists and in what quantity comes from the file.
    public (Side S, string Name, string Type, string Base, int N, string Roles, bool Carrier)[] Sqns = [];
    public (int H, Side S, string Kind, string Tpl, string At, int N, string Name)[] Rein = [];   // ground reinforcements, hour after the start (H < 0: after Join)
    public (int H, Side S, string Type, string Name, string Base, int N, string Roles)[] AirReinf = [];
    public string[] SamRed = [], SamBlue = [];                                              // keys of Scenario.Sams, placed in the listed order
    public string[] GroundRed = [], GroundBlue = [];                                        // keys of Scenario.Templates for the units on the axes
    public int AxMax = 3; public string[] AxNames = [];                                     // how many axes and what they are called
    public Side[] AxPush = [];                                                              // who attacks on each axis (in the order of the names; missing = Red)
    public (double Lat, double Lon) Cv = (0, 0); public string[] CarrierSqns = [];          // carrier on the open sea, and which squadrons embark
    public Dictionary<string, string[]> Names = [];                                         // pilot name pools by country (or red / blue / host)
    public (Side S, int PerDay, string Sys, string At, int N)[] Rockets = [];                // missile or drone brigades and their launchers
    public (string Name, int Ax, bool Night, Side S, string At)[] Caps = [];                 // CAP tracks: at the front of an axis (Ax ≥ 0) or fixed over At
    public (Side S, string Name, string At, double Alt, string Task)[] Support = [];         // AWACS / tanker orbits
    public (string At, double Mun, double Pol)[] Cargo = [];                                 // what a port delivers (munitions, fuel in tons)
    public (Side S, string At)[] Ports = [];                                          // the harbours of a side; without them the largest coastal place with a sea approach is one
    public (Side S, string At, string Sys)[] Decoys = [];                             // air defence that never fires: reconnaissance exposes it
    public (Side S, string At, double Mun, double Pol)[] Gates = [];                         // feed-in from outside the map (rail town or port), every 12 h
    public (string Place, Side S)[] Held = [];                                              // places already in the other side's hands at the start
    public (Side S, string Text)[] Join = [];                                               // allies that join during the war

    static readonly string[] Kinds = ["capture", "hold", "airbase", "blockade", "airsup", "decapitate"];
    static readonly string[] Keys = ["id", "name", "map", "date", "story", "coalitions", "airports", "objectives", "deadlineDays",
        "axes", "sam", "ground", "squadrons", "carrier", "reinforcements", "airframeReinf", "names", "rocket", "caps", "support", "cargo", "ports", "decoys", "gates", "held", "join"];
    /// Roles a squadron may be given: the task vocabulary of tasks.txt plus the two support roles that fly orbits.
    static readonly string[] Roles = [.. Tasks.All.Keys, "AWACS", "Tanker"];

    /// Shipped declarations first, then the modder's own in the data folder; a file that does not read is
    /// reported on the console and left out, so one broken campaign cannot take the list down.
    public static List<Decl> All()
    {
        var r = new List<Decl>();
        foreach (var dir in new[] { Path.Combine(AppContext.BaseDirectory, "campaigns"), Path.Combine(Program.Dir, "campaigns") })
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    try { r.Add(Read(f)); } catch (Exception e) { Console.WriteLine(e.Message); }
        return r;
    }
    public static Decl? Of(string id) => All().FirstOrDefault(d => d.Id == id);

    /// The file as a list entry: name, theatre and story without loading the map. Auto.For adds the rest.
    public Setup Light() => new()
    {
        Id = Id, Map = Map, Name = Name, Text = Summary, Start = Opening, BlueText = BlueText, RedText = RedText,
        RedC = RedC.Length > 0 ? RedC[0] : "", BlueC = BlueC.Length > 0 ? BlueC[0] : "",
        Date = Date, Objectives = Objectives, DeadlineDays = DeadlineDays, Cv = Cv, CarrierSqns = [.. CarrierSqns],
        Air = [.. Sqns.Select(q => (q.S, q.Type, q.Name, q.Base, q.N, q.Roles,
            q.Carrier || Cv.Lat != 0 && (CarrierSqns.Length == 0 ? Scenario.DeckAny(q.Type) : CarrierSqns.Contains(q.Name, StringComparer.OrdinalIgnoreCase))))],
    };

    public bool Red(string airfield) => RedAir.Contains(airfield, StringComparer.OrdinalIgnoreCase);
    public bool Blue(string airfield) => BlueAir.Contains(airfield, StringComparer.OrdinalIgnoreCase);
    public bool Neutral(string airfield) => NeutralAir.Contains(airfield, StringComparer.OrdinalIgnoreCase);

    // ---------- reading ----------

    /// Read one file; every problem is an ArgumentException naming the campaign and the key.
    public static Decl Read(string file)
    {
        var id = Path.GetFileNameWithoutExtension(file);
        ArgumentException Bad(string why) => new($"campaign {id}: {why}");
        JsonNode j;
        try { j = JsonNode.Parse(System.IO.File.ReadAllText(file)) ?? throw Bad("the file is empty"); }
        catch (JsonException e) { throw Bad($"unreadable JSON ({e.Message})"); }

        string S(JsonNode v, string k) { try { return v.GetValue<string>(); } catch { throw Bad($"key {k} must be a string"); } }
        string Req(string k) => j[k] is { } v ? S(v, k) : throw Bad($"key {k} is missing");
        string[] Arr(JsonNode? n, string k) => n switch { null => [], JsonArray a => [.. a.Select(x => x == null ? throw Bad($"key {k}: a name is missing") : S(x, k))], _ => throw Bad($"key {k} must be a list of names") };
        var unknown = j.AsObject().Where(p => !Keys.Contains(p.Key)).Select(p => p.Key).ToList();
        if (unknown.Count > 0) throw Bad($"key{(unknown.Count > 1 ? "s " : " ")}{string.Join(", ", unknown)} {(unknown.Count > 1 ? "are" : "is")} not known");

        var d = new Decl { Source = file, Id = Req("id"), Name = Req("name"), Map = Req("map") };
        var when = Req("date");
        if (!DateTime.TryParseExact(when, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) throw Bad($"date {when} is not yyyy-MM-dd");
        d.Date = day;
        if (j["story"] is JsonObject st) { d.Summary = S(st["summary"] ?? "", "story.summary"); d.Opening = S(st["opening"] ?? "", "story.opening"); d.BlueText = S(st["blue"] ?? "", "story.blue"); d.RedText = S(st["red"] ?? "", "story.red"); }
        else throw Bad("key story is missing ({ summary, opening, blue, red })");
        if (j["coalitions"] is JsonObject co) { d.RedC = Arr(co["red"], "coalitions.red"); d.BlueC = Arr(co["blue"], "coalitions.blue"); }
        else throw Bad("key coalitions is missing ({ red: [countries], blue: [countries] })");
        if (j["airports"] is JsonObject ap) { d.RedAir = Arr(ap["red"], "airports.red"); d.BlueAir = Arr(ap["blue"], "airports.blue"); d.NeutralAir = Arr(ap["neutral"], "airports.neutral"); }
        else throw Bad("key airports is missing ({ red: [airfields], blue: [airfields] })");
        if (j["objectives"] is JsonArray ob)
            foreach (var o in ob)
            {
                if (o is not JsonObject g) throw Bad("objectives: each objective is an object");
                string kind = S(g["kind"] ?? "", "objectives.kind").ToLowerInvariant();
                if (!Kinds.Contains(kind)) throw Bad($"objectives.kind {kind} is not one of {string.Join(", ", Kinds)}");
                var side = S(g["side"] ?? "", "objectives.side").ToLowerInvariant();
                if (side is not ("red" or "blue")) throw Bad("objectives.side must be Red or Blue");
                d.Objectives = [.. d.Objectives, (kind, S(g["target"] ?? "", "objectives.target"), side == "red" ? Side.Red : Side.Blue, g["hours"] is { } h ? h.GetValue<int>() : 72)];
            }
        d.DeadlineDays = j["deadlineDays"] is { } dd ? dd.GetValue<int>() : 21;

        Side Sd(JsonNode? v, string k) => S(v ?? "", k).ToLowerInvariant() switch { "red" => Side.Red, "blue" => Side.Blue, _ => throw Bad($"key {k} must be Red or Blue") };
        int Int(JsonNode? v, int def, string k) { if (v == null) return def; try { return v.GetValue<int>(); } catch { throw Bad($"key {k} must be a number"); } }
        double Num(JsonNode? v, double def, string k) { if (v == null) return def; try { return v.GetValue<double>(); } catch { throw Bad($"key {k} must be a number"); } }
        bool Flag(JsonNode? v, bool def) => v == null ? def
            : v.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? v.GetValue<bool>() : Num(v, 0, "flag") != 0;
        string Text(JsonNode o, string key, string def) => o[key] is { } v ? S(v, key) : def;
        string RolesOf(string type, JsonNode o, string key, string where)
        {
            if (o[key] is not { }) return type.Length > 0 ? Airframe.Perfs[type].Roles : "";
            var rs = Arr(o[key], where);
            var bad = rs.Where(x => !Roles.Contains(x)).ToList();
            if (bad.Count > 0) throw Bad($"{where} {string.Join(", ", bad)} is not a task of tasks.txt (known: {string.Join(", ", Roles)})");
            return string.Join(",", rs);
        }

        if (j["axes"] is JsonObject ax)
        {
            d.AxMax = Int(ax["max"], 3, "axes.max"); d.AxNames = Arr(ax["names"], "axes.names");
            if (ax["push"] is JsonArray pl) d.AxPush = [.. pl.Select((p, i) => Sd(p!, $"axes.push[{i}]"))];
            else if (ax["push"] is { } p1) d.AxPush = [Sd(p1, "axes.push")];
        }
        else if (j["axes"] is JsonArray axl) d.AxNames = Arr(axl, "axes");
        if (j["sam"] is JsonObject sm) { d.SamRed = Arr(sm["red"], "sam.red"); d.SamBlue = Arr(sm["blue"], "sam.blue"); }
        else if (j["sam"] is JsonArray ams) d.SamRed = d.SamBlue = Arr(ams, "sam");
        foreach (var s in d.SamRed.Concat(d.SamBlue))
            if (!Scenario.Sams.ContainsKey(s)) throw Bad($"SAM system {s} is not in the catalogue");
        if (j["ground"] is JsonObject gr) { d.GroundRed = Arr(gr["red"], "ground.red"); d.GroundBlue = Arr(gr["blue"], "ground.blue"); }
        else if (j["ground"] is JsonArray gnd) d.GroundRed = d.GroundBlue = Arr(gnd, "ground");

        if (j["squadrons"] is JsonArray sq)
            foreach (var o in sq)
            {
                if (o is not JsonObject q) throw Bad("squadrons: each squadron is an object");
                var type = Text(q, "type", "");
                if (type.Length > 0 && !Airframe.Perfs.ContainsKey(type)) throw Bad($"airframe {type} is not in the catalogue");
                if (q["base"] is { } bb && S(bb, "squadrons.base").Length == 0) throw Bad("squadrons.base: an airfield name is missing");
                d.Sqns = [.. d.Sqns, (Sd(q["side"], "squadrons.side"), Text(q, "name", ""), type, Text(q, "base", ""),
                    Int(q["n"], 10, "squadrons.n"), RolesOf(type, q, "roles", "squadrons.roles"), Flag(q["carrier"], false))];
            }
        if (j["carrier"] is JsonObject cv2)
        {
            if (cv2["at"] is JsonArray at && at.Count == 2) d.Cv = (at[0]!.GetValue<double>(), at[1]!.GetValue<double>());
            else if (cv2["at"] is not null) throw Bad("carrier.at must be [lat, lon]");
            d.CarrierSqns = Arr(cv2["squadrons"], "carrier.squadrons");
        }
        if (j["reinforcements"] is JsonArray rf)
            foreach (var o in rf)
            {
                if (o is not JsonObject g) throw Bad("reinforcements: each entry is an object");
                var kind = Text(g, "kind", "");
                if (!Enum.TryParse<UK>(kind, true, out var uk)) throw Bad($"reinforcements.kind {kind} is not one of {string.Join(", ", Enum.GetNames<UK>())}");
                var tpl = Text(g, "template", "");
                if (!Scenario.Templates.ContainsKey(tpl)) throw Bad($"ground template {tpl} is not in the catalogue");
                d.Rein = [.. d.Rein, (Int(g["h"], 24, "reinforcements.h"), Sd(g["side"], "reinforcements.side"), uk.ToString(), tpl, Text(g, "at", ""), Int(g["n"], 1, "reinforcements.n"), Text(g, "name", ""))];
            }
        if (j["airframeReinf"] is JsonArray ar)
            foreach (var o in ar)
            {
                if (o is not JsonObject g) throw Bad("airframeReinf: each entry is an object");
                var type = Text(g, "type", "");
                if (!Airframe.Perfs.ContainsKey(type)) throw Bad($"airframeReinf airframe {type} is not in the catalogue");
                d.AirReinf = [.. d.AirReinf, (Int(g["h"], 36, "airframeReinf.h"), Sd(g["side"], "airframeReinf.side"), type, Text(g, "name", ""),
                    Text(g, "base", ""), Int(g["n"], 10, "airframeReinf.n"), RolesOf(type, g, "roles", "airframeReinf.roles"))];
            }
        if (j["names"] is JsonObject nm) foreach (var p in nm.AsObject()) d.Names[p.Key] = Arr(p.Value, "names." + p.Key);
        else if (j["names"] is not null) throw Bad("key names must be an object of name pools");
        if (j["rocket"] is JsonArray rk)
            foreach (var o in rk)
            {
                if (o is not JsonObject g) throw Bad("rocket: each entry is an object");
                var sys = Text(g, "system", "");
                if (!Scenario.Sams.ContainsKey(sys)) throw Bad($"rocket system {sys} is not in the catalogue");
                d.Rockets = [.. d.Rockets, (Sd(g["side"], "rocket.side"), Int(g["perDay"], 4, "rocket.perDay"), sys, Text(g, "at", ""), Int(g["n"], 2, "rocket.n"))];
            }
        if (j["caps"] is JsonArray cp)
            foreach (var o in cp)
            {
                if (o is not JsonObject g) throw Bad("caps: each track is an object");
                d.Caps = [.. d.Caps, (Text(g, "name", ""), Int(g["ax"], -1, "caps.ax"), Flag(g["night"], true),
                    g["side"] is { } sd ? Sd(sd, "caps.side") : Side.None, Text(g, "at", ""))];
            }
        else if (j["caps"] is not null) d.Caps = [.. Arr(j["caps"], "caps").Select(n => (n, -1, true, Side.None, ""))];
        if (j["support"] is JsonArray sp)
            foreach (var o in sp)
            {
                if (o is not JsonObject g) throw Bad("support: each orbit is an object");
                var task = Text(g, "task", "AWACS");
                if (task is not ("AWACS" or "Tanker")) throw Bad($"support.task {task} is AWACS or Tanker");
                d.Support = [.. d.Support, (Sd(g["side"], "support.side"), Text(g, "name", ""), Text(g, "at", ""), Num(g["alt"], 9000, "support.alt"), task)];
            }
        if (j["cargo"] is JsonArray cg)
            foreach (var o in cg)
            {
                if (o is not JsonObject g) throw Bad("cargo: each entry is an object");
                d.Cargo = [.. d.Cargo, (Text(g, "at", ""), Num(g["mun"], 400, "cargo.mun"), Num(g["pol"], 400, "cargo.pol"))];
            }
        if (j["gates"] is JsonArray gt)
            foreach (var o in gt)
            {
                if (o is not JsonObject g) throw Bad("gates: each entry is an object");
                d.Gates = [.. d.Gates, (Sd(g["side"], "gates.side"), Text(g, "at", ""), Num(g["mun"], 250, "gates.mun"), Num(g["pol"], 350, "gates.pol"))];
            }
        else if (j["gates"] is not null) throw Bad("key gates must be a list of { side, at, mun, pol }");
        if (j["ports"] is JsonArray pr)
            foreach (var o in pr)
            {
                if (o is not JsonObject g) throw Bad("ports: each entry is an object");
                d.Ports = [.. d.Ports, (Sd(g["side"], "ports.side"), Text(g, "at", ""))];
            }
        else if (j["ports"] is not null) throw Bad("key ports must be a list of { side, at }");
        if (j["decoys"] is JsonArray dc)
            foreach (var o in dc)
            {
                if (o is not JsonObject g) throw Bad("decoys: each entry is an object");
                var sys = Text(g, "sys", "");
                if (!Scenario.Sams.ContainsKey(sys)) throw Bad($"decoy system {sys} is not in the catalogue");
                d.Decoys = [.. d.Decoys, (Sd(g["side"], "decoys.side"), Text(g, "at", ""), sys)];
            }
        else if (j["decoys"] is not null) throw Bad("key decoys must be a list of { side, at, sys }");
        if (j["held"] is JsonArray hd)
            foreach (var o in hd)
                d.Held = [.. d.Held, o is JsonObject g ? (Text(g, "place", ""), Sd(g["side"], "held.side")) : throw Bad("held: each entry is { place, side }")];
        else if (j["held"] is not null) d.Held = [.. Arr(j["held"], "held").Select(n => (n, Side.Red))];
        if (j["join"] is JsonArray jn)
            foreach (var o in jn)
                d.Join = [.. d.Join, o is JsonObject g ? (Sd(g["side"], "join.side"), Text(g, "text", "")) : throw Bad("join: each entry is { side, text }")];

        if (d.Id != id) throw Bad($"id {d.Id} does not match the file name {id}.json");
        if (d.RedC.Length == 0 || d.BlueC.Length == 0) throw Bad("coalitions needs at least one country on each side");
        if (d.RedAir.Length < 2 || d.BlueAir.Length < 2) throw Bad("airports needs at least two airfields on each side");
        return d;
    }

    // ---------- what the declaration cannot deliver ----------

    /// One line per problem the file cannot be built from; empty = startable. Only run for an installed map.
    public static List<string> Errors(Decl d, Theater th)
    {
        var r = new List<string>();
        var known = th.Bases.Where(b => b.Id > 0).ToList();
        foreach (var (side, list) in new[] { ("red", d.RedAir), ("blue", d.BlueAir), ("neutral", d.NeutralAir) })
            foreach (var a in list)
                if (!known.Any(k => k.Name.Equals(a, StringComparison.OrdinalIgnoreCase)))
                    r.Add($"airfield {a} ({side}) is not on {th.Map.Name}; the map has {string.Join(", ", known.Select(k => k.Name))}");
        foreach (var c in d.RedC.Concat(d.BlueC))
            if (!Mission.Countries.ContainsKey(c)) r.Add($"country {c} is not a DCS country we can spawn");
        foreach (var n in d.Names.Keys.Where(k => k is not ("red" or "blue" or "host") && !Mission.Countries.ContainsKey(k)))
            r.Add($"names: {n} is not a country and not red, blue or host");

        // the era: the date of the campaign decides what the order of battle may field
        void Age(string kind, string name, string what)
        {
            var sp = Era.Of(kind, name);
            if (d.Date.Year < sp.From || d.Date.Year > sp.To) r.Add($"{what} is not in service in {d.Date.Year} ({name}: {sp.From}-{sp.To})");
        }
        foreach (var t in d.Sqns.Select(q => q.Type).Concat(d.AirReinf.Select(a => a.Type)).Where(t => t.Length > 0).Distinct())
            Age(Airframe.Helo(t) ? "heli" : "plane", t, $"airframe {t}");
        foreach (var s in d.SamRed.Concat(d.SamBlue).Distinct()) Age("sam", s, $"SAM system {s}");
        foreach (var tpl in d.GroundRed.Concat(d.GroundBlue).Distinct())
            foreach (var v in Scenario.Templates[tpl].Distinct()) Age("tech", v, $"ground template {tpl} fields {v}");

        // squadrons: the aprons of an airfield hold two at most, so does a carrier deck
        foreach (var q in d.Sqns.Where(q => q.Base.Length > 0))
            if (!known.Any(k => k.Name.Equals(q.Base, StringComparison.OrdinalIgnoreCase))) r.Add($"squadron {q.Name} stands on {q.Base}, which is not an airfield of {th.Map.Name}");
        foreach (var g in d.Sqns.Where(q => q.Base.Length > 0).GroupBy(q => q.Base, StringComparer.OrdinalIgnoreCase))
            if (g.Count() > 2) r.Add($"airfield {g.Key} is given {g.Count()} squadrons, two at most");
        if (d.Sqns.Count(q => q.Carrier) > 2) r.Add($"{d.Sqns.Count(q => q.Carrier)} squadrons embark on one carrier deck, two at most");

        if (r.Count > 0) return r;
        if (Auto.Line(th, d, out var land, out _) == null)
        {
            r.Add("front line cannot be derived from the declared airports (no line puts every red airfield on one side and every blue airfield on the other)");
            return r;
        }
        bool Coast(double x, double z) => new[] { (3000.0, 0.0), (-3000.0, 0.0), (0.0, 3000.0), (0.0, -3000.0) }.Any(o => th.Water(x + o.Item1, z + o.Item2));
        // an objective has to name something the opening position can produce
        foreach (var g in d.Objectives)
        {
            if (g.Kind is "airsup" or "decapitate") continue;
            var place = g.Kind == "blockade" && g.Target.StartsWith("Port ") ? g.Target[5..] : g.Target;
            var t = land.FirstOrDefault(x => x.Name == place);
            if (g.Kind is "capture" or "hold" && t == null)
                r.Add($"objective {g.Kind} names {place}, which is not a place in the road network of {th.Map.Name}");
            else if (g.Kind == "airbase" && !known.Any(k => k.Name.Equals(place, StringComparison.OrdinalIgnoreCase)))
                r.Add($"objective airbase names {place}, which is not an airfield of {th.Map.Name}");
            else if (g.Kind == "blockade" && (t == null || !Coast(t.X, t.Z)))
                r.Add($"objective blockade needs a coastal place, {place} is not one");
        }
        bool Place(string name) => land.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        // the places a file names have to be places of this war: reinforcements march to them, launchers stand at them,
        // a held one already changed side - all are looked up by name when the opening position is built
        foreach (var (place, side) in d.Held)
            if (!Place(place)) r.Add($"held {place} ({side.Label()}) is not a place the war on {th.Map.Name} has; it has {string.Join(", ", land.Select(x => x.Name))}");
        foreach (var at in d.Rein.Where(x => x.At.Length > 0).Select(x => x.At).Concat(d.Rockets.Where(x => x.At.Length > 0).Select(x => x.At)).Distinct())
            if (!Place(at)) r.Add($"reinforcement or rocket position {at}: not a place the war on {th.Map.Name} has");
        foreach (var (side, at, _, _) in d.Gates)
            if (!Place(at)) r.Add($"gate {at} ({side.Label()}): not a place the war on {th.Map.Name} has");
        // a harbour town: water in front of it. The marker of a town on the shore can stand well inland (Sochi),
        // so the question is whether the sea lies within reach of the place, not whether its dot is wet.
        bool SeaNear(double x, double z) => Enumerable.Range(0, 16).Any(i => Geo.Move(new P(x, z), i * 22.5, 15000) is var q && th.Water(q.X, q.Z));
        foreach (var (side, at) in d.Ports)
        {
            var t = th.Towns.FirstOrDefault(x => x.Name.Equals(at, StringComparison.OrdinalIgnoreCase));
            if (t == null) r.Add($"port {at} ({side.Label()}): not a place of {th.Map.Name}");
            else if (!SeaNear(t.X, t.Z)) r.Add($"port {at} ({side.Label()}): the sea is more than 15 km from this place");
        }
        foreach (var (side, at, sys) in d.Decoys)
            if (!Place(at)) r.Add($"decoy {sys} {at} ({side.Label()}): not a place the war on {th.Map.Name} has");
        if (d.Cv.Lat != 0 && Geo.ToXZ(d.Cv.Lat, d.Cv.Lon) is var (cx, cz) && !th.Water(cx, cz)) r.Add($"carrier.at {d.Cv.Lat}, {d.Cv.Lon} is not on the sea");
        return r;
    }

    /// The same question without a loaded map: a map the DCS install does not have is a reason the campaign
    /// cannot be started, not an exception. Loading that map to check the file switches the projection, so it
    /// is borrowed and handed back - the campaign list of the start dialog is read while a war runs on another map.
    public static List<string> Errors(Decl d) => Theater.Installed(d.Map)
        ? Geo.Borrow(Theater.Def(d.Map), () => Errors(d, Theater.Get(d.Map)))
        : [$"map {d.Map} is not installed in DCS"];
}
