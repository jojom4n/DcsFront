using System.Text.Json;
using System.Text.Json.Serialization;

namespace DcsFront;

public enum Side { None = 0, Red = 1, Blue = 2 }

public class Node { public int Id; public string Name = ""; public double X, Z, Size; public Side Owner; public int Key = -1; [JsonIgnore] public List<int> Adj = []; }
public class Edge { public int Id, A, B, Bridge = -1; public double Len, Cost; public bool Pass, Rail, Snow; public int Other(int n) => n == A ? B : A; }   // Rail: track (freight trains only); Snow: pass that snowfall closes

/// Main axis of the ground war: key towns from deep Red (index 0) to deep Blue.
/// Op: operation currently run by OpSide – "" idle, "staging", "attack", "consolidation"; OpSince = start of the phase.
public class Axis { public int Id; public string Name = ""; public List<int> Keys = []; public Side Push = Side.Red, OpSide; public DateTime Pause, OpSince; public string Op = ""; public bool Warned; }

public enum OK { Airbase, Depot, Factory, Port, Bridge, Ewr, Sam, Cp, Tel }   // Tel: rocket launcher (Scud/MLRS), mobile
public class Obj
{
    public int Id, Node = -1, BaseId, Edge = -1, Missiles;
    public OK Kind;
    public string Name = "", Sys = "";
    public Side Side;
    public double X, Z, Value = 1, Stock, Fuel, Cap, Output, Range, MinRange, MaxAlt, MinAlt, Flow;   // Stock = ammo/material t, Fuel = fuel t (each up to Cap); Flow: bridge, t of supply delivered in the last ~24 h
    public double Ring;                 // SAM: nominal DTC warning ring – display and card only; shooting and planning use Range
    public bool IsIR;                     // SAM: IR seeker: no radar horizon, so terrain masking does not shorten it
    public DateTime QuietUntil;
    public DateTime LastDeliv;          // when a convoy last handed cargo to this place (blockade goal)
    public bool InDcs, Decoy, Exposed;          // decoy (air defense deception); recognised as a decoy by the enemy
    public Dictionary<string, int>? Arms;       // weapon stock per class (airfields, Loadout.ArmClasses), null = not built yet (target value)
    public double[]? Parts;                     // condition per part (Scenario.Parts: runway, shelter, fuel farm …), null = all like Health
    double h = 1;

    /// Overall condition = weighted mean of the parts. Setting it (blanket damage, repair, capture) spreads the change evenly over the parts.
    public double Health
    {
        get
        {
            if (Parts is not { } p || !Scenario.Parts.TryGetValue(Kind, out var l) || l.Length != p.Length) return h;
            double s = 0;
            for (int i = 0; i < p.Length; i++) s += l[i].W * p[i];
            return s;
        }
        set
        {
            h = Math.Clamp(value, 0, 1);
            if (Parts is not { } p || !Scenario.Parts.TryGetValue(Kind, out var l) || l.Length != p.Length) return;
            for (int k = 0; k < 4; k++)
            {
                double d = h - Health, wf = 0;
                if (Math.Abs(d) < 1e-6) break;
                for (int i = 0; i < p.Length; i++) if (d < 0 ? p[i] > 0 : p[i] < 1) wf += l[i].W;
                if (wf <= 0) break;
                for (int i = 0; i < p.Length; i++) if (d < 0 ? p[i] > 0 : p[i] < 1) p[i] = Math.Clamp(p[i] + d / wf, 0, 1);
            }
        }
    }
    /// Condition of one part; targets without that part: overall condition
    public double P(string part) => Scenario.Parts.TryGetValue(Kind, out var l) && Array.FindIndex(l, x => x.Name == part) is var i and >= 0 ? Parts?[i] ?? h : Health;
    /// Hit on one part (dmg = share of that part), a tenth of it scatters over the others
    public void Hit(int part, double dmg)
    {
        if (!Scenario.Parts.TryGetValue(Kind, out var l)) { Health -= dmg; return; }
        Parts ??= Enumerable.Repeat(h, l.Length).ToArray();
        for (int i = 0; i < Parts.Length; i++) Parts[i] = Math.Clamp(Parts[i] - (i == part ? dmg : dmg * 0.1), 0, 1);
        h = Health;
    }
    /// Repair: part by part in the order of Scenario.Parts (runway first); rep = share of the overall condition
    public void Fix(double rep)
    {
        if (!Scenario.Parts.TryGetValue(Kind, out var l)) { Health = Math.Min(1, Health + rep); return; }
        Parts ??= Enumerable.Repeat(h, l.Length).ToArray();
        int i = Array.FindIndex(Parts, p => p < 1);
        if (i >= 0) Parts[i] = Math.Min(1, Parts[i] + rep / l[i].W);
        h = Health;
    }
}

public enum UK { Armor, Mech, Motor, Art, Shorad }
public class Unit
{
    public int Id, Axis = -1, Node, Next = -1, Veh, Dp = -1;   // Dp: versorgendes Depot, -1 = keins
    public string Name = "", Role = "front", Order = "hold", Why = "", Template = "";
    public Side Side;
    public UK Kind;
    public double Str = 1, Supply = 1, Fuel = 1, Line = 1, Morale = 1, Exp = 0.5, Dig, Prog, X, Z;   // Supply = ammo, Fuel = fuel (share of own stock), Line = performance of the supply line
    public List<int> Path = [];
    public bool InDcs;
}

public class Pilot { public string Name = ""; public int Skill = 1, Sorties, Kills; public string Status = "active"; public double Fatigue; }
public class Sqn
{
    public int Id, Base, Ac, Dmg, Lost, Cs, Size;
    public string Name = "", Type = "", Country = "";
    public Side Side;
    public string[] Roles = [];
    public List<Pilot> Pilots = [];
    public List<DateTime> Repair = [];
    public bool Player => Airframe.Flyable(Type);  // types with a cockpit in DCS: every flight of them can be taken over
}

public class Wp { public string Name = "", Kind = "nav"; public double X, Z, Alt, Spd; public DateTime T; }
public class Flight
{
    public int Id, Pkg, Sqn, N, Alive, Target = -1, Leg, Missiles, Arm, Tacan;
    public Side Side;
    public string Type = "", Callsign = "", Task = "", Load = "", Status = "planned", Why = "", Result = "", TargetKind = "", Start = "cold";
    public List<Wp> Route = [];
    public DateTime Takeoff, Land, Tot;
    public double X, Z, Alt, Freq, Cargo;       // Cargo: tons loaded (air transport), half ammunition, half fuel
    public bool Player, InDcs, Done, Struck;
    public int Passes;
    public int Part = -1;                       // target point: part of the target (Scenario.Parts), -1 = AI chooses
    public DateTime Busy;                       // air combat pause
    public List<int> Pilots = [];
    public Dictionary<int, string>? Pyl;        // custom stores per station (CLSID), null = loadout Load
    public string Crew = "";                    // per airframe P = human, K = AI ("" = airframe 1 human); applies in multiplayer (client seats)
    public string Owner = "";                   // multiplayer: player who plans this flight ("" = host or free)
}
/// Player equipment per type, also applies to the next flight. -1 = default (type or DTC default).
public class Kit
{
    public int Chaff = -1, Flare = -1, Gun = 100, Fuel = 100, Hmd = 1, AltBaro = -1, AltRdr = -1;   // Hmd (F/A-18C): 0 none, 1 JHMCS, 2 night vision goggles
    public bool Ripple;                                     // F/A-18C: release missiles as a salvo
    public string Tacan = "";                               // "44X", "" = home airfield
    public Dictionary<string, double[]> Cmds = [];          // ALE-47 "MAN_1".."MAN_6": chaff, repeats, interval s, flares
    public Dictionary<string, Ch> Comm = [];                // custom radio channels "device-channel" ("1-5")
}
public class Ch { public double F; public string N = ""; }
/// Assessment of a flight after the DCS mission: 0 success, 1 partial, 2 failure; Log = reports naming the flight or the target
public class Rating { public int Flight, Grade, Lost, Air, Ground; public bool Player; public string Callsign = "", Type = "", Task = "", Owner = "", Why = ""; public List<string> Log = [];
    /// Target condition before/after the sortie (0–1, -1 = unknown), damage dealt (0–1)
    public double Before = -1, After = -1, Damage;
    /// Takeoff and landing time (HH:mm), empty if not flown
    public string Up = "", Land = ""; }
/// Equipment profiles per type (name → Kit) – stored next to the saves and valid for all campaigns; every new campaign gets "Default".
public static class Profiles
{
    static string File => Path.Combine(Program.Dir, "profiles.json");
    static readonly System.Text.Json.JsonSerializerOptions O = new() { IncludeFields = true };
    public static readonly Dictionary<string, Dictionary<string, Kit>> All = Read();
    static Dictionary<string, Dictionary<string, Kit>> Read() { try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Kit>>>(System.IO.File.ReadAllText(File), O) ?? []; } catch { return []; } }
    public static void Write() => System.IO.File.WriteAllText(File, System.Text.Json.JsonSerializer.Serialize(All, O));
    public static Kit Copy(Kit k) => System.Text.Json.JsonSerializer.Deserialize<Kit>(System.Text.Json.JsonSerializer.Serialize(k, O), O)!;
}
/// Risk/Arisk: the threat sum along the planned route (ground threats, enemy fighters) - what the player reads before taking a seat.
/// `Code` is the package's five-digit identity in the ATO, `Name` the target or station it is built around - never the label
/// itself, that is composed from code, task and name (`Label`), so no sentence has to unpick one out of another.
public class Pkg { public int Id, Code, Target = -1; public Side Side; public string Name = "", Task = "", TargetKind = "", Why = ""; public DateTime Tot; public List<int> Flights = []; public double Risk, Arisk;
    /// What the log, the ATO and the kneeboard call the package: code, task, target.
    [JsonIgnore] public string Label => $"Package {Code} – {Task} {Name}"; }
/// Rail: freight train, Trucks = wagons; Ship: freighter from sea (From = -1), Trucks = cargo holds. Tons = ammo, Fuel = fuel.
/// Origin: start node (feed-in from outside the map has no From object). Reinf ≥ 0: troop transport (index in w.S.Reinf).
public class Convoy { public int Id, From, To, Trucks, Trucks0, Leg, Origin = -1, Reinf = -1, Missiles, Ssm; public Side Side; public List<int> Path = []; public double Prog, Tons, Fuel, X, Z; public bool InDcs, Rail, Ship, Navy; public string Name = ""; public List<string> Types = []; }   // Navy: warship group (Trucks = ships, To = home port, Missiles/Ssm = anti-ship missiles on board / magazine)
public class Ev { public DateTime T; public Side Side; public string Kind = "", Text = ""; public double X, Z; }
/// Debrief map event: takeoff, kill, loss, impact, landing — one marker per event on the map
public class SortieEvent { public DateTime T; public string Kind = ""; public double X, Z; public string Text = ""; public Side Side; }
public class Sight { public double X, Z, Str; public DateTime T; public string Src = ""; public bool Claim; public double[]? Parts; }   // Claim: pilot report after an attack, unconfirmed until reconnaissance (BDA)
public class Snap { public DateTime T; public double RedG, BlueG; public int RedA, BlueA, RedS, BlueS; }   // ground strength (combat power), aircraft, SAM sites
public class SeenObj { public int Id; public Side Side; public string Name = "", Kind = ""; public double Health, Stock, Fuel; }
public class SeenUnit { public int Id; public Side Side; public string Name = ""; public double Str, Supply, Fuel, Line; }
public class SeenSqn { public int Id; public Side Side; public string Name = ""; public int Ac, Lost; }
public class SeenConvoy { public int Id; public Side Side; public string Name = ""; public int Trucks; public double Tons, Fuel; }
/// The player-visible campaign picture at the start of the last sortie. It is replaced on the next Fly,
/// so the browser can report what changed while the war ran without the player at the keyboard.
public class SeenSnapshot
{
    public DateTime Time;
    public List<int> Owners = [];
    public List<SeenObj> Objs = [];
    public List<SeenUnit> Units = [];
    public List<SeenSqn> Sqns = [];
    public List<SeenConvoy> Convoys = [];
    public static SeenSnapshot Take(World w) => new()
    {
        Time = w.Time,
        Owners = w.Nodes.Select(n => (int)n.Owner).ToList(),
        Objs = w.Objs.Where(o => o.Side == w.Player).Select(o => new SeenObj { Id = o.Id, Side = o.Side, Name = o.Name, Kind = o.Kind.ToString(), Health = o.Health, Stock = o.Stock, Fuel = o.Fuel }).ToList(),
        Units = w.Units.Where(u => u.Side == w.Player).Select(u => new SeenUnit { Id = u.Id, Side = u.Side, Name = u.Name, Str = u.Str, Supply = u.Supply, Fuel = u.Fuel, Line = u.Line }).ToList(),
        Sqns = w.Sqns.Where(q => q.Side == w.Player).Select(q => new SeenSqn { Id = q.Id, Side = q.Side, Name = q.Name, Ac = q.Ac, Lost = q.Lost }).ToList(),
        Convoys = w.Convoys.Where(c => c.Side == w.Player).Select(c => new SeenConvoy { Id = c.Id, Side = c.Side, Name = c.Name, Trucks = c.Trucks, Tons = c.Tons, Fuel = c.Fuel }).ToList(),
    };
}
public class Wreck { public string Type = ""; public double X, Z, Hdg; public DateTime T; public Side Side; }
public class Downed { public int Id, Sqn, Pilot; public Side Side; public double X, Z; public DateTime T; }
/// Commander of a side: phase 1 air superiority, 2 SEAD, 3 interdiction, 4 ground offensive. Set > 0 = fixed by the player.
/// Prio per attack type: 0 off, 1 normal (missing = 1), 2 high; Focus = main effort axis (-1 none).
public class Cmd { public int Phase = 1, Set, Focus = -1; public string Why = ""; public DateTime Since, NextOp; public Dictionary<string, int> Prio = []; }
/// Weather at the theatre. Front: east coordinate (DCS z) of a weather front moving east at FrontKmh. Snow: snow on the passes.
public class Weather { public double Cloud = 0.3, Base = 1800, WindDir = 270, Wind = 4, Temp = 14, Qnh = 760, Vis = 40000, FrontZ, FrontKmh, FrontStr, FrontKm; public bool Rain, Snow; public DateTime SnowUntil; }

/// One campaign objective: what the declaration asks a side to do, and what ends the war when it is done.
///   capture/hold a place (hold also needs the deadline to pass), airbase held and usable, blockade a port
///   for Hours, airsup = own aircraft 1.5x the enemy's for Hours, decapitate every enemy HQ at Esc 2.
public class Goal { public string Kind = "", Target = ""; public Side For; public int Hours = 72; }

public class World
{
    public int Version = 10, NextId = 1, Seed = 1;               // 2: fuel/ammo separated, feed-in instead of free supply; 3: decoys; 4: SAM sites from pre-war intel; 5: helicopters; 6: transports; 7: English UI; 8: naval war; 9: war phases, rocket launchers; 10: campaign goals, named saves
    public DateTime Time = new(2026, 10, 12, 10, 0, 0), Start = new(2026, 10, 12, 10, 0, 0);   // war starts at 10 a.m.
    public double Speed = 0;
    public Side Player = Side.Blue;
    public string Name = "Caucasus";
    public string Map = "Caucasus", Scen = "caucasus";                  // map (DCS theatre) and start situation
    public string Save = "";                      // file name in saves\ without extension; "" until the campaign is named
    public List<Goal> Goals = [];                 // what the campaign is about; empty = only the old end-of-war rules
    public int DeadlineDays = 21;                 // a "hold" goal is only met after this many days of war
    public string Over = "";                    // end of war (text), "" = war running
    public int Esc;                             // escalation (ROE): 0 military only, 1 + factories/ports, 2 + government/general staff
    public int JoinRed = -1, JoinBlue = -1;     // hour at which an ally joins (-1 = not yet)
    public string Truce = "";                   // ceasefire offer from the enemy, "" = none
    public int Truces;
    public DateTime TruceAt;
    public bool Fog = true;
    public bool Mp;                             // mission built as a multiplayer mission (own server from the game): humans in client seats
    public int Perf = 1;                        // PC performance: 0 weak, 1 normal, 2 strong – how much lives in DCS at the same time
    public int AirPct = 100, GroundPct = 100, SamPct = 100, SupplyPct = 100, SkillAdj;   // difficulty as in BMS (enemy): air, ground, air defense, supply in %, skill of own pilots ±
    public List<Snap> History = [];             // balance of power: start and daily at 06:00
    public SeenSnapshot? LastSeen = null;        // player-visible picture at the previous Fly; null before the first sortie
    public Dictionary<int, Dictionary<string, double>> WhStart = [], WhLast = [], WhUsed = [];   // parked-aircraft stock per spot ID: stock without start demand ("fuel" t, "class@wsType"), last report, starts already booked
    public List<Node> Nodes = [];
    public List<Edge> Edges = [];
    public List<Axis> Axes = [];
    public List<Obj> Objs = [];
    public List<Unit> Units = [];
    public List<Sqn> Sqns = [];
    public List<Flight> Flights = [];
    public List<Pkg> Pkgs = [];
    public List<Convoy> Convoys = [];
    public List<Ev> Events = [];
    public SortedDictionary<string, Sight> IntelRed = new(), IntelBlue = new();   // sorted: same order after loading
    public Weather Wx = new();
    public Cmd CmdRed = new(), CmdBlue = new();
    public Cmd CmdOf(Side s) => s == Side.Red ? CmdRed : CmdBlue;
    public DateTime LastAto, LastHour, LastAuto;
    public string Mission = "";                 // active DCS mission (token), "" = none
    public DateTime MissionStart;
    public bool MissionLive;                    // DCS reported START
    public string MissionFile = "";
    public List<string> MissionKneeboard = [];          // KNEEBOARD/IMAGES entries in the generated mission, for the pre-flight preview
    public long LogPos = -1;                    // bytes already read in dcs.log
    public string LogHead = "";                 // first line of dcs.log: new file = DCS restarted
    public string LogFile = "";                 // dcs.log the mission runs in (dedicated server: own profile); empty = game profile
    public List<string> DcsNotes = [], Debrief = [];   // running DCS mission: notes (dead, landed, pilot per airframe), debrief
    public List<Rating> Sorties = [];                   // debrief per flight of the player packages (like BMS)
    /// Events with positions for the debrief map: takeoffs, kills, losses, impacts, landings
    public List<SortieEvent> MapEvents = [];
    public Dictionary<string, int> MissionGids = [];   // schedule of the running mission: "F12" -> groupId (live commands through the hook)
    public int MissionGid, MissionUid, MissionSeq;
    public DateTime MissionMsg;                 // situation reports fed to DCS as radio text up to here
    public List<Wreck> Wrecks = [];             // wrecks of destroyed vehicles (stay in place for later missions)
    public double WreckAcc;
    public List<Downed> Downed = [];            // pilots shot down over enemy territory (CSAR); Pilot < 0 = ~Career.Id (human)
    public List<Career> Logbook = [];           // pilot careers of the humans (DCS player names)
    public string Me = "";                      // singleplayer: your DCS name (pilot window)
    public List<string> Report = [];            // situation report at 06:00 (player side)
    public List<string> News = [];              // newspaper: "date|headline|subline", newest last
    public Dictionary<string, Kit> Kits = [];   // player equipment per type
    public Kit KitOf(string type) => Kits.GetValueOrDefault(type) ?? new Kit();
    public long RngState = 0x2545F4914F6CDD1D;

    [JsonIgnore] public Theater Th = null!;
    [JsonIgnore] public Setup S = null!;

    public int NewId() => NextId++;
    public int Codes;                                          // codes handed out so far: save state, a loaded war must not hand out a code twice
    public Dictionary<string, int> PropCodes = [];             // offered packages: "kind:id" -> the number the staff shows the proposal by; the ordered package keeps it and releases the key
    /// Five-digit package code, unique among the packages of this campaign and the numbers drawn for offered packages (old packages drop out, so the space never runs out).
    /// Counted out with a stride coprime to the code space (6151) and offset by the campaign's seed, so the codes read like a
    /// real ATO and differ between campaigns - and never off `Rnd()`: handing out a label must not step the war's random
    /// sequence, or the campaign with package codes would not be the campaign without them.
    public int NewCode()
    {
        var used = Pkgs.Select(p => p.Code).Concat(PropCodes.Values).ToHashSet();
        var c = 10000 + (int)(Math.Abs((long)Codes++ * 6151 + (long)Seed * 7919) % 90000);
        while (used.Contains(c)) c = c == 99999 ? 10000 : c + 1;
        return c;
    }
    /// The number an offered package is shown by: drawn the first time the proposal appears and the same on every
    /// later poll, so the player reads one number while the offer is up. TakeOffer hands it to the package and
    /// releases the key, so a second strike against the same target is numbered afresh.
    public int PropCode(string key)
    {
        if (!PropCodes.TryGetValue(key, out var c)) PropCodes[key] = c = NewCode();
        return c;
    }
    public SortedDictionary<string, Sight> Intel(Side s) => s == Side.Red ? IntelRed : IntelBlue;

    /// Deterministic random (xorshift); its state is saved along with the world.
    public double Rnd()
    {
        RngState ^= RngState << 13; RngState ^= RngState >> 7; RngState ^= RngState << 17;
        return (RngState >>> 11) * (1.0 / (1L << 53));
    }
    public bool Chance(double p) => Rnd() < p;
    public T Pick<T>(IReadOnlyList<T> l) => l[(int)(Rnd() * l.Count) % l.Count];

    public void Log(Side s, string kind, string text, double x = 0, double z = 0)
    {
        Events.Add(new Ev { T = Time, Side = s, Kind = kind, Text = text, X = x, Z = z });
        if (Events.Count > 3000) Events.RemoveRange(0, 500);
    }

    public void Link()
    {
        foreach (var n in Nodes) n.Adj.Clear();
        foreach (var e in Edges) { Nodes[e.A].Adj.Add(e.Id); Nodes[e.B].Adj.Add(e.Id); }
    }

    public Obj? Base(int baseId) => Objs.FirstOrDefault(o => o.Kind == OK.Airbase && o.BaseId == baseId);
    public bool Daylight => Time.Hour >= 7 && Time.Hour < 19;

    static readonly JsonSerializerOptions Js = new() { IncludeFields = true, WriteIndented = false, Converters = { new JsonStringEnumConverter() } };
    public string ToJson() => JsonSerializer.Serialize(this, Js);
    /// Read a save; map and start situation taken from the save.
    public static World FromJson(string s, Theater? th = null)
    {
        var w = JsonSerializer.Deserialize<World>(s, Js)!;
        w.S = Scenario.Get(w.Scen);
        w.Th = th ?? Theater.Get(w.Map);
        Geo.Use(w.Th.Map);
        w.Link();
        // Saves written before the red callsign pool: bare numbers ("432") become pool names, so ticker and
        // debrief stay readable and the mission writer can still derive a unit id from the callsign.
        foreach (var f in w.Flights)
            if (f.Side == Side.Red && int.TryParse(f.Callsign, out _))
                f.Callsign = $"{FlightOps.RedCs[f.Id % 8]} {f.Id / 8 % 9 + 1}";
        // SAM data comes from the catalogue on every load: Range/MinRange/Band = missile envelope (shooting, planning), Ring =
        // nominal DTC warning ring (display and card only). Systems with no catalogue entry keep what the save contains.
        foreach (var o in w.Objs)
            if (o.Kind == OK.Sam && Scenario.Specs.TryGetValue(o.Sys, out var sp))
            {
                o.Range = sp.MaxKm * 1000; o.MinRange = sp.MinKm * 1000; o.Ring = sp.RingKm * 1000;
                o.MaxAlt = sp.MaxAlt; o.MinAlt = sp.MinAlt;
                o.IsIR = sp.IR;
            }
        return w;
    }
    public static string J(object o) => JsonSerializer.Serialize(o, Js);
}
