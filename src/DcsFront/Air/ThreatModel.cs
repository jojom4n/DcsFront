namespace DcsFront;

/// The air defence a side knows about: threat rings with engagement bands over the
/// ground the launcher stands on, enemy fighter patrols, and the difficulty their
/// coverage adds up to for a route or a planned offer.

public record Threat(string Name, double X, double Z, double R, double Leth, double MinR = 0, bool IR = false, double MinAlt = 0, double MaxAlt = 0, double Gnd = 0)
{
    /// Effective engagement range at one height: inside the band MinAlt..MaxAlt equal to R, outside 0 (ceiling of the missile); without band data = constant R.
    /// H_min/H_max are heights above the ground the launcher stands on – the band counts over AGL, not over sea level.
    public double RangeAt(double alt) => MaxAlt <= 0 || (alt - Gnd >= MinAlt && alt - Gnd <= MaxAlt) ? R : 0;
}

static class ThreatModel
{
/// Where a side suspects an object: own = true, enemy = last sighting (SAMs relocate).
public static P Seen(World w, Side s, Obj o) => o.Side != s && w.Intel(s).TryGetValue($"O{o.Id}", out var k) ? new(k.X, k.Z) : new(o.X, o.Z);

/// Known enemy air defence of a side: full list with engagement bands (R = nominal value of the weapon, RangeAt cuts by band and radar horizon).
public static List<Threat> Threats(World w, Side s)
{
    var know = w.Intel(s);
    var l = new List<Threat>();
    foreach (var o in w.Objs.Where(o => o.Side == s.Enemy() && o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles > 0 && know.ContainsKey($"O{o.Id}")))
    {
        var k = know[$"O{o.Id}"];
        l.Add(new(o.Name, k.X, k.Z, o.Range, Scenario.Leth(o.Sys), o.MinRange, o.IsIR, o.MinAlt, o.MaxAlt, w.Th.Height(k.X, k.Z)));   // known site, not the true one
    }
    foreach (var u in w.Units.Where(u => u.Side == s.Enemy() && u.Kind == UK.Shorad))
        if (know.TryGetValue($"U{u.Id}", out var k)) l.Add(new($"Air defense {u.Name}", k.X, k.Z, 9000, 1.5, MaxAlt: 3800, Gnd: w.Th.Height(k.X, k.Z)));   // guns and IR missiles: no minimum range, low ceiling
    foreach (var c in w.Convoys.Where(c => c.Navy && c.Side == s.Enemy() && know.ContainsKey($"C{c.Id}")))   // ship-borne air defense
        l.Add(new(c.Name, know[$"C{c.Id}"].X, know[$"C{c.Id}"].Z, FrontGeo.NavyRange(c), 2));
    return l;
}
/// The same list at one height: R = effective range there, threats outside their band fall away.
public static List<Threat> Threats(World w, Side s, double alt) => Threats(w, s).Select(t => t with { R = t.RangeAt(alt) }).Where(t => t.R > 0).ToList();

/// Effective engagement range of a SAM at a height (m): full range inside the band MinAlt..MaxAlt (ceiling of the missile), outside 0 —
/// flat, as with the DCS AI (max_trg_alt) and the DTC weapon ring. The band counts over the ground of the site itself.
public static double RangeAt(Obj o, double alt, double gnd) => o.Range <= 0 || (o.MaxAlt > 0 && (alt - gnd < o.MinAlt || alt - gnd > o.MaxAlt)) ? 0 : o.Range;

/// Real enemy air defence without fog of war (true sites, full range) – for the mission rating, so the player gets no surprises.
public static List<Threat> RealThreats(World w, Side s, double alt)
{
    var l = new List<Threat>();
    foreach (var o in w.Objs.Where(o => o.Side == s.Enemy() && o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles > 0))
        if (alt < o.MaxAlt) l.Add(new(o.Name, o.X, o.Z, o.Range * (alt < 1500 ? 0.45 : 1), Scenario.Leth(o.Sys)));
    foreach (var u in w.Units.Where(u => u.Side == s.Enemy() && u.Kind == UK.Shorad))
        if (alt < 3800) l.Add(new($"Air defense {u.Name}", u.X, u.Z, 9000, 1.5));
    foreach (var c in w.Convoys.Where(c => c.Navy && c.Side == s.Enemy()))
        l.Add(new(c.Name, c.X, c.Z, FrontGeo.NavyRange(c), 2));
    return l;
}

/// Difficulty of a planned package (1-4 stars) for the UI: real enemy air defense (no fog of war) near the route (summed by lethality) plus route length.
public static int Stars(World w, Pkg pkg)
{
    double sc = 0;
    foreach (var id in pkg.Flights)
    {
        if (w.Flights.FirstOrDefault(f => f.Id == id) is not { } f) continue;
        double km = f.Route.Zip(f.Route.Skip(1)).Sum(s => Geo.Dist(s.First.X, s.First.Z, s.Second.X, s.Second.Z) / 1000);
        var th = RealThreats(w, f.Side, 5000).Where(t => f.Route.Zip(f.Route.Skip(1)).Any(seg => Geo.SegDist(new P(t.X, t.Z), new P(seg.First.X, seg.First.Z), new P(seg.Second.X, seg.Second.Z)) < t.R + 10000)).Sum(t => t.Leth) + (km > 800 ? 2 : km > 400 ? 1 : 0);
        sc = Math.Max(sc, th);
    }
    return sc >= 14 ? 4 : sc >= 8 ? 3 : sc >= 4 ? 2 : 1;
}

/// Difficulty of a new offer (1-4 stars): real enemy air defense covering the target (no fog of war, summed by lethality) plus the distance to fly.
public static int StarsOffer(World w, Offer o)
{
    double km = o.Nm * 1.852;
    double sc = RealThreats(w, w.Player, 5000).Where(t => t.Name != Stations.TargetName(w, o.Kind, o.Id) && Geo.Dist(t.X, t.Z, o.X, o.Z) < t.R + 10000).Sum(t => t.Leth) + (km > 800 ? 2 : km > 400 ? 1 : 0);
    return sc >= 14 ? 4 : sc >= 8 ? 3 : sc >= 4 ? 2 : 1;
}

/// Known enemy fighters: patrols (sighting < 30 min) and airfields with fighter squadrons – for flying around and for Sweep/escort.
public static List<Threat> AirThreats(World w, Side s)
{
    var know = w.Intel(s);
    var l = w.Flights.Where(f => f.Side != s && Loadout.A2A.Contains(f.Task) && AirCombat.Up(f) && know.TryGetValue($"F{f.Id}", out var k) && k.T > w.Time.AddMinutes(-30))
        .Select(f => new Threat($"{f.Alive}× fighters", know[$"F{f.Id}"].X, know[$"F{f.Id}"].Z, 40000, 3)).ToList();
    l.AddRange(w.Objs.Where(o => o.Kind == OK.Airbase && o.Side != s && o.Health > 0.35 && w.Sqns.Any(q => q.Base == o.Id && q.Roles.Contains("CAP") && q.Ac > 0))
        .Select(o => new Threat($"Fighter base {o.Name}", o.X, o.Z, 25000, 2)));
    return l;
}

    /// Standoff jamming: own "Jammer" flight covers the package against a radar out to this distance. A property of the
    /// pod and the radar band, not of the site: what the site can still do inside this bubble is governed by the burn-through rule in Flies.
    public const double JamStandoff = 120_000;
}
