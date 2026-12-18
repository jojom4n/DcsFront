namespace DcsFront;

/// Operational art: war phases and ROE, the main effort per side, staging and reserves, airlanding, reinforcements in transit.
static class CampaignOps
{
    /// Airlanding at the target: landed forces (strength per landed aircraft) take the place if nobody holds it.
    public static void Drop(World w, Flight f)
    {
        var n = w.Nodes[f.Target];
        var tpl = w.S.Oob.Where(o => o.S == f.Side).OrderBy(o => o.K == UK.Motor ? 0 : 1).First().Tpl;
        var u = Scenario.NewUnit(w, f.Side, UK.Motor, -1, "reserve", n, tpl, $"Air assault group {f.Callsign}");
        (u.Str, u.Supply, u.Order) = (Math.Clamp(0.25 * f.Alive, 0.1, 0.5), 0.5, "hold");
        f.Result = $"Troops landed at {n.Name}.";
        if (n.Owner != f.Side && !w.Units.Any(x => x.Side != f.Side && x.Node == n.Id)) GroundWar.Capture(w, n, f.Side, "air assault");
        w.Log(f.Side, "front", $"{f.Callsign}: air assault group landed at {n.Name} behind the enemy front.", n.X, n.Z);
        Intel.News(w, "AIR ASSAULT", $"{f.Side.Label()} troops land at {n.Name}.");
    }

    // ---------- War phases, allies, ceasefire ----------

    /// War phase (ROE): 0 military targets only, 1 + plants/ports, 2 + government/general staff (command posts from value 5).
    public static bool Roe(World w, Obj o) => o.Kind switch { OK.Factory or OK.Port => w.Esc >= 1, OK.Cp => o.Value < 5 || w.Esc >= 2, _ => true };

    public static void Escalate(World w, int lvl, string why)
    {
        if (w.Esc >= lvl) return;
        w.Esc = lvl;
        var what = lvl == 1 ? "factories, power plants and ports are cleared as targets" : "government and high-command targets are cleared";
        w.Log(Side.None, "ato", $"Escalation – {why}: {what}.");
        Intel.News(w, $"WAR ESCALATES – PHASE {lvl + 1}", $"{why}: {what}.");
    }
    /// Reinforcements travel in: by ship into the port, by rail from the map edge to the depot – or they are raised on site.
    internal static void Reinforce(World w, int i)
    {
        var r = w.S.Reinf[i];
        if (Scenario.Find(w, r.At) is not { } t) return;
        var to = t.Owner == r.S ? w.Objs.Where(o => o.Node == t.Id && o.Side == r.S && o.Kind is OK.Port or OK.Depot).OrderBy(o => o.Kind == OK.Port ? 0 : 1).FirstOrDefault() : null;
        if (to?.Kind == OK.Port && to.Health > 0 && Scenario.SeaGate(w, to) is var (x, z, _))
        {
            w.Convoys.Add(new Convoy { Id = w.NewId(), Side = r.S, From = -1, To = to.Id, Trucks = 4 * r.N, Trucks0 = 4 * r.N, X = x, Z = z, Ship = true, Reinf = i });
            w.Log(r.S, "front", $"Troopship with {r.Name} en route to {to.Name}.", x, z);
            return;
        }
        if (to != null)
        {
            var best = w.S.Gates.Where(g => g.S == r.S).Select(g => Scenario.Find(w, g.At)).OfType<Node>().Where(g => g.Owner == r.S && g.Id != t.Id)   // at the feed-in place itself: straight there
                .Select(g => (g, p: FrontGeo.Path(w, g.Id, t.Id, r.S, true, rail: true))).Where(x => x.p != null).OrderBy(x => FrontGeo.PathLen(w, x.g.Id, x.p!)).FirstOrDefault();
            if (best.p != null)
            {
                w.Convoys.Add(new Convoy { Id = w.NewId(), Side = r.S, From = -1, Origin = best.g.Id, To = to.Id, Path = best.p, Trucks = 20 * r.N, Trucks0 = 20 * r.N, X = best.g.X, Z = best.g.Z, Rail = true, Reinf = i });
                w.Log(r.S, "front", $"Troop train with {r.Name} rolling from {best.g.Name} to {t.Name}.", best.g.X, best.g.Z);
                return;
            }
        }
        Spawn(w, i, t, 1);
    }

    internal static void Spawn(World w, int i, Node at, double str)
    {
        var r = w.S.Reinf[i];
        var n = at.Owner == r.S ? at : w.Nodes.Where(n => n.Owner == r.S).MinBy(n => Geo.Dist(n.X, n.Z, at.X, at.Z))!;
        for (int j = 0; j < r.N; j++)
        {
            var u = Scenario.NewUnit(w, r.S, r.K, -1, "reserve", n, r.Tpl, r.N == 1 ? r.Name : $"{r.Name} {j + 1}");
            u.Str = Math.Clamp(str, 0.1, 1);
            w.Log(r.S, "front", $"Reinforcements: {u.Name} arrives at {n.Name}{(str < 0.99 ? $" ({u.Str:P0} combat-ready – losses in transit)" : "")}.", n.X, n.Z);
        }
    }

    // ---------- Operations: main effort per side ----------

    /// At most one main effort per side: staging (reserves, artillery, bring stock up, 12–24 h) → attack (2 h fire preparation, then assault)
    /// → culmination (ammunition, fuel, losses, morale, 72 h) → consolidation (12 h). Then the enemy often attacks on the same axis.
    internal static void Ops(World w)
    {
        foreach (var ax in w.Axes.Where(a => a.Op != ""))
        {
            var s = ax.OpSide; double h = (w.Time - ax.OpSince).TotalHours;
            if (FrontGeo.Front(w, ax) is not var (rf, bf)) { EndOp(w, ax, $"Axis {ax.Name}: front dissolved."); continue; }
            int own = s == Side.Red ? rf : bf, enemy = s == Side.Red ? bf : rf;
            if (ax.Op != "consolidation") foreach (var u in FrontGeo.AtFront(w, s, own)) u.Axis = ax.Id;   // in the main effort everything standing at the front place fights
            var at = FrontGeo.AtFront(w, s, own).ToList();
            var op = w.Units.Where(u => u.Side == s && u.Axis == ax.Id && u.Kind is not (UK.Art or UK.Shorad) && u.Order is not ("refit" or "withdraw")
                                        && Geo.Dist(u.X, u.Z, w.Nodes[own].X, w.Nodes[own].Z) < 60000).ToList();   // also those already advanced
            var (A, D) = GroundWar.Odds(w, s, at, w.Nodes[enemy]);
            double mun = op.Count == 0 ? 0 : op.Average(u => u.Supply), pol = op.Count == 0 ? 0 : op.Average(u => u.Fuel);
            switch (ax.Op)
            {
                case "staging":
                    if (h >= 6 && A < 1.3 * D) Reserves(w, s, ax, own, 1, $"reinforcing the attack on {w.Nodes[enemy].Name}");
                    if (!ax.Warned && h >= 6 && w.Chance(0.25))
                    {
                        ax.Warned = true;
                        w.Log(s.Enemy(), "front", $"Recon: {s.Label()} massing forces at {w.Nodes[own].Name} – attack on axis {ax.Name} likely.", w.Nodes[own].X, w.Nodes[own].Z);
                    }
                    bool moving = w.Units.Any(u => u.Side == s && u.Axis == ax.Id && u.Order == "redeploy");
                    if (h >= 12 && (!moving || h >= 24) && mun >= 0.6 && pol >= 0.5 && A >= 1.1 * D && (w.Daylight || s == Side.Blue) && w.Chance(0.35))
                    {
                        Stage(ax, "attack", w.Time);
                        w.Log(Side.None, "front", $"{s.Label()} attacks on axis {ax.Name}: artillery fire on {w.Nodes[enemy].Name}, then assault ({A:0.0} vs. {D:0.0}).", w.Nodes[enemy].X, w.Nodes[enemy].Z);
                    }
                    else if (h >= 30) EndOp(w, ax, $"{s.Label()} calls off the attack on axis {ax.Name}: {(A < 1.1 * D ? $"too weak ({A:0.0} vs. {D:0.0})" : "insufficient supply")}.");
                    break;
                case "attack":
                    double str = op.Count == 0 ? 0 : op.Average(u => u.Str), mor = op.Count == 0 ? 0 : op.Average(u => u.Morale);
                    string? why = op.Count == 0 || str < 0.45 ? "losses too high" : mun < 0.3 ? "ammo exhausted" : pol < 0.15 ? "fuel exhausted" : mor < 0.4 ? "morale exhausted"
                        : h >= 72 ? "forces exhausted after three days" : h >= 8 && A <= D && !op.Any(u => u.Order == "attack") ? $"no breakthrough ({A:0.0} vs. {D:0.0})" : null;
                    if (why != null && w.Time >= ax.Pause)
                    {
                        Stage(ax, "consolidation", w.Time);
                        foreach (var u in op.Where(u => u.Order == "attack")) { u.Order = "hold"; u.Path.Clear(); u.Why = $"attack halted: {why}"; }
                        w.Log(Side.None, "front", $"{s.Label()} attack on axis {ax.Name} stalls at {w.Nodes[enemy].Name}: {why}.", w.Nodes[enemy].X, w.Nodes[enemy].Z);
                    }
                    break;
                case "consolidation":
                    if (h >= 12) EndOp(w, ax, null);
                    break;
            }
        }
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            if (w.Axes.Any(a => a.Op != "" && a.OpSide == s) || w.Time < w.CmdOf(s).NextOp) continue;
            Axis? best = null; double bs = 0; int bown = -1, ben = -1;
            foreach (var ax in w.Axes.Where(a => a.Op == "" && w.Time >= a.Pause))
            {
                if (FrontGeo.Front(w, ax) is not var (rf, bf)) continue;
                int own = s == Side.Red ? rf : bf, enemy = s == Side.Red ? bf : rf;
                var force = FrontGeo.AtFront(w, s, own).Concat(FreeReserves(w, s, own).Take(2)).ToList();
                var (A, D) = GroundWar.Odds(w, s, force, w.Nodes[enemy]);
                if (A < 1.5 || force.Average(u => u.Str) < 0.6) continue;              // at least two effectives battalions
                bool counter = ax.OpSide == s.Enemy() && w.Time < ax.OpSince.AddHours(24);   // the enemy just ran aground here
                double score = A / Math.Max(D, 0.05) * (ax.Push == s ? 1.15 : 0.85) * (counter ? 1.4 : 1) * (0.85 + 0.3 * w.Rnd());
                if (score > bs) { bs = score; best = ax; bown = own; ben = enemy; }
            }
            if (best == null || bs < 1.25) continue;
            bool ctr = best.OpSide == s.Enemy() && w.Time < best.OpSince.AddHours(24);
            Stage(best, "staging", w.Time); best.OpSide = s; best.Warned = false;
            int n = Reserves(w, s, best, bown, 2, $"staging for the attack on {w.Nodes[ben].Name}");
            w.Log(s, "front", $"Commander {s.Label()}: {(ctr ? "counterattack" : "main effort")} on axis {best.Name} – staging at {w.Nodes[bown].Name}{(n > 0 ? $", {n} reserve(s) moving up" : "")}, attack in 12–24 h.", w.Nodes[bown].X, w.Nodes[bown].Z);
        }
    }

    static void Stage(Axis ax, string op, DateTime t) { ax.Op = op; ax.OpSince = t; }
    static void EndOp(World w, Axis ax, string? why)
    {
        if (why != null) w.Log(Side.None, "front", why);
        ax.Op = ""; ax.OpSince = w.Time;                                    // OpSide stays: recognises a counter-attack
        w.CmdOf(ax.OpSide).NextOp = w.Time.AddHours(12);
    }

    static IEnumerable<Unit> FreeReserves(World w, Side s, int node) =>
        w.Units.Where(u => u.Side == s && u.Role == "reserve" && u.Order == "reserve" && u.Next < 0 && u.Path.Count == 0 && u.Kind is not (UK.Art or UK.Shorad)
                           && Geo.Dist(u.X, u.Z, w.Nodes[node].X, w.Nodes[node].Z) < 250000)
               .OrderBy(u => Geo.Dist(u.X, u.Z, w.Nodes[node].X, w.Nodes[node].Z));
    static int Reserves(World w, Side s, Axis ax, int node, int max, string why)
    {
        var l = FreeReserves(w, s, node).Take(max).ToList();
        foreach (var u in l) { u.Role = "front"; u.Axis = ax.Id; GroundWar.Order(w, u, node, "redeploy", why); }
        return l.Count;
    }
    /// Local leadership of an axis: move up to the front, assault in the main effort, otherwise attack only with clear superiority, reserves for defence, refit.
    internal static void Operate(World w, Axis ax)
    {
        if (FrontGeo.Front(w, ax) is not var (rf, bf)) return;
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            int own = s == Side.Red ? rf : bf, enemy = s == Side.Red ? bf : rf;
            var on = w.Nodes[own]; var en = w.Nodes[enemy];
            bool myOp = ax.Op != "" && ax.OpSide == s;
            var mine = w.Units.Where(u => u.Side == s && u.Axis == ax.Id && !u.InDcs).ToList();
            foreach (var u in mine.Where(u => u.Role == "front" && u.Order != "withdraw" && u.Order != "refit" && u.Node != own && u.Next < 0 && u.Path.Count == 0
                                              && (u.Kind != UK.Art || myOp && Geo.Dist(u.X, u.Z, en.X, en.Z) > 25000)))
                GroundWar.Order(w, u, own, "redeploy", u.Kind == UK.Art ? $"artillery moving into position against {en.Name}" : $"moving up to the front at {on.Name}");
            foreach (var u in mine.Where(u => u.Order == "withdraw" && u.Next < 0 && u.Path.Count == 0))
            {
                if (u.Str < 0.6 || u.Morale < 0.5) { var dp = Logistics.NearestDepot(w, u); if (dp != null) GroundWar.Order(w, u, dp.Node, "refit", $"refitting at {dp.Name}"); else u.Order = "hold"; }
                else { u.Order = "hold"; u.Role = "front"; }
            }
            var at = mine.Where(u => u.Node == own && u.Next < 0).ToList();
            bool Combatant(Unit u) => u.Kind is not (UK.Art or UK.Shorad);
            bool Fit(Unit u) => u.Supply >= 0.3 && u.Fuel >= 0.1 && u.Morale > 0.45;
            var (A, D) = GroundWar.Odds(w, s, at.Where(Combatant), en);                                        // our attack
            var (EA, ED) = GroundWar.Odds(w, s.Enemy(), w.Units.Where(u => u.Side != s && Combatant(u) && (u.Node == enemy && u.Next < 0 || u.Order == "attack" && Geo.Dist(u.X, u.Z, on.X, on.Z) < 40000)), on);   // his attack, also incoming
            bool assault = myOp && ax.Op == "attack" && w.Time >= ax.OpSince.AddHours(2) && w.Time >= ax.Pause && A > D;
            bool local = ax.Op == "" && w.Time >= ax.Pause && at.Count > 0 && at.Average(u => u.Supply) > 0.5 && at.Average(u => u.Fuel) > 0.35
                         && at.Average(u => u.Morale) > 0.55 && A > 2.0 * Math.Max(D, 0.05);   // without a main effort only with clear superiority
            bool was = at.Any(u => u.Order == "attack");
            foreach (var u in at.Where(Combatant))
            {
                if ((assault || local) && Fit(u)) { if (u.Order != "attack") { u.Order = "attack"; u.Why = $"attacking {en.Name} ({A:0.0} vs. {D:0.0})"; u.Dig = 0; } }
                else if (u.Order == "attack") { u.Order = "defend"; u.Why = !Fit(u) ? $"not fit to attack (ammo {u.Supply:P0}, fuel {u.Fuel:P0}, morale {u.Morale:P0})" : $"too weak to attack {en.Name} ({A:0.0} vs. {D:0.0})"; }
            }
            if (local && !was && at.Any(u => u.Order == "attack")) w.Log(s, "front", $"Local attack by {s.Label()} on {en.Name} ({A:0.0} vs. {D:0.0}).", en.X, en.Z);
            foreach (var u in at.Where(u => u.Order is "hold" or "redeploy" or "reserve"))
            { u.Order = "defend"; u.Why = myOp && ax.Op == "staging" ? $"staging at {on.Name} for the attack on {en.Name}" : $"defending {on.Name}"; }
            // reserves for defence, if the enemy could break through
            if (!myOp && EA > ED * 0.9) Reserves(w, s, ax, own, 1, $"reserve to {on.Name}: enemy superior ({EA:0.0} vs. {ED:0.0})");
            if (!(myOp && ax.Op == "attack"))
                foreach (var u in at.Where(u => u.Str < 0.3 && u.Order != "attack")) { var dp = Logistics.NearestDepot(w, u); if (dp != null && dp.Node != u.Node) GroundWar.Order(w, u, dp.Node, "refit", $"badly weakened, refitting at {dp.Name}"); }
        }
    }
}
