namespace DcsFront;

/// The hourly round of the campaign, weather, reconnaissance (fog of war) and what the player reads: sitrep and headlines.
static class Intel
{
    public static string Label(this Side s) => s == Side.Red ? "Red" : s == Side.Blue ? "Blue" : "neutral";   // display name (English)
    // ---------- Hourly: AI, logistics, repair, weather ----------
    internal static void Hourly(World w)
    {
        Weather(w);
        int hour = (int)Math.Round((w.Time - w.Start).TotalHours);
        if (hour >= 96) CampaignOps.Escalate(w, 2, "Four days of war"); else if (hour >= 36) CampaignOps.Escalate(w, 1, "The war drags on");
        GroundWar.Join(w, hour);
        for (int i = 0; i < w.S.Reinf.Length; i++) if (GroundWar.Due(w, w.S.Reinf[i].H, w.S.Reinf[i].S) == hour) CampaignOps.Reinforce(w, i);
        foreach (var a in w.S.AirReinf.Where(a => GroundWar.Due(w, a.H, a.S) == hour)) OrbatBuild.Arrive(w, a);
        RocketWar.Rockets(w);
        RocketWar.Launchers(w);
        GroundWar.Truce(w, hour);
        CampaignOps.Ops(w);
        foreach (var ax in w.Axes) CampaignOps.Operate(w, ax);
        Logistics.Supply(w);
        w.Wrecks.RemoveAll(k => k.T < w.Time.AddDays(-4));
        if (w.Time.Hour == 6) { Report(w); if (w.History.Count == 0 || w.Time - w.History[^1].T > TimeSpan.FromHours(12)) GroundWar.Snapshot(w); }
        foreach (var u in w.Units.ToList())
        {
            if (u.Order is "hold" or "defend" && u.Next < 0) u.Dig = Math.Min(0.4, u.Dig + 0.03);
            if (u.Order != "attack") u.Morale = Math.Min(1, u.Morale + (u.Supply > 0.3 && u.Fuel > 0.1 ? 0.03 : 0.005));
            if (u.Order == "refit" && u.Next < 0 && Logistics.Depot(w, u, 15000) is { } dp && dp.Stock > 50)
            {
                double add = Math.Min(0.03, 1 - u.Str);
                u.Str += add; dp.Stock -= add * 300; Logistics.Fl(u.Side, "- Auffrischen", add * 300);
                if (u.Str > 0.85 && u.Morale > 0.7) { u.Order = "reserve"; u.Role = "reserve"; u.Why = "refitted"; }
            }
            // pocket: as long as there is fuel, breakout to the next own depot; without ammunition and fuel morale collapses, finally capitulation
            if (u.Dp < 0 && u.Fuel > 0.08 && u.Next < 0 && u.Path.Count == 0 && !u.InDcs
                && w.Objs.Where(o => o.Kind == OK.Depot && o.Side == u.Side && o.Health > 0.2).MinBy(o => Geo.Dist(o.X, o.Z, u.X, u.Z)) is { } home
                && FrontGeo.Path(w, u.Node, home.Node, u.Side, false, attack: true) is { Count: > 0 })   // no way: try again next hour
            {
                GroundWar.Order(w, u, home.Node, "breakout", $"breaking out of the pocket at {w.Nodes[u.Node].Name} toward {home.Name}");
                w.Log(u.Side, "front", $"{u.Name} is encircled at {w.Nodes[u.Node].Name} and breaks out toward {home.Name}.", u.X, u.Z);
            }
            if (u.Dp < 0 && u.Supply < 0.1 && u.Fuel < 0.1)
            {
                u.Morale = Math.Max(0, u.Morale - 0.04);
                if (u.Morale < 0.15) { w.Units.Remove(u); w.Log(Side.None, "front", $"{u.Name} ({u.Side.Label()}) encircled without ammo or fuel – surrenders at {w.Nodes[u.Node].Name}.", u.X, u.Z); }
            }
        }
        foreach (var o in w.Objs)
        {
            // repair also from 0 %: airfields fast, depots (distributed stores) medium, plants slow. Radars: replacement in ~10 h, below 10 % = destroyed. Bridges: engineers (below).
            // runway craters: engineers patch with material from the airfield (4 t/h); without material barely any progress
            double rep = o.Kind switch { OK.Airbase => o.Stock > 20 ? 0.06 : 0.01, OK.Depot => 0.03, OK.Sam or OK.Ewr => o.Health >= 0.1 ? 0.02 : 0, OK.Bridge or OK.Tel => 0.0, _ => 0.01 };
            if (o.Health < 1)
            {
                bool was = FlightOps.Open(o, 0.35);
                o.Fix(rep);                                                   // piece by piece, runway first
                if (o.Kind == OK.Airbase && o.Stock > 20) { o.Stock -= 4; Logistics.Fl(o.Side, "- engineers", 4); }
                if (o.Kind == OK.Airbase && !was && FlightOps.Open(o, 0.35)) w.Log(o.Side, "supply", $"Runway at {o.Name} repaired – airfield open again.", o.X, o.Z);
            }
            if (o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles < Scenario.Sams[o.Sys].Missiles && w.Time.Hour % 6 == 0) o.Missiles = Scenario.Sams[o.Sys].Missiles;
            if (o.Kind == OK.Airbase && o.Arms != null && o.Stock > 40 && o.P("Ammo dump") > 0.3)   // weapons from the airfield's own material: ~3 % of the establishment per hour, 0.2 t per piece
                foreach (var (c, full) in Loadout.Full(w, o))
                    if (o.Arms.GetValueOrDefault(c) < full)
                    {
                        int add = Math.Max(1, full * 3 / 100);
                        o.Arms[c] = Math.Min(full, o.Arms.GetValueOrDefault(c) + add); o.Stock -= add * 0.2; Logistics.Fl(o.Side, "- weapons", add * 0.2);
                    }
            if (o.Kind == OK.Bridge) o.Flow *= 0.96;                       // rolling daily flow
        }
        // Engineers: the side that owns the terrain rebuilds the bridge – 10 t of material per hour from a depot within 60 km.
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Bridge && o.Health < 1 && !o.InDcs))
        {
            var s = Sar.OwnerAt(w, o.X, o.Z);
            var d = w.Objs.Where(d => d.Kind == OK.Depot && d.Side == s && d.Health > 0.2 && d.Stock > 30 && Geo.Dist(d.X, d.Z, o.X, o.Z) < 60000).MinBy(d => Geo.Dist(d.X, d.Z, o.X, o.Z));
            if (d == null) continue;
            double before = o.Health;
            o.Health = Math.Min(1, o.Health + 0.03); d.Stock -= 10; Logistics.Fl(d.Side, "- engineers", 10);
            if (before < 0.3 && o.Health >= 0.3) w.Log(s, "supply", $"{o.Name} temporarily restored by engineers (material from {d.Name}).", o.X, o.Z);
        }
        // IADS: a SAM whose position the enemy knows exactly relocates (1 h silent). Its detection then points at nothing.
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Sam && o.Health > 0.3 && !o.InDcs).ToList())
            if (w.Intel(o.Side.Enemy()).TryGetValue($"O{o.Id}", out var k) && Geo.Dist(k.X, k.Z, o.X, o.Z) < 500 && w.Chance(0.15))
            {
                var (nx, nz) = Scenario.Near(w, o.X, o.Z, 6000);
                if (Sar.OwnerAt(w, nx, nz) != o.Side) continue;
                o.X = nx; o.Z = nz; o.QuietUntil = w.Time.AddHours(1);
                w.Log(o.Side, "air defense", $"{o.Name} relocates – the enemy had located it.", o.X, o.Z);
            }
        foreach (var q in w.Sqns)
        {
            int due = q.Repair.RemoveAll(t => t <= w.Time);
            q.Ac += due;
            // replacement from the homeland: 1 aircraft + pilot per day up to the establishment
            int have = q.Ac + q.Repair.Count + w.Flights.Where(f => f.Sqn == q.Id && AirCombat.Up(f)).Sum(f => f.Alive);
            if (w.Time.Hour == 6 && have < q.Size)
            {
                q.Ac++;
                q.Pilots.Add(new Pilot { Name = Scenario.PilotName(w, q.Side, q.Country), Skill = Math.Clamp(1 + (q.Side != w.Player ? w.SkillAdj : 0), 0, 3) });
                w.Log(q.Side, "air", $"{q.Name}: replacement aircraft arrived ({have + 1}/{q.Size}).");
            }
        }
        foreach (var p in w.Sqns.SelectMany(q => q.Pilots)) p.Fatigue = Math.Max(0, p.Fatigue - 0.08);
        var cut = w.Time.AddHours(-12);                                     // mobile contacts expire after 12 h, positions (SAM) after 48 h
        foreach (var d in new[] { w.IntelRed, w.IntelBlue })
            foreach (var k in d.Where(kv => kv.Value.T < (kv.Key[0] == 'O' ? cut.AddHours(-36) : cut)).Select(kv => kv.Key).ToList()) d.Remove(k);
        w.Flights.RemoveAll(f => f.Done && f.Land < w.Time.AddHours(-30));
        w.Pkgs.RemoveAll(p => !w.Flights.Any(f => f.Pkg == p.Id));
        GroundWar.Victory(w);
    }

    static void Weather(World w)
    {
        // fronts run west to east across the combat area: ahead of them lift + south-west wind, at the front rain and a low base, behind it clearing with north-west.
        var x = w.Wx;
        double mid = w.Nodes.Average(n => n.Z);
        bool ahead = x.FrontZ < mid - 60000;
        x.FrontZ += x.FrontKmh * 1000;
        if (ahead && x.FrontZ >= mid - 60000) w.Log(Side.None, "weather", $"Weather front reaches the battle area: {(x.FrontStr > 0.75 ? "strong – " : "")}rain, low clouds and wind for about {120 / x.FrontKmh:0} hours.");
        if (x.FrontKmh == 0 || x.FrontZ > mid + 400000)
        {
            x.FrontZ = mid - 500000 - w.Rnd() * 700000; x.FrontKmh = 25 + w.Rnd() * 20; x.FrontStr = 0.5 + w.Rnd() * 0.5;
        }
        double dz = mid - x.FrontZ, k = x.FrontStr * Math.Exp(-Math.Pow(dz / 80000, 2)), shield = x.FrontStr * Math.Exp(-Math.Pow((dz - 60000) / 160000, 2));
        x.FrontKm = dz / 1000;
        x.Cloud = Math.Clamp(0.15 + 0.85 * shield + (w.Rnd() - 0.5) * 0.1, 0, 1);
        x.Rain = k > 0.55 || dz < 0 && k > 0.3 && w.Rnd() < 0.4;          // behind the front still showers
        x.Base = Math.Clamp(3200 - 2700 * k + (w.Rnd() - 0.5) * 300, 400, 3500);
        x.Wind = 3 + 11 * k + w.Rnd() * 2;
        x.WindDir = (dz > 0 ? 220 : 300) + (w.Rnd() - 0.5) * 30;
        x.Qnh = 766 - 16 * k - (dz > 0 ? 4 * shield : 0);
        x.Temp = w.S.Temp + 6 * Math.Sin((w.Time.Hour - 9) / 24.0 * 2 * Math.PI) - x.Cloud * 3 - (dz < 0 ? 3 * x.FrontStr : 0);
        x.Vis = x.Rain ? (k > 0.8 ? 4000 : 8000) : x.Cloud > 0.9 ? 15000 : 40000;
        // Snow on the high passes (approx. 2400 m): precipitation below 13 °C in the valley. Clearing takes 12 h after the last snowfall.
        bool was = x.Snow;
        if (x.Rain && x.Temp < 13) x.SnowUntil = w.Time.AddHours(12);
        x.Snow = w.Time < x.SnowUntil;
        if (x.Snow != was && w.S.SnowText != "") w.Log(Side.None, "weather", x.Snow ? $"Snowfall in the high mountains: {w.S.SnowText} closed." : $"Passes cleared: {w.S.SnowText} open again.");
    }

    /// Display name of an object in reports and log lines.
    public static string ObjName(World w, int id) => w.Objs.FirstOrDefault(o => o.Id == id)?.Name ?? "?";

    // ---------- Situation report ----------

    /// Morning situation report (06:00) for the player side: front, losses, logistics, suspected intention of the enemy – with uncertainty.
    public static void Report(World w)
    {
        var me = w.Player; var foe = me.Enemy();
        var ev = w.Events.Where(e => e.T > w.Time.AddHours(-24)).ToList();
        var r = new List<string> { $"SITREP {w.Time:dd.MM.yyyy HH:mm} – {me.Label()}", "", "FRONT (24 h)" };
        var cap = ev.Where(e => e.Kind == "front" && e.Text.Contains(" captured by ")).ToList();
        r.Add(cap.Count == 0 ? "No ground changed hands." : $"{cap.Count(e => e.Side == me)} towns taken, {cap.Count(e => e.Side == foe)} lost.");
        r.AddRange(cap.TakeLast(4).Select(e => $"  {e.T:HH:mm} {e.Text}"));
        foreach (var ax in w.Axes)
            r.Add(FrontGeo.Front(w, ax) is var (rf, bf) ? $"  {ax.Name}: {w.Nodes[me == Side.Red ? rf : bf].Name} vs. {w.Nodes[me == Side.Red ? bf : rf].Name}" : $"  {ax.Name}: broken through");
        int Lost(Side s) => ev.Count(e => e.Kind == "loss" && e.Side == s && e.Text.Contains("loses an aircraft"));
        int Wiped(Side s) => ev.Count(e => e.Text.Contains($"({s.Label()}) wiped out") || e.Text.Contains($"({s.Label()}) encircled without"));
        r.AddRange(["", "LOSSES (24 h)", $"Aircraft: own {Lost(me)}, enemy {Lost(foe)} (reported)", $"Battalions wiped out/surrendered: own {Wiped(me)}, enemy {Wiped(foe)}"]);
        int missing = w.Downed.Count(d => d.Side == me);
        if (missing > 0) r.Add($"{missing} pilot(s) missing – CSAR under way.");
        r.AddRange(["", "LOGISTICS"]);
        var low = w.Objs.Where(o => o.Side == me && o.Kind == OK.Depot && o.Cap > 0 && Math.Min(o.Stock, o.Fuel) < o.Cap * 0.25).Select(o => $"{o.Name} ({o.Stock:0} t ammo, {o.Fuel:0} t fuel)").ToList();
        r.Add(low.Count == 0 ? "Depots adequately stocked." : "Low: " + string.Join(", ", low));
        int cut = w.Units.Count(u => u.Side == me && u.Line == 0);
        if (cut > 0) r.Add($"{cut} battalion(s) without a supply line.");
        r.AddRange(w.S.Gates.Where(g => g.S == me && Scenario.Find(w, g.At) is { } n && n.Owner != me).Select(g => $"Supply feed via {g.At} cut."));
        r.AddRange(ev.Where(e => e.Kind == "supply" && e.Text.Contains("destroyed")).TakeLast(3).Select(e => $"  {e.T:HH:mm} {e.Text}"));
        r.AddRange(["", "ENEMY (intel)"]);
        var know = w.Intel(me);
        var ops = w.Axes.Where(a => a.Op != "" && a.OpSide == foe && (a.Warned || a.Op != "staging")).ToList();
        foreach (var a in ops) r.Add(a.Op == "staging" ? $"Staging detected on axis {a.Name} – attack likely in 12–24 h." : $"Enemy conducting operations on axis {a.Name} ({a.Op}).");
        if (ops.Count == 0)
        {
            var seen = w.Units.Where(u => u.Side == foe && know.ContainsKey($"U{u.Id}")).Select(u => (u, k: know[$"U{u.Id}"])).ToList();
            var best = w.Axes.Select(a => (a, l: seen.Where(s => FrontGeo.Front(w, a) is var (rf, bf) && Geo.Dist(s.k.X, s.k.Z, w.Nodes[foe == Side.Red ? rf : bf].X, w.Nodes[foe == Side.Red ? rf : bf].Z) < 40000).ToList()))
                .OrderByDescending(t => t.l.Count).FirstOrDefault();
            if (best.l is not { Count: > 0 }) r.Add("Enemy situation unclear – recon needed.");
            else
            {
                double age = best.l.Average(s => (w.Time - s.k.T).TotalHours);
                string sure = age < 3 ? "confirmed" : age < 12 ? "probable" : "assumed, reports outdated";
                r.Add($"Enemy main effort probably on axis {best.a.Name}: {best.l.Count} battalion(s) detected ({sure}, avg. {age:0} h old).");
            }
        }
        w.Report = r;
        w.Log(me, "situation", $"Sitrep {w.Time:dd.MM. HH:mm} available.");
        Paper(w, ev);
    }

    public static void News(World w, string head, string sub)
    {
        w.News.Add($"{w.Time:yyyy-MM-ddTHH:mm}|{head}|{sub}");
        if (w.News.Count > 60) w.News.RemoveRange(0, w.News.Count - 60);
    }
    /// Newspaper between the missions: the three biggest events of the last 24 h as headlines
    static void Paper(World w, List<Ev> ev)
    {
        var me = w.Player; var foe = me.Enemy();
        var c = new List<(double S, string H, string Sub)>();
        if (w.Over != "") c.Add((100, "The war is over", w.Over));
        foreach (var e in ev.Where(e => e.Kind == "front" && e.Text.Contains(" captured by ")))
        {
            var town = e.Text[..e.Text.IndexOf(" captured by ")];
            c.Add((w.Nodes.Any(n => n.Name == town && n.Key == n.Id) ? 9 : 5, e.Side == me ? $"{me.Label()} forces take {town}" : $"{town} falls to {foe.Label()}", e.Text));
        }
        foreach (var a in w.Axes.Where(a => a.Op == "attack" && a.OpSince > w.Time.AddHours(-24)))
            c.Add((8, $"{a.OpSide.Label()} offensive on the {a.Name} axis", a.OpSide == me ? "Our troops are on the move – the air force supports the attack." : "Enemy armour advances – close air support requested."));
        foreach (var e in ev.Where(e => e.Kind == "front" && (e.Text.Contains(" wiped out") || e.Text.Contains(" surrenders at "))))
            c.Add((6, e.Text.Contains(" surrenders at ") ? "Encircled battalion surrenders" : $"{e.Text[..Math.Max(0, e.Text.IndexOf(" ("))]} wiped out", e.Text));
        int Lost(Side s) => ev.Count(e => e.Kind == "loss" && e.Side == s && e.Text.Contains("loses an aircraft"));
        int lm = Lost(me), lf = Lost(foe);
        if (lm + lf >= 3) c.Add((lm + lf, lf > lm ? $"{foe.Label()} loses {lf} aircraft in heavy air fighting" : lm > lf ? $"Black day for {me.Label()} airmen: {lm} aircraft lost" : $"Air war in the balance: {lm} aircraft lost on each side",
            $"Reported losses in the last 24 hours: {me.Label()} {lm}, {foe.Label()} {lf}."));
        foreach (var e in ev.Where(e => e.Text.StartsWith("CSAR")).TakeLast(2)) c.Add((5, "Downed airman rescued", e.Text));
        foreach (var e in ev.Where(e => e.Kind == "air" && e.Text.Contains(" is now an ace")).TakeLast(2))
            c.Add((e.Side == me ? 6 : 4, e.Side == me ? $"New ace: {e.Text[..e.Text.IndexOf(" (")]}" : $"Enemy ace {e.Text[..e.Text.IndexOf(" (")]} feared by our pilots", e.Text));
        foreach (var e in ev.Where(e => e.Kind == "player" && System.Text.RegularExpressions.Regex.IsMatch(e.Text, @": .*(Medal|Cross|Heart|Star)\.$")).TakeLast(2))
            c.Add((4, $"{e.Text[..e.Text.IndexOf(": ")]} decorated", e.Text));
        foreach (var e in ev.Where(e => e.Kind == "sea" && (e.Text.Contains(" sunk") || e.Text.Contains(" blockades "))).TakeLast(2))
            c.Add((7, e.Text.Contains(" blockades ") ? $"Naval blockade off {e.Text[(e.Text.IndexOf(" blockades ") + 11)..].TrimEnd('.')}" : e.Text.Contains(" bound for ") ? "Freighter sunk at sea" : $"Warships sunk – {e.Text[..e.Text.IndexOf(':')]}", e.Text));
        foreach (var e in ev.Where(e => e.Kind == "supply" && e.Text.Contains("destroyed")).TakeLast(2)) c.Add((3, "Supply lines under attack", e.Text));
        if (w.Downed.Count(d => d.Side == me) is var mia and > 0) c.Add((3, $"{mia} airm{(mia == 1 ? "a" : "e")}n missing behind enemy lines", "Rescue helicopters stand by – the search goes on."));
        if (w.Wx.Snow) c.Add((2, "Snow closes the mountain passes", "Convoys detour, the front holds still."));
        if (c.Count == 0) c.Add((0, "Quiet day along the front", "No ground changed hands in the last 24 hours."));
        foreach (var (_, h, sub) in c.OrderByDescending(x => x.S).DistinctBy(x => x.H).Take(3).Reverse()) News(w, h, sub);
    }

    // ---------- Reconnaissance (fog of war) ----------

    internal static void Recon(World w)
    {
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            var know = w.Intel(s);
            var eyes = w.Units.Where(u => u.Side == s).Select(u => (u.X, u.Z, R: 12000.0, Src: "Ground contact")).ToList();
            eyes.AddRange(w.Flights.Where(f => f.Side == s && AirCombat.Up(f) && f.Alt < 9000 && f.Task is "CAS" or "BAI" or "Recon" or "Interdiction" or "Strike")
                .Select(f => (f.X, f.Z, R: f.Task == "Recon" ? 25000.0 : 12000.0, Src: $"Flight {f.Callsign}")));
            foreach (var u in w.Units.Where(u => u.Side != s))
                foreach (var e in eyes)
                    if (Geo.Dist(u.X, u.Z, e.X, e.Z) < e.R)
                    {
                        double err = e.Src == "Ground contact" ? ((u.Id * 7919 + w.Time.Hour * 104729) % 1000 / 1000.0 - 0.5) * 0.4 : 0;   // ground contact estimates ±20 %, aircraft count
                        know[$"U{u.Id}"] = new Sight { X = u.X, Z = u.Z, T = w.Time, Src = e.Src, Str = Math.Clamp(u.Str * (1 + err), 0.05, 1) };
                        break;
                    }
            foreach (var o in w.Objs.Where(o => o.Decoy && !o.Exposed && o.Side != s && o.Health > 0.3))   // recon at low level uncovers decoys
                if (w.Flights.Any(f => f.Side == s && f.Task == "Recon" && AirCombat.Up(f) && Geo.Dist(f.X, f.Z, o.X, o.Z) < 25000))
                {
                    o.Exposed = true; know.Remove($"O{o.Id}");
                    w.Log(s, "air", $"Recon: {o.Name} is a decoy – removed from the target list.", o.X, o.Z);
                }
            foreach (var c in w.Convoys.Where(c => c.Side != s))
                if (c.Ship) { if (Radar(w, s, c.X, c.Z, 30) is { } src) know[$"C{c.Id}"] = new Sight { X = c.X, Z = c.Z, T = w.Time, Src = src, Str = c.Trucks }; }   // sea targets: coastal radar/AWACS
                else foreach (var e in eyes)
                    if (Geo.Dist(c.X, c.Z, e.X, e.Z) < e.R * 1.5) { know[$"C{c.Id}"] = new Sight { X = c.X, Z = c.Z, T = w.Time, Src = e.Src, Str = c.Trucks }; break; }
            foreach (var o in w.Objs.Where(o => o.Side != s && o.Kind is not (OK.Sam or OK.Tel)))   // fixed installations are known from maps
                if (!know.ContainsKey($"O{o.Id}")) know[$"O{o.Id}"] = new Sight { X = o.X, Z = o.Z, T = w.Time, Src = "Pre-war intel", Str = 1 };
            foreach (var o in w.Objs.Where(o => o.Side != s && o.Kind == OK.Tel && o.Health > 0))   // missile launchers: only whoever is close enough sees them
                foreach (var e in eyes)
                    if (Geo.Dist(o.X, o.Z, e.X, e.Z) < e.R * 0.5) { know[$"O{o.Id}"] = new Sight { X = o.X, Z = o.Z, T = w.Time, Src = e.Src, Str = o.Health }; break; }
            foreach (var f in w.Flights.Where(f => f.Side != s && AirCombat.Up(f)))
                if (Radar(w, s, f.X, f.Z, f.Alt) is { } src) know[$"F{f.Id}"] = new Sight { X = f.X, Z = f.Z, T = w.Time, Src = src, Str = f.Alive };
        }
    }
    /// Does a side see a point in the air? (early warning radar with radar horizon, AWACS, own fighters)
    public static string? Radar(World w, Side s, double x, double z, double alt)
    {
        foreach (var o in w.Objs.Where(o => o.Side == s && o.Kind == OK.Ewr && o.Health > 0.3))
        {
            double d = Geo.Dist(o.X, o.Z, x, z), horizon = 4120 * (Math.Sqrt(30) + Math.Sqrt(Math.Max(0, alt - w.Th.Height(x, z))));
            if (d < Math.Min(o.Range, horizon)) return o.Name;
        }
        foreach (var f in w.Flights.Where(f => f.Side == s && f.Task == "AWACS" && f.Status == "on task"))
            if (Geo.Dist(f.X, f.Z, x, z) < 320000) return $"AWACS {f.Callsign}";
        foreach (var f in w.Flights.Where(f => f.Side == s && f.Missiles > 0 && AirCombat.Up(f)))
            if (Geo.Dist(f.X, f.Z, x, z) < 80000) return $"Radar {f.Callsign}";
        foreach (var c in w.Convoys.Where(c => c.Navy && c.Side == s))       // Schiffsradar, Mast 25 m
            if (Geo.Dist(c.X, c.Z, x, z) < Math.Min(150000, 4120 * (5 + Math.Sqrt(Math.Max(0, alt))))) return c.Name;
        return null;
    }
}
