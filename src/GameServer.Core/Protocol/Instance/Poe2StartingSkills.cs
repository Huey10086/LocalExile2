using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skills every new PoE2 character has (PORTING-POE2.md wave 21), from the 0.5.5e data:
/// <list type="bullet">
/// <item>Punch, the unarmed attack: GrantedEffects MeleeUnarmedPlayer (ActiveSkills player_melee_unarmed, action
/// Melee 0xb188), GEPL row 40 and GESSPL row 40 at level 1;</item>
/// <item>the dodge roll: Characters StartingSkill, GEPL row 899 (DodgeRollPlayer, action DodgeRoll 0xed4c), GESSPL
/// row 905. It is the same for every class. Its record carries its travel distance (the client's roll does not move
/// without it, InstanceSessionPoe2.Dodge.cs).</item>
/// </list>
/// The unarmed weapon is the class's: Characters WeaponSpeed (606 ms for every class), MinDamage, MaxDamage and
/// MaxAttackDistance. As in PoE1 the server sends final values in the player's and the attack's stats; the client
/// derives none of them (keys are Stats.datc64 row + 1).
/// A class with a starting weapon swings it with Default Attack (GrantedEffects MeleePlayer, ActiveSkills player_melee,
/// GEPL and GESSPL row 0), whose ActiveSkillWeaponRequirement 36 "Any Melee Weapon and Unarmed" takes the one hand mace:
/// the attack takes the weapon's values, and main_hand_weapon_type is the weapon's WieldableClasses row (0 unarmed, 5 one
/// hand mace), the index of the client's per-weapon tables at 0x142f65698-0x142f65737. With a weapon in hand the client
/// never sends Punch (an Unarmed skill), and the weapon's own basic attack (the Wooden Club's Mace Strike, GEPL and GESSPL
/// row 400, <see cref="Poe2Items.ItemType.Attack"/>) stays greyed out ("[Not enough mana]") although the club counts as
/// usable and the Actor's hand types are sent; Default Attack hit and killed zombies live (2026-11-04). PORTING-POE2.md
/// wave 26.
/// </summary>
public static class Poe2StartingSkills
{
    public const uint PunchEffectsPerLevelRow = 40, PunchStatSetsPerLevelRow = 40;
    public const uint DefaultAttackEffectsPerLevelRow = 0, DefaultAttackStatSetsPerLevelRow = 0;
    public static uint DodgeRollEffectsPerLevelRow => 939u;
    public static uint DodgeRollStatSetsPerLevelRow => 1025u;
    public const uint PunchId = ActorSkillsPoe2.FirstSkillId, DodgeRollId = ActorSkillsPoe2.FirstSkillId + 1;

    /// <summary>The weapon's own basic attack (Mace Strike for a mace: the item type's <see cref="Poe2Items.BasicAttack"/>),
    /// granted beside Default Attack with the same weapon values (wave 28).</summary>
    public const uint WeaponAttackId = ActorSkillsPoe2.FirstSkillId + 2;

    /// <summary>The skill the weapon grants by itself (a wand's Chaos Bolt).</summary>
    public const uint WeaponGrantedSkillId = ActorSkillsPoe2.FirstSkillId + 3;

    /// <summary>The skill the off hand grants by itself: a shield's Raise Shield, a parrying blade's Parry.</summary>
    public const uint OffHandGrantedSkillId = ActorSkillsPoe2.FirstSkillId + 4;

    /// <inheritdoc cref="OffHandGrantedSkillId"/>
    public const uint BlockingSkillId = OffHandGrantedSkillId;

    /// <summary>How far a weapon's spell projectile reaches, in cells (ours: the data's range is per projectile type).</summary>
    public const int SpellProjectileRange = 60;

    /// <summary>The skill record's source byte for a skill of weapon set I: bits 7-6 the set (1 = I, 2 = II), bits 5-0 the
    /// hand record. The client's weapon check (0x141e89b60 / 0x141d82bc0) takes the hand types of that record (the
    /// Actor's +0x2c8 + 0x28 × record); a skill of set 0 gets the Actor's defaults (+0x924: Unarmed, none), which is
    /// what greyed the weapon's attack (Frida, 2026-11-04). The record is the weapon set's (<see cref="WeaponSetSource"/>).</summary>
    public const byte WeaponSetOneSource = 0x40;

    /// <summary>The source byte of a skill used with a weapon set's hands (0 = set I). Bits 5-0 name both the Actor's hand record
    /// (0x1423e27ba) and the Stats list of the set (0x142574f00: bits 5-0 | 0x40, the ids of <see
    /// cref="InstanceCombatPoe2.WeaponSetLists"/>), build 27491293.</summary>
    public static byte WeaponSetSource(byte set) => (byte)(WeaponSetOneSource | set);

    public static uint MainHandMinimumPhysicalDamage => 0x110u;
    public static uint MainHandMaximumPhysicalDamage => 0x111u;
    public static uint MainHandMinimumTotalDamage => 0x290u;
    public static uint MainHandMaximumTotalDamage => 0x291u;
    public const uint MainHandBaseWeaponAttackDurationMs = 0x138;

    /// <summary>main_hand_total_base_attack_duration_ms (Stats row 8058 + 1): the base the client's attack action times
    /// its animation from (0x141a4e260 reads it for an attack, vt+0x740, of the main hand, action +0x395; 0 there makes
    /// the client log "missing attack d…" and ask for 1.0 s). The weapon's own time is what the server's attack uses.</summary>
    public static uint MainHandTotalBaseAttackDurationMs => 0x1f16u;
    public static uint HundredTimesAttacksPerSecond => 0x2b2u;
    public static uint HundredTimesDamagePerSecond => 0x2b3u;
    public static uint DisplayHundredTimesDamagePerSkillUse => 0x7b0u;
    public static uint SkillUsesMainHand => 0x1bbcu;
    public const uint MainHandBaseMaximumAttackDistance = 0x13c;
    public static uint MainHandMaximumAttackDistance => 0x4c2u;
    public const uint MainHandWeaponType = 0x3;

    public const int UnarmedAttackMs = 606, UnarmedAttackDistance = 8, UnarmedMinimumDamage = 2;

    /// <summary>Characters MaxDamage by row: 8 for the Marauder and the Warrior, 6 for the StrDex and StrInt classes,
    /// 5 for the others.</summary>
    public static int UnarmedMaximumDamage(Poe2Classes.Row row) => (row.Strength, row.Dexterity, row.Intelligence) switch
    {
        (15, _, _) => 8,
        (11, 11, _) or (11, _, 11) => 6,
        _ => 5,
    };

    /// <summary>The unarmed weapon's final stats: in the player's Stats and in the attack's.</summary>
    public static IReadOnlyList<(uint Key, int Value)> UnarmedStats(Poe2Classes.Row row) =>
        [.. WeaponStats(UnarmedMinimumDamage, UnarmedMaximumDamage(row), UnarmedAttackMs, UnarmedAttackDistance),
            (MainHandTotalBaseAttackDurationMs, UnarmedAttackMs)];

    /// <summary>The main hand's final stats: the weapon's when it has values, else unarmed; with a weapon in the off hand
    /// its timing and reach too (<see cref="OffHandStats"/>).</summary>
    public static IReadOnlyList<(uint Key, int Value)> MainHandStats(Poe2Classes.Row row, Poe2Items.ItemType? weapon,
        Poe2Items.ItemType? offHand = null) =>
        InstanceGemsPoe2.BothHands([
            .. weapon?.Weapon is { } v
                ? [.. WeaponStats(v.MinimumDamage, v.MaximumDamage, v.AttackMs, v.Range, v.DamageByType), (MainHandTotalBaseAttackDurationMs, v.AttackMs),
                    (MainHandWeaponType, weapon.Wieldable ?? 0)]
                : UnarmedStats(row),
            .. OffHandStats(offHand),
        ]);

    /// <summary>
    /// The off hand's attack timing and reach, for a weapon in the off hand (a dual-wielded pair; a shield or a focus has
    /// no weapon values and gives none): off_hand_base_weapon_attack_duration_ms, off_hand_total_base_attack_duration_ms
    /// and off_hand_maximum_attack_distance (<see cref="Poe2AttackTime"/>). An attack both hands can use and whose clip key
    /// names no hand is timed by the off hand when its sequence is odd (0x141a4ef50; the player's 0x1c8 carries 0xffff),
    /// and without these stats the client found a 0 base and asked for 1.0 s. On 1.0 with its damage by type and in total, for the
    /// average of both hands (<see cref="InstanceGemsPoe2.BothHands"/>).
    /// </summary>
    public static IReadOnlyList<(uint Key, int Value)> OffHandStats(Poe2Items.ItemType? offHand) =>
        offHand?.Weapon is { } o
            ? [(Poe2AttackTime.OffHandBaseWeaponAttackDurationStat, o.AttackMs), (Poe2AttackTime.OffHandTotalBaseAttackDurationStat, o.AttackMs),
                (Poe2AttackTime.OffHandMaximumAttackDistanceStat, o.Range), .. OffHandDamage(o)]
            : [];

    private static IEnumerable<(uint Key, int Value)> OffHandDamage(Poe2Items.WeaponValues o)
    {
        var made = WeaponStats(o.MinimumDamage, o.MaximumDamage, o.AttackMs, o.Range, o.DamageByType);
        foreach (var keys in InstanceGemsPoe2.DamageKeys.Values.Append((MainHandMinimumTotalDamage, MainHandMaximumTotalDamage)))
            foreach (uint key in new[] { keys.Item1, keys.Item2 })
                if (made.Any(s => s.Key == key)) yield return (key + InstanceGemsPoe2.OffHandDamageKey, made.First(s => s.Key == key).Value);
    }

    /// <summary>The off hand's stat keys (<see cref="OffHandStats"/>): an equipment change sends each, 0 when gone.</summary>
    public static readonly uint[] OffHandKeys =
        [Poe2AttackTime.OffHandBaseWeaponAttackDurationStat, Poe2AttackTime.OffHandTotalBaseAttackDurationStat, Poe2AttackTime.OffHandMaximumAttackDistanceStat,
            .. InstanceGemsPoe2.DamageKeys.Values.Append((MainHandMinimumTotalDamage, MainHandMaximumTotalDamage))
                .SelectMany(k => new[] { k.Item1 + InstanceGemsPoe2.OffHandDamageKey, k.Item2 + InstanceGemsPoe2.OffHandDamageKey })];

    /// <summary>An attack's final stats as a main hand's: damage, attack time (ms) and reach (cells). Monsters' attacks
    /// carry them too.</summary>
    public static IReadOnlyList<(uint Key, int Value)> WeaponStats(int min, int max, int attackMs, int range,
        Poe2ItemProperties.WeaponStats? damage = null)
    {
        int aps100 = 100_000 / attackMs, average100 = (min + max) * 50;
        List<(uint Key, int Value)> stats =
        [
            (MainHandMinimumPhysicalDamage, damage?.PhysicalMinimum ?? min), (MainHandMaximumPhysicalDamage, damage?.PhysicalMaximum ?? max),
            (MainHandMinimumTotalDamage, min), (MainHandMaximumTotalDamage, max),
            (MainHandBaseWeaponAttackDurationMs, attackMs),
            (HundredTimesAttacksPerSecond, aps100), (HundredTimesDamagePerSecond, average100 * aps100 / 100),
            (DisplayHundredTimesDamagePerSkillUse, average100), (SkillUsesMainHand, 1),
            (MainHandBaseMaximumAttackDistance, range), (MainHandMaximumAttackDistance, range),
        ];
        if (damage is not null)
        {
            Add(DamageType.Fire, damage.FireMinimum, damage.FireMaximum);
            Add(DamageType.Cold, damage.ColdMinimum, damage.ColdMaximum);
            Add(DamageType.Lightning, damage.LightningMinimum, damage.LightningMaximum);
            Add(DamageType.Chaos, damage.ChaosMinimum, damage.ChaosMaximum);
        }
        return stats;

        void Add(DamageType type, int low, int high)
        {
            if (low == 0 && high == 0) return;
            var keys = InstanceGemsPoe2.DamageKeys[type];
            stats.Add((keys.Min, low));
            stats.Add((keys.Max, high));
        }
    }

    /// <summary>The attack (Punch unarmed, Default Attack with a weapon) with the main hand's values, the dodge roll, and
    /// with a weapon its own basic attack (<see cref="WeaponAttackId"/>), for the player's Actor.</summary>
    public static IReadOnlyList<GrantedSkillPoe2> For(Poe2Classes.Row row, Poe2Items.ItemType? weapon = null, Poe2Items.ItemType? offHand = null,
        Poe2Gems? gems = null, byte weaponSet = 0, int? offHandClass = null, int form = 0, int characterLevel = 1) =>
    [
        weapon?.Weapon is null
            ? PunchRecord(gems, characterLevel, MainHandStats(row, weapon, offHand))
            : new(PunchId, DefaultAttackEffectsPerLevelRow, DefaultAttackStatSetsPerLevelRow, MainHandStats(row, weapon, offHand),
                SkillStats: WeaponActionStats && gems is not null && weapon.Attack is not { Projectile: true } ? [(StepStat, DefaultAttackStep)] : null),
        new(DodgeRollId, DodgeRollEffectsPerLevelRow, DodgeRollStatSetsPerLevelRow, InstanceSessionPoe2.DodgeRollRecordStats),
        .. weapon is { Weapon: not null } && AttackRows(weapon, offHandClass ?? offHand?.Wieldable ?? 0, gems, form) is { } first && AtCharacterLevel(gems, first, characterLevel) is { } attack
            ? new[] { WithFurtherSets(gems, new(WeaponAttackId, attack.EffectsPerLevelRow, attack.StatSetsPerLevelRow,
                WithOwnReach(gems, attack, MainHandStats(row, weapon, offHand)), WeaponSetSource(weaponSet),
                AdditionalStatSetRows: ExtraStatSets(gems, attack.EffectsPerLevelRow, attack.StatSetsPerLevelRow),
                SkillStats: WeaponAttackStats(gems, attack.EffectsPerLevelRow, WeaponActionStats))) }
            : [],
        .. Granted(weapon, gems, weaponSet) is { } granted ? new[] { granted } : [],
    ];

    /// <summary>Whether the hands' own attacks (Bow Shot, Mace Strike, Punch) grow with the character (env <c>Game_POE2_PLAIN_ATTACK_LEVELS</c>, on unless "0").
    /// Recorded on the official server, 28 Dec, 1.0.1: levels 1, 2, 3, 4, 5 from character level 1, 3, 6, 10, 14, in all 321 states: the gems' requiredLevels.</summary>
    public static bool PlainAttackLevels { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PLAIN_ATTACK_LEVELS") != "0";

    /// <summary>The level such an attack has at a character level: the highest whose required level it has reached; the first without that table.</summary>
    internal static Poe2Gems.Level PlainLevel(Poe2Gems.Gem gem, int characterLevel) => PlainAttackLevels && gem.RequiredLevels.Count > 0
        ? gem.Levels.LastOrDefault(l => gem.RequiredLevels.Any(r => r.GemLevel == l.GemLevel && r.Character <= characterLevel)) ?? gem.Levels[0] : gem.Levels[0];

    private static Poe2Items.BasicAttack AtCharacterLevel(Poe2Gems? gems, Poe2Items.BasicAttack attack, int characterLevel) =>
        characterLevel > 1 && PlainAttackLevels && GemOfRow(gems, attack.EffectsPerLevelRow) is { Gem: var gem } && PlainLevel(gem, characterLevel) is { StatSetRows: [var set, ..] } level
            ? attack with { EffectsPerLevelRow = level.EffectsPerLevelRow, StatSetsPerLevelRow = set } : attack;

    private static GrantedSkillPoe2 PunchRecord(Poe2Gems? gems, int characterLevel, IReadOnlyList<(uint Key, int Value)> hand)
    {
        var punch = AtCharacterLevel(gems, new(PunchEffectsPerLevelRow, PunchStatSetsPerLevelRow), characterLevel);
        return new(PunchId, punch.EffectsPerLevelRow, punch.StatSetsPerLevelRow, hand, SkillStats: WeaponAttackStats(gems, punch.EffectsPerLevelRow, WeaponActionStats));
    }

    /// <summary>melee_conditional_step_distance, and Default Attack's own (GrantedEffectStatSets row 0, as Punch's and the weapons'). Default Attack is
    /// in no gem table; with a bow it is a shot, which steps nowhere (its record leaves it out: ours).</summary>
    internal static readonly uint StepStat = Poe2ActionStatReads100.Keys["melee_conditional_step_distance"];
    private const int DefaultAttackStep = 10;

    /// <summary>Whether the records of the hands' attacks (the weapon's own, Default Attack and Punch) have what their action reads, as a gem's has: above
    /// all melee_conditional_step_distance, which all of them have in the data. Without it the client's step is 0 (0x141d853e0 reads the record's
    /// stats), so it walks those cells further before the swing (real client 2026-12-27: Mace, Sword and Quarterstaff Strike begin at 17 to 18
    /// cells instead of 27). InstanceSessionPoe2.PlayerMeleeStep takes what the record has. env Game_POE2_WEAPON_ACTION_STATS=0 turns it off.</summary>
    public static bool WeaponActionStats { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WEAPON_ACTION_STATS") != "0";

    /// <summary>What the weapon's own attack's record has beside the hands' stats: its pace and, with <paramref name="action"/>, what its action reads.</summary>
    internal static IReadOnlyList<(uint Key, int Value)>? WeaponAttackStats(Poe2Gems? gems, uint effectsPerLevelRow, bool action) =>
        action ? WithActionStats(gems, effectsPerLevelRow, PaceStats(gems, effectsPerLevelRow)) : PaceStats(gems, effectsPerLevelRow);

    // The attack's own melee_range_+ (a spear's without anything in the off hand: 4). Not on Default Attack, whose hand every gem's is.
    private static IReadOnlyList<(uint Key, int Value)> WithOwnReach(Poe2Gems? gems, Poe2Items.BasicAttack attack, IReadOnlyList<(uint Key, int Value)> hand) =>
        GemOfRow(gems, attack.EffectsPerLevelRow) is var (gem, level)
            ? InstanceGemsPoe2.WithMeleeRange(gem, level.GemLevel, new(hand, 0))?.Stats ?? hand : hand;

    // The weapon's own attack by both hands (Poe2Gems.WeaponAttack: two maces have another one than a single mace), at level 1;
    // a bow's and a crossbow's, and any without the table, by the item alone. A talisman, which has none in the item table, gives the
    // attack of the form chosen for it, and a trap tool, which has none there either, the client's for its class (CharacterMeleeSkills:
    // Shrapnel Trap; every trap tool has the implicit TrapImplicitDisplayShrapnelTrap1).
    private static Poe2Items.BasicAttack? AttackRows(Poe2Items.ItemType weapon, int offHandClass, Poe2Gems? gems, int form) =>
        weapon.Wieldable == Poe2Items.TalismanWieldable
            ? gems?.FormAttack(form)?.Levels is [{ StatSetRows: [var first, ..] } animal, ..] ? new(animal.EffectsPerLevelRow, first) : weapon.Attack
        : weapon is { Attack: null, Wieldable: int tool } ? gems?.WeaponAttack(tool, offHandClass)?.Levels is [{ StatSetRows: [var throws, ..] } trap, ..]
            ? new(trap.EffectsPerLevelRow, throws) : null
        : weapon is { Attack: { Projectile: false } own, Wieldable: int main } && gems?.WeaponAttack(main, offHandClass)?.Levels is [{ StatSetRows: [var set, ..] } level, ..]
            ? own with { EffectsPerLevelRow = level.EffectsPerLevelRow, StatSetsPerLevelRow = set } : weapon.Attack;

    /// <summary>
    /// The GESSPL rows of the effect's AdditionalStatSets (StatSet2 …) at the given GEPL row, from the gem table
    /// (gems.json "levels": [level, GEPL row, [StatSet1 row, AdditionalStatSets rows…]]): null when the effect has none.
    /// The 1.0 client's GEPL reference parser (0x142b4b4e0) reads one more stat-set reference from the wire per entry of
    /// the GrantedEffects row's AdditionalStatSets (+0xb9) after the first, so a record without them misaligns the rest of
    /// the skill record: the 2H sword's Sword Slash (effect Melee2HSwordPlayer, GEPL row 280, sets 240, 881, 921, 961)
    /// crashed the client on equip and on load at 0x142b4b370 (a garbage GESSPL row read as null).
    /// </summary>
    public static IReadOnlyList<uint>? ExtraStatSets(Poe2Gems? gems, uint effectsPerLevelRow, uint statSetsPerLevelRow)
    {
        if (gems is null) return null;
        foreach (var gem in gems.Gems)
            foreach (var level in gem.Levels)
                if (level.EffectsPerLevelRow == effectsPerLevelRow && level.StatSetRows.Count > 1 && level.StatSetRows[0] == statSetsPerLevelRow)
                    return [.. level.StatSetRows.Skip(1)];
        return null;
    }

    // The record with the lists of its further stat sets (Poe2FurtherSetStats), by the gem table. No supports, and the player's
    // areas and durations are left out: the main list has no radius or duration of its own here either.
    private static GrantedSkillPoe2 WithFurtherSets(Poe2Gems? gems, GrantedSkillPoe2 record)
    {
        if (gems is null || record.AdditionalStatSetRows is not { Count: > 0 }) return record;
        foreach (var gem in gems.Gems)
            foreach (var level in gem.Levels)
                if (level.EffectsPerLevelRow == record.EffectsPerLevelRow && level.StatSetRows.Count > 1 && level.StatSetRows[0] == record.StatSetsPerLevelRow)
                    return record with
                    {
                        FurtherSetStats = Poe2FurtherSetStats.Of(gem.Effect, level.Combat, record.RecordStats, _ => 0, new SkillModifiers(),
                            (stats, flags) => Poe2SkillRecordStats.PlayerProjectileStats(stats, flags, gem.Effect.Types, 0)),
                    };
        return record;
    }

    // The walk during the skill granted with this GEPL row (Poe2SkillRecordStats.PlayerPaceStats) and, for a shot, what a gem's shot has: its release, count and the arrow's art; null when the gem table
    // does not have it.
    private static IReadOnlyList<(uint Key, int Value)>? PaceStats(Poe2Gems? gems, uint effectsPerLevelRow) =>
        gems?.Gems.FirstOrDefault(g => g.Levels.Any(l => l.EffectsPerLevelRow == effectsPerLevelRow)) is { } gem
            && new List<(uint Key, int Value)>([.. Poe2SkillRecordStats.PlayerPaceStats(gem.Effect),
                .. gem.Effect.Sets is [var set, ..]
                    ? Poe2SkillRecordStats.PlayerProjectileStats(set.Stats, set.Flags, gem.Effect.Types, 0) is { Count: > 0 } shot ? shot
                        : Poe2SkillRecordStats.ArrowArt(set.Stats, set.Flags, gem.Effect.Types) : []]) is { Count: > 0 } stats ? stats : null;

    private static (Poe2Gems.Gem Gem, Poe2Gems.Level Level)? GemOfRow(Poe2Gems? gems, uint effectsPerLevelRow) =>
        gems?.Gems.FirstOrDefault(g => g.Levels.Any(l => l.EffectsPerLevelRow == effectsPerLevelRow)) is { } gem
            ? (gem, gem.Levels.First(l => l.EffectsPerLevelRow == effectsPerLevelRow)) : null;

    // The cooldown of the skill granted with this GEPL row, as its gem's.
    private static SkillCooldownPoe2 CooldownOf(Poe2Gems? gems, uint effectsPerLevelRow) =>
        InstanceGemsPoe2.CooldownsOnSkillBar && GemOfRow(gems, effectsPerLevelRow) is var (gem, level)
            ? SkillCooldownPoe2.Of(level.Combat, null, 0, SkillCooldownPoe2.SkillStats(gem, level.GemLevel)) : SkillCooldownPoe2.None;

    // What the client's action of the skill reads beside those, as a gem's record has it: its times, its limits, the count of what it empowers.
    private static IReadOnlyList<(uint Key, int Value)>? WithActionStats(Poe2Gems? gems, uint effectsPerLevelRow, IReadOnlyList<(uint Key, int Value)>? stats)
    {
        if (GemOfRow(gems, effectsPerLevelRow) is not var (gem, level)) return stats;
        var own = SkillCooldownPoe2.SkillStats(gem, level.GemLevel);
        var has = (stats ?? []).Select(s => s.Key).ToHashSet();
        List<(uint Key, int Value)> all = [.. stats ?? [], .. Poe2SkillRecordStats.ActionStats(gem.Effect, own, name => own.GetValueOrDefault(name), 1, 1).Where(s => has.Add(s.Key))];
        return all.Count > 0 ? all : null;
    }

    private static IReadOnlyList<(uint Key, int Value)>? CastAndCooldown(int castMs, SkillCooldownPoe2 cooldown)
    {
        List<(uint Key, int Value)> stats = castMs > 0 ? [(InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat, castMs)] : [];
        if (cooldown.HasCooldown) stats.AddRange(cooldown.RecordStats());
        return stats.Count > 0 ? stats : null;
    }

    /// <summary>The skill a weapon grants by itself at level 1 (the Withered Wand's Chaos Bolt), of the given weapon set, with
    /// its spell damage and cast time for the server's hits; null for a weapon without one. Its record carries the cast
    /// time as virtual_base_spell_cast_time_ms (<see cref="InstanceGemsPoe2.CastTimeStats"/>): without it the client
    /// asked for 1.0 s (Chaos Bolt's contact at clip 0.5 s about 495 ms in, logs/hit-timing-session1).</summary>
    public static GrantedSkillPoe2? Granted(Poe2Items.ItemType? weapon, Poe2Gems? gems = null, byte weaponSet = 0) =>
        weapon?.Grants is { Levels: [var first, ..] } g
            ? WithFurtherSets(gems, new(WeaponGrantedSkillId, (uint)first[1], (uint)first[2],
                Stats: CastAndCooldown(g.CastMs, CooldownOf(gems, (uint)first[1])), Source: WeaponSetSource(weaponSet),
                AdditionalStatSetRows: ExtraStatSets(gems, (uint)first[1], (uint)first[2]), SkillStats: WithActionStats(gems, (uint)first[1], PaceStats(gems, (uint)first[1])),
                CooldownMs: (uint)Math.Max(0, CooldownOf(gems, (uint)first[1]).BaseMs),
                // The record of an effect with a MinionType carries the minion list (a sceptre's Skeletal Warriors).
                Minion: gems?.Gems.Any(gem => gem.Effect.Minion && gem.Effect.Id == g.Id) == true,
                Spell: new AttackPoe2(first[3], Math.Max(first[3], first[4]), g.CastMs > 0 ? g.CastMs : 1000, SpellProjectileRange,
                    Projectile: true)))
            : null;
}
