namespace DcsFront;

/// The land war: order units, take and hold places, combat at the front, allies, ceasefire and end of war.
static class GroundWar
{
    public static Side Enemy(this Side s) => s == Side.Red ? Side.Blue : Side.Red;
    public static readonly Dictionary<UK, double> Pow = new() { [UK.Armor] = 1.4, [UK.Mech] = 1.0, [UK.Motor] = 0.7, [UK.Art] = 0.35, [UK.Shorad] = 0.25 };
    internal static readonly Dictionary<UK, double> Kmh = new() { [UK.Armor] = 22, [UK.Mech] = 25, [UK.Motor] = 32, [UK.Art] = 20, [UK.Shorad] = 25 };
    /// Combat power: below 35 % ammunition it drops to 30 %.
    public static double Power(Unit u) => u.Str * Pow[u.Kind] * Math.Clamp(0.3 + 0.7 * u.Supply / 0.35, 0.3, 1) * (0.5 + 0.5 * u.Morale) * (0.8 + 0.4 * u.Exp);
    public static void Order(World w, Unit u, int dest, string order, string why)
    {
        u.Order = order; u.Why = why;
        if (u.Node == dest && u.Next < 0) { u.Path.Clear(); return; }
        var p = FrontGeo.Path(w, u.Next >= 0 ? u.Next : u.Node, dest, u.Side, false, attack: order is "attack" or "breakout");
        if (p == null) { u.Why = why + " (no route)"; return; }
        u.Path = p;
    }

    internal static void Place(World w, Unit u)
    {
        var a = w.Nodes[u.Node];
        if (u.Next < 0)
        {
            // several units per place slightly offset, so that you can see them
            double ang = u.Id * 2.399, r = 900 + (u.Id % 3) * 500;
            u.X = a.X + Math.Cos(ang) * r; u.Z = a.Z + Math.Sin(ang) * r;
            return;
        }
        var b = w.Nodes[u.Next];
        double len = Math.Max(1, Geo.Dist(a.X, a.Z, b.X, b.Z)), f = Math.Min(1, u.Prog / (FrontGeo.EdgeOf(w, u.Node, u.Next)?.Len ?? len));
        u.X = a.X + (b.X - a.X) * f; u.Z = a.Z + (b.Z - a.Z) * f;
    }

    internal static void Arrive(World w, Unit u)
    {
        var n = w.Nodes[u.Node];
        if (n.Owner != u.Side && !w.Units.Any(o => o.Side != u.Side && o.Node == n.Id && o.Next < 0))
        {
            if (Garrison(w, n) > 0) { Hit(w, u, 0.03); u.Morale = Math.Max(0, u.Morale - 0.05); if (!w.Units.Contains(u)) return; }   // street fighting against the local defence
            Capture(w, n, u.Side, u.Name);
        }
        if (u.Order is "attack" or "breakout" && u.Path.Count == 0 && n.Owner == u.Side)
        {
            // target taken: secure, mass the forces – the next attack is decided again every hour
            u.Why = u.Order == "breakout" ? $"broke out of the pocket to {n.Name}" : $"took {n.Name}, consolidating";
            u.Order = "hold";
            u.Morale = Math.Max(0, u.Morale - 0.1); u.Supply = Math.Max(0, u.Supply - 0.1);
        }
    }

    public static void Capture(World w, Node n, Side side, string by)
    {
        var flip = n.Key == n.Id ? w.Nodes.Where(m => m.Key == n.Id).ToList() : [n];
        foreach (var m in flip) m.Owner = side;
        n.Owner = side;
        var ids = flip.Select(m => m.Id).ToHashSet();
        w.Log(side, "front", $"{n.Name} captured by {side.Label()} ({by}).", n.X, n.Z);
        foreach (var ax in w.Axes.Where(a => a.Keys.Contains(n.Id))) ax.Pause = w.Time.AddHours(ax.Op == "attack" && ax.OpSide == side ? 3 : 8);   // operational pause: reorder, bring up follow-on (shorter in the main effort)
        foreach (var o in w.Objs.Where(o => ids.Contains(o.Node) && o.Side != side && o.Kind != OK.Bridge))
        {
            if (o.Kind is OK.Sam or OK.Ewr or OK.Cp or OK.Tel) { o.Health = 0; w.Log(side, "front", $"{o.Name} abandoned and blown up during the withdrawal.", o.X, o.Z); continue; }
            Logistics.Fl(o.Side, "- captured", o.Stock + o.Fuel); Logistics.Fl(side, "+ prize", (o.Stock + o.Fuel) * 0.3);
            o.Side = side; o.Health *= 0.5; o.Stock *= 0.3; o.Fuel *= 0.3; o.Arms = [];   // captured weapons do not fit
            w.Log(side, "front", $"{o.Name} captured (damaged).", o.X, o.Z);
            if (o.Kind == OK.Airbase) Evacuate(w, o);
        }
        foreach (var c in w.Convoys.Where(c => c.Side != side && c.Leg < c.Path.Count && ids.Contains(c.Path[c.Leg])).ToList()) w.Convoys.Remove(c);
        if (n.Key == n.Id && w.Axes.Any(a => a.Keys.Contains(n.Id))) CampaignOps.Escalate(w, 1, $"{n.Name} has fallen");
    }

    static void Evacuate(World w, Obj ab)
    {
        foreach (var q in w.Sqns.Where(q => q.Base == ab.Id))
        {
            var nb = w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == q.Side && o.Health > 0.3 && o.Id != ab.Id).MinBy(o => Geo.Dist(o.X, o.Z, ab.X, ab.Z));
            if (nb == null) { q.Lost += q.Ac; q.Ac = 0; continue; }
            q.Base = nb.Id;
            w.Log(q.Side, "air", $"{q.Name} relocated to {nb.Name}.", nb.X, nb.Z);
        }
        foreach (var f in w.Flights.Where(f => f.Status == "planned" && w.Sqns.First(q => q.Id == f.Sqn).Base == ab.Id)) f.Status = "cancelled";
    }

    // ---------- Combat ----------

    internal static void Combat(World w)
    {
        foreach (var ax in w.Axes)
        {
            if (FrontGeo.Front(w, ax) is not var (rf, bf) || w.Units.Any(u => u.InDcs && (u.Node == rf || u.Node == bf))) continue;   // this front is fighting in DCS right now
            foreach (var att in new[] { Side.Red, Side.Blue })
            {
                int own = att == Side.Red ? rf : bf, tgt = att == Side.Red ? bf : rf;
                var tn = w.Nodes[tgt];
                if (ax.Op == "attack" && ax.OpSide == att && w.Time < ax.OpSince.AddHours(2)) { Barrage(w, att, tn); continue; }   // Feuervorbereitung
                var a = w.Units.Where(u => u.Side == att && u.Order == "attack" && u.Axis == ax.Id && u.Node == own && u.Next < 0 && !u.InDcs).ToList();
                if (a.Count == 0) continue;
                var d = w.Units.Where(u => u.Side != att && u.Node == tgt && u.Next < 0).ToList();
                if (d.Count == 0)
                {
                    // local defence (police, reservists) in cities and key places: a weak probe gets stuck
                    double g = Garrison(w, tn), sa = Odds(w, att, a, tn).A;
                    if (sa < g * 1.2)
                    {
                        foreach (var u in a) { u.Order = "hold"; u.Why = $"local defense of {tn.Name} holds ({sa:0.0} vs. {g:0.0})"; }
                        w.Log(att, "front", $"Local defense of {tn.Name} repels the {att.Label()} advance.", tn.X, tn.Z);
                        continue;
                    }
                    foreach (var u in a.Where(u => u.Kind is not (UK.Art or UK.Shorad))) { if (g > 0) Hit(w, u, 0.01); Order(w, u, tgt, "attack", $"advancing on {tn.Name}"); }
                    continue;
                }
                var (A, D) = Odds(w, att, a, tn);
                if (A <= 0 || D <= 0) continue;
                if (!w.Daylight && att == Side.Red) A *= 0.85;                    // night fighting: Blue is better equipped
                double r = A / D;
                double dl = 0.012 * Math.Pow(r, 0.7) * (0.5 + w.Rnd()), al = 0.010 * Math.Pow(1 / r, 0.7) * (0.5 + w.Rnd());
                foreach (var g in w.Units.Where(u => u.Kind == UK.Art && u.Next < 0 && Geo.Dist(u.X, u.Z, tn.X, tn.Z) < 30000)) g.Supply = Math.Max(0, g.Supply - 0.005);   // artillery fires along
                foreach (var u in d) { Hit(w, u, dl * (u.Kind is UK.Art or UK.Shorad ? 0.5 : 1)); u.Morale = Math.Max(0, u.Morale - dl * 1.6); u.Supply = Math.Max(0, u.Supply - 0.006); u.Why = $"under attack at {tn.Name} (ratio {r:0.0}:1)"; }
                foreach (var u in a) { Hit(w, u, al); u.Morale = Math.Max(0, u.Morale - al * 1.4); u.Supply = Math.Max(0, u.Supply - 0.008); u.Fuel = Math.Max(0, u.Fuel - 0.002); u.Why = $"attacking {tn.Name} (ratio {r:0.0}:1)"; }
                if (d.FirstOrDefault(u => w.Units.Contains(u)) is { } du && !w.Events.Any(e => e.T > w.Time.AddHours(-6) && e.Kind == "front" && e.Text.StartsWith("CAS requested") && e.Text.Contains(tn.Name)))
                    w.Log(du.Side, "front", $"CAS requested: {du.Name} under attack at {tn.Name}.", tn.X, tn.Z);
                d.RemoveAll(u => !w.Units.Contains(u)); a.RemoveAll(u => !w.Units.Contains(u));
                if (d.Count == 0 || d.Average(u => u.Str) < 0.35 || d.Average(u => u.Morale) < 0.3)
                {
                    foreach (var u in d) Retreat(w, u, ax);
                    w.Log(att, "front", $"Defense at {tn.Name} collapses – {att.Enemy().Label()} withdraws.", tn.X, tn.Z);
                }
                else if (a.Count == 0 || a.Average(u => u.Morale) < 0.3)
                {
                    foreach (var u in a) { u.Order = "hold"; u.Why = $"attack on {tn.Name} called off"; }
                    w.Log(att, "front", $"{att.Label()} attack on {tn.Name} repulsed.", tn.X, tn.Z);
                }
            }
        }
    }
    /// Combat power of the local defence without units: cities and places with depot/port/airfield/plant, stronger in the mountains.
    public static double Garrison(World w, Node n)
    {
        bool site = w.Objs.Any(o => o.Node == n.Id && o.Side == n.Owner && o.Kind is OK.Depot or OK.Port or OK.Airbase or OK.Factory or OK.Cp);
        double g = (n.Size > 6000 ? 0.5 : 0) + (site ? 0.3 : 0) + (n.Key == n.Id ? 0.2 : 0);
        return g * (1 + Math.Clamp(w.Th.Height(n.X, n.Z) / 3000, 0, 0.4));
    }
    /// Artillery preparation: smash positions (entrenchment gone), costs morale and some strength. Consumes the guns' ammunition.
    static void Barrage(World w, Side att, Node tn)
    {
        var guns = w.Units.Where(u => u.Side == att && u.Kind == UK.Art && u.Next < 0 && u.Supply > 0.05 && Geo.Dist(u.X, u.Z, tn.X, tn.Z) < 30000).ToList();
        if (guns.Count == 0) return;
        double fire = guns.Sum(Power);
        foreach (var g in guns) { g.Supply = Math.Max(0, g.Supply - 0.01); g.Why = $"preparatory fire on {tn.Name}"; }
        foreach (var u in w.Units.Where(u => u.Side != att && u.Node == tn.Id && u.Next < 0).ToList())
        {
            u.Dig = Math.Max(0, u.Dig - 0.02 * fire); u.Morale = Math.Max(0, u.Morale - 0.01 * fire); u.Why = $"under artillery fire at {tn.Name}";
            Hit(w, u, 0.002 * fire);
        }
    }
    /// Balance of forces: attacker (+ artillery within 30 km) against the defender at the place (dug in, terrain, town, artillery).
    public static (double A, double D) Odds(World w, Side att, IEnumerable<Unit> a, Node tn)
    {
        double Art(bool mine) => w.Units.Where(u => u.Kind == UK.Art && (u.Side == att) == mine && u.Next < 0 && Geo.Dist(u.X, u.Z, tn.X, tn.Z) < 30000).Sum(Power) * 0.6;
        double terr = 1 + Math.Clamp(w.Th.Height(tn.X, tn.Z) / 3000, 0, 0.4) + (tn.Size > 6000 ? 0.1 : 0);   // mountains/passes: up to +40 %
        var d = w.Units.Where(u => u.Side != att && u.Node == tn.Id && u.Next < 0);
        return (a.Sum(Power) + Art(true), d.Sum(u => Power(u) * (1 + u.Dig)) * terr + Art(false));
    }

    public static void Hit(World w, Unit u, double loss)
    {
        // wrecks stay where they are (also in follow-on missions): one per lost vehicle, scattered around the position
        var tpl = Scenario.Templates[u.Template];
        for (w.WreckAcc += Math.Min(u.Str, loss) * u.Veh; w.WreckAcc >= 1; w.WreckAcc--)
        {
            int n = w.Wrecks.Count + (int)(w.Time.Ticks / TimeSpan.TicksPerMinute % 997);
            var p = Geo.Move(new P(u.X, u.Z), n * 137.5 % 360, 150 + n * 211 % 1200);
            w.Wrecks.Add(new Wreck { Type = tpl[n % tpl.Length], X = p.X, Z = p.Z, Hdg = n * 53 % 360, T = w.Time, Side = u.Side });
        }
        if (w.Wrecks.Count > 400) w.Wrecks.RemoveRange(0, w.Wrecks.Count - 400);
        u.Str = Math.Max(0, u.Str - loss);
        if (u.Str >= 0.08) return;
        w.Units.Remove(u);
        w.Log(u.Side.Enemy(), "front", $"{u.Name} ({u.Side.Label()}) wiped out.", u.X, u.Z);
    }

    static void Retreat(World w, Unit u, Axis ax)
    {
        int i = ax.Keys.IndexOf(u.Node);
        int step = u.Side == Side.Red ? -1 : 1;
        for (int k = i + step; k >= 0 && k < ax.Keys.Count; k += step)
            if (w.Nodes[ax.Keys[k]].Owner == u.Side) { Order(w, u, ax.Keys[k], "withdraw", $"withdrawing to {w.Nodes[ax.Keys[k]].Name}"); u.Dig = 0; return; }
        var safe = w.Nodes.Where(n => n.Owner == u.Side && n.Id != u.Node).MinBy(n => Geo.Dist(n.X, n.Z, u.X, u.Z));
        if (safe != null) Order(w, u, safe.Id, "withdraw", $"withdrawing to {safe.Name}");
    }

    /// Strength trend: ground strength (combat power of the units), ready and repairable aircraft without supporters, SAM sites
    public static void Snapshot(World w)
    {
        double G(Side s) => Math.Round(w.Units.Where(u => u.Side == s).Sum(u => u.Str * Pow[u.Kind]), 1);
        int A(Side s) => w.Sqns.Where(q => q.Side == s && q.Roles.Any(r => r is not ("AWACS" or "Tanker" or "Transport" or "CSAR"))).Sum(q => q.Ac + q.Repair.Count + w.Flights.Where(f => f.Sqn == q.Id && AirCombat.Up(f)).Sum(f => f.Alive));
        int M(Side s) => w.Objs.Count(o => o.Side == s && o.Kind == OK.Sam && !o.Decoy && o.Health > 0.3);
        w.History.Add(new Snap { T = w.Time, RedG = G(Side.Red), BlueG = G(Side.Blue), RedA = A(Side.Red), BlueA = A(Side.Blue), RedS = M(Side.Red), BlueS = M(Side.Blue) });
    }
    /// Hour of a reinforcement: H ≥ 0 from the start of the war, H < 0 that many hours after the ally joined (-1 = not yet).
    internal static int Due(World w, int h, Side s) => h >= 0 ? h : (s == Side.Red ? w.JoinRed : w.JoinBlue) is var j and >= 0 ? j - h : -1;
    /// Ally joins (Setup.Join): when the war escalates to phase 3 or the side is clearly losing after two days.
    internal static void Join(World w, int hour)
    {
        foreach (var (s, text) in w.S.Join)
        {
            if ((s == Side.Red ? w.JoinRed : w.JoinBlue) >= 0 || !(w.Esc >= 2 || hour >= 48 && Logistics.Ground(w, s) < 0.6 * Logistics.Ground(w, s.Enemy()))) continue;
            if (s == Side.Red) w.JoinRed = hour; else w.JoinBlue = hour;
            w.Log(Side.None, "front", text);
            Intel.News(w, "NEW ALLY ENTERS THE WAR", text);
        }
    }
    /// Ceasefire: if the AI side is clearly losing after four days, it offers one (at most twice, 48 h apart, valid 12 h). Accepting = end of war (Web).
    internal static void Truce(World w, int hour)
    {
        var ai = w.Player.Enemy();
        if (w.Truce != "" && w.Time >= w.TruceAt.AddHours(12)) { w.Truce = ""; w.Log(w.Player, "ato", "The ceasefire offer has lapsed – the war goes on."); }
        if (w.Over != "" || hour < 96 || w.Truce != "" || w.Truces >= 2 || w.Time < w.TruceAt.AddHours(48) || Logistics.Ground(w, ai) >= 0.7 * Logistics.Ground(w, w.Player)) return;
        (w.Truces, w.TruceAt) = (w.Truces + 1, w.Time);
        w.Truce = $"{ai.Label()} offers a ceasefire along the current front line.";
        w.Log(w.Player, "ato", $"{w.Truce} Accept or reject it in the campaign view (valid 12 h).");
        Intel.News(w, "CEASEFIRE OFFER", w.Truce);
    }
    /// A campaign objective met right now (Model.Goal).
    internal static bool Met(World w, Goal g)
    {
        int Air(Side s, Snap x) => s == Side.Blue ? x.BlueA : x.RedA;
        var node = w.Nodes.FirstOrDefault(n => n.Name == g.Target);
        return g.Kind switch
        {
            "capture" => node != null && node.Owner == g.For,
            "hold" => node != null && node.Owner == g.For && w.Time >= w.Start.AddDays(w.DeadlineDays),      // the defender's survival of the place
            "airbase" => w.Objs.FirstOrDefault(o => o.Kind == OK.Airbase && o.Name == g.Target) is { } a && a.Side == g.For && a.Health > 0.3,
            "blockade" => w.Objs.FirstOrDefault(o => o.Kind == OK.Port && o.Name == g.Target) is { } p && p.Health > 0 && w.Time - p.LastDeliv > TimeSpan.FromHours(g.Hours),
            "airsup" => w.History.Any(x => x.T >= w.Time.AddHours(-g.Hours)) && w.History.Where(x => x.T >= w.Time.AddHours(-g.Hours)).All(x => Air(g.For, x) > 1.5 * Air(g.For.Enemy(), x)),
            "decapitate" => w.Esc >= 2 && w.Objs.Where(o => o.Kind == OK.Cp && o.Side == g.For.Enemy() && o.Value >= 5).All(o => o.Health < 0.3) && w.Objs.Any(o => o.Kind == OK.Cp && o.Side == g.For.Enemy() && o.Value >= 5),
            _ => false,
        };
    }
    static string Why(World w, Goal g) => g.Kind switch
    {
        "hold" => $"held {g.Target} for {w.DeadlineDays} days", "blockade" => $"blockade of {g.Target} for {g.Hours} h",
        "airsup" => $"air superiority over {g.Hours} h", "decapitate" => "enemy command destroyed",
        "airbase" => $"{g.Target} in one's hands and usable", _ => $"{g.Kind} {g.Target}",
    };
    /// The objectives end the war: a side that meets all of its own goals wins, and a side whose defended
    /// place or airbase is past saving loses (the deadline closes a "hold", a wrecked airbase cannot be rebuilt).
    static bool Objectives(World w)
    {
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            var own = w.Goals.Where(g => g.For == s).ToList();
            bool won = own.Count > 0 && own.All(g => Met(w, g));
            var lost = w.Goals.Where(g => g.For == s.Enemy() && g.Kind is "hold" or "airbase" &&
                (g.Kind == "hold" ? w.Nodes.FirstOrDefault(n => n.Name == g.Target) is { } n && n.Owner != g.For && w.Time >= w.Start.AddDays(w.DeadlineDays)
                                  : w.Objs.FirstOrDefault(o => o.Kind == OK.Airbase && o.Name == g.Target) is not { } a || a.Side != g.For || a.Health <= 0.3)).ToList();
            if (!won && lost.Count == 0) continue;
            w.Over = won ? $"End of war – {s.Label()} achieves the campaign objective: {string.Join(", ", own.Select(g => Why(w, g)))}."
                         : $"End of war – {s.Label()} wins: {s.Enemy().Label()} can no longer defend {string.Join(", ", lost.Select(g => g.Target))}.";
            w.Speed = 0;
            w.Log(Side.None, "war end", w.Over);
            return true;
        }
        return false;
    }
    /// End of war: first the campaign objectives, otherwise a side has lost all key places of the axes or all
    /// airfields, or has only 20 % of the enemy's ground strength.
    internal static void Victory(World w)
    {
        if (w.Over != "") return;
        if (w.Goals.Count > 0 && Objectives(w)) return;
        double Str(Side s) => w.Units.Where(u => u.Side == s).Sum(u => u.Str);
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            double r = Str(s) / Math.Max(0.01, Str(s.Enemy()));
            var econ = w.Objs.Where(o => o.Side == s && o.Kind is OK.Port or OK.Factory or OK.Depot or OK.Cp).ToList();
            double e = econ.Sum(o => o.Value * o.Health) / Math.Max(0.01, econ.Sum(o => o.Value));
            bool land = w.Axes.Count > 0;                                   // without a land front (air/sea war) the war economy counts – earliest after 7 days (repair is running)
            string why = land && w.Axes.SelectMany(a => a.Keys).All(k => w.Nodes[k].Owner != s) ? "has lost all key towns"
                : !w.Objs.Any(o => o.Kind == OK.Airbase && o.Side == s && o.Health > 0) ? "has lost all airfields"
                : land && r < 0.2 ? $"is down to {r:P0} of the enemy's ground strength"
                : !land && econ.Count > 0 && e < 0.25 && w.Time >= w.Start.AddDays(7) ? $"has lost its war economy (ports, factories, depots, HQs at {e:P0})" : "";
            if (why == "") continue;
            w.Over = $"End of war – {s.Enemy().Label()} wins: {s.Label()} {why}.";
            w.Speed = 0;
            w.Log(Side.None, "war end", w.Over);
            return;
        }
    }
}
