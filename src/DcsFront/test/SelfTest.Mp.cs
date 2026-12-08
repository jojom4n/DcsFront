// Mp suite - multiplayer bridge, hook and logbook - MpTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class MpTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = Web.W = OrbatBuild.Create(th, 5);
        Sim.Advance(w, w.Time.AddMinutes(30));
        var pk = w.Flights.Where(f => f.Side == w.Player && f.Status == "planned" && w.Sqns.First(q => q.Id == f.Sqn).Player).GroupBy(f => f.Pkg).MaxBy(g => g.Count());
        if (pk == null || pk.Count() < 2) { check(false, "multiplayer: no package with two playable flights"); return; }
        var q0 = new System.Collections.Specialized.NameValueCollection();
        string Try(string p, string json, string? you) { try { Web.Api(p, System.Text.Json.Nodes.JsonNode.Parse(json)!, q0, you); return "ok"; } catch (ArgumentException e) { return e.Message; } }
        string early = Try("take", $"{{\"Flight\":{pk.First().Id}}}", "Alice");
        Try("takepkg", $"{{\"Pkg\":{pk.Key}}}", null);
        var (a, b) = (pk.First(), pk.Skip(1).First());
        string ta = Try("take", $"{{\"Flight\":{a.Id}}}", "Alice"), tb = Try("take", $"{{\"Flight\":{a.Id}}}", "Bob"), tb2 = Try("take", $"{{\"Flight\":{b.Id}}}", "Bob");
        string ea = Try("flight", $"{{\"Flight\":{a.Id},\"Start\":\"hot\"}}", "Alice"), eb = Try("flight", $"{{\"Flight\":{b.Id},\"Start\":\"hot\"}}", "Alice"), sp = Try("speed", "{\"Speed\":4}", "Alice");
        string da = Try("drop", $"{{\"Flight\":{a.Id}}}", "Alice");
        check(early != "ok" && w.Mp && pk.All(f => f.Player && f.Crew == new string('P', f.N)) && ta == "ok" && tb.Contains("Alice") && tb2 == "ok" && b.Owner == "Bob"
              && ea == "ok" && a.Start == "hot" && eb != "ok" && b.Start != "hot" && sp != "ok" && w.Speed == 0 && da == "ok" && a.Player && a.Owner == "",
            $"multiplayer: package {pk.Key} open ({pk.Count()} flights, all client); before \"{early}\"; Bob on Alice's flight \"{tb}\"; Alice on Bob's flight \"{eb}\"; speed \"{sp}\"; Alice releases -> open");
        // dedicated server: the mission runs in another profile - its dcs.log carries the token
        var dir = Directory.CreateTempSubdirectory("DcsFront-Logs").FullName;
        string[] logs = [Path.Combine(dir, "client.log"), Path.Combine(dir, "server.log"), Path.Combine(dir, "old.log")];
        w.Mission = "tok42";
        File.WriteAllText(logs[0], "INFO EDCORE\n"); File.WriteAllText(logs[1], new string('x', 2 << 20) + "\nSCRIPTING: DCSFRONT|tok42|START|21600\n"); File.WriteAllText(logs[2], "DCSFRONT|tok41|START|1\n");
        var found = Bridge.Find(w, logs[0], logs);
        w.Mission = "tok43";
        check(found == logs[1] && Bridge.Find(w, logs[0], logs) == null && Bridge.Find(w, logs[1], logs) == null, $"dedicated server: dcs.log with the token found ({Path.GetFileName(found ?? "-")}), foreign/old missions not");
        Directory.Delete(dir, true);
    }

    /// Jammer: SAM shoots at 45 % of its range - not with a jammer in the package (burn-through 40 %); packages get jammers
}
