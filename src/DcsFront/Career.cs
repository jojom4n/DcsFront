using System.Globalization;

namespace DcsFront;

/// Pilot career per human (DCS player name): logbook, rank, kills, medals. When a human is shot down, his logbook
/// carries the fate (missing → CSAR, captured, killed in action), not the squadron pilot of the base. Killed/captured: next sortie = new pilot.
public class Career : Pilot
{
    public int Id, Air, Ground;
    public Side Side;
    public double Hours;
    public List<string> Medals = [];
    public List<Sortie> Book = [];                       // newest first
    public Sortie? Cur;                                  // sortie in progress (from boarding, counts from takeoff)
    static readonly string[] Blue = ["2nd Lt", "1st Lt", "Capt", "Maj", "Lt Col", "Col"], Red = ["Lt", "Sr Lt", "Capt", "Maj", "Lt Col", "Col"];
    static readonly int[] Need = [0, 10, 25, 45, 70, 100];
    public int Score => Sorties + 2 * Air + Ground / 2;
    public string Rank => (Side == Side.Red ? Red : Blue)[Need.Count(n => Score >= n) - 1];

    public static Career? Active(World w, string name) => w.Logbook.LastOrDefault(c => c.Name == name && c.Status is "active" or "missing");
    /// Human in this aircraft (marker who:F12-1=Name from boarding on; after "next sortie" the aircraft is called F57-1)
    public static Career? In(World w, string unit) => w.DcsNotes.LastOrDefault(s => s.StartsWith("who:") && Bridge.Real(w, s[4..s.IndexOf('=')]) == unit) is { } s ? Active(w, s[(s.IndexOf('=') + 1)..]) : null;
    static Flight? FlightOf(World w, string unit) => w.Flights.FirstOrDefault(f => unit.StartsWith($"F{f.Id}-"));
    static Sortie New(World w, string unit, Flight? f) => new() { T = w.Time, Unit = unit, Callsign = f?.Callsign ?? "", Type = f?.Type ?? "", Task = f?.Task ?? "", Target = f == null ? "" : DcsFront.Stations.TargetName(w, f.TargetKind, f.Target) };

    public static void Board(World w, string unit, string name)
    {
        if (name == "" || FlightOf(w, unit) is not { } f) return;
        var c = Active(w, name);
        if (c == null) { w.Logbook.Add(c = new Career { Id = w.NewId(), Name = name, Side = f.Side }); w.Log(f.Side, "player", $"{c.Rank} {name} joins the campaign – logbook opened."); }
        if (!w.Mp && w.Me == "") w.Me = name;
        if (c.Status == "missing") { w.Debrief.Add($"{w.Time:HH:mm} {name} is still MIA – flies as a stand-in, sortie not logged"); return; }
        w.DcsNotes.RemoveAll(s => s.StartsWith("who:") && s.EndsWith("=" + name));
        w.DcsNotes.Add($"who:{unit}={name}");
        if (c.Cur?.Unit == unit) return;
        if (c.Cur != null) Close(w, c, "changed aircraft");
        c.Cur = New(w, unit, f);
    }

    /// Got out: on the ground the sortie does not count; in the air the AI flies on, the logbook closes at landing/end of mission.
    public static void Leave(World w, string unit)
    {
        if (In(w, unit) is not { Cur: { Up: var up } } c || up != default) return;
        c.Cur = null; w.DcsNotes.RemoveAll(s => s.StartsWith($"who:{unit}="));
    }

    public static void Up(World w, string unit)
    {
        if (In(w, unit) is not { } c) return;
        c.Cur ??= New(w, unit, FlightOf(w, unit));        // next sortie after landing within the same mission
        if (c.Cur.Up == default) c.Cur.Up = w.Time;
    }

    public static void Kill(World w, string unit, Side? target, bool air)
    {
        if (In(w, unit) is not { Cur: { } s } c || target is not { } t || t == c.Side) return;
        if (air) s.Air++; else s.Ground++;
    }

    public static void Land(World w, string unit, string place) { if (In(w, unit) is { Cur.Up: var up } c && up != default) Close(w, c, place == "" ? "landed" : $"landed at {place}"); }

    /// Shot down (Air.Loss has already set the fate): purple heart, close the logbook.
    public static void Down(World w, Career c, string how, bool hostile)
    {
        string fate = c.Status switch { "active" => "ejected, recovered", "missing" => "ejected over enemy territory – MIA", _ => "KIA" };
        if (hostile && c.Status != "KIA") Medal(w, c, "Purple Heart");
        if (c.Cur != null) Close(w, c, $"{how} – {fate}", true);
        if (c.Status == "KIA") w.Log(c.Side, "player", $"{c.Rank} {c.Name} KIA after {c.Sorties} sorties, {c.Air} air / {c.Ground} ground kills. Next sortie: a new pilot.");
        else if (c.Status == "missing") w.Log(c.Side, "player", $"{c.Rank} {c.Name} is MIA behind enemy lines – no flying until CSAR brings you home.");
    }

    public static void Captured(World w, Career c)
    {
        Medal(w, c, "Prisoner of War Medal");
        w.Log(c.Side, "player", $"{c.Rank} {c.Name} is a prisoner of war – logbook closed after {c.Sorties} sorties. Next sortie: a new pilot.");
    }

    /// End of mission: close open sorties (in the air = counts, never started = discarded).
    public static void End(World w) { foreach (var c in w.Logbook.Where(c => c.Cur != null).ToList()) Close(w, c, "mission ended airborne"); }

    static void Close(World w, Career c, string result, bool force = false)
    {
        var s = c.Cur!; c.Cur = null;
        if (s.Up == default && !force) return;
        if (s.Up == default) s.Up = w.Time;
        string r0 = c.Rank;
        s.Hours = Math.Round((w.Time - s.Up).TotalHours, 1); s.Result = result;
        c.Hours += s.Hours; c.Sorties++; c.Air += s.Air; c.Kills = c.Air; c.Ground += s.Ground;
        c.Book.Insert(0, s);
        if (c.Sorties % 10 == 0) Medal(w, c, "Air Medal");
        if (s.Air >= 3) Medal(w, c, "Silver Star");
        else if (s.Air >= 2 || s.Ground >= 4) Medal(w, c, "Distinguished Flying Cross");
        if (c.Air >= 5 && c.Air - s.Air < 5) Medal(w, c, "Ace");
        if (c.Rank != r0) w.Log(c.Side, "player", $"{c.Name} promoted to {c.Rank}.");
    }

    public static void Medal(World w, Career c, string m)
    {
        c.Medals.Add($"{m} ({w.Time.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)})");
        w.Log(c.Side, "player", $"{c.Rank} {c.Name}: {m}.");
    }
}

public class Sortie { public DateTime T, Up; public string Unit = "", Callsign = "", Type = "", Task = "", Target = "", Result = ""; public double Hours; public int Air, Ground; }
