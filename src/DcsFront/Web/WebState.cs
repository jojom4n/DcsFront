using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DcsFront;

static partial class Web
{
    public static World W = null!;
    public static readonly object L = new();
    static DateTime lastSave = DateTime.UtcNow;
    public static string SaveFile => Path.Combine(Program.Dir, "saves", "dcsfront.json");
    /// Newest save on disk (an archive counts too): "Continue" after startup takes that one, not just dcsfront.json
    internal static string NewestSave()
    {
        var d = Path.GetDirectoryName(SaveFile)!;
        var f = Directory.Exists(d) ? Directory.GetFiles(d, "dcsfront*.json").MaxBy(File.GetLastWriteTime) : null;
        return f == null ? "" : Path.GetFileName(f);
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

    /// A running war stays in the archive (before "New" and "Load")
    static void Archive() { if (File.Exists(SaveFile)) File.Copy(SaveFile, Path.Combine(Path.GetDirectoryName(SaveFile)!, $"dcsfront-{DateTime.Now:yyyy-MM-dd-HHmmss}.json"), true); }
}
