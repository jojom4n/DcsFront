namespace DcsFront;
/// Flight lifecycle: the clock that drives every flight, launch, landing,
/// turnaround, abort and the photo run.

class FlightOps
{

    public static void Tick(World w)
    {
        foreach (var f in w.Flights.Where(f => !f.Done && !f.InDcs).ToList()) Step(w, f);
        foreach (var (f, o) in AirCombat.Engage(w)) Apply(w, f, o);
        Qra(w);
    }

    /// AirCombat resolves the fight and reports what it needs of the sortie; the lifecycle
    /// carries it out (photo run, rescue, cargo, pilot credit, abort). Combat never tasks a flight.
    static void Apply(World w, Flight f, AirCombat.Outcome o)
    {
        if (o.Rescue) Sar.Rescue(w, f);
        if (o.Photo) Photo(w, f);
        if (o.Drop) CampaignOps.Drop(w, f);
        if (o.Credit is { } cs) foreach (var i in cs) Credit(w, Sar.SqnOf(w, f), i);
        if (o.Abort is { } why) Abort(w, f, why);
    }

    /// Quick reaction alert: enemy in own airspace, picked up by radar, under 40 km in front of a base with fighters -> 2 fighters launch against the contact.
    static void Qra(World w)
    {
        foreach (var e in w.Flights.Where(f => AirCombat.Airborne(f) && f.Alive > 0).ToList())
        {
            var s = e.Side.Enemy();
            foreach (var q in w.Sqns.Where(q => q.Side == s && q.Roles.Contains("CAP")))
            {
                var b = Stations.BaseOf(w, q);
                double d = Geo.Dist(b.X, b.Z, e.X, e.Z);
                if (d > 40000 || w.Flights.Any(f => f.TargetKind == $"qra:{b.Id}" && !f.Done) || !Stations.Usable(w, q, 2)
                    || Sar.OwnerAt(w, e.X, e.Z) != s || Intel.Radar(w, s, e.X, e.Z, e.Alt) == null) continue;
                var p = Packages.NewPkg(w, s, "CAP", $"qra:{b.Id}", -1, $"QRA {b.Name}", $"Scramble: contact {d / 1000:0} km from {b.Name}");
                var f = NewFlight(w, p, q, "CAP", 2, new(e.X, e.Z), w.Time.AddMinutes(10).AddSeconds(1.3 * d / Airframe.PerfOf(q.Type).Spd), 6000, 20);
                f.Why = p.Why;
                w.Log(s, "air", $"QRA {b.Name}: {f.Callsign} ({q.Type}) scrambles against a contact {d / 1000:0} km from the field.", b.X, b.Z);
                break;
            }
        }
    }

    static void Step(World w, Flight f)
    {
        if (f.Status == "cancelled") { f.Done = true; return; }
        var q = Sar.SqnOf(w, f);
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
        if (tw != null && !f.Struck && w.Time >= tw.T && f.Status != "aborted") { f.Struck = true; Apply(w, f, AirCombat.Strike(w, f)); }
        if (f.Struck && f.Status == "airborne") f.Status = "RTB";
        if (f.Task == "CAS" && f.Status == "on task" && w.Time.Minute % 10 == 0 && f.Passes < 2) { f.Passes++; AirCombat.Cas(w, f); }
        if (f.Task == "SEAD" && (tw ?? o1) is { } sw && w.Time >= sw.T.AddMinutes(-6) && w.Time <= (o2?.T ?? sw.T.AddMinutes(8)) && (tw != null || w.Time.Minute % 10 == 0)) AirCombat.Harm(w, f, null);   // on station: every 10 min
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
        var q = Sar.SqnOf(w, f);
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
        Logistics.Fl(b.Side, "- Air operations", pol + Math.Min(b.Stock, mun)); b.Fuel -= pol; b.Stock = Math.Max(0, b.Stock - mun);
        if (Airframe.Lift(f.Type) > 0 && f.TargetKind == "lift") { f.Cargo = Math.Max(0, Math.Min(Airframe.Lift(f.Type) * f.N, Math.Min(b.Stock, b.Fuel))); b.Stock -= f.Cargo / 2; b.Fuel -= f.Cargo / 2; }
        f.Pilots = q.Pilots.Select((p, i) => (p, i)).Where(t => t.p.Status == "active").OrderBy(t => t.p.Fatigue).Take(f.N).Select(t => t.i).ToList();
        foreach (var i in f.Pilots) { q.Pilots[i].Sorties++; q.Pilots[i].Fatigue += 0.3; }
        f.Status = "airborne";
        return true;
    }

    public static void LandFlight(World w, Flight f)
    {
        var q = Sar.SqnOf(w, f);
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
        w.Log(q.Side, "air", $"{p.Name} ({q.Name}) gains experience – now {Mission.Skill[p.Skill]}.");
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
        var b = Stations.BaseOf(w, Sar.SqnOf(w, f));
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
        if (!f.InDcs) AirCombat.PointDefense(w, f);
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


    public static Flight NewFlight(World w, Pkg p, Sqn q, string task, int n, P tgt, DateTime tot, double alt, double station = 0, ThreatGrid? grid = null)
    {
        var f = new Flight { Id = w.NewId(), Pkg = p.Id, Side = q.Side, Sqn = q.Id, Type = q.Type, N = n, Alive = n, Task = task, Tot = tot, Target = p.Target, TargetKind = p.TargetKind };
        int k = f.Id;
        bool shell = p.Name == "Shell";                                     // tanker to station (radio plan: Texaco 270/51X, Shell 271/52X), relief counts up
        string sc = task == "AWACS" ? "Magic" : shell ? "Shell" : "Texaco";
        if (task is "AWACS" or "Tanker" && q.Side == Side.Blue)
            f.Callsign = $"{sc} {1 + w.Flights.Count(o => !o.Done && o.Side == Side.Blue && o.Task == task && o.Callsign.StartsWith(sc)) % 9}";
        else f.Callsign = q.Side == Side.Blue ? $"{BlueCs[k % 8]} {k / 8 % 9 + 1}" : $"{RedCs[k % 8]} {k / 8 % 9 + 1}";
        f.Freq = task switch { "AWACS" => 251.0, "Tanker" => shell ? 271.0 : 270.0, _ => 300 + (f.Id % 79) * 1.25 };
        f.Tacan = task == "Tanker" ? (shell ? 52 : 51) : 0;
        f.Load = task is "AWACS" or "Tanker" ? "" : Loadout.PickLoad(w, q, task, n);
        f.Missiles = Loadout.A2aCount(f.Load) * n;
        f.Arm = Loadout.ArmCount(f.Load) * n;
        var b0 = Stations.BaseOf(w, q);
        f.Route = Routing.BuildRoute(w, f, b0, tgt, tot, alt, station, grid ?? new ThreatGrid(new(b0.X, b0.Z), tgt, ThreatModel.Threats(w, q.Side), Routing.Plans(w, b0, tgt, alt, q.Type), w.Th));
        f.Takeoff = f.Route[0].T; f.Land = f.Route[^1].T;
        f.X = f.Route[0].X; f.Z = f.Route[0].Z;
        p.Flights.Add(f.Id);
        w.Flights.Add(f);
        return f;
    }

    public static readonly string[] BlueCs = ["Enfield", "Springfield", "Uzi", "Colt", "Dodge", "Ford", "Chevy", "Pontiac"];
    public static readonly string[] RedCs = ["Sokol", "Vostok", "Kobra", "Zmey", "Tango", "Alfa", "Delta", "Sigma"];

    /// Airfield open: runway at least that intact (other targets: overall state)
    public static bool Open(Obj b, double min = 0.4) => b.P("Runway") >= min;
}