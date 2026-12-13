namespace RankSHelper;

// Bear's S-rank intervals in hours, grouped from RankSHelperExtra/Resources/hunts.json.
// Keep an explicit list so a new hunt with unknown rules uses the server's own window.
internal readonly record struct BearIntervals(double Delay, double Window, double MaintDelay, double MaintWindow)
{
    internal static BearIntervals? For(string key) => key switch
    {
        "Laideronnette" or "The Garlok" => new(42, 6, 25.2, 3.6),
        "Wulgaru" or "Lampalagua" => new(67, 11, 40.2, 6.6),
        "Mindflayer" or "Croakadile" => new(50, 1, 30, 0.6),
        "Thousand-cast Theda" or "Zona Seeker" => new(57, 8, 34.2, 4.8),
        "Brontes" => new(67, 10, 40.2, 6),
        "Nunyunuwi" => new(44, 10, 26.4, 6),
        "Minhocao" => new(57, 6, 34.2, 3.6),
        "Croque-Mitaine" or "Bonnacon" => new(65, 10, 39, 6),
        "Nandi" => new(47, 6, 28.2, 4),
        "Chernobog" => new(65, 6, 39, 3.6),
        "Safat" or "Agrippa the Mighty" => new(60, 24, 36, 14.4),
        "Kaiser Behemoth" or "Senmurv" or "Gandarewa" or "The Pale Rider" or "Bird of Paradise" or "Leucrotta" or
        "Udumbara" or "Bone Crawler" or "Salt and Light" or "Okina" or "Gamma" or "Orghana" or
        "Tyger" or "Forgiven Pedantry" or "Tarchia" or "Aglaope" or "Ixtab" or "Gunitt" or
        "Burfurlur the Canny" or "Sphatika" or "Armstrong" or "Ruminator" or "Ophioneus" or "Narrow-rift" or
        "Kirlirger the Abhorrent" or "Ihnuxokiy" or "Neyoozoteel" or "Sansheya" or "Atticus the Primogenitor" or
        "The Forecaster" => new(84, 48, 50.4, 28.8),
        _ => null,
    };
}
