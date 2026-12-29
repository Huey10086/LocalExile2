namespace GameServer.Core.World;

/// <summary>Local, opt-in campaign challenge on the generated Trial of Chaos level.
/// The three campaign bosses come from G3_10. Their order is a server-side variant.
/// The separate pinnacle Trialmaster arena never counts towards this challenge.</summary>
public static class Poe2ChaosTrial
{
    public const string Airlock = "G3_10_Airlock", Arena = "G3_10";
    public const string Key = "Metadata/Items/QuestItems/UltimatumKeyQuest";
    public const string Held = "UltimatumQuestKeyHeld", Consumed = "UltimatumDeleteQuestKey";
    public const string Opened = "UltimatumOpened", Running = "QuestUltimatumInProgress";
    // Spelling matches QuestStates row 681.
    public const string Cleared = "UtlimatumTrialComplete";
    public const string Chimera = "Metadata/Monsters/ChimeraWetlandsBoss/ChimeraWetlandsBoss";
    public const string Wetlands = "G3_5";

    public sealed record Wave(string Variety, string Name)
    {
        public string Placement => "chaos-trial/" + Variety;
    }

    public static IReadOnlyList<Wave> Waves { get; } = Array.AsReadOnly(new Wave[]
    {
        new("Metadata/Monsters/Bird2/MutantBird2", "Chetza"),
        new("Metadata/Monsters/ChaosGodOwlBoss/ChaosGodOwlBoss__", "Bahlak"),
        new("Metadata/Monsters/Ultimatum/ChimeraUltimatumBoss__", "Uxmal"),
    });
}
