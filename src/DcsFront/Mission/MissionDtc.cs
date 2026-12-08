using System.Text.Json.Nodes;

namespace DcsFront;

/// DTC cartridges: one file per cockpit (DtcHornet, DtcViper, DtcTomcat, DtcApache);
/// this file holds the dispatcher, the shared tables and the common timing. Adding a
/// cockpit = one new file plus one entry in Writers.
static class MissionDtc
{

    internal static readonly Dictionary<string, (string Text, string Code)> MezTypes = new()     // threat_type = code, text = name (MEZ_THRTS_defs.lua)
    {
        ["SA-2"] = ("SAM SA-2 'Guideline'", "2"), ["SA-3"] = ("SAM SA-3 'Goa'", "3"), ["SA-5"] = ("SAM SA-5 'Gammon'", "5"), ["SA-6"] = ("SAM SA-6 'Gainful'", "6"),
        ["SA-8"] = ("SAM SA-8 'Gecko'", "8"), ["SA-10"] = ("SAM SA-10 'Grumble'", "10"), ["SA-11"] = ("SAM SA-11 'Gadfly'", "11"), ["SA-13"] = ("SAM SA-13 'Gopher'", "13"),
        ["SA-15"] = ("SAM SA-15 'Gauntlet'", "15"), ["SA-19"] = ("SAM SA-19 'Grison'", "19"), ["Hawk"] = ("SAM Hawk", "HK"), ["Patriot"] = ("SAM Patriot", "P"), ["NASAMS"] = ("SAM NASAMS", "NS"),
    };

    /// Types with a native DTC in DCS (CoreMods/aircraft/<type>/DTC); no cartridge for the rest.
    public static readonly string[] DtcTypes = ["FA-18C_hornet", "F-16C_50", "F-14BU", "AH-64D_BLK_II"];

    /// F-16C THREAT_PTS: def_num = index in MPD/THREAT_PTS_defs.lua (1 = Custom).
    internal static readonly Dictionary<string, int> DefNum = new()
    {
        ["SA-2"] = 13, ["SA-3"] = 14, ["SA-5"] = 15, ["SA-6"] = 16, ["SA-8"] = 17, ["SA-9"] = 18, ["SA-10"] = 19, ["SA-11"] = 20,
        ["SA-13"] = 21, ["SA-15"] = 22, ["SA-19"] = 24, ["Hawk"] = 6, ["Patriot"] = 10, ["NASAMS"] = 9,
    };

    /// AH-64D TGT: symbol ids from NAV/Points.lua PointsID.TGT (2 = Generic AD).
    internal static readonly Dictionary<string, int> AhTgt = new()
    {
        ["SA-2"] = 4, ["SA-3"] = 5, ["SA-5"] = 7, ["SA-6"] = 8, ["SA-8"] = 10, ["SA-9"] = 11, ["SA-10"] = 12, ["SA-11"] = 13,
        ["SA-13"] = 15, ["SA-15"] = 17, ["SA-19"] = 20, ["Hawk"] = 24, ["Patriot"] = 43, ["NASAMS"] = 2,
    };

    /// cartridge name (file in the DTC folder, entry in unit.DTC)
    public static string DtcName() => "Campaign";

    /// Zulu offset of the map in hours: DCS mission time is local time, cartridge times are Zulu (me_managerDTC.lua, FA-18C-Guide p.123).
    /// Fixed time without DST: Caucasus +4 (since 2004), Gulf +4 (Gulf Standard Time), Syria +3 (since 10/2022). Unknown = 0 + note.
    internal static readonly Dictionary<string, int> DtcUtc = new() { ["Caucasus"] = 4, ["PersianGulf"] = 4, ["Syria"] = 3 };

    public static readonly string[] CmdsProgs = ["MAN_1", "MAN_2", "MAN_3", "MAN_4", "MAN_5", "MAN_6"];
    /// ALE-47 programmes (F/A-18C): own, otherwise standard. Per programme chaff, repetitions, interval s, flares.
    internal static Dictionary<string, double[]> Cmds(World w)
    {
        var own = w.KitOf("FA-18C_hornet").Cmds;
        return CmdsProgs.ToDictionary(p => p, p => own.TryGetValue(p, out var v) ? v : [1.0, 1, 1, 1]);
    }
    /// altitude warning baro/radar (ft): own, otherwise standard
    public static (int Baro, int Rdr) AltWarn(World w)
    {
        var k = w.KitOf("FA-18C_hornet");
        return (k.AltBaro >= 0 ? k.AltBaro : 2000, k.AltRdr >= 0 ? k.AltRdr : 500);
    }

    /// Cartridge built from scratch (native DCS DTC formats, CoreMods/aircraft/<type>/DTC) instead of patching the
    /// player's template (Saved Games\DCS\DTC): it is often missing or incomplete, and missing sections crashed the
    /// patch (symptom: empty cartridge). Common schema: { data: { … }, name, type }; sections left out keep the
    /// editor defaults (the cartridge is laid over the base).
    /// the cockpits we can write: type -> writer (adding one = a new file plus one line here)
    internal static readonly Dictionary<string, Func<Ctx, string, string>> Writers = new()
    {
        ["FA-18C_hornet"] = DtcHornet.Write,
        ["F-16C_50"] = DtcViper.Write,
        ["F-14BU"] = DtcTomcat.Write,
        ["AH-64D_BLK_II"] = DtcApache.Write,
    };

    internal static string? Dtc(Ctx x, string name) => Writers.TryGetValue(x.F.Type, out var wr) ? wr(x, name) : null;

    /// The map's Zulu offset in seconds (see DtcUtc).
    internal static int DtcOff(Ctx x)
    {
        if (!DtcUtc.TryGetValue(x.W.Th.Map.Id, out var off))
        { x.Notes.Add($"DTC: timezone of {x.W.Th.Map.Id} unknown – waypoint times local, not Zulu"); return 0; }
        return off * 3600;
    }

    /// Zulu seconds for a point: the cartridge clock is Zulu, the mission script runs on local time.
    internal static int DtcEta(Ctx x, DateTime t, int off)
    {
        double start = (x.T0 - x.T0.Date).TotalSeconds - off;           // mission start in Zulu (seconds, day rollover past 86400)
        return Math.Max(0, (int)Math.Round((t - x.T0.Date).TotalSeconds - off - Math.Floor(start / 86400) * 86400));
    }

    /// Frequency for channels without a name field (F-16C COMM): integer where whole (editor templates), else two
    /// decimals. Fractional MHz in the DTC is unconfirmed – the templates only show whole numbers.
    internal static JsonNode DtcFreq(double f) => f == Math.Floor(f) ? (long)f : Math.Round(f, 2);
}
