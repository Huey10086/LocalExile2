namespace GameServer.Core.Protocol.Instance;

/// <summary>A buff that an object has when it is created (its place in the record: "Buffs" in <see cref="MonsterObjectPoe2.Blob"/>).</summary>
/// <param name="Number">What 0x1ec names it by.</param>
/// <param name="Seconds">The time it has left; null: endless.</param>
/// <param name="Values">One for each stat, where the row carries them (as in 0x1eb).</param>
/// <param name="Visual">In place of the row's own.</param>
/// <param name="Before">The u16 that 0x1eb has before its flags.</param>
public readonly record struct BuffInRecord(ushort Number, World.Poe2Buffs.Buff Buff, float? Seconds = null, ushort Stacks = 1, IReadOnlyList<uint>? Values = null, ushort? Visual = null, float Rate = 1,
    uint Source = 0, ushort SourceSkill = 0, ushort Before = 0, uint Skill = 0, ushort Action = 0, uint AuraKind = 0, uint AuraValue = 0, IReadOnlyList<uint>? List = null)
{
    public static implicit operator BuffInRecord((ushort Number, World.Poe2Buffs.Buff Buff) b) => new(b.Number, b.Buff);

    /// <summary>Not one with the row's extra field, nor one with an implementation: that one reads more from the record, and what is not known.</summary>
    public bool Writable => Buff is { Extra: false, Implementation: "" } && (Values?.Count ?? 0) == Buff.Values;
}

/// <summary>
/// A PoE2 monster (PORTING-POE2.md, wave 20): a 0x2f7 object whose type is a MonsterVarieties row registered at a level
/// by S→C 0x21 (<see cref="InstanceProtocolPoe2.MonsterTypes"/>), "&lt;variety Id&gt;@&lt;level&gt;" as in PoE1. The
/// components come from the variety's .ot chain (Positioned first, then the sections parent-first; `Metadata/Monsters/
/// Monster`: Stats, ObjectMagicProperties, BaseEvents, Pathfinding, Buffs, Life, Animated, Inventories, Actor, Monster,
/// Functions, then what the type adds).
/// </summary>
/// <param name="Components">The type's components in deserialize order.</param>
/// <param name="TransitionState">Transitionable's state, 1..num_states (PoE1: state 0 crashes the client).</param>
/// <param name="SharedStates">The StateMachine's shared states in .ot order (define_shared_state and
/// define_shared_checkpoint_state); the client throws unless the count matches the type.</param>
/// <param name="Skills">The Actor's skills (its attack, wave 23), as the player's.</param>
public sealed record MonsterObjectPoe2(int GridX, int GridY, uint Life, IReadOnlyList<string> Components, float Rotation = 0,
    string? Model = null, ushort Team = 1, byte TransitionState = 1, IReadOnlyList<string>? SharedStates = null,
    IReadOnlyList<GrantedSkillPoe2>? Skills = null)
{
    /// <summary>Its maximum energy shield, which <see cref="Life"/> does not count.</summary>
    public uint EnergyShield { get; init; }

    public static readonly string[] BaseComponents =
        ["Positioned", "Stats", "ObjectMagicProperties", "BaseEvents", "Pathfinding", "Buffs", "Life", "Animated",
         "Inventories", "Actor", "Monster", "Functions"];

    /// <summary>It lies there dead from the start: created with no life, which the client's Life takes as on_spawned_dead (Wolf.ot).
    /// Its Actor then reads the death it plays: see <see cref="DeathRow"/>.</summary>
    public bool Dead { get; init; }

    /// <summary>The number of the ACT stance it stands in (its place among the ACT's stances, animation-clips.json stanceNumber); 0: the top level.</summary>
    public byte Stance { get; init; }

    // The weapon state sent with a creation stance (Actor +0x1c8: 0 at rest, 1 aiming, 2 ranged, 3 lowering; read as a signed byte): -1, none of them.
    // With 0 the client never starts an attack of a monster in a stance: it drops the message without a word (seen 2026-12-28, 0 of 24 places with 0 or 3
    // showed a swing, 11 of 12 with -1 or 1 did). The first attack takes the state back to 0 (0x142349f10), which also does what the reading leaves out (slot +0x4e8).
    private const byte NoWeaponState = 0xff;

    // The row Death of Animation.dat: what a body lies in.
    private const ushort DeathRow = 6;

    /// <summary>The object that rides it, which the client must have already (else it drops the ride, 0x142530b40); null for none.</summary>
    public uint? Rider { get; init; }

    /// <summary>The action it is in when the client gets it; null: it stands.</summary>
    public ActingPoe2? Acting { get; init; }

    /// <summary>The rarity, the affixes (the explicit list) and a rare's name (Words HASH32 keys, prefix then suffix) of
    /// ObjectMagicProperties (wave 49, <see cref="WriteMagicProperties"/>); a normal monster sends none.</summary>
    public MonsterRarity Rarity { get; init; }
    public IReadOnlyList<ItemMod> Mods { get; init; } = [];
    public IReadOnlyList<uint> NameWords { get; init; } = [];

    /// <summary>The fixed height it stands at (world z, negative is up), as <see cref="ServerObjectPoe2.Height"/>; null: on the
    /// terrain.</summary>
    public float? Height { get; init; }

    /// <summary>The height (world z) a type with the shared state "height" is to lock (<c>on_change_state_height = {
    /// LockHeight( GetState( height ) ); }</c>), set when its fight starts; null: none known.</summary>
    public float? StateHeight { get; init; }

    /// <summary>Stats sent after the life and the attack's (a magic or rare monster's movement_velocity_+permyriad).</summary>
    public IReadOnlyList<(uint Key, int Value)> ExtraStats { get; init; } = [];

    /// <summary>The buffs it is created with, by their number on it. Only such as <see cref="BuffInRecord.Writable"/>.</summary>
    public IReadOnlyList<BuffInRecord> Buffs { get => _buffs; init => _buffs = value.All(b => b.Writable) ? value : throw new ArgumentException("a buff this record cannot carry"); }
    private readonly IReadOnlyList<BuffInRecord> _buffs = [];

    /// <summary>What it holds: the Inventories component's slots, the Actor's hand types (<see cref="MainHandType"/>)
    /// and, with a bow, main_hand_weapon_type among its stats (World.Poe2MonsterWeapons). Null: nothing, the empty
    /// component.</summary>
    public World.MonsterHeld? Held { get; init; }

    /// <summary>The hand types of S→C 0x324 after the object (<see cref="InstanceSkillsPoe2.WeaponRecords(uint, byte,
    /// byte, bool)"/>): what it holds in slots 0 and 1, else Unarmed and none.</summary>
    public byte MainHandType => Held?.MainType ?? InstanceSkillsPoe2.UnarmedType;
    public byte OffHandType => Held?.OffType ?? InstanceSkillsPoe2.NoWeaponType;

    /// <summary>The object that owns this one (a totem's player), sent as the base data entry <see cref="OwnerKey"/>. A type
    /// with <c>parent_pays_for_me</c> (stat 0x45ca) needs it: the client's Life component asks for the owner's Life every
    /// frame (0x1421ea970) without a check and ends without one (Shockwave Totem, live 2026-12-25).</summary>
    public uint? Owner { get; init; }

    /// <summary>The base data key <c>owner</c>: MurmurHash2 of the name's UTF-16 form.</summary>
    public const uint OwnerKey = 0x40f0fc9c;

    /// <summary>Components a type may add after the base list that this blob can write. On 1.0 also the Preload and the
    /// ControlZone of <see cref="NoDataExtras"/>: many pack monsters have them (Clearfell's Rotten Wolves), not only bosses.
    /// PlayerClass (Demon Magus, Keeper of the Flame) has no data, as in the player's own object (<see cref="PlayerObjectPoe2"/>).</summary>
    static readonly HashSet<string> Extras = ["Transitionable", "StateMachine", "DiesAfterTime", "PlayerClass", "Preload", "ControlZone"];

    /// <summary>
    /// Components without creation data that boss types add (wave 75), written as nothing:
    /// <list type="bullet">
    /// <item>Preload: the client builds it without data, so it takes an index (<see cref="ComponentIndex"/>; read in the live
    /// client: the Devourer's list has Preload at 13 and Transitionable at 14).</item>
    /// <item>ControlZone: built (slot 19 <c>0x141702c90</c>), its vtable <c>0x1433cea10</c> reads nothing (wave 27,
    /// <see cref="ServerObjectPoe2"/>).</item>
    /// <item>SectorEvents (the Crowbell and the Black Crow): built, takes an index and reads nothing, as for the
    /// monster-shaped NPCs (<see cref="ServerObjectPoe2"/>).</item>
    /// </list>
    /// PlayerClass (the Squire's) writes nothing for the player either. Apart from <see cref="Extras"/> only accepted while <see cref="AllowNoDataExtras"/> is set (the boss framework's
    /// switch, <c>Game_POE2_BOSSES=1</c>): SectorEvents, Brackets and LimitedLifespan have not been seen live.
    /// </summary>
    static readonly HashSet<string> NoDataExtras = ["Preload", "ControlZone", "SectorEvents", "Brackets", "LimitedLifespan", "PlayerClass"];

    /// <summary>
    /// Components with creation data that boss types add, under the same switch: MinimapIcon, InteractionAction and NPC as a
    /// monster-shaped NPC writes them (<see cref="ServerObjectPoe2"/>, live), and TriggerableBlockage (Diamora).
    /// <para>Read in the 1.0 client (build 27491293), whose component vtables have the creation reader in slot 19:
    /// SectorEvents (name getter <c>0x1420db9c0</c>), Brackets (<c>0x14191a2a0</c>) and
    /// LimitedLifespan (<c>0x1420da210</c>) have <c>ret 0</c> (<c>0x140132d40</c>) there: no bytes, but an index.
    /// TriggerableBlockage's is <c>0x142236b30</c>: u8 blocking; only when it is not 0, a u8 count and that many u8.
    /// Diamora's type says <c>start_blocked = false</c>, so it is one 0.</para>
    /// </summary>
    static readonly HashSet<string> BossExtras = ["MinimapIcon", "InteractionAction", "NPC", "TriggerableBlockage"];

    /// <summary>Accept <see cref="NoDataExtras"/> and <see cref="BossExtras"/> (set by the Gateway from <c>Game_POE2_BOSSES=1</c>).</summary>
    public static bool AllowNoDataExtras { get; set; } = World.Poe2Bosses.Enabled;

    /// <summary>The registered type path of a variety at a level (1..100).</summary>
    public static string TypePath(string varietyId, byte level) => $"{varietyId}@{level}";

    public static bool CanSerialize(IReadOnlyList<string> components) =>
        components.Count >= BaseComponents.Length && components.Take(BaseComponents.Length).SequenceEqual(BaseComponents) &&
        components.Skip(BaseComponents.Length).All(c => Extras.Contains(c) || AllowNoDataExtras && (NoDataExtras.Contains(c) || BossExtras.Contains(c)));

    /// <summary>The StateMachine's shared state values (in <see cref="SharedStates"/> order; missing ones are 0), as the
    /// creation blob and <see cref="StateMachineData"/> send them (wave 75: a boss's <c>introsequence</c>).</summary>
    public IReadOnlyList<int>? StateValues { get; init; }

    /// <summary>The states the server set (<see cref="WithState"/>), the only ones sent with flag 0x02. Any other goes
    /// with flag 0, for which the StateMachine readers (1.0.1: 0x142118720, the update's 0x142118290) take the type's .ot
    /// default only where a test of that state passes (slot +0x18 of the object at +0x18), and else the value sent, a 0. At
    /// least one of <c>arena_sector_id</c> and <c>am_final_boss_in_fight</c> was such a 0 (live 2026-12-29): a script sends
    /// what must not be 0 (<see cref="BossScriptPoe2.FixedStates"/>).</summary>
    public IReadOnlySet<int> ServerSet { get; init; } = new HashSet<int>();

    /// <summary>A shared state's value by its .ot name (0 when not set), or null when the type has no such state.</summary>
    public int? State(string name)
    {
        int i = SharedStates?.ToList().IndexOf(name) ?? -1;
        if (i < 0) return null;
        return StateValues is { } v && i < v.Count ? v[i] : 0;
    }

    /// <summary>The object with one shared state set; unchanged when the type has no such state.</summary>
    public MonsterObjectPoe2 WithState(string name, int value)
    {
        int i = SharedStates?.ToList().IndexOf(name) ?? -1;
        if (i < 0) return this;
        var values = new int[SharedStates!.Count];
        for (int k = 0; k < values.Length; k++) values[k] = StateValues is { } v && k < v.Count ? v[k] : 0;
        values[i] = value;
        return this with { StateValues = values, ServerSet = new HashSet<int>(ServerSet) { i } };
    }

    /// <summary>The index of a component in the client's list (the component update 0x2f9 names it): its place among
    /// the type's components; -1 without it.</summary>
    public int ComponentIndex(string component)
    {
        int index = 0;
        foreach (string c in Components)
        {
            if (c == component) return index;
            index++;
        }
        return -1;
    }

    /// <summary>The StateMachine's data as the creation blob writes it (also the update's: PoE1's 0x2ba reader takes the
    /// same layout, Agents/docs/protocol/12-quests.md §6; the checkpoints send it so, wave 38+).</summary>
    public byte[] StateMachineData()
    {
        var w = new BlobWriter();
        WriteStateMachine(w);
        return w.ToArray();
    }

    /// <summary>The StateMachine as it was last told whole (<see cref="StateMachineData"/>), in place of the states here; null: the states.</summary>
    public byte[]? StateMachine { get; init; }

    void WriteStateMachine(BlobWriter w)
    {
        if (StateMachine is { } told) { foreach (byte b in told) w.U8(b); return; }
        w.U8((byte)(SharedStates?.Count ?? 0)).U8((byte)SharedTimers);
        for (int k = 0; k < (SharedStates?.Count ?? 0); k++)
        {
            int v = StateValues is { } values && k < values.Count ? values[k] : 0;
            // 0x02 keeps the sent value (ServerObjectPoe2) of a state the server set; 0 leaves the type's default.
            w.CompactI(v).U8((byte)(ServerSet.Contains(k) ? 0x02 : 0));
        }
        for (int i = 0; i < SharedTimers; i++) w.U32(0).U8(0);   // as ServerObjectPoe2's: no timer runs
    }

    /// <summary>The type's Stats have enable_weapon_sets (the Squire's; Clone.ot's, so Lightning Mirage's clones): the client reads the longer Stats and Life of a player.</summary>
    public bool WeaponSets { get; init; }

    /// <summary>The stats it was told since it was first made, in place of those here.</summary>
    public IReadOnlyDictionary<uint, int>? StatsNow { get; init; }

    /// <summary>The life it has when it is not whole (<see cref="Life"/> is its maximum).</summary>
    public uint? PresentLife { get; init; }

    /// <summary>The type's corpse_usable is false (bosses, most objects): no skill can use its body.</summary>
    public bool CorpseUnusable { get; init; }

    /// <summary>The type's prevent_corpse_sinking.</summary>
    public bool CorpseStays { get; init; }

    // The last byte of its Life (1.0.1: 0x1421fa3f0): bit 0 corpse_usable (+0x463), bit 1 prevent_corpse_sinking (+0x465), bit 2 a state of its
    // own (+0x464). The client asks the first before it starts an action that needs a corpse (0x1421fb0b0: Raise Zombie 0x141d99a60, Profane
    // Ritual 0x141c82580), and drops the action without a word. Slain allies and unique monsters leave none (KeywordPopups Corpse).
    private byte CorpseFlags => (byte)((CorpseUnusable || Rarity == MonsterRarity.Unique || Team == InstanceSessionPoe2.MinionTeam ? 0 : 1) | (CorpseStays ? 2 : 0));

    /// <summary>The type's define_shared_timer count (Viper Napuatzi: 1), which the client checks as the states'.</summary>
    public int SharedTimers { get; init; }

    public byte[] Blob()
    {
        if (!CanSerialize(Components)) throw new ArgumentException($"unsupported components: {string.Join(", ", Components)}");
        var w = new BlobWriter();
        w.U8(0x02);         // object flags: bit 1, in the wake zone (outside it the object is neither drawn nor updated)
        // Base data (1.0: 0x1421a1ee0): the entry count, then per entry its u32 key, a u8 (0, as the client's own setter
        // 0x1416de5b0 passes) and the value (0x1421b3720): a u8 count, a u8 type (1 = objects) and that many u32 ids.
        if (Owner is uint owner) w.U8(1).U32(OwnerKey).U8(0).U8(1).U8(1).U32(owner);
        else w.U8(0);
        foreach (string c in Components)
        {
            switch (c)
            {
                case "Positioned":
                    w.I32(GridX).I32(GridY).F32(Rotation).U16(Team).U8((byte)(Height is null ? 0 : 0x04)).U8(0).U8(0);
                    if (Height is float z) w.I32((int)MathF.Round(-z / 7.8125f)).F32(z);
                    break;
                // The life bar's maximum: maximum_life, as the player's (Poe2CharacterStats); then the attack's numbers, as
                // the player's main hand's, and a bow's main_hand_weapon_type (MonsterHeld.WeaponTypeStat: the owner's
                // value the bow attack's record stats follow from).
                case "Stats":
                    IReadOnlyList<(uint, int)> stats = [(Poe2CharacterStats.MaximumLife, (int)Life),
                            .. EnergyShield > 0 ? [(Poe2CharacterStats.MaximumEnergyShield, (int)EnergyShield)] : Array.Empty<(uint, int)>(), .. Skills?.FirstOrDefault()?.Stats ?? [],
                            .. Held?.WeaponTypeStat is { } hand ? [hand] : Array.Empty<(uint, int)>(), .. ExtraStats];
                    if (StatsNow is { Count: > 0 } told)
                        stats = [.. stats.Where(s => !told.ContainsKey(s.Item1)), .. told.Where(s => s.Value != 0).Select(s => (s.Key, s.Value))];
                    w.Stats(stats);
                    if (WeaponSets)      // the first set in use, and each set's list with the same, as the player's (PlayerObjectPoe2)
                    {
                        w.Zeros(5).U8((byte)InstanceCombatPoe2.WeaponSetLists.Length);
                        foreach (byte list in InstanceCombatPoe2.WeaponSetLists) w.U8(list).Stats(stats);
                    }
                    w.U32(0).U8(0).U8(0);
                    break;
                case "ObjectMagicProperties": WriteMagicProperties(w); break;
                // 1.0.1: 0x1420dc6b0, per buff 0x1420c96f0 (little-endian, every field, in the client's own order): its number on the object, the byte of
                // BuffFlags.Display (2 where 0x1eb has none), its BuffDefinitions and BuffVisuals row, its time, how fast that runs, its stacks; the source object and skill, the u16 of
                // 0x1eb before its flags, the skill's action hash and id, the aura's two and the skill's byte (0); its values; then its list. 41 bytes, as recorded: 17 of 17
                // official records of monsters that came back with one such buff more are 45 longer, 4 of them its stat (28 Dec 2026).
                case "Buffs":
                    w.U16((ushort)Buffs.Count);
                    foreach (var b in Buffs)
                    {
                        w.U16(b.Number).U8(2).U16((ushort)b.Buff.Row).U16(b.Visual ?? (ushort)(b.Buff.Visual ?? 0xffff)).F32(b.Seconds ?? float.PositiveInfinity).F32(b.Rate).U16(b.Stacks)
                            .U32(b.Source).U16(b.SourceSkill).U16(b.Before).U16(b.Action).U32(b.Skill).U32(b.AuraValue);
                        w.CompactU(b.AuraKind);
                        w.U8(0);
                        foreach (uint v in b.Values ?? []) w.U32(v);
                        w.U32((uint)(b.List?.Count ?? 0));
                        foreach (uint v in b.List ?? []) w.U32(v);
                    }
                    break;
                case "Life":
                    Pool(w, Dead ? 0 : PresentLife ?? Life); w.Zeros(14);
                    Pool(w, 0); w.Zeros(14);
                    Pool(w, EnergyShield);
                    w.Zeros(Poe2Build.LifeExtra).Zeros(3 * 6).Zeros(6).Zeros(WeaponSets ? 3 * 6 : 0).U8(CorpseFlags);
                    break;
                case "Animated": if (Model is null) w.U8(0); else w.U8(1).WStr32(Model); break;
                // The slots it holds, then no skill ids (MonsterHeld.Write); nothing held is the two empty counts.
                case "Inventories": if (Held is { } held) held.Write(w); else w.U8(0).U8(0); break;
                // As the player's: three entries of its hands, the flags byte, the skill list, 14 bytes (40 with no skills).
                case "Actor":
                    // What its hands hold: the client checks an attack against it. The 0x324 after the object says it too, but does not count for one that is made
                    // in a stance (beetles, the Squire): with zeros here it stayed at no weapon and was seen doing no attack at all (1.0.1, lab 2026-12-29).
                    if (Skills is { Count: > 0 })
                        foreach (var (main, off) in new[] { (MainHandType, OffHandType), (MainHandType, OffHandType), (InstanceSkillsPoe2.NoWeaponType, InstanceSkillsPoe2.NoWeaponType) })
                            w.U8(main).U8(off).U32(0);
                    else w.Zeros(18);
                    w.U8(0); ActorSkillsPoe2.WriteList(w, Skills ?? []);
                    // Of the 14 bytes the first is flags; its bit 4 is the stance it stands in (1.0.1: 0x14254465f), as four values: the stance's number
                    // in its ACT, its weapon state and that state's two timers (Actor +0x1c8 to +0x1d0).
                    // The second is flags too; its bit 8 is a ridden mount's, whose rider's object id follows (1.0: 0x142530af6).
                    w.U8((byte)(Stance == 0 ? 0 : 0x04)).U8((byte)(Rider is null ? 0 : 0x08)).U8((byte)(Acting is null ? 0 : 0x10)).Zeros(11);
                    if (Stance != 0) w.U8(Stance).U8(NoWeaponState).F32(0).F32(0);
                    // Without life (1.0: 0x14253019a): the death's row, which of its clips, and how far it is; infinite is over. (Before, the seven bytes
                    // were missing and the client ended on entering Beira's area, our client.)
                    if (Dead) w.U16(DeathRow).U8(0).F32(float.PositiveInfinity);
                    if (Rider is { } rider) w.U32(rider);
                    Acting?.Write(w, Stance);
                    break;
                case "Transitionable": w.U8((byte)(TransitionState & 0x7f)); break;
                // 0x141dfa4a0 (as PoE1): u8 shared-state count, u8 shared-timer count, then per shared state a compact
                // value and a u8 (0x02 keeps the sent value), per timer a u32 and a u8. Every state starts at 0.
                case "StateMachine": WriteStateMachine(w); break;
                case "MinimapIcon": w.U8(0x02); break;
                case "InteractionAction": w.U8(Poe2Build.CanInteract); break;
                case "NPC": w.U8(1).U8(0xff); break;
                case "TriggerableBlockage": w.U8(0); break;
                // BaseEvents, Pathfinding, Monster, Functions, PlayerClass, DiesAfterTime: no data (DiesAfterTime as PoE1's, whose
                // reader is a bare ret; a summoned minion has it).
            }
        }
        w.U8(0);            // tasks
        return w.ToArray();
    }

    /// <summary>
    /// ObjectMagicProperties (component reader 0x141dd5850 on build 26744644): the base magic properties at the
    /// component's +0xc8 (0x1423d3830, <see cref="MagicProperties"/>), then a u8 of flags (bit 0 →
    /// +0x2d0; bit 1 → a u16 FlavourText row, not sent). Every monster is identified (bit 3; the name and the explicit
    /// list are read only then): a clear bit draws "Unidentified" under its life bar (0x1403e1960,
    /// <see cref="MagicProperties.WriteObjectPoe2"/>), so a normal monster is 08 00 00 00. Its rarity in bits 0–2, its
    /// affixes in the explicit list (bit 5: u8 n, per mod u16 HASH16, u8, a compact per stat), a rare's name as Words keys
    /// (bit 8: u8 n × u32; resolved by 0x142413e40 in Data/Balance/Words.dat's key index).
    /// </summary>
    public void WriteMagicProperties(BlobWriter w) => MagicProperties.WriteObjectPoe2(w, (byte)Rarity, Mods, NameWords);

    private static void Pool(BlobWriter w, uint current) => w.U32(current).U32(0).U16(0).U32(0).U32(0);
}

/// <summary>A monster to create in an area: its MonsterVarieties Id and row, its level and its object, and the variety's
/// and level's combat values when the server has them: its melee <paramref name="Attack"/> and its projectile skill's
/// <paramref name="Ranged"/> attack (wave 45).</summary>
public sealed record Poe2Monster(string VarietyId, ushort Row, byte Level, MonsterObjectPoe2 Object,
    World.Poe2Monsters.Variety? Variety = null, World.Poe2Monsters.LevelStats? LevelStats = null,
    World.Poe2Monsters.Attack? Attack = null, World.Poe2Monsters.Attack? Ranged = null)
{
    public string TypePath => MonsterTypeNamesPoe2.Path(VarietyId, Row, TypeLevel ?? Level);

    /// <summary>The level in its type's name when its rules use another <see cref="Level"/> (a practice target). The client
    /// knows only the pairs of variety and level that the area names (InstanceProtocolPoe2.MonsterTypes) and ends at any other.</summary>
    public byte? TypeLevel { get; init; }

    /// <summary>Which of the area's boss placements it is (World.Poe2Bosses.Place), the same on every entry into the
    /// instance; null for one placed otherwise.</summary>
    public string? Placement { get; init; }

    /// <summary>A magic or rare monster's mods and what they sum to (World.Poe2MonsterRarity); null for a normal one.</summary>
    public World.Poe2MonsterRarity.Rolled? Rolled { get; init; }

    /// <summary>Of a pack whose rare monster has the affix that lets the others stand up again: the same object for all of them (InstanceSessionPoe2.RevivesMinions.cs).</summary>
    public object? RevivalBand { get; init; }

    /// <summary>The factor of its rare leader's affix on its experience (World.Poe2MonsterRarity.PackLifeExperience).</summary>
    public double PackExperience { get; init; } = 1;

    /// <summary>A monster kept back for a boss (wave 75: its adds, the variety a fight hands over to): its type is
    /// registered with the area's on entering, but the object is created only when the boss wakes it
    /// (<see cref="BossContextPoe2.Summon"/>); until then it neither acts nor counts as alive.</summary>
    public bool Dormant { get; init; }
    public bool SirenAmbusher { get; init; }

    /// <summary>The ACT stance it waits in when its spawner names one (<see cref="World.Poe2RoomSpawners"/>): its name and its place among the ACT's.</summary>
    public (string Name, byte Number)? WaitStance { get; init; }

    /// <summary>From how many cells one that waits comes out, where that is known of its spawner; null: the rule of its kind.</summary>
    public int? RisesAt { get; init; }

    /// <summary>It is created only when it comes out of its spawner, between so many seconds after she came near; null: it is there from the start.</summary>
    public (double AtLeast, double AtMost)? ComesAfter { get; init; }

    /// <summary>Of an arena test (<see cref="World.Poe2ArenaTests"/>), kept back until its wave: the test's controller cell and the wave.</summary>
    public ((int X, int Y) Controller, int Wave)? ArenaWave { get; init; }

    /// <summary>Buried under one of Plunder's Point's markers (<see cref="World.Poe2Expedition.Target"/>), kept back until a blast: its index.</summary>
    public int? Buried { get; init; }

    /// <summary>A strongbox's guard (<see cref="World.Poe2Strongboxes"/>), kept back until its box is opened: the box, the pack in it and
    /// its own number in the box.</summary>
    public (int Box, int Pack, int Number)? StrongboxGuard { get; init; }

    /// <summary>One of those an obelisk of the Red Vale calls, kept back until it is clicked: the obelisk's cell.</summary>
    public (int X, int Y)? ObeliskSoldier { get; init; }

    /// <summary>A monster kept back that comes to its place once the player is within these cells, and acts after these seconds
    /// (<see cref="Poe2RoomSpawners.Pigs"/>).</summary>
    public (int Cells, double ActsAfter)? ComesAt { get; init; }

    /// <summary>The skill such a monster comes with (its walk_emerge: the client shows it walking in to its place), or null.</summary>
    public uint? ComesWith { get; init; }

    /// <summary>Of an essence prison (<see cref="World.Poe2EssencePrisons"/>), kept back until it is broken: the prison's number.</summary>
    public int? EssencePrison { get; init; }

    /// <summary>The modifiers its prison's essences give it (Mods Ids), on the rare one only.</summary>
    public IReadOnlyList<string> EssenceMods { get; init; } = [];

    /// <summary>Of a camp of the Conquerors league (<see cref="World.Poe2SupplyCamps"/>): the camp's number in the level.</summary>
    public int? Camp { get; init; }

    /// <summary>Its MonsterVarieties HASH16, by which a crystal names it; 0: not known.</summary>
    public ushort VarietyHash { get; init; }

    /// <summary>Killed on an earlier visit to the instance (<see cref="World.Poe2InstanceMonsters"/>): not in the world
    /// until Resurrect at Checkpoint brings the area's monsters back.</summary>
    public bool Killed { get; init; }

    /// <summary>It waits hidden until it emerges, or steps its Transitionable when it aggroes (wave 80,
    /// InstanceSessionPoe2.Emerge.cs); null for neither.</summary>
    public World.Poe2MonsterEmerge.Entry? Emerge { get; init; }

    /// <summary>Its skill set and AI hints (wave 96, InstanceSessionPoe2.MonsterSkills.cs); null: the generic AI.</summary>
    public World.MonsterKit? Kit { get; init; }

    /// <summary>The invisible helpers its modifiers bring (InstanceSessionPoe2.MonsterHelpers.cs).</summary>
    public IReadOnlyList<World.Poe2ModHelper> Helpers { get; init; } = [];

    /// <summary>The invisible monsters that only announce what its modifiers do, by the modifier's Id (InstanceSessionPoe2.Warnings.cs).</summary>
    public IReadOnlyDictionary<string, Poe2Monster> Warners { get; init; } = System.Collections.Frozen.FrozenDictionary<string, Poe2Monster>.Empty;

    /// <summary>What such an announcer strikes with when its warning is over (the grounds on death), or null.</summary>
    public World.Poe2ModHelper.StrikePart? Blow { get; init; }

    /// <summary>The client has no animation for its melee (<see cref="World.Poe2ActionStart"/>): it never swings.</summary>
    public bool NoSwing { get; init; }
}