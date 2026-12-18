using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;


namespace DcsFront;

/// Kneeboard and briefing: text pages, target page, threat map.
static class MissionBrief
{

    // ---------- briefing and kneeboard ----------

    internal static (string Brief, string Task, List<string> Card, List<string> Data, List<string> Lineup) Brief(Ctx x, string start, Base home)
    {
        var (w, f) = (x.W, x.F);
        var pkg = w.Pkgs.FirstOrDefault(p => p.Id == f.Pkg);
        var mates = w.Flights.Where(o => o.Pkg == f.Pkg && o != f).ToList();
        var core = mates.Append(f).FirstOrDefault(o => Loadout.Attack.Contains(o.Task)) ?? f;
        var b = new List<string> { $"{w.Name} campaign, {x.T0:dd.MM.yyyy HH:mm}", "", "SITUATION" };
        foreach (var ax in w.Axes)
            b.Add(FrontGeo.Front(w, ax) is var (r, bl) ? $"{ax.Name}: Front {w.Nodes[r].Name} (Red) – {w.Nodes[bl].Name} (Blue)" : $"{ax.Name}: broken through");
        foreach (var g in w.Goals)                                          // what the campaign is about (declaration)
        {
            string what = g.Kind + (g.Target.Length > 0 ? " " + g.Target : "") + (g.Kind == "hold" ? $" to day {w.DeadlineDays}" : ""),
                   state = GroundWar.Met(w, g) ? "achieved" : "open";
            b.Add($"Objective ({g.For.Label()}): {state} - {what}");
        }
        b.AddRange(w.Events.Where(e => (e.Side == f.Side || e.Side == Side.None) && e.Kind is "front" or "supply" && e.T > x.T0.AddHours(-12)).TakeLast(6).Select(e => $"{e.T:HH:mm} {e.Text}"));
        b.Add("");
        b.Add("FRAG ORDER");
        foreach (var m in x.Mine) { b.Add((x.Mine.Count > 1 ? m.Callsign + ": " : "") + (w.Pkgs.FirstOrDefault(p => p.Id == m.Pkg)?.Label ?? m.Task)); b.Add(m.Why); }

        var wx = w.Wx;
        var threats = ThreatModel.Threats(w, f.Side, 3000).Where(t => x.Wps.Zip(x.Wps.Skip(1)).Any(s => Geo.SegDist(new P(t.X, t.Z), new P(s.First.X, s.First.Z), new P(s.Second.X, s.Second.Z)) < t.R + 10000)).Select(t => t.Name).Distinct().ToList();
        var awacs = x.Ai.Where(o => o.Side == f.Side && o.Task == "AWACS").Select(o => $"{o.Callsign} {o.Freq:0.0}");
        var tankers = x.Ai.Where(o => o.Side == f.Side && o.Task == "Tanker").Select(o => $"{o.Callsign} {o.Freq:0.0} TACAN {o.Tacan}X").Distinct();
        var c = new List<string>
        {
            "MISSION",
            $"{f.Callsign} – {f.Task} – {f.Alive}× {f.Type}",
            $"Package: {(pkg is null ? "-" : $"{pkg.Code} {pkg.Task}")}",
            "",
            "TARGET",
            $"Target:  {(pkg?.Name.Length > 0 ? pkg.Name : "-")}",
            "",
            "TAKEOFF / TOT / LAND",
            $"Takeoff {f.Takeoff:HH:mm} ({start}) {home.Name}   TOT {f.Tot:HH:mm}   Land {f.Land:HH:mm}",
            "",
            "ORDNANCE",
            $"Load:    {(f.Load == "" ? "-" : f.Load)}",
            $"Chaff / flares / gun: {MissionAir.Ammo(w, f)}{(MissionComms.TacanOf(w, f) is { Length: > 0 } tcn ? "   TACAN " + tcn : "")}",
            "",
            "SUPPORT",
            $"AWACS: {(awacs.Any() ? string.Join(", ", awacs) : "none scheduled")}",
            $"Tanker: {(tankers.Any() ? string.Join(", ", tankers) : "none scheduled")}",
            "",
            "COMMS  Ch  Freq    Name (radio 2 only where different)",
        };
        if (MissionComms.JtacOf(w, f) is { } jt)
            c.Insert(c.Count - 2, $"JTAC:   {jt.Cs} {MissionComms.JtacF:0.0} AM, laser {MissionComms.Laser}, {Geo.Mgrs(jt.Pos.X, jt.Pos.Z)}" + (f.Side == Side.Blue ? $" · FAC(A) {jt.Faca} (MQ-9) over the target" : ""));
        var c1 = MissionComms.Comm(w, f, 1); var c2 = MissionComms.Comm(w, f, 2);
        for (int i = 0; i < 20; i += 2)
            c.Add(string.Join("  ", new[] { i, i + 1 }.Select(k => $"{k + 1,2} {c1[k].F,7:0.000} {c1[k].N,-14}{(c2[k] != c1[k] ? $"| {c2[k].F:0.000} {c2[k].N} " : "")}")));
        c.Add("");
        c.Add("Data card, lineup card and target sheet: next kneeboard pages.");
        c.Add("");
        c.Add("THREATS");
        c.Add(threats.Count > 0 ? "⚠ Known air defenses near route: " + string.Join(", ", threats) : "No known air defenses near route.");
        c.Add("");
        c.Add("WEATHER");
        c.Add($"Wind {wx.WindDir:000}°/{wx.Wind / Geo.Kt:0} kt, clouds {wx.Cloud:P0} base {wx.Base / Geo.Ft:0} ft{(wx.Rain ? ", rain" : "")}, visibility {wx.Vis / 1000:0} km");
        c.Add($"QNH {wx.Qnh * 1.33322:0} hPa / {wx.Qnh / 25.4:0.00} inHg, {wx.Temp:0} °C");
        c.Add("");
        c.Add("REPORTING");
        c.Add("Results are reported back to the campaign automatically.");

        // navigation card (BMS): control points with course, distance, height, groundspeed, time, coordinates
        var d = new List<string> { $"DATA CARD – {f.Callsign} ({f.Alive}× {f.Type})", "", "STPT Name          HDG  DIST  ALT ft  GS kt  TIME   Coordinates" };
        double total = 0;
        for (int i = 0; i < x.Wps.Count; i++)
        {
            var p = x.Wps[i];
            string leg = "   –     –";
            string gs = "     –";
            if (i > 0)
            {
                var q = x.Wps[i - 1]; double dm = Geo.Dist(q.X, q.Z, p.X, p.Z), sec = (p.T - q.T).TotalSeconds;
                total += dm;
                leg = $"{Geo.Brg(new P(q.X, q.Z), new P(p.X, p.Z)),4:000}  {dm / Geo.NM,4:0}";
                gs = sec > 0 ? $"{dm / sec / Geo.Kt,6:0}" : gs;
            }
            d.Add($"{i,3}  {Cut(p.Name, 12),-12} {leg} {p.Alt / Geo.Ft,7:0} {gs}  {p.T:HH:mm}  {Geo.LLText(p.X, p.Z)}");
        }
        d.Add($"Total {total / Geo.NM:0} NM, {(x.Wps[^1].T - x.Wps[0].T):h\\:mm} h · headings true (grid)");
        if (f.Route.FirstOrDefault(r => r.Kind == "target") is { } tw)
        {
            d.Add("");
            d.Add($"TARGET {Stations.TargetName(w, f.TargetKind, f.Target)}{AirCombat.AimText(w, f)}");
            d.Add($"  {Geo.LLText(tw.X, tw.Z)} · MGRS {Geo.Mgrs(tw.X, tw.Z)} · elev {w.Th.Height(tw.X, tw.Z) / Geo.Ft:0} ft");
        }
        d.Add("");
        d.Add($"Takeoff {f.Takeoff:HH:mm} · TOT {f.Tot:HH:mm} · land {f.Land:HH:mm} at {home.Name}");
        d.Add($"Weather: wind {wx.WindDir:000}°/{wx.Wind / Geo.Kt:0} kt · QNH {wx.Qnh / 25.4:0.00} inHg / {wx.Qnh * 1.33322:0} hPa");

        // lineup (BMS): all flights of the package and the support
        var l = new List<string> { $"LINEUP – {pkg?.Label ?? f.Callsign}", $"TOT {f.Tot:HH:mm}", "", "Callsign          A/C              Task      TOT    Freq    Load" };
        foreach (var o in mates.Append(f).OrderBy(o => o.Tot).ThenBy(o => o.Task))
            l.Add($"{Cut(o.Callsign + (o == f ? " ◄" : ""), 16),-16}  {o.Alive}× {Cut(o.Type, 13),-13}  {o.Task,-8}  {o.Tot:HH:mm}  {o.Freq,6:0.0}  {Cut(o.Load == "" ? "-" : o.Load, 18)}");
        var sup = x.Ai.Where(o => o.Side == f.Side && o.Task is "AWACS" or "Tanker").ToList();
        if (sup.Count > 0)
        {
            l.Add(""); l.Add("SUPPORT           A/C              Task      Station        Freq    TACAN");
            foreach (var o in sup)
                l.Add($"{Cut(o.Callsign, 16),-16}  {o.Alive}× {Cut(o.Type, 13),-13}  {o.Task,-8}  {o.Route.FirstOrDefault(r => r.Kind == "orbit")?.T ?? o.Tot:HH:mm}–{OrbitEndOf(o):HH:mm}  {o.Freq,6:0.0}  {(o.Tacan > 0 ? $"{o.Tacan}X" : "-")}");
        }
        if (f.Route.FirstOrDefault(r => r.Kind == "push") is { } push) { l.Add(""); l.Add($"Push {push.T:HH:mm} at PUSH ({Geo.LLText(push.X, push.Z)})"); }
        return (string.Join("\n", b), string.Join("\n", c), c, d, l);
    }

    internal static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
    internal static DateTime OrbitEndOf(Flight f) => f.Route.LastOrDefault(r => r.Kind == "orbit2")?.T ?? f.Land;

    /// Target sheet (like the BMS target photos): sketch of the target elements at their places in the mission, approach from the IP, DMPI list with coordinates.
    internal static byte[]? TargetPage(Ctx x, Flight f)
    {
        var w = x.W;
        if (f.TargetKind is not ("obj" or "unit" or "convoy") || f.Route.FirstOrDefault(r => r.Kind == "target") is not { } tw) return null;
        var els = (f.TargetKind == "obj" ? x.Elems.GetValueOrDefault($"O{f.Target}") : null) ?? [("Target", new P(tw.X, tw.Z))];
        double cx = els.Average(e => e.P.X), cz = els.Average(e => e.P.Z);
        double half = Math.Max(600, els.Max(e => Math.Max(Math.Abs(e.P.X - cx), Math.Abs(e.P.Z - cz))) + 300);
        const int top = 84, side = 640;
        double s = side / (2 * half);
        float ox = (768 - side) / 2f;
        PointF S(P p) => new((float)(ox + (p.Z - cz + half) * s), (float)(top + (cx + half - p.X) * s));
        using var bmp = new Bitmap(768, 1024);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(252, 250, 242));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var big = new Font("Segoe UI", 17, FontStyle.Bold);
        using var small = new Font("Segoe UI", 9);
        using var mono = new Font("Consolas", 11);
        string name = Stations.TargetName(w, f.TargetKind, f.Target);
        g.DrawString($"TARGET  {name}{AirCombat.AimText(w, f)}", big, Brushes.Black, 10, 8);
        var k = w.Intel(f.Side).GetValueOrDefault($"{(f.TargetKind == "obj" ? "O" : f.TargetKind == "unit" ? "U" : "C")}{f.Target}");
        g.DrawString($"{f.Callsign} · {f.Task} · TOT {f.Tot:HH:mm}" + (k == null ? "" : $" · intel: {k.Src}, {(int)(x.T0 - k.T).TotalHours} h old{(f.TargetKind == "obj" ? $", condition {k.Str:P0}{(k.Claim ? " (claimed)" : "")}" : "")}"), small, Brushes.DimGray, 12, 44);
        g.FillRectangle(Brushes.White, ox, top, side, side);
        double step = half > 1500 ? 500 : half > 700 ? 200 : 100;
        using var grid = new Pen(Color.FromArgb(225, 225, 225));
        for (double v = -Math.Floor(half / step) * step; v <= half; v += step)
        {
            var a = S(new P(cx + half, cz + v)); var bb = S(new P(cx - half, cz + v));
            g.DrawLine(grid, a, bb);
            var c1 = S(new P(cx + v, cz - half)); var c2 = S(new P(cx + v, cz + half));
            g.DrawLine(grid, c1, c2);
        }
        g.DrawRectangle(Pens.Black, ox, top, side, side);
        var tp = new P(tw.X, tw.Z);
        int ti = f.Route.IndexOf(tw);
        var ipw = f.Route.Take(ti).LastOrDefault(r => r.Kind == "ip") ?? (ti > 0 ? f.Route[ti - 1] : null);
        if (ipw != null)
        {
            double brg = Geo.Brg(new P(ipw.X, ipw.Z), tp);
            var from = S(Geo.Move(new P(cx, cz), brg + 180, half * 0.95)); var to = S(Geo.Move(new P(cx, cz), brg + 180, half * 0.35));
            using var arrow = new Pen(Color.FromArgb(200, 0, 90, 200), 4) { CustomEndCap = new AdjustableArrowCap(5, 6) };
            g.DrawLine(arrow, from, to);
            g.DrawString($"attack heading {brg:000}° from {(ipw.Kind == "ip" ? "IP" : "last STPT")}", small, Brushes.SteelBlue, Math.Clamp(from.X - 60, ox + 4, ox + side - 200), Math.Clamp(from.Y + 6, top + 4, top + side - 20));
        }
        var list = els.Take(12).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            var p = S(list[i].P); string role = Mission.Role(list[i].T);
            var col = role == "r" ? Brushes.Firebrick : role == "l" ? Brushes.DarkOrange : Brushes.DimGray;
            if (role == "r") g.FillPolygon(col, new PointF[] { new(p.X, p.Y - 9), new(p.X + 9, p.Y), new(p.X, p.Y + 9), new(p.X - 9, p.Y) });
            else if (role == "l") g.FillPolygon(col, new PointF[] { new(p.X, p.Y - 8), new(p.X + 8, p.Y + 7), new(p.X - 8, p.Y + 7) });
            else g.FillRectangle(col, p.X - 7, p.Y - 7, 14, 14);
            g.DrawString((i + 1).ToString(), small, Brushes.Black, p.X + 9, p.Y - 16);
        }
        g.DrawString("N ↑", big, Brushes.Black, ox + side - 54, top + 6);
        float sb = (float)(step * s);
        g.FillRectangle(Brushes.Black, ox + 10, top + side - 18, sb, 5);
        g.DrawString($"{step:0} m", small, Brushes.Black, ox + 14 + sb, top + side - 24);
        float y = top + side + 14;
        g.DrawString(" #  Element             Coordinates                 MGRS                Elev ft", mono, Brushes.Black, 10, y);
        y += 20;
        for (int i = 0; i < list.Count && y < 1010; i++, y += 18)
        {
            var p = list[i].P;
            g.DrawString($"{i + 1,2}  {Cut(list[i].T, 18),-18}  {Geo.LLText(p.X, p.Z),-26}  {Geo.Mgrs(p.X, p.Z),-18}  {w.Th.Height(p.X, p.Z) / Geo.Ft,6:0}", mono, Brushes.Black, 10, y);
        }
        return Png(bmp);
    }

    internal static byte[] Png(Bitmap bmp) { using var ms = new MemoryStream(); bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }

    internal static IEnumerable<string> Wrap(string s, int n)
    {
        while (s.Length > n) { int k = s.LastIndexOf(' ', n); if (k < n / 2) k = n; yield return s[..k]; s = "      " + s[k..].TrimStart(); }
        yield return s;
    }

    internal static byte[] TextPage(List<string> lines)
    {
        using var bmp = new Bitmap(768, 1024);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(252, 250, 242));
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var big = new Font("Segoe UI", 18, FontStyle.Bold);
        using var mono = new Font("Consolas", 12);
        float y = 12;
        g.DrawString(lines[0], big, Brushes.Black, 12, y);
        y += 40;
        foreach (var l in lines.Skip(1).SelectMany(l => Wrap(l, 82)))
        {
            if (y > 1000) break;
            g.DrawString(l, mono, l.StartsWith('⚠') ? Brushes.DarkRed : Brushes.Black, 12, y);
            y += l.Length == 0 ? 8 : 18.5f;
        }
        return Png(bmp);
    }

    /// Situation map (north up): relief, towns by owner, known air defence, route with waypoint numbers.
    internal static byte[] MapPage(Ctx x)
    {
        var th = x.W.Th;
        double cx = (x.Wps.Min(p => p.X) + x.Wps.Max(p => p.X)) / 2, cz = (x.Wps.Min(p => p.Z) + x.Wps.Max(p => p.Z)) / 2;
        double s = Math.Min(728 / (x.Wps.Max(p => p.Z) - x.Wps.Min(p => p.Z) + 60000), 984 / (x.Wps.Max(p => p.X) - x.Wps.Min(p => p.X) + 60000));   // pixels per metre
        double x1 = cx + 512 / s, z0 = cz - 384 / s;
        PointF S(double px, double pz) => new((float)((pz - z0) * s), (float)((x1 - px) * s));
        using var bmp = new Bitmap(768, 1024);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.InterpolationMode = InterpolationMode.Bilinear;
        using (var relief = new Bitmap(new MemoryStream(th.Relief)))
        {
            double k = s * th.HCell, sx = (z0 - th.HZ0) / th.HCell, sy = (th.HX0 - x1) / th.HCell;   // map pixels per relief pixel, cut-out in the relief
            double ax = Math.Max(0, sx), ay = Math.Max(0, sy), bx = Math.Min(th.HW, sx + 768 / k), by = Math.Min(th.HH, sy + 1024 / k);   // only what the relief has
            if (bx > ax && by > ay)
                g.DrawImage(relief, new RectangleF((float)((ax - sx) * k), (float)((ay - sy) * k), (float)((bx - ax) * k), (float)((by - ay) * k)),
                    new RectangleF((float)ax, (float)ay, (float)(bx - ax), (float)(by - ay)), GraphicsUnit.Pixel);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var small = new Font("Segoe UI", 9);
        using var bold = new Font("Segoe UI", 11, FontStyle.Bold);
        foreach (var n in x.W.Nodes)
        {
            var p = S(n.X, n.Z);
            if (p.X < 0 || p.Y < 0 || p.X > 768 || p.Y > 1024) continue;
            using var br = new SolidBrush(n.Owner == Side.Red ? Color.FromArgb(200, 200, 30, 30) : Color.FromArgb(200, 30, 60, 200));
            g.FillEllipse(br, p.X - 3, p.Y - 3, 6, 6);
            if (n.Key == n.Id) g.DrawString(n.Name, small, Brushes.Black, p.X + 4, p.Y - 7);
        }
        using var red = new Pen(Color.FromArgb(220, 190, 0, 0), 2) { DashStyle = DashStyle.Dash };
        foreach (var t in ThreatModel.Threats(x.W, x.F.Side, 3000))
        {
            var c = S(t.X, t.Z); float r = (float)(t.R * s);
            g.DrawEllipse(red, c.X - r, c.Y - r, 2 * r, 2 * r);
            g.DrawString(t.Name, small, Brushes.DarkRed, c.X + 3, c.Y + 3);
        }
        var pts = x.Wps.Select(p => S(p.X, p.Z)).ToArray();
        using var route = new Pen(Color.FromArgb(240, 0, 0, 0), 3);
        g.DrawLines(route, pts);
        for (int i = 0; i < pts.Length; i++)
        {
            g.FillEllipse(Brushes.White, pts[i].X - 9, pts[i].Y - 9, 18, 18);
            g.DrawEllipse(Pens.Black, pts[i].X - 9, pts[i].Y - 9, 18, 18);
            g.DrawString(i.ToString(), small, Brushes.Black, pts[i].X - (i > 9 ? 7 : 4), pts[i].Y - 7);
            if (x.Wps[i].Name.Length > 0) g.DrawString(x.Wps[i].Name, bold, Brushes.Black, pts[i].X + 10, pts[i].Y + 4);
        }
        g.FillRectangle(Brushes.White, 0, 0, 768, 26);
        g.DrawString($"THREAT MAP  {x.F.Callsign} – {x.F.Task}   50 km = {50000 * s:0} px   North up", bold, Brushes.Black, 6, 4);
        return Png(bmp);
    }
}



internal record Page(Flight F, Base Home, string Start, string Brief, string Task, List<string> Card, List<string> Data, List<string> Lineup, byte[] Map, string? DtcName, string? Dtc);
