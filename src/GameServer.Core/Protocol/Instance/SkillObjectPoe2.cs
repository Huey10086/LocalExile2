namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// An object a player's skill leaves in the world (S→C 0x2f7): Lightning Rod's arrows, Tornado Shot's tornado. The
/// client draws them from their .ot, and its own Lightning Arrow beams look for such objects to chain to (0x141f8c5b0).
/// The type and the component order are the .ot files' (build 27491293: InanimateObject's sections, then the type's own);
/// the layouts are those of the monsters and server objects (<see cref="MonsterObjectPoe2.Blob"/>). LimitedLifespan has no
/// creation data. NOT yet seen by the real client: Game_POE2_SKILL_OBJECTS=0 leaves the objects out, and the skills work
/// on the server as with them.
/// <para><b>The arrow in the ground</b>: LightningRod.ot's model (bow_lightning_rod_rain/projectile_01.ao) is a skeleton with
/// effects and no mesh; its effect packs put a material on the attached children. The child is an object task the server
/// sends (<see cref="ArrowTask"/>): the client's own projectiles attach theirs themselves (0x141d0f700), a server object does
/// not. A task list is u8 count, then per task u16 id and its data (0x1421a1cb6, registry 0x1419442d0). Task 0xac4e
/// (0x141aeb000, base 0x14232acf0) reads u32 the name the area keeps the object under, u32 the ProjectileOverrides row and
/// u8 a flag that the client only keeps (1 from its constructor), and attaches the row's .ao to the bone aux_front_01. The
/// name 0xfe050685 is the one the area's setter leaves out (0x142596240): the object has none.</para>
/// <para><b>The tornado's copies</b> are drawn by the client: a flying arrow that meets an object with
/// <c>is_tornado_shot_owner_id</c> and <c>tornado_shot_allied_projectiles_nova_X_from_self</c> (0x141cfa280) becomes that
/// many of them there (0x141cf8ad0, 0x141d06310), each <c>tornado_shot_projectile_range</c> long. Without the stats on
/// the object it flies on.</para>
/// </summary>
public sealed record SkillObjectPoe2(string TypePath, int GridX, int GridY)
{
    /// <summary>The task that attaches an arrow, and the name that stands for none.</summary>
    public const ushort ArrowTask = 0xac4e;
    public const uint NoName = 0xfe050685;

    /// <summary>The name a rod is listed under, the hash of "lightning_rod" (<see cref="InstanceGealPoe2.NameHash"/>): the client's beams of
    /// chaining lightning ask the area for the objects of this name before they look for monsters (1.0.1: 0x141f9d50e). A rod without it is
    /// never drawn as struck.</summary>
    public const uint RodName = 0x1d6cb376;

    /// <summary>The name the arrow's task has (<see cref="NoName"/>: the object is not listed).</summary>
    public uint ArrowName { get; init; } = NoName;

    /// <summary>The tornado's stats, as the client's code asks for them.</summary>
    public static uint TornadoCopies => 0x4c93u;
    public static uint TornadoCopyRange => 0x4c94u;
    public static uint TornadoCopyDamage => 0x4c95u;
    public static uint TornadoOwner => 0x4c96u;

    /// <summary>The ProjectileOverrides row of the arrow in the ground (0: BasicArrow), or null for none.</summary>
    public int? Arrow { get; init; }

    /// <summary>Its model (.ao), for a type whose .ot names none; null: the type's own.</summary>
    public string? Model { get; init; }

    /// <summary>What it has beside its life, by ascending key.</summary>
    public IReadOnlyList<(uint Key, int Value)> Stats { get; init; } = [];

    public const string LightningRod = "Metadata/MiscellaneousObjects/LightningRod", Tornado = "Metadata/MiscellaneousObjects/TornadoShotTornado";

    /// <summary>Blazing Vortex's own tornado (the client's table names it for BlazingVortexPlayer).</summary>
    public const string FireTornado = "Metadata/Effects/Microtransactions/Misc/uniques/TheFlameOfHope/FireTornadoShotTornado";

    /// <summary>Whether Blazing Vortex shows <see cref="FireTornado"/> and not Tornado Shot's tornado (Game_POE2_VORTEX_OBJECT=0 turns it off).
    /// Seen in the real client on 2026-12-27: burning whirls.</summary>
    public static bool VortexObject { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_VORTEX_OBJECT") != "0";

    /// <summary>Whether the objects are created (env Game_POE2_SKILL_OBJECTS, on unless 0).</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SKILL_OBJECTS") != "0";

    /// <summary>The components of the rod and the tornado, in the client's order.</summary>
    public static readonly IReadOnlyList<string> Components =
        ["Positioned", "Animated", "Pathfinding", "Stats", "Buffs", "Life", "Actor", "LimitedLifespan"];

    /// <summary>The shared states the server sets, by their .ot names; the others keep the type's defaults.</summary>
    public IReadOnlyDictionary<string, int> States { get; init; } = new Dictionary<string, int>();

    /// <summary>Its life and maximum (base_maximum_life = 1 in most of the types).</summary>
    public int Life { get; init; } = 1;

    /// <summary>The way it faces (radians), 0: up the grid, as the player's.</summary>
    public float Rotation { get; init; }

    /// <summary>The object that owns it, as the base data entry <see cref="MonsterObjectPoe2.OwnerKey"/>, or null for none.</summary>
    public uint? Owner { get; init; }

    /// <summary>A whole number the type's own script reads by name (base data, as the owner), or null for none.</summary>
    public (string Name, int Value)? Variable { get; init; }

    /// <summary>The size of its model (Positioned's scale), 1: as drawn.</summary>
    public float Scale { get; init; } = 1;

    /// <summary>Its place among the type's components, by which a component update (0x2f9) names it; -1 without it.</summary>
    public static int ComponentIndex(string typePath, string component) =>
        World.Poe2SkillObjects100.ByPath.TryGetValue(typePath, out var type) ? Array.IndexOf(type.Components, component) : -1;

    // A type of the generated table: its own components in the .ot's order.
    private byte[] TypeBlob(World.Poe2SkillObjects100.ObjectType type)
    {
        if (States.Keys.FirstOrDefault(k => !type.States.Any(s => s.Name == k)) is { } unknown)
            throw new ArgumentException($"{TypePath} has no shared state {unknown}");
        var w = new BlobWriter();
        w.U8(0x02);
        w.U8((byte)((Owner is null ? 0 : 1) + (Variable is null ? 0 : 1)));
        if (Owner is uint owner) w.U32(MonsterObjectPoe2.OwnerKey).U8(0).U8(1).U8(1).U32(owner);
        if (Variable is var (name, value)) w.U32(InstanceGealPoe2.NameHash(name)).U8(0).U8(1).U8(0x0b).I32(value);
        foreach (string component in type.Components)
            switch (component)
            {
                case "Positioned": PositionedPoe2.Write(w, GridX, GridY, Rotation, null, Scale == 1 ? null : new(System.Numerics.Quaternion.Identity, Scale, false)); break;
                case "Animated": if (Model is null) w.U8(0); else w.U8(1).WStr32(Model); break;
                case "Stats":
                    var stats = type.Components.Contains("Life") ? Stats.Append((Poe2CharacterStats.MaximumLife, Life)) : Stats;
                    w.Stats([.. stats.OrderBy(s => s.Item1)]).U32(0).U8(0).U8(0);
                    break;
                case "ObjectMagicProperties": MagicProperties.WriteObjectPoe2(w); break;
                case "Buffs": w.U16(0); break;
                case "Life":
                    Pool(w, (uint)Life); w.Zeros(14); Pool(w, 0); w.Zeros(14); Pool(w, 0);
                    w.Zeros(Poe2Build.LifeExtra).Zeros(3 * 6).Zeros(6).U8(0);
                    break;
                case "Actor": w.Zeros(18).U8(0); ActorSkillsPoe2.WriteList(w, []); w.Zeros(14); break;
                case "Transitionable": w.U8(1); break;
                case "StateMachine": WriteStates(w, type); break;
                // No creation data (MonsterObjectPoe2.Blob, ServerObjectPoe2.Blob).
                case "BaseEvents" or "Pathfinding" or "Preload" or "LimitedLifespan" or "DiesAfterTime" or "Functions": break;
                default: throw new ArgumentException($"{TypePath}: component {component} is not known");
            }
        if (Arrow is int arrow) w.U8(1).U16(ArrowTask).U32(ArrowName).I32(arrow).U8(1); else w.U8(0);
        return w.ToArray();
    }

    private void WriteStates(BlobWriter w, World.Poe2SkillObjects100.ObjectType type)
    {
        w.U8((byte)type.States.Length).U8((byte)type.Timers);
        // 0x02 keeps the sent value; with 0 the reader takes the type's default (MonsterObjectPoe2.ServerSet).
        foreach (var (name, _) in type.States)
            if (States.TryGetValue(name, out int value)) w.CompactI(value).U8(0x02); else w.CompactI(0).U8(0);
        for (int i = 0; i < type.Timers; i++) w.U32(0).U8(0);
    }

    /// <summary>The states alone, for a component update (0x2f9) of a type of the generated table.</summary>
    public byte[] StateMachineData()
    {
        var w = new BlobWriter();
        WriteStates(w, World.Poe2SkillObjects100.ByPath[TypePath]);
        return w.ToArray();
    }

    public byte[] Blob()
    {
        // A second one would stand beside the client's own.
        if (World.Poe2SkillObjects100.MadeByTheClient.Contains(TypePath)) throw new InvalidOperationException($"{TypePath}: the client makes it itself");
        if (World.Poe2SkillObjects100.ByPath.TryGetValue(TypePath, out var known)) return TypeBlob(known);
        var w = new BlobWriter();
        w.U8(0x02).U8(0);                                                   // in the wake zone; no base data
        w.I32(GridX).I32(GridY).F32(0).U16(0).U8(0).U8(0).U8(0);            // Positioned, on the player's team
        w.U8(0);                                                            // Animated: the type's own model
        w.Stats([.. Stats.Append((Poe2CharacterStats.MaximumLife, 1)).OrderBy(s => s.Item1)]).U32(0).U8(0).U8(0);  // Stats: base_maximum_life = 1
        w.U16(0);                                                           // Buffs
        Pool(w, 1); w.Zeros(14); Pool(w, 0); w.Zeros(14); Pool(w, 0);       // Life
        w.Zeros(Poe2Build.LifeExtra).Zeros(3 * 6).Zeros(6).U8(0);
        w.Zeros(18).U8(0); ActorSkillsPoe2.WriteList(w, []); w.Zeros(14);   // Actor, without skills
        if (Arrow is int arrow) w.U8(1).U16(ArrowTask).U32(ArrowName).I32(arrow).U8(1); else w.U8(0);   // tasks
        return w.ToArray();
    }

    private static void Pool(BlobWriter w, uint current) => w.U32(current).U32(0).U16(0).U32(0).U32(0);
}
