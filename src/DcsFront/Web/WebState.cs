using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DcsFront;

static partial class Web
{
    public static World W = null!;
    public static readonly object L = new();
    static DateTime lastSave = DateTime.UtcNow;
    /// The live save of the war in memory: every campaign keeps its own file, named after the campaign
    /// (slug of scenario + seed) or after the name the player gave it. Before anything is saved it is the
    /// old single file, so the menu has something to point at.
    public static string SaveFile => Path.Combine(Program.Dir, "saves", (W?.Save is { Length: > 0 } s ? s : "dcsfront") + ".json");
    /// Newest save on disk: "Continue" after startup takes that one, whatever campaign it belongs to.
    internal static string NewestSave()
    {
        var f = SaveDir() is { } d && Directory.Exists(d) ? Directory.GetFiles(d, "*.json").MaxBy(File.GetLastWriteTime) : null;
        return f == null ? "" : Path.GetFileName(f);
    }
    static string SaveDir() => Path.Combine(Program.Dir, "saves");
    /// A save name as it lands on disk: lower case, only letters, digits and dashes, at most 40 characters.
    internal static string Slug(string name)
    {
        var s = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (s.Length > 40) s = s[..40].Trim('-');
        if (s == "") throw new ArgumentException("Name the campaign");
        return s;
    }
    /// What a save on disk is about (scenario, war time, war start) read from the head of the file, so the
    /// menu can label the campaigns without building a World from each one.
    internal static (string Scen, DateTime Time, DateTime Start) Peek(string file)
    {
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(file));
            var r = d.RootElement;
            return (r.TryGetProperty("Scen", out var s) ? s.GetString() ?? "" : "",
                r.TryGetProperty("Time", out var t) ? t.GetDateTime() : default,
                r.TryGetProperty("Start", out var t0) ? t0.GetDateTime() : default);
        }
        catch (Exception e) { Console.WriteLine($"Save {Path.GetFileName(file)} has no readable header ({e.Message})."); return ("", default, default); }
    }

    /// Load a save; if it is broken (e.g. crash while writing), take the backup and move the broken one aside.
    public static World? Load(string? file = null)
    {
        file ??= SaveFile;
        foreach (var f in new[] { file, file + ".bak" })
            try { if (File.Exists(f)) { var w = World.FromJson(File.ReadAllText(f)); OrbatBuild.Upgrade(w); if (f != file && File.Exists(file)) File.Move(file, file + ".broken", true); return w; } }
            catch (Exception e) { Console.WriteLine($"Save {Path.GetFileName(f)} is unreadable ({e.Message})."); }
        return null;
    }

    public static void Save()
    {
        if (W == null) return;
        var tmp = SaveFile + ".tmp";
        File.WriteAllText(tmp, W.ToJson());
        if (File.Exists(SaveFile)) File.Copy(SaveFile, SaveFile + ".bak", true);
        File.Move(tmp, SaveFile, true);
        lastSave = DateTime.UtcNow;
    }

}
