using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DcsFront;

/// Engine host: clock, saving, local web server (localhost only, no admin rights) with fog of war.
static partial class Web
{
    static readonly byte[] Blank = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");   // transparent 1×1 px: background used when no campaign is running
    static readonly string WebDir = Path.Combine(AppContext.BaseDirectory, "web");
    public static readonly int[] Speeds = [0, 1, 2, 4, 8, 16, 32, 64, 256, 1024];
    static int Port, Lan;                       // Lan: port for players on the network (0 = nobody invited)

    public static int Serve(int port)
    {
        var http = new HttpListener();
        http.Prefixes.Add($"http://localhost:{port}/");
        Port = port;
        try { http.Start(); }
        catch (HttpListenerException)
        {
            try       // already running? Same version: just open the surface. Older version: no takeover (stale web UI).
            {
                using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                var staticJson = hc.GetStringAsync($"http://localhost:{port}/api/static").Result;
                if (staticJson.Contains("\"Lon0\"")) { Open(port); return 0; }
                if (staticJson.Contains("\"Speeds\""))
                {
                    Console.WriteLine($"An older DcsFront instance is still running on port {port} and would serve an outdated UI. Close its console window and start DcsFront again.");
                    Console.ReadLine();
                    return 1;
                }
            }
            catch { }
            Console.WriteLine($"Port {port} is in use by another program – DcsFront cannot start. Press Enter to close.");
            Console.ReadLine();
            return 1;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(SaveFile)!);
        W = null!;                                              // no auto-load of the last save: startup always shows the main menu, the war comes in through "Load save"
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { lock (L) Save(); };
        new Thread(Clock) { IsBackground = true }.Start();
        Bridge.Start();
        Console.Title = "DcsFront";
        Console.WriteLine($"DcsFront is running: http://localhost:{port}/  (close this window to quit, progress is saved)");
        Open(port);
        while (true)
        {
            var ctx = http.GetContext();
            ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
        }
    }

    static void Open(int port) { if (Program.Dev == null) Process.Start(new ProcessStartInfo($"http://localhost:{port}/") { UseShellExecute = true }); }

    // ---------- HTTP ----------

    static void Handle(HttpListenerContext c)
    {
        var res = c.Response;
        try
        {
            var path = c.Request.Url!.AbsolutePath;
            if (!c.Request.IsLocal) { res.StatusCode = 403; res.Close(); return; }        // players reach us only through the Lan proxy
            string? you = null;
            if (c.Request.Headers["X-Dcsfront-Remote"] != null && path.StartsWith("/api/"))   // players: name + code of the host
            {
                you = Regex.Replace(Uri.UnescapeDataString(c.Request.Headers["X-Who"] ?? ""), @"[^\p{L}\p{N} _.-]", "").Trim();
                if (you.Length > 16) you = you[..16];
                if (you == "" || c.Request.Headers["X-Code"] != Code) { res.StatusCode = 403; Send(res, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Join with your name and the host's code")); return; }
            }
            if (path.StartsWith("/api/"))
            {
                string body = c.Request.HasEntityBody ? new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd() : "{}";
                var j = JsonNode.Parse(body.Length == 0 ? "{}" : body)!;
                string json;                                            // serialize inside the lock: View() is lazy, the clock mutates the lists
                lock (L) json = World.J(Api(path[5..], j, c.Request.QueryString, you) ?? new { ok = true });
                Send(res, "application/json", Encoding.UTF8.GetBytes(json));
            }
            else if (path == "/kneeboard")
            {
                var token = c.Request.QueryString["mission"] ?? "";
                var entry = c.Request.QueryString["entry"] ?? "";
                byte[]? png = null;
                lock (L)
                {
                    if (W != null && W.Mission == token && W.MissionKneeboard.Contains(entry)
                        && entry.StartsWith("KNEEBOARD/IMAGES/", StringComparison.Ordinal) && entry.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && File.Exists(W.MissionFile))
                    {
                        using var zip = ZipFile.OpenRead(W.MissionFile);
                        var e = zip.GetEntry(entry);
                        if (e != null) using (var s = e.Open()) using (var m = new MemoryStream()) { s.CopyTo(m); png = m.ToArray(); }
                    }
                }
                if (png != null) Send(res, "image/png", png);
                else { res.StatusCode = 404; res.Close(); }
            }
            else if (path == "/bg/sea.png") Send(res, "image/png", W?.Th.SeaMask() ?? Blank);
            else if (path.StartsWith("/tiles/"))
            {
                var p = path["/tiles/".Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (W != null && p.Length == 4 && int.TryParse(p[1], out var z) && int.TryParse(p[2], out var tx)
                    && int.TryParse(Path.GetFileNameWithoutExtension(p[3]), out var ty) && Tiles.Tile(W.Th, p[0], z, tx, ty) is { } png)
                    Send(res, "image/png", png, "public, max-age=86400");          // tiles are immutable as long as the map does not change
                else { res.StatusCode = 404; res.Close(); }
            }
            else
            {
                var f = Path.GetFullPath(Path.Combine(WebDir, path == "/" ? "index.html" : path.TrimStart('/')));
                if (!f.StartsWith(WebDir) || !File.Exists(f)) { res.StatusCode = 404; res.Close(); return; }
                var type = Path.GetExtension(f) switch { ".html" => "text/html; charset=utf-8", ".js" or ".mjs" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8", ".png" => "image/png", ".svg" => "image/svg+xml", ".geojson" => "application/geo+json", _ => "application/octet-stream" };
                Send(res, type, File.ReadAllBytes(f));
            }
        }
        catch (Exception e)
        {
            try { res.StatusCode = e is ArgumentException or InvalidOperationException ? 400 : 500; Send(res, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(e.Message)); } catch { }
        }
    }

    static void Send(HttpListenerResponse r, string type, byte[] data, string cache = "no-store")
    {
        r.ContentType = type;
        r.Headers["Cache-Control"] = cache;
        r.ContentLength64 = data.Length;
        r.OutputStream.Write(data);
        r.Close();
    }
}
