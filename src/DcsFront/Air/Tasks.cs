namespace DcsFront;

/// The FRAG task table (embedded tasks.txt): one row per task with the loadout gate, the
/// package recipe (flight size, station time, element offsets, escort/SEAD/ECM/TARCAP need),
/// the de-duplication band and the acceptable level of risk. Read once at start.

internal static class Tasks
{
    internal record Row(string Store, bool NoRotor, double MinSpd, int Min, int Max, int Hold, int Sep, double SeadRisk, double JamRisk,
                        bool EscRisk, bool SweepRisk, bool TarCap, double SimilarNm, int SimilarMin, int MaxSide, int Alr, bool Arm);

    internal static readonly Dictionary<string, Row> All = Read();

    static Dictionary<string, Row> Read()
    {
        var r = new Dictionary<string, Row>();
        using var s = new StreamReader(typeof(Tasks).Assembly.GetManifestResourceStream("tasks.txt")!);
        foreach (var l in s.ReadToEnd().Split('\n'))
        {
            if (l.TrimEnd('\r').Length == 0 || l[0] == '#') continue;
            var f = l.TrimEnd('\r').Split('\t');
            r[f[0]] = new(f[1] == "''" ? "" : f[1], f[2] == "1", double.Parse(f[3]), int.Parse(f[4]), int.Parse(f[5]),
                          int.Parse(f[6]), int.Parse(f[7]), double.Parse(f[8]), double.Parse(f[9]), f[10] == "1", f[11] == "1",
                          f[12] == "1", double.Parse(f[13]), int.Parse(f[14]), int.Parse(f[15]), int.Parse(f[16]), f[17] == "1");
        }
        return r;
    }
}
