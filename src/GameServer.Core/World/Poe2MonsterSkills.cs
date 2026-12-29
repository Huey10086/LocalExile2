using System.Text.Json;
using System.Text.Json.Serialization;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The regular monsters' skill sets and AI hints (PORTING-POE2.md, wave 96): data/poe2/monster-skills.json
/// (scripts/re/poe2/monster_skills.py), one entry per non-boss variety of monster-varieties.json with every GrantedEffects
/// entry (its role: a move the monster starts, a part a move triggers, an on-death effect), its projectile, spell damage
/// and summon, and the .ot's <c>Pathfinding { immobile = true }</c>. <see cref="Build"/> turns an entry into a
/// <see cref="MonsterKit"/>: the Actor's skill records (every skill, ids 0x102 + k, as the bosses') and the moves the
/// session's monster AI picks from (InstanceSessionPoe2.MonsterSkills.cs). Only with <c>Game_POE2_MONSTER_SKILLS=1</c>.
/// </summary>
public sealed class Poe2MonsterSkills
{
    public const string DefaultPath = "data/poe2/monster-skills.json";

    /// <summary>Whether a monster tagged both "melee" and "ranged" (or "caster") whose every shot has a cooldown walks up and swings
    /// while they cool down (the Vaal Axeman) instead of standing off until the next one; Game_POE2_MELEE_CLOSES_IN=0 turns it off.
    /// Inferred: the monsters' AI files are not in the client. The source is one page, web:poe2spectrewiki.com/vaal-axeman-details, of the Vaal Axeman: "Axe throw is very low damage,
    /// they prefer melee."</summary>
    public static bool MeleeClosesIn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MELEE_CLOSES_IN") != "0";

    /// <summary>Whether a "caster" that is no "melee" monster, with a projectile spell free of cooldown, casts it from afar and
    /// swings only within <see cref="CasterSwingCells"/>; Game_POE2_CASTER_BOLTS=0 turns it off (then its swing reaches as far as its
    /// MaximumAttackDistance: the Risen Rattlers' 55 cells, and they never cast). Inferred: the monsters' AI files are not in the client, so that it
    /// prefers the spell is not proved. One with a bow, with a projectile attack or with another blow from its reach is left as it was.</summary>
    public static bool CasterBolts { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CASTER_BOLTS") != "0";

    /// <summary>How far such a caster's swing reaches (MaximumAttackDistance cells). Ours: the MaximumAttackDistance of the Risen Rattler without a
    /// weapon (GraveSkeletonUnarmed), who swings with the same clip (contact at 553 ms), and the commonest one of the monsters that only strike.</summary>
    public const int CasterSwingCells = 7;

    /// <summary>Whether regular monsters get their skill sets (env <c>Game_POE2_MONSTER_SKILLS=1</c>; off by default:
    /// their records and AI stay wave 23 / 45's melee and one projectile).</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_SKILLS") == "1";

    /// <summary>A skill's projectile: its Projectiles Id, speed and radius, and for a mortar its MonsterMortar row (the
    /// skill's skill_behaviour_variation, else its SkillID: the Flesh Larva's 1000); <paramref name="UseTarget"/> the
    /// Projectiles row's UseTargetLocation and <paramref name="Single"/> the MonsterMortar row's byte +0x38 (null / false in
    /// a file written before them).</summary>
    public sealed record ShotData(string Id, int Speed, int Radius, int? Mortar = null, bool? UseTarget = null, bool Single = false, bool? Hand = null);

    /// <summary>A spell's damage: the stat set's BaseEffectiveness, DamageIncrementalEffectiveness, and its float damage
    /// factors summed over the types (Poe2BossesLate's monster spell formula). Growth is its IncrementalEffectiveness where that
    /// is not the usual one (<see cref="Poe2BossesLate.UsualGrowth"/>), here and in the two records below.</summary>
    public sealed record SpellData(double Be, double Inc, double Min, double Max, double? Growth = null);

    /// <summary>A skill's damage over time: the stat set's BaseEffectiveness and DamageIncrementalEffectiveness with its
    /// float <c>base_&lt;type&gt;_damage_to_deal_per_minute</c> factors by damage type (the Undertaker's Soulrend: cold 1).</summary>
    public sealed record DotData(double Be, double Inc, IReadOnlyDictionary<string, double> PerMinute, double? Growth = null);

    public sealed record SoulrendData(double Be, double Inc, double PerMinute, int Speed, int Radius, double? Growth = null);
    public sealed record SummonData(string Variety, int Count);

    public sealed record MobileStateData(string State, int Value);

    /// <summary>
    /// An effect the cast releases at its contact and that lands later (PORTING-POE2.md, "Hit timing from animation
    /// data", released effects): the server places the MiscAnimated <paramref name="Misc"/> (.ao <paramref name="Ao"/>) at
    /// the target, its default clip detonates at <paramref name="ContactMs"/> (its `contact`) and ends at
    /// <paramref name="LengthMs"/>; <paramref name="ArtRadius"/> is MiscAnimated column 4, the radius in world units the
    /// art is drawn for. The Vile Hag's UrchinCollectorDelayedBlast: HagDelayedBlast, contact 1470 of 2670 ms, 300.
    /// </summary>
    public sealed record ReleasedData(string Misc, string Ao, int ContactMs, int LengthMs, int ArtRadius);

    /// <summary>A further stat set of a minion's skill: its damage multiplier (1/10000 more) and its own stats.</summary>
    public sealed record FurtherSet(string Id, int Multiplier, Dictionary<string, int> Stats);

    /// <summary>A GrantedEffects entry of the variety (as bosses.json's skills) with its role ("move", "part", "death"),
    /// the parts a move triggers, and its projectile, spell damage and summon; SkillId / ArtVariation / HitEffect as
    /// <see cref="Poe2Bosses.Skill"/>'s; and the rows of the objects the server creates for it (a geometry_trigger's
    /// GeometryTrigger, a spawn_object's SpawnObject, a trigger_beam's TriggerBeam: scripts/re/poe2/spawned_objects.py).</summary>
    public sealed record Skill(int Effect, string Id, string Active, int CastMs, int[][] Levels, string? Animation = null,
        int CooldownMs = 0, int Multiplier = 0, IReadOnlyDictionary<string, int>? Stats = null, string[]? Flags = null,
        bool Minion = false, string Role = "move", string[]? Parts = null, ShotData? Projectile = null, SpellData? Spell = null,
        SummonData? Summon = null, ReleasedData? Released = null, int SkillId = 0, int ArtVariation = 0, int HitEffect = 0,
        GeometryTriggerData? Trigger = null, SpawnObjectData? Spawn = null, TriggerBeamData? Beam = null, string[]? Types = null,
        GeometryAttackData? Geometry = null, IReadOnlyDictionary<string, int[][]>? ByLevel = null, IReadOnlyList<FurtherSet>? Further = null,
        int CooldownGroup = 0, IReadOnlyDictionary<string, int>? HitTypes = null, SoulrendData? ColdSoulrend = null)
    {
        /// <summary>A stat that goes by the user's level (<see cref="ByLevel"/>, [ActorLevel, value]): the last row up to it.</summary>
        public int StatAt(string name, int level) => ByLevel?.GetValueOrDefault(name) is { Length: > 0 } rows
            ? rows.Where(r => r[0] <= level).DefaultIfEmpty(rows[0]).MaxBy(r => r[0])![1] : Stat(name);

        public Poe2HitTypes.Hit? HitProfile()
        {
            if (HitTypes is null) return null;
            var types = new Dictionary<Poe2DamageType, int>();
            foreach (var (key, value) in HitTypes)
                if (Poe2HitTypes.TypeOf(key) is { } type && value is > 0 and <= 100) types[type] = value;
            if (types.Values.Sum() != 100) return null;
            var stats = Stats?.ToDictionary() ?? [];
            foreach (var flag in Flags ?? []) stats.TryAdd(flag, 1);
            return new(Id, types, stats);
        }

        /// <summary>Its GeometryAttack shape as the server tests it (scripts/re/poe2/geometry_attacks.py), else null.</summary>
        public GeometrySkill? GeometryShape => GeometrySkill.Of(Id, Geometry, Stats, Flags);

        /// <summary>The stats only this skill's record carries (<see cref="Poe2SkillRecordStats.For"/>; a mortar's shell
        /// row from <see cref="ShotData.Mortar"/> in a file written before SkillId).</summary>
        public IReadOnlyList<(uint Key, int Value)> RecordStats() =>
            Poe2SkillRecordStats.For(Active, Stats, Flags, SkillId, ArtVariation, HitEffect, Projectile?.Mortar, Types, Geometry);

        /// <summary>Its stat set's <c>base_deal_no_damage</c>: neither its hit nor its projectile's deals damage.</summary>
        public bool DealsNoDamage => Flags is { } f && f.Contains("base_deal_no_damage", StringComparer.Ordinal);

        /// <summary>How the client fires this skill's projectile (<see cref="Poe2MonsterVolley"/>), or null without one.</summary>
        public Poe2MonsterVolley? Volley() => Projectile is { } p ? Volley(p) : null;

        /// <summary>The same for a given projectile row (the skill's own, or a bow's <see cref="Arrow"/>).</summary>
        public Poe2MonsterVolley? Volley(ShotData p) =>
            Poe2MonsterVolley.Of(Stats, Flags, Types, p.Speed, p.Radius, p.UseTarget, p.Mortar is not null && p.Single);

        /// <summary>
        /// What a default attack (ActiveSkills "melee") fires when the monster's main hand is a bow, as monster_skills.py
        /// writes it for a skill with <c>skill_can_fire_arrows</c>: the Projectiles row the client's projectile class of
        /// ActionTypes Melee takes (vtable <c>0x1431fc388</c>, +0x888 = <c>0x141972710</c>: with hand type 0xe the
        /// skill's SkillArtVariations row "default_ranged" by <c>arrow_projectile_variation</c>, none set being
        /// Metadata/Projectiles/DefaultArrow, 3260 units/s, radius 1). Null in a file written before it.
        /// </summary>
        public ShotData? Arrow { get; init; }

        /// <summary>Its damage over time (<see cref="DotData"/>), or null (also in a file written before it).</summary>
        public DotData? Dot { get; init; }

        /// <summary>Of a skill the player commands (monster_skills.py): how many uses it stores, its critical hit chance (1/100 %), the
        /// stats that rise in a straight line with the level, and its further stat sets.</summary>
        public int StoredUses { get; init; } = 1;
        public int Critical { get; init; }
        public IReadOnlyDictionary<string, int[][]>? Lines { get; init; }
        public IReadOnlyList<SkillPart>? More { get; init; }

        /// <summary>Whether this is the default attack that a bow turns into a shot (<see cref="Arrow"/>).</summary>
        public bool FiresArrows => Active == "melee" && Arrow is not null && Flags is { } f && f.Contains("skill_can_fire_arrows", StringComparer.Ordinal);

        /// <summary>
        /// The record stats of that attack in the hands of a monster with a bow. The client takes a skill's stats from its
        /// record alone (<see cref="Poe2SkillRecordStats"/>), and the volley is empty without a count (0x141b19c93), so the
        /// record carries what a projectile skill's does: the stat set's constants and flags (the release reads
        /// <c>projectile_uses_contact_position</c> and <c>use_scaled_contact_offset</c> there), and the count's virtuals
        /// as the client's calculators make them for a bow: <c>skill_projectiles_are_arrows</c> = 1 (0x14230aaf0: the
        /// owner's main_hand_weapon_type is 6, the Bow row of WieldableClasses, and the skill has
        /// <c>skill_can_fire_arrows</c>), hence <c>skill_fires_projectiles</c> = 1 (0x14238fd10) and
        /// <c>virtual_base_number_of_projectiles</c> = max(1, base_number_of_projectiles) (0x142339540), and
        /// <c>unscaled_number_of_additional_projectiles</c> when not 0 (0x142338b80). <see cref="RecordStats"/> while
        /// <see cref="Poe2SkillRecordStats.Enabled"/> is off.
        /// </summary>
        /// <param name="arrows">A bow's; a crossbow's (WieldableClasses row 18) skill has no
        /// <c>skill_projectiles_are_arrows</c> (1.0: 0x14275d220, the owner's key 3 must be 6), and fires as the skill's own
        /// <c>base_is_projectile</c> says. Which Projectiles row a crossbow's takes was not read: <see cref="Arrow"/>'s.</param>
        public IReadOnlyList<(uint Key, int Value)> ArrowRecordStats(bool arrows = true)
        {
            if (!Poe2SkillRecordStats.Enabled) return RecordStats();
            var keys = Poe2SkillStatKeys.ByName;
            var byKey = new SortedDictionary<uint, int>();
            void Add(string name, int value)
            {
                if (keys.TryGetValue(name, out uint key)) byKey.TryAdd(key, value);
            }
            foreach (var (key, value) in RecordStats()) byKey.TryAdd(key, value);
            foreach (var (name, value) in Stats ?? new Dictionary<string, int>()) Add(name, value);
            foreach (string flag in Flags ?? []) Add(flag, 1);
            if (arrows) Add("skill_projectiles_are_arrows", 1);
            Add("skill_fires_projectiles", 1);
            Add("virtual_base_number_of_projectiles", Math.Max(1, Stat("base_number_of_projectiles")));
            if (Poe2SkillRecordStats.AdditionalCount
                && Poe2ProjectileCount.UnscaledAdditionalProjectiles(Poe2ProjectileCount.Stats(Stats, Flags, Types)) is not 0 and var more)
                Add("unscaled_number_of_additional_projectiles", more);
            // One list, each key once, in key order (the record's stats are binary-searched, 0x1426bf120).
            return [.. byKey.Select(kv => (kv.Key, kv.Value))];
        }

        public int Stat(string name, int fallback = 0) => Stats is { } s && s.TryGetValue(name, out int v) ? v : fallback;

        public int[]? RowAt(int level) =>
            Levels.Length == 0 ? null : Levels.Where(r => r[0] <= level).DefaultIfEmpty(Levels[0]).MaxBy(r => r[0]);

        /// <summary>The same as a boss skill (the ground helpers take one).</summary>
        public Poe2Bosses.Skill AsBossSkill() => new(Effect, Id, Active, CastMs, Levels, Animation, CooldownMs, Multiplier, Stats, Flags, Minion,
            SkillId: SkillId, ArtVariation: ArtVariation, HitEffect: HitEffect, Geometry: Geometry, CooldownGroup: CooldownGroup);
    }

    /// <summary>A further stat set of a commanded skill: its stats, flags, lines by level and spell damage.</summary>
    public sealed record SkillPart(string Id, IReadOnlyDictionary<string, int>? Stats = null, string[]? Flags = null,
        IReadOnlyDictionary<string, int[][]>? Lines = null, SpellData? Spell = null);

    /// <summary>What a stat's line ([level, value] pairs) says at a level: between two of them a straight line, rounded.</summary>
    public static int OnLine(int[][] line, int level)
    {
        if (level <= line[0][0]) return line[0][1];
        for (int k = 1; k < line.Length; k++)
            if (level <= line[k][0])
                return (int)Math.Round(line[k - 1][1] + (line[k][1] - line[k - 1][1]) * (double)(level - line[k - 1][0]) / (line[k][0] - line[k - 1][0]),
                    MidpointRounding.AwayFromZero);
        return line[^1][1];
    }

    public sealed record Entry(string Id, string? Name, IReadOnlyList<Skill> Skills, bool Immobile = false,
        MobileStateData? MobileState = null, string[]? Tags = null)
    {
        public bool Has(string tag) => Tags is { } t && t.Contains(tag, StringComparer.Ordinal);
    }

    sealed record File_(List<Entry> Monsters);

    readonly Dictionary<string, Entry> _byId;

    public Poe2MonsterSkills(IEnumerable<Entry> entries) =>
        _byId = entries.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);

    public static readonly Poe2MonsterSkills Empty = new([]);

    public int Count => _byId.Count;

    public IEnumerable<Entry> All => _byId.Values;

    /// <summary>The skill a kind walks in with as it is created (walk_emerge), or null.</summary>
    public uint? WalksInWith(string varietyId) => Find(varietyId) is { } e && e.Skills.FirstOrDefault(s => s.Active == "walk_emerge") is { } s
        ? ActorSkillsPoe2.FirstSkillId + (uint)IndexOf(e, s) : null;

    public Entry? Find(string? varietyId) => varietyId is not null && _byId.TryGetValue(varietyId, out var e) ? e : null;

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowReadingFromString };

    public static Poe2MonsterSkills Load(string path = DefaultPath) => File.Exists(path) ? Parse(File.ReadAllText(path)) : Empty;

    public static Poe2MonsterSkills Parse(string json) => new(JsonSerializer.Deserialize<File_>(json, JsonOptions)?.Monsters ?? []);

    // ---- The rules that are ours (the monsters' AI files, .ais, are not in the client's bundles) ---------------------------

    /// <summary>An area spell's or a curse's reach (cells) before spell_maximum_action_distance_+% (the bosses' 30).</summary>
    public const double AreaSpellCells = 30;

    /// <summary>Whether a monster begins its shots and spells where the client's action class does (env <c>Game_POE2_CLASS_RANGE</c>, on unless "0": from
    /// the ranges below, which are ours, half of it or less).</summary>
    public static bool ClassRange { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CLASS_RANGE") != "0";

    // The farthest (vtable +0x278, build 27643583; PORTING-POE2.md, "From where a shot and a spell begin"), null for a class that is not read or
    // whose begin was not recorded (a spell without a distance of its own: 120 cells by its class).
    static int? ClassCells(Skill s, MonsterMove move, Poe2Monsters.Variety v)
    {
        int percent = Math.Max(0, 100 + s.Stat("spell_maximum_action_distance_+%"));
        if (move.FromReach) return null;
        return s.Active switch
        {
            "monster_projectile_spell" => percent,
            "monster_projectile_weapon" => s.Projectile?.Hand switch { null => null, true => v.MaximumAttackDistance, false => percent },
            "melee" when move.Kind == MonsterMoveKind.Projectile => v.MaximumAttackDistance,
            "trigger_beam" => s.Beam is { Cells: > 0 } beam ? beam.Cells * percent / 100 : null,
            "delayed_blast" => 60 * percent / 100,
            // (Recorded for this one alone: the Fungalmancer's FungalCascade, three from 60 to 62 cells. A shape round its user or ahead of it would miss from there.)
            "geometry_trigger" when percent != 100 && move.Kind is MonsterMoveKind.Area or MonsterMoveKind.Projectile or MonsterMoveKind.Action => Poe2Spells.ActionRange * percent / 100,
            _ => null,
        };
    }

    /// <summary>A mortar's reach (cells).</summary>
    public const double MortarCells = 40;

    /// <summary>A mortar shell's flight speed (cells per second) when its projectile is not known.</summary>
    public const double MortarCellsPerSecond = 40;

    /// <summary>The distances a dash or leap is used at (cells).</summary>
    public const double DashMinCells = 10, DashMaxCells = 40;

    /// <summary>A teleporter (the Cultist Witch) blinks away when the player comes this near (cells), and lands this far
    /// from the player plus its teleport_additional_distance_between_self_and_target (in cells).</summary>
    public const double TeleportWhenCells = 15, TeleportToCells = 20;

    /// <summary>A summoner casts within this distance of its target (cells).</summary>
    public const double SummonCells = 40;

    /// <summary>The radius of an area without active_skill_base_area_of_effect_radius (area units: 11 cells by
    /// <see cref="InstanceSessionPoe2.AreaCells"/>, about two melee reaches).</summary>
    public const int DefaultAreaUnits = 12;

    /// <summary>A curse or a howl without a cooldown of its own is used at most this often (seconds).</summary>
    public const double ActionCooldownSeconds = 8;

    /// <summary>How long after a monster's death its on-death skill goes off (seconds: the death clip's start).</summary>
    public const double DeathDelaySeconds = 0.4;

    /// <summary>A ranged monster that is not barely moving steps back when the player is nearer than this share of its
    /// range (but at least its melee reach + 4 cells), at most every <see cref="KiteEverySeconds"/>, by
    /// <see cref="KiteCells"/>.</summary>
    public const double KiteShare = 0.35, KiteEverySeconds = 3, KiteCells = 10;

    /// <summary>A summoner's children kept back per cast: at most this many casts' worth are placed dormant.</summary>
    public const int SummonCastsKept = 2;

    // ---- The kit -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A variety's kit at a monster's level: its Actor skill records (every GrantedEffects entry with level rows, id
    /// 0x102 + its place, the melee's and the projectile's carrying their numbers as before), the ids its basic melee
    /// and basic projectile now have, its moves and on-death effects, and its AI hints. Null without an entry.
    /// </summary>
    /// <param name="minion">A player's minion: its records also carry the action times (<see cref="Poe2Monsters.MinionSkill"/>).</param>
    public static MonsterKit? Build(Entry? e, Poe2Monster m, bool minion = false, string? ends = null)
    {
        if (e is null || m.Variety is not { } v) return null;
        int level = m.Level;
        var records = new List<GrantedSkillPoe2>();
        uint? meleeId = null, rangedId = null;
        // A bow or a crossbow in its main hand (Poe2MonsterWeapons): its default attack is a shot.
        var held = m.Object.Held;
        IReadOnlyList<(uint Key, int Value)> Times(Skill s)
        {
            int ms = (s.Types ?? []).Contains("Attack") && (m.Attack ?? m.Ranged) is { } own ? own.AttackMs : s.CastMs;
            return !minion || ms <= 0 ? [] : [(Poe2StartingSkills.MainHandTotalBaseAttackDurationMs, ms), (InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat, ms)];
        }
        for (int k = 0; k < e.Skills.Count; k++)
        {
            var s = e.Skills[k];
            if (s.RowAt(level) is not { } row) continue;
            uint id = ActorSkillsPoe2.FirstSkillId + (uint)k;
            Poe2Monsters.Attack? numbers = null;
            if (s.Effect == v.AttackEffect && meleeId is null) { meleeId = id; numbers = m.Attack; }
            else if (v.Ranged is { } r && s.Effect == r.Effect && rangedId is null) { rangedId = id; numbers = m.Ranged; }
            records.Add(Poe2FurtherSetStats.ForMonster(new GrantedSkillPoe2(id, (uint)row[1], (uint)Math.Max(0, row[2]),
                AdditionalStatSetRows: row.Length > 3 ? [.. row.Skip(3).Select(x => (uint)Math.Max(0, x))] : null,
                Minion: s.Minion,
                Stats: WithRange(s, numbers is { } a ? Poe2StartingSkills.WeaponStats(a.MinimumDamage, a.MaximumDamage, a.AttackMs, a.Reach) : null, v),
                SkillStats: (IReadOnlyList<(uint, int)>)[.. (held is { Shoots: true } && s.FiresArrows ? s.ArrowRecordStats(held.Bow) : s.RecordStats()).Concat(Times(s)).Concat(minion ? [] : Poe2MonsterSpeeds.Default.Record(v.Id, s.Id)).DistinctBy(x => x.Key).OrderBy(x => x.Key)] is { Count: > 0 } own ? own : null)));
        }
        var hit = m.Attack ?? m.Ranged;
        // The rarity's share of the attack, which the spells take too.
        double rarity = 1;
        if (hit is not null && Poe2Monsters.AttackOf(v, m.LevelStats, minion) is { MaximumDamage: > 0 } plain)
            rarity = (double)hit.MaximumDamage / plain.MaximumDamage;
        // A player's minion's hits take none of the monsters' DamageScalePercent.
        double? scaled = minion ? 1 : null;
        int attackMs = hit?.AttackMs ?? (v.AttackSpeed > 0 ? v.AttackSpeed : Poe2Monsters.DefaultAttackMs);
        // A variety can grant the same effect twice (Flamehorn Gladiator). Keep both Actor slots and
        // their level rows. Only the part-name lookup needs a single definition for each Id.
        var byId = new Dictionary<string, Skill>(StringComparer.Ordinal);
        foreach (var skill in e.Skills) byId.TryAdd(skill.Id, skill);
        bool ranged = e.Has("ranged") || e.Has("caster");
        double shotRange = 0;
        bool basicShot = false, basicShape = false;
        var moves = new List<MonsterMove>();
        // A volatile's explosion: no Animation key, so the generator calls it a part, but nothing triggers it, and it has a distance from
        // which its monster starts it.
        const string StartsAt = "spell_maximum_action_distance_+%";
        // `ends`: a clone of a Lightning Mirage has two, and only the named one is its.
        var explosion = ends is not null ? e.Skills.FirstOrDefault(s => s.Id == ends) : !minion && e.Skills.All(s => s.Role != "move") ? e.Skills.FirstOrDefault(s => s.Role == "part" && s.Spell is not null && s.Stats?.ContainsKey(StartsAt) == true) : null;
        // Ours: a clone goes as near for either skill. The second's distance is +92% where the first's is -92%, and from there its circle
        // round itself would reach nobody.
        int startsAt = explosion is null ? 0 : ends is null ? explosion.Stat(StartsAt) : e.Skills.Min(s => s.Stat(StartsAt));
        for (int k = 0; k < e.Skills.Count; k++)
        {
            var s = e.Skills[k];
            // The wheel's only damaging action has no animation key. The seven
            // rotate/translate segments must not become independent attacks.
            bool wheel = s.Role == "part" && s.Id == "GAShipWheelSlice" &&
                s.Active == "geometry_attack" && s.Effect == v.AttackEffect && e.Skills.All(x => x.Role == "part");
            if (s.Role != "move" && s != explosion && !wheel || ends is not null && s != explosion || s.RowAt(level) is null || s != explosion && LeapLanding(e, s)) continue;
            var parts = (s.Parts ?? []).Select(p => byId.GetValueOrDefault(p)).OfType<Skill>().ToList();
            if (OnlyWhenTold(v.Id, s.Id)) continue;
            if (MoveOf(s, parts, ActorSkillsPoe2.FirstSkillId + (uint)k, v, m, hit, rarity, attackMs, scaled) is not { } move) continue;
            move = move with { Row = s.Effect };
            // An empty action fires nothing on the client: the part with the projectile is an action of its own (0x1f9).
            if (move.Kind == MonsterMoveKind.Projectile && s.Projectile is null && s.Active.StartsWith("empty_action", StringComparison.Ordinal)
                && parts.FirstOrDefault(p => p.Projectile is not null) is { } fires)
                move = move with
                {
                    TriggeredSkillId = ActorSkillsPoe2.FirstSkillId + (uint)IndexOf(e, fires),
                    TriggeredScales = fires.Flags?.Contains("use_scaled_contact_offset") == true,
                };
            // Its range is the client's (Poe2Spells.ActionRange, 0x141d812f0; between the two bodies, Poe2ClientReach), its clip a spell's
            // without a key.
            if (s == explosion) move = move with { EndsIt = true, Animation = s.Animation ?? InstanceSessionPoe2.DefaultSpellKey, 
                MaxCells = Poe2ClientReach.Reach(Poe2Spells.ActionRange * (100 + startsAt) / 100, v.Body, Poe2ClientReach.Player) };
            if (ClassRange && !minion && s != explosion && ClassCells(s, move, v) is > 0 and var cells)
                move = move with { StartCells = cells, MaxCells = Poe2ClientReach.Reach(cells, v.Body, Poe2ClientReach.Player) };
            if (s.Effect == v.AttackEffect && move.Kind == MonsterMoveKind.Melee) move = move with { Basic = true, Generic = true };
            // The variety's own attack is a shot (a bow's default attack, the Undertaker's Soulrend): the kit fires it, and
            // the generic swing, which would play that skill as a melee hit, is not for this monster.
            if (s.Effect == v.AttackEffect && move.Kind == MonsterMoveKind.Projectile) basicShot = true;
            // Its own attack is a shape struck from its reach (the Burdened Wretch's slam): the kit does it, and the generic
            // swing, a circle round the monster, is not for it.
            if (OwnShape && s.Effect == v.AttackEffect && move is { Kind: MonsterMoveKind.Area, FromReach: true, Geometry: not null }) basicShape = true;
            // A leap sets its slam off as it lands (LeapLanding).
            if (move.Kind == MonsterMoveKind.Dash && move.Geometry is null && s.Id.EndsWith("SlamLeap", StringComparison.Ordinal)
                && e.Skills.FirstOrDefault(x => LeapLanding(e, x) && x.RowAt(level) is not null) is { } lands)
                move = move with { Landing = MoveOf(lands, [], ActorSkillsPoe2.FirstSkillId + (uint)IndexOf(e, lands), v, m, hit, rarity, attackMs) };
            moves.Add(move);
            if (move.Kind is MonsterMoveKind.Projectile or MonsterMoveKind.Mortar) shotRange = Math.Max(shotRange, move.MaxCells);
        }
        var deaths = new List<MonsterDeathEffect>();
        foreach (var s in e.Skills.Where(s => s.Role == "death"))
        {
            var damage = s.Spell is { } sp ? SpellHit(sp, s.Multiplier, level, rarity, scaled) : (0, 0);
            var shape = Poe2GeometryAttack.HitsEnabled ? s.GeometryShape : null;
            double scale = v.ModelSizeMultiplier > 0 ? v.ModelSizeMultiplier / 100.0 : 1;
            double radius = shape is { ReachCells: > 0 } g ? g.ReachCells * (g.Data.SizeScales ? scale : 1) : RadiusOf(s, null);
            deaths.Add(new MonsterDeathEffect(s.Id, ActorSkillsPoe2.FirstSkillId + (uint)IndexOf(e, s), radius, damage,
                s.Active == InstanceSessionPoe2.GroundEffectSkillKind || s.Active == "monster_cast_ground_effect" ? s : null)
            {
                Geometry = shape, ActorScale = scale, Hit = s.HitProfile(),
            });
        }
        // Ours: a monster whose everyday attack is a shot keeps its distance as the ranged-tagged ones do. Inferred (MeleeClosesIn): one
        // that is "melee" too, and has nothing but its melee attack while its shots cool down, closes in and swings in between. (Not one that stands still until a
        // state frees it, the Flesh Larva: whether it chases then is not in the data.)
        bool closesIn = MeleeClosesIn && !e.Immobile && e.Has("melee") && !basicShot && moves.Any(m => m.Generic) && moves.All(m => m.FromReach || m.CooldownSeconds > 0 || m.Kind is not (MonsterMoveKind.Projectile or MonsterMoveKind.Mortar or MonsterMoveKind.Area));
        bool castsBolts = CasterBolts && !minion && e.Has("caster") && !e.Has("melee") && !basicShot && !basicShape && held is not { Shoots: true }
            && moves.Any(m => m is { Basic: true, Kind: MonsterMoveKind.Projectile, Spell: true })
            && !moves.Any(m => m.FromReach && !m.Generic || m is { Kind: MonsterMoveKind.Projectile, Spell: false });
        var ids = new Dictionary<string, uint>(StringComparer.Ordinal);
        for (int k = 0; k < e.Skills.Count; k++) if (e.Skills[k].RowAt(level) is not null) ids.TryAdd(e.Skills[k].Id, ActorSkillsPoe2.FirstSkillId + (uint)k);
        return new MonsterKit(e.Id, e.Immobile, e.MobileState, (ranged || basicShot) && shotRange > 0 && !closesIn, e.Has("monster_barely_moves"),
            shotRange, moves, deaths, records, meleeId, rangedId)
        {
            ClosesIn = closesIn, CastsBolts = castsBolts, SkillIds = ids, FromAfar = !e.Has("melee") && (e.Has("ranged") || e.Has("caster")),
            SwingMultiplier = SwingMultipliers && meleeId is uint swing && e.Skills[(int)(swing - ActorSkillsPoe2.FirstSkillId)] is { Spell: null, DealsNoDamage: false } everyday
                ? Math.Max(0, 1 + everyday.Multiplier / 10_000.0) : 1,
            BasicShot = basicShot, BasicShape = basicShape, Tends = TendsOf(e, level), Command = CommandOf(e, m), Bomb = BombOf(e, v), Breaker = BreakerOf(e, m),
            Commands = [.. e.Skills.Where(IsCommandable).Select(s => CommandOf(e, m, s))],
            Unasked = [.. e.Skills.Where(s => s.Active is "djinn_fire_slice" or "djinn_triggered_wave").Select(s => CommandOf(e, m, s))],
            DeathCloud = DeathCloudOf(e, m),
            Own = e.Skills.FirstOrDefault(s => s.Effect == v.AttackEffect) is { } basic ? new(basic, level) : null,
            Rows = minion ? e.Skills : null, CompanionMoves = minion ? Poe2CompanionMoves.Of(e, m) : [],
            // A granted slot can be a triggered buff, a projectile or a spinning blade.
            // None is a second, unconditional generic melee swing.
            SuppressBasicSwing = moves.Any(a => a.ColdDot is not null || a.Effect == "GAShipWheelSlice") ||
                e.Skills.Count > 0 && e.Skills.All(x => x.Active == "add_buff_to_target_triggered" && x.Role == "part"),
        };
    }

    // What the Executioner's soldiers do only on the walls round his arena (InstanceSessionPoe2.BalconyHelpers.cs): recorded on the official server, 28 Dec, 1.0.1, none
    // of the 45 with axes cheered or leaped again once it was down.
    private static bool OnlyWhenTold(string varietyId, string skill) => varietyId.EndsWith("ExecutionerMinion", StringComparison.Ordinal)
        && skill is "EASInfectedMercArenaTaunt" or "ExecutionerMinionLeapSlam" or "DTTExecutionerMinionsJumpToArena" or "GTInfectedMercIncendiaryBolt" or "GTInfectedMercIncendiaryBoltPostFight";

    /// <summary>Whether a monster's everyday attack takes its own skill's BaseMultiplier, as the kit's other moves do.</summary>
    public static bool SwingMultipliers { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_SWING_MULTIPLIER") != "0";

    /// <summary>Whether a monster whose everyday attack is a shape strikes in that shape only, never with the plain swing
    /// too (env <c>Game_POE2_MONSTER_OWN_SHAPE</c>, on unless "0").</summary>
    public static bool OwnShape { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_OWN_SHAPE") != "0";

    /// <summary>Whether an attack's own <c>melee_range_+</c> adds to the distance a monster uses it from, as in the client's
    /// main_hand_maximum_attack_distance (0x142779510, summed at 0x142779ba3; env <c>Game_POE2_MONSTER_DISTANCE_BONUS=1</c>). Off, our
    /// records do not tell the client that stat then, so it first walks the monster up to the plain distance while the hit's clock runs.</summary>
    public static bool SkillRange => Poe2SkillRecordStats.SendsDistanceBonus;

    // The hand's maximum attack distance with the skill's own melee_range_+ in it, as the client's action reads it from the record (0x142779510
    // makes the sum, on the server only); without the skill's own the client takes the monster's.
    static IReadOnlyList<(uint Key, int Value)>? WithRange(Skill s, IReadOnlyList<(uint Key, int Value)>? hand, Poe2Monsters.Variety v)
    {
        if (!Poe2SkillRecordStats.SendsDistanceBonus || s.Stat("melee_range_+") is var more && more == 0) return hand;
        (uint Key, int Value) sum = (Poe2StartingSkills.MainHandMaximumAttackDistance, v.MaximumAttackDistance + more);
        return [.. (hand ?? []).Where(x => x.Key != sum.Key).Append(sum).OrderBy(x => x.Key)];
    }

    // A player's minion's hits take none of the monsters' DamageScalePercent.
    static MinionCommand? CommandOf(Entry e, Poe2Monster m)
    {
        return e.Skills.FirstOrDefault(IsCommandable) is { } s ? CommandOf(e, m, s) : null;
    }

    static bool IsCommandable(Skill s) => s.Flags is { } f && f.Contains("is_commandable_skill", StringComparer.Ordinal);

    static MinionCommand CommandOf(Entry e, Poe2Monster m, Skill s)
    {
        var damage = s.Spell is { } spell ? SpellHit(spell, s.Multiplier, m.Level, scale: 1)
            : (m.Attack ?? m.Ranged) is { } attack ? Scaled(attack, 1 + s.Multiplier / 10_000.0) : (0, 0);
        return new(ActorSkillsPoe2.FirstSkillId + (uint)IndexOf(e, s), s, damage) { Level = m.Level, Parts = [.. (s.Parts ?? []).Select(p => e.Skills.FirstOrDefault(x => x.Id == p)).OfType<Skill>()] };
    }

    static MinionCommand? DeathCloudOf(Entry e, Poe2Monster m) =>
        e.Skills.FirstOrDefault(s => s.Flags?.Contains("triggered_poison_cloud_on_minion_death", StringComparer.Ordinal) == true) is { } s
            ? new(ActorSkillsPoe2.FirstSkillId + (uint)IndexOf(e, s), s, s.Spell is { } blast ? SpellHit(blast, 0, m.Level, scale: 1) : (0, 0)) : null;

    // Its own attack is a grenade (the Skeletal Arsonist's).
    static MinionBomb? BombOf(Entry e, Poe2Monsters.Variety v) =>
        e.Skills.FirstOrDefault(s => s.Effect == v.AttackEffect && s.Types is { } t && t.Contains("DetonatesAfterTime", StringComparer.Ordinal)) is { } s
            ? new(s.Stat("base_skill_detonation_time") / 1000.0, s.Stat("active_skill_base_area_of_effect_radius")) : null;

    static MinionBreaker? BreakerOf(Entry e, Poe2Monster m)
    {
        if (e.Skills.FirstOrDefault(s => s.Active == "boneshatter_minion") is not { Further: [var wave, ..] } s || m.Attack is not { } attack) return null;
        return new(ActorSkillsPoe2.FirstSkillId + (uint)IndexOf(e, s), s, Scaled(attack, 1 + s.Multiplier / 10_000.0),
            Scaled(attack, 1 + wave.Multiplier / 10_000.0), wave.Stats.GetValueOrDefault("active_skill_base_area_of_effect_radius"));
    }

    static MinionTends? TendsOf(Entry e, int level)
    {
        if (e.Skills.FirstOrDefault(s => s.StatAt(HealRate, level) > 0) is not { } heal) return null;
        var revive = e.Skills.FirstOrDefault(s => s.Active == "revive_minion");
        uint IdOf(Skill s) => ActorSkillsPoe2.FirstSkillId + (uint)IndexOf(e, s);
        return new(IdOf(heal), heal.StatAt(HealRate, level), heal.Stat("base_skill_effect_duration") / 1000.0,
            revive is null ? null : IdOf(revive), (revive?.CastMs ?? 0) / 1000.0, (revive?.CooldownMs ?? 0) / 1000.0, revive?.Animation);
    }

    const string HealRate = "skeletal_cleric_grants_base_life_regeneration_rate_per_minute";

    /// <summary>The monster with its kit's records and skill ids, without what the client cannot play
    /// (<see cref="Poe2ActionStart"/>), or null when the table has no entry for it.</summary>
    public Poe2Monster? Equip(Poe2Monster m, bool minion = false, string? ends = null, Poe2AnimationClips? clips = null)
    {
        if (EquipAll(m, minion, ends) is not { } made) return null;
        var (playable, dropped) = Poe2ActionStart.Of(clips ?? Poe2AnimationClips.Shared, made);
        Poe2ActionStart.Note(m.VarietyId, dropped.Select(d => $"{d.Effect} ({d.Why})"));
        var ended = Poe2SelfEnds.Of(clips ?? Poe2AnimationClips.Shared, Find(m.VarietyId), playable);
        if (!minion) return ended;
        if (m.Variety is not { Spectre: not 0 } || playable.Kit is not { } kit) return playable;
        // A minion does not end by its moves, so a spectre leaves out what a wild one ends by or does when it dies.
        var stays = ended.Kit!.Moves.Where(x => !x.EndsIt).Select(x => x.SkillId).ToHashSet();
        playable = playable with { Kit = kit with { EndsUser = kit.Moves.Where(x => !x.Generic
            && (!stays.Contains(x.SkillId) || x.Animation?.StartsWith("Death", StringComparison.Ordinal) == true)).Select(x => x.SkillId).ToHashSet() } };
        // Skills it cannot fight with would take its plain attack away.
        return Poe2SkillKinds.OnlyAsSpectre(m.VarietyId, m.Variety) && !InstanceSessionPoe2.SpectreFights(playable) ? null : playable;
    }

    /// <summary>A player's minion with what it carries of its variety's skills: all of them (<see cref="Poe2SkillKinds.CarriesItsSkills"/>, the
    /// spectres too); those of a gem's own minion that can be bound as well only when a <see cref="SpectreSpell"/> is among them; else the minion as it is, with its attack alone.</summary>
    public Poe2Monster EquipMinion(Poe2Monster m)
    {
        bool carries = Poe2SkillKinds.CarriesItsSkills(m.VarietyId, m.Variety);
        if (!carries && m.Variety is not { Spectre: not 0 }) return m;
        return Equip(m, minion: true) is { } made && (carries || made.Kit!.Moves.Any(SpectreSpell)) ? made : m;
    }

    /// <summary>What a spectre casts beside its everyday attack: a projectile spell with a cooldown that deals damage.</summary>
    public static bool SpectreSpell(MonsterMove x) => x is { Kind: MonsterMoveKind.Projectile, Spell: true, CooldownSeconds: > 0, Damage.Max: > 0,
        EndsIt: false, Channels: false, Shot: { DealsNothing: false, Volley: not null } };

    // The monsters that are there for one action, which names no end in the tables. Lachlann's surge: her own attack is BitterGuyWifeSwim
    // (empty_action_spell), whose clip fly_away_01 (1666 ms) has 15 contacts, 120 ms and 120 units apart, 168 to 1724 units ahead of her, and
    // "disintegrate" near its end; each is the place of a BitterGuyWifeDamage. That she is gone after it is inferred from the clip.
    static readonly Dictionary<string, string> OneAction = new(StringComparer.Ordinal)
    {
        ["Metadata/Monsters/BitterGuy/BitterGuyWifeSurge"] = "BitterGuyWifeSwim",
    };

    Poe2Monster? EquipAll(Poe2Monster m, bool minion, string? ends)
    {
        if (!minion) ends ??= OneAction.GetValueOrDefault(m.VarietyId);
        if (Build(Find(m.VarietyId), m, minion, ends) is not { Records.Count: > 0 } kit) return null;
        return m with
        {
            Object = m.Object with { Skills = kit.Records },
            // A volatile's explosion is all it has (MonsterVarieties names it as its attack, too): no swing.
            // A minion's everyday attack has its own BaseMultiplier (the Azmerian Wolf's 15000: 2.5 times its damage). The monsters'
            // everyday attack does not take it on this server.
            Attack = kit.Moves.Any(x => x.EndsIt) ? null : m.Attack is { } a && kit.MeleeSkillId is uint melee ? (minion ? kit.Own?.Skill.Spell is not null ? CastOf(a, kit.Own.Skill, m.Level) : WithMultiplier(a, m) : kit.CastsBolts ? a with { Reach = Math.Min(a.Reach, CasterSwingCells) } : a) with { SkillId = melee } : m.Attack,
            Ranged = m.Ranged is { } r && kit.RangedSkillId is uint ranged ? r with { SkillId = ranged } : m.Ranged,
            Kit = kit,
        };
    }

    // A minion whose own attack is a spell (a Skeletal Frost Mage's Frost Bolt, a Storm Mage's Arc): the spell's damage and cast time
    // in place of the hit and the attack time of its monster row, as its Command skill has them.
    static Poe2Monsters.Attack CastOf(Poe2Monsters.Attack a, Skill? own, int level)
    {
        if (own is not { Spell: { } spell }) return a;
        var (min, max) = SpellHit(spell, own.Multiplier, level, scale: 1);
        return a with { MinimumDamage = min, MaximumDamage = max, AttackMs = own.CastMs > 0 ? own.CastMs : a.AttackMs };
    }

    Poe2Monsters.Attack WithMultiplier(Poe2Monsters.Attack a, Poe2Monster m)
    {
        if (Find(m.VarietyId)?.Skills.FirstOrDefault(s => s.Effect == m.Variety?.AttackEffect) is not { Multiplier: not 0 and var multiplier }) return a;
        var (min, max) = Scaled(a, 1 + multiplier / 10_000.0);
        return a with { MinimumDamage = min, MaximumDamage = max };
    }

    internal static int IndexOf(Entry e, Skill s)
    {
        for (int k = 0; k < e.Skills.Count; k++) if (ReferenceEquals(e.Skills[k], s)) return k;
        return 0;
    }

    /// <summary>What the client's MonsterDetonateDeadArea reads (1.0 0x141e69670, 0x141e6d2c0; PORTING-POE2.md, "Monsters that explode corpses").</summary>
    public static CorpseBlast CorpseBlastOf(Skill s)
    {
        int area = Math.Max(0, 100 + s.Stat("active_skill_area_of_effect_radius_+%_final"));
        return new(Math.Max(0, s.Stat("upheaval_number_of_spikes")), CorpseBlast.SearchBase * area / 100, CorpseBlast.RadiusBase * area / 100,
            s.Stat("corpse_explosion_monster_life_%"), s.Stat("monster_detonate_dead_explode_time_override_ms"));
    }

    static readonly HashSet<string> Skipped = new(StringComparer.Ordinal)
    {
        // Their effect is not modelled: raising corpses as monsters, spawned objects, stance changes, emerging walks.
        "necromancer_revive_skeleton", "execute_corpse_geal", "spawn_object", "walk_emerge", "do_nothing", "face_last_target",
        "revive_minion", "transform",
    };

    static readonly HashSet<string> Curses = new(StringComparer.Ordinal) { "despair", "temporal_chains", "enfeeble", "vulnerability", "elemental_weakness" };

    // The kinds that hit at the target cell from range (an arrow rain, an incendiary bolt, a delayed blast).
    static readonly HashSet<string> RangedAreas = new(StringComparer.Ordinal)
    {
        "rain_of_arrows", "rain_of_spores", "incendiary_shot", "fragmentation_rounds", "rapid_shot", "delayed_blast",
        "utula_remote_slam", "firestorm_monster",
    };

    /// <summary>Whether the slam a leap sets off where it lands is left to the leap (env <c>Game_POE2_LEAP_LANDINGS</c>, on unless "0": the
    /// monster picks it as an attack of its own).</summary>
    public static bool LeapLandings { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_LEAP_LANDINGS") != "0";

    // The Bramble Hulk's BrambleHulkSlamTriggered and the Demon Hulk's DemonHulkSlamTriggered, the only two: beside a slam of the same shape
    // with a cooldown and a BrambleHulkSlamLeap, whose clip has a contact as it lands and which has no shape itself. Inferred from that and
    // from the name; the client's data has no link between them.
    static bool LeapLanding(Entry e, Skill s) => LeapLandings && s.CooldownMs == 0 && s.Id.EndsWith("SlamTriggered", StringComparison.Ordinal)
        && e.Skills.Any(x => x.Id.EndsWith("SlamLeap", StringComparison.Ordinal));

    // A shaped attack without a BaseMultiplier: it deals the whole of the monster's hit, not nothing.
    static bool StrikesPlainly(Skill s) => s is { DealsNoDamage: false, Spell: null, GeometryShape: not null } && s.Active.StartsWith("geometry_attack", StringComparison.Ordinal);

    /// <summary>The move a skill makes, or null for one the AI does not use (a stance change, a raise, an action with
    /// nothing to it and no cooldown).</summary>
    public static MonsterMove? MoveOf(Skill s, IReadOnlyList<Skill> parts, uint skillId, Poe2Monsters.Variety v, Poe2Monster m,
        Poe2Monsters.Attack? hit, double rarity, int attackMs, double? scale = null)
    {
        string a = s.Active;
        if (Skipped.Contains(a) || a.StartsWith("change_to_stance", StringComparison.Ordinal)
            || s.Id.Contains("StanceChange", StringComparison.Ordinal)) return null;
        int level = m.Level;
        // The skill that deals the damage: the move's own, else its first part that deals any (StrikesPlainly: also one without a
        // multiplier; that the first in the data's order is the one is inferred). One with
        // base_deal_no_damage deals none itself (the Rusted Soldier's lightning arrow: its explosion does): only such a part's.
        bool harmless = s.DealsNoDamage;
        var source = !harmless && (s.Spell is not null || s.Multiplier != 0 || parts.Count == 0 || StrikesPlainly(s)) ? s
            : parts.FirstOrDefault(p => !p.DealsNoDamage && (p.Spell is not null || p.Multiplier != 0 || StrikesPlainly(p))) ?? (harmless ? s : parts[0]);
        harmless = source.DealsNoDamage;
        // The skill that fires the projectile (the move's own, else its first part with one): its stats give the volley.
        var shooter = s.Projectile is not null ? s : parts.FirstOrDefault(p => p.Projectile is not null);
        var shot = shooter?.Projectile;
        // The default attack of a monster with a bow in its main hand (Poe2MonsterWeapons): the client builds the
        // projectile class of ActionTypes Melee for it (0x141e97d90: the Actor's main hand type is 0xe or 0x51) and fires the
        // skill's arrow at the clip's contact (its +0x7b8 0x1419725b0 → ProjectileAction OnContact 0x141b190f0).
        bool bowShot = s.FiresArrows && m.Object.Held is { Shoots: true };
        if (bowShot) (shooter, shot) = (s, s.Arrow);
        // A file or a test with this block alone; with the skill's "dot" the move goes on below (DotOf), else it would be drained twice.
        if (a == "monster_soulrend" && s.Dot is null && s.ColdSoulrend is { Speed: > 0, PerMinute: > 0 } cold)
        {
            double duration = s.Stat("base_skill_effect_duration") * (100d + s.Stat("skill_effect_duration_+%")) / 100000;
            if (duration <= 0) return null;
            double rate = Poe2BossesLate.SpellBase(new("", cold.Be, cold.Inc, Growth: cold.Growth), level) *
                cold.PerMinute / 60 * rarity * Poe2Monsters.DamageScalePercent / 100d;
            var flight = new Poe2Monsters.ShotProjectile("Metadata/Projectiles/Soulrend",
                cold.Speed / InstanceSessionPoe2.UnitsPerCell, cold.Radius + Poe2Monsters.ShotSlack,
                Poe2MonsterVolley.Of(s.Stats, s.Flags, s.Types, cold.Speed, cold.Radius, false));
            double range = Poe2Monsters.BaseShotCells * (100d + s.Stat("spell_maximum_action_distance_+%")) / 100;
            return new MonsterMove(s.Id, skillId, MonsterMoveKind.Projectile, s.CooldownMs / 1000d,
                s.CastMs / 1000d, s.CastMs * .0006, 0, range, 0, (0, 0), true, flight)
            {
                Basic = s.CooldownMs == 0, Animation = s.Animation, ColdDot = new(rate, duration)
            };
        }
        bool spell = source.Spell is not null;
        bool attackKind = !spell && (a == "melee" || a.Contains("attack", StringComparison.Ordinal) || a == "monster_projectile_weapon"
            || a == "leap_slam" || a.Contains("charge", StringComparison.Ordinal) || RangedAreas.Contains(a) || source.Active.Contains("attack", StringComparison.Ordinal)
            || source.Active == "monster_projectile_weapon");
        (int Min, int Max) damage = harmless ? (0, 0) : spell ? SpellHit(source.Spell!, source.Multiplier, level, rarity, scale)
            : attackKind && hit is not null ? Scaled(hit, 1 + source.Multiplier / 10_000.0) : (0, 0);
        var curse = Curses.Contains(a) ? CurseOf(s) : null;
        double seconds = (s.CastMs != 1000 || spell || curse is not null ? s.CastMs : attackMs) / 1000.0;
        double cooldown = s.CooldownMs / 1000.0;
        double spellRange = Poe2Monsters.BaseShotCells * (100 + s.Stat("spell_maximum_action_distance_+%")) / 100.0;
        // As far as the client knows it: it walks the monster up by its own sum of them.
        double reachExtra = Poe2SkillRecordStats.KnownDistanceBonus(s.RecordStats()) + (SkillRange ? s.Stat("melee_range_+") : 0);
        double radius = RadiusOf(source, s);
        // A corpse's explosion has its size from the client's class, not from a stat (CorpseBlast).
        var corpses = a == "monster_detonate_dead_area" ? CorpseBlastOf(s) : null;
        if (corpses is not null) radius = corpses.RadiusCells;
        // The GeometryAttack shape the client collects the hit in (the damage's skill, else the move's or a part's), and
        // its radius (cells, the actor's scale) for the AI. Only a part the monster's own action fires is placed from the
        // monster: a GeometryTrigger's parts go off at its points and a TriggerBeam's from what it spawns (their own
        // casters), so those moves keep the circle at the target.
        bool ownParts = s.Trigger is null && s.Beam is null && a is not ("geometry_trigger" or "trigger_beam" or "spawn_object");
        var geometry = Poe2GeometryAttack.HitsEnabled
            ? (ownParts ? new[] { source, s }.Concat(parts) : [s]).Select(x => x.GeometryShape).FirstOrDefault(x => x is not null) : null;
        if (geometry is { ReachCells: > 0 } reachOf)
            radius = reachOf.ReachCells * (v.ModelSizeMultiplier > 0 && reachOf.Data.SizeScales ? v.ModelSizeMultiplier / 100.0 : 1);
        // A released effect without a radius stat of its own: the radius its art is drawn for (MiscAnimated column 4, world
        // units; the Hag's 300, 27.6 cells), not DefaultAreaUnits. The real server's radius is not in the data.
        var released = s.Released ?? parts.Select(p => p.Released).FirstOrDefault(r => r is not null);
        if (released is { ArtRadius: > 0 } art && source.Stat("active_skill_base_area_of_effect_radius", s.Stat("active_skill_base_area_of_effect_radius")) == 0)
            radius = art.ArtRadius / InstanceSessionPoe2.UnitsPerCell;
        MonsterMoveKind kind;
        double min = 0, max;
        bool fromReach = false;
        if (Curses.Contains(a))
        {
            (kind, max) = (MonsterMoveKind.Curse, AreaSpellCells * (100 + s.Stat("spell_maximum_action_distance_+%")) / 100.0);
            if (cooldown <= 0) cooldown = ActionCooldownSeconds;
        }
        else if (a.StartsWith("summon_specific_monsters", StringComparison.Ordinal))
        {
            if (s.Summon is null) return null;
            (kind, max) = (MonsterMoveKind.Summon, SummonCells);
        }
        else if (a == "monster_detonate_dead_area")
            (kind, max) = (MonsterMoveKind.DetonateDead, AreaSpellCells * (100 + s.Stat("spell_maximum_action_distance_+%")) / 100.0);
        else if (a.StartsWith("teleport", StringComparison.Ordinal))
            (kind, max) = (MonsterMoveKind.Teleport, TeleportWhenCells);
        else if (a is "dash_to_target" or "dash_attack_to_target" or "leap_slam" or "shield_charge" or "table_charge")
            (kind, min, max) = (MonsterMoveKind.Dash, DashMinCells, DashMaxCells);
        else if (bowShot)
            // Ours, as the other attack projectiles' below: from the variety's MaximumAttackDistance (the Risen Rattler's
            // 55), which its melee reach was before (the monsters' AI files are not in the client).
            (kind, max) = (MonsterMoveKind.Projectile, v.MaximumAttackDistance >= 15 ? v.MaximumAttackDistance : spellRange);
        else if (a == "melee" || a == "blade_flurry")
            (kind, max, fromReach) = (MonsterMoveKind.Melee, reachExtra, true);
        else if (a == "monster_mortar")
            (kind, max) = (MonsterMoveKind.Mortar, MortarCells);
        else if (shot is not null && (a.StartsWith("monster_projectile", StringComparison.Ordinal) || a.StartsWith("empty_action", StringComparison.Ordinal)
            || a is "monster_spark" or "monster_soulrend" or "decelerating_projectile"))
            (kind, max) = (MonsterMoveKind.Projectile,
                !spell && v.MaximumAttackDistance >= 15 ? v.MaximumAttackDistance : spellRange);
        else if (RangedAreas.Contains(a))
            (kind, max) = (MonsterMoveKind.Area, v.MaximumAttackDistance >= 15 ? v.MaximumAttackDistance : spellRange);
        else if (damage.Max > 0 && spell)
            (kind, max) = (MonsterMoveKind.Area, AreaSpellCells * (100 + s.Stat("spell_maximum_action_distance_+%")) / 100.0);
        else if (damage.Max > 0)
            (kind, max, fromReach) = (MonsterMoveKind.Area, reachExtra, true);    // a slam: from its melee reach
        else if (cooldown > 0)
            (kind, max) = (MonsterMoveKind.Action, AreaSpellCells);
        else return null;
        double delay = kind switch
        {
            MonsterMoveKind.Melee => hit is { ContactMs: > 0 } c ? c.ContactMs / 1000.0 : seconds * InstanceSessionPoe2.ContactPoint,
            MonsterMoveKind.Projectile when v.Ranged is { ReleaseMs: > 0 } r && r.Effect == s.Effect => r.ReleaseMs / 1000.0,
            _ => seconds * 0.6,
        };
        var projectile = shot is { } p
            ? new Poe2Monsters.ShotProjectile(p.Id, p.Speed / InstanceSessionPoe2.UnitsPerCell, Math.Max(0, p.Radius) + Poe2Monsters.ShotSlack,
                shooter!.Volley(p)) { DealsNothing = harmless }
            : null;
        return new MonsterMove(s.Id, skillId, kind, cooldown, seconds, Math.Min(delay, seconds), min, fromReach ? Math.Max(0, max) : Math.Max(1, max),
            radius, damage, spell, projectile)
        {
            Hit = source.HitProfile(),
            Basic = cooldown == 0,
            Active = s.Active,
            Channels = s.Active.EndsWith("_channelled", StringComparison.Ordinal),
            CarriesItself = kind is MonsterMoveKind.Dash or MonsterMoveKind.Teleport
                || a is "monster_dodge_target" or "monster_dodge" or "translate_rotate" or "drive_by_charge",
            CooldownGroup = s.CooldownGroup,
            Charge = a == "table_charge" ? s.AsBossSkill() : null,
            NeedsNoLine = !Poe2StartLine.Asks(a, s.Flags),
            HitEffect = source.Id,
            Corpses = corpses,
            Dot = kind == MonsterMoveKind.Projectile && a == "monster_soulrend" ? DotOf(s, level, rarity) : null,
            // A bow's shot without a key of its own plays the action's default: Animation row 1, Melee, for an attack
            // (the projectile class's +0x720, 0x141b1f8b0).
            Animation = Poe2SkillRecordStats.PlayedKey(s.Active, s.Animation) ?? (bowShot ? InstanceSessionPoe2.DefaultMeleeKey : null),
            DefersSwing = s.Flags?.Contains("melee_defer_damage_prediction") == true,
            MeleeAction = a == "melee" && !bowShot,   // a bow's is the projectile class of ActionTypes Melee
            FromReach = fromReach,
            Curse = curse,
            SummonVariety = s.Summon?.Variety,
            SummonCount = s.Summon?.Count ?? 0,
            TeleportExtraCells = s.Stat("teleport_additional_distance_between_self_and_target"),
            Released = released,
            Geometry = geometry,
            CloseRange = geometry?.Data.Origin == 3 && ownParts ? CloseRangeOf(source, parts) : null,
            ActorScale = v.ModelSizeMultiplier > 0 ? v.ModelSizeMultiplier / 100.0 : 1,
            Spawns = SpawnsOf(s, parts),
            Ground = new[] { s }.Concat(parts).FirstOrDefault(x => x.Active == InstanceSessionPoe2.GroundEffectSkillKind
                && x.Stats?.Keys.Any(k => k.StartsWith("ground_", StringComparison.Ordinal) && k.EndsWith("_art_variation", StringComparison.Ordinal)) == true),
        };
    }

    /// <summary>What a curse skill puts on its target: the values of its buff's own stats. Of the snake casters' Vulnerability the
    /// data has only stats of the older game (physical_damage_taken_+%), none its buff carries: it curses without an effect.</summary>
    public static MonsterCurse CurseOf(Skill s)
    {
        (string Buff, (string Stat, int Value)[] Stats) = s.Active switch
        {
            "enfeeble" => (InstanceSessionPoe2.EnfeebleCurse, [("damage_+%_final_from_enfeeble", s.Stat("base_skill_buff_damage_+%_final_to_apply"))]),
            "temporal_chains" => (InstanceSessionPoe2.TemporalChainsCurse, new[] { ("action_speed_+%_final_from_temporal_chains", s.Stat("base_skill_debuff_action_speed_+%_final_to_inflict")),
                ("buff_time_passed_+%_other_than_temporal_chains", s.Stat("base_temporal_chains_other_buff_time_passed_+%_to_apply")) }),
            "elemental_weakness" => (InstanceSessionPoe2.ElementalWeaknessCurse, [("elemental_resistance_%_from_curse", s.Stat("base_skill_buff_all_elements_resistance_%_to_apply"))]),
            "despair" => (InstanceSessionPoe2.DespairCurse, [("base_chaos_damage_resistance_%", s.Stat("base_chaos_damage_resistance_%", s.Stat("base_skill_buff_chaos_damage_resistance_%_to_apply")))]),
            _ => (InstanceSessionPoe2.VulnerabilityCurse, new[] { ("base_total_armour_-", s.Stat("base_skill_buff_total_armour_-_to_grant")) }),
        };
        bool aura = s.Flags?.Contains("curse_apply_as_aura") == true;
        return new(Buff, Stats, aura || s.Flags?.Contains("infinite_skill_effect_duration") == true ? double.PositiveInfinity : s.Stat("base_skill_effect_duration") / 1000.0,
            s.Stat("curse_delay_duration_ms") / 1000.0, aura);
    }

    // The part of the same damage that runs from the monster to the strike point the move's own shape starts at: the
    // Burdened Wretch's BurdenedWretchSlamCloseRange, 24 cells long for a strike point 22 ahead. That it goes off at the
    // same contact, and that the two strike a player once, is inferred (what triggers it is not in the client).
    static GeometrySkill? CloseRangeOf(Skill source, IReadOnlyList<Skill> parts) =>
        parts.FirstOrDefault(p => p.Multiplier == source.Multiplier && p.GeometryShape?.Data is { Origin: 2, From: 2, To: 3 })?.GeometryShape;

    /// <summary>
    /// The objects a move has the server create (PORTING-POE2.md, "Spawned objects of the regular monsters"): a
    /// GeometryTrigger move (<see cref="GeometryTriggerData.Supported"/>) whose triggered part is a server-spawned
    /// SpawnObject skill (FungalCascade), or a TriggerBeam whose beam keeps the action's target location (row +0x39 = 0)
    /// and triggers a SpawnObject part (the part's generic_skill_trigger_id = the beam's
    /// generic_skill_trigger_skills_with_id: the Skeleton Spriggan's vine pod). Null otherwise.
    /// </summary>
    public static MonsterSpawns? SpawnsOf(Skill s, IReadOnlyList<Skill> parts)
    {
        static bool ServerSpawned(Skill p) => p.Spawn is { ServerSpawns: true, Objects.Length: > 0 };
        if (s.Trigger is { Supported: true } t && parts.FirstOrDefault(p => p.Effect == t.Effect && ServerSpawned(p)) is { Spawn: { } byTrigger })
            return new MonsterSpawns(byTrigger, t, null);
        if (s.Beam is { RelocateMax: 0 } b && s.Stat("generic_skill_trigger_skills_with_id") is int id and > 0
            && parts.FirstOrDefault(p => ServerSpawned(p) && p.Stat("generic_skill_trigger_id") == id) is { Spawn: { } byBeam })
            return new MonsterSpawns(byBeam, null, b);
        return null;
    }

    /// <summary>An area's radius in cells: active_skill_base_area_of_effect_radius (of the source, else the move), else
    /// <see cref="DefaultAreaUnits"/>, × (1 + active_skill_area_of_effect_radius_+%_final).</summary>
    public static double RadiusOf(Skill source, Skill? move)
    {
        int units = source.Stat("active_skill_base_area_of_effect_radius", move?.Stat("active_skill_base_area_of_effect_radius", DefaultAreaUnits) ?? DefaultAreaUnits);
        int more = source.Stat("active_skill_area_of_effect_radius_+%_final", move?.Stat("active_skill_area_of_effect_radius_+%_final") ?? 0);
        return InstanceSessionPoe2.AreaCells(units) * Math.Max(0.1, 1 + more / 100.0);
    }

    /// <summary>
    /// A skill's damage over time at a level, or null without one: per second its per-minute factor × the monster spell
    /// base (<see cref="Poe2BossesLate.SpellBase"/>) / <see cref="Poe2BossesLate.DotDivisor"/> (poe2db's per-second
    /// figures, as the bosses'), × the scales a spell hit takes (<see cref="SpellHit"/>: the monsters' DamageScalePercent
    /// and the rarity's share); for base_skill_effect_duration × (1 + skill_effect_duration_+% / 100) ms (the
    /// Undertaker's 500 × 2: one second). The first damage type with a factor (no Act 1-3 skill has two).
    /// </summary>
    public static MonsterDot? DotOf(Skill s, int level, double rarity = 1, double? scale = null)
    {
        if (DotPerSecond(s, level, rarity, scale) is not { } dot) return null;
        double seconds = s.Stat("base_skill_effect_duration") * (100 + s.Stat("skill_effect_duration_+%")) / 100_000.0;
        return seconds > 0 && dot.PerSecond > 0 ? new MonsterDot(dot.Type, dot.PerSecond, seconds) : null;
    }

    /// <summary>The same without its time, for one that lasts as long as its place holds the player.</summary>
    public static (string Type, double PerSecond)? DotPerSecond(Skill s, int level, double rarity = 1, double? scale = null)
    {
        if (s.Dot is not { PerMinute.Count: > 0 } d) return null;
        var (type, factor) = d.PerMinute.OrderBy(kv => kv.Key, StringComparer.Ordinal).First();
        double perSecond = factor * Poe2BossesLate.SpellBase(new Poe2BossesLate.StatSet("", d.Be, d.Inc, Growth: d.Growth), level) / Poe2BossesLate.DotDivisor
            * (scale ?? Poe2Monsters.DamageScalePercent / 100.0) * rarity;
        return (type, perSecond);
    }

    /// <summary>A monster spell's hit at a level: Poe2BossesLate's formula (BaseEffectiveness × 3.885209 × (1 + growth (L − 1)) ×
    /// (1 + incremental)^(L − 1) × the float factors; poe2db's Flesh Larva mortar at level 55 is 126.9–190.4) × (1 +
    /// BaseMultiplier) × the monsters' damage scale (<see cref="Poe2Monsters.DamageScalePercent"/>) × the rarity's
    /// share <paramref name="rarity"/>.</summary>
    public static (int Min, int Max) SpellHit(SpellData s, int multiplier, int level, double rarity = 1, double? scale = null)
    {
        double basis = Poe2BossesLate.SpellBase(new Poe2BossesLate.StatSet("", s.Be, s.Inc, Growth: s.Growth), level)
            * Math.Max(0, 1 + multiplier / 10_000.0) * (scale ?? Poe2Monsters.DamageScalePercent / 100.0) * rarity;
        int min = Math.Max(1, (int)Math.Round(basis * s.Min));
        return (min, Math.Max(min, (int)Math.Round(basis * s.Max)));
    }

    /// <summary>An attack's hit × <paramref name="more"/> (1 + BaseMultiplier / 10000).</summary>
    internal static (int Min, int Max) Scaled(Poe2Monsters.Attack a, double more)
    {
        more = Math.Max(0.05, more);
        int min = Math.Max(1, (int)Math.Round(a.MinimumDamage * more));
        return (min, Math.Max(min, (int)Math.Round(a.MaximumDamage * more)));
    }
}

/// <summary>What a monster move does (wave 96).</summary>
public enum MonsterMoveKind { Melee, Projectile, Area, Mortar, Dash, Teleport, Summon, DetonateDead, Curse, Action }

/// <summary>One move of a regular monster: the skill its action (0x1c8) names, what it does, its cooldown (GEPL), how
/// long it keeps the monster busy and when it hits, the distances it is used at (cells; a melee's <see cref="MaxCells"/>
/// is added to the monster's reach), its area radius and its damage (an attack's from the monster's hit × (1 +
/// BaseMultiplier), a spell's from the monster spell formula).</summary>
public sealed record MonsterMove(string Effect, uint SkillId, MonsterMoveKind Kind, double CooldownSeconds, double ActionSeconds,
    double DelaySeconds, double MinCells, double MaxCells, double RadiusCells, (int Min, int Max) Damage, bool Spell,
    Poe2Monsters.ShotProjectile? Shot = null)
{
    /// <summary>The skill that deals its damage (GrantedEffects Id): the move's own or a part's; it has the hit's types.</summary>
    public string? HitEffect { get; init; }
    /// <summary>How it explodes corpses, or null.</summary>
    public CorpseBlast? Corpses { get; init; }
    public Poe2HitTypes.Hit? Hit { get; init; }
    public Poe2Monsters.ColdDrain? ColdDot { get; init; }
    /// <summary>No cooldown: the monster's everyday attack (its sling, its basic bolt).</summary>
    public bool Basic { get; init; }
    /// <summary>The skill record the server starts at each release as a triggered action (S→C 0x1f9), so that the client draws its
    /// projectiles; null when the move's own action draws them.</summary>
    public uint? TriggeredSkillId { get; init; }
    /// <summary>The client scales the height that action is told by its actor's size (use_scaled_contact_offset).</summary>
    public bool TriggeredScales { get; init; }
    /// <summary>A channelled skill: its action loops on the client until the server ends it.</summary>
    public bool Channels { get; init; }
    /// <summary>Its action class moves its user itself (a dash, a teleport, a dodge by monster_dodge_distance): not its clip's root motion.</summary>
    public bool CarriesItself { get; init; }
    /// <summary>The client starts it without a clear line to where it is aimed (<see cref="Poe2StartLine.Asks"/>).</summary>
    public bool NeedsNoLine { get; init; }
    /// <summary>A charge by the table (<see cref="Poe2AnimationClips.TableCharges"/>), as the bosses' runs take it; null: no such charge.</summary>
    public Poe2Bosses.Skill? Charge { get; init; }
    /// <summary>The cooldown group it shares with other moves (GrantedEffectsPerLevel CooldownGroup); 0: its cooldown is its own.</summary>
    public int CooldownGroup { get; init; }
    /// <summary>The ACT key the client plays for it (GrantedEffects Animation), for the animation clock.</summary>
    public string? Animation { get; init; }
    /// <summary>Its ActiveSkills Id (<see cref="Poe2ActionStart.ReadsOneContact"/>).</summary>
    public string? Active { get; init; }
    /// <summary>Its GrantedEffects row.</summary>
    public int Row { get; init; }
    /// <summary>The variety's own melee (MonsterVarieties' attack effect): the generic swing plays it.</summary>
    public bool Generic { get; init; }
    /// <summary>The monster is gone by using it (<see cref="Poe2SelfEnds"/>; a volatile's explosion): when the action ends, unless
    /// <see cref="EndsAtShare"/> or <see cref="EndsAtHit"/> says when (ours: the monsters' AI files are not in the client).</summary>
    public bool EndsIt { get; init; }
    /// <summary>The share of its clip after which its user is gone (the clip's "die" or "delete"); null: not by an event.</summary>
    public double? EndsAtShare { get; init; }
    /// <summary>Its user is gone as the move strikes.</summary>
    public bool EndsAtHit { get; init; }
    /// <summary>Its area lies round its user, not at the target.</summary>
    public bool RoundItself { get; init; }
    /// <summary>The explosion the everyday swing sets off in place of its blow, or null (<see cref="Poe2SelfEnds"/>).</summary>
    public MonsterMove? Bursts { get; init; }
    /// <summary>What its projectile leaves on what it touches in place of a hit (a Soulrend: its stat set has no hit
    /// damage), or null.</summary>
    public MonsterDot? Dot { get; init; }
    /// <summary>The client plays it with the Melee action class (ActiveSkills "melee", ActionTypes 28, vtable 0x14321e7c0),
    /// whose swing plays a queued hit for each target its own sweep reaches (0x141a16550 → 0x141a162a0 → 0x14197d6b0).</summary>
    public bool MeleeAction { get; init; }

    /// <summary>Its skill has melee_defer_damage_prediction: every pattern of its swing may take the place and direction anew.</summary>
    public bool DefersSwing { get; init; }

    /// <summary>The client's own maximum for it, before the target's size (Poe2MonsterSkills.ClassRange); 0: not known.</summary>
    public int StartCells { get; init; }

    /// <summary>Used from the monster's melee reach: <see cref="MaxCells"/> is added to it (a melee, a slam).</summary>
    public bool FromReach { get; init; }
    /// <summary>The curse it puts on the player, or null.</summary>
    public MonsterCurse? Curse { get; init; }
    public string? SummonVariety { get; init; }
    public int SummonCount { get; init; }
    public int TeleportExtraCells { get; init; }
    /// <summary>The ground it leaves at its target (its own or a part's monster_cast_ground_effect_location with a
    /// ground_*_art_variation stat: the Cultist Witch's tar, the crab matriarch's caustic ground).</summary>
    public Poe2MonsterSkills.Skill? Ground { get; init; }
    /// <summary>The effect the move releases at its contact and that detonates later (a delayed blast), or null: its hit
    /// lands at the contact + <see cref="Poe2MonsterSkills.ReleasedData.ContactMs"/>, not at the cast's contact.</summary>
    public Poe2MonsterSkills.ReleasedData? Released { get; init; }
    /// <summary>The objects the server creates for it (<see cref="Poe2MonsterSkills.SpawnsOf"/>), or null.</summary>
    public MonsterSpawns? Spawns { get; init; }
    /// <summary>The GeometryAttack shape its hit is collected in (the client's, <see cref="Poe2GeometryAttack"/>), or null
    /// (a circle of <see cref="MonsterMove.RadiusCells"/>; also with <c>Game_POE2_GEOMETRY_HITS=0</c>).</summary>
    public GeometrySkill? Geometry { get; init; }
    /// <summary>The shape that covers the way from the monster to the strike point <see cref="Geometry"/> starts at, or null.</summary>
    public GeometrySkill? CloseRange { get; init; }
    /// <summary>The slam a leap sets off where it lands (<see cref="Poe2MonsterSkills.LeapLandings"/>), or null.</summary>
    public MonsterMove? Landing { get; init; }
    /// <summary>The caster's scale (MonsterVarieties ModelSizeMultiplier / 100), which a row with +0xec scales by.</summary>
    public double ActorScale { get; init; } = 1;

    /// <summary>Seconds from the cast's contact (the release) to the hit: the released effect's detonation, else 0.</summary>
    public double LandsAfterSeconds => Released is { } r ? r.ContactMs / 1000.0 : 0;
}

/// <summary>A move's damage over time on its target: the damage type, the damage per second and how long it lasts
/// (<see cref="Poe2MonsterSkills.DotOf"/>).</summary>
public sealed record MonsterDot(string Type, double PerSecond, double Seconds);

/// <summary>A monster's curse: the buff and the values of its stats, how long it lasts, how long after the cast it lands, and whether it is an
/// aura of the monster's.</summary>
public sealed record MonsterCurse(string Buff, IReadOnlyList<(string Stat, int Value)> Stats, double Seconds, double DelaySeconds, bool Aura);

/// <summary>A move's server-spawned objects: the SpawnObject row of its part, placed at a GeometryTrigger's points
/// (<paramref name="Trigger"/>) or at the end of a TriggerBeam (<paramref name="Beam"/>: the action's target location,
/// one per contact event).</summary>
public sealed record MonsterSpawns(SpawnObjectData Spawn, GeometryTriggerData? Trigger, TriggerBeamData? Beam);

/// <summary>An on-death skill: its hit round the corpse (the explosion) and the ground it leaves (when its stats name an
/// art).</summary>
public sealed record MonsterDeathEffect(string Effect, uint SkillId, double RadiusCells, (int Min, int Max) Damage,
    Poe2MonsterSkills.Skill? Ground)
{
    public Poe2HitTypes.Hit? Hit { get; init; }
    /// <summary>The GeometryAttack shape of its hit (<see cref="MonsterMove.Geometry"/>), or null.</summary>
    public GeometrySkill? Geometry { get; init; }
    /// <summary>The caster's scale (<see cref="MonsterMove.ActorScale"/>).</summary>
    public double ActorScale { get; init; } = 1;
}

/// <summary>A regular monster's kit (wave 96; see <see cref="Poe2MonsterSkills.Build"/>).</summary>
/// <param name="Immobile">Its .ot's Pathfinding immobile: it never walks (the Mud Burrow's ranged larvae).</param>
/// <param name="MobileState">The shared state value that frees it (multistage 2), not set by the server.</param>
/// <param name="KeepsDistance">A ranged or caster monster with a projectile or mortar: it stays at range and steps back.</param>
/// <param name="BarelyMoves">monster_barely_moves: it does not step back.</param>
/// <param name="RangeCells">Its longest projectile or mortar reach.</param>
public sealed record MonsterKit(string VarietyId, bool Immobile, Poe2MonsterSkills.MobileStateData? MobileState, bool KeepsDistance,
    bool BarelyMoves, double RangeCells, IReadOnlyList<MonsterMove> Moves, IReadOnlyList<MonsterDeathEffect> OnDeath,
    IReadOnlyList<GrantedSkillPoe2> Records, uint? MeleeSkillId, uint? RangedSkillId)
{
    /// <summary>Its variety's own attack (MonsterVarieties' attack effect) is a projectile move of the kit (a bow's
    /// default attack, the Undertaker's Soulrend): it never takes the generic melee swing.</summary>
    public bool BasicShot { get; init; }

    /// <summary>The ids of its skills' records by GrantedEffects Id, parts too (the first of one that it has twice).</summary>
    public IReadOnlyDictionary<string, uint> SkillIds { get; init; } = new Dictionary<string, uint>();
    /// <summary>Its tags say ranged or caster and not melee.</summary>
    public bool FromAfar { get; init; }
    /// <summary>The skills a wild monster ends by, or does when it dies: a spectre does not use them (<see cref="Poe2MonsterSkills.Equip"/>).</summary>
    public IReadOnlySet<uint> EndsUser { get; init; } = new HashSet<uint>();

    /// <summary>It never takes the generic melee swing: what fills its attack slot is no swing.</summary>
    public bool SuppressBasicSwing { get; init; }

    /// <summary>It walks up to swing between its shots (<see cref="Poe2MonsterSkills.MeleeClosesIn"/>). It shoots from wherever its swing
    /// reaches, too: the Regurgitating Vulture's swing reaches 17 cells and its shot's range is 16, both from its MaximumAttackDistance.</summary>
    public bool ClosesIn { get; init; }

    /// <summary>It casts its projectile spell from afar and swings only at a player who stands next to it (<see cref="Poe2MonsterSkills.CasterBolts"/>).
    /// Its skill records keep the variety's numbers.</summary>
    public bool CastsBolts { get; init; }

    /// <summary>Its variety's own attack is a shape of the kit (<see cref="MonsterMove.Geometry"/>): it takes no generic
    /// swing at the player.</summary>
    public bool BasicShape { get; init; }

    /// <summary>What its everyday attack's own BaseMultiplier (GrantedEffectStatSetsPerLevel) makes of the weapon's damage: 0.1 for the
    /// Drowned Bearer. The skill records keep the plain damage.</summary>
    public double SwingMultiplier { get; init; } = 1;

    /// <summary>How it tends the player's other minions (the Skeletal Cleric), else null.</summary>
    public MinionTends? Tends { get; init; }

    /// <summary>Its strike against enemies Primed for Stun, else null.</summary>
    public MinionBreaker? Breaker { get; init; }

    /// <summary>What it does on the player's Command, else null.</summary>
    public MinionCommand? Command { get; init; }

    /// <summary>All it does on a Command, in the order command_minion_skill_index_offset counts them (0x141c7daa0).</summary>
    public IReadOnlyList<MinionCommand> Commands { get; init; } = [];

    /// <summary>What a djinn does without being told: Ruzhan's Zealotry, Navira's Calming wave.</summary>
    public IReadOnlyList<MinionCommand> Unasked { get; init; } = [];

    /// <summary>Its own attack is a bomb that bursts later, else null.</summary>
    public MinionBomb? Bomb { get; init; }

    /// <summary>The cloud it leaves when it is killed (triggered_poison_cloud_on_minion_death) with the hit of its detonation, else null.</summary>
    public MinionCommand? DeathCloud { get; init; }

    /// <summary>Its variety's own attack among the kit's skills, or null.</summary>
    public MinionOwnSkill? Own { get; init; }

    /// <summary>A player's minion's rows, for the stats and flags of its skills; null for a monster.</summary>
    public IReadOnlyList<Poe2MonsterSkills.Skill>? Rows { get; init; }

    /// <summary>What a companion does besides its everyday attack and its Command.</summary>
    public IReadOnlyList<CompanionMove> CompanionMoves { get; init; } = [];
}

/// <summary>A minion's own attack or spell at its level.</summary>
public sealed record MinionOwnSkill(Poe2MonsterSkills.Skill Skill, int Level)
{
    public bool Is(string type) => Skill.Types?.Contains(type, StringComparer.Ordinal) == true;
    public bool Has(string flag) => Skill.Flags?.Contains(flag, StringComparer.Ordinal) == true;
    public int Stat(string id) => Skill.StatAt(id, Level);
}

/// <summary>The Skeletal Brute's Bonebreaker: its strike, and the shockwave of a Heavy Stun it causes.</summary>
public sealed record MinionBreaker(uint SkillId, Poe2MonsterSkills.Skill Skill, (int Min, int Max) Damage, (int Min, int Max) Wave, int WaveRadius);

/// <summary>A minion's commandable skill: its id in the minion's records, its row and its hit.</summary>
public sealed record MinionCommand(uint SkillId, Poe2MonsterSkills.Skill Skill, (int Min, int Max) Damage)
{
    public double CastSeconds => Skill.CastMs / 1000.0;
    public double CooldownSeconds => Skill.CooldownMs / 1000.0;
    public string? Animation => Skill.Animation;
    public int Stat(string id) => Skill.Stat(id);
    /// <summary>The rows it names as its parts (the trigger and the spirits of Eternal Hunt).</summary>
    public IReadOnlyList<Poe2MonsterSkills.Skill> Parts { get; init; } = [];

    /// <summary>The minion's level.</summary>
    public int Level { get; init; }

    /// <summary>A stat of the skill's own set (0) or a further one, at the minion's level.</summary>
    public int At(string id, int set = 0)
    {
        var (stats, lines) = set == 0 ? (Skill.Stats, Skill.Lines) : Skill.More is { } more && set <= more.Count ? (more[set - 1].Stats, more[set - 1].Lines) : (null, null);
        return (stats?.GetValueOrDefault(id) ?? 0) + (lines?.GetValueOrDefault(id) is { Length: > 0 } line ? Poe2MonsterSkills.OnLine(line, Level) : 0);
    }

    /// <summary>The damage of a stat set at the minion's level.</summary>
    public (int Min, int Max) DamageOf(int set) => set == 0 ? Damage
        : Skill.More is { } more && set <= more.Count && more[set - 1].Spell is { } spell ? Poe2MonsterSkills.SpellHit(spell, 0, Level, scale: 1) : (0, 0);
}

/// <summary>A thrown bomb: how long it lies and the radius of its burst (area units).</summary>
public sealed record MinionBomb(double Seconds, int Radius);

/// <summary>A Skeletal Cleric's two skills: the buff that regenerates <paramref name="LifePerMinute"/> for
/// <paramref name="Seconds"/>, and the revival of a fallen Skeleton.</summary>
public sealed record MinionTends(uint HealSkillId, int LifePerMinute, double Seconds, uint? ReviveSkillId, double ReviveCastSeconds,
    double ReviveCooldownSeconds, string? ReviveAnimation);

/// <summary>A monster's explosion of corpses: at the cast's contact up to <paramref name="Count"/> of those within
/// <paramref name="SearchCells"/> of its aim are taken, and each explodes after a time of its own (<see cref="FuseSeconds"/>) over
/// <paramref name="RadiusCells"/>, for the skill's hit and <paramref name="LifePercent"/> of its maximum life.</summary>
public sealed record CorpseBlast(int Count, int SearchCells, int RadiusCells, int LifePercent, int OverrideMs)
{
    /// <summary>The two distances at 100% area (cells; 0x141e698fe, 0x141e6d391).</summary>
    public const int SearchBase = 30, RadiusBase = 20;

    /// <summary>From the contact to a corpse's explosion (0x141e6a070): the skill's own time, else 1 + log2(its maximum life / the
    /// DefaultMonsterStats life of its level), from 1 to 3 seconds.</summary>
    public double FuseSeconds(double life, double levelLife) => OverrideMs > 0 ? OverrideMs / 1000.0
        : life > 0 && levelLife > 0 ? Math.Clamp(1 + Math.Log2(life / levelLife), 1, 3) : 1;
}
