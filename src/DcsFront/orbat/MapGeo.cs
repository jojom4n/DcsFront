namespace DcsFront;

/// Geography of a map that is not an order of battle: the mountain passes the 512 m grid does not yield, the
/// railway in running order and the bridges worth a target. Keyed by the map name, so every campaign on that
/// map - declared or generated - stands on the same ground.
static class MapGeo
{
    public record Geo((string A, string B, string Name)[] Passes, (string A, string B)[] Snow, string SnowText,
        string[][] Rail, (string Name, double Lat, double Lon)[] Bridges, double[]? TownBox = null);

    static readonly Geo None = new([], [], "", [], []);

    public static Geo Of(string map) => map switch
    {
        "Caucasus" => Caucasus,
        "PersianGulf" => new Geo([], [], "", [], GulfBridges),
        // the Syria map reaches over Cyprus: an island across the sea is no ground for a Golan war,
        // so the towns of the road network stop at the coast of the mainland
        "Syria" => new Geo([], [], "", [], SyriaBridges, [-900000, 900000, -200000, 900000]),
        _ => None,
    };

    // ---------- Caucasus ----------
    // passes the 512 m grid does not yield
    static readonly (string A, string B, string Name)[] Passes = [("Alagir", "Java", "Roki Tunnel"), ("Vladikavkaz", "Kazbegi", "Darial"), ("Kazbegi", "Pasanauri", "Jvari Pass")];

    // rail lines (stations in running order, branches as their own line): coastal railway Tuapse–Sochi–Sukhumi–Zugdidi,
    // Transcaucasian railway Senaki–Kutaisi–Tbilisi, Batumi-/Poti lines, North Caucasus Mineralnye Vody–Prokhladny–Vladikavkaz.
    static readonly string[][] RailLines =
    [
        ["Golovinka", "Loo", "Dagomys", "Sochi", "Hosta", "Adler", "Veseloe", "Gagra", "Gudauta", "Psyrtsha", "Sukhumi", "Ochamchira", "Gali", "Zugdidi",
         "Senaki", "Abasha", "Samtredia", "Kutaisi", "Zestafoni", "Shrosha", "Khashuri", "Gori", "Kaspi", "Mtskheta", "Tbilisi", "Lilo", "Sagarejo"],
        ["Ochamchira", "Tkvarcheli"], ["Senaki", "Poti"], ["Samtredia", "Lanchhuti", "Zemo-natanebi", "Kobuleti", "Batumi"], ["Zemo-natanebi", "Ozurgeti"],
        ["Kutaisi", "Tkibuli"], ["Zestafoni", "Chiatura", "Sachhere"], ["Gori", "Tskhinvali"], ["Tbilisi", "Rustavi"], ["Tbilisi", "Marneuli"],
        ["Vladikavkaz", "Beslan", "Elhotovo", "Prohladniy", "Novopavlovsk", "Georgievsk", "Mineral'nye Vody", "Pyatigorsk", "Essentuki", "Kislovodsk"],
        ["Prohladniy", "Nartkala", "Nal'chik"], ["Prohladniy", "Ekaterinogradskaya", "Mozdok"], ["Beslan", "Nazran", "Karabulak"], ["Beslan", "Alagir"],
    ];

    // bridges (Lat, Lon): hang off the nearest edge of the road network
    static readonly (string Name, double Lat, double Lon)[] Bridges =
    [
        ("Inguri Bridge Rukhi", 42.552, 41.806), ("Kodori Bridge", 42.832, 41.180), ("Gumista Bridge Sukhumi", 43.030, 40.960),
        ("Psou Bridge", 43.385, 40.005), ("Rioni Bridge Poti", 42.150, 41.690), ("Rioni Bridge Samtredia", 42.165, 42.350),
        ("Kura Bridge Gori", 41.980, 44.100), ("Aragvi Bridge Mtskheta", 41.845, 44.715), ("Liakhvi Bridge", 42.150, 43.990),
        ("Roki Tunnel", 42.640, 44.000), ("Darial Bridge", 42.760, 44.630), ("Tskhenis Bridge", 42.230, 42.540),
    ];

    static readonly Geo Caucasus = new(Passes, [("Kazbegi", "Pasanauri"), ("Alagir", "Java")], "Jvari Pass and Roki Tunnel", RailLines, Bridges);

    static readonly (string Name, double Lat, double Lon)[] GulfBridges =
        [("Al Maktoum Bridge (Dubai Creek)", 25.255, 55.322), ("Al Garhoud Bridge", 25.237, 55.341), ("Al Maqta Bridge (Abu Dhabi)", 24.410, 54.493)];

    static readonly (string Name, double Lat, double Lon)[] SyriaBridges =
    [
        ("Daughters of Jacob Bridge", 33.008, 35.627), ("Sheikh Hussein Bridge", 32.498, 35.573), ("Yarmouk Bridge Ramtha", 32.585, 36.030),
        ("Orontes Bridge Rastan", 34.928, 36.733), ("Orontes Bridge Hama", 35.135, 36.750), ("Orontes Bridge Jisr ash-Shughur", 35.812, 36.318),
        ("Afrin River Bridge", 36.510, 36.865), ("Asi Bridge Antakya", 36.204, 36.160), ("Ceyhan River Bridge", 37.030, 35.815),
    ];

    // ---------- Persian Gulf: what counts as land ----------
    // Iranian coast, just before the beach (Qeshm, Hormuz, Larak lie above it): north of it = Iran
    static readonly (double Lon, double Lat)[] IranCoast = [(50.0, 29.6), (51.0, 28.4), (52.0, 27.6), (53.0, 26.95), (53.7, 26.6), (54.4, 26.4), (55.2, 26.5), (55.9, 26.58),
        (56.2, 26.75), (56.5, 26.95), (56.9, 26.7), (57.2, 26.2), (57.5, 25.7), (58.0, 25.5), (59.5, 25.3)];
    // Emirates + Musandam + Batina coast (Oman), just off the coast; islands lie outside
    static readonly (double Lon, double Lat)[] Arabia = [(51.8, 24.0), (52.6, 24.25), (53.6, 24.2), (54.25, 24.47), (54.36, 24.56), (54.5, 24.59), (54.68, 24.66), (54.7, 24.83), (54.85, 24.9), (55.0, 25.06), (55.15, 25.17), (55.3, 25.33), (55.6, 25.62), (55.95, 25.85),
        (56.1, 26.12), (56.22, 26.42), (56.5, 26.42), (56.45, 26.0), (56.42, 25.6), (56.45, 25.0), (56.9, 24.4), (57.4, 23.9), (57.4, 22.5), (51.8, 22.5)];
    // Iranian islands (Lat, Lon, radius km)
    static readonly (double Lat, double Lon, double Km)[] Islands = [(25.875, 55.03, 7), (26.26, 55.30, 5), (26.24, 55.15, 4), (25.91, 54.54, 5), (26.29, 54.52, 5), (26.53, 53.98, 12),
        (26.80, 53.36, 12), (26.68, 53.62, 5), (26.86, 56.36, 6), (27.06, 56.46, 6)];
    public static bool GulfLand(double lat, double lon) => lat > Scenario.LineLat(IranCoast, lon) || Islands.Any(i => Math.Pow((lat - i.Lat) * 111, 2) + Math.Pow((lon - i.Lon) * 100, 2) < i.Km * i.Km)
        || Scenario.In(Arabia, lon, lat);
}
