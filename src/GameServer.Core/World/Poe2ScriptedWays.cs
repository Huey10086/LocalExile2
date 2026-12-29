using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The ways a script of the real server opens (<see cref="Poe2Areas.PlacedObject.Scripted"/>) that this server opens too.
/// Where each leads is the level graph's (teleportN, entranceN). No client file holds the script, so when it opens is
/// inferred from what the client does hold, named per row; a way without a row stays closed.
/// </summary>
public static class Poe2ScriptedWays
{
    const string Misc = "Metadata/MiscellaneousObjects/", Act3 = "Metadata/Terrain/Gallows/Act3/", Act6 = "Metadata/Terrain/Gallows/Act6/";

    /// <summary>The door before the Beast's arena in the Nexus of Nightmare: InteractionAction, state open 0, and
    /// on_state_open_1 plays the opening and ends its targeting, so a click sets it.</summary>
    public const string BeastArenaDoor = Act6 + "6_6_2/Objects/BeastArenaDoor";

    /// <summary>The Beast's first phase, which stands in the first arena; the second stands in the next (the rooms' mapboss2 and
    /// mapboss1 points, by WorldAreas' order of the area's bosses).</summary>
    public const string BeastPhase1 = "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1";

    /// <summary>The sluice gate's lever above Mektul's arena in the Molten Vault: InteractionAction, state lever_pulled 0,
    /// and on_state_lever_pulled_1 plays the pull; create_state_lever_pulled_1 ends its targeting.</summary>
    public const string SluiceLever = "Metadata/Monsters/VaalForgeMaster/Objects/VaalForgeMasterSluceLever";

    /// <summary>The objects whose click sets no flag but opens the way that waits for it (<see cref="Opener.By"/>), each with
    /// the state the click takes from 0 to 1.</summary>
    public static readonly IReadOnlyDictionary<string, string> Openables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [BeastArenaDoor] = "open", [SluiceLever] = "lever_pulled",
    };

    /// <summary>The ways on that a room's <c>hide_teleports</c> sector hides from who stands before them, each with the boss of that arena, by area
    /// and what opens the way (<see cref="Opener"/>'s flag or variety) or, for one always open, where it leads. The ground outside the sector is
    /// 50 to 300 cells off. On the boss's death the client deletes the sector (BossBase.ot, arena_sector_destruction).</summary>
    public static readonly IReadOnlyDictionary<(string Area, string Way), string> HiddenInArena = new Dictionary<(string, string), string>
    {
        [("G1_13_2", "G1_14")] = "Metadata/Monsters/GuillotineExecutioner/GuillotineExecutioner",       // 1_13 exit_manor_*.arm (three); open from Leitis' release on (Captive)
        [("G2_3", "OpenTheDesertGatesKilledBoss")] = "Metadata/Monsters/PerennialKingHumanBoss",         // 2_3 boss_endcap.arm, into the canyon
        [("G3_5", "G3_6_1")] = "Metadata/Monsters/ChimeraWetlandsBoss/ChimeraWetlandsBoss",              // 3_5 exit_01.arm
        [("G3_12", LiftFlag)] = "Metadata/Monsters/VaalSunWorshipper/VaalSunWorshipperBoss",             // 3_12 boss_01 to 04.arm, the lift
        [("G6_6_2", BeastPhase1)] = BeastPhase1,                                                         // 6_6_2 boss.arm, to the second arena
    };

    /// <summary>The boss in whose arena the client hides this way on, or null.</summary>
    public static string? ArenaBoss(string area, AreaTransitionObjectPoe2 exit) =>
        (exit.OpenFlag is { } flag && flag != Captive.Flag ? flag : exit.OpenedBy ?? Poe2Areas.ByHash(exit.DestinationHash16)?.Id) is { } way ? HiddenInArena.GetValueOrDefault((area, way)) : null;

    /// <summary>What opens a way: a quest flag, or (<paramref name="By"/>) this object's use or this monster variety's death
    /// in the same instance.</summary>
    /// <param name="Sets">Quest flags that taking the way sets.</param>
    /// <param name="Drops">Quest flags that taking the way takes back.</param>
    /// <param name="Landing">The named point of the next area's rooms where it ends, when it is not beside a way back.</param>
    /// <param name="End">For a way the level starts closed ("teleportNdisabled", which has no target of its own): the type of
    /// the object where it ends.</param>
    /// <param name="Telepad">For a way whose line names no telepad: the one of the level where it ends.</param>
    public sealed record Opener(string? Flag, string? By, string Evidence, string[]? Sets = null, string[]? Drops = null, string? Landing = null,
        string? End = null, int? Telepad = null);

    /// <summary>The point before the Ziggurat's door where a character comes to the refuge.</summary>
    public const string BeforeTheZiggurat = "entrance1";

    /// <summary>Whether a character with these flags comes to the refuge before its door: sent there by Doryani on the beach,
    /// and not inside yet (QuestStates 1571 "Speak to Doryani", 1570 "Enter the Ziggurat Refuge").</summary>
    public static bool ComesBeforeTheZiggurat(string area, IReadOnlySet<string> flags) => area == "G_Endgame_Town"
        && flags.Contains(EndgameWayFlag) && !flags.Contains("EnteredZigguratEntrance");

    /// <summary>The flag of Doryani's first talk on the beach after the Beast, which opens the way to the refuge.</summary>
    public const string EndgameWayFlag = "A6BeastDoryaniSpokenTo";

    /// <summary>Whether a dialogue script takes that way (his "Travel to Utzaal").</summary>
    public static bool TakesEndgameWay(string? script) =>
        script?.Contains("globals.endgame_transition.TriggerInteraction(", StringComparison.Ordinal) == true;

    /// <summary>The flag Alva's activate_lift sets.</summary>
    public const string LiftFlag = "MakeTimePortalVisible";

    /// <summary>Whether a dialogue script starts the lift (Alva's "Investigate Platform").</summary>
    public static bool ActivatesLift(string? script) =>
        script?.Contains($"CallOnBoth({Poe2ClientFunctions.ActivateLift})", StringComparison.Ordinal) == true;

    /// <summary>The way in the middle of Ketzuli's arena, up the lift; the arena's other unlabelled ways are not served (they
    /// would lead out of the fight).</summary>
    static readonly Opener Lift = new(LiftFlag, null,
        "QuestStates 247 \"Alva has activated an elevator ... Ride it up\" needs only this flag; town_01.arm has entrance6, its connection to the temple, by the time portal",
        Landing: "entrance6");

    static bool InKetzulisArena(string area, Poe2Areas.PlacedObject o) => area == "G3_12" && o is { Way: null, Room: { } room }
        && o.Type == Misc + "AreaTransition_Animate" && room.Contains("/3_12/Rooms/unique/boss_", StringComparison.OrdinalIgnoreCase);

    /// <summary>The way out of the Domes, behind the Sea Gate ("entrance2disabled"; the area's way in is of the same type).</summary>
    static readonly Opener SeaGate = new(Poe2QuestObjects.SeaGateOpened, null,
        "QuestStates 548 \"Use the lever to open the Sea Gate\", 547 \"Enter the Square of the Saviour\" (this flag)");

    static bool BehindTheSeaGate(string area, Poe2Areas.PlacedObject o) =>
        area == "G5_15" && o.Way == "entrance2disabled" && o.Type == Misc + "AreaTransition_Animate";

    /// <summary>On unless <c>Game_POE2_CAPTIVES_WAY=0</c>: the way on from Ogham Village is open from the start then, as before.</summary>
    public static bool CaptivesWay { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CAPTIVES_WAY") != "0";

    /// <summary>The way on from Ogham Village, behind the Executioner ("entrance2disabled"; the area's way in is of the same type).</summary>
    static readonly Opener Captive = new("ExecutionerFemaleNPCFreed", null,
        "recorded on the official server, 28 Dec, 1.0.1, once: created in the frame Leitis was released (6588.071), 30 s after his death; before that it was not sent "
        + "to a character who stood 41 cells from it for 7 s");

    static bool BehindTheExecutioner(string area, Poe2Areas.PlacedObject o) =>
        CaptivesWay && area == "G1_13_2" && o.Way == "entrance2disabled" && o.Type == Misc + "AreaTransition_Animate";

    /// <summary>The opening in the watchtower of Plunder's Point, down to the Deserted Post. The wall before it (ExpeditionPlundersPointDoor:
    /// TriggerableBlockage start_blocked, state expedition_detonated) goes with the expedition's detonation.</summary>
    static readonly Opener Watchtower = new("Act4TreasureDestinationExpeditionEncounterDetonated", null,
        "the wall's state expedition_detonated; no client file holds the script that opens the way");

    static bool BehindTheWatchtowersWall(string area, Poe2Areas.PlacedObject o) => area == "G4_13" && o is { Way: "link", Room: { } room }
        && room.Contains("/4_13/", StringComparison.OrdinalIgnoreCase);

    /// <summary>The way behind Jamanra's arena into the canyon where the sandstorm rises ("teleport1disabled"; the area's other ways are of
    /// the same type).</summary>
    static readonly Opener Canyon = new("OpenTheDesertGatesKilledBoss", null,
        "Asala's \"Pursue the Enemy\" (NPCTalk) needs his kill flag, and her path (MatriarchGatesPath_Tower, MatriarchGatesPath_Chase) goes on through it; "
        + "that the way opens with the flag is inferred", Telepad: 1);

    static bool IntoTheCanyon(string area, Poe2Areas.PlacedObject o) =>
        area == "G2_3" && o.Way == "teleport1disabled" && o.Type == Misc + "AreaTransition_Animate";

    /// <summary>The way beside the tomb in the Mausoleum of the Praetor, down to its secret room ("teleport1disabled"; the arena's closed way
    /// is of the same type).</summary>
    static readonly Opener SecretTomb = new(null, Poe2SwitchDoors.MausoleumSwitch,
        "the tomb (MausoleumSecretEntrance) opens over it and its switch stands in the same room; telepad 1 is in the secret room, which nothing else leads to",
        Telepad: 1);

    static bool UnderTheTomb(string area, Poe2Areas.PlacedObject o) =>
        area == "G1_8" && o.Way == "teleport1disabled" && o.Type == Misc + "AreaTransition_Animate";

    /// <summary>The portals behind Draven and Asinia: their .ot's show_flag. Recorded on the official server, 28 Dec, 1.0.1: the flag and the
    /// opening 3.16 s after his death and 3.50 s after hers (once each).</summary>
    public static readonly IReadOnlyDictionary<string, (string Killed, string Flag, double Seconds)> Portals = new Dictionary<string, (string, string, double)>
    {
        ["G1_8"] = ("BitterGuyHusbandDefeated", "BitterGuyWifeDestroyedOpenPortal", 3.16),
        ["G1_9"] = ("BitterGuyWifeDefeated", "BitterGuyChildrenDestroyedPortalOpen", 3.50),
    };

    static bool IsPortal(string area, Poe2Areas.PlacedObject o) => AreaTransitionObjectPoe2.PortalExits && Portals.ContainsKey(area)
        && (string.Equals(o.Type, AreaTransitionObjectPoe2.MausoleumPortal, StringComparison.OrdinalIgnoreCase) || string.Equals(o.Type, AreaTransitionObjectPoe2.TombPortal, StringComparison.OrdinalIgnoreCase));

    const string LeaveDream = "its name (the boss' exit) and its place in the arena; QuestStates \"Open the Cocoon\" needs the boss' kill flag, and the cocoon stands behind it";

    static readonly Dictionary<(string Area, string Type), Opener> Openers = new()
    {
        // The Ziggurat Encampment: the way down to the Drowned City, below the stairs.
        [("G3_town", "Metadata/Terrain/Gallows/Act3/3_town/Objects/SunkenCityEntrance")] = new("AlvaG3BarrierQuestSeen", null,
            "Alva's \"The Sealed Gate\" (NPCTalk, AlvaTownFollow): its script runs DirtyTransition() on this object and its flag is this one"),
        // The Molten Vault: the lift down to Mektul, the only way to him ("teleport2disabled-Arena").
        [("G3_9", Act3 + "3_9/Objects/BossLiftTransitionDown")] = new(null, SluiceLever,
            "the lever (\"Sluice Gate\") is the one other thing to use beside it; that it starts the lift is our choice",
            End: Act3 + "3_9/Objects/BossLiftTransitionDown_End"),
        // The three dreams: from the boss' arena to the room of the cocoon, the only way there ("teleportN-LeaveDream").
        [("G6_2", Act6 + "6_2/Objects/BossExitTeleport")] = new(null, "Metadata/Monsters/Asala/AsalaDreamBoss", LeaveDream),
        [("G6_3", Act6 + "6_3/Objects/BossExitTeleport")] = new(null, "Metadata/Monsters/Doryani/DoryaniDreamVersion/DreamDoryani", LeaveDream),
        [("G6_4", Act6 + "6_4/Objects/BossExitTeleport")] = new(null, "Metadata/Monsters/KaruiJadePalaceBoss/TavakaiDreamBoss", LeaveDream),
        // The Ziggurat Encampment's time portal, and the one in the past back to the present. The tracker shows the past's steps
        // while G3InThePast is held.
        [("G3_town", Act3 + "3_12/Objects/TimePortal")] = new("TimePortalSeen", null,
            "its ControlZone's required_quest_flag; QuestStates 246 \"Enter the Time Portal\"", Sets: ["TimePortalEntered", "G3InThePast"]),
        [("G3_town", Act3 + "3_12/Objects/TimePortalPast")] = new(LiftFlag, null,
            "the way back, which nobody reaches before the portal is there", Drops: ["G3InThePast"]),
        // Oriana's Dream: the only way into her arena, and that the only way on.
        [("G6_5", Act6 + "6_5/Objects/BossRoomTeleport")] = new("A6LumeriusChildDissolved", null,
            "Oriana's \"It's Over\" (NPCTalk) dissolves the child beside it; child and way preload the same screen shatter; QuestStates "
            + "\"Listen to Oriana\" (this flag) comes right before \"Defeat Oriana\" (CountessArenaEntered)"),
        // The Domain of the Beast: the only way on.
        [("G6_6_1", Misc + "AreaTransition_Animate_Toggleable")] = new("NexusOfNightmareEntranceSeen", null,
            "QuestStates \"Enter the Nexus of Nightmare\" needs only this flag, which the marker before the way sets"),
        // The Nexus of Nightmare: the only way into the Beast's arena.
        [("G6_6_2", Misc + "AreaTransition_Animate_Toggleable")] = new(null, BeastArenaDoor, "the clickable door stands in front of it"),
        // From the first arena to the second, the only way there.
        [("G6_6_2", Misc + "PortalToggleableNew")] = new(null, BeastPhase1, "phase 1 is the first arena's only boss, and phase 2 stands behind this way"),
        // The beach after the Beast: the way to the Ziggurat Refuge, hidden by its own .ot.
        [("G6_6_2", Act6 + "6_6_2/EndgameTransition/Objects/AreaTransitionEndgameTown")] = new(EndgameWayFlag, null,
            "Doryani's \"Travel to Utzaal\" needs this flag and triggers this transition (globals.endgame_transition.TriggerInteraction)", Landing: BeforeTheZiggurat),
        // Before the Ziggurat: the door that Doryani opens. The only way from that ground, so it ends at the town's own telepad.
        [("G_Endgame_Town", "Metadata/Terrain/Hideouts/Ziggurat_present/ZigguratEntrance/Objects/AreaTransitionZigguratEntrance")] = new(
            "A6DoryaniEnterEndgameTownSeen", null, "its .ot (per_player_quest_flag_state_open_1); QuestStates 1570 \"Enter the Ziggurat Refuge\", 1569 \"Quest Complete\"",
            Sets: ["EnteredZigguratEntrance"], Telepad: 1),
    };

    /// <summary>What opens a way of this type in the area, or null.</summary>
    public static Opener? Of(string area, string type) =>
        Openers.FirstOrDefault(o => o.Key.Area == area && string.Equals(o.Key.Type, type, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>The row an exit of the area waits for, or null for one that is open from the start.</summary>
    public static Opener? Of(string area, AreaTransitionObjectPoe2 exit) =>
        exit is { OpenFlag: null, OpenedBy: null } ? null
        : area == "G3_12" && exit.OpenFlag == Lift.Flag ? Lift
        : area == "G5_15" && exit.OpenFlag == SeaGate.Flag ? SeaGate
        : area == "G1_13_2" && exit.OpenFlag == Captive.Flag ? Captive
        : area == "G4_13" && exit.OpenFlag == Watchtower.Flag ? Watchtower
        : area == "G2_3" && exit.OpenFlag == Canyon.Flag ? Canyon
        : area == "G1_8" && exit.OpenedBy == SecretTomb.By ? SecretTomb
        : Openers.FirstOrDefault(o => o.Key.Area == area && o.Value.Flag == exit.OpenFlag && o.Value.By == exit.OpenedBy).Value;

    /// <summary>The object as an exit that waits for its opener, or unchanged.</summary>
    public static Poe2Areas.PlacedObject Opened(string area, Poe2Areas.PlacedObject o, IReadOnlyList<Poe2Areas.PlacedObject>? objects = null,
        IReadOnlyDictionary<int, (int X, int Y)>? telepads = null) =>
        InKetzulisArena(area, o)
            ? o.Model?.EndsWith("/generic_cylinder_vert.ao", StringComparison.OrdinalIgnoreCase) == true ? o with { OpenFlag = Lift.Flag } : o with { Scripted = true }
        : IsPortal(area, o) ? o with { Scripted = false, OpenFlag = Portals[area].Flag, Way = o.Way?.Replace("disabled", "", StringComparison.Ordinal) }
        : BehindTheSeaGate(area, o) ? o with { OpenFlag = SeaGate.Flag }
        : BehindTheExecutioner(area, o) ? o with { OpenFlag = Captive.Flag }
        : BehindTheWatchtowersWall(area, o) ? o with { OpenFlag = Watchtower.Flag }
        : o is { Way: not null } && (IntoTheCanyon(area, o) ? Canyon : UnderTheTomb(area, o) ? SecretTomb : Of(area, o.Type)) is { Telepad: { } pad } door
            ? telepads is not null && telepads.TryGetValue(pad, out var inside) ? o with { OpenFlag = door.Flag, OpenedBy = door.By, Target = inside } : o
        : o is { Way: not null } && Of(area, o.Type) is { End: { } end } closed
            ? objects?.FirstOrDefault(e => string.Equals(e.Type, end, StringComparison.OrdinalIgnoreCase)) is { } there
                ? o with { OpenFlag = closed.Flag, OpenedBy = closed.By, Target = (there.X, there.Y) } : o
        : o is { Scripted: true, Way: not null } && Of(area, o.Type) is { } opener
            ? o with { Scripted = false, OpenFlag = opener.Flag, OpenedBy = opener.By } : o;
}
