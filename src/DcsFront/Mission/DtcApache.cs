using System.Text.Json;
using System.Text.Json.Nodes;

namespace DcsFront;

/// DTC cartridge for the Apache: one cockpit, one file, written from the campaign
/// state (radios, MEZ threat rings, FLOT line, waypoint times).
static class DtcApache
{
    /// AH-64D (CoreMods/aircraft/AH-64D/DTC): NAV.Mission_1 with Routes (route ALPHA), Lines (FLOT, type_num 4, 2..4
    /// line points) and Points: CTRLM (own forces, C51..; ids from Points.lua: 14/29/23/24/12, FARP 68) and TGT
    /// (enemy air defence, T01..; symbol ids see MissionDtc.AhTgt, 2 = generic). WPTHZ, ADF, radios/presets stay on editor
    /// defaults (cockpit frequencies come from the unit's radio table).
    internal static string Write(Ctx x, string name)
    {
        var (w, f) = (x.W, x.F);
        var line = MissionTasks.Flot(w);
        double FrontDist(double px, double pz) =>
            line.Count > 0 ? line.Min(p => Geo.Dist(px, pz, p.X, p.Z)) : double.MaxValue;
        // route ALPHA (mission 1), max 20 points; point shape as in the Points.lua default {alt, id, note, num, text, x, y}
        var wps = x.Wps.Skip(1).Take(20).ToList();
        if (x.Wps.Count - 1 > 20) x.Notes.Add("DTC: AH-64D: more than 20 route points – only the first 20 in the cartridge");
        var rp = new JsonArray();
        for (int i = 0; i < wps.Count; i++)
        {
            var (nm, px, pz, alt, _) = wps[i];
            rp.Add(new JsonObject
            {
                ["num"] = i + 1, ["id"] = 1, ["x"] = Math.Round(px), ["y"] = Math.Round(pz),
                ["alt"] = Math.Round(Math.Clamp(alt, -609.6, 7620)), ["note"] = nm, ["text"] = "",
            });
        }
        var routeNames = new[] { "ALPHA", "BRAVO", "DELTA", "ECHO ", "HOTEL", "INDIA", "LIMA ", "OSCAR", "ROMEO", "TANGO" };
        var routes = new JsonArray();
        for (int i = 0; i < 10; i++) routes.Add(new JsonObject { ["isEnabled"] = i == 0, ["Name"] = routeNames[i], ["POINTS"] = i == 0 ? rp : new JsonArray() });
        // CTRLM: own airfields (FARP) + own ground units near the front (friendly-fire warning), max 49
        var cp = new JsonArray();
        void AddCtrlm(double px, double pz, int id, string note, string text)
        {
            if (cp.Count >= 49) return;
            cp.Add(new JsonObject
            {
                ["num"] = 51 + cp.Count, ["id"] = id, ["x"] = Math.Round(px), ["y"] = Math.Round(pz), ["alt"] = 0,
                ["note"] = note.Length > 40 ? note[..40] : note, ["text"] = text,
            });
        }
        int fn = 0;
        foreach (var b in w.Th.Bases
                 .Where(b => w.Objs.Any(o => o.Kind == OK.Airbase && o.BaseId == b.Id && o.Side == f.Side && o.Health > 0.3))
                 .OrderBy(b => FrontDist(b.X, b.Z)))
            AddCtrlm(b.X, b.Z, 68, b.Name, $"F{++fn:00}");
        foreach (var u in w.Units.Where(u => u.Side == f.Side && FrontDist(u.X, u.Z) < 10000)
                 .OrderBy(u => FrontDist(u.X, u.Z)))
        {
            string cls = u.Kind switch { UK.Armor => "ARMOR", UK.Mech => "MECH", UK.Art => "ARTY", UK.Shorad => "AD", _ => "UNIT" };
            AddCtrlm(u.X, u.Z, u.Kind switch { UK.Armor => 14, UK.Mech => 29, UK.Art => 23, UK.Shorad => 12, _ => 24 }, $"{cls} {u.Name}", u.Veh.ToString());
        }
        // TGT: enemy air defence (intel), max 25 (T26..T50 stay free for the crew's TADS targets)
        var know = w.Intel(f.Side);
        var tp = new JsonArray();
        foreach (var o in w.Objs.Where(o => o.Side == f.Side.Enemy() && o.Kind == OK.Sam && o.Health > 0.3 && know.ContainsKey($"O{o.Id}"))
                 .OrderBy(o => MissionTasks.RouteDist(x, know[$"O{o.Id}"].X, know[$"O{o.Id}"].Z)).Take(25))
            tp.Add(new JsonObject
            {
                ["num"] = tp.Count + 1, ["id"] = MissionDtc.AhTgt.GetValueOrDefault(o.Sys, 2),
                ["x"] = Math.Round(know[$"O{o.Id}"].X), ["y"] = Math.Round(know[$"O{o.Id}"].Z), ["alt"] = 0,
                ["note"] = o.Sys, ["text"] = $"T{tp.Count + 1:00}",
            });
        // Lines: front as FLOT (type_num 4), 15 lines of 2..4 points
        var lines = new JsonArray();
        for (int k = 0; k < 15 && k * 4 < line.Count - 1; k++)
            lines.Add(new JsonObject
            {
                ["note"] = "FRONT", ["text"] = "", ["type_num"] = 4,
                ["vertices"] = new JsonArray(line.Skip(k * 4).Take(4).Select(p => (JsonNode)new JsonObject { ["x"] = Math.Round(p.X), ["y"] = Math.Round(p.Z) }).ToArray()),
            });
        var data = new JsonObject
        {
            ["name"] = name, ["type"] = "AH-64D_BLK_II", ["terrain"] = w.Th.Map.Id,
            ["NAV"] = new JsonObject
            {
                ["MissionFile"] = 1,
                ["Mission_1"] = new JsonObject
                {
                    ["Routes"] = routes,
                    ["Points"] = new JsonObject
                    {
                        ["CTRLM"] = new JsonObject { ["isEnabled"] = true, ["POINTS"] = cp },
                        ["TGT"] = new JsonObject { ["isEnabled"] = true, ["POINTS"] = tp },
                        ["WPTHZ"] = new JsonObject { ["isEnabled"] = true, ["POINTS"] = new JsonArray() },
                    },
                    ["Lines"] = lines,
                },
            },
        };
        x.Notes.Add($"AH-64D cartridge: {wps.Count} route points (ALPHA), {cp.Count} control measures, {tp.Count} threats, front line – loaded at start.");
        return new JsonObject { ["data"] = data, ["name"] = name, ["type"] = "AH-64D_BLK_II" }
            .ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
