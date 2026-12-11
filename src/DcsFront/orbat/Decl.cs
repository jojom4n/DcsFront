using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DcsFront;

/// A campaign the way a modder writes it: one JSON file, campaigns\<id>.json next to the executable or in
/// <data>\campaigns. The file says who fights, where, with which airfields and about what; where the units
/// stand stays ours - Auto.For builds the opening position from the declared airports (Auto.cs).
public sealed class Decl
{
    public string Id = "", Name = "", Map = "";
    public DateTime Date = new(2000, 1, 1);                 // what year the war starts in: the era table dates the assets with it
    public string Summary = "", Opening = "", BlueText = "", RedText = "";
    public string[] RedC = [], BlueC = [];                  // DCS country names (Mission.Countries); first of each is the main one
    public string[] RedAir = [], BlueAir = [], NeutralAir = [];     // airfields by the name the map gives them (Base.Name)
    public string Source = "";                              // the file this came from
    public (string Kind, string Target, Side For, int Hours)[] Objectives = [];
    public int DeadlineDays = 21;

    static readonly string[] Kinds = ["capture", "hold", "airbase", "blockade", "airsup", "decapitate"];
    static readonly string[] Keys = ["id", "name", "map", "date", "story", "coalitions", "airports", "objectives", "deadlineDays"];

    /// Shipped declarations first, then the modder's own in the data folder; a file that does not read is
    /// reported on the console and left out, so one broken campaign cannot take the list down.
    public static List<Decl> All()
    {
        var r = new List<Decl>();
        foreach (var dir in new[] { Path.Combine(AppContext.BaseDirectory, "campaigns"), Path.Combine(Program.Dir, "campaigns") })
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    try { r.Add(Read(f)); } catch (Exception e) { Console.WriteLine(e.Message); }
        return r;
    }
    public static Decl? Of(string id) => All().FirstOrDefault(d => d.Id == id);

    /// The file as a list entry: name, theatre and story without loading the map. Auto.For adds the rest.
    public Setup Light() => new()
    {
        Id = Id, Map = Map, Name = Name, Text = Summary, Start = Opening, BlueText = BlueText, RedText = RedText,
        RedC = RedC.Length > 0 ? RedC[0] : "", BlueC = BlueC.Length > 0 ? BlueC[0] : "",
        Date = Date, Objectives = Objectives, DeadlineDays = DeadlineDays,
    };

    public bool Red(string airfield) => RedAir.Contains(airfield, StringComparer.OrdinalIgnoreCase);
    public bool Blue(string airfield) => BlueAir.Contains(airfield, StringComparer.OrdinalIgnoreCase);
    public bool Neutral(string airfield) => NeutralAir.Contains(airfield, StringComparer.OrdinalIgnoreCase);

    // ---------- reading ----------

    /// Read one file; every problem is an ArgumentException naming the campaign and the key.
    public static Decl Read(string file)
    {
        var id = Path.GetFileNameWithoutExtension(file);
        ArgumentException Bad(string why) => new($"campaign {id}: {why}");
        JsonNode j;
        try { j = JsonNode.Parse(System.IO.File.ReadAllText(file)) ?? throw Bad("the file is empty"); }
        catch (JsonException e) { throw Bad($"unreadable JSON ({e.Message})"); }

        string S(JsonNode v, string k) { try { return v.GetValue<string>(); } catch { throw Bad($"key {k} must be a string"); } }
        string Req(string k) => j[k] is { } v ? S(v, k) : throw Bad($"key {k} is missing");
        string[] Arr(JsonNode? n, string k) => n switch { null => [], JsonArray a => [.. a.Select(x => x == null ? throw Bad($"key {k}: a name is missing") : S(x, k))], _ => throw Bad($"key {k} must be a list of names") };
        var unknown = j.AsObject().Where(p => !Keys.Contains(p.Key)).Select(p => p.Key).ToList();
        if (unknown.Count > 0) throw Bad($"key{(unknown.Count > 1 ? "s " : " ")}{string.Join(", ", unknown)} {(unknown.Count > 1 ? "are" : "is")} not known");

        var d = new Decl { Source = file, Id = Req("id"), Name = Req("name"), Map = Req("map") };
        var when = Req("date");
        if (!DateTime.TryParseExact(when, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) throw Bad($"date {when} is not yyyy-MM-dd");
        d.Date = day;
        if (j["story"] is JsonObject st) { d.Summary = S(st["summary"] ?? "", "story.summary"); d.Opening = S(st["opening"] ?? "", "story.opening"); d.BlueText = S(st["blue"] ?? "", "story.blue"); d.RedText = S(st["red"] ?? "", "story.red"); }
        else throw Bad("key story is missing ({ summary, opening, blue, red })");
        if (j["coalitions"] is JsonObject co) { d.RedC = Arr(co["red"], "coalitions.red"); d.BlueC = Arr(co["blue"], "coalitions.blue"); }
        else throw Bad("key coalitions is missing ({ red: [countries], blue: [countries] })");
        if (j["airports"] is JsonObject ap) { d.RedAir = Arr(ap["red"], "airports.red"); d.BlueAir = Arr(ap["blue"], "airports.blue"); d.NeutralAir = Arr(ap["neutral"], "airports.neutral"); }
        else throw Bad("key airports is missing ({ red: [airfields], blue: [airfields] })");
        if (j["objectives"] is JsonArray ob)
            foreach (var o in ob)
            {
                if (o is not JsonObject g) throw Bad("objectives: each objective is an object");
                string kind = S(g["kind"] ?? "", "objectives.kind").ToLowerInvariant();
                if (!Kinds.Contains(kind)) throw Bad($"objectives.kind {kind} is not one of {string.Join(", ", Kinds)}");
                var side = S(g["side"] ?? "", "objectives.side").ToLowerInvariant();
                if (side is not ("red" or "blue")) throw Bad("objectives.side must be Red or Blue");
                d.Objectives = [.. d.Objectives, (kind, S(g["target"] ?? "", "objectives.target"), side == "red" ? Side.Red : Side.Blue, g["hours"] is { } h ? h.GetValue<int>() : 72)];
            }
        d.DeadlineDays = j["deadlineDays"] is { } dd ? dd.GetValue<int>() : 21;

        if (d.Id != id) throw Bad($"id {d.Id} does not match the file name {id}.json");
        if (d.RedC.Length == 0 || d.BlueC.Length == 0) throw Bad("coalitions needs at least one country on each side");
        if (d.RedAir.Length < 2 || d.BlueAir.Length < 2) throw Bad("airports needs at least two airfields on each side");
        return d;
    }

    // ---------- what the declaration cannot deliver ----------

    /// One line per problem the file cannot be built from; empty = startable. Only run for an installed map.
    public static List<string> Errors(Decl d, Theater th)
    {
        var r = new List<string>();
        var known = th.Bases.Where(b => b.Id > 0).Select(b => b.Name).ToList();
        foreach (var (side, list) in new[] { ("red", d.RedAir), ("blue", d.BlueAir), ("neutral", d.NeutralAir) })
            foreach (var a in list)
                if (!known.Any(k => k.Equals(a, StringComparison.OrdinalIgnoreCase)))
                    r.Add($"airfield {a} ({side}) is not on {th.Map.Name}; the map has {string.Join(", ", known.Take(6))}{(known.Count > 6 ? ", ..." : "")}");
        foreach (var c in d.RedC.Concat(d.BlueC))
            if (!Mission.Countries.ContainsKey(c)) r.Add($"country {c} is not a DCS country we can spawn");
        if (r.Count == 0 && Auto.Line(th, d, out _, out _) == null)
            r.Add("front line cannot be derived from the declared airports (no line puts every red airfield on one side and every blue airfield on the other)");
        return r;
    }

    /// The same question without a loaded map: a map the DCS install does not have is a reason the campaign
    /// cannot be started, not an exception.
    public static List<string> Errors(Decl d) => Theater.Installed(d.Map) ? Errors(d, Theater.Get(d.Map)) : [$"map {d.Map} is not installed in DCS"];
}
