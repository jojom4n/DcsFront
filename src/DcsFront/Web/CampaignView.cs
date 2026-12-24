using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DcsFront;

/// The read model of the surface: engine state in, JSON shapes out. The only file that
/// reads the campaign's internals for the browser (R3); the API layer only calls View/Static.
static class CampaignView
{
    // ---------- Data for the surface ----------

    internal static object Static(World? W)
    {
        var setups = Scenario.All.Select(x => new { x.Id, x.Map, MapName = Theater.Def(x.Map).Name, x.Name, x.Text, x.BlueText, x.RedText, Installed = Theater.Installed(x.Map),
            // a declaration that cannot be built from is listed but not startable; the reason is what the modder needs
            Errors = Decl.Of(x.Id) is { } dd ? Decl.Errors(dd) : null,
            Play = x.Sqns.Select(q => q.Type).Where(Airframe.Flyable).Distinct(), Cv = x.Cv.Lat != 0,
            // the air force the start dialog lists and edits; the airfields it offers are the map's, no map load needed
            Air = x.Air.Select(q => new { Side = q.S.ToString(), q.Type, q.Name, q.Base, q.N, q.Roles, q.Carrier }),
            Fields = (Decl.Of(x.Id) is { } da ? da.RedAir.Concat(da.BlueAir).Concat(da.NeutralAir).Concat(x.Air.Select(q => q.Base)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n)
                                             : Theater.Airfields(x.Map).OrderBy(n => n)).ToArray() });
        if (W == null) return new   // no campaign: catalogue for the menu only, no war data
        {
            Map = new { Lon0 = 0.0, FE = 0.0, FN = 0.0 }, MapName = "", Scen = "", Setup = "",
            Setups = setups,
            Types = Scenario.All.SelectMany(x => x.Sqns.Select(q => q.Type)).Concat(Scenario.All.SelectMany(x => x.Air.Select(q => q.Type))).Distinct().Select(t => new { Type = t, Fly = Airframe.Flyable(t), Decks = Scenario.Decks(t) }),
            Supercarrier = Theater.Supercarrier,
            Nodes = Array.Empty<object>(), Edges = Array.Empty<object>(), Axes = Array.Empty<object>(), Bases = Array.Empty<object>(),
            Terrain = new { X0 = 0.0, Z0 = 0.0, X1 = 0.0, Z1 = 0.0 },
            Tiles = new { dem = new { MinZoom = 0, MaxZoom = 0 }, img = (object?)null }, MapId = "", Tile = Tiles.Size,
            Web.Speeds, Targeting.Phases,
            Loads = new Dictionary<string, List<object>>(),
            Stations = new Dictionary<string, Dictionary<int, string>>(),
            Wpn = new Dictionary<string, object[]>(),
            Tanks = new Dictionary<string, object>(),
            Cmds = MissionDtc.CmdsProgs,
            Parts = new Dictionary<string, List<string>>(),
            Variants = new Dictionary<string, List<string>>(),
        };
        return new
        {
            Map = new { W.Th.Map.Lon0, W.Th.Map.FE, W.Th.Map.FN },   // TM parameters of the map (web/geo.js) – theatre-agnostic (auto maps too)
            MapName = W.Th.Map.Name, W.Scen, Setup = W.S.Name,
            Setups = setups,
            Types = Airframe.Perfs.Where(kv => W.Th.Payloads.GetValueOrDefault(kv.Key)?.Count > 0 || kv.Value.Roles is "AWACS" or "Tanker" or "Transport" || Airframe.Cabin(kv.Key))   // selectable: has loadouts in DCS (or no weapons)
                .Select(kv => new { Type = kv.Key, Fly = Airframe.Flyable(kv.Key), Decks = Scenario.Decks(kv.Key) }),
            Supercarrier = Theater.Supercarrier,
            Nodes = W.Nodes.Select(n => new { n.Id, n.Name, n.X, n.Z, n.Size, n.Key }),
            Edges = W.Edges.Select(e => new { e.A, e.B, e.Pass, e.Bridge, e.Rail, e.Snow }),
            Axes = W.Axes.Select(a => new { a.Name, a.Keys }),
            Bases = W.Th.Bases.Select(b => new { b.Id, b.Name, b.X, b.Z, b.RwyHdg, b.Rwy }),
            Terrain = new { X0 = W.Th.HX0 - W.Th.HH * W.Th.HCell, Z0 = W.Th.HZ0, X1 = W.Th.HX0, Z1 = W.Th.HZ0 + W.Th.HW * W.Th.HCell },   // height grid: the frame every basemap shares
            Tiles = TileMeta(W), MapId = W.Th.Map.Id, Tile = Tiles.Size,
            Web.Speeds, Targeting.Phases,
            Loads = Playable(W).ToDictionary(t => t, t => W.Th.Payloads.GetValueOrDefault(t, []).Select(p => new { p.Name, Pyl = p.Pylons.ToDictionary(y => y.Num, y => y.Clsid) })),
            Stations = Playable(W).ToDictionary(t => t, W.Th.Stations),
            Wpn = Playable(W).SelectMany(t => W.Th.Stations(t).Values.SelectMany(v => v)).Concat(Playable(W).SelectMany(t => W.Th.Payloads.GetValueOrDefault(t, [])).SelectMany(p => p.Pylons.Select(y => y.Clsid)))
                .Distinct().ToDictionary(id => id, id => new object[] { Theater.Wpn(id).Name, Theater.Wpn(id).N }),
            Tanks = Playable(W).ToDictionary(t => t, t => { var k = MissionEnv.Tanks.GetValueOrDefault(t, (5000, 60, 60)); return new { k.Fuel, k.Chaff, k.Flare }; }),
            Cmds = MissionDtc.CmdsProgs,
            Parts = Scenario.Parts.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value.Select(p => p.Name)),
            Variants = Playable(W).ToDictionary(t => t, t => Airframe.Variants(W.Th, t)),
        };
    }
    static object TileMeta(World W)
    {
        var (img, dem) = Tiles.Meta(W.Th);
        return new { dem = new { dem.MinZoom, dem.MaxZoom }, img = img is { } i ? new { i.MinZoom, i.MaxZoom, Bnd = PicBnd(W) } : null };
    }
    /// The picture's frame in lon/lat as its four corners counter-clockwise (SW, SE, NE, NW). The DCS picture
    /// is axis-aligned in map metres, so in lon/lat it is a skewed quadrilateral, not a box: client overlays
    /// (country names) clip to this exact shape and never sit over sea outside the painted edges.
    static object PicBnd(World W)
    {
        var (x0, z0, x1, z1) = W.Th.PicBox!.Value;
        var (la0, lo0) = Geo.ToLL(x0, z0); var (la1, lo1) = Geo.ToLL(x0, z1);
        var (la2, lo2) = Geo.ToLL(x1, z1); var (la3, lo3) = Geo.ToLL(x1, z0);
        return new[] { new[] { lo0, la0 }, new[] { lo1, la1 }, new[] { lo2, la2 }, new[] { lo3, la3 } };
    }
    static IEnumerable<string> Playable(World W) => W.Sqns.Select(q => q.Type).Where(Airframe.Flyable).SelectMany(t => Airframe.Variants(W.Th, t)).Distinct();   // every type with a cockpit in this campaign (New/Load reloads the page)
    static bool DcsLog(World w) => File.Exists(w.LogFile != "" ? w.LogFile : Path.Combine(Program.SavedGames, "Logs", "dcs.log"));
    static bool DcsHook() => Bridge.Profiles().Any(p => File.Exists(Path.Combine(p, "Scripts", "Hooks", "DcsFrontHook.lua")));

    /// Picture of the player's side: own forces complete, enemy only as far as recon shows.

    internal static object View(World? W, string? you, double rate, double acc, int lan)
    {
        if (W == null) return new { Nowar = true, You = you ?? "", Save = Web.NewestSave() };   // "Save": the newest save on disk that "Continue" picks up (file name, name without extension)
        var w = W; var me = w.Player; var know = w.Intel(me);
        bool Mine(Side s) => s == me || !w.Fog;
        Sight? K(string k) => know.GetValueOrDefault(k);
        var offers = w.Over == "" ? MissionBoard.Offers(w) : [];
        var props = w.Over == "" ? MissionBoard.Proposals(w, offers) : [];          // the package the staff would send: what the frag order lists
        return new
        {
            w.Time, w.Start, w.Speed, Rate = w.MissionLive ? 1 : rate, Acc = Math.Round(acc, 1), Player = me, w.Fog, w.Wx, w.Mission, w.MissionLive, w.MissionFile, w.MissionStart, w.Debrief, w.Sorties, w.MapEvents, w.Name, w.Save, w.Over, w.Esc, w.Truce, w.Mp, w.Perf, w.History, w.LastSeen, w.MissionKneeboard, You = you ?? "",
            Dcs = new { Log = DcsLog(w), Hook = DcsHook() },
            w.DeadlineDays, Goals = w.Goals.Select(g => new { g.Kind, g.Target, Side = g.For.ToString(), g.Hours, Done = GroundWar.Met(w, g) }),
            Online = Web.Online.Where(kv => kv.Value > DateTime.UtcNow.AddSeconds(-10)).Select(kv => kv.Key), Invite = you == null && lan > 0 ? new { Port = lan, Code = Web.Code, Ips = Web.Ips } : null, Cmd = w.CmdOf(me),
            Owners = w.Nodes.Select(n => (int)n.Owner),
            Fronts = w.Axes.Select(a => FrontGeo.Front(w, a) is var (r, b) ? new[] { r, b } : null),
            Line = FrontGeo.Line(w).Select(p => new { p.Side, p.X, p.Z }),
            Units = w.Units.Select(u =>
            {
                var s = Mine(u.Side) ? null : K($"U{u.Id}");
                if (!Mine(u.Side) && s == null) return null;
                return new
                {
                    u.Id, u.Name, u.Side, u.Kind, u.Template, Veh = u.Veh,
                    X = s?.X ?? u.X, Z = s?.Z ?? u.Z, Str = s?.Str ?? u.Str,
                    Supply = s == null ? u.Supply : -1, Fuel = s == null ? u.Fuel : -1, Line = s == null ? u.Line : -1, Morale = s == null ? u.Morale : -1, Dig = s == null ? u.Dig : -1,
                    Order = s == null ? u.Order : "", Why = s == null ? u.Why : $"{s.Src}", Seen = s?.T, Axis = s == null ? u.Axis : -1, Dp = s == null ? u.Dp : -1,
                    Path = s == null ? (u.Next >= 0 ? new[] { u.Next } : []).Concat(u.Path) : [],
                };
            }).Where(x => x != null),
            Objs = w.Objs.Select(o =>
            {
                var s = Mine(o.Side) ? null : K($"O{o.Id}");
                if (!Mine(o.Side) && s == null) return null;
                return new
                {
                    o.Id, o.Name, o.Kind, o.Side, X = s?.X ?? o.X, Z = s?.Z ?? o.Z, o.Sys, o.BaseId, o.Value,
                    Health = s?.Str ?? o.Health, Stock = s == null ? o.Stock : -1, Fuel = s == null ? o.Fuel : -1, Flow = s == null ? o.Flow : -1, o.Cap, Range = o.Range, o.MinRange, o.MaxAlt, o.MinAlt, o.IsIR,
                    Missiles = s == null ? o.Missiles : -1, Seen = s?.T, Src = s?.Src ?? "", Claim = s?.Claim ?? false, Parts = s == null ? o.Parts : s.Parts,
                    Arms = s == null && o.Kind == OK.Airbase ? Loadout.Stores(w, o) : null, ArmsFull = s == null && o.Kind == OK.Airbase ? Loadout.Full(w, o) : null, Quiet = s == null && o.QuietUntil > w.Time, Decoy = s == null && o.Decoy,
                };
            }).Where(x => x != null),
            Sqns = w.Sqns.Select(q => Mine(q.Side)
                ? new { q.Id, q.Name, q.Type, q.Side, q.Country, q.Base, Ac = q.Ac, q.Size, q.Lost, Repair = q.Repair.Count, q.Roles, q.Player, Pilots = q.Pilots }
                : new { q.Id, q.Name, q.Type, q.Side, q.Country, q.Base, Ac = -1, q.Size, Lost = -1, Repair = -1, q.Roles, Player = false, Pilots = new List<Pilot>() }),
            Flights = w.Flights.Where(f => f.Status != "cancelled").Select(f =>
            {
                var s = Mine(f.Side) ? null : K($"F{f.Id}");
                if (!Mine(f.Side) && (s == null || s.T < w.Time.AddMinutes(-3) || !AirCombat.Up(f))) return null;
                return s == null
                    ? new { f.Id, f.Pkg, f.Side, f.Type, f.Callsign, f.Task, f.N, f.Alive, f.Status, f.Load, f.Pyl, f.Crew, f.Start, f.Why, f.Result, f.Takeoff, f.Land, f.Tot, f.X, f.Z, f.Alt, f.Freq, f.Tacan, f.Missiles, f.Arm, f.Player, f.InDcs, f.Sqn, f.Target, f.TargetKind, f.Part, f.Owner, Route = (object)f.Route.Select(p => new { p.Name, p.Kind, p.X, p.Z, p.Alt, p.Spd, p.T, Gnd = w.Th.Height(p.X, p.Z) }).ToList(), Src = "" }
                    : new { f.Id, Pkg = -1, f.Side, Type = "?", Callsign = "Contact", Task = "?", N = (int)s.Str, Alive = (int)s.Str, Status = "", Load = "", Pyl = (Dictionary<int, string>?)null, Crew = "", Start = "", Why = "", Result = "", Takeoff = s.T, Land = s.T, Tot = s.T, s.X, s.Z, f.Alt, Freq = 0.0, Tacan = 0, Missiles = -1, Arm = -1, Player = false, InDcs = false, Sqn = -1, Target = -1, TargetKind = "", Part = -1, Owner = "", Route = (object)new List<Wp>(), s.Src };
            }).Where(x => x != null),
            Pkgs = w.Pkgs.Where(p => p.Side == me).Select(p => new { p.Id, p.Code, p.Target, p.Side, p.Name, p.Task, p.TargetKind, p.Why, p.Tot, p.Flights, p.Risk, p.Arisk, Stars = ThreatModel.Stars(w, p) }),
            Convoys = w.Convoys.Select(c =>
            {
                var s = Mine(c.Side) ? null : K($"C{c.Id}");
                if (!Mine(c.Side) && s == null) return null;
                return new { c.Id, c.Side, c.Rail, c.Ship, c.Navy, Range = FrontGeo.NavyRange(c), Types = c.Types.Take(s == null ? c.Trucks : (int)s.Str), Missiles = s == null && c.Navy ? c.Missiles : -1, FrontGeo.Kind(c).What, Troops = c.Reinf >= 0 && s == null ? w.S.Reinf[c.Reinf].Name : "", X = s?.X ?? c.X, Z = s?.Z ?? c.Z, Trucks = s == null ? c.Trucks : (int)s.Str,
                    Tons = s == null ? c.Tons : -1, Fuel = s == null ? c.Fuel : -1, To = s == null ? Intel.ObjName(w, c.To) : "?", Path = s == null ? c.Path.Skip(c.Leg) : [] };
            }).Where(x => x != null),
            Ops = w.Axes.Select(a => new { a.Id, a.Name, Op = a.Op != "" && (a.OpSide == me || !w.Fog || a.Warned || a.Op != "staging") ? a.Op : "", a.OpSide, a.OpSince }),
            Gates = w.S.Gates.Where(g => Mine(g.S)).Select(g => new { g.At, Open = Scenario.Find(w, g.At)?.Owner == g.S, Tons = g.Mun + g.Pol }),
            Events = w.Events.Where(e => e.Side == me || e.Side == Side.None || !w.Fog).TakeLast(400),
            Threats = ThreatModel.Threats(w, me, 3000).Select(t => t.Name),
            w.Report, Downed = w.Downed.Count(d => d.Side == me), w.Logbook, w.Me,
            w.Kits, Profiles = Profiles.All.ToDictionary(p => p.Key, p => p.Value.Keys.Order().ToList()),
            Offers = offers.Select(o => new { o.Task, o.Kind, o.Id, o.Sqn, o.Type, o.Name, o.Why, o.Nm, o.Tot, o.X, o.Z, o.Risk, Stars = ThreatModel.StarsOffer(w, o) }).ToList(),
            Proposals = props.Select(p => new { p.Task, p.Kind, p.Id, p.Code, p.Name, p.Why, p.Tot, p.Nm, p.Risk, p.Arisk, p.X, p.Z, p.Off, p.Ac, Stars = ThreatModel.StarsOffer(w, offers[p.Off]),
                El = p.El.Select(e => new { e.Task, e.Sqn, e.Type, e.Name, e.Base, e.N, e.Tot, e.Why, e.Core }).ToList() }).ToList(),
            Plans = w.Flights.Where(f => f.Player && !f.Done && f.Side == me).ToDictionary(pf => pf.Id.ToString(), pf =>
                new { Comm = new[] { MissionComms.Comm(w, pf, 1), MissionComms.Comm(w, pf, 2) }, Cmds = MissionDtc.Cmds(w), Alt = new[] { MissionDtc.AltWarn(w).Baro, MissionDtc.AltWarn(w).Rdr }, Tacan = MissionComms.TacanOf(w, pf), Dtc = MissionDtc.DtcName(), Home = MissionAir.Home(w, pf).Name }),
        };
    }

    // ---------- Reads for the API ----------

    /// Where the player believes a target is: the spotted position on the player's picture,
    /// the true one for own or unfoed objects. Null when not on the map or not spotted.
    internal static P? TargetPos(World w, string kind, int id) => kind switch
    {
        "obj" => w.Objs.FirstOrDefault(o => o.Id == id) is { } o ? ThreatModel.Seen(w, w.Player, o) : null,
        "unit" => w.Intel(w.Player).TryGetValue($"U{id}", out var s) ? new P(s.X, s.Z) : null,
        _ => null,
    };
}
