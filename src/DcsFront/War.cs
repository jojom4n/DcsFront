namespace DcsFront;

/// The clock: one minute of war, in the order the steps have to run. Ground movement,
/// flight lifecycle, the ten-minute battle and intelligence, the thirty-minute mission
/// plan, the hourly reorganisation and the CSAR tasking. The engines below this point
/// never call each other forward - only this file knows the sequence.

static class War
{
    public static void Advance(World w, DateTime until)
    {
        while (w.Time.AddMinutes(1) <= until) { w.Time = w.Time.AddMinutes(1); Step(w); }
    }

    public static void Step(World w)
    {
        NavyOps.Move(w, 1 / 60.0);
        FlightOps.Tick(w);
        if (w.Time.Minute % 10 == 0) { GroundWar.Combat(w); Intel.Recon(w); }
        if (w.Time.Minute % 30 == 0) MissionPlan.Plan(w);
        if (w.Time.Minute == 0) { Intel.Hourly(w); Sar.Csar(w); }
    }
}
