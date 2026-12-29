namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A PoE2 area exit, `Metadata/MiscellaneousObjects/AreaTransition` (PORTING-POE2.md, wave 19). Its .ot has PoE1's
/// components: Positioned, BaseEvents (server only), Animated, AreaTransition, Stats, ObjectMagicProperties,
/// MinimapIcon, InteractionAction (+ client Render, Targetable); the layout is PoE1's <see cref="AreaTransitionObject"/>
/// with the PoE2 player's Positioned (17 bytes), as the client's readers consumed it live (2026-11-04).
/// </summary>
/// <param name="Index">The exit's compact index after its destination. The AreaTransition reader (0x1416e2dc0) reads it
/// only when a flag of the area is set ([[object +8] +0x78] +0x98, byte +0x14) and the state is 0: live, it read one
/// in Clearfell Encampment and none in Clearfell, where a sent one shifts every later component (Buffer Underflow).
/// Null writes none.</param>
/// <param name="InAreaTarget">For an in-area transition (Ogham Manor's stairs, wave 86): the cell of its partner
/// transition in the same area, where taking it puts the player (S→C 0x1dd) instead of changing area. Its
/// <paramref name="DestinationHash16"/> is then the area's own. Null for an exit to another area.</param>
/// <param name="OpenFlag">The quest flag it opens with (its type's serialisation_start_flag or per-player state): not in the
/// world until the character has it. Null: always there.</param>
/// <param name="Way">What its room line serves ("entrance1", "entrance2disabled"; World.Poe2Areas.PlacedObject.Way); null: unknown.</param>
/// <param name="OpenedBy">The object type whose use, or the monster variety whose death, opens it in the instance
/// (World.Poe2ScriptedWays).</param>
public sealed record AreaTransitionObjectPoe2(int GridX, int GridY, ushort DestinationHash16, int? Index = null, float Rotation = 0,
    string? Model = null, (int X, int Y)? InAreaTarget = null, string? OpenFlag = null, string? Way = null,
    string? OpenedBy = null)
{
    /// <summary>Whether it is there for a character with these quest flags, after these openers of the instance.</summary>
    public bool Open(IReadOnlySet<string> questFlags, IReadOnlySet<string>? openers = null) =>
        (OpenFlag is null || questFlags.Contains(OpenFlag)) && (OpenedBy is null || openers?.Contains(OpenedBy) == true);

    public const string MetadataPath = "Metadata/MiscellaneousObjects/AreaTransition";

    /// <summary>The boss whose arena the client hides it in (World.Poe2ScriptedWays.HiddenInArena): taken by walking in on a visit
    /// without that boss (InstanceSessionPoe2.ArenaExits.cs). Null: the client shows it.</summary>
    public string? ArenaBoss { get; init; }

    /// <summary>The ride of an in-area transition with an object type of its own (Ogham Manor's lift), or null.</summary>
    public InAreaLiftPoe2? Lift { get; init; }

    /// <summary>Its level line's height, lean, size and mirroring (<see cref="PositionedPoe2"/>), or null for none.</summary>
    public float? Height { get; init; }
    /// <inheritdoc cref="Height"/>
    public World.Poe2Pose? Pose { get; init; }

    /// <summary>The ClientStrings row of the name a teleport within the area shows ("Arena"), or null for the area's name. Outside a town, whose
    /// transitions carry an index only as a way to another area.</summary>
    public int? LabelRow { get; init; }

    /// <summary>The object type its room line places, or null when unknown.</summary>
    public string? Type { get; init; }

    /// <summary>Exits are created as the type their room places, as the official server does (28 Dec, 1.0.1: all 177 creations of
    /// AreaTransition_Animate; the 38 exits compared in Act 1 are 2 bytes longer than the plain type's, arena teleports 4). Only that type has the states that light the
    /// exit up under the pointer. <c>Game_POE2_EXITS_ANIMATE=0</c>: the plain type, as before.</summary>
    public static bool Animated { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_EXITS_ANIMATE") != "0";

    public const string AnimatePath = MetadataPath + "_Animate";

    // Other types that extend a transition have components of their own; they stay the plain one until their creation is known.
    bool Animates => Lift is null && Animated && string.Equals(Type, AnimatePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>The portals out of the Mausoleum's and the Tomb's last room are there from the start, hidden by their Transitionable, and
    /// appear when it changes. Recorded on the official server, 28 Dec, 1.0.1: 7 and 4 creations of 181 and 189 bytes, each opened once
    /// (0x2f9, component 8, state 2). <c>Game_POE2_PORTAL_EXITS=0</c>: plain exits, open from the start.</summary>
    public static bool PortalExits { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PORTAL_EXITS") != "0";

    public const string MausoleumPortal = "Metadata/QuestObjects/Four_Act1/ExitTransition_Mausoleum", TombPortal = "Metadata/QuestObjects/Four_Act1/ExitTransition_Tomb";

    /// <summary>Whether it stands there closed before its flag comes, as its own type.</summary>
    public bool StandsClosed => PortalExits && (string.Equals(Type, MausoleumPortal, StringComparison.OrdinalIgnoreCase) || string.Equals(Type, TombPortal, StringComparison.OrdinalIgnoreCase));

    /// <summary>Its Transitionable's place among the components: Positioned, BaseEvents, Animated, AreaTransition, Stats, ObjectMagicProperties,
    /// MinimapIcon, InteractionAction, Transitionable.</summary>
    public const byte PortalTransitionable = 8;
    public const byte Closed = 1, Opened = 2;

    /// <summary>The path whose hash the 0x2f7 names.</summary>
    public string TypePath => Lift?.TypePath ?? (Animates ? AnimatePath : StandsClosed ? Type! : MetadataPath);

    public byte[] Blob(bool open = true)
    {
        var w = new BlobWriter();
        // object flags: bit1 sets +0x8d bit2, and create object (0x1421343c0) then puts the object in the wake zone
        // (0x141e73d70, PoE1's separate 0x1a9); without it the exit is neither drawn, targetable nor on the map.
        w.U8(0x02);
        w.U8(0);            // base data entry count
        PositionedPoe2.Write(w, GridX, GridY, Rotation, Height, Pose);
        if (Model is null) w.U8(0); else w.U8(1).WStr32(Model);          // Animated: bit0 + .ao path
        if (Lift is { } lift) lift.WriteTransition(w, DestinationHash16);
        else if (Animates && InAreaTarget is not null && LabelRow is { } label && Index is null) w.U8(1).U8(0).U32((uint)label + 1);   // InAreaLiftPoe2.WriteTransition
        else w.U8(0).U8(2).U16(DestinationHash16);                       // AreaTransition: state, HASH16 variant
        if (Index is { } index) w.CompactI(index);
        w.Stats(null).U32(0).U8(0).U8(0);                                 // Stats (no player part)
        MagicProperties.WriteObjectPoe2(w);                               // ObjectMagicProperties: normal, identified
        // MinimapIcon (0x141d91260): bit1 → shown (+0x39, object +0x8d |= 8), bit2 → +0x38, bit0 → u16 icon, bit3 → variant.
        w.U8(0x02);
        w.U8(Lift is null ? Poe2Build.CanInteract : InAreaLiftPoe2.Interactable);   // InteractionAction: without it 1.0.1 refuses the click
        if (Lift is not null || Animates) w.U8(0).U8(0);   // StateMachine (AreaTransition_Animate.ot): no shared states, no timers
        if (StandsClosed) w.U8(open ? Opened : Closed);    // Transitionable
        w.U8(0);            // tasks
        return w.ToArray();
    }
}
