// Program - the ambient environment (Dev, Opt, Dir, SavedGames) and the command line entry point
// Depends on: SelfTest, Balance, Web, Theater, Scenario.

namespace DcsFront;

static class Program
{
    public static readonly string? Dev = Environment.GetEnvironmentVariable("DCSFRONT_DEV");   // developer run: own data folder, no browser
    /// Optional parts chosen in the setup ({app}\options.ini, e.g. "Splash=0"); without the file (developer, tests) everything is on.
    public static bool Opt(string key) => !(File.Exists(Path.Combine(AppContext.BaseDirectory, "options.ini"))
        && File.ReadLines(Path.Combine(AppContext.BaseDirectory, "options.ini")).Any(l => l.Trim().Equals(key + "=0", StringComparison.OrdinalIgnoreCase)));
    public static string Dir => Dev ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DcsFront");
    public static string SavedGames => new[] { "DCS", "DCS.openbeta" }.Select(n => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games", n))
        .FirstOrDefault(Directory.Exists) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games", "DCS");

    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Contains("--test")) return SelfTest.Test(Theater.Get("Caucasus"), args.Contains("gulf"));
        if (args.Contains("--data")) { var folder = args.SkipWhile(a => a != "--data").Skip(1).FirstOrDefault(a => !a.StartsWith("-")); return DataTest.Validate(folder ?? Path.Combine(AppContext.BaseDirectory, "campaigns")); }
        if (args.Contains("--sqns")) { var th = Theater.Get("Caucasus"); var w = OrbatBuild.Create(th, 1);
            Console.WriteLine("sqns: " + string.Join("\n  ", w.Sqns.Select(q => $"{q.Side} {q.Type,-14} {q.Name} base={q.Base} player={q.Player}")));
            Console.WriteLine("helos=" + w.Sqns.Count(q => Airframe.Helo(q.Type)) + " transports=" + string.Join(",", w.Sqns.Where(q => q.Roles.Contains("Transport")).Select(q => q.Type)));
            return 0; }
        if (args.Contains("--balance")) { var set = Scenario.All.FirstOrDefault(s => args.Contains(s.Id)) ?? Scenario.All.First(); Balance.Run(Theater.Get(set.Map), args.Select(a => int.TryParse(a, out var n) ? n : 0).FirstOrDefault(n => n > 0, 7), [1, 2, 3, 4], set.Id); return 0; }
        if (args.Contains("--thumbs")) {
            var dir = args.SkipWhile(a => a != "--thumbs").Skip(1).FirstOrDefault(a => !a.StartsWith("-")) ?? Path.Combine(AppContext.BaseDirectory, "web", "img", "thumbs");
            Directory.CreateDirectory(dir);
            int bad = 0;
            foreach (var s in Scenario.All)
                if (Web.ThumbPng(s.Id) is { } png) { File.WriteAllBytes(Path.Combine(dir, s.Id + ".png"), png); Console.WriteLine($"thumb {s.Id}"); }
                else { bad++; Console.WriteLine($"ERROR thumb {s.Id}: the map is not installed or the scenario cannot be read"); }
            return bad;
        }
        return Web.Serve(Dev == null ? 8642 : 8643);     // 8787 is taken here by the Foundry companion; developer run next to the installed version
    }
}
