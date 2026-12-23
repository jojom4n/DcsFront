using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DcsFront;

/// Basemap tiles: the DCS picture (nodesMap.png) and the height grid (lightmap) of the running map, converted
/// to Web Mercator as a standard {z}/{x}/{y} pyramid (256 px) and cached on disk. Nothing here is theatre
/// specific — the frame and the resolution come from lightmap.lua and nodesMap.lua, so every installed map
/// (including an auto-generated one) gets its tiles. MapLibre does the rest: tiles, overzoom, clipping and
/// hillshade. The client no longer computes any projection.
static class Tiles
{
    public const int Size = 256;                                  // tile edge, px
    const double World = 156543.0339280643;                       // m/px at zoom 0 for a 256 px tile
    const int Over = 2;                                           // levels served beyond the native resolution
    static readonly object Gate = new();
    static readonly Dictionary<string, string> Checked = [];
    static readonly Color Water = Color.FromArgb(255, 28, 56, 84);        // Relief basemap: water tint, land stays transparent

    /// Zoom range one layer is served at: the native level of its own pixels, widened by Over and clamped.
    public sealed record Layer(int MinZoom, int MaxZoom);

    /// Height grid box in DCS metres (x = north, z = east); row 0 of the grid is the north edge.
    public static (double X0, double Z0, double X1, double Z1) Box(Theater t)
        => (t.HX0 - t.HH * t.HCell, t.HZ0, t.HX0, t.HZ0 + t.HW * t.HCell);

    /// Zoom range each layer is served at, from its own pixel size and the map's latitude (Mercator stretch).
    public static (Layer? img, Layer dem) Meta(Theater t)
    {
        var b = Box(t);
        var (la0, _) = Geo.ToLL(b.X0, b.Z0); var (la1, _) = Geo.ToLL(b.X1, b.Z1);
        double lat = (Math.Abs(la0) + Math.Abs(la1)) / 2;
        double picRes = t.PW > 0 && t.PicBox is { } s ? Math.Max((s.Z1 - s.Z0) / t.PW, (s.X1 - s.X0) / t.PH) : 0;
        return (picRes > 0 ? Plan(picRes, lat) : null, Plan(t.HCell, lat));
    }
    static Layer Plan(double res, double lat)
    {
        int native = (int)Math.Floor(Math.Log2(World * Math.Cos(lat * Math.PI / 180) / Math.Max(1, res)));
        return new Layer(Math.Max(0, native - 3), Math.Min(13, native + Over));
    }

    /// One tile: disk first, otherwise render and store it there. Null = outside this pyramid.
    public static byte[]? Tile(Theater t, string layer, int z, int x, int y)
    {
        var (img, dem) = Meta(t);
        var L = layer switch { "dem" or "sea" => dem, _ => img };
        if (L == null || z < L.MinZoom || z > L.MaxZoom || x < 0 || y < 0 || x >= 1 << z || y >= 1 << z) return null;
        Prepare(t);
        var dir = Path.Combine(Root(t), layer, z.ToString(), x.ToString());
        var f = Path.Combine(dir, y + ".png");
        try { if (File.Exists(f)) return File.ReadAllBytes(f); } catch (IOException) { }
        var png = layer switch { "dem" => Dem(t, z, x, y), "sea" => Sea(t, z, x, y), _ => Picture(t, z, x, y) };
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(f + ".tmp", png);                  // rename instead of overwrite: two requests for the same tile never read a half PNG
            File.Move(f + ".tmp", f, true);
        }
        catch (IOException) { }
        return png;
    }

    static string Root(Theater t) => Path.Combine(Program.Dir, "tiles", t.Map.Id);
    const string Format = "5";                                       // tile render format; bump it whenever rendering changes, so cached pyramids from older builds do not survive
    static string Sig(Theater t)
    {
        var b = Box(t); var s = t.PicBox;
        return $"{Format} {b.X0:0} {b.Z0:0} {b.X1:0} {b.Z1:0} {t.HCell:0} {t.HW}x{t.HH} | {t.PW}x{t.PH} {s?.X0:0} {s?.Z0:0} {s?.X1:0} {s?.Z1:0}";
    }
    /// Once per map and data state: if the installation changed (different lightmap or nodesMap) the pyramid must be rebuilt.
    static void Prepare(Theater t)
    {
        lock (Gate)
        {
            if (Checked.TryGetValue(t.Map.Id, out var old) && old == Sig(t)) return;
            Checked[t.Map.Id] = Sig(t);
            try { if (Directory.Exists(Root(t))) Directory.Delete(Root(t), true); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// Pixel centres of a tile: one latitude per row, one longitude per column.
    static (double[] lat, double[] lon) Grid(int z, int tx, int ty)
    {
        var lat = new double[Size]; var lon = new double[Size];
        double n = 1L << z;
        for (int i = 0; i < Size; i++)
        {
            double fy = (ty + (i + 0.5) / Size) / n, fx = (tx + (i + 0.5) / Size) / n;
            lat[i] = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * fy))) * 180 / Math.PI;
            lon[i] = fx * 360 - 180;
        }
        return (lat, lon);
    }

    internal static byte[] Png(Bitmap b)
    {
        using var ms = new MemoryStream();
        b.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    /// Height grid as a MapLibre DEM tile, Mapbox terrain-RGB: h = -10000 + (R*65536 + G*256 + B)/100.
    /// The /100 is not optional: without it MapLibre reads every height ~256x too high and the hillshade
    /// shades amplified neighbour steps into stripes.
    static byte[] Dem(Theater t, int z, int tx, int ty)
    {
        var (lat, lon) = Grid(z, tx, ty);
        using var b = new Bitmap(Size, Size, PixelFormat.Format32bppArgb);
        var d = b.LockBits(new Rectangle(0, 0, Size, Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var px = new byte[d.Stride * Size];
        for (int r = 0; r < Size; r++)
            for (int c = 0; c < Size; c++)
            {
                var (x, zz) = Geo.ToXZ(lat[r], lon[c]);
                // Bilinear over the height grid: nearest cell turns every 512 m cell edge into a step the
                // hillshade shades into blocky mottling. Beyond the grid there is no painted height, so the
                // continuation stays at flat sea level instead of smearing the unpainted DCS border noise.
                double fx = (zz - t.HZ0) / t.HCell - 0.5, fy = (t.HX0 - x) / t.HCell - 0.5;
                int c0 = (int)Math.Floor(fx), r0 = (int)Math.Floor(fy);
                double e;
                if (c0 < 0 || r0 < 0 || c0 > t.HW - 2 || r0 > t.HH - 2) e = 10000;
                else
                {
                    double u = fx - c0, v = fy - r0;
                    double h00 = t.H[r0 * t.HW + c0], h10 = t.H[r0 * t.HW + c0 + 1];
                    double h01 = t.H[(r0 + 1) * t.HW + c0], h11 = t.H[(r0 + 1) * t.HW + c0 + 1];
                    e = Math.Clamp((h00 * (1 - u) + h10 * u) * (1 - v) + (h01 * (1 - u) + h11 * u) * v, -30000, 30000) + 10000;
                }
                long cm = (long)Math.Round(e * 100);                                   // metres x 100, the unit terrain-RGB stores
                int rr = (int)(cm >> 16), gg = (int)((cm >> 8) & 255), bb = (int)(cm & 255);
                int o = r * d.Stride + c * 4;
                // GDI 32bppArgb memory is blue-first, so red (most significant) lands in slot 2.
                px[o] = (byte)bb; px[o + 1] = (byte)gg; px[o + 2] = (byte)rr; px[o + 3] = 255;
            }
        Marshal.Copy(px, 0, d.Scan0, px.Length);
        b.UnlockBits(d);
        return Png(b);
    }

    /// The DCS picture. nodesMap.png is transposed: column = east, row = north (row 0 = north edge).
    /// Whatever the picture does not paint stays transparent — the height grid lies beneath it, no smeared neighbourhood.
    static byte[] Picture(Theater t, int z, int tx, int ty)
    {
        var (lat, lon) = Grid(z, tx, ty);
        var s = t.PicBox!.Value; var (bx0, bz0, bx1, bz1) = Box(t);
        double dz = (s.Z1 - s.Z0) / t.PW, dx = (s.X1 - s.X0) / t.PH;
        double pix = World * Math.Pow(2, -z) * Math.Cos(Math.Abs(lat[Size / 2]) * Math.PI / 180);   // m/px on this tile
        int nu = Math.Min(4, Math.Max(1, (int)Math.Ceiling(dz / pix))), nv = Math.Min(4, Math.Max(1, (int)Math.Ceiling(dx / pix)));
        using var b = new Bitmap(Size, Size, PixelFormat.Format32bppArgb);
        var d = b.LockBits(new Rectangle(0, 0, Size, Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var px = new byte[d.Stride * Size];
        for (int r = 0; r < Size; r++)
            for (int c = 0; c < Size; c++)
            {
                var (x, zz) = Geo.ToXZ(lat[r], lon[c]);
                int o = r * d.Stride + c * 4;
                double u = (zz - s.Z0) / dz - 0.5, v = (s.X1 - x) / dx - 0.5;
                if (u < -0.5 || v < -0.5 || u > t.PW - 0.5 || v > t.PH - 0.5)
                {
                    // Outside the picture the clamp below would smear the edge pixel: only water keeps it, so the sea
                    // reads as sea beyond the picture's edge and land does not bleed into the void.
                    if (!t.Sea(Math.Clamp(x, bx0, bx1), Math.Clamp(zz, bz0, bz1))) continue;
                }
                long R = 0, G = 0, B = 0; int n = 0;                                                  // average over tile pixels when shrinking
                for (int j = 0; j < nv; j++)
                    for (int i = 0; i < nu; i++)
                    {
                        int col = Math.Clamp((int)Math.Round(u + (i + 0.5) / nu - 0.5), 0, t.PW - 1);
                        int row = Math.Clamp((int)Math.Round(v + (j + 0.5) / nv - 0.5), 0, t.PH - 1);
                        int argb = t.PicPx[row * t.PW + col];
                        R += argb >> 16 & 255; G += argb >> 8 & 255; B += argb & 255; n++;
                    }
                px[o] = (byte)(B / n); px[o + 1] = (byte)(G / n); px[o + 2] = (byte)(R / n); px[o + 3] = 255;
            }
        Marshal.Copy(px, 0, d.Scan0, px.Length);
        b.UnlockBits(d);
        return Png(b);
    }

    /// Water tint for the Relief basemap: water opaque, land fully transparent, so the hillshade shows through
    /// on land and the coast reads without the DCS picture. Same pyramid and same edge continuation as Dem.
    static byte[] Sea(Theater t, int z, int tx, int ty)
    {
        var (lat, lon) = Grid(z, tx, ty);
        var (bx0, bz0, bx1, bz1) = Box(t);
        using var b = new Bitmap(Size, Size, PixelFormat.Format32bppArgb);
        var d = b.LockBits(new Rectangle(0, 0, Size, Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var px = new byte[d.Stride * Size];
        for (int r = 0; r < Size; r++)
            for (int c = 0; c < Size; c++)
            {
                var (x, zz) = Geo.ToXZ(lat[r], lon[c]);
                bool water = t.Sea(Math.Clamp(x, bx0, bx1), Math.Clamp(zz, bz0, bz1));
                int o = r * d.Stride + c * 4;
                px[o] = Water.B; px[o + 1] = Water.G; px[o + 2] = Water.R; px[o + 3] = (byte)(water ? 255 : 0);
            }
        Marshal.Copy(px, 0, d.Scan0, px.Length);
        b.UnlockBits(d);
        return Png(b);
    }
}