namespace DcsFront;

/// Pilot surnames and first initials per culture - the pools a Setup picks from (Setup.Names, RedNames, BlueNames).
/// Editing names never means editing the order of battle. Depends on: nothing.
static class Callsigns
{
    public static readonly string[] UsNames = ["Miller", "Brooks", "Hayes", "Carter", "Walsh", "Reed", "Foster", "Bennett", "Hughes", "Price", "Coleman", "Ward", "Morgan", "Bell", "Cooper", "Russell", "Griffin", "Diaz", "Kelly", "Sanders", "Murphy", "Ross", "Perry", "Long", "Powell", "Jenkins", "Barnes", "Fisher", "Henderson", "Graham"];

    public static readonly string[] UsFirst = ["J.", "M.", "D.", "S.", "R.", "K.", "T.", "A.", "C.", "B."];

    public static readonly string[] GeoNames = ["Beridze", "Kapanadze", "Gelashvili", "Maisuradze", "Giorgadze", "Lomidze", "Tsiklauri", "Bolkvadze", "Nikoladze", "Khutsishvili"];

    public static readonly string[] RedNames = ["Ivanov", "Smirnov", "Kuznetsov", "Popov", "Vasilyev", "Petrov", "Sokolov", "Mikhailov", "Novikov", "Fedorov", "Morozov", "Volkov", "Alekseev", "Lebedev", "Semenov", "Egorov", "Pavlov", "Kozlov", "Stepanov", "Nikolaev"];
}
