// Retype suite - variant change of a flight - RetypeTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

namespace DcsFront;

static class RetypeTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = OrbatBuild.Create(th, 3);
        War.Advance(w, w.Time.AddMinutes(30));
        if (w.Flights.FirstOrDefault(f => f.Type == "F-14B" && f.Status == "planned") is not { } t)
        {
            check(false, "variant: no planned F-14 flight to retype");
            return;
        }
        var (tr, tl) = (t.Route, t.Load);
        Airframe.Retype(w, t, "F-14A-135-GR");
        bool bad = false; try { Airframe.Retype(w, t, "F-16C_50"); } catch (ArgumentException) { bad = true; }
        check(t.Type == "F-14A-135-GR" && t.Route == tr && t.Load != "" && bad && Airframe.Variants(th, "Su-25T").Contains("Su-25") && Airframe.Variants(th, "F-14B").Length == 5,
            $"variant: {t.Callsign} F-14B -> F-14A, route stays, {tl} -> {t.Load}; F-16C refused; variants: {string.Join(", ", new[] { "F-14B", "A-10C_2", "Su-25T", "MiG-29S", "Su-27" }.Select(x => string.Join("/", Airframe.Variants(th, x))))}");
    }
}
