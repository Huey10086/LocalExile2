using GameServer.Core.Protocol;

namespace GameServer.Core.World;

/// <summary>
/// NPC barks the server plays (S→C 0x1f2, <see cref="Protocol.Instance.InstanceNpcsPoe2.TextAudio"/>): unprompted
/// NPCTextAudio lines with voice and subtitle that no client script plays, so the server must send them. Table rows are the
/// running build's (<see cref="Poe2Build"/>). Agents/docs/poe2-npcs.md ("Barks") lists every Act 1 line and who plays it.
/// <para>Most Act 1 barks are the client's own: a ProximityTrigger or a timer in the NPC's .ot calls PlayTextAudio
/// (Leitis' LeitisWildShout_Random on her radius 250 trigger, the Tree's Una UnaTreeIdleCallOut / UnaTreeKeepGoing),
/// and the bosses' lines are in their skill events (CTS1BossFightStart's intro, the moves, Life on_death). For those
/// the server only creates the object in the right state and sends the action.</para>
/// </summary>
public static class Poe2Barks
{
    /// <summary>A bark played when the player comes within <paramref name="RadiusCells"/> grid cells (a circle,
    /// dx² + dy² ≤ r²) of an object of type <paramref name="TypePath"/>, while the player has not
    /// <paramref name="DisableFlag"/>: one of <paramref name="Lines"/> (NPCTextAudio rows) said by the NPCs row
    /// <paramref name="NpcRow"/>, at each entry into the circle (the client drops a repeat within the row's cooldown).</summary>
    public sealed record ProximityBark(string TypePath, ushort NpcRow, IReadOnlyList<ushort> Lines, int RadiusCells, string? DisableFlag);

    /// <summary>
    /// The Hooded One bound in the Tree of Souls (the Grelwood, G1_4; NPCs row 299, 300 in
    /// build 26744644, <c>Metadata/NPC/Four_Act1/HoodedMentorOldForestInTree</c>), not the Riverbank or Clearfell: his only lines are
    /// NPCTextAudio 7624–7626 (26744644: 7704–7706, which are Balbala's in 1.0) HoodedOneHelpWild1–3 ("Mortal! Please...!",
    /// "Help me...!", "Free me...!"; his NPCs row,
    /// <c>_7</c> priority 1, <c>_8</c> 100000 ms cooldown, <c>_14</c> chance 100). No client file plays them: neither his
    /// .ot nor hoodedmentor.ao, HoodedMentorController.ot or any NPCTalk / NPCConversations / DialogueEvent row names
    /// them, and his .ot has no server ProximityTrigger (BaseEvents server_only parts are not shipped).
    /// <para>What the data gives for the approach is his .ot's client ProximityTrigger: radius 50, condition
    /// "local_player", disable_quest_flag TreeOfSoulsMentorReleased, on_triggered ShowTitleCard( TitleCardTreeOfSouls ).
    /// The client tests a trigger in grid cells around the object's grid position (Positioned +0x444/+0x448;
    /// <c>0x141dbb8c0</c> builds the box position ± radius, <c>0x141dbae20</c> tests dx² + dy² ≤ radius² at
    /// <c>0x141dbb164</c>). The bark is sent on that same approach: that the real server uses this trigger for it, and
    /// which of the three lines it picks (here a uniform pick), are not in the client files. The official server does not play
    /// them: none of the three in 9 approaches recorded on 28 Dec (1.0.1), nor in the 8 visits of the 1.0 log (2026-12-11 to
    /// 12-20). So they are only sent with <see cref="TreeCries"/>.</para>
    /// </summary>
    public static readonly ProximityBark HoodedOneInTree = new("Metadata/NPC/Four_Act1/HoodedMentorOldForestInTree",
        (ushort)299, [7624, 7625, 7626], 50, "TreeOfSoulsMentorReleased");

    /// <summary><c>Game_POE2_TREE_CRIES=1</c> sends <see cref="HoodedOneInTree"/>'s lines, as until 28 Dec 2026.</summary>
    public static bool TreeCries { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_TREE_CRIES") == "1";

    /// <summary>The Riverbank's wounded man calls her over (<see cref="Poe2WoundedMan.CallLine"/>), until his scene.</summary>
    public static readonly ProximityBark WoundedMan = new(Poe2QuestObjects.WoundedMan, Poe2WoundedMan.NpcRow, [Poe2WoundedMan.CallLine],
        Poe2WoundedMan.CallReach, Poe2WoundedMan.Attacked);

    public static IReadOnlyList<ProximityBark> Proximity => [.. TreeCries ? [HoodedOneInTree] : (ProximityBark[])[], .. Poe2WoundedMan.Speaks ? [WoundedMan] : (ProximityBark[])[]];

    /// <summary>The proximity bark of an object type, or null.</summary>
    public static ProximityBark? Of(string typePath) =>
        Proximity.FirstOrDefault(b => string.Equals(b.TypePath, typePath, StringComparison.OrdinalIgnoreCase));
}
