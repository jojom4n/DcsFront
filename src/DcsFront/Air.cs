using System.Text.RegularExpressions;

namespace DcsFront;

/// Air war: ATO planning (packages, routes around threats, timing), execution and battle resolution outside of DCS.
static class Air
{
    internal const string MR = "CAP,Escort,Sweep,Strike,SEAD,CAS,BAI,Interdiction,OCA", FTR = "CAP,Escort,Sweep", FS = "CAP,Escort,Sweep,Strike", STK = "Strike,Interdiction,OCA,BAI",
        ATK = "CAS,BAI,Interdiction", CB = "CAS,BAI", FA = "CAP,Escort,Strike,SEAD,CAS,BAI,Interdiction", TR = "Transport";
    /// Helicopters do not get over mountains above their service ceiling (Caucasus main ridge): direct way from the place to the target.
    internal static bool Reach(World w, Sqn q, P tgt)
    {
        if (!Airframe.Helo(q.Type)) return true;
        var b = new P(Stations.BaseOf(w, q).X, Stations.BaseOf(w, q).Z);
        int k = (int)(Geo.Dist(b, tgt) / 2000) + 1;                      // gapless: every 2 km, radius 2 km
        for (int i = 0; i <= k; i++) { var p = Geo.Lerp(b, tgt, i / (double)k); if (w.Th.Peak(p.X, p.Z, 2000) + 150 > Airframe.PerfOf(q.Type).Ceil) return false; }
        return true;
    }

    // ---------- Bewaffnung ----------


    // ---------- threat map and routes ----------




    // ---------- Planning ----------


    // ---------- Execution ----------


    public static Sqn SqnOf(World w, Flight f) => w.Sqns.First(q => q.Id == f.Sqn);

    public static void Tick(World w)
    {
        foreach (var f in w.Flights.Where(f => !f.Done && !f.InDcs).ToList()) Step(w, f);
        Engage(w);
        Qra(w);
    }

    /// Quick reaction alert: enemy in own airspace, picked up by radar, under 40 km in front of a base with fighters -> 2 fighters launch against the contact.
    static void Qra(World w)
    {
        foreach (var e in w.Flights.Where(f => Airborne(f) && f.Alive > 0).ToList())
        {
            var s = e.Side.Enemy();
            foreach (var q in w.Sqns.Where(q => q.Side == s && q.Roles.Contains("CAP")))
            {
                var b = Stations.BaseOf(w, q);
                double d = Geo.Dist(b.X, b.Z, e.X, e.Z);
                if (d > 40000 || w.Flights.Any(f => f.TargetKind == $"qra:{b.Id}" && !f.Done) || !Stations.Usable(w, q, 2)
                    || OwnerAt(w, e.X, e.Z) != s || Sim.Radar(w, s, e.X, e.Z, e.Alt) == null) continue;
                var p = Packages.NewPkg(w, s, "CAP", $"qra:{b.Id}", -1, $"QRA {b.Name}", $"Scramble: contact {d / 1000:0} km from {b.Name}");
                var f = Packages.NewFlight(w, p, q, "CAP", 2, new(e.X, e.Z), w.Time.AddMinutes(10).AddSeconds(1.3 * d / Airframe.PerfOf(q.Type).Spd), 6000, 20);
                f.Why = p.Why;
                w.Log(s, "air", $"QRA {b.Name}: {f.Callsign} ({q.Type}) scrambles against a contact {d / 1000:0} km from the field.", b.X, b.Z);
                break;
            }
        }
    }

    static void Step(World w, Flight f)
    {
        if (f.Status == "cancelled") { f.Done = true; return; }
        var q = SqnOf(w, f);
        if (f.Status == "planned")
        {
            if (!f.Player && Moot(w, f) is { } why) { f.Status = "cancelled"; f.Done = true; f.Result = why; w.Log(f.Side, "ato", $"{f.Callsign} ({f.Task}) cancelled: {why}."); return; }
            if (w.Time < f.Takeoff || !Launch(w, f)) return;
        }
        (f.X, f.Z, f.Alt) = Routing.PosAt(f, w.Time);
        var o1 = f.Route.FirstOrDefault(r => r.Kind == "orbit"); var o2 = f.Route.FirstOrDefault(r => r.Kind == "orbit2");
        if (o1 != null && o2 != null && w.Time >= o1.T && w.Time < o2.T && f.Status != "aborted") f.Status = "on task";
        else if (f.Status == "on task") f.Status = "RTB";
        if (f.Task == "CAP" && f.Missiles == 0 && f.Status == "on task") Abort(w, f, "missiles expended");
        var tw = f.Route.FirstOrDefault(r => r.Kind == "target");
        if (tw != null && !f.Struck && w.Time >= tw.T && f.Status != "aborted") { f.Struck = true; Strike(w, f); }
        if (f.Struck && f.Status == "airborne") f.Status = "RTB";
        if (f.Task == "CAS" && f.Status == "on task" && w.Time.Minute % 10 == 0 && f.Passes < 2) { f.Passes++; Cas(w, f); }
        if (f.Task == "SEAD" && (tw ?? o1) is { } sw && w.Time >= sw.T.AddMinutes(-6) && w.Time <= (o2?.T ?? sw.T.AddMinutes(8)) && (tw != null || w.Time.Minute % 10 == 0)) Harm(w, f, null);   // on station: every 10 min
        if (w.Time >= f.Land) LandFlight(w, f);
    }

    /// Is the planned strike still worth it? Reason to strike it or null.
    static string? Moot(World w, Flight f) => f.TargetKind switch
    {
        "obj" => w.Objs.FirstOrDefault(o => o.Id == f.Target) is not { } o || o.Health <= 0.05 && f.Task != "Recon" ? "target already destroyed" : o.Side == f.Side ? "target now in friendly hands" : null,
        "unit" => w.Units.Any(u => u.Id == f.Target) ? null : "target unit wiped out",
        "convoy" => w.Convoys.Any(c => c.Id == f.Target) ? null : "convoy no longer en route",
        "pilot" => w.Downed.Any(d => d.Id == f.Target) ? null : "pilot already rescued or captured",
        "lift" => w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } o && o.Side == f.Side && o.Health > 0.3 ? null : "destination airfield lost",
        "drop" => w.Nodes[f.Target].Owner == f.Side ? "objective already in friendly hands" : null,
        _ => null,
    };

    /// Takeoff: aircraft, pilots, fuel/ammunition from the base. false = cancelled.
    public static bool Launch(World w, Flight f)
    {
        var q = SqnOf(w, f);
        var b = Stations.BaseOf(w, q);
        if (!Open(b, 0.35) || b.Side != f.Side) { f.Status = "cancelled"; f.Done = true; f.Result = $"{b.Name} closed"; return false; }
        if (q.Ac < f.N) { if (q.Ac <= 0) { f.Status = "cancelled"; f.Done = true; f.Result = "no aircraft ready"; return false; } f.N = q.Ac; }
        double pol = Loadout.PolOf(f.Type) * f.N * (f.Task == "Tanker" ? 1.5 : 1), mun = Loadout.MunOf(f.Task) * f.N;    // tankers hand over fuel
        if (b.Fuel < pol) { f.Status = "cancelled"; f.Done = true; f.Result = $"no fuel at {b.Name}"; w.Log(f.Side, "ato", $"{f.Callsign} ({f.Task}) cancelled: no fuel at {b.Name} ({b.Fuel:0} t).", b.X, b.Z); return false; }
        if (!Loadout.Fits(w, b, f.Load, f.N))
        {
            if (!f.Player && f.Pyl == null && Loadout.ChooseLoad(w.Th, f.Type, f.Task, true) is var cheap && Loadout.Fits(w, b, cheap, f.N)) f.Load = cheap;   // AI: sparing loadout
            else
            {
                f.Result = $"not enough weapons at {b.Name}: {Loadout.Short(w, b, f.Load, f.N)}";
                if (f.Player) return false;                                   // player: change the loadout, the flight stays planned
                f.Status = "cancelled"; f.Done = true;
                w.Log(f.Side, "ato", $"{f.Callsign} ({f.Task}) cancelled: {f.Result}.", b.X, b.Z);
                return false;
            }
        }
        foreach (var (c, k) in Loadout.Need(f.Load)) Loadout.Stores(w, b)[c] -= k * f.N;
        if (w.Mission != "" && w.WhStart.ContainsKey(b.BaseId))                       // DCS is running: takeoff already booked, do not deduct twice when reconciling the stock
        {
            var u = w.WhUsed.TryGetValue(b.BaseId, out var d) ? d : w.WhUsed[b.BaseId] = [];
            u["fuel"] = u.GetValueOrDefault("fuel") + pol;
            foreach (var (c, k) in Loadout.Need(f.Load)) u[c] = u.GetValueOrDefault(c) + k * f.N;
        }
        q.Ac -= f.N; f.Alive = f.N;
        f.Missiles = Loadout.A2aCount(f.Load) * f.N; f.Arm = Loadout.ArmCount(f.Load) * f.N;
        Sim.Fl(b.Side, "- Air operations", pol + Math.Min(b.Stock, mun)); b.Fuel -= pol; b.Stock = Math.Max(0, b.Stock - mun);
        if (Airframe.Lift(f.Type) > 0 && f.TargetKind == "lift") { f.Cargo = Math.Max(0, Math.Min(Airframe.Lift(f.Type) * f.N, Math.Min(b.Stock, b.Fuel))); b.Stock -= f.Cargo / 2; b.Fuel -= f.Cargo / 2; }
        f.Pilots = q.Pilots.Select((p, i) => (p, i)).Where(t => t.p.Status == "active").OrderBy(t => t.p.Fatigue).Take(f.N).Select(t => t.i).ToList();
        foreach (var i in f.Pilots) { q.Pilots[i].Sorties++; q.Pilots[i].Fatigue += 0.3; }
        f.Status = "airborne";
        return true;
    }

    public static void LandFlight(World w, Flight f)
    {
        var q = SqnOf(w, f);
        f.Status = "landed"; f.Done = true;
        var hb = Stations.BaseOf(w, q);
        double back = Geo.Dist(f.X, f.Z, hb.X, hb.Z) / Airframe.PerfOf(f.Type).Spd / 60;   // landed elsewhere (transports): empty back to the home base, abstract
        for (int i = 0; i < f.Alive; i++) q.Repair.Add(w.Time.AddMinutes(90 + back));
        var need = Loadout.Need(f.Load); int a2a = need.Where(kv => kv.Key.StartsWith("AAM")).Sum(kv => kv.Value);
        var st = Loadout.Stores(w, hb);                                             // unused weapons back into the stock
        foreach (var (c, k) in need)
            st[c] = st.GetValueOrDefault(c) + Math.Min(k * f.Alive, c switch
            {
                "AAM-R" or "AAM-IR" => a2a > 0 ? (int)Math.Round((double)f.Missiles * k / a2a) : 0,
                "ARM" => f.Arm,
                _ => f.Struck || f.Task == "CAS" ? 0 : k * f.Alive,
            });
        if (f.Cargo > 0) Unload(w, f);
        if (string.IsNullOrEmpty(f.Result)) f.Result = "uneventful";
        foreach (var i in f.Pilots) Learn(w, q, q.Pilots[i]);
    }

    /// Credit a kill: from the fifth on the pilot is an ace (report, newspaper)
    public static void Credit(World w, Sqn q, int i)
    {
        var p = q.Pilots[i];
        if (++p.Kills == 5) w.Log(q.Side, "air", $"{p.Name} ({q.Name}) is now an ace – 5 air victories.");
        Learn(w, q, p);
    }

    /// Pilots learn: one step per 8 sorties or 2 kills, up to Excellent
    static void Learn(World w, Sqn q, Pilot p)
    {
        if (p.Skill >= 3 || p.Status != "active" || p.Skill >= 1 + p.Sorties / 8 + p.Kills / 2) return;
        p.Skill++;
        w.Log(q.Side, "air", $"{p.Name} ({q.Name}) gains experience – now {Miz.Skill[p.Skill]}.");
    }

    /// Cargo to own base the transporter landed at; with shot-down aircraft their share was lost.
    static void Unload(World w, Flight f)
    {
        double c = f.Cargo * f.Alive / Math.Max(1, f.N);
        f.Cargo = 0;
        var d = w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == f.Side && o.BaseId > 0).MinBy(o => Geo.Dist(o.X, o.Z, f.X, f.Z));
        if (d == null || Geo.Dist(d.X, d.Z, f.X, f.Z) > 10000 || c <= 0) return;
        d.Stock = Math.Min(d.Cap, d.Stock + c / 2); d.Fuel = Math.Min(d.Cap, d.Fuel + c / 2);
        f.Result += $" {c:0} t delivered to {d.Name}.";
        w.Log(f.Side, "supply", $"Airlift: {f.Callsign} ({f.Type}) delivers {c:0} t of ammo and fuel to {d.Name}.", d.X, d.Z);
    }

    public static void Abort(World w, Flight f, string why)
    {
        var b = Stations.BaseOf(w, SqnOf(w, f));
        f.Status = "aborted"; f.Result = why;
        var keep = f.Route.Where(r => r.T <= w.Time).ToList();
        double v = Airframe.PerfOf(f.Type).Spd;
        keep.Add(new Wp { Name = "Abort", Kind = "nav", X = f.X, Z = f.Z, Alt = f.Alt, Spd = v, T = w.Time });
        keep.Add(new Wp { Name = b.Name, Kind = "land", X = b.X, Z = b.Z, Alt = w.Th.Height(b.X, b.Z), Spd = v, T = w.Time.AddSeconds(Geo.Dist(f.X, f.Z, b.X, b.Z) / v + 300) });
        f.Route = keep; f.Land = keep[^1].T;
        f.Struck = true;
    }

    // ---------- Effect at the target ----------

    /// Photo recon at the target: true state of the target and of everything within 15 km (confirmed BDA); in DCS via the position (Bridge, POS).
    public static void Photo(World w, Flight f)
    {
        if (!f.InDcs) PointDefense(w, f);
        if (f.Alive <= 0) return;
        var know = w.Intel(f.Side);
        var tp = f.Route.FirstOrDefault(r => r.Kind == "target") is { } t ? new P(t.X, t.Z) : new P(f.X, f.Z);
        foreach (var o in w.Objs.Where(o => o.Side != f.Side && o.Side != Side.None && !(o.Decoy && o.Exposed) && Geo.Dist(o.X, o.Z, tp.X, tp.Z) < 15000))
        {
            var old = know.GetValueOrDefault($"O{o.Id}");
            know[$"O{o.Id}"] = new Sight { X = o.X, Z = o.Z, T = w.Time, Src = $"Recon {f.Callsign}", Str = o.Health, Parts = o.Parts?.ToArray() };
            if (f.TargetKind == "obj" && o.Id == f.Target)
            {
                f.Result = $"Photos of {o.Name}: condition {o.Health:P0}{(old is { Claim: true } ? $" (claimed {old.Str:P0})" : "")}.";
                w.Log(f.Side, "air", $"{f.Callsign} ({f.Type}) recon: {f.Result}", o.X, o.Z);
            }
        }
        foreach (var u in w.Units.Where(u => u.Side != f.Side && Geo.Dist(u.X, u.Z, tp.X, tp.Z) < 15000))
            know[$"U{u.Id}"] = new Sight { X = u.X, Z = u.Z, T = w.Time, Src = $"Recon {f.Callsign}", Str = u.Str };
        if (f.TargetKind == "obj" && w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } g && Geo.Dist(g.X, g.Z, tp.X, tp.Z) >= 15000)
        {
            know.Remove($"O{g.Id}");                                       // site empty (relocated): sighting discarded
            f.Result = $"{g.Name}: site empty – relocated.";
            w.Log(f.Side, "air", $"{f.Callsign} recon: {g.Name} no longer at the reported position.", tp.X, tp.Z);
        }
        f.Struck = true;
    }

    /// Airfield open: runway at least that intact (other targets: overall state)
    public static bool Open(Obj b, double min = 0.4) => b.P("Runway") >= min;

    /// Aim point of the AI: at airfields block the runway first, then aircraft in the shelters; depots the fuller one; factories the halls.
    public static int AutoPart(World w, Obj o) => o.Kind switch
    {
        OK.Airbase => Open(o) ? 0 : w.Sqns.Any(q => q.Base == o.Id && q.Ac > 0) ? 1 : 2,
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
        bool open = Open(o);
        double before = o.P(name);
        o.Hit(part, dmg);
        double d = before - o.P(name);
        string extra = "";
        switch (name)
        {
            case "Fuel farm" or "Fuel tanks" or "Fuel terminal":
                double lp = Math.Min(0.6, d * 0.8); Sim.Fl(o.Side, "- Bombs on depot", o.Fuel * lp); o.Fuel *= 1 - lp; break;
            case "Ammo dump" or "Warehouses" or "Cargo handling":
                double lm = Math.Min(0.5, d * 0.6); Sim.Fl(o.Side, "- Bombs on depot", o.Stock * lm); o.Stock *= 1 - lm; break;
            case "Shelters":
                foreach (var q in w.Sqns.Where(q => q.Base == o.Id && q.Ac > 0))
                {
                    int kill = Math.Min(q.Ac, (int)Math.Round(q.Ac * d * 0.5 * (0.5 + w.Rnd())));
                    if (kill > 0) { q.Ac -= kill; q.Lost += kill; extra += $" {kill} {q.Type} destroyed in their shelters."; }
                }
                break;
        }
        if (o.Kind == OK.Airbase && open && !Open(o)) w.Log(o.Side, "supply", $"{o.Name}: runway cut – airfield closed until repaired.", o.X, o.Z);
        return $"{name} {before:P0} → {o.P(name):P0}{extra}";
    }

    static double Wx(World w, string load) => Loadout.Laser(load) && w.Wx.Cloud > 0.75 && w.Wx.Base < 3500 ? 0.35 : w.Wx.Rain ? 0.7 : 1;

    internal static void Strike(World w, Flight f)
    {
        if (f.Task == "CSAR") { Rescue(w, f); return; }
        if (f.Task == "Recon") { Photo(w, f); return; }
        if (f.TargetKind == "drop" && f.Task == "Transport") { Sim.Drop(w, f); return; }
        if (f.Task is "CAS" or "SEAD" or "Escort" or "CAP" or "Sweep" or "AWACS" or "Tanker" or "Transport") return;
        var (ps, pv) = Loadout.Punch(f.Load);
        double wf = Wx(w, f.Load) * (0.7 + 0.6 * w.Rnd());
        var know = w.Intel(f.Side);
        PointDefense(w, f);
        if (f.Alive <= 0) return;
        if (f.TargetKind == "obj" && w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } o)
        {
            if (o.Health <= 0.05) { f.Result = "Target already destroyed"; return; }
            if (o.Kind is OK.Sam or OK.Tel && f.Route.FirstOrDefault(r => r.Kind == "target") is { } tp && Geo.Dist(o.X, o.Z, tp.X, tp.Z) > 3000
                && !(o.Kind == OK.Tel && Geo.Dist(o.X, o.Z, tp.X, tp.Z) < 15000 && w.Chance(0.4)))   // launcher: nearby still a 40 % chance of finding it while sweeping
            {
                know.Remove($"O{o.Id}");                                   // site empty: sighting discarded until it is re-reconnoitred
                f.Result = o.Kind == OK.Tel ? $"{o.Name}: launcher gone – it moved." : $"{o.Name}: site empty – relocated.";
                w.Log(f.Side, "air", $"{f.Callsign}: {o.Name} no longer at the reported position – relocated.", tp.X, tp.Z);
                return;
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
            bool big = Sim.NavyRange(nv) > 40000;
            if (n == 0)                                                     // bombs only: right over the ships, into the middle of the air defence
            {
                for (int i = f.Alive; i > 0; i--) if (w.Chance(big ? 0.3 : 0.15)) Loss(w, f, $"ship air defense ({nv.Name})", nv.Side);
                if (f.Alive <= 0) return;
            }
            string name = nv.Name, ms = n > 0 ? $"{n} anti-ship missiles" : "bombs";
            int hits = Enumerable.Range(0, n > 0 ? n : f.Alive).Count(_ => w.Chance(n > 0 ? (big ? 0.15 : 0.3) : 0.12 * wf));
            int sunk = Sim.Sink(w, nv, hits);
            if (w.Convoys.Contains(nv)) know[$"C{nv.Id}"] = new Sight { X = nv.X, Z = nv.Z, T = w.Time, Src = $"Pilot report {f.Callsign}", Str = nv.Trucks };
            f.Result = $"{name}: {sunk} ship(s) sunk ({ms}).";
            w.Log(f.Side, "air", $"{f.Callsign} ({f.Type}) attacks {name} with {ms}: {sunk} ship(s) sunk.", nv.X, nv.Z);
            if (sunk > 0) w.Log(Side.None, "sea", $"{name}: {sunk} ship(s) sunk by an air strike.", nv.X, nv.Z);
        }
        else if (f.TargetKind == "convoy" && w.Convoys.FirstOrDefault(c => c.Id == f.Target) is { } cv && Geo.Dist(cv.X, cv.Z, f.X, f.Z) < 60000)
        {
            int kill = Math.Min(cv.Trucks, (int)Math.Round(pv * f.Alive * wf));
            Sim.Fl(cv.Side, "- Transport destroyed", (cv.Tons + cv.Fuel) * kill / Math.Max(1, cv.Trucks));
            double keep = 1 - (double)kill / Math.Max(1, cv.Trucks);
            cv.Tons *= keep; cv.Fuel *= keep; cv.Trucks -= kill;
            var (what, items) = Sim.Kind(cv);
            f.Result = $"{what} hit: {kill} {items} destroyed.";
            w.Log(f.Side, "air", $"{f.Callsign} hits {what.ToLowerInvariant()} bound for {Sim.ObjName(w, cv.To)}: {kill} {items} destroyed.", cv.X, cv.Z);
            if (cv.Trucks <= 0) w.Convoys.Remove(cv);
        }
        else if (f.TargetKind is "unit" or "node") Cas(w, f);
        else f.Result = "Target not found";
    }

    static void Cas(World w, Flight f)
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
        Sim.Hit(w, u, kills / 40);                                         // battalion ~ 40 vehicles
        u.Morale = Math.Max(0, u.Morale - 0.08);
        f.Result = $"{u.Name}: {kills:0.#} vehicles destroyed.";
        w.Log(f.Side, "air", $"{f.Callsign} ({f.Type}) attacks {u.Name}: ~{kills:0.#} vehicles destroyed ({before:P0} → {Math.Max(0, u.Str):P0}).", u.X, u.Z);
    }

    static void PointDefense(World w, Flight f)
    {
        if (f.Alt > 4500) return;
        int shorad = w.Units.Count(u => u.Side != f.Side && u.Kind == UK.Shorad && Geo.Dist(u.X, u.Z, f.X, f.Z) < 12000);
        double p = 0.01 + 0.015 * Math.Min(3, shorad);
        for (int i = f.Alive; i > 0; i--) if (w.Chance(p)) Loss(w, f, "air defense at the target", f.Side.Enemy());
    }

    // ---------- Air battles and air defence ----------

    public static bool Up(Flight f) => !f.Done && f.Alive > 0 && f.Status is "airborne" or "on task" or "RTB" or "aborted";
    static bool Airborne(Flight f) => Up(f) && !f.InDcs;

    internal static void Engage(World w)
    {
        var air = w.Flights.Where(Airborne).ToList();
        if (air.Count == 0) return;
        // air defence
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles > 0 && o.QuietUntil <= w.Time && !o.InDcs))
            foreach (var f in air.Where(f => f.Side != o.Side && f.Alive > 0))
            {
                double d = Geo.Dist(o.X, o.Z, f.X, f.Z);
                double rr = ThreatModel.RangeAt(o, f.Alt, w.Th.Height(o.X, o.Z));
                if (rr <= 0 || d > rr || d < o.MinRange) continue;   // below the minimum range the missile cannot launch
                if (f.Alt < w.Th.Peak(f.X, f.Z, 3000) + 400 && d > 15000) continue;     // low level (as planned in BuildRoute) flies under the radar
                bool cue = Sim.Radar(w, o.Side, f.X, f.Z, f.Alt) != null;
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
                if (f.Alive > 0 && Loadout.Attack.Contains(f.Task) && !f.Struck && w.Chance(0.25)) Abort(w, f, $"aborted after {o.Sys} fire");
                break;
            }
        foreach (var u in w.Units.Where(u => u.Kind == UK.Shorad && !u.InDcs && u.Str > 0.2))
            foreach (var f in air.Where(f => f.Side != u.Side && f.Alive > 0 && f.Alt < 3500 && Geo.Dist(u.X, u.Z, f.X, f.Z) < 8000))
                if (w.Chance(0.2)) { if (w.Chance(0.15)) Loss(w, f, $"air defense {u.Name}", u.Side); w.Intel(f.Side)[$"U{u.Id}"] = new Sight { X = u.X, Z = u.Z, T = w.Time, Src = $"Ground fire {f.Callsign}", Str = u.Str }; }
        foreach (var c in w.Convoys.Where(c => c.Navy && !c.InDcs && c.Trucks > 0))       // ship-borne air defence: one target per formation
        {
            double r = Sim.NavyRange(c);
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
                if (!commit || (Sim.Radar(w, a.Side, b.X, b.Z, b.Alt) == null && d > 80000)) continue;
                if (d < bd) { bd = d; best = b; }
            }
            if (best == null) continue;
            // escort of the target gets in between
            var esc = air.FirstOrDefault(e => e.Pkg == best.Pkg && e.Task == "Escort" && e.Alive > 0 && e.Missiles > 0 && e.Busy <= w.Time && Geo.Dist(e.X, e.Z, best.X, best.Z) < 40000);
            if (esc != null && esc != best) best = esc;
            a.Busy = best.Busy = w.Time.AddMinutes(20);
            Dogfight(w, a, best);
        }
    }

    static double Skill(World w, Flight f)
    {
        var q = SqnOf(w, f);
        return f.Pilots.Count == 0 ? 1.5 : f.Pilots.Average(i => q.Pilots[i].Skill);
    }

    static void Dogfight(World w, Flight a, Flight b)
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
        if (a.Alive > 0 && hitsA > 0) foreach (var i in a.Pilots.Take(hitsA)) Credit(w, SqnOf(w, a), i);
        if (b.Alive > 0 && hitsB > 0) foreach (var i in b.Pilots.Take(hitsB)) Credit(w, SqnOf(w, b), i);
        w.Log(Side.None, "air", $"Air combat: {a.Callsign} ({a.Side.Label()}, {a.Type}) vs. {b.Callsign} ({b.Side.Label()}, {b.Type}) – losses {b.Callsign}: {hitsA}, {a.Callsign}: {hitsB}.", b.X, b.Z);
        if (b.Alive > 0 && Loadout.Attack.Contains(b.Task) && !b.Struck && w.Chance(0.45)) Abort(w, b, $"aborted after intercept by {a.Callsign}");
    }

    /// HARM against an emitting site. With flight = SEAD searches itself, without flight = reaction to emission by o.
    static bool Harm(World w, Flight? sead, Obj? site)
    {
        var shooters = sead != null ? [sead] : w.Flights.Where(f => Airborne(f) && f.Arm > 0 && site != null && f.Side != site.Side && Geo.Dist(f.X, f.Z, site.X, site.Z) < 90000).ToList();
        foreach (var f in shooters)
        {
            if (f.Arm <= 0 || f.Alive <= 0) continue;
            var o = site ?? w.Objs.Where(o => o.Kind == OK.Sam && o.Side != f.Side && o.Health > 0.3 && o.QuietUntil <= w.Time && Geo.Dist(f.X, f.Z, o.X, o.Z) < 90000).MinBy(o => Geo.Dist(f.X, f.Z, o.X, o.Z));
            if (o == null || o.InDcs) return false;
            f.Arm--;
            // a HARM only hits the radar: launchers stay, a replacement radar comes (Sim.Hourly); only DEAD destroys it for good
            if (w.Chance(0.4)) { o.Health = Math.Max(0.1, o.Health - 0.6); w.Log(f.Side, "air", $"{f.Callsign} hits the radar of {o.Name} with a HARM.", o.X, o.Z); f.Result += $" HARM hit on {o.Name}."; }
            else { o.QuietUntil = w.Time.AddMinutes(10); f.Result += $" {o.Name} suppressed."; }
            return true;
        }
        return false;
    }

    public static Pilot PilotOf(World w, Downed d) => d.Pilot < 0 ? w.Logbook.First(c => c.Id == ~d.Pilot) : w.Sqns.First(q => q.Id == d.Sqn).Pilots[d.Pilot];

    public static void Loss(World w, Flight f, string how, Side killer, int pilot = -1, bool? ejected = null, Career? human = null)
    {
        if (f.Alive <= 0) return;
        f.Alive--;
        var q = SqnOf(w, f);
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
            bool home = OwnerAt(w, f.X, f.Z) == f.Side;
            p.Status = (ejected ?? w.Chance(0.75)) ? (home ? "active" : "missing") : "KIA";
            if (p.Status == "active") p.Fatigue = 2;
            if (p.Status == "missing") w.Downed.Add(new Downed { Id = w.NewId(), Side = f.Side, Sqn = q.Id, Pilot = p is Career c ? ~c.Id : q.Pilots.IndexOf(p), X = f.X, Z = f.Z, T = w.Time });
            who = $" Pilot {p.Name}: {(p.Status == "active" ? "recovered" : p.Status == "missing" ? "ejected over enemy territory – CSAR under way" : "KIA")}.";
        }
        w.Log(f.Side, "loss", $"{f.Callsign} ({f.Side.Label()}, {f.Type}) loses an aircraft: {how}.{who}", f.X, f.Z);
        f.Result += $" Loss: {how}.";
        if (f.Alive <= 0) { f.Status = "lost"; f.Done = true; }
    }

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
        var q = w.Sqns.Where(x => x.Side == d.Side && x.Roles.Contains("CSAR") && Stations.Usable(w, x, 2) && (w.Daylight || Airframe.PerfOf(x.Type).Night) && Dist(x) < Airframe.PerfOf(x.Type).Radius * 1000 && Reach(w, x, new(d.X, d.Z))).MinBy(Dist);
        if (q == null) return false;
        var pk = Packages.NewPkg(w, d.Side, "CSAR", "pilot", d.Id, p.Name, $"CSAR: {p.Name} ejected beyond the front line – extract");
        pk.Tot = Airframe.Round5(w.Time.AddMinutes(20).AddSeconds(Dist(q) * 1.15 / Airframe.PerfOf(q.Type).Spd));
        var f = Packages.NewFlight(w, pk, q, "CSAR", 2, new(d.X, d.Z), pk.Tot, 100);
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

    static void Rescue(World w, Flight f)
    {
        PointDefense(w, f);                                                 // air defence at the landing site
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
