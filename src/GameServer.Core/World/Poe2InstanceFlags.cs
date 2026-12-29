using System.Runtime.CompilerServices;

namespace GameServer.Core.World;

/// <summary>
/// The quest flags that belong to an area instance and not to the character: they go when she leaves it and are there again when she comes back to
/// the same one; a new instance of the area begins without them. Recorded on the official server, 28 Dec, 1.0.1, over 60 area changes:
/// <list type="bullet">
/// <item>the client's own table of them, SessionQuestFlags (605 rows): 30 of its flags were set, 27 of them went, and those of an instance she
/// came back to were on again in the same moment (G1_2, G1_4, G1_5, G1_8, G1_9, G1_11, G1_12, G1_13_1, G1_13_2). The other three, the
/// music's PoEM_Act1_Finale1 to 3, stayed through nine changes (<see cref="Stays"/>);</item>
/// <item><see cref="AlsoRecorded"/>: not in that table and gone in the same way. Six of them were seen to come back; the others belong to
/// instances she did not enter again (recorded once each);</item>
/// <item><see cref="Gone"/>: went with every change and never came back by themselves;</item>
/// <item><see cref="Owner"/>: on in every area but the town, from its entry on.</item>
/// </list>
/// The save may still hold them (a flag is saved when it is set): the entry takes them out, so an old save needs nothing. Thread-safe.
/// <c>Game_POE2_INSTANCE_FLAGS=0</c>: all flags stay with the character, as until 29 Dec 2026.
/// </summary>
public sealed class Poe2InstanceFlags
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_INSTANCE_FLAGS") != "0";

    public const string BossDefeated = "DefeatedBoss", NearWaypoint = "AchievementCheckWaypoints";

    public static readonly IReadOnlySet<string> AlsoRecorded = new HashSet<string>
    {
        "UnaSummonAllySummoned", "TreeOfSoulsRuneSpiked", "BitterGuyChildrenDestroyedPortalOpen", "BitterGuyWifeSeen", "BitterGuyHusbandDestroyable",
        "CanopyQuestBossAltarSeen", "TormentNPCChaseSucceeded",   // seen to come back
        "UnaGrimTangleSummonAllySummoned", "BitterGuyWifeDestroyable", "BitterGuyWifeDestroyedOpenPortal", "BitterGuyHusbandSeen", "ExecutionerSeen",
        "ExecutionerFemaleNPCFreed",
    };

    /// <summary>Set with the death of a quest's boss (11 of 11) and on coming near the area's waypoint or when a death unlocks one.</summary>
    public static readonly IReadOnlySet<string> Gone = new HashSet<string> { BossDefeated, NearWaypoint };

    /// <summary>On for the one whose instance it is; for a guest nothing was recorded, and by their name they are not his.</summary>
    public static readonly IReadOnlyList<string> Owner = ["IsMapOwner", "IsMapOwnerOrCouchCoopPartner"];

    /// <summary>What a death took from her with the same instance: Delwyn's hunt, which was over, is as if it had not begun (recorded once;
    /// no other flag of the instance was on, so whether a death takes all of them is not known).</summary>
    public static readonly IReadOnlyList<string> LostByDeath =
        ["TormentNPCSeen", "DelwynHuntBegins", "HuntedMonsterDefeated", "DelwynHuntedMonsterDefeatedTemp", "TormentNPCChaseSucceeded"];

    static bool Stays(string flag) => flag.StartsWith("PoEM_", StringComparison.Ordinal);

    private static readonly ConditionalWeakTable<Poe2ClientTables, IReadOnlySet<string>> Tables = [];

    /// <summary>The flags of an instance by the client's table; without that stage of the data <see cref="AlsoRecorded"/> and what
    /// <see cref="LostByDeath"/> names.</summary>
    public static IReadOnlySet<string> Of(Poe2ClientTables tables) => Tables.GetValue(tables, static t =>
    {
        var bound = new HashSet<string>(AlsoRecorded.Concat(LostByDeath).Concat(Owner), StringComparer.Ordinal);
        if (!t.Counts.ContainsKey("SessionQuestFlags") || !t.Counts.ContainsKey("QuestFlags")) return bound;
        using var flags = t.Read("QuestFlags");
        using var rows = t.Read("SessionQuestFlags");
        var names = flags.RootElement.EnumerateArray().Select(r => r.GetProperty("Id").GetString()!).ToArray();
        bound.UnionWith(rows.RootElement.EnumerateArray().Select(r => names[r.GetProperty("QuestFlag").GetInt32()]).Where(f => !Stays(f)));
        return bound;
    });

    private readonly Dictionary<string, Dictionary<string, HashSet<string>>> _instances = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = [];
    private const int Kept = 512;

    /// <summary>The flags <paramref name="character"/> has on entering the instance: the saved ones without any instance's, and those this one
    /// kept for her. The first to enter an instance owns it.</summary>
    public IReadOnlyList<string> Enter(string instance, string character, bool town, IEnumerable<string>? saved, IReadOnlySet<string> bound)
    {
        var flags = (saved ?? []).Where(f => !bound.Contains(f) && !Gone.Contains(f)).ToList();
        lock (_instances)
        {
            bool owner = !_instances.TryGetValue(instance, out var people);
            if (people is null)
            {
                _instances[instance] = people = new(StringComparer.Ordinal);
                _order.Enqueue(instance);
                // Auth names every new instance anew, so an old one's are only memory.
                if (_order.Count > Kept) _instances.Remove(_order.Dequeue());
            }
            if (!people.TryGetValue(character, out var kept)) people[character] = kept = !town && owner ? [.. Owner] : [];
            return [.. flags, .. kept];
        }
    }

    /// <summary>Her flags have changed in the instance: what is the instance's of them stays with it.</summary>
    public void Note(string instance, string character, IEnumerable<string> flags, IReadOnlySet<string> bound)
    {
        lock (_instances)
            if (_instances.TryGetValue(instance, out var people)) people[character] = [.. flags.Where(bound.Contains)];
    }
}
