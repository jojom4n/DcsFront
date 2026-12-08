using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DcsFront;

static partial class Web
{
    static double acc;
    static DateTime skip;                       // "+1 h": scrub ahead at 1024× instead of jumping (the map stays smooth)

    /// Clock rate for clock and map: DCS mission 0 (Bridge drives it, the map computes at 1×), scrubbing 1024×, otherwise as chosen
    static double Rate(World w) => w.Mission != "" ? 0 : skip > w.Time ? 1024 : w.Speed;

    static void Clock()
    {
        var sw = Stopwatch.StartNew();
        double last = 0;
        while (true)
        {
            Thread.Sleep(100);
            double now = sw.Elapsed.TotalSeconds, dt = now - last;
            last = now;
            lock (L)
            {
                if (W == null) continue;
                double speed = Rate(W);                                  // during a DCS mission Bridge drives the clock (DCS time)
                acc += dt * speed;
                for (int n = 0; acc >= 60 && n < 300; n++) { War.Advance(W, W.Time.AddMinutes(1)); acc -= 60; }
                if (acc >= 60) acc = 0;
                if ((DateTime.UtcNow - lastSave).TotalSeconds > 60) Save();
            }
        }
    }
}
