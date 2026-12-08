using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DcsFront;

/// Reads the DCS installation and fills a Theater: heights, towns, airfields, payloads, basemap picture.
/// One functionality: the file reading. The map itself, its registry and every query over the loaded
/// data live in Theater. Depends on: Theater (the data it fills), Lua, Geo, Auto, the Program environment.
static class TerrainData
{
    /// DCS writes country/region labels (Iran, Oman, United Arab Emirates, …) into towns.lua. They are not
    /// places: they must never become map nodes or town labels. Same vocabulary as the game's countries.
    static readonly HashSet<string> CountryLabels = new(StringComparer.OrdinalIgnoreCase)
        { "Iran", "Oman", "United Arab Emirates", "Russia", "Georgia", "USA", "Syria", "Israel", "Turkey", "Jordan" };

    public static Theater Load(string? dcs = null, string map = "Caucasus")
    {
        var m = Theater.Def(map);
        Geo.Use(m);
        var t = new Theater { Dcs = dcs ?? Theater.FindDcs(), Map = m };
        var terr = Path.Combine(t.Dcs, @"Mods\terrains", map);
        var box = Nums(Regex.Match(File.ReadAllText(Path.Combine(terr, @"extra\lightmap\lightmap.lua")), @"box\s*=\s*\{\s*min\s*=\s*\{([^}]*)\}\s*,\s*max\s*=\s*\{([^}]*)\}").Value);
        (t.HX0, t.HZ0, t.HMax) = (box[3], box[2], box[4]);                  // row 0 = north edge (max x), column 0 = west edge (min z)
        if (m.Top <= 0) t.Map = m = m with { Top = Math.Max(3000, t.HMax * 1.6) };   // auto map: highest peak unknown
        LoadHeights(t, Path.Combine(terr, @"extra\lightmap\lightmap.png"));
        var tb = m.TownBox ?? [box[0], box[3], box[2], box[5]];
        var towns = Lua.Get(Lua.Parse(File.ReadAllText(Path.Combine(terr, @"Map\towns.lua"))), "towns") as Dictionary<string, object?> ?? [];
        foreach (var (name, v) in towns)
        {
            var dn = Lua.Str(v, "display_name");
            var nm = Nice(dn is { Length: > 0 } ? dn : name);
            var (x, z) = Geo.ToXZ(Lua.Num(v, "latitude"), Lua.Num(v, "longitude"));
            if (CountryLabels.Contains(name) || dn is { Length: > 0 } && CountryLabels.Contains(dn)) continue;   // country name: never a town, and no label either
            if (x < tb[0] || x > tb[1] || z < tb[2] || z > tb[3]) continue;
            t.Towns.Add(new Town(nm, x, z, t.LightAt(x, z)));
        }
        foreach (var l in m.Bases.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = l.Split(';');
            t.Bases.Add(new Base(int.Parse(f[0]), f[1], D(f[2]), D(f[3]), D(f[4]), D(f[5]), f[6].Trim()));
        }
        // Parking spots and exact airfield positions: from our own Airfields-<map>.txt data file, if one exists.
        ReadAirfields(t, AirfieldFile(map));
        foreach (var ty in Airframe.Perfs.Keys) t.Payloads[ty] = LoadPayloads(t, ty);
        var radio = Path.Combine(terr, "Radio.lua");   // ground frequencies as in DCS: UHF, otherwise VHF (Gulf)
        if (File.Exists(radio))
            foreach (var block in File.ReadAllText(radio).Split("radioId").Skip(1))
                if (Regex.Match(block, @"^\s*=\s*'airfield(\d+)_0'") is { Success: true } rid
                    && new[] { "UHF", "VHF_HI" }.Select(b => Regex.Match(block, $@"\[{b}\]\s*=\s*\{{\s*MODULATIONTYPE_AM,\s*([\d.]+)")).FirstOrDefault(x => x.Success) is { } mf)
                    t.Uhf[int.Parse(rid.Groups[1].Value)] = Math.Round(D(mf.Groups[1].Value) / 1e6, 3);
        var pic = Path.Combine(terr, @"MissionGenerator\nodesMap.png");
        if (File.Exists(pic))
        {
            using var pb = new Bitmap(pic);
            t.PW = pb.Width; t.PH = pb.Height;
            t.PicPx = new int[t.PW * t.PH];
            var d = pb.LockBits(new Rectangle(0, 0, t.PW, t.PH), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(d.Scan0, t.PicPx, 0, t.PicPx.Length);
            pb.UnlockBits(d);
        }
        var sb = File.Exists(Path.ChangeExtension(pic, ".lua")) ? Nums(File.ReadAllText(Path.ChangeExtension(pic, ".lua"))) : [];
        if (sb.Length >= 4) t.PicBox = (sb[0], sb[1], sb[2], sb[3]);         // minX, minZ, maxX, maxZ in metres
        t.Relief = t.MakeRelief();                                       // hillshade behind the mission's own map (Mission.cs), not the web basemap
        return t;
    }

    /// Our own airfield data file (exact positions, parking)
    public static string AirfieldFile(string map) => Path.Combine(Program.Dir, $"Airfields-{map}.txt");

    static double[] Nums(string s) => Regex.Matches(s, @"-?\d+\.\d+").Select(x => D(x.Value)).ToArray();
    /// Airfields of our own data file (M;map / A;name;x;z;elev;id;side / P;x;z;num;type). Only used when the map matches (old files without M: Caucasus).
    public static bool ReadAirfields(Theater t, string file)
    {
        if (!File.Exists(file)) return false;
        var lines = File.ReadAllLines(file);
        if ((lines.FirstOrDefault(l => l.StartsWith("M;"))?[2..].Trim() ?? "Caucasus") != t.Map.Id) return false;
        t.Parking.Clear();
        int id = 0;
        foreach (var l in lines)
        {
            var f = l.Split(';');
            if (f[0] == "A" && f.Length > 5)
            {
                id = (int)D(f[5]);
                int i = t.Bases.FindIndex(b => b.Id == id);
                if (i >= 0) t.Bases[i] = t.Bases[i] with { X = D(f[2]), Z = D(f[3]), Elev = D(f[4]), Name = Theater.Maps.ContainsKey(t.Map.Id) ? t.Bases[i].Name : f[1] };
                else if (!Theater.Maps.ContainsKey(t.Map.Id)) t.Bases.Add(new Base(id, f[1], D(f[2]), D(f[3]), D(f[4]), 0, ""));   // auto map: also places without beacons, real names
            }
            else if (f[0] == "R" && f.Length >= 4 && id > 0 && t.Bases.FindIndex(b => b.Id == id) is var k and >= 0 && t.Bases[k].RwyHdg == 0)   // runway direction (rad) for places without ILS
            {
                double h = Math.Round((D(f[2]) * 180 / Math.PI % 360 + 360) % 360);
                int r = (int)Math.Round(h / 10) % 36, o = (r + 18) % 36;
                t.Bases[k] = t.Bases[k] with { RwyHdg = h, Rwy = $"{(r == 0 ? 36 : r):00}/{(o == 0 ? 36 : o):00}" };
            }
            else if (f[0] == "P" && f.Length >= 5 && id > 0)
                (t.Parking.TryGetValue(id, out var ps) ? ps : t.Parking[id] = []).Add((D(f[1]), D(f[2]), (int)D(f[3]), (int)D(f[4])));
        }
        return true;
    }

    static double D(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    static string Nice(string s) => string.Join(' ', s.Split(' ', '_').Where(w => w.Length > 0).Select(w => w.Length < 2 ? w : char.ToUpper(w[0]) + w[1..].ToLowerInvariant()));
    /// Loads from DCS, plus own ones from the mission editor (Saved Games\DCS\MissionEditor\UnitPayloads).
    static List<Payload> LoadPayloads(Theater t, string type)
    {
        var file = new[] { Path.Combine(t.Dcs, @"MissionEditor\data\scripts\UnitPayloads", type + ".lua") }
            .Concat(new[] { "CoreMods", "Mods" }.Select(m => Path.Combine(t.Dcs, m, "aircraft")).Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories).Select(d => Path.Combine(d, "UnitPayloads", type + ".lua")))
            .FirstOrDefault(File.Exists);
        var list = new List<Payload>();
        foreach (var f in new[] { file, Path.Combine(Program.SavedGames, @"MissionEditor\UnitPayloads", type + ".lua") })
        {
            if (f == null || !File.Exists(f)) continue;
            var root = Lua.Parse(File.ReadAllText(f));
            foreach (var p in Lua.Arr<Dictionary<string, object?>>(root.Values.Select(v => Lua.Get(v, "payloads")).FirstOrDefault(v => v != null)))
                if (list.All(o => o.Name != Lua.Str(p, "name")))
                    list.Add(new Payload(Lua.Str(p, "name"),
                        Lua.Arr<object>(Lua.Get(p, "tasks")).OfType<double>().Select(d => (int)d).ToArray(),
                        Lua.Arr<Dictionary<string, object?>>(Lua.Get(p, "pylons")).Select(y => ((int)Lua.Num(y, "num"), Lua.Str(y, "CLSID"))).ToList()));
        }
        return list;
    }

    static void LoadHeights(Theater t, string png)
    {
        using var bmp = new Bitmap(png);
        t.HW = bmp.Width; t.HH = bmp.Height;
        var data = bmp.LockBits(new Rectangle(0, 0, t.HW, t.HH), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var raw = new byte[data.Stride * t.HH];
        Marshal.Copy(data.Scan0, raw, 0, raw.Length);
        bmp.UnlockBits(data);
        t.H = new float[t.HW * t.HH];
        t.Light = new float[t.HW * t.HH];
        for (int r = 0; r < t.HH; r++)
            for (int c = 0; c < t.HW; c++)
            {
                int o = r * data.Stride + c * 4;
                t.H[r * t.HW + c] = (float)(raw[o + 3] / 255.0 * t.HMax);
                t.Light[r * t.HW + c] = raw[o] + raw[o + 1] + raw[o + 2];
            }
    }
}
