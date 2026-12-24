using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DcsFront;

/// The wizard's theatre thumbnails: a small crop of the DCS picture with the scenario's opening front
/// painted over it. Rendered once per scenario from the installation and cached; the same code runs from
/// `--thumbs` so the repository can carry the PNGs without serving a render on every menu visit.
static partial class Web
{
    static readonly Dictionary<string, byte[]> ThumbCache = new();
    const int TW = 320, TH = 180;
    static readonly Color Sea = Color.FromArgb(28, 56, 84);
    static readonly Color BlueTint = Color.FromArgb(111, 183, 255);
    static readonly Color RedTint = Color.FromArgb(239, 106, 85);
    static readonly Color FrontInk = Color.FromArgb(240, 192, 79);

    internal static byte[]? ThumbPng(string id)
    {
        lock (ThumbCache) if (ThumbCache.TryGetValue(id, out var hit)) return hit;
        Setup set;
        try { set = Scenario.Get(id); } catch (ArgumentException) { return null; }
        if (!Theater.Installed(set.Map)) return null;
        var th = Theater.Get(set.Map);
        var back = W?.Th.Map ?? Theater.Maps["Caucasus"];
        byte[] png;
        try { Geo.Use(th.Map); png = Draw(th, set); }
        finally { Geo.Use(back); }
        lock (ThumbCache) ThumbCache[id] = png;
        return png;
    }
    static byte[] Draw(Theater th, Setup set)
    {
        var box = th.PicBox ?? Tiles.Box(th);
        double x0 = Math.Min(box.X0, box.X1), x1 = Math.Max(box.X0, box.X1);
        double z0 = Math.Min(box.Z0, box.Z1), z1 = Math.Max(box.Z0, box.Z1);
        // Places that changed hands before the war (set.Held) belong to their surroundings, the way OrbatBuild.Hold
        // paints them for the war's opening; drawing them over the generated front keeps two scenarios on one map from
        // sharing an identical thumbnail.
        var held = new List<(double X, double Z, Side S)>();
        foreach (var (at, s) in set.Held)
            if (th.Towns.FirstOrDefault(t => string.Equals(t.Name, at, StringComparison.OrdinalIgnoreCase)) is { } tw)
                held.Add((tw.X, tw.Z, s));
        double heldR = (x1 - x0) * .05;                       // a held town and its surroundings read as a salient: ~5% of the width at any map scale
        var sides = new Side[TW * TH];
        for (int y = 0; y < TH; y++)
            for (int x = 0; x < TW; x++)
            {
                double north = x1 - (y + .5) / TH * (x1 - x0), east = z0 + (x + .5) / TW * (z1 - z0);
                var (lat, lon) = Geo.ToLL(north, east);
                var side = set.Owner(lat, lon);
                foreach (var (hx, hz, hs) in held)
                    if (Geo.Dist(north, east, hx, hz) < heldR) { side = hs; break; }
                sides[y * TW + x] = side;
            }

        using var b = new Bitmap(TW, TH, PixelFormat.Format32bppArgb);
        var d = b.LockBits(new Rectangle(0, 0, TW, TH), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var px = new byte[d.Stride * TH];
        for (int y = 0; y < TH; y++)
            for (int x = 0; x < TW; x++)
            {
                double north = x1 - (y + .5) / TH * (x1 - x0), east = z0 + (x + .5) / TW * (z1 - z0);
                var col = Sea;
                if (th.PicPx is { Length: > 0 })
                {
                    int c = Math.Clamp((int)((east - z0) / (z1 - z0) * th.PW), 0, th.PW - 1);
                    int r = Math.Clamp((int)((x1 - north) / (x1 - x0) * th.PH), 0, th.PH - 1);
                    int argb = th.PicPx[r * th.PW + c];
                    if ((argb >>> 24) != 0) col = Color.FromArgb(argb >> 16 & 255, argb >> 8 & 255, argb & 255);
                }
                var side = sides[y * TW + x];
                if (side is Side.Blue or Side.Red) col = Mix(col, side == Side.Blue ? BlueTint : RedTint, .34);
                if (Edge(sides, x, y, side)) col = Mix(col, FrontInk, .8);
                int o = y * d.Stride + x * 4;
                px[o] = col.B; px[o + 1] = col.G; px[o + 2] = col.R; px[o + 3] = 255;
            }
        Marshal.Copy(px, 0, d.Scan0, px.Length);
        b.UnlockBits(d);
        return Tiles.Png(b);
    }

    static bool Edge(Side[] sides, int x, int y, Side side)
    {
        if (side is Side.None) return false;
        if (x + 1 < TW && sides[y * TW + x + 1] is var r && r != side && r != Side.None) return true;
        return y + 1 < TH && sides[(y + 1) * TW + x] is var d && d != side && d != Side.None;
    }

    static Color Mix(Color a, Color b, double k)
        => Color.FromArgb((int)(a.R * (1 - k) + b.R * k), (int)(a.G * (1 - k) + b.G * k), (int)(a.B * (1 - k) + b.B * k));
}
