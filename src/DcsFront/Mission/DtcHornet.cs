using System.Text.Json;
using System.Text.Json.Nodes;

namespace DcsFront;

/// DTC cartridge for the Hornet: one cockpit, one file, written from the campaign
/// state (radios, MEZ threat rings, FLOT line, waypoint times).
static class DtcHornet
{
    internal static string Write(Ctx x, string name)
    {
        var (w, f) = (x.W, x.F);
        int off = MissionDtc.DtcOff(x);
        int Eta(DateTime t) => MissionDtc.DtcEta(x, t, off);
        var cut = new List<string>();
        JsonObject Channel(double freq, string chName)                  // < 88 MHz = FM (modulation 1), otherwise AM; name max. 5 characters
        {
            if (chName.Length > 5) { if (!cut.Contains(chName)) cut.Add(chName); chName = chName[..5]; }
            return new JsonObject { ["frequency"] = freq, ["modulation"] = freq < 88 ? 1 : 0, ["name"] = chName };
        }
        JsonObject Radio(int k)
        {
            var ch = MissionComms.Comm(w, f, k);
            var t = new JsonObject { ["Guard"] = false };
            for (int i = 1; i <= 20; i++) t[$"Channel_{i}"] = Channel(ch[i - 1].F, ch[i - 1].N);
            t["Channel_G"] = Channel(243.0, "GUARD"); t["Channel_M"] = Channel(305.0, "MAN"); t["Channel_C"] = Channel(30.0, "CUE"); t["Channel_S"] = Channel(156.05, "MAR");
            return t;
        }
        // WYPT: WP 0 = start/climb (aircraft is there), editor limit 59; all points on route 1, ETA in Zulu
        var wps = x.Wps.Skip(1).Take(59).ToList();
        if (x.Wps.Count - 1 > 59) x.Notes.Add("DTC: more than 59 waypoints – only the first 59 in the cartridge");
        double spd = Airframe.PerfOf(f.Type).Spd * 3.6;                      // km/h, DTC unit
        var tw = f.Route.FirstOrDefault(r => r.Kind == "target");
        var lw = f.Route.LastOrDefault(r => r.Kind == "land");
        var pts = new JsonArray(); var route = new JsonObject();
        for (int i = 0; i < wps.Count; i++)
        {
            var (nm, px, pz, alt, t) = wps[i];
            var a = Math.Round(Math.Clamp(alt, -609.6, 7620));          // WYPT_NAV.lua: -2000 to 25000 ft
            pts.Add(new JsonObject
            {
                ["wypt_num"] = i + 1, ["id"] = $"STPT{i + 1}", ["text_note"] = "", ["note"] = nm,
                ["x"] = Math.Round(px), ["y"] = Math.Round(pz), ["alt"] = a, ["altitudeType"] = 1, ["velocityType"] = 3,
                ["R1"] = true, ["R2"] = false, ["R3"] = false, ["R1_order"] = i + 1,
                ["isOA"] = false, ["idOA"] = $"OA{i + 1}", ["idOA_Line"] = $"OA{i + 1}Line",
                ["OA_X"] = 0, ["OA_Y"] = 0, ["OA_Alt"] = 0, ["OA_Bearing"] = 0, ["OA_Bearing_Units"] = 1,
                ["OA_Range"] = 0, ["OA_Range_Units"] = 1, ["OA_DeltaX"] = 0, ["OA_DeltaY"] = 0, ["OA_Elevation_Units"] = 1,
            });
            route[$"STPT{i + 1}"] = new JsonObject
            {
                ["route_num"] = 1, ["wypt_num"] = i + 1, ["alt"] = a, ["altitudeType"] = 1,
                ["speed"] = Math.Round(spd), ["ETA"] = Eta(t), ["FIX_Time"] = true,
                ["TGT"] = tw != null && px == tw.X && pz == tw.Z,
            };
        }
        var tacan = new JsonObject { ["Mode"] = 1, ["Channel"] = 1, ["ChannelMode"] = 1, ["OnOff"] = false };
        if (System.Text.RegularExpressions.Regex.Match(MissionComms.TacanOf(w, f), @"^(\d+)([XY])$") is { Success: true } tc)
            tacan = new JsonObject { ["Mode"] = 1, ["Channel"] = int.Parse(tc.Groups[1].Value), ["ChannelMode"] = tc.Groups[2].Value == "X" ? 1 : 2, ["OnOff"] = true };
        int home = 59;                                                  // home waypoint: the landing point, otherwise 59 (inactive)
        if (lw != null) for (int i = 0; i < wps.Count; i++) if (wps[i].X == lw.X && wps[i].Z == lw.Z) home = i + 1;
        var (baro, rdr) = MissionDtc.AltWarn(w);
        var wypt = new JsonObject
        {
            ["NAV_PTS"] = pts,
            ["NAV_ROUTE"] = new JsonArray(route, new JsonArray(), new JsonArray()),
            ["NAV_SETTINGS"] = new JsonObject
            {
                ["TACAN"] = tacan,
                ["ICLS"] = new JsonObject { ["Channel"] = 1, ["OnOff"] = false },
                ["ACLS"] = new JsonObject { ["Frequency"] = 225.0, ["OnOff"] = false },
                ["AA_Waypoint"] = new JsonObject { ["AA_WP_Number"] = 59, ["AA_WP_Enabled"] = false },
                ["Home_Waypoint"] = new JsonObject { ["FPAS_HOME_WP"] = home },
                ["Altitude_Warning"] = new JsonObject { ["Warn_Alt_Rdr"] = rdr, ["Warn_Alt_Baro"] = baro },
            },
            ["terrain"] = w.Th.Map.Id,
            ["mirror_NAV_PTS"] = false,
        };
        // TCN: TACAN stations (editor limit 10): carrier, home and landing place, then the nearest of the map
        var tcn = new JsonArray();
        void Tcn(JsonObject s) { if (tcn.Cast<JsonObject?>().All(o => (string?)o?["display_name"] != (string?)s["display_name"])) tcn.Add(s); }
        if (x.Cv > 0 && tcn.Count < 10 && w.Objs.FirstOrDefault(o => o.Kind == OK.Airbase && o.BaseId < 0) is { } cv && Scenario.Carriers.TryGetValue(cv.Sys, out var cn))
            Tcn(new JsonObject { ["callsign"] = cn.Cs, ["channel"] = cn.Tacan, ["modeChannel"] = "X", ["display_name"] = $"{cn.Name}_P1", ["elevation"] = 0,
                ["unitId"] = x.Cv, ["unitPointNum"] = 1, ["x"] = Math.Round(cv.X), ["y"] = Math.Round(cv.Z) });
        void Ground(string bname)
        {
            if (tcn.Count >= 10 || !w.Th.Map.Tacans.TryGetValue(bname, out var c) || !int.TryParse(c[..^1], out var ch)
                || w.Th.Bases.FirstOrDefault(b => b.Name == bname) is not { } b) return;
            Tcn(new JsonObject { ["callsign"] = bname, ["channel"] = ch, ["display_name"] = bname, ["elevation"] = Math.Round(b.Elev), ["x"] = Math.Round(b.X), ["y"] = Math.Round(b.Z) });
        }
        var homeName = MissionAir.Home(w, f).Name;
        Ground(homeName);
        if (lw != null) Ground(MissionEnv.BaseAt(w, lw.X, lw.Z).Name);
        var landName = lw != null ? MissionEnv.BaseAt(w, lw.X, lw.Z).Name : "";
        foreach (var b in w.Th.Map.Tacans.Keys
            .Select(n => w.Th.Bases.FirstOrDefault(b => b.Name == n))
            .Where(b => b != null && b.Name != homeName && b.Name != landName)
            .Cast<Base>().OrderBy(b => MissionTasks.RouteDist(x, b.X, b.Z)))
        { Ground(b.Name); if (tcn.Count >= 10) break; }
        if (tcn.Count >= 10) x.Notes.Add("DTC: 10 TACAN stations – editor limit reached");
        // SA: threat rings + front line (as before), plus the editor boilerplate sections
        var know = w.Intel(f.Side);
        var mez = new JsonArray();
        foreach (var o in w.Objs.Where(o => o.Side == f.Side.Enemy() && o.Kind == OK.Sam && o.Health > 0.3 && know.ContainsKey($"O{o.Id}"))
            .OrderBy(o => MissionTasks.RouteDist(x, know[$"O{o.Id}"].X, know[$"O{o.Id}"].Z)).Take(40))
        {
            var (text, type) = MissionDtc.MezTypes.GetValueOrDefault(o.Sys, (o.Sys, o.Sys.Replace("SA-", "")));
            int n = mez.Count + 1;
            mez.Add(new JsonObject { ["id"] = $"MEZ_THRTS_{n}", ["num"] = n, ["x"] = Math.Round(know[$"O{o.Id}"].X), ["y"] = Math.Round(know[$"O{o.Id}"].Z),
                ["text"] = text, ["threat_type"] = type, ["threat_ring_radius"] = Math.Round(o.Range / Geo.NM, 1), ["threat_level"] = 1 });
        }
        var flot = new JsonArray();
        var line = MissionTasks.Flot(w);
        for (int k = 0; k < 3 && k * 6 < line.Count - 1; k++)           // max. 3 lines of 7 points, joined to each other
            flot.Add(new JsonObject
            {
                ["id"] = $"FLOT_{k + 1}", ["num"] = k + 1, ["note"] = "",
                ["points"] = new JsonArray(line.Skip(k * 6).Take(7).Select((p, i) => (JsonNode)new JsonObject { ["id"] = $"FLOT_{k + 1}_PT_{i + 1}", ["x"] = Math.Round(p.X), ["y"] = Math.Round(p.Z) }).ToArray()),
            });
        JsonObject Dcltr() => new() { ["Bullseye_TDC_Info"] = true, ["Waypoint_Info"] = true, ["Compase_Rose"] = true, ["Ground_Speed"] = true,   // fresh nodes: JsonNode has only one parent
            ["Countermeasure_Inventory"] = true, ["SEQ"] = true, ["CAP"] = true, ["CORR"] = true, ["FAOR"] = true, ["FLOT"] = true, ["MEZ_Names"] = true, ["MEZ_Rings"] = true };
        var sa = new JsonObject
        {
            ["CAP_PTS"] = new JsonArray(), ["CORRIDORS"] = new JsonArray(),
            ["FAOR_FLOT"] = new JsonObject { ["FAOR"] = new JsonArray(), ["FLOT"] = flot },
            ["MEZ_THRTS"] = mez,
            ["SETTINGS"] = new JsonObject
            {
                ["SENSORS_SETTINGS"] = new JsonObject { ["RWR_Symbols"] = 1, ["FRIEND_Symbols"] = 3, ["PPLI_tracks"] = true, ["FF_tracks"] = true, ["SURV_tracks"] = true, ["UNK_tracks"] = true },
                ["DCLTR_SETTINGS"] = new JsonObject { ["MREJ1"] = Dcltr(), ["MREJ2"] = Dcltr() },
            },
            ["Default_CAP_Point"] = 1, ["Default_CORRIDORS_Point"] = 1, ["Default_FAOR_Line"] = 1, ["Default_FLOT_Line"] = 1, ["Default_MEZ_THRTS_Level"] = 1,
            ["mirror_MEZ_THRTS"] = false,
        };
        var progs = new JsonObject();
        foreach (var (p, v) in MissionDtc.Cmds(w))
            progs[p] = new JsonObject
            {
                ["Chaff"] = new JsonObject { ["Quantity"] = v[0], ["Repeat"] = v[1], ["Interval"] = v[2] },
                ["Flare"] = new JsonObject { ["Quantity"] = v[3] },
                ["Other1"] = new JsonObject { ["Quantity"] = 0 },
                ["Other2"] = new JsonObject { ["Quantity"] = 0 },
            };
        var data = new JsonObject
        {
            ["name"] = name, ["type"] = "FA-18C_hornet", ["terrain"] = w.Th.Map.Id,
            ["TCN"] = tcn,
            ["COMM"] = new JsonObject { ["COMM1"] = Radio(1), ["COMM2"] = Radio(2), ["mirror_COMM1"] = false, ["mirror_COMM2"] = false },
            ["WYPT"] = wypt, ["SA"] = sa,
            ["ALR67"] = new JsonObject { ["CMDS"] = new JsonObject { ["CMDSProgramSettings"] = progs, ["delay_between_programs"] = 0 } },
            ["GPS_WYPT"] = new JsonArray(),
        };
        if (cut.Count > 0) x.Notes.Add($"DTC: radio channel names limited to 5 chars – truncated: {string.Join(", ", cut)}");
        x.Notes.Add($"F/A-18C cartridge: radio 1–20, ALE-47 programs, altitude warning, TACAN, {tcn.Count} stations, {mez.Count} threat rings, FLOT – loaded at start.");
        return new JsonObject { ["data"] = data, ["name"] = name, ["type"] = "FA-18C_hornet" }
            .ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
