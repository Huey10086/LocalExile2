namespace GameServer.Core.World;

/// <summary>Server-side challenge roster. Never use a shared monster ID as a completion flag.</summary>
public static class Poe2HigherTrials
{
    public const string Twins = "Sanctum_2", Ashar = "Sanctum_3", Zarokh = "Sanctum_4";
    private const string Path = "Metadata/Monsters/MarakethSanctumTrial/Boss/";
    public static bool IsFloor(string? id) => id is Twins or Ashar or Zarokh;
    public static string Slot(string id) => "trial/guardian/" + id;
    public static IReadOnlyList<string> Guardians(string? id) => id switch
    {
        Twins => [Path + "SentinelMaceBoss__", Path + "SentinelUnarmedBoss__"],
        Ashar => [Path + "Shakari/Shakari_"],
        Zarokh => ["Metadata/Monsters/ApparitionBoss/SilentSpiresApparition"],
        _ => []
    };
}
