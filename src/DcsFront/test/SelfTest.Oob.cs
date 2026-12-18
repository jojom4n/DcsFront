// Oob suite - order of battle upgrade of old saves - OobTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class OobTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var set = Scenario.Get("caucasus");
        int sw = Array.FindIndex(set.Sqns, q => q.S == Side.Blue && Airframe.Flyable(q.Type) && !Airframe.Helo(q.Type) && q.Roles.Contains("CAP")), rm = Array.FindIndex(set.Sqns, q => q.S == Side.Red && q.Roles.Contains("CAP"));
        var js = new System.Text.Json.Nodes.JsonArray();
        for (int i = 0; i < set.Sqns.Length; i++)
            if (i != rm) js.Add(new System.Text.Json.Nodes.JsonObject { ["Side"] = set.Sqns[i].S.ToString(), ["Type"] = i == sw ? "AV8BNA" : set.Sqns[i].Type, ["Name"] = set.Sqns[i].Name, ["N"] = set.Sqns[i].N, ["I"] = i });
        js.Add(new System.Text.Json.Nodes.JsonObject { ["Side"] = "Blue", ["Type"] = "Ka-50_3", ["Name"] = "", ["N"] = 30, ["I"] = -1 });
        var w = OrbatBuild.Create(th, 1, set.Id, "", set with { Sqns = [.. js.Select(x => Scenario.Sqn(set, th, x!))] });
        var (av, ka) = (w.Sqns.First(q => q.Type == "AV8BNA"), w.Sqns.First(q => q.Type == "Ka-50_3"));
        var kb = w.Objs.First(o => o.Id == ka.Base);
        War.Advance(w, w.Time.AddHours(6));
        var f = w.Flights.FirstOrDefault(f => f.Sqn == av.Id);
        bool bad; try { Scenario.Sqn(set, th, new System.Text.Json.Nodes.JsonObject { ["Type"] = "X-99" }); bad = false; } catch (ArgumentException) { bad = true; }
        check(av.Player && !av.Roles.Contains("CAP") && av.Roles.Contains("CAS") && ka.Size == 24 && ka.Name == "Ka-50_3 Squadron" && kb.Side == Side.Blue && kb.BaseId > 0
              && w.Sqns.Count(q => q.Side == Side.Red) == set.Sqns.Count(q => q.S == Side.Red) - 1 && f != null && th.Payloads["AV8BNA"].Count > 0 && bad,
            $"start dialog: {set.Sqns[sw].Type} -> AV-8B ({string.Join(",", av.Roles)}), Ka-50 III at {kb.Name} ({ka.Size}), Red -1 squadron, AV-8B flight {f?.Task} {f?.Load}, {th.Payloads.Count(kv => kv.Value.Count > 0)} patterns with loadouts");
    }

    /// Player CAS flight: JTAC at the line of contact with sight of the target, blue also an MQ-9 as FAC(A), radio channel – both recognised by name and FAC task.
}
