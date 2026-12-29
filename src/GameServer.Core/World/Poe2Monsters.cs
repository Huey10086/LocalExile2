using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The PoE2 monster varieties the server can create (PORTING-POE2.md, wave 20): MonsterVarieties rows with their .ot
/// components, from data/poe2/monster-varieties.json, and the monsters an area's capture places.
/// </summary>
public static class Poe2Monsters
{
    /// <param name="Components">The variety's .ot components in deserialize order.</param>
    /// <param name="SharedStates">Its StateMachine's shared states, in .ot order.</param>
    /// <param name="LifeMultiplier">MonsterVarieties' multipliers of the level's base values, in percent; AttackSpeed is
    /// the attack time in ms, the distances and MaxAgroRange are in cells and MovementSpeed in cells per second, as PoE1's
    /// server reads them (wave 22).</param>
    /// <param name="DamageSpread">Its MonsterTypes DamageSpread, in percent either side.</param>
    /// <param name="ContactMs">When its swing reaches the target (ms into the attack: its melee trail's middle), 0 when
    /// not known.</param>
    /// <param name="AttackEffect">Its melee GrantedEffects row (its attack), and that effect's rows by level:
    /// [level, GrantedEffectsPerLevel row, GrantedEffectStatSetsPerLevel row, one GESSPL row per AdditionalStatSets
    /// entry] (wave 23).</param>
    /// <param name="AttackMinion">That effect has a GrantedEffects MinionType: its skill record carries the minion list.</param>
    /// <param name="Ranged">Its projectile skill, when it has one (wave 45).</param>
    /// <param name="ModelSizeMultiplier">MonsterVarieties ModelSizeMultiplier (percent, +0x74): the actor's scale, which the
    /// Monster component writes to the Positioned data (0x141da101e) and the melee range and swing offsets scale by
    /// (Poe2AnimationClock.MeleeRange). 100 when the file predates it.</param>
    /// <param name="SpeedRollMin">MonsterVarieties <c>_75</c> / <c>_76</c>: the range (percent) of the per-object walk speed
    /// roll (<see cref="Poe2MonsterSpeedRoll"/>); both 0 (no roll) when the file predates them.</param>
    /// <param name="Totem">What a totem's own attack does with the player's weapon.</param>
    /// <param name="SpeedRollWalk">MonsterVarieties <c>_84</c> (row +0x2d2): the roll applies to the walk (set for every
    /// served variety).</param>
    /// <param name="SecondarySize">MonsterVarieties <c>_109</c> (row +0x363): the secondary object size. The body is the
    /// larger of it and ObjectSize (<see cref="Body"/>). 0 when the file predates it, as the next two.</param>
    /// <param name="TargetingSize">MonsterVarieties <c>_114</c> (row +0x380): the targeting size where it is not the body's.</param>
    /// <param name="Pushiness">MonsterVarieties <c>_116</c> (row +0x385): which bodies it could push aside.</param>
    /// <param name="EvasionRatio">Its MonsterTypes Evasion (percent), null when the file predates it (<see cref="Evasion"/>).</param>
    /// <param name="ArmourRatio">Its MonsterTypes Armour (percent, <see cref="Armour"/>), null when the file predates it.</param>
    /// <param name="EnergyShieldRatio">Its MonsterTypes EnergyShieldFromLife (percent, <see cref="MonsterEnergyShield"/>, <see cref="MinionEnergyShield"/>).</param>
    /// <param name="Resistances">Only in a player's minion's row, as the next: its own fire, cold, lightning and chaos resistance; null when the file predates these four.</param>
    /// <param name="Critical">Its critical hit chance, 1/100 % (the spell's own when it casts).</param>
    /// <param name="Beast">Its HASH16 when Tame Beast can catch it, by which the gem item names it; 0 for any other.</param>
    /// <param name="TamedAs">The variety its companion or spectre is instead of itself (SpectreOverrides).</param>
    /// <param name="Spectre">Its HASH16 when Bind Spectre can bind it, by which the gem item names it; 0 for any other.</param>
    /// <param name="WeaponSets">Its Stats have enable_weapon_sets, as a player's (the Squire, Lightning Mirage's clones).</param>
    /// <param name="CorpseUnusable">Its Life has corpse_usable = false; false when the file predates it.</param>
    /// <param name="CorpseStays">Its Life has prevent_corpse_sinking = true.</param>
    /// <param name="SharedTimers">How many define_shared_timer entries its StateMachine has.</param>
    public sealed record Variety(string Id, ushort Row, string[] Components, string[]? SharedStates = null,
        string? Name = null, int LifeMultiplier = 100, int DamageMultiplier = 100, int ExperienceMultiplier = 100,
        int AttackSpeed = 0, int MinimumAttackDistance = 0, int MaximumAttackDistance = 0, int MovementSpeed = 0,
        int ObjectSize = 0, int MaxAgroRange = 0, int DamageSpread = 20, int AttackEffect = -1, int[][]? AttackLevels = null,
        int ContactMs = 0, bool AttackMinion = false, RangedSkill? Ranged = null, int ModelSizeMultiplier = 100,
        int SpeedRollMin = 0, int SpeedRollMax = 0, bool SpeedRollWalk = true, int SharedTimers = 0, TotemSkill? Totem = null,
        int SecondarySize = 0, int TargetingSize = 0, int Pushiness = 0, int? EvasionRatio = null,
        int? ArmourRatio = null, int EnergyShieldRatio = 0, int[]? Resistances = null, int Critical = 0, ushort Beast = 0, string? TamedAs = null,
        ushort Spectre = 0, bool WeaponSets = false, int MinAgroRange = 0, bool CorpseUnusable = false, bool CorpseStays = false)
    {
        /// <summary>Its row's ExperienceMultiplier, where its rarity's experience is already in <see cref="ExperienceMultiplier"/>.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public int? OwnExperience { get; init; }

        /// <summary>Its Positioned body on the client.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public Poe2ClientReach.Body Body => Poe2ClientReach.Body.Monster(ObjectSize, SecondarySize, TargetingSize);

        /// <summary>The variety's weapon columns and the table that turns them into slots
        /// (<see cref="Poe2MonsterWeapons.Attach"/>; data/poe2/monster-weapons.json, not this file); null: it holds
        /// nothing.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public Poe2MonsterWeapons.Entry? Weapons { get; init; }
        [System.Text.Json.Serialization.JsonIgnore] public Poe2MonsterWeapons? WeaponTable { get; init; }

        /// <summary>Its MonsterResistances rows (<see cref="Poe2MonsterResistances.Attach"/>; data/poe2/monster-resistances.json, not
        /// this file); null: none.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public Poe2MonsterResistances.Row[]? ResistanceRows { get; init; }

        /// <summary>The resistance (percent) a monster of the variety has of its own, at its rarity and level: its rows' sum.</summary>
        public int BaseResistance(Poe2DamageType type, MonsterRarity rarity, int level)
        {
            int element = type switch { Poe2DamageType.Fire => 0, Poe2DamageType.Cold => 1, Poe2DamageType.Lightning => 2, Poe2DamageType.Chaos => 3, _ => -1 };
            return element < 0 ? 0 : ResistanceRows?.Sum(r => r.At(element, rarity, level)) ?? 0;
        }

        /// <summary>
        /// What one monster of the variety holds (<see cref="Poe2MonsterWeapons.Holds"/>). Of several Weapon1 or Weapon2
        /// rows the client's own pick is a rand() no message seeds; ours is by the monster's cell, so a pack varies and
        /// an area looks the same on every visit.
        /// </summary>
        public MonsterHeld? HeldAt(int x, int y)
        {
            if (Weapons is not { } w || WeaponTable is not { } table) return null;
            int pick = unchecked(x * 73856093 ^ y * 19349663);
            return table.Holds(w, pick, pick >> 8);
        }
    }

    /// <summary>A totem's attack (Shockwave Totem's: ShockwaveTotemQuakePlayer): the radius it hits round the totem (its
    /// active_skill_base_area_of_effect_radius, units), its AttackSpeedMultiplier (percent: −50, half the weapon's speed) and
    /// the weapon damage's BaseMultiplier (per 10,000 past the whole) by the totem's level, [level, multiplier]; its
    /// ActiveSkillTypes, which its supports' and player's modifiers go by (null: an older file).</summary>
    public sealed record TotemSkill(int Radius, int SpeedMultiplier, int[][] Multipliers, string[]? Types = null)
    {
        public double DamageScale(int level) =>
            (10_000 + Multipliers.Where(m => m[0] <= level).DefaultIfEmpty(Multipliers[0]).MaxBy(m => m[0])![1]) / 10_000.0;
    }

    /// <summary>A variety's monster projectile skill (ActiveSkills monster_projectile_*, wave 45), as
    /// monster_varieties.py writes it.</summary>
    /// <param name="Effect">Its GrantedEffects row; <paramref name="Levels"/> its rows by level, as AttackLevels.</param>
    /// <param name="Projectile">The Projectiles row its stat set's monster_projectile_variation names (through
    /// MonsterProjectileAttack / MonsterProjectileSpell), with that row's ProjectileSpeed (world units per second) and
    /// CollisionRadius.</param>
    /// <param name="ActionDistance">Its spell_maximum_action_distance_+% (the Vile Imp's sling: −40).</param>
    /// <param name="Minion">The effect has a MinionType.</param>
    /// <param name="ReleaseMs">When the shot leaves (ms into the attack: the "contact" event of the clip the client plays
    /// for the effect's Animation), 0 when not known.</param>
    /// <param name="UseTarget">The Projectiles row's UseTargetLocation (null in a file written before it).</param>
    public sealed record RangedSkill(int Effect, int[][] Levels, string Projectile, int Speed, int Radius,
        int ActionDistance = 0, bool Minion = false, int ReleaseMs = 0, bool? UseTarget = null)
    {
        /// <summary>Its ActiveSkills Id, its stat set's constants and flags, its ActiveSkillTypes and its variation columns,
        /// as monster-skills.json has a kit's (none in a file written before them).</summary>
        public string? Active { get; init; }
        public IReadOnlyDictionary<string, int>? Stats { get; init; }
        public string[]? Flags { get; init; }
        public string[]? Types { get; init; }
        public int SkillId { get; init; }
        public int ArtVariation { get; init; }
        public int HitEffect { get; init; }

        /// <summary>Its stat set's BaseMultiplier and spell damage, as monster-skills.json has a kit's.</summary>
        public int Multiplier { get; init; }
        public Poe2MonsterSkills.SpellData? Spell { get; init; }

        /// <summary>When it has <c>base_deal_no_damage</c>: the part it triggers that deals the damage, by a kit's rule
        /// (monster_varieties.py, <c>damaging_part</c>: from the effects' names); null when none does.</summary>
        public PartData? Part { get; init; }
        public sealed record PartData(string Id, string Active, int Multiplier = 0, Poe2MonsterSkills.SpellData? Spell = null);

        /// <summary>
        /// What each of its projectiles deals at the touch, by a kit's rules (<see cref="Poe2MonsterSkills.MoveOf"/>): a
        /// spell's own damage, an attack's hit × (1 + BaseMultiplier), with <c>base_deal_no_damage</c> its part's; null for
        /// nothing (neither has any). A file written before the fields: the hit.
        /// </summary>
        public (int Min, int Max)? Damage(Attack hit, int level)
        {
            if (Active is null) return (hit.MinimumDamage, hit.MaximumDamage);
            bool harmless = Flags is { } f && f.Contains("base_deal_no_damage", StringComparer.Ordinal);
            if (harmless && Part is null) return null;
            var (active, multiplier, spell) = harmless ? (Part!.Active, Part.Multiplier, Part.Spell) : (Active, Multiplier, Spell);
            return spell is not null ? Poe2MonsterSkills.SpellHit(spell, multiplier, level)
                : active == "monster_projectile_weapon" || active.Contains("attack", StringComparison.Ordinal)
                    ? Poe2MonsterSkills.Scaled(hit, 1 + multiplier / 10_000.0) : null;
        }

        /// <summary>Every contact event (ms) of the clip the skill plays, when all its clips have the same ones and they
        /// are several; else null (<paramref name="ReleaseMs"/> alone).</summary>
        public int[]? ContactsMs { get; init; }

        /// <summary>The stats its record carries (<see cref="Poe2SkillRecordStats.For"/>): without them the client fires no
        /// projectile.</summary>
        public IReadOnlyList<(uint Key, int Value)> RecordStats() =>
            Poe2SkillRecordStats.For(Active ?? "", Stats, Flags, SkillId, ArtVariation, HitEffect, types: Types);

        /// <summary>How the client fires and flies it with that record.</summary>
        public Poe2MonsterVolley? Volley() => Poe2MonsterVolley.Of(Stats, Flags, Types, Speed, Radius, UseTarget);
    }

    public sealed record ColdDrain(double PerSecond, double Seconds);

    /// <summary>The projectile a ranged attack flies: its Projectiles Id, speed in cells per second and how near its line
    /// the target must be to be struck (cells: the row's CollisionRadius plus <see cref="ShotSlack"/>; the earlier test,
    /// <c>Game_POE2_MONSTER_PROJECTILE_FLIGHT=0</c>). <paramref name="Volley"/> is how the client fires and flies it
    /// (<see cref="Poe2MonsterVolley"/>: the count, the release, the fan, the range, the cell steps and the touch with the
    /// row's CollisionRadius); null for a shot whose row is not known (a boss script's own).</summary>
    public sealed record ShotProjectile(string Id, double CellsPerSecond, double Width, Poe2MonsterVolley? Volley = null)
    {
        /// <summary>The projectile does nothing to what it touches: its skill has <c>base_deal_no_damage</c> and no
        /// triggered part whose damage the server gives it (<see cref="Poe2MonsterSkills.MoveOf"/>).</summary>
        public bool DealsNothing { get; init; }

        /// <summary>What it deals when that is not its attack's hit (<see cref="RangedSkill.Damage"/>), or null.</summary>
        public (int Min, int Max)? Damage { get; init; }
    }

    /// <summary>Cells added to a projectile's CollisionRadius for the player's body and the estimates' error (the
    /// player's Chaos Bolt needed 4 in all, live 2026-11-29).</summary>
    public const double ShotSlack = 1.5;

    /// <summary>The maximum action distance (cells) of a monster projectile skill before its
    /// spell_maximum_action_distance_+%: ours, not the game's (the monster AI files, .ais, are not in the client's
    /// bundles). The Vile Imp's sling, −40 %, throws from 30 cells.</summary>
    public const int BaseShotCells = 50;

    /// <summary>A monster's attack: its damage per hit, attack time, reach (cells), the skill rows its Actor gets, and
    /// when the swing reaches the target (ms into the attack; 0 when not known). A ranged attack (<paramref
    /// name="Projectile"/> set) has its range as the reach and the shot's release as the contact.</summary>
    /// <param name="Minion">Its GrantedEffects row has a MinionType (the record's minion list).</param>
    /// <param name="SkillId">The Actor's id of the skill (the melee is the first, a ranged attack the next).</param>
    public sealed record Attack(int MinimumDamage, int MaximumDamage, int AttackMs, int Reach, uint EffectsPerLevelRow,
        uint StatSetsPerLevelRow, int ContactMs = 0, IReadOnlyList<uint>? AdditionalStatSetRows = null, bool Minion = false,
        ShotProjectile? Projectile = null, uint SkillId = ActorSkillsPoe2.FirstSkillId)
    {
        /// <summary>The skill (GrantedEffects Id) whose damage types the hit has, for a kit's or a boss's move; null for the
        /// variety's own melee or ranged attack (<see cref="Poe2HitTypes.HitOf"/>).</summary>
        public string? Effect { get; init; }
        public Poe2HitTypes.Hit? HitProfile { get; init; }
        public bool AreaImpact { get; init; }
        public ColdDrain? ColdDot { get; init; }

        /// <summary>The sequence of the action that strikes, from which a new count of the target's evasion starts
        /// (<see cref="EvasionEntropy.ClientStart"/>); null for a hit of no numbered action.</summary>
        public ushort? Sequence { get; init; }

        /// <summary>The stats the skill's record carries beside the hand's (<see cref="RangedSkill.RecordStats"/>), or null.</summary>
        public IReadOnlyList<(uint Key, int Value)>? SkillStats { get; init; }
    }

    /// <summary>The percent of their table damage that monsters and bosses deal: 100, the game's numbers. Env
    /// Game_POE2_MONSTER_DAMAGE sets another for a comparison (50 was the default before).</summary>
    public static int DamageScalePercent { get; set; } =
        int.TryParse(Environment.GetEnvironmentVariable("Game_POE2_MONSTER_DAMAGE"), out int percent) && percent > 0 ? percent : 100;

    /// <summary>Whether a monster's hit starts from the client's base damage formula (its truncations, without the
    /// attack time: the monsters disable that scaling; env Game_POE2_MONSTER_BASE_DAMAGE=0 restores the earlier
    /// rounded Damage × DamageMultiplier ± spread). Agents/docs/poe2-offence-calc.md.</summary>

    public static bool ClientBaseDamage { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_BASE_DAMAGE") != "0";

    /// <summary>The attack time of varieties without one.</summary>
    public const int DefaultAttackMs = 1500;

    /// <summary>
    /// A variety's attack at a level, or null without an attack effect or level stats: the level's Damage ×
    /// DamageMultiplier, spread ± DamageSpread. PoE1's server (and Path of Building) also multiply by the attack time in
    /// seconds; PoE2's monsters do not (<see cref="ClientBaseDamage"/>). <see cref="DamageScalePercent"/> of it is dealt.
    /// The skill rows are those of the highest level not above the monster's.
    /// </summary>
    public static Attack? AttackOf(Variety v, LevelStats? level, bool minion = false) =>
        HitOf(v, level, v.AttackLevels, Math.Max(1, v.MaximumAttackDistance), v.ContactMs, minion) is { } a ? a with { Minion = v.AttackMinion } : null;

    /// <summary>The hit of a player's minion of a variety that has no attack of its own (no GrantedEffects: Keeper of the Flame): what the
    /// skills it is given are shares of. Null without level stats.</summary>
    public static Attack? BareHandOf(Variety v, LevelStats? level) => HitOf(v, level, [[1, 0, 0]], Math.Max(1, v.MaximumAttackDistance), 0, minion: true);

    /// <summary>
    /// A variety's ranged attack at a level, or null without a projectile skill or level stats: the hit of its hand (the
    /// melee's; the projectile's own damage is <see cref="ShotProjectile.Damage"/>), its attack time, the skill's rows, its range
    /// (<see cref="BaseShotCells"/> × (1 + spell_maximum_action_distance_+% / 100)) and its shot's release and
    /// projectile. Its skill id is the one after the melee's (the first when the variety has none).
    /// </summary>
    public static Attack? RangedOf(Variety v, LevelStats? level, bool minion = false)
    {
        if (v.Ranged is not { } r) return null;
        int range = Math.Max(1, (int)Math.Round(BaseShotCells * (100 + r.ActionDistance) / 100.0));
        if (HitOf(v, level, r.Levels, range, r.ReleaseMs, minion) is not { } a) return null;
        // The record of a monster without a kit carries its stat set too, so its volley and its damage are that set's.
        var damage = r.Damage(a, level!.Level);
        var projectile = new ShotProjectile(r.Projectile, r.Speed / InstanceSessionPoe2.UnitsPerCell, Math.Max(0, r.Radius) + ShotSlack,
            r.Volley()) { Damage = damage, DealsNothing = damage is null };
        uint id = v.AttackLevels is { Length: > 0 } && level is not null ? ActorSkillsPoe2.FirstSkillId + 1 : ActorSkillsPoe2.FirstSkillId;
        // The release may come after the attack time: a monster's action lasts its clip, played at its own speed (Monster.ot's
        // action_attack_or_cast_time_uses_animation_length).
        return a with { ContactMs = Math.Max(0, r.ReleaseMs), Minion = r.Minion, Projectile = projectile, SkillId = id, SkillStats = r.RecordStats() is { Count: > 0 } own ? own : null,
            Effect = r.Flags?.Contains("base_deal_no_damage", StringComparer.Ordinal) == true ? r.Part?.Id : null };
    }

    private static Attack? HitOf(Variety v, LevelStats? level, int[][]? rows, int reach, int contactMs, bool minion)
    {
        if (level is null || rows is not { Length: > 0 }) return null;
        var row = rows.Where(r => r[0] <= level.Level).DefaultIfEmpty(rows[0]).MaxBy(r => r[0])!;
        int attackMs = v.AttackSpeed > 0 ? v.AttackSpeed : DefaultAttackMs;
        int min, max;
        if (minion && level.MinionDamage > 0)
        {
            // A player's minion (1.0 client 0x1428297a0): MinionDamage in place of Damage. DamageScalePercent is about the
            // monsters' hits on the player and does not apply.
            var (lo, hi) = Poe2OffenceCalc.MonsterBaseDamage((float)level.MinionDamage, attackMs, v.DamageMultiplier, v.DamageSpread,
                scaleByAttackTime: false);
            min = Math.Max(1, lo);
            max = Math.Max(min, hi);
        }
        else if (ClientBaseDamage)
        {
            // The client's monster base damage (Poe2OffenceCalc.MonsterBaseDamage, 0x1423c4810): DefaultMonsterStats
            // Damage × DamageMultiplier (monster_base_relative_offensiveness), ± DamageSpread
            // (monster_base_damage_range), truncated as the client does; then DamageScalePercent. The calculator
            // multiplies by the attack time unless the monster has monster_base_disable_attack_time_scaling, and the
            // monsters have it: 617 of the 619 in PoB-PoE2's Spectres.lua set baseDamageIgnoresAttackSpeed (none sets
            // it false), and poe2db's Beira (11–16 at level 2, attack time 1.695 s) is the unscaled value
            // (PORTING-POE2.md, "Path of Building PoE2"). Which stat row gives a variety the flag is not traced, so
            // every variety is taken to have it.
            var (lo, hi) = Poe2OffenceCalc.MonsterBaseDamage((float)level.Damage, attackMs, v.DamageMultiplier, v.DamageSpread,
                scaleByAttackTime: false);
            min = Math.Max(1, (int)Math.Round(lo * DamageScalePercent / 100.0, MidpointRounding.AwayFromZero));
            max = Math.Max(min, (int)Math.Round(hi * DamageScalePercent / 100.0, MidpointRounding.AwayFromZero));
        }
        else
        {
            double damage = level.Damage * v.DamageMultiplier / 100.0 * DamageScalePercent / 100.0, spread = v.DamageSpread / 100.0;
            min = Math.Max(1, (int)Math.Round(damage * (1 - spread)));
            max = Math.Max(min, (int)Math.Round(damage * (1 + spread)));
        }
        return new(min, max, attackMs, reach, (uint)row[1], (uint)Math.Max(0, row[2]),
            contactMs > 0 && contactMs < attackMs ? contactMs : 0,
            row.Length > 3 ? [.. row.Skip(3).Select(r => (uint)Math.Max(0, r))] : null);
    }

    /// <summary>DefaultMonsterStats at a level: the base values a variety's multipliers scale; AllyLife and MinionDamage are
    /// those of a player's minions, LightStunDamage the inherent light stun damage (percent more) (0 in a file written before them).</summary>
    public sealed record LevelStats(int Level, int Life, double Damage, int Experience, int Accuracy, int Evasion, int Armour,
        int LeechResistance = 0, int RareLeechResistance = 0, int AllyLife = 0, double MinionDamage = 0, int LightStunDamage = 0);

    public const string DefaultPath = "data/poe2/monster-varieties.json", DefaultLevelsPath = "data/poe2/default-monster-stats.json";

    /// <summary>The minion Unearth raises (MinionType SkeletalConstruct).</summary>
    public const string UnearthMinion = "Metadata/Monsters/SkeletalConstruct/BoneConstructPlayerSummoned";

    /// <summary>The life of monsters without level stats (no data/poe2/default-monster-stats.json).</summary>
    public const uint FallbackLife = 30;

    /// <summary>DefaultMonsterStats by level (index = level - 1), or empty without the file.</summary>
    public static IReadOnlyList<LevelStats> LoadLevels(string path = DefaultLevelsPath) =>
        File.Exists(path) ? JsonSerializer.Deserialize<LevelStats[]>(File.ReadAllText(path), JsonOptions) ?? [] : [];

    /// <summary>Whether a monster has the energy shield its type turns a share of its life into.</summary>
    public static bool EnergyShields { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_ENERGY_SHIELD") != "0";

    /// <summary>The energy shield a monster of a variety has at a level before its rarity (client 0x14282ad80): that share of
    /// <see cref="Life"/> (MonsterTypes EnergyShieldFromLife), which is its life no more.</summary>
    public static uint MonsterEnergyShield(Variety v, LevelStats? level) =>
        !EnergyShields || level is null || v.EnergyShieldRatio <= 0 ? 0 : (uint)Math.Min(Life(v, level) - 1, Life(v, level) * v.EnergyShieldRatio / 100);

    /// <summary>A variety's life at a level: the level's base life × LifeMultiplier / 100, cut to a whole point (client 0x14282aa00), at least 1; of a monster with an energy shield both together.</summary>
    public static uint Life(Variety v, LevelStats? level) =>
        level is null ? FallbackLife : (uint)Math.Max(1, level.Life * v.LifeMultiplier / 100);

    /// <summary>
    /// A monster's evasion rating as the client works it out (virtual_base_evasion_rating, 0x14282b0f0), with the
    /// GameConstants MonsterEvasionBase 18, Incremental 6, DexterityRatioMultiplier 2 and Improvement 0.75 (percent a
    /// level). Read live at level 80: 1802 with the ratio 50, 1981 with 60.
    /// </summary>
    public static int Evasion(int ratio, int level)
    {
        int start = 18 + 6 * level;
        return (start + start * (ratio * 2) / 100) * (int)(MathF.Pow(1 + 0.75f / 100, level) * 100) / 100;
    }

    /// <summary>
    /// A monster's armour as the client works it out (virtual_base_physical_damage_reduction_rating, 0x14282b440), with the
    /// GameConstants MonsterArmourBase 2, Incremental 7/4, StrengthRatioMultiplier 3 and Improvement 4.5 (percent a level); at the
    /// ratio 0 it is DefaultMonsterStats Armour.
    /// </summary>
    public static int Armour(int ratio, int level)
    {
        int start = 2 + (int)(level * 1.75f);
        return (start + start * (ratio * 3) / 100) * (int)(MathF.Pow(1 + 4.5f / 100, level) * 100) / 100;
    }

    /// <summary>The life of a player's minion or totem at a level (1.0 client 0x14282aa00): DefaultMonsterStats AllyLife ×
    /// LifeMultiplier / 100, truncated, at least 1, less the part an Arsonist's, a mage's or a Cleric's type turns into energy
    /// shield (<see cref="MinionEnergyShield"/>); the monsters' without the column (an older file).</summary>
    public static uint MinionLife(Variety v, LevelStats? level) =>
        level is { AllyLife: > 0 } ? (uint)(MinionPool(v, level) - MinionEnergyShield(v, level)) : Life(v, level);

    private static int MinionPool(Variety v, LevelStats level) => Math.Max(1, level.AllyLife * v.LifeMultiplier / 100);

    /// <summary>The energy shield a minion has of its own (0x14282ad80): that share of its life (GameConstants
    /// MonsterIntRatioCovertLifeToEnergyShield 100).</summary>
    public static int MinionEnergyShield(Variety v, LevelStats? level) =>
        level is { AllyLife: > 0 } ? Math.Min(MinionPool(v, level) - 1, MinionPool(v, level) * v.EnergyShieldRatio / 100) : 0;

    /// <summary>The varieties by Id, or an empty table without the file.</summary>
    public static IReadOnlyDictionary<string, Variety> Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return new Dictionary<string, Variety>();
        var rows = JsonSerializer.Deserialize<Variety[]>(File.ReadAllText(path), JsonOptions) ?? [];
        if (rows.Any(v => v is null || string.IsNullOrWhiteSpace(v.Id) || v.Components is null ||
                          v.Components.Any(string.IsNullOrWhiteSpace)))
            throw new JsonException("A monster variety needs an id and a valid component list.");
        return rows.ToDictionary(v => v.Id, StringComparer.OrdinalIgnoreCase);
    }

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The later acts' varieties (wave 99: `POE2_LATER_ACTS=1 monster_varieties.py`, a superset of
    /// <see cref="DefaultPath"/> written apart), read only with Game_POE2_LATER_ACTS=1.</summary>
    public const string LaterPath = "data/poe2/monster-varieties-later.json";

    /// <summary>The endgame maps' varieties: their packs' and their bosses' (`POE2_ENDGAME=1 monster_varieties.py`), read
    /// only with Game_POE2_ENDGAME=1.</summary>
    public const string EndgamePath = "data/poe2/monster-varieties-endgame.json";

    /// <summary>Act 1's varieties with the later file's added; Act 1's row wins for an Id both have.</summary>
    public static IReadOnlyDictionary<string, Variety> WithLater(IReadOnlyDictionary<string, Variety> act1, IReadOnlyDictionary<string, Variety> later)
    {
        var merged = new Dictionary<string, Variety>(act1, StringComparer.OrdinalIgnoreCase);
        foreach (var (id, v) in later) merged.TryAdd(id, v);
        return merged;
    }

    /// <summary>The captured objects that are monster varieties the server can write, at <paramref name="level"/>, with
    /// their life from <paramref name="levels"/>; one note per monster left out. <paramref name="minion"/>: the player's
    /// minions, with <see cref="MinionLife"/> and their own damage.</summary>
    public static IReadOnlyList<Poe2Monster> InArea(IReadOnlyList<Poe2Areas.PlacedObject> objects,
        IReadOnlyDictionary<string, Variety> varieties, byte level, IReadOnlyList<LevelStats> levels, List<string> notes, bool minion = false)
    {
        var stats = level >= 1 && level <= levels.Count ? levels[level - 1] : null;
        var monsters = new List<Poe2Monster>();
        foreach (var o in objects.Where(o => o.Type.StartsWith("Metadata/Monsters/", StringComparison.OrdinalIgnoreCase)))
        {
            if (!varieties.TryGetValue(o.Type, out var v)) continue;    // not a variety: a marker or a controller
            if (!MonsterObjectPoe2.CanSerialize(v.Components))
            {
                notes.Add($"{v.Id} at ({o.X}, {o.Y}): components {string.Join(", ", v.Components)} not written");
                continue;
            }
            var attack = AttackOf(v, stats, minion);
            var ranged = RangedOf(v, stats, minion);
            IReadOnlyList<GrantedSkillPoe2>? skills = attack is null && ranged is null ? null
                : [.. new[] { attack, ranged }.OfType<Attack>().Select(a => minion ? MinionSkill(a) : Skill(a))];
            // A type with the shared state "height" locks that height itself, when the state is set (RatKing.ot).
            uint shield = minion ? 0 : MonsterEnergyShield(v, stats);
            bool byState = v.SharedStates?.Contains("height") == true;
            monsters.Add(new(v.Id, v.Row, level, new MonsterObjectPoe2(o.X, o.Y, minion ? MinionLife(v, stats) : Life(v, stats) - shield, v.Components, o.Rotation,
                o.Model, SharedStates: v.SharedStates, Skills: skills) { ExtraStats = minion ? [] : Poe2MonsterRarity.SpeedStats(_ => 0, final: Poe2MonsterSpeeds.Default.Attack(v.Id, null)), EnergyShield = shield, Held = v.HeldAt(o.X, o.Y), SharedTimers = v.SharedTimers, WeaponSets = v.WeaponSets, CorpseUnusable = v.CorpseUnusable, CorpseStays = v.CorpseStays, Height = byState ? null : o.Height, StateHeight = byState ? o.Height : null }, v, stats, attack, ranged) { Placement = o.Placement });
        }
        return monsters;
    }

    /// <summary>What the companion of each beast that can be tamed, and the spectre of each monster that can be bound, is, by the
    /// monster's HASH16.</summary>
    public static Dictionary<ushort, Variety> Beasts(IReadOnlyDictionary<string, Variety> varieties)
    {
        var beasts = new Dictionary<ushort, Variety>();
        foreach (var v in varieties.Values.Where(v => v.Beast != 0 || v.Spectre != 0))
            beasts.TryAdd(v.Beast != 0 ? v.Beast : v.Spectre, v.TamedAs is { } other && varieties.TryGetValue(other, out var companion) ? companion : v);
        return beasts;
    }

    /// <summary>An attack's skill record: its rows, one stat-set reference per AdditionalStatSets entry, the minion list
    /// when its effect has a MinionType (a record missing either stopped the client: wave 23's Vile Imp, Unearth), and
    /// the attack's final numbers as the main hand's.</summary>
    public static GrantedSkillPoe2 Skill(Attack a) => Poe2FurtherSetStats.ForMonster(
        new(a.SkillId, a.EffectsPerLevelRow, a.StatSetsPerLevelRow, AdditionalStatSetRows: a.AdditionalStatSetRows,
            Minion: a.Minion, Stats: Poe2StartingSkills.WeaponStats(a.MinimumDamage, a.MaximumDamage, a.AttackMs, a.Reach), SkillStats: a.SkillStats));

    /// <summary>The same for a minion or a totem, whose action the client times by the record itself (0x141d85b23): an attack by
    /// main_hand_total_base_attack_duration_ms, a spell by virtual_base_spell_cast_time_ms. Without them it logs "missing attack
    /// duration" at each use (seen live 2026-12-25: Shockwave Totem's quake, the Skeletal Frost Mage's bolt).</summary>
    public static GrantedSkillPoe2 MinionSkill(Attack a) => Skill(a) with
    {
        SkillStats = [.. a.SkillStats ?? [], (Poe2StartingSkills.MainHandTotalBaseAttackDurationMs, a.AttackMs), (InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat, a.AttackMs)],
    };
}
