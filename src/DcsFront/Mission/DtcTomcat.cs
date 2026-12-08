using System.Text.Json;
using System.Text.Json.Nodes;

namespace DcsFront;

/// DTC cartridge for the Tomcat: one cockpit, one file, written from the campaign
/// state (radios, MEZ threat rings, FLOT line, waypoint times).
static class DtcTomcat
{
    /// F-14B(U) (CoreMods/aircraft/F14/DTC): 12 navigation plans; waypoints {x, y, lat, lon, elev, name, spd, tot},
    /// lines {closed, points {x, y, lat, lon, elev}}. Limits per plan: 4 lines, 9 line points, 20 points in total.
    /// No terrain field (the editor writes none – without a base the own navigation data is kept).
    /// Plan 1 = route, plan 2 = front line; CMDS/JDAM/TIS stay on editor defaults.
    internal static string Write(Ctx x, string name)
    {
        var (w, f) = (x.W, x.F);
        double spd = Airframe.PerfOf(f.Type).Spd * 3.6;
        JsonObject Waypoint(string nm, double px, double pz)
        {
            var (lat, lon) = Geo.ToLL(px, pz);
            return new JsonObject
            {
                ["x"] = Math.Round(px), ["y"] = Math.Round(pz), ["lat"] = Math.Round(lat, 5), ["lon"] = Math.Round(lon, 5),
                ["elev"] = 0, ["name"] = nm, ["spd"] = Math.Round(spd), ["tot"] = "",
            };
        }
        var route = new JsonArray();
        foreach (var (nm, px, pz, _, _) in x.Wps.Skip(1).Take(20)) route.Add(Waypoint(nm, px, pz));
        if (x.Wps.Count - 1 > 20) x.Notes.Add("DTC: F-14B(U): more than 20 route points – only the first 20 in the cartridge");
        var front = new JsonArray();                                   // 2 lines of 9 points (20-point plan limit)
        var line = MissionTasks.Flot(w).Take(18).ToList();
        for (int k = 0; k < 2 && k * 9 < line.Count - 1; k++)
        {
            var seg = new JsonArray();
            foreach (var p in line.Skip(k * 9).Take(9))
            {
                var (lat, lon) = Geo.ToLL(p.X, p.Z);
                seg.Add(new JsonObject { ["x"] = Math.Round(p.X), ["y"] = Math.Round(p.Z), ["lat"] = Math.Round(lat, 5), ["lon"] = Math.Round(lon, 5), ["elev"] = 0 });
            }
            front.Add(new JsonObject { ["closed"] = false, ["points"] = seg });
        }
        var nav = new JsonArray();
        void Slot(string nm, JsonArray? wps, JsonArray? lines)
            => nav.Add(new JsonObject
            {
                ["name"] = nm, ["waypoints"] = wps ?? new JsonArray(), ["lines"] = lines ?? new JsonArray(),
                ["additional_points"] = new JsonArray(), ["route_as_line"] = false,
            });
        Slot("ROUTE", route, null);
        if (front.Count > 0) Slot("FRONT", null, front);
        while (nav.Count < 12) Slot("", null, null);
        var data = new JsonObject
        {
            ["name"] = name, ["type"] = "F-14BU", ["cartridge_name"] = "DEFAULT",
            ["NAV"] = nav,
        };
        x.Notes.Add($"F-14B(U) cartridge: {route.Count} route waypoints + front line as NAV plans – loaded at start.");
        return new JsonObject { ["data"] = data, ["name"] = name, ["type"] = "F-14BU" }
            .ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
