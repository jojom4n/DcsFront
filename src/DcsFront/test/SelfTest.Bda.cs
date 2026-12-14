// Bda suite - battle damage assessment and reconnaissance claims - BdaTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class BdaTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = OrbatBuild.Create(th, 4);
        War.Advance(w, w.Time.AddHours(24));
        var claims = w.Intel(Side.Blue).Count(k => k.Value.Claim);
        var recon = w.Flights.Where(f => f.Task == "Recon").ToList();
        var photos = w.Events.Where(e => e.Text.Contains(" recon: Photos of ")).ToList();
        var ok = w.Intel(Side.Blue).Where(k => k.Value.Src.StartsWith("Recon ") && k.Key[0] == 'O').All(k => !k.Value.Claim);   // photo = confirmed (after that repairs count)
        check(claims + photos.Count > 0 && recon.Count > 0 && photos.Count > 0 && ok,
            $"BDA: {claims} unconfirmed reports open, {recon.Count} recon flights, {photos.Count} confirmed - e.g. {photos.FirstOrDefault()?.Text}");

        // parts (features): the runway closes the ramp, shelter hits cost aircraft, runway repaired first, DCS buildings -> part
        var p = OrbatBuild.Create(th, 5);
        var ab = p.Objs.First(o => o.Kind == OK.Airbase && o.BaseId > 0 && p.Sqns.Any(q => q.Base == o.Id && q.Ac > 4));
        int ac = p.Sqns.Where(q => q.Base == ab.Id).Sum(q => q.Ac);
        var rwy = AirCombat.HitPart(p, ab, 0, 0.8);
        bool shut = !FlightOps.Open(ab) && ab.Health > 0.6 && AirCombat.AutoPart(p, ab) == 1;
        var shl = AirCombat.HitPart(p, ab, 1, 0.9);
        int lost = ac - p.Sqns.Where(q => q.Base == ab.Id).Sum(q => q.Ac);
        double fuel0 = ab.Fuel;
        AirCombat.HitPart(p, ab, 3, 1);
        for (int i = 0; i < 3; i++) ab.Fix(0.06);
        bool first = FlightOps.Open(ab, 0.35) && ab.P("Shelters") < 0.2;
        ab.Health = ab.Health;                                                    // the setter spreads nothing when unchanged
        var dp = p.Objs.First(o => o.Kind == OK.Depot);
        double s0 = dp.Stock;
        p.Mission = "tok"; p.MissionStart = p.Time.Date;
        Bridge.Feed(p, [$"DCSFRONT|tok|DEAD|{(p.Time - p.Time.Date).TotalSeconds:0}|O{dp.Id}-1/{Scenario.Statics[OK.Depot].Length}|{dp.X:0}|{dp.Z:0}"]);
        p.Mission = "";
        check(shut && lost > 0 && fuel0 > 0 && ab.Fuel < fuel0 * 0.5 && first && dp.P("Warehouses") < 0.8 && dp.P("Fuel tanks") > 0.9 && dp.Stock < s0,
            $"parts: {ab.Name} {rwy} -> closed, {shl}; fuel farm burning, runway repaired first (open after 3 h, shelters {ab.P("Shelters"):P0}); DCS building 1 -> warehouses {dp.P("Warehouses"):P0}");

        // weapon stores: without guided weapons the AI flies free-fall bombs, the player has to reconfigure; landing brings missiles back, resupply every hour
        var a = OrbatBuild.Create(th, 6, at: SelfTest.Dawn);
        string Ag(Flight f) => Loadout.Need(f.Load).Keys.FirstOrDefault(k => !k.StartsWith("AAM")) ?? "";   // air-to-ground class of the loadout
        List<Flight> Cands() => a.Flights.Where(f => f.Status == "planned" && Ag(f) != "" && f.Takeoff > a.Time.AddMinutes(20)).ToList();
        War.Advance(a, a.Time.AddHours(4));
        for (int i = 0; i < 16 && Cands().Count < 2; i++) War.Advance(a, a.Time.AddMinutes(30));
        var sf = Cands();
        check(sf.Count >= 2, $"weapons: {sf.Count} planned flights with air-to-ground weapons");
        if (sf.Count < 2) return;
        var (ai, pl) = (sf[0], sf[1]);
        string c1 = Ag(ai), c2 = Ag(pl);
        var ib = a.Objs.First(o => o.Id == Sar.SqnOf(a, ai).Base);
        Loadout.Stores(a, ib)[c1] = 0; Loadout.Stores(a, a.Objs.First(o => o.Id == Sar.SqnOf(a, pl).Base))[c2] = 0;
        pl.Player = true;
        string l0 = ai.Load;
        bool aiOk = FlightOps.Launch(a, ai), plOk = FlightOps.Launch(a, pl);
        bool Cap(Flight f) => f.Status == "planned" && f.Task == "CAP" && Loadout.A2aCount(f.Load) > 0;
        for (int i = 0; i < 8 && !a.Flights.Any(Cap); i++) War.Advance(a, a.Time.AddMinutes(30));   // the tracks rotate: the next CAP pair is planned soon
        var cap = a.Flights.First(Cap);                                                     // unfired missiles come back
        var cb = a.Objs.First(o => o.Id == Sar.SqnOf(a, cap).Base);
        int aam = Loadout.Stores(a, cb).Where(kv => kv.Key.StartsWith("AAM")).Sum(kv => kv.Value);
        FlightOps.Launch(a, cap); int out_ = aam - Loadout.Stores(a, cb).Where(kv => kv.Key.StartsWith("AAM")).Sum(kv => kv.Value);
        cap.Missiles -= 2; FlightOps.LandFlight(a, cap);
        int back = Loadout.Stores(a, cb).Where(kv => kv.Key.StartsWith("AAM")).Sum(kv => kv.Value) - (aam - out_);
        bool kept = !plOk && pl.Status == "planned" && pl.Result.Contains($"{c2} 0/");
        string pr = pl.Result;
        War.Advance(a, a.Time.AddMinutes(61));
        check((aiOk ? !Loadout.Need(ai.Load).ContainsKey(c1) : ai.Status == "cancelled" && ai.Result.Contains(c1)) && kept
              && out_ > 2 && back == out_ - 2 && Loadout.Stores(a, ib)[c1] > 0,
            $"weapons: AI without {c1}: {(aiOk ? $"{l0} -> {ai.Load}" : ai.Result)}; player without {c2}: \"{pr}\", flight stays planned; CAP launches with {out_} air-to-air, 2 fired, {back} back; resupply {c1} {Loadout.Stores(a, ib)[c1]}");
    }

}
