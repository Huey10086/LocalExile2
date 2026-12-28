using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Whether the client lets a player click an NPC. A town places every variant of a person at once, and the client's .ot
/// scripts (<c>on_or_create_state_*</c>, <c>create_transitioned</c>) call DisableTargetable() on the ones that are not there
/// for this player. The conditions are read from the 1.0 client's .ot files (Steam build 27491293): every NPC the server
/// places in Act 1 whose .ot calls DisableTargetable(), except the wounded man (a quest object, Poe2QuestObjects) and
/// Lachlann, Metadata/Monsters/NPC/BitterGuy: his .ot disables him for good when he is built, but his options are keyed on
/// him, and what opens them on the real server is not known.
/// </summary>
public static class Poe2NpcTargets
{
    const string Folder = "Metadata/NPC/Four_Act1/";

    // Shown with visible 1 unless hide is 1: IfState( hide, 1, DisableTargetable, EnableTargetable ).
    // A state the object does not have hides nobody.
    static bool Shown(ServerObjectPoe2 o) => o.State("visible") != 0 && o.State("hide") != 1;

    static readonly IReadOnlyDictionary<string, Func<ServerObjectPoe2, bool>> Rules =
        new Dictionary<string, Func<ServerObjectPoe2, bool>>(StringComparer.OrdinalIgnoreCase)
        {
            // Asleep (convulse 0) he is shown, but cannot be clicked. Una beside him, with the same states, can.
            [Folder + "HoodedMentorInjured"] = o => Shown(o) && o.State("convulse") != 0,
            [Folder + "HoodedMentor"] = Shown,
            [Folder + "HoodedMentorAfterIronCount"] = Shown,
            [Folder + "HoodedMentorVisitedAct2"] = Shown,
            [Folder + "HoodedMentorOldForestInTree"] = o => !Transitioned(o),
            [Folder + "Una"] = Shown,
            [Folder + "UnaHoodedOneInjured"] = Shown,
            [Folder + "UnaAfterHealHoodedMentor"] = Shown,
            [Folder + "UnaAfterIronCount"] = Shown,
            [Folder + "UnaVisitedAct2"] = Shown,
            [Folder + "FinnHoodedMentorInjured"] = Shown,
            // visible 0 hides him only while return is 0.
            [Folder + "Finn"] = o => o.State("visible") != 0 || o.State("return") == 1,
            [Folder + "RenlyIntro"] = o => !Transitioned(o),
            // At the forge once the other has walked there.
            [Folder + "Renly"] = o => o.State("visible") != 0 && (o.TransitionFlag is null || Transitioned(o)),
            [Folder + "RenlyAfterIronCount"] = Shown,
            [Folder + "RenlyVisitedAct2"] = Shown,
            [Folder + "ExecutionerFemaleNPCTown"] = Shown,
            [Folder + "BitterGuyGate"] = Shown,

            // The Tree of Souls. The fallen Hooded One: create_untransitioned and create_state_released_1 disable him, and
            // nothing in his .ot enables him.
            [Folder + "HoodedMentorOldForest"] = _ => false,
            [Folder + "UnaTreeSummonKneeling"] = o => o.State("spikesused") == 1 && Shown(o),
            // Out of the portal (spawned 1), until she walks to the kneeling one.
            [Folder + "UnaTreeSummon"] = o => o.State("spawned") == 1 && Shown(o) && o.State("walk") == 0,
            // Her song (sing 1) disables her only until its clip ends.
            [Folder + "UnaGrimTangleSummon"] = o => o.State("spawned") == 1,
            // In emerged 0 only Freythorn's Finn is disabled.
            [Folder + "FinnCanopy"] = o => o.State("emerged") == 1 && o.State("depart") != 1,
            [Poe2QuestObjects.Risu] = o => o.State("freed") == 1 && o.State("hide") != 1,
            [Poe2QuestObjects.HoodedMentorDigsite] = o => o.State("targetable") == 1,
            [Poe2QuestObjects.AlvaZiggurat] = o => o.State("spawned") == 1,
            [Folder + "FinnHuntingGrounds"] = o => o.State("depart") != 1,
            // Leitis: targetable = false until released 3; gone once transitioned.
            [Folder + "ExecutionerFemaleNPC"] = o => o.State("released") == 3 && !Transitioned(o),
            // Glyphs behind a checkpoint state (VampireGlyphAct1 is League/Conquerors/VampireGlyph.ot).
            [Folder + "FlameWraithGlyph"] = o => o.State("unlocked") == 1,
            [Folder + "VampireGlyphAct1"] = o => o.State("unlocked") == 1,

            // The Cradle: hidden until the sarcophagus is used; Innocence until his talk, the Hooded One from the transfer on.
            [Poe2QuestObjects.InnocenceCradle] = o => o.State("targetable") == 1 && o.State("transfer") == 0,
            [Poe2QuestObjects.HoodedMentorCradle] = o => o.State("transfer") > 0 && o.State("portal") == 0,
        };

    static bool Transitioned(ServerObjectPoe2 o) => o.TransitionState == 2;

    /// <summary>Whether a player can click this NPC in its present states, or null for a type without a rule.</summary>
    public static bool? Clickable(ServerObjectPoe2 npc) => Rules.TryGetValue(npc.TypePath, out var rule) ? rule(npc) : null;
}
