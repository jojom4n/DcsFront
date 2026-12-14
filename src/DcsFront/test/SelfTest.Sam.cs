// Sam suite - SAM engagement bands - SamTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class SamTest
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var set in Scenario.All.Where(s => Theater.Installed(s.Map)))
        {
            var w = OrbatBuild.Create(Theater.Get(set.Map), 1, set.Id);
            var near = w.Objs.Where(o => o.Kind == OK.Sam && o.Ring <= 40000)
                .Select(o => (o.Name, Over: o.Ring - w.Nodes.Where(n => n.Owner == o.Side.Enemy()).Select(n => Geo.Dist(n.X, n.Z, o.X, o.Z)).DefaultIfEmpty(1e9).Min()))
                .Where(t => t.Over > 0).Select(t => $"{t.Name} +{t.Over / 1000:0} km").ToList();
            check(near.Count == 0, $"{set.Name}: SAMs not on the border {string.Join(", ", near)}");
            var sea = w.Objs.Where(o => o.Kind is not (OK.Airbase or OK.Bridge or OK.Port) && Theater.Get(set.Map).Sea(o.X, o.Z)).Select(o => o.Name).ToList();   // a harbour stands in its roadstead
            check(sea.Count == 0, $"{set.Name}: no objects in the sea {string.Join(", ", sea)}");
        }
    }

}
