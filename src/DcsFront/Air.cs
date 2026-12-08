using System.Text.RegularExpressions;

namespace DcsFront;

/// Air war: ATO planning (packages, routes around threats, timing), execution and battle resolution outside of DCS.
static class Air
{
    internal const string MR = "CAP,Escort,Sweep,Strike,SEAD,CAS,BAI,Interdiction,OCA", FTR = "CAP,Escort,Sweep", FS = "CAP,Escort,Sweep,Strike", STK = "Strike,Interdiction,OCA,BAI",
        ATK = "CAS,BAI,Interdiction", CB = "CAS,BAI", FA = "CAP,Escort,Strike,SEAD,CAS,BAI,Interdiction", TR = "Transport";
    /// Helicopters do not get over mountains above their service ceiling (Caucasus main ridge): direct way from the place to the target.
    internal static bool Reach(World w, Sqn q, P tgt)
    {
        if (!Airframe.Helo(q.Type)) return true;
        var b = new P(Stations.BaseOf(w, q).X, Stations.BaseOf(w, q).Z);
        int k = (int)(Geo.Dist(b, tgt) / 2000) + 1;                      // gapless: every 2 km, radius 2 km
        for (int i = 0; i <= k; i++) { var p = Geo.Lerp(b, tgt, i / (double)k); if (w.Th.Peak(p.X, p.Z, 2000) + 150 > Airframe.PerfOf(q.Type).Ceil) return false; }
        return true;
    }

}
