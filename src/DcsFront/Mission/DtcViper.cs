using System.Text.Json;
using System.Text.Json.Nodes;

namespace DcsFront;

/// DTC cartridge for the Viper: one cockpit, one file, written from the campaign
/// state (radios, MEZ threat rings, FLOT line, waypoint times).
static class DtcViper
{
    /// F-16C (CoreMods/aircraft/F-16C/DTC): COMM1 = UHF, COMM2 = VHF (20 channels each, {freq, modulation} only, no name
    /// field – the cockpit frequencies come from the unit's radio table anyway), MPD with NAV_PTS (route ≤20, TOS + speed
    /// on the point, no route table), GEO_LINES (front, L1, points 31..55), THREAT_PTS (≤15, steerpoints 56..70), DEST
    /// (≤19, 81..99, 3-char labels). CMDS/ROE/VIPVRP/ELINT stay on editor defaults.
    internal static string Write(Ctx x, string name)
    {
        var (w, f) = (x.W, x.F);
        int off = MissionDtc.DtcOff(x);
        double spd = Airframe.PerfOf(f.Type).Spd * 3.6;
        var tw = f.Route.FirstOrDefault(r => r.Kind == "target");
        // NAV_PTS: WP 0 = start, editor limit 20 route points (auto-sequence); TOS in Zulu, speed inline
        var wps = x.Wps.Skip(1).Take(20).ToList();
        if (x.Wps.Count - 1 > 20) x.Notes.Add("DTC: F-16C: more than 20 route points – only the first 20 in the cartridge");
        var pts = new JsonArray();
        for (int i = 0; i < wps.Count; i++)
        {
            var (nm, px, pz, alt, t) = wps[i];
            var a = Math.Round(Math.Clamp(alt, -609.6, 7620));
            pts.Add(new JsonObject
            {
                ["number"] = i + 1, ["id"] = $"STPT{i + 1}", ["type"] = tw != null && px == tw.X && pz == tw.Z ? "TGT" : "STPT",
                ["note"] = nm, ["x"] = Math.Round(px), ["y"] = Math.Round(pz), ["alt"] = a, ["altitudeType"] = 1,
                ["R1"] = true, ["R2"] = false, ["R3"] = false,
                ["speed"] = Math.Round(spd), ["velocityType"] = 3,
                ["TOS"] = MissionDtc.DtcEta(x, t, off), ["isTOSEnabled"] = true, ["FIX_Time"] = false,
                ["routeAltitude"] = 2000,
                ["isOAP_1"] = false, ["idOA1"] = $"OA1{i + 1}", ["idOA1_Line"] = $"OA1{i + 1}Line",
                ["OAP_1_Alt"] = 0, ["OAP_1_Bearing"] = 0, ["OAP_1_Range"] = 0, ["OAP_1_X"] = 0, ["OAP_1_Y"] = 0, ["OAP_1_DeltaX"] = 0, ["OAP_1_DeltaY"] = 0,
                ["isOAP_2"] = false, ["idOA2"] = $"OA2{i + 1}", ["idOA2_Line"] = $"OA2{i + 1}Line",
                ["OAP_2_Alt"] = 0, ["OAP_2_Bearing"] = 0, ["OAP_2_Range"] = 0, ["OAP_2_X"] = 0, ["OAP_2_Y"] = 0, ["OAP_2_DeltaX"] = 0, ["OAP_2_DeltaY"] = 0,
            });
        }
        // GEO_LINES: front on line 1 (points 31..55, max 25)
        var glines = new JsonArray();
        var front = MissionTasks.Flot(w).Take(25).ToList();
        for (int i = 0; i < front.Count; i++)
            glines.Add(new JsonObject
            {
                ["number"] = i + 1, ["id"] = $"GEO_LINES{31 + i}", ["L1"] = true, ["L2"] = false, ["L3"] = false, ["L4"] = false,
                ["note"] = "FRONT", ["alt"] = 0, ["x"] = Math.Round(front[i].X), ["y"] = Math.Round(front[i].Z),
            });
        // THREAT_PTS: SAM sites with rings (steerpoints 56..70, max 15), def_num per THREAT_PTS_defs
        var know = w.Intel(f.Side);
        var th = new JsonArray(); int n = 0;
        foreach (var o in w.Objs.Where(o => o.Side == f.Side.Enemy() && o.Kind == OK.Sam && o.Health > 0.3 && know.ContainsKey($"O{o.Id}"))
            .OrderBy(o => MissionTasks.RouteDist(x, know[$"O{o.Id}"].X, know[$"O{o.Id}"].Z)))
        {
            if (n >= 15) { x.Notes.Add("DTC: F-16C: more than 15 SAM threats – only the nearest 15 in the cartridge"); break; }
            n++;
            var (text, _) = MissionDtc.MezTypes.GetValueOrDefault(o.Sys, (o.Sys, ""));
            th.Add(new JsonObject
            {
                ["number"] = n, ["id"] = $"THREAT_PTS{55 + n}",
                ["x"] = Math.Round(know[$"O{o.Id}"].X), ["y"] = Math.Round(know[$"O{o.Id}"].Z),
                ["threatName"] = text, ["def_num"] = MissionDtc.DefNum.GetValueOrDefault(o.Sys, 1), ["radius"] = Math.Round(o.Range),
                ["alt"] = o.MaxAlt > 0 ? Math.Round(o.MaxAlt) : 9144, ["elev"] = 0, ["text"] = o.Sys, ["ring"] = true,
            });
        }
        // DEST: own landing fields (home first, then by distance to the target) + the hostile target field, labels ≤3 chars
        P? refp = null;
        if (tw is { } tgt) refp = new P(tgt.X, tgt.Z);
        else if (x.Wps.Count > 0) refp = new P(x.Wps[^1].X, x.Wps[^1].Z);
        var dest = new JsonArray(); var taken = new HashSet<string>(); int d = 0;
        void AddDest(Base b)
        {
            if (d >= 19 || taken.Contains(b.Name)) return;
            var base3 = new string(b.Name.ToUpper().Where(char.IsLetterOrDigit).Take(3).ToArray());
            if (base3.Length == 0) base3 = "DST";
            var label = base3;
            for (int s = 2; taken.Contains(label) && s < 100; s++) label = base3[..Math.Max(0, 3 - s.ToString().Length)] + s;
            taken.Add(b.Name); taken.Add(label);
            dest.Add(new JsonObject
            {
                ["number"] = ++d, ["id"] = $"DEST{80 + d}", ["x"] = Math.Round(b.X), ["y"] = Math.Round(b.Z), ["alt"] = 0,
                ["text"] = label, ["note"] = b.Name,
            });
        }
        if (w.Objs.FirstOrDefault(o => o.Kind == OK.Airbase && o.BaseId == MissionAir.Home(w, f).Id && o.Side == f.Side && o.P("Runway") >= 0.7) is { } homeObj
            && w.Th.Bases.FirstOrDefault(b => b.Id == homeObj.BaseId) is { } homeB) AddDest(homeB);
        double DestDist(Obj o) => refp is { } rp ? Geo.Dist(o.X, o.Z, rp.X, rp.Z) : 0;
        if (tw != null && refp is not null)
        {
            var hostile = w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == f.Side.Enemy() && o.P("Runway") >= 0.7)
                .FirstOrDefault(o => DestDist(o) <= 10 * Geo.NM);
            if (hostile != null && w.Th.Bases.FirstOrDefault(b => b.Id == hostile.BaseId) is { } hb) AddDest(hb);
        }
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == f.Side && o.P("Runway") >= 0.7)
            .OrderBy(DestDist))
            if (w.Th.Bases.FirstOrDefault(b => b.Id == o.BaseId) is { } b) { AddDest(b); if (d >= 19) break; }
        JsonObject Vcomm(int k)
        {
            var ch = MissionComms.Comm(w, f, k);
            var t = new JsonObject();
            for (int i = 1; i <= 20; i++) t[$"Channel_{i}"] = new JsonObject { ["freq"] = MissionDtc.DtcFreq(ch[i - 1].F), ["modulation"] = 1 };
            return t;
        }
        var data = new JsonObject
        {
            ["name"] = name, ["type"] = "F-16C_50", ["terrain"] = w.Th.Map.Id,
            ["COMM"] = new JsonObject { ["COMM1"] = Vcomm(1), ["COMM2"] = Vcomm(2), ["mirror_COMM1"] = false, ["mirror_COMM2"] = false },
            ["MPD"] = new JsonObject
            {
                ["terrain"] = w.Th.Map.Id,
                ["mirror_NAV_PTS"] = false, ["NAV_PTS"] = pts,
                ["mirror_GEO_LINES"] = false, ["GEO_LINES"] = glines,
                ["mirror_THREAT_PTS"] = false, ["THREAT_PTS"] = th,
                ["mirror_DEST"] = false, ["DEST"] = dest,
            },
        };
        x.Notes.Add($"F-16C cartridge: UHF/VHF radios (20 ch each), {wps.Count} route points with TOS, front line, {th.Count} threat rings, {dest.Count} destinations – loaded at start.");
        return new JsonObject { ["data"] = data, ["name"] = name, ["type"] = "F-16C_50" }
            .ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
