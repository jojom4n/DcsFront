namespace DcsFront;

/// Missiles and drones: salvos from fixed launch sites, shoot-and-scoot launchers, their target choice and their defence.
static class RocketWar
{
    /// Missiles and drones (launch posture): salvo on the most valuable known target of the enemy (ports, plants, depots, airfields).
    /// Every Patriot battery in range engages with 60 % (2 missiles). A hit or destroyed launch position = fewer or no salvos.
    internal static void Rockets(World w)
    {
        foreach (var (s, from, perDay) in w.S.Rockets)
        {
            if (w.Time.Hour % (24 / perDay) != 0) continue;
            var src = w.Objs.FirstOrDefault(o => o.Name == from);
            if (src == null || src.Side != s || src.Health < 0.3) continue;
            if (RocketTarget(w, src, 1e9) is { } t) Salvo(w, src, t, 0.3 * src.Health);
        }
    }

    /// Most valuable known enemy target in range that the war phase releases.
    static Obj? RocketTarget(World w, Obj src, double range)
    {
        var know = w.Intel(src.Side);
        return w.Objs.Where(o => o.Side == src.Side.Enemy() && o.Kind is OK.Port or OK.Factory or OK.Depot or OK.Airbase && o.Health > 0.3 && CampaignOps.Roe(w, o) && know.ContainsKey($"O{o.Id}") && Geo.Dist(o.X, o.Z, src.X, src.Z) < range)
            .MaxBy(o => o.Value * o.Health * (0.6 + 0.8 * w.Rnd()));
    }

    /// Impact at t – every Patriot battery in range engages with 60 % (2 missiles).
    static void Salvo(World w, Obj src, Obj t, double dmg)
    {
        var pat = w.Objs.Where(o => o.Side == t.Side && o.Kind == OK.Sam && o.Sys == "Patriot" && o.Health > 0.3 && o.Missiles >= 2 && !o.Decoy && Geo.Dist(o.X, o.Z, t.X, t.Z) < o.Range).ToList();
        foreach (var p in pat) p.Missiles -= 2;
        if (pat.Count > 0 && w.Chance(1 - Math.Pow(0.4, pat.Count)))
        {
            w.Log(Side.None, "air", $"Missile attack from {src.Name} on {t.Name} – intercepted ({string.Join(", ", pat.Select(p => p.Name))}).", t.X, t.Z);
            return;
        }
        double before = t.Health;
        t.Health = Math.Max(0, t.Health - dmg);
        if (t.Kind == OK.Depot) { t.Stock *= 0.85; t.Fuel *= 0.85; }
        w.Log(Side.None, "air", $"Missile impact from {src.Name}: {t.Name} hit, condition {before:P0} → {t.Health:P0}.", t.X, t.Z);
    }

    /// Missile launchers (Scud/MLRS): prefer to fire at night, then pack up. The launch gives the position away (satellite, AWACS) –
    /// hunt for the launcher. If the enemy knows the position exactly, it moves on (shoot and scoot). 2 missiles of resupply per day.
    internal static void Launchers(World w)
    {
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Tel && o.Health > 0.3 && !o.InDcs).ToList())
        {
            var foe = w.Intel(o.Side.Enemy());
            if (w.Time.Hour == 6) o.Missiles = Math.Min(6, o.Missiles + 2);
            if (w.Time >= o.QuietUntil && foe.TryGetValue($"O{o.Id}", out var k) && Geo.Dist(k.X, k.Z, o.X, o.Z) < 500)
            {
                var (nx, nz) = Scenario.Near(w, o.X, o.Z, 15000);
                if (Sar.OwnerAt(w, nx, nz) != o.Side) continue;
                (o.X, o.Z, o.QuietUntil) = (nx, nz, w.Time.AddHours(1));
                w.Log(o.Side, "air", $"{o.Name} moved to a new hide – the enemy had located it.", o.X, o.Z);
                continue;
            }
            if (w.Time < o.QuietUntil || o.Missiles == 0 || !w.Chance(w.Daylight ? 0.1 : 0.25) || RocketTarget(w, o, o.Sys == "MLRS" ? 80000 : 300000) is not { } t) continue;
            o.Missiles--;
            Salvo(w, o, t, 0.25);
            foe[$"O{o.Id}"] = new Sight { X = o.X, Z = o.Z, T = w.Time, Src = "Launch detected", Str = o.Health };
            o.QuietUntil = w.Time.AddHours(1 + w.Rnd());
        }
    }
}
