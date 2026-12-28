namespace GameServer.Core.World;

/// <summary>
/// The rares a room places by a named point: "rare:", "rare-" (the Witch Hut's Areagne) or "rarenoname:" and the
/// MonsterVarieties Id, after an optional "force:". What "noname" changes is a
/// rare's name, which the server does not send. A "force:" point without one of these is no rare and is not read here.
/// </summary>
public static class Poe2NamedRares
{
    static readonly string[] Prefixes = ["rare:", "rare-", "rarenoname:"];

    const string M = "Metadata/Monsters/";

    /// <summary>The flag each one's death sets: that of the map pin (MapPins) which shows it as done. The pin has the rare's name
    /// (Og, Rashida, Yseld, Locust Master) or its place's (The Winter Henge, Ant's Nest; Narag's Hut, whose
    /// recruits' pin has the flag of his death). No table of the client links the variety to the flag.</summary>
    public static readonly IReadOnlyDictionary<string, string> KillFlags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [M + "Wraith/WraithSpookyFireLANDMARK"] = "G1_13_2FlameWraithDefeated",
        [M + "Werewolves/Conquerors/WerewolfProwlerLANDMARK"] = "G1_13_1FrostwolfDefeated",
        [M + "BoneCultists/OgTheMangler/OgTheManglerLandmarkRare"] = "G2_5_1OgTheManglerDefeated",
        [M + "BoneCultists/BoneCultist_Zealots/LocustMaster/LocustMasterofLelagLengLANDMARK"] = "G2_9_2LocustmasterDefeated",
        [M + "BoneCultists/BoneCultists_Savage/BoneCultistSavageLANDMARK"] = "G2_10_1RashidaDefeated",
        [M + "AntCarrierMonster/AntCarrierLANDMARK__"] = "G3_2_1AntRareDefeated",
        [M + "VaalSavage/VaalSavageShamanLandmarkNamed"] = "WaterwaysRareKilled",
    };

    /// <summary>The variety a point's name places as a rare, or null.</summary>
    public static string? VarietyOf(string point)
    {
        string name = point.StartsWith("force:", StringComparison.Ordinal) ? point["force:".Length..] : point;
        return Prefixes.FirstOrDefault(p => name.StartsWith(p + "Metadata/Monsters/", StringComparison.Ordinal)) is { } prefix ? name[prefix.Length..] : null;
    }

    /// <summary>The rares among a level's points, each once on its cell.</summary>
    public static IEnumerable<Poe2Areas.PlacedObject> In(IEnumerable<Poe2Bosses.RoomPoint> points) =>
        points.Where(p => VarietyOf(p.Name) is not null)
            .Select(p => new Poe2Areas.PlacedObject(VarietyOf(p.Name)!, null, null, p.X, p.Y, p.Angle))
            .DistinctBy(o => (o.Type, o.X, o.Y));
}
