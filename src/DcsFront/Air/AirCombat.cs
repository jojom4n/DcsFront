namespace DcsFront;
/// Air combat and attack resolution: what a flight does to a target, what an
/// enemy flight does to it, and how a sortie is lost.

class AirCombat
{
    /// What a resolved engagement asks of the sortie; the lifecycle (FlightOps) carries it out.
    /// One entry per engagement, so an aborted flight is reported in the order it happened.
    public record struct Outcome(bool Photo, bool Rescue, bool Drop, string? Abort, List<int>? Credit)
    {
        public static readonly Outcome None = new(false, false, false, null, null);
        public static Outcome Aborted(string why) => new(false, false, false, why, null);
    }


    /// Aim point of the AI: at airfields block the runway first, then aircraft in the shelters; depots the fuller one; factories the halls.
    public static int AutoPart(World w, Obj o) => o.Kind switch
    {
        OK.Airbase => FlightOps.Open(o) ? 0 : w.Sqns.Any(q => q.Base == o.Id && q.Ac > 0) ? 1 : 2,
        OK.Depot => o.Fuel > o.Stock ? 1 : 0,
        OK.Factory => o.P("Production halls") > 0.3 ? 0 : 1,
        _ => 0,
    };

    /// Aim point for kneeboard/list: " – aim: Runway" or ""
    public static string AimText(World w, Flight f) =>
        f.TargetKind == "obj" && w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } o && Scenario.Parts.TryGetValue(o.Kind, out var l) && f.Task is not ("Recon" or "DEAD" or "SEAD")
            ? $" – aim: {l[f.Part >= 0 && f.Part < l.Length ? f.Part : AutoPart(w, o)].Name}" : "";

    /// Hit on a part with consequences: depots burning, aircraft in the shelters, runway closed. Returns "Runway 100 % -> 30 %" (+ consequences).
    public static string HitPart(World w, Obj o, int part, double dmg)
    {
        var name = Scenario.Parts[o.Kind][part].Name;
        bool open = FlightOps.Open(o);
        double before = o.P(name);
        o.Hit(part, dmg);
        double d = before - o.P(name);
        string extra = "";
        switch (name)
        {
            case "Fuel farm" or "Fuel tanks" or "Fuel terminal":
                double lp = Math.Min(0.6, d * 0.8); Logistics.Fl(o.Side, "- Bombs on depot", o.Fuel * lp); o.Fuel *= 1 - lp; break;
            case "Ammo dump" or "Warehouses" or "Cargo handling":
                double lm = Math.Min(0.5, d * 0.6); Logistics.Fl(o.Side, "- Bombs on depot", o.Stock * lm); o.Stock *= 1 - lm; break;
            case "Shelters":
                foreach (var q in w.Sqns.Where(q => q.Base == o.Id && q.Ac > 0))
                {
                    int kill = Math.Min(q.Ac, (int)Math.Round(q.Ac * d * 0.5 * (0.5 + w.Rnd())));
                    if (kill > 0) { q.Ac -= kill; q.Lost += kill; extra += $" {kill} {q.Type} destroyed in their shelters."; }
                }
                break;
        }
        if (o.Kind == OK.Airbase && open && !FlightOps.Open(o)) w.Log(o.Side, "supply", $"{o.Name}: runway cut – airfield closed until repaired.", o.X, o.Z);
        return $"{name} {before:P0} → {o.P(name):P0}{extra}";
    }

    internal static double Wx(World w, string load) => Loadout.Laser(load) && w.Wx.Cloud > 0.75 && w.Wx.Base < 3500 ? 0.35 : w.Wx.Rain ? 0.7 : 1;

    internal static Outcome Strike(World w, Flight f)
    {
        if (f.Task == "CSAR") return new(false, true, false, null, null);
        if (f.Task == "Recon") return new(true, false, false, null, null);
        if (f.TargetKind == "drop" && f.Task == "Transport") return new(false, false, true, null, null);
        if (f.Task is "CAS" or "SEAD" or "Escort" or "CAP" or "Sweep" or "AWACS" or "Tanker" or "Transport") return Outcome.None;
        var (ps, pv) = Loadout.Punch(f.Load);
        double wf = Wx(w, f.Load) * (0.7 + 0.6 * w.Rnd());
        var know = w.Intel(f.Side);
        PointDefense(w, f);
        if (f.Alive <= 0) return Outcome.None;
        if (f.TargetKind == "obj" && w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } o)
        {
            if (o.Health <= 0.05) { f.Result = "Target already destroyed"; return Outcome.None; }
            if (o.Kind is OK.Sam or OK.Tel && f.Route.FirstOrDefault(r => r.Kind == "target") is { } tp && Geo.Dist(o.X, o.Z, tp.X, tp.Z) > 3000
                && !(o.Kind == OK.Tel && Geo.Dist(o.X, o.Z, tp.X, tp.Z) < 15000 && w.Chance(0.4)))   // launcher: nearby still a 40 % chance of finding it while sweeping
            {
                know.Remove($"O{o.Id}");                                   // site empty: sighting discarded until it is re-reconnoitred
                f.Result = o.Kind == OK.Tel ? $"{o.Name}: launcher gone – it moved." : $"{o.Name}: site empty – relocated.";
                w.Log(f.Side, "air", $"{f.Callsign}: {o.Name} no longer at the reported position – relocated.", tp.X, tp.Z);
                return Outcome.None;
            }
            double dmg = ps * f.Alive * wf * (o.Kind == OK.Bridge ? 0.8 : o.Kind is OK.Airbase or OK.Depot ? 0.5 : 1);
            double before = o.Health;
            string aim = "";
            if (Scenario.Parts.TryGetValue(o.Kind, out var pl))               // concentrated on one part (aim point)
            {
                int pi = f.Part >= 0 && f.Part < pl.Length ? f.Part : AutoPart(w, o);
                aim = " – " + HitPart(w, o, pi, Math.Min(1, dmg * 0.7 / pl[pi].W));
            }
            else o.Health = Math.Max(0, o.Health - dmg);
            if (o.Kind == OK.Sam && o.Health < 0.3) o.Missiles = 0;
            double claim = 0.25 * w.Rnd() - 0.05;                           // pilots like to overestimate
            know[$"O{o.Id}"] = new Sight { X = o.X, Z = o.Z, T = w.Time, Src = $"Pilot report {f.Callsign}", Str = Math.Clamp(o.Health - claim, 0, 1), Claim = true,
                Parts = o.Parts?.Select(p => Math.Clamp(p - claim * 2, 0, 1)).ToArray() };
            f.Result = $"{o.Name} hit{aim}: condition {before:P0} → {o.Health:P0}.{f.Result}";
            w.Log(f.Side, "air", $"{f.Callsign} ({f.Type}) attacks {o.Name}{aim}: condition {before:P0} → {o.Health:P0}.", o.X, o.Z);
            if (o.Decoy) w.Log(o.Side, "air defense", $"{o.Name} (decoy) attacked by {f.Callsign} – the enemy wasted a sortie.", o.X, o.Z);
            if (o.Kind == OK.Bridge && o.Health < 0.3 && before >= 0.3) w.Log(Side.None, "supply", $"{o.Name} destroyed – supply must be rerouted.", o.X, o.Z);
        }
        else if (f.TargetKind == "convoy" && w.Convoys.FirstOrDefault(c => c.Id == f.Target) is { Navy: true } nv && Geo.Dist(nv.X, nv.Z, f.X, f.Z) < 160000)
        {
            int n = Loadout.Need(f.Load).GetValueOrDefault("AShM") * f.Alive;     // anti-ship missiles from the standoff position
            bool big = FrontGeo.NavyRange(nv) > 40000;
            if (n == 0)                                                     // bombs only: right over the ships, into the middle of the air defence
            {
                for (int i = f.Alive; i > 0; i--) if (w.Chance(big ? 0.3 : 0.15)) Loss(w, f, $"ship air defense ({nv.Name})", nv.Side);
                if (f.Alive <= 0) return Outcome.None;
            }
            string name = nv.Name, ms = n > 0 ? $"{n} anti-ship missiles" : "bombs";
            int hits = Enumerable.Range(0, n > 0 ? n : f.Alive).Count(_ => w.Chance(n > 0 ? (big ? 0.15 : 0.3) : 0.12 * wf));
            int sunk = NavyOps.Sink(w, nv, hits);
            if (w.Convoys.Contains(nv)) know[$"C{nv.Id}"] = new Sight { X = nv.X, Z = nv.Z, T = w.Time, Src = $"Pilot report {f.Callsign}", Str = nv.Trucks };
            f.Result = $"{name}: {sunk} ship(s) sunk ({ms}).";
            w.Log(f.Side, "air", $"{f.Callsign} ({f.Type}) attacks {name} with {ms}: {sunk} ship(s) sunk.", nv.X, nv.Z);
            if (sunk > 0) w.Log(Side.None, "sea", $"{name}: {sunk} ship(s) sunk by an air strike.", nv.X, nv.Z);
        }
        else if (f.TargetKind == "convoy" && w.Convoys.FirstOrDefault(c => c.Id == f.Target) is { } cv && Geo.Dist(cv.X, cv.Z, f.X, f.Z) < 60000)
        {
            int kill = Math.Min(cv.Trucks, (int)Math.Round(pv * f.Alive * wf));
            Logistics.Fl(cv.Side, "- Transport destroyed", (cv.Tons + cv.Fuel) * kill / Math.Max(1, cv.Trucks));
            double keep = 1 - (double)kill / Math.Max(1, cv.Trucks);
            cv.Tons *= keep; cv.Fuel *= keep; cv.Trucks -= kill;
            var (what, items) = FrontGeo.Kind(cv);
            f.Result = $"{what} hit: {kill} {items} destroyed.";
            w.Log(f.Side, "air", $"{f.Callsign} hits {what.ToLowerInvariant()} bound for {Intel.ObjName(w, cv.To)}: {kill} {items} destroyed.", cv.X, cv.Z);
            if (cv.Trucks <= 0) w.Convoys.Remove(cv);
        }
        else if (f.TargetKind is "unit" or "node") Cas(w, f);
        else f.Result = "Target not found";
        return Outcome.None;
    }

    internal static void Cas(World w, Flight f)
    {
        var (_, pv) = Loadout.Punch(f.Load);
        var tw = f.Route.FirstOrDefault(r => r.Kind is "target" or "orbit");
        if (tw == null) return;
        var tgt = f.TargetKind == "node" && f.Target >= 0 && f.Target < w.Nodes.Count ? new P(w.Nodes[f.Target].X, w.Nodes[f.Target].Z) : new P(tw.X, tw.Z);   // CAS orbits at the rear, works at the front
        bool Mine(Unit u) => f.TargetKind == "unit" && u.Id == f.Target;
        var foes = w.Units.Where(u => u.Side != f.Side && !u.InDcs && Geo.Dist(u.X, u.Z, tgt.X, tgt.Z) < (Mine(u) ? 30000 : 15000))
            .OrderBy(u => Mine(u) ? 0 : u.Kind == UK.Shorad ? 2 : 1).ToList();
        if (foes.Count == 0) { if (f.Task != "CAS") f.Result = "no targets found"; return; }
        PointDefense(w, f);
        if (f.Alive <= 0) return;
        var u = foes[0];
        double kills = pv * f.Alive * Wx(w, f.Load) * (0.3 + 0.5 * w.Rnd()) * (f.Task == "CAS" ? 0.6 : 0.8);
        double before = u.Str;
        GroundWar.Hit(w, u, kills / 40);                                         // battalion ~ 40 vehicles
        u.Morale = Math.Max(0, u.Morale - 0.08);
        f.Result = $"{u.Name}: {kills:0.#} vehicles destroyed.";
        w.Log(f.Side, "air", $"{f.Callsign} ({f.Type}) attacks {u.Name}: ~{kills:0.#} vehicles destroyed ({before:P0} → {Math.Max(0, u.Str):P0}).", u.X, u.Z);
    }

    internal static void PointDefense(World w, Flight f)
    {
        if (f.Alt > 4500) return;
        int shorad = w.Units.Count(u => u.Side != f.Side && u.Kind == UK.Shorad && Geo.Dist(u.X, u.Z, f.X, f.Z) < 12000);
        double p = 0.01 + 0.015 * Math.Min(3, shorad);
        for (int i = f.Alive; i > 0; i--) if (w.Chance(p)) Loss(w, f, "air defense at the target", f.Side.Enemy());
    }

    // ---------- Air battles and air defence ----------

    public static bool Up(Flight f) => !f.Done && f.Alive > 0 && f.Status is "airborne" or "on task" or "RTB" or "aborted";
    internal static bool Airborne(Flight f) => Up(f) && !f.InDcs;

    /// Air defence and air battle for one minute. Returns what each engagement asks of the flights involved.
    internal static List<(Flight Flight, Outcome Outcome)> Engage(World w)
    {
        var air = w.Flights.Where(Airborne).ToList();
        var res = new List<(Flight, Outcome)>();
        if (air.Count == 0) return res;
        // air defence
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles > 0 && o.QuietUntil <= w.Time && !o.InDcs))
            foreach (var f in air.Where(f => f.Side != o.Side && f.Alive > 0))
            {
                double d = Geo.Dist(o.X, o.Z, f.X, f.Z);
                double rr = ThreatModel.RangeAt(o, f.Alt, w.Th.Height(o.X, o.Z));
                if (rr <= 0 || d > rr || d < o.MinRange) continue;   // below the minimum range the missile cannot launch
                if (f.Alt < w.Th.Peak(f.X, f.Z, 3000) + 400 && d > 15000) continue;     // low level (as planned in BuildRoute) flies under the radar
                bool cue = Intel.Radar(w, o.Side, f.X, f.Z, f.Alt) != null;
                if (!cue && d > rr * 0.5) continue;                       // EMCON: without a target assignment (early warning radar/AWACS) the battery only switches on late
                if (air.Any(s => s.Side == f.Side && s.Task == "SEAD" && s.Arm > 0 && s.Alive > 0 && Geo.Dist(s.X, s.Z, o.X, o.Z) < 80000) && w.Chance(0.5))
                {
                    if (o.QuietUntil < w.Time.AddMinutes(-30)) w.Log(o.Side, "air defense", $"{o.Name} goes dark: enemy SEAD with anti-radiation missiles nearby.", o.X, o.Z);
                    o.QuietUntil = w.Time.AddMinutes(10);                       // dark = no target for HARM, but it does not shoot either
                    break;
                }
                bool jam = air.Any(s => s.Side == f.Side && s.Task == "Jammer" && s.Alive > 0 && Geo.Dist(s.X, s.Z, o.X, o.Z) < ThreatModel.JamStandoff);
                if (jam && d > rr * 0.4) continue;                         // jammed radar: it only shoots in the inner part of its own envelope (burn-through)
                if (o.Decoy && o.Exposed) break;                                // unmasked decoy: nobody falls for it any more
                if (!w.Chance(cue ? 0.35 : 0.2)) continue;
                w.Intel(f.Side)[$"O{o.Id}"] = new Sight { X = o.X, Z = o.Z, T = w.Time, Src = $"RWR {f.Callsign}", Str = o.Health };
                if (w.Chance(0.7) && Harm(w, null, o)) break;
                if (o.Decoy) { o.QuietUntil = w.Time.AddMinutes(10); break; }   // decoy only emits, never shoots
                bool big = o.Sys is "SA-10" or "Patriot";
                int shots = Math.Min(big ? 2 : 1, o.Missiles);
                o.Missiles -= shots;
                o.QuietUntil = w.Time.AddMinutes(5);                       // re-aim / reload
                double pk = (big ? 0.15 : o.Sys is "SA-11" or "Hawk" ? 0.12 : 0.1) * (f.Task == "SEAD" ? 0.5 : 0.7) * (jam ? 0.6 : 1);   // countermeasures, maneuvering, jamming: most shots miss
                for (int i = 0; i < shots && f.Alive > 0; i++) if (w.Chance(pk)) Loss(w, f, $"{o.Sys} ({o.Name})", o.Side);
                if (f.Alive > 0 && Loadout.Attack.Contains(f.Task) && !f.Struck && w.Chance(0.25)) res.Add((f, Outcome.Aborted($"aborted after {o.Sys} fire")));
                break;
            }
        foreach (var u in w.Units.Where(u => u.Kind == UK.Shorad && !u.InDcs && u.Str > 0.2))
            foreach (var f in air.Where(f => f.Side != u.Side && f.Alive > 0 && f.Alt < 3500 && Geo.Dist(u.X, u.Z, f.X, f.Z) < 8000))
                if (w.Chance(0.2)) { if (w.Chance(0.15)) Loss(w, f, $"air defense {u.Name}", u.Side); w.Intel(f.Side)[$"U{u.Id}"] = new Sight { X = u.X, Z = u.Z, T = w.Time, Src = $"Ground fire {f.Callsign}", Str = u.Str }; }
        foreach (var c in w.Convoys.Where(c => c.Navy && !c.InDcs && c.Trucks > 0))       // ship-borne air defence: one target per formation
        {
            double r = FrontGeo.NavyRange(c);
            if (w.Time.Minute % 5 != 0 || air.FirstOrDefault(f => f.Side != c.Side && f.Alive > 0 && f.Alt < 15000 && Geo.Dist(c.X, c.Z, f.X, f.Z) < r) is not { } f || !w.Chance(0.5)) continue;   // every 5 min: aiming, reloading
            w.Intel(f.Side)[$"C{c.Id}"] = new Sight { X = c.X, Z = c.Z, T = w.Time, Src = $"RWR {f.Callsign}", Str = c.Trucks };
            if (w.Chance((r > 40000 ? 0.12 : 0.08) * (f.Task == "SEAD" ? 0.5 : 0.7))) Loss(w, f, $"ship air defense ({c.Name})", c.Side);
        }
        // air-to-air: fighters protect their station or their package; escort intercepts attackers
        foreach (var a in air.Where(a => a.Alive > 0 && a.Missiles > 0 && Loadout.A2A.Contains(a.Task) && a.Busy <= w.Time))
        {
            var station = a.Route.FirstOrDefault(r => r.Kind is "orbit" or "target");
            Flight? best = null; double bd = double.MaxValue;
            foreach (var b in air.Where(b => b.Side != a.Side && b.Alive > 0 && b.Busy <= w.Time))
            {
                double d = Geo.Dist(a.X, a.Z, b.X, b.Z);
                bool commit = a.Task switch
                {
                    "CAP" => station != null && Geo.Dist(b.X, b.Z, station.X, station.Z) < 50000 && d < 70000,
                    "Sweep" => d < 90000,
                    _ => d < 30000 && Loadout.A2A.Contains(b.Task),
                };
                if (!commit || (Intel.Radar(w, a.Side, b.X, b.Z, b.Alt) == null && d > 80000)) continue;
                if (d < bd) { bd = d; best = b; }
            }
            if (best == null) continue;
            // escort of the target gets in between
            var esc = air.FirstOrDefault(e => e.Pkg == best.Pkg && e.Task == "Escort" && e.Alive > 0 && e.Missiles > 0 && e.Busy <= w.Time && Geo.Dist(e.X, e.Z, best.X, best.Z) < 40000);
            if (esc != null && esc != best) best = esc;
            a.Busy = best.Busy = w.Time.AddMinutes(20);
            var (oa, ob) = Dogfight(w, a, best);
            if (oa.Credit != null || oa.Abort != null) res.Add((a, oa));
            if (ob.Drop || ob.Abort != null || ob.Credit != null) res.Add((best, ob));
        }
        return res;
    }

    internal static double Skill(World w, Flight f)
    {
        var q = Sar.SqnOf(w, f);
        return f.Pilots.Count == 0 ? 1.5 : f.Pilots.Average(i => q.Pilots[i].Skill);
    }

    internal static (Outcome A, Outcome B) Dogfight(World w, Flight a, Flight b)
    {
        double ka = Skill(w, a), kb = Skill(w, b);
        bool bFighter = Loadout.A2A.Contains(b.Task) || b.Missiles > 0;
        int shots = Math.Min(a.Alive, a.Missiles);
        a.Missiles -= shots;
        int hitsA = 0, hitsB = 0;
        for (int i = 0; i < shots && b.Alive > 0; i++)
            if (w.Chance(0.035 * ka / kb * (b.Task is "AWACS" or "Tanker" or "Transport" ? 3 : bFighter ? 1 : 1.5))) { Loss(w, b, $"air combat with {a.Callsign} ({a.Type})", a.Side); hitsA++; }
        if (b.Alive > 0 && b.Missiles > 0 && bFighter)
        {
            int ret = Math.Min(b.Alive, b.Missiles);
            b.Missiles -= ret;
            for (int i = 0; i < ret && a.Alive > 0; i++)
                if (w.Chance((Loadout.A2A.Contains(b.Task) ? 0.035 : 0.02) * kb / ka)) { Loss(w, a, $"air combat with {b.Callsign} ({b.Type})", b.Side); hitsB++; }
        }
        if (hitsA > 0) a.Result += $" {hitsA} kill(s).";
        if (hitsB > 0) b.Result += $" {hitsB} kill(s).";
        var ca = a.Alive > 0 && hitsA > 0 ? a.Pilots.Take(hitsA).ToList() : null;
        var cb = b.Alive > 0 && hitsB > 0 ? b.Pilots.Take(hitsB).ToList() : null;
        w.Log(Side.None, "air", $"Air combat: {a.Callsign} ({a.Side.Label()}, {a.Type}) vs. {b.Callsign} ({b.Side.Label()}, {b.Type}) – losses {b.Callsign}: {hitsA}, {a.Callsign}: {hitsB}.", b.X, b.Z);
        bool run = b.Alive > 0 && Loadout.Attack.Contains(b.Task) && !b.Struck && w.Chance(0.45);
        return (new(false, false, false, null, ca), new(false, false, false, run ? $"aborted after intercept by {a.Callsign}" : null, cb));
    }

    /// HARM against an emitting site. With flight = SEAD searches itself, without flight = reaction to emission by o.
    internal static bool Harm(World w, Flight? sead, Obj? site)
    {
        var shooters = sead != null ? [sead] : w.Flights.Where(f => Airborne(f) && f.Arm > 0 && site != null && f.Side != site.Side && Geo.Dist(f.X, f.Z, site.X, site.Z) < 90000).ToList();
        foreach (var f in shooters)
        {
            if (f.Arm <= 0 || f.Alive <= 0) continue;
            var o = site ?? w.Objs.Where(o => o.Kind == OK.Sam && o.Side != f.Side && o.Health > 0.3 && o.QuietUntil <= w.Time && Geo.Dist(f.X, f.Z, o.X, o.Z) < 90000).MinBy(o => Geo.Dist(f.X, f.Z, o.X, o.Z));
            if (o == null || o.InDcs) return false;
            f.Arm--;
            // a HARM only hits the radar: launchers stay, a replacement radar comes (Intel.Hourly); only DEAD destroys it for good
            if (w.Chance(0.4)) { o.Health = Math.Max(0.1, o.Health - 0.6); w.Log(f.Side, "air", $"{f.Callsign} hits the radar of {o.Name} with a HARM.", o.X, o.Z); f.Result += $" HARM hit on {o.Name}."; }
            else { o.QuietUntil = w.Time.AddMinutes(10); f.Result += $" {o.Name} suppressed."; }
            return true;
        }
        return false;
    }

    public static void Loss(World w, Flight f, string how, Side killer, int pilot = -1, bool? ejected = null, Career? human = null)
    {
        if (f.Alive <= 0) return;
        f.Alive--;
        var q = Sar.SqnOf(w, f);
        q.Lost++;
        string who = "";
        Pilot? p = null;
        if (f.Pilots.Count > 0)
        {
            int k = pilot >= 0 ? f.Pilots.IndexOf(pilot) : -1;   // DCS reports which aircraft (pilot) it was
            if (k < 0) k = f.Pilots.Count - 1;
            p = q.Pilots[f.Pilots[k]];
            f.Pilots.RemoveAt(k);
        }
        p = human ?? p;                                         // human in the cockpit: their logbook carries the fate, the squadron pilot of the base stays unharmed
        if (p != null)
        {
            bool home = Sar.OwnerAt(w, f.X, f.Z) == f.Side;
            p.Status = (ejected ?? w.Chance(0.75)) ? (home ? "active" : "missing") : "KIA";
            if (p.Status == "active") p.Fatigue = 2;
            if (p.Status == "missing") w.Downed.Add(new Downed { Id = w.NewId(), Side = f.Side, Sqn = q.Id, Pilot = p is Career c ? ~c.Id : q.Pilots.IndexOf(p), X = f.X, Z = f.Z, T = w.Time });
            who = $" Pilot {p.Name}: {(p.Status == "active" ? "recovered" : p.Status == "missing" ? "ejected over enemy territory – CSAR under way" : "KIA")}.";
        }
        w.Log(f.Side, "loss", $"{f.Callsign} ({f.Side.Label()}, {f.Type}) loses an aircraft: {how}.{who}", f.X, f.Z);
        f.Result += $" Loss: {how}.";
        if (f.Alive <= 0) { f.Status = "lost"; f.Done = true; }
    }
}