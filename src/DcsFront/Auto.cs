using System.Text.RegularExpressions;

namespace DcsFront;

/// Every further installed DCS map (Syria, Sinai, Kola, Afghanistan, Iraq, …) without a hand-made opening position:
/// projection computed from the beacons (Beacons.lua has x/z and lat/lon), places from beacons and radio (exact names and position),
/// towns and heights as for every map. Plus a generated opening position:
/// front straight across the middle of the places, Red attacks on up to three axes, targets and squadrons at the largest towns respectively places.
// ponytail: opening position by scheme (straight front, Russia against NATO); hand-made opening positions like Caucasus/Gulf per map as needed.
static class Auto
{
    static string Terr(string map) => Path.Combine(Theater.FindDcs(), @"Mods\terrains", map);
    static readonly Dictionary<string, MapDef?> Defs = [];
    static readonly Dictionary<string, Setup> Sets = [];

    /// Installed maps without own opening position whose data the campaign can read
    public static IEnumerable<string> Maps()
    {
        var d = Path.Combine(Theater.FindDcs(), @"Mods\terrains");
        return Directory.Exists(d) ? Directory.GetDirectories(d).Select(Path.GetFileName).OfType<string>().Where(m => !Theater.Maps.ContainsKey(m) && Def(m) != null) : [];
    }
    static bool Usable(string m) => new[] { "Beacons.lua", "Radio.lua", @"Map\towns.lua", @"extra\lightmap\lightmap.lua", @"extra\lightmap\lightmap.png" }.All(f => File.Exists(Path.Combine(Terr(m), f)));

    public static MapDef? Def(string map) { lock (Defs) return Defs.TryGetValue(map, out var d) ? d : Defs[map] = Usable(map) ? MakeDef(map, Terr(map)) : null; }

    static double N(string s) => double.Parse(s);
    public record Bcn(int Ab, string Name, string Type, double X, double Y, double Z, double Dir, double Lat, double Lon, int Ch, bool Geo);

    /// Beacons of the map: place id (airfieldN_k), type, position x/y/z, direction, lat/lon, TACAN channel
    public static List<Bcn> Beacons(string file)
    {
        var r = new List<Bcn>();
        foreach (var b in File.ReadAllText(file).Split("display_name").Skip(1))
        {
            var p = Regex.Match(b, @"position\s*=\s*\{\s*(-?[\d.]+)\s*,\s*(-?[\d.]+)\s*,\s*(-?[\d.]+)");
            if (!p.Success) continue;
            var g = Regex.Match(b, @"latitude\s*=\s*(-?[\d.]+)\s*,\s*longitude\s*=\s*(-?[\d.]+)");
            var ab = Regex.Match(b, @"beaconId\s*=\s*'airfield(\d+)_");
            r.Add(new Bcn(ab.Success ? int.Parse(ab.Groups[1].Value) : 0, Regex.Match(b, @"^\s*=\s*_\(\s*[""']([^""']*)").Groups[1].Value,
                Regex.Match(b, @"type\s*=\s*BEACON_TYPE_(\w+)").Groups[1].Value, N(p.Groups[1].Value), N(p.Groups[2].Value), N(p.Groups[3].Value),
                Regex.Match(b, @"direction\s*=\s*(-?[\d.]+)") is { Success: true } d ? N(d.Groups[1].Value) : 0,
                g.Success ? N(g.Groups[1].Value) : 0, g.Success ? N(g.Groups[2].Value) : 0,
                Regex.Match(b, @"channel\s*=\s*(\d+)") is { Success: true } c ? int.Parse(c.Groups[1].Value) : 0, g.Success));
        }
        return r;
    }

    /// Transverse mercator like DCS (WGS84, k0 0.9996): central meridian (half degrees) with the smallest remainder, offset = mean of the deviations
    public static (double Lon0, double FE, double FN, double Err) Fit(IList<(double Lat, double Lon, double X, double Z)> pts)
    {
        var best = (Lon0: 0.0, FE: 0.0, FN: 0.0, Err: double.MaxValue);
        double c = Math.Round(pts.Average(p => p.Lon));
        for (double l0 = c - 15; l0 <= c + 15; l0 += 0.5)
        {
            var off = pts.Select(p => Geo.Raw(p.Lat, p.Lon, l0) is var r ? (N: p.X - r.X, E: p.Z - r.Z) : default).ToList();
            double fn = off.Average(o => o.N), fe = off.Average(o => o.E);
            double err = Math.Sqrt(off.Average(o => (o.N - fn) * (o.N - fn) + (o.E - fe) * (o.E - fe)));
            if (err < best.Err) best = (l0, fe, fn, err);
        }
        return best;
    }

    /// Places from the taxiway networks (AirfieldsTaxiways\Name.rn4: chains of double triples x, height, z), id via the comment in Radio.lua.
    /// Centre = median of the points, runway = longest straight chain (from 500 m), span = 95 % of the points lie this close to the centre (helicopter places small).
    public static Dictionary<int, (double X, double Y, double Z, double Hdg, double Span)> Taxiways(string dir, string radio)
    {
        var r = new Dictionary<int, (double, double, double, double, double)>();
        var td = Path.Combine(dir, "AirfieldsTaxiways");
        if (!Directory.Exists(td)) return r;
        var ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(radio, @"--[ \t]*([^\r\n]+?)[ \t]*\r?\n\s*radioId\s*=\s*'airfield(\d+)_0'")) ids.TryAdd(m.Groups[1].Value, int.Parse(m.Groups[2].Value));
        foreach (var f in Directory.GetFiles(td, "*.rn4"))
        {
            var n = Path.GetFileNameWithoutExtension(f);
            if (!ids.TryGetValue(n, out int id)) continue;
            var b = File.ReadAllBytes(f);
            (double X, double Y, double Z)? Pt(int o)
            {
                double x = BitConverter.ToDouble(b, o), y = BitConverter.ToDouble(b, o + 8), z = BitConverter.ToDouble(b, o + 16);
                return Math.Abs(x) is > 100 and < 1.5e6 && Math.Abs(z) is > 100 and < 1.5e6 && y is > -500 and < 5000 ? (x, y, z) : null;
            }
            var chains = new List<List<(double X, double Y, double Z)>>(); var cur = new List<(double X, double Y, double Z)>();
            for (int o = 0; o + 24 <= b.Length;)
            {
                var p = Pt(o);
                if (p is not { } q || cur.Count > 0 && Geo.Dist(q.X, q.Z, cur[^1].X, cur[^1].Z) > 1500) { if (cur.Count > 1) chains.Add(cur); cur = []; }
                if (p is { } v) { cur.Add(v); o += 24; } else o += 4;
            }
            if (cur.Count > 1) chains.Add(cur);
            var pts = chains.SelectMany(c => c).ToList();
            if (pts.Count < 10) continue;
            static double Q(IEnumerable<double> v, double q) { var s = v.Order().ToList(); return s[(int)(q * (s.Count - 1))]; }
            double mx = Q(pts.Select(p => p.X), 0.5), mz = Q(pts.Select(p => p.Z), 0.5);
            var rwy = chains.Select(c => (c, D: Geo.Dist(c[0].X, c[0].Z, c[^1].X, c[^1].Z))).Where(x => x.D > 500 && x.D > 0.97 * x.c.Zip(x.c.Skip(1), (a, e) => Geo.Dist(a.X, a.Z, e.X, e.Z)).Sum())
                .OrderByDescending(x => x.D).Select(x => x.c).FirstOrDefault();
            double h = rwy == null ? 0 : (Math.Atan2(rwy[^1].Z - rwy[0].Z, rwy[^1].X - rwy[0].X) * 180 / Math.PI + 360) % 180;
            r[id] = (mx, Q(pts.Select(p => p.Y), 0.5), mz, h, Q(pts.Select(p => Geo.Dist(p.X, p.Z, mx, mz)), 0.95));
        }
        return r;
    }

    /// Map definition from the installation (dir = Mods\terrains\map)
    public static MapDef? MakeDef(string map, string dir)
    {
        var bs = Beacons(Path.Combine(dir, "Beacons.lua"));
        var geo = bs.Where(b => b.Geo).Select(b => (b.Lat, b.Lon, b.X, b.Z)).ToList();
        if (geo.Count < 3) return null;
        var (lon0, fe, fn, err) = Fit(geo);
        if (err > 500) return null;                                         // no TM projection as expected
        var radio = File.ReadAllText(Path.Combine(dir, "Radio.lua"));
        var comment = new Dictionary<int, string>(); var call = new Dictionary<int, string>();
        foreach (Match m in Regex.Matches(radio, @"radioId\s*=\s*'airfield(\d+)_0'[\s\S]*?callsign\s*=\s*\{\{\[""\w+""\]\s*=\s*\{_\(""([^""]+)""\)")) call[int.Parse(m.Groups[1].Value)] = m.Groups[2].Value;
        foreach (Match m in Regex.Matches(radio, @"--[ \t]*([^\r\n]+?)[ \t]*\r?\n\s*radioId\s*=\s*'airfield(\d+)_0'")) comment[int.Parse(m.Groups[2].Value)] = m.Groups[1].Value;
        string Name(int id, string? beacon)                                 // comment in Radio.lua, beacon, callsign – the first that is not an abbreviation in capital letters (OIBA, ADANA)
        {
            var c = new[] { comment.GetValueOrDefault(id), beacon == null ? null : Regex.Replace(beacon, "(?<=[a-z])(?=[A-Z])", " "), call.GetValueOrDefault(id) }
                .OfType<string>().Select(n => n.Replace('_', ' ').Trim()).Where(n => n.Length > 0).ToList();
            return c.FirstOrDefault(n => n != n.ToUpperInvariant()) ?? c.FirstOrDefault() ?? $"Airfield {id}";
        }
        var lines = new List<string>();
        var tac = new Dictionary<string, string>();
        var taxi = Taxiways(dir, radio);
        string Line(int id, string name, double x, double z, double elev, double h)
        {
            int r = (int)Math.Round(h / 10) % 36, o = (r + 18) % 36;
            return FormattableString.Invariant($"{id};{name.Replace(";", " ").Trim()};{x:0.0};{z:0.0};{Math.Max(0, elev):0};{h:0};{(r == 0 ? 36 : r):00}/{(o == 0 ? 36 : o):00}");
        }
        foreach (var g in bs.Where(b => b.Ab > 0).GroupBy(b => b.Ab).OrderBy(g => g.Key))
        {
            var on = g.Where(b => !b.Type.Contains("HOMER")).ToList();       // on the place: ILS, TACAN, VOR, RSBN; approach beacons lie km outside
            if (on.Count == 0) on = [.. g];
            var loc = g.FirstOrDefault(b => b.Type.Contains("LOCALIZER")) ?? g.FirstOrDefault(b => b.Type.Contains("GLIDESLOPE"));
            double h = loc != null ? (loc.Dir % 360 + 360) % 360 : taxi.TryGetValue(g.Key, out var tx) ? tx.Hdg : 0;
            var bn = g.Select(b => b.Name).Where(n => n.Length > 0).GroupBy(n => n).MaxBy(n => n.Count())?.Key;
            var name = Name(g.Key, bn);
            lines.Add(Line(g.Key, name, on.Average(b => b.X), on.Average(b => b.Z), on.Min(b => b.Y), h));
            if (g.FirstOrDefault(b => b.Type is "TACAN" or "VORTAC" && b.Ch > 0) is { } t) tac.TryAdd(name, $"{t.Ch}X");
        }
        foreach (var (id, t) in taxi.Where(t => t.Value.Span > 450 && !bs.Any(b => b.Ab == t.Key)).OrderBy(t => t.Key))   // places without beacons (helicopter places are small)
            lines.Add(Line(id, Name(id, null), t.X, t.Z, t.Y, t.Hdg));
        if (lines.Count < 2) return null;
        var entry = Path.Combine(dir, "entry.lua");
        var title = File.Exists(entry) && Regex.Match(File.ReadAllText(entry), @"\['localizedName'\]\s*=\s*""([^""]+)""") is { Success: true } ln ? ln.Groups[1].Value : map;
        return new MapDef(map, title, lon0, fe, fn, 0, string.Join('\n', lines), tac, MapGeo.Of(map).TownBox);
    }

    // ---------- erzeugte Startlage ----------

    const string Multi = "CAP,Escort,Sweep,Strike,SEAD,CAS,BAI,Interdiction,OCA";
    static readonly (Side S, string Type, string Name, int N, string Roles)[] Air =
    [
        (Side.Blue, "FA-18C_hornet", "VFA-87 Golden Warriors", 12, Multi), (Side.Blue, "F-16C_50", "480th FS Warhawks", 12, "SEAD,Strike,CAP,BAI,CAS"),
        (Side.Blue, "F-15C", "493rd FS Grim Reapers", 10, "CAP,Sweep,Escort"), (Side.Blue, "F-15ESE", "336th FS Rocketeers", 12, "Strike,Interdiction,OCA,BAI,CAS,Escort"),
        (Side.Blue, "F-14B", "VF-103 Jolly Rogers", 10, "CAP,Escort,Sweep,Strike"), (Side.Blue, "A-10C_2", "74th FS Flying Tigers", 10, "CAS,BAI,Interdiction"),
        (Side.Blue, "E-3A", "961st AACS", 2, "AWACS"), (Side.Blue, "KC135MPRS", "909th ARS (Basket)", 3, "Tanker"), (Side.Blue, "KC-135", "909th ARS (Boom)", 3, "Tanker"),
        (Side.Blue, "AH-64D_BLK_II", "1-227th ARB Apache", 8, "CAS,BAI"), (Side.Blue, "UH-1H", "Dustoff Company (CSAR)", 6, "CSAR"), (Side.Blue, "C-130J-30", "37th Airlift Squadron", 6, "Transport"),
        (Side.Red, "Su-27", "3rd Fighter Aviation Regiment", 12, "CAP,Sweep,Escort"), (Side.Red, "MiG-29S", "31st Fighter Aviation Regiment", 12, "CAP,Escort,Sweep"),
        (Side.Red, "Su-30", "3624th Air Base", 12, "Sweep,CAP,Strike,SEAD"), (Side.Red, "Su-24M", "559th Bomber Regiment", 10, "Strike,Interdiction,OCA,SEAD"),
        (Side.Red, "Su-25", "368th Assault Aviation Regiment", 12, "CAS,BAI"), (Side.Red, "Su-34", "47th Bomber Regiment", 12, "Strike,Interdiction,OCA,BAI"),
        (Side.Red, "A-50", "A-50 Squadron", 2, "AWACS"), (Side.Red, "Mi-24P", "55th Helicopter Regiment", 8, "CAS,BAI"), (Side.Red, "Mi-8MT", "Rescue Squadron (CSAR)", 4, "CSAR"),
        (Side.Red, "IL-76MD", "235th Transport Aviation Regiment", 4, "Transport"),
    ];
    static Setup Light(string map) => new()
    {
        Id = "auto-" + map, Map = map, Name = $"{Def(map)?.Name ?? map}: Generated War", BlueText = "Blue – NATO", RedText = "Red – Russia",
        Text = "Generated from the DCS map: front line through the middle of the airfields, Red attacks on up to three axes. Airfields, towns and targets come from the map itself.",
        Sqns = [.. Air.OrderBy(a => a.S != Side.Red).Select(a => (a.S, a.S == Side.Red ? "Russia" : "USA", a.Type, a.Name, 0, a.N, a.Roles))],
        Air = [.. Air.OrderBy(a => a.S != Side.Red).Select(a => (a.S, a.Type, a.Name, "", a.N, a.Roles, false))],   // no deck here: only a declaration has a ship at sea
    };

    /// For the selection (without loading the map)
    public static IEnumerable<Setup> List() => Maps().Select(Light);

    /// Complete opening position for "auto-map" (loads the map), otherwise null
    public static Setup? Get(string id) => id.StartsWith("auto-") ? For(Theater.Get(id[5..])) : null;

    /// The front line the map allows: a straight line through the airfields, Red on the north/east side, placed so that it
    /// cuts as many towns as possible. With a declaration only the lines that put every declared airfield on its declared
    /// side are admissible; null when there is none. Hands back the towns and airfields the scan used (For places the war from them).
    public static (double Cx, double Cz, double Ux, double Uz, double Split)? Line(Theater th, Decl? d, out List<Town> land, out List<Base> bases)
    {
        Geo.Use(th.Map);
        bases = [.. th.Bases.Where(b => b.Id > 0)];
        var unique = th.Towns.GroupBy(t => t.Name).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();   // duplicate town names are no good as a place
        land = th.Towns.Where(t => unique.Contains(t.Name) && !th.Water(t.X, t.Z) && !th.Clipped(t.X, t.Z)).ToList();
        if (bases.Count < 2 || land.Count < 10) throw new ArgumentException($"{th.Map.Name}: not enough airfields or towns for a generated war");
        double cx = bases.Average(p => p.X), cz = bases.Average(p => p.Z);
        var (score, ux, uz, split) = (-1, 1.0, 0.0, 0.0);
        for (int a = 0; a < 180; a += 15)
        {
            double ax = Math.Cos(a * Math.PI / 180), az = Math.Sin(a * Math.PI / 180);
            var ts = bases.Select(p => (p.X - cx) * ax + (p.Z - cz) * az).Order().ToList();
            foreach (var q in new[] { 0.35, 0.42, 0.5, 0.58, 0.65 })
            {
                int k = (int)Math.Round(q * (ts.Count - 1));
                double sp = (ts[k] + ts[Math.Min(k + 1, ts.Count - 1)]) / 2, fx = ax, fz = az;
                if (fx < -0.3 || Math.Abs(fx) <= 0.3 && fz < 0) (fx, fz, sp) = (-fx, -fz, -sp);   // Red on the north/east side, decided per candidate
                if (d != null && !bases.All(b => d.Red(b.Name) ? (b.X - cx) * fx + (b.Z - cz) * fz - sp > 0 : d.Blue(b.Name) ? (b.X - cx) * fx + (b.Z - cz) * fz - sp < 0 : true)) continue;
                double lm = bases.Average(p => -(p.X - cx) * fx + (p.Z - cz) * fz);
                int s = land.Count(t => Math.Abs((t.X - cx) * fx + (t.Z - cz) * fz - sp) < 15000 && Math.Abs(-(t.X - cx) * fz + (t.Z - cz) * fx - lm) < 220000);
                if (s > score) (score, ux, uz, split) = (s, fx, fz, sp);
            }
        }
        return score < 0 ? null : (cx, cz, ux, uz, split);
    }
    /// Generate the opening position for a loaded map (once per map, always the same: only hangs on places from the installation, towns and heights)
    public static Setup For(Theater th, Decl? d = null)
    {
        var key = d == null ? th.Map.Id : th.Map.Id + "/" + d.Id;
        lock (Sets) if (Sets.TryGetValue(key, out var have)) return have;
        if (Line(th, d, out var land, out var defs) is not var (cx, cz, ux, uz, split))
            throw new ArgumentException(d == null ? $"{th.Map.Name}: no front line through the airfields of this map" : $"campaign {d.Id}: no front line puts the declared airfields on their declared sides");
        double T(double x, double z) => (x - cx) * ux + (z - cz) * uz;     // depth: + Red, - Blue
        double L(double x, double z) => -(x - cx) * uz + (z - cz) * ux;    // across the front
        double D(double x, double z) => T(x, z) - split;
        Side SideAt(double x, double z) => D(x, z) > 0 ? Side.Red : Side.Blue;
        P At(double dep, double l) => new(cx + ux * (split + dep) - uz * l, cz + uz * (split + dep) + ux * l);

        string Ord(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
        // what the declaration may name instead of our defaults: templates, SAM systems, axes
        string TplOf(Side s, UK k, string def, int i)
        {
            var l = ((s == Side.Red ? d?.GroundRed : d?.GroundBlue) ?? []).Where(t => t.EndsWith("-" + k)).ToArray();
            return l.Length == 0 ? def : l[i % l.Length];
        }
        string SamOf(Side s, string def, int i)
        {
            var l = s == Side.Red ? d?.SamRed : d?.SamBlue;
            return l is null || l.Length == 0 ? def : l[i % l.Length];
        }
        bool Has(Side s, UK k) => (s == Side.Red ? d?.GroundRed : d?.GroundBlue) is { Length: > 0 } l && l.Any(t => t.EndsWith("-" + k));
        int RolePick = 0;
        var inEra = Airframe.Perfs.Keys.Where(t => Era.In(Airframe.Helo(t) ? "heli" : "plane", t, d?.Date ?? new DateTime(2000, 1, 1))).ToList();
        string Plane(string role)                          // an in-era airframe for this role, installed ones first
        {
            var can = inEra.Where(t => Airframe.Perfs[t].Roles.Split(',').Contains(role)).ToList();
            var fit = can.Where(t => th.Payloads.Keys.Contains(t)).ToList() is { Count: > 0 } inst ? inst : can;
            return fit.Count == 0 ? "" : fit[(RolePick++ * 7 + role.Length) % fit.Count];
        }
        static string KindOf(string role) => role switch { "CAP" or "Sweep" or "Escort" => "Fighter", "Strike" or "Interdiction" or "OCA" => "Bomber",
            "CAS" or "BAI" => "Assault", "AWACS" => "Early Warning", "Tanker" => "Refuelling", "CSAR" => "Rescue", "Transport" => "Airlift", _ => "Squadron" };
        string SqnName(Side s, string role, int i) => s == Side.Red ? $"{Ord(i + 1)} {KindOf(role)} Aviation Regiment" : $"{Ord(i + 1)} {KindOf(role)} Squadron";
        var band = land.Where(t => Math.Abs(D(t.X, t.Z)) < 140000).Select(t => L(t.X, t.Z)).Order().ToList();
        double lc = defs.Average(p => L(p.X, p.Z));
        double l0 = Math.Max(band.Count > 0 ? band[band.Count / 20] : lc - 100000, lc - 220000), l1 = Math.Min(band.Count > 0 ? band[band.Count * 19 / 20] : lc + 100000, lc + 220000);
        bool InWar(double x, double z) => Math.Abs(D(x, z)) < 140000 && L(x, z) > l0 - 20000 && L(x, z) < l1 + 20000;
        Town? Near(P p, double r, HashSet<string> used) => land.Where(t => !used.Contains(t.Name) && InWar(t.X, t.Z) && Geo.Dist(t.X, t.Z, p.X, p.Z) < r)
            .MinBy(t => Geo.Dist(t.X, t.Z, p.X, p.Z) - t.Light * 20);

        // axes: towns at ~20 km spacing, from back Red to back Blue
        var used = new HashSet<string>();
        var cands = new List<(double La, List<Town> Keys)>();
        for (double la = l0; la <= l1; la += 20000)                         // candidates across the front, the longest chains win
        {
            var seen = new HashSet<string>();
            var keys = new List<Town>();
            for (double dep = 90000; dep >= -90000; dep -= 20000)
                if (Near(At(dep, la), 18000, seen) is { } t) { keys.Add(t); seen.Add(t.Name); }
            keys = [.. keys.OrderByDescending(k => D(k.X, k.Z))];
            if (keys.Count(k => SideAt(k.X, k.Z) == Side.Red) >= 2 && keys.Count(k => SideAt(k.X, k.Z) == Side.Blue) >= 2) cands.Add((la, keys));
        }
        var pick = new List<(double La, List<Town> Keys)>();
        foreach (var c in cands.OrderByDescending(c => c.Keys.Count).ThenBy(c => Math.Abs(c.La - lc)))
            if (pick.Count < (d?.AxMax ?? 3) && pick.All(p => Math.Abs(p.La - c.La) >= 70000) && c.Keys.All(k => !used.Contains(k.Name))) { pick.Add(c); foreach (var k in c.Keys) used.Add(k.Name); }
        var axes = new List<(string Name, Side Push, string[] Keys)>();
        foreach (var (_, keys) in pick.OrderBy(p => p.La))
        {
            var n = axes.Count;
            var push = (d?.AxPush ?? []).Length > n ? d!.AxPush[n] : Side.Red;
            axes.Add(((d?.AxNames ?? []).Length > n ? d!.AxNames[n] : $"Axis {n + 1} ({keys.First(k => SideAt(k.X, k.Z) == Side.Blue).Name})", push, [.. keys.Select(k => k.Name)]));
        }
        // a declared template pool gets a neutral unit name, our default keeps the curated one
        string UnitName(Side s, UK k, int i, int div) => Has(s, k)
            ? $"{Ord(s == Side.Red ? div : i + 1)} {new[] { "Tank", "Mechanized", "Motorized", "Artillery", "Air Defense" }[(int)k]} Bn"
            : s == Side.Red
                ? k switch { UK.Mech => $"{Ord(div)} Motor Rifle Div {Ord(div * 10 + 3)} Rgt", UK.Armor => $"{Ord(div)} Motor Rifle Div Tank Bn",
                    UK.Shorad => $"{Ord(div)} Div Air Defense Rgt", UK.Art => $"{Ord(div)} Div Artillery Rgt", _ => $"{Ord(div)} Motorized Bn" }
                : k switch { UK.Mech => $"{Ord(i + 1)} Bde Combat Team 1st Bn", UK.Armor => $"{Ord(i + 1)}/{Ord(64 + i)} Armor (US) Tank Bn",
                    UK.Shorad => $"{Ord(i + 1)} Bde Air Defense", UK.Art => $"{Ord(i + 1)}/{Ord(41 + i)} FA (US) Artillery Bn", _ => $"{Ord(i + 1)}/{Ord(2 + i)} SCR (US) Stryker Bn" };
        string ReserveName(Side s, UK k, int i, int div) => Has(s, k) ? $"{Ord(s == Side.Red ? div : i + 1)} {new[] { "Tank", "Mechanized", "Motorized", "Artillery", "Air Defense" }[(int)k]} Bn"
            : s == Side.Red ? $"{Ord(div)} Div {Ord(div * 10 + 4)} Rgt" : $"{Ord(i + 1)}/{Ord(2 + i)} SCR (US) Stryker Bn";

        // units: per axis in front mech/tanks/air defence, behind it artillery and reserve
        var oob = new List<(Side S, UK K, int Ax, string Role, string At, string Tpl, string Name)>();
        var redRes = new List<string>(); var blueRes = new List<string>();
        for (int i = 0; i < axes.Count; i++)
        {
            var k = axes[i].Keys;
            var sides = k.Select(n => land.First(t => t.Name == n)).Select(t => SideAt(t.X, t.Z)).ToList();
            int rf = sides.LastIndexOf(Side.Red), bf = sides.IndexOf(Side.Blue);
            string rb = k[Math.Max(0, rf - 1)], rr = k[Math.Max(0, rf - 2)], bb = k[Math.Min(k.Length - 1, bf + 1)], br = k[Math.Min(k.Length - 1, bf + 2)];
            redRes.Add(rr); blueRes.Add(br);
            int div = 19 + i * 23;
            oob.AddRange([
                (Side.Red, UK.Mech, i, "front", k[rf], TplOf(Side.Red, UK.Mech, "RU-Mech", i), UnitName(Side.Red, UK.Mech, i, div)),
                (Side.Red, UK.Armor, i, "front", k[rf], TplOf(Side.Red, UK.Armor, "RU-Armor", i), UnitName(Side.Red, UK.Armor, i, div)),
                (Side.Red, UK.Shorad, i, "front", k[rf], TplOf(Side.Red, UK.Shorad, "RU-Shorad", i), UnitName(Side.Red, UK.Shorad, i, div)),
                (Side.Red, UK.Art, i, "front", rb, TplOf(Side.Red, UK.Art, "RU-Art", i), UnitName(Side.Red, UK.Art, i, div)),
                (Side.Red, UK.Mech, i, "reserve", rr, TplOf(Side.Red, UK.Mech, "RU-Mech", i + 1), ReserveName(Side.Red, UK.Mech, i, div)),
                (Side.Blue, UK.Mech, i, "front", k[bf], TplOf(Side.Blue, UK.Mech, "US-Mech", i), UnitName(Side.Blue, UK.Mech, i, div)),
                (Side.Blue, UK.Armor, i, "front", k[bf], TplOf(Side.Blue, UK.Armor, "US-Armor", i), UnitName(Side.Blue, UK.Armor, i, div)),
                (Side.Blue, UK.Shorad, i, "front", k[bf], TplOf(Side.Blue, UK.Shorad, "US-Shorad", i), UnitName(Side.Blue, UK.Shorad, i, div)),
                (Side.Blue, UK.Art, i, "front", bb, TplOf(Side.Blue, UK.Art, "US-Art", i), UnitName(Side.Blue, UK.Art, i, div)),
                (Side.Blue, UK.Motor, i, "reserve", br, TplOf(Side.Blue, UK.Motor, "US-Motor", i), ReserveName(Side.Blue, UK.Motor, i, div)),
            ]);
        }

        // targets per side: depots, plants, HQs, radar, ports, air defence at the largest towns
        var objs = new List<(OK K, Side S, string At, string Name, double Value, string Sys)>();
        var taken = new HashSet<string>();
        void Obj(OK k, Side s, string at, string name, double v, string sys = "") { if (taken.Add(name)) objs.Add((k, s, at, name, v, sys)); }
        bool Coast(Town t) => new[] { (3000.0, 0.0), (-3000.0, 0.0), (0.0, 3000.0), (0.0, -3000.0) }.Any(o => th.Water(t.X + o.Item1, t.Z + o.Item2));
        // a harbour needs water in front of it that a freighter can reach without crossing the land: without such an approach
        // the place is a coast town, not a port. The approach is water, not the front line's half-plane:
        // who holds the shore decides the port, the lane only has to stay on water.
        List<P> Approach(Town t) => Enumerable.Range(0, 24).SelectMany(i => new[] { 60000.0, 100000, 150000 }.Select(d => Geo.Move(new P(t.X, t.Z), i * 15, d)))
            .Where(q => th.Water(q.X, q.Z) && Scenario.Lane(th, q.X, q.Z, t.X, t.Z)).ToList();
        var decoys = new List<(Side S, string At, string Name, string Sys)>();
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            bool red = s == Side.Red;
            var dry = land.Where(t => SideAt(t.X, t.Z) == s && !th.Sea(t.X, t.Z)).OrderByDescending(t => t.Light).ToList();   // a place standing on water holds no depot, no HQ and no launcher
            var mine = dry.Count > 0 ? dry : land.Where(t => SideAt(t.X, t.Z) == s).OrderByDescending(t => t.Light).ToList();
            double Depth(Town t) => Math.Abs(D(t.X, t.Z));
            var res = red ? redRes : blueRes;
            var army = mine.FirstOrDefault(t => InWar(t.X, t.Z) && Depth(t) is > 50000 and < 135000) ?? mine.First();
            var hq = mine.FirstOrDefault(t => Depth(t) > 80000 && t != army) ?? army;
            var plants = mine.Where(t => Depth(t) > 60000 && t != army && t != hq).Take(3).ToList();
            var radars = mine.Where(t => Depth(t) is > 35000 and < 110000 && t != army).Take(3).ToList();
            List<Town> harbour = d?.Ports.Length > 0
                ? [.. d!.Ports.Where(p => p.S == s).Select(p => th.Towns.FirstOrDefault(t => t.Name.Equals(p.At, StringComparison.OrdinalIgnoreCase))).Where(t => t != null).Select(t => t!)]   // a harbour town may stand on the water line, so it need not be in `land`
                : [.. new[] { mine.Where(Coast).Select(t => (t, Reach: Approach(t).Count)).FirstOrDefault(x => x.Reach > 0).t }.Where(t => t != null).Select(t => t!)];   // the harbour of a side: the largest coastal place its freighters can reach by water
            Obj(OK.Depot, s, army.Name, $"Army Depot {army.Name}", 4);
            foreach (var r in res.Distinct()) Obj(OK.Depot, s, r, $"Forward Depot {r}", 3);
            for (int i = 0; i < plants.Count; i++) Obj(OK.Factory, s, plants[i].Name, i == 0 ? $"Arms Plant {plants[i].Name}" : $"Refinery {plants[i].Name}", i == 0 ? 4 : 3);
            Obj(OK.Cp, s, hq.Name, red ? $"HQ Southern Front {hq.Name}" : $"General Staff {hq.Name}", 5);
            Obj(OK.Cp, s, army.Name, $"Command Post {army.Name}", 4);
            foreach (var t in harbour.Where(t => Approach(t).Count > 0)) Obj(OK.Port, s, t.Name, $"Port {t.Name}", 4);
            foreach (var r in radars) Obj(OK.Ewr, s, r.Name, $"Radar {r.Name}", 3, red ? "EWR-RU" : "EWR-BL");
            var sa = red ? new[] { "SA-10", "SA-15", "SA-11", "SA-6" } : new[] { "Patriot", "Patriot", "Hawk", "NASAMS" };
            string Sam(int i) => SamOf(s, sa[Math.Min(i, sa.Length - 1)], i);
            Obj(OK.Sam, s, army.Name, $"{Sam(0)} {army.Name}", 5, Sam(0));
            Obj(OK.Sam, s, hq.Name, $"{Sam(1)} {hq.Name}", red ? 2 : 5, Sam(1));
            int sm = 2;
            foreach (var r in res.Distinct().Take(2)) { var sy = Sam(sm++); Obj(OK.Sam, s, r, $"{sy} {r}", red ? 4 : 3, sy); }
            foreach (var r in res.Distinct().Skip(2).Take(1).Concat(radars.Take(1).Select(t => t.Name))) { var sy = Sam(sm); Obj(OK.Sam, s, r, $"{sy} {r}", 3, sy); }
            if (d?.Decoys.Length > 0)
                foreach (var g in d!.Decoys.Where(g => g.S == s)) decoys.Add((s, g.At, $"{g.Sys} {g.At}", g.Sys));
            else if (axes.Count > 0)
            {
                var k = axes[0].Keys; var sides = k.Select(n => SideAt(land.First(t => t.Name == n).X, land.First(t => t.Name == n).Z)).ToList();
                var at = red ? k[Math.Max(0, sides.LastIndexOf(Side.Red) - 1)] : k[Math.Min(k.Length - 1, sides.IndexOf(Side.Blue) + 1)];
                if (!taken.Contains($"{Sam(3)} {at}")) decoys.Add((s, at, $"{Sam(3)} {at}", Sam(3)));
            }
        }

        // supply: road from the rear (start/end of the middle axis), shipping from sea to the ports
        var gates = new List<(Side S, string At, double Mun, double Pol)>();
        var reinf = new List<(int H, Side S, UK K, string At, string Tpl, string Name, int N)>();
        string rearR = "", rearB = "";
        if (axes.Count > 0)
        {
            var mid = axes[axes.Count / 2].Keys;
            rearR = mid[0]; rearB = mid[^1];
            if (d?.Gates.Length > 0) gates.AddRange(d!.Gates);                                 // the file names where its supplies come in from outside the map
            else { gates.Add((Side.Red, mid[0], 250, 350)); gates.Add((Side.Blue, mid[^1], 300, 450)); }
            reinf.AddRange([(24, Side.Red, UK.Armor, mid[0], "RU-Armor", "1st Guards Tank Army 1st Bn", 1), (48, Side.Red, UK.Mech, mid[0], "RU-Mech", "76th Airborne Div 104th Rgt", 1),
                (72, Side.Red, UK.Art, mid[0], "RU-Art", "1st Guards Tank Army Artillery Bn", 1), (30, Side.Blue, UK.Mech, mid[^1], "US-Mech", "2/7 Inf (US) Bradley Bn", 1),
                (54, Side.Blue, UK.Armor, mid[^1], "US-Armor", "3/69 Armor (US) Tank Bn", 1), (96, Side.Blue, UK.Art, mid[^1], "US-Art", "1/41 FA (US) Artillery Bn", 1)]);
        }
        string Rear(Side s) => s == Side.Red ? rearR : rearB;
        var sea = new List<(Side S, double X, double Z, string From)>();
        foreach (var (k, s, at, _, _, _) in objs.Where(o => o.K == OK.Port))
        {
            var t = th.Towns.First(x => x.Name == at);
            var cand = Approach(t);
            if (cand.Count == 0) continue;                                        // no water in front of this place: not a harbour, no freighter
            // the entry point of a harbour: the nearest open-water point whose lane to the quay stays water to the last kilometre
            var gate = (cand.Where(q => Scenario.Lane(th, q.X, q.Z, t.X, t.Z, 8000)).ToList() is { Count: > 0 } strict ? strict : cand).MinBy(q => Geo.Dist(q.X, q.Z, t.X, t.Z))!;
            sea.Add((s, Math.Round(gate.X), Math.Round(gate.Z), ""));
        }

        // places: side by position or by the declaration; squadrons in front (ground attack, helicopters), in the rear (AWACS, tankers, transport), otherwise in turn
        var bases = th.Bases.Where(b => b.Id > 0).ToList();
        bool Own(Base b, Side s) => (d == null ? SideAt(b.X, b.Z) : d.Red(b.Name) ? Side.Red : d.Blue(b.Name) ? Side.Blue : Side.None) == s;   // a declaration names its airfields; unlisted and neutral ones stay out of the war
        string Rc = d?.RedC.FirstOrDefault() ?? "Russia", Bc = d?.BlueC.FirstOrDefault() ?? "USA";
        var sqns = new List<(Side S, string Country, string Type, string Name, int Base, int N, string Roles)>();
        int Cap(Base b) => th.Parking.TryGetValue(b.Id, out var p) ? (p.Count >= 6 ? 2 : 1) : b.Rwy.Split('/').Length >= 2 ? 2 : 1;   // aprons from the map, else the runways
        string CarrierPlane() { var l = inEra.Where(t => t.StartsWith("F-14") || t is "FA-18C_hornet" or "Su-33").ToList(); return l.Count > 0 ? l[RolePick++ % l.Count] : Plane("CAP"); }
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            var mine = bases.Where(b => Own(b, s)).OrderBy(b => Math.Abs(D(b.X, b.Z))).ToList();     // front airfield first
            var back = mine.Where(b => Math.Abs(D(b.X, b.Z)) > 25000).ToList() is { Count: > 0 } far ? far : mine;
            var full = new Dictionary<int, int>();
            int Slot(string airfield, string role)
            {   // the named airfield when it has an apron left, otherwise the nearest own one with room
                var want = mine.FirstOrDefault(b => b.Name.Equals(airfield, StringComparison.OrdinalIgnoreCase))
                    ?? (role is "AWACS" or "Tanker" or "Transport" ? back[^1] : back[0]);
                var ok = full.GetValueOrDefault(want.Id) < Cap(want) ? want : mine.FirstOrDefault(b => full.GetValueOrDefault(b.Id) < Cap(b));
                if (ok == null) return -1;
                full[ok.Id] = full.GetValueOrDefault(ok.Id) + 1;
                return ok.Id;
            }
            int n = 0;
            if (d == null)                                        // a generated war keeps the standing outfit with its real names
                foreach (var a in Air.Where(a => a.S == s))
                {
                    var b = a.Roles is "AWACS" or "Tanker" or "Transport" ? back[^1] : Airframe.Helo(a.Type) || a.Roles.StartsWith("CAS") ? back[0] : back[n++ % back.Count];
                    sqns.Add((s, s == Side.Red ? Rc : Bc, a.Type, a.Name, b.Id, a.N, a.Roles));
                }
            foreach (var q in (d?.Sqns ?? []).Where(q => q.S == s))
            {
                var type = q.Type.Length > 0 ? q.Type : q.Carrier ? CarrierPlane() : Plane(q.Roles.Split(',')[0]);
                if (type.Length == 0) continue;
                var role = q.Roles.Length > 0 ? q.Roles : Airframe.Perfs[type].Roles;
                var id = Slot(q.Base, role.Split(',')[0]);
                if (id < 0) continue;                             // no apron left anywhere: the squadron does not stand
                sqns.Add((s, s == Side.Red ? Rc : Bc, type, q.Name.Length > 0 ? q.Name : SqnName(s, role.Split(',')[0], full[id]), id, Math.Clamp(q.N, 1, 24), role));
            }
            if (d == null) continue;
            foreach (var r in new[] { "AWACS", "Tanker", "CSAR", "Transport" })   // the orbits and the rescue flight every side needs, at the rear
            {
                if (sqns.Any(q => q.S == s && q.Roles.Split(',').Contains(r))) continue;
                var t = Plane(r);
                if (t.Length == 0) continue;
                var id = Slot("", r);
                if (id < 0) continue;
                sqns.Add((s, s == Side.Red ? Rc : Bc, t, SqnName(s, r, full[id]), id, r == "AWACS" ? 2 : r == "Tanker" ? 3 : 4, Airframe.Perfs[t].Roles));
            }
            string[] fwd = ["CAS", "CAP", "Strike", "CAP", "Strike"];
            for (int i = 0; i < mine.Count; i++)                   // every own airfield gets a squadron: attack forward, then fighters
            {
                if (full.GetValueOrDefault(mine[i].Id) >= Cap(mine[i])) continue;
                var r = fwd[i % fwd.Length];
                var t = Plane(r);
                if (t.Length == 0) continue;
                full[mine[i].Id] = full.GetValueOrDefault(mine[i].Id) + 1;
                sqns.Add((s, s == Side.Red ? Rc : Bc, t, SqnName(s, r, full[mine[i].Id]), mine[i].Id, 8 + i % 5, Airframe.Perfs[t].Roles));
            }
        }
        Base Bull(Side s) { var m = bases.Where(b => Own(b, s)).ToList(); double mx = m.Average(b => b.X), mz = m.Average(b => b.Z); return m.MinBy(b => Geo.Dist(b.X, b.Z, mx, mz))!; }
        P Pt(double dd, double l) => At(dd, l);
        P Place(string name) => th.Towns.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } t ? new P(t.X, t.Z) : new P(0, 0);
        int BaseOf(Side s, string air) => bases.FirstOrDefault(b => Own(b, s) && b.Name.Equals(air, StringComparison.OrdinalIgnoreCase))?.Id ?? sqns.First(q => q.S == s).Base;
        string Unit(int k) => new[] { "Tank", "Mechanized", "Motorized", "Artillery", "Air Defense" }[k];
        var geo = MapGeo.Of(th.Map.Id);
        var (la0, _) = Geo.ToLL(cx, cz);
        var set = (d == null ? Light(th.Map.Id) : d.Light()) with
        {
            Start = d?.Opening ?? $"War on {th.Map.Name}: Russian forces attack across the front. NATO defends.",
            RedC = Rc, BlueC = Bc, BlueSite = Bc, RedIds = d == null ? [0] : [.. d.RedC.Select(c => Mission.Countries[c])], BlueIds = d == null ? [2] : [.. d.BlueC.Select(c => Mission.Countries[c])],
            BullBlue = new(Bull(Side.Blue).X, Bull(Side.Blue).Z), BullRed = new(Bull(Side.Red).X, Bull(Side.Red).Z),
            Owner = (lat, lon) => Geo.ToXZ(lat, lon) is var (x, z) ? SideAt(x, z) : Side.None, InWar = InWar,
            BlueBases = [.. bases.Where(b => Own(b, Side.Blue)).Select(b => b.Id)], Neutral = [.. d == null ? [] : bases.Where(b => d.Neutral(b.Name)).Select(b => b.Id)],
            AirReinf = d?.AirReinf.Length > 0
                ? [.. d!.AirReinf.Select(a => (a.H, a.S, a.S == Side.Red ? Rc : Bc, a.Type, a.Name.Length > 0 ? a.Name : SqnName(a.S, a.Roles.Split(',')[0], 0),
                        BaseOf(a.S, a.Base), a.N, a.Roles))]
                : [(36, Side.Blue, "USA", "F-15C", "44th FS Vampire Bats", sqns.First(q => q.S == Side.Blue).Base, 10, "CAP,Sweep,Escort"),
                   (48, Side.Red, "Russia", "Su-34", "277th Bomber Regiment", sqns.First(q => q.S == Side.Red).Base, 12, "Strike,Interdiction,OCA,BAI")],
            Axes = [.. axes], Oob = [.. oob], Objs = [.. objs], Decoys = [.. decoys], Gates = [.. gates], Sea = [.. sea], Sqns = [.. sqns],
            Air = [.. sqns.Select(q => (q.S, q.Type, q.Name, bases.FirstOrDefault(b => b.Id == q.Base)?.Name ?? "", q.N, q.Roles,
                   d != null && d.Cv.Lat != 0 && (d.CarrierSqns.Length == 0 ? Scenario.DeckAny(q.Type) : d.CarrierSqns.Contains(q.Name, StringComparer.OrdinalIgnoreCase))))],   // the deck of the declaration's ship: the LHA takes the Harriers and the helicopters
            Passes = geo.Passes, Snow = geo.Snow, SnowText = geo.SnowText, Rail = geo.Rail, Bridges = geo.Bridges,
            Reinf = d?.Rein.Length > 0 ? [.. d!.Rein.Select(x => (x.H, x.S, Enum.Parse<UK>(x.Kind), x.At.Length > 0 ? x.At : Rear(x.S), x.Tpl,
                       x.Name.Length > 0 ? x.Name : $"{Unit((int)Enum.Parse<UK>(x.Kind))} Bn", x.N))] : [.. reinf],
            Tels = [.. (d?.Rockets ?? []).Select(x => (x.S, x.At.Length > 0 ? x.At : Rear(x.S), x.N, x.Sys))],
            Rockets = [.. (d?.Rockets ?? []).Select(x => (x.S, $"{x.Sys} launcher {(x.At.Length > 0 ? x.At : Rear(x.S))}-1", x.PerDay))],
            Held = [.. d?.Held ?? []], Join = [.. d?.Join ?? []], Cv = d?.Cv ?? (0, 0), CarrierSqns = [.. d?.CarrierSqns ?? []],
            Names = d == null ? [] : d.Names.Where(p => p.Key is not ("red" or "blue" or "host")).ToDictionary(p => p.Key, p => p.Value),
            Cargo = (d?.Cargo ?? []).Length == 0 ? _ => (400.0, 400.0)
                  : p => d!.Cargo.FirstOrDefault(c => c.At.Length > 0 && p.Name.Contains(c.At, StringComparison.OrdinalIgnoreCase)) is (var at, var mun, var pol) && at is { Length: > 0 } ? (mun, pol) : (400.0, 400.0),
            Support = (d?.Support ?? []).Length > 0
                ? [.. d!.Support.Select((o, i) => { var p = o.At.Length > 0 ? Place(o.At) : Pt(o.S == Side.Red ? 130000 : -120000 - 20000 * i, lc + (i % 2) * 80000); return (o.S, o.Name, p.X, p.Z, o.Alt, o.Task); })]
                : [(Side.Blue, "Magic", Pt(-120000, lc).X, Pt(-120000, lc).Z, 9000, "AWACS"), (Side.Blue, "Texaco", Pt(-90000, lc - 80000).X, Pt(-90000, lc - 80000).Z, 7000, "Tanker"),
                   (Side.Blue, "Shell", Pt(-90000, lc + 80000).X, Pt(-90000, lc + 80000).Z, 7600, "Tanker"), (Side.Red, "A-50", Pt(130000, lc).X, Pt(130000, lc).Z, 9000, "AWACS")],
            Caps = (d?.Caps ?? []).Length > 0
                ? [.. d!.Caps.Select(c => { var p = c.At.Length > 0 ? Place(c.At) : new P(0, 0); return (c.Name, c.Ax, c.Night, c.S, p.X, p.Z); })]
                : axes.Count >= 2 ? [("Front A", 0, true, Side.None, 0, 0), ("Front B", axes.Count - 1, false, Side.None, 0, 0)]
                 : axes.Count == 1 ? [("Front", 0, true, Side.None, 0, 0)]
                 : [("Front", -1, true, Side.Blue, Pt(-50000, lc).X, Pt(-50000, lc).Z), ("Front", -1, true, Side.Red, Pt(50000, lc).X, Pt(50000, lc).Z)],
            RedNames = d?.Names.GetValueOrDefault("red") ?? Callsigns.RedNames, BlueNames = d?.Names.GetValueOrDefault("blue") ?? Callsigns.UsNames,
            BlueFirst = Callsigns.UsFirst, HostNames = d?.Names.GetValueOrDefault("host") ?? Callsigns.UsNames,
            Temp = Math.Round(Math.Clamp(40 - 0.6 * la0, -10, 32)),
        };
        lock (Sets) Sets[key] = set;
        return set;
    }
}
