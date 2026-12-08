namespace DcsFront;
/// Downed aircrew: search and rescue, capture, who flew what.

class Sar
{

    public static Sqn SqnOf(World w, Flight f) => w.Sqns.First(q => q.Id == f.Sqn);

    public static Pilot PilotOf(World w, Downed d) => d.Pilot < 0 ? w.Logbook.First(c => c.Id == ~d.Pilot) : w.Sqns.First(q => q.Id == d.Sqn).Pilots[d.Pilot];

    /// CSAR (hourly): pilots over enemy territory. With a rescue squadron a sortie flies there (rescue at the target, air defence can get it);
    /// without a rescue squadron a helicopter near the front and without known air defence gets them out sooner (dice). After 4 h without rescue on the way: captured.
    public static void Csar(World w)
    {
        foreach (var d in w.Downed.ToList())
        {
            var q = w.Sqns.First(q => q.Id == d.Sqn);
            var p = PilotOf(w, d);
            bool going = w.Flights.Any(f => f.TargetKind == "pilot" && f.Target == d.Id && !f.Done && f.Status != "cancelled");
            if (w.Sqns.Any(x => x.Side == d.Side && x.Roles.Contains("CSAR")))
            {
                if (!going) going = Rescuers(w, d, p);
                if (!going && w.Time - d.T >= TimeSpan.FromHours(4)) Captured(w, d, p, q);
                continue;
            }
            double front = w.Nodes.Where(n => n.Owner == d.Side).Select(n => new P(n.X, n.Z)).Concat(w.Objs.Where(o => o.Side == d.Side && o.Kind == OK.Airbase).Select(o => new P(o.X, o.Z)))
                .Select(n => Geo.Dist(n.X, n.Z, d.X, d.Z)).DefaultIfEmpty(1e9).Min();   // own territory: places or airfields (without a land front)
            bool sam = ThreatModel.Threats(w, d.Side, 300).Any(t => Geo.Dist(t.X, t.Z, d.X, d.Z) < t.R);
            double ch = front < 25000 ? (sam ? 0.15 : 0.4) : front < 60000 ? (sam ? 0.05 : 0.2) : 0.02;
            if (w.Chance(ch)) Saved(w, d, $"CSAR: helicopter extracts {p.Name} ({q.Name}) {front / 1000:0} km beyond the front line.");
            else if (w.Time - d.T >= TimeSpan.FromHours(4)) Captured(w, d, p, q);
        }
    }

    static void Captured(World w, Downed d, Pilot p, Sqn q)
    {
        p.Status = "captured"; w.Downed.Remove(d);
        if (p is Career c) Career.Captured(w, c);
        w.Log(d.Side, "loss", $"{p.Name} ({q.Name}) taken prisoner – rescue did not get through.", d.X, d.Z);
    }

    /// Rescue sortie: nearest rescue squadron in range, 2 helicopters, takeoff in about 20 min. false = none free.
    static bool Rescuers(World w, Downed d, Pilot p)
    {
        double Dist(Sqn x) => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, d.X, d.Z);
        var q = w.Sqns.Where(x => x.Side == d.Side && x.Roles.Contains("CSAR") && Stations.Usable(w, x, 2) && (w.Daylight || Airframe.PerfOf(x.Type).Night) && Dist(x) < Airframe.PerfOf(x.Type).Radius * 1000 && Air.Reach(w, x, new(d.X, d.Z))).MinBy(Dist);
        if (q == null) return false;
        var pk = Packages.NewPkg(w, d.Side, "CSAR", "pilot", d.Id, p.Name, $"CSAR: {p.Name} ejected beyond the front line – extract");
        pk.Tot = Airframe.Round5(w.Time.AddMinutes(20).AddSeconds(Dist(q) * 1.15 / Airframe.PerfOf(q.Type).Spd));
        var f = FlightOps.NewFlight(w, pk, q, "CSAR", 2, new(d.X, d.Z), pk.Tot, 100);
        f.Why = pk.Why;
        w.Log(d.Side, "ato", $"CSAR: {f.Callsign} ({q.Type}) en route to {p.Name}, arrival {pk.Tot:HH:mm}.", d.X, d.Z);
        return true;
    }

    /// Pilot back in the squadron (rescue sortie, dice, a player landing at their position).
    public static void Saved(World w, Downed d, string text)
    {
        var p = PilotOf(w, d);
        p.Status = "active"; p.Fatigue = 2; w.Downed.Remove(d);
        w.Log(d.Side, "loss", text, d.X, d.Z);
    }

    internal static void Rescue(World w, Flight f)
    {
        AirCombat.PointDefense(w, f);                                                 // air defence at the landing site
        if (f.Alive <= 0) return;
        if (w.Downed.FirstOrDefault(d => d.Id == f.Target) is not { } d) { f.Result = "pilot no longer there"; return; }
        var q = w.Sqns.First(q => q.Id == d.Sqn);
        var name = PilotOf(w, d).Name;
        f.Result = $"{name} rescued.";
        Saved(w, d, $"CSAR: {f.Callsign} ({f.Type}) extracts {name} ({q.Name}).");
    }

    public static Side OwnerAt(World w, double x, double z)
    {
        var n = w.Nodes.MinBy(n => Geo.Dist(n.X, n.Z, x, z));
        return n == null || Geo.Dist(n.X, n.Z, x, z) > 40000 ? Scenario.Owner(w, x, z) : n.Owner;
    }
}