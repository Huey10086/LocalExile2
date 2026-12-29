namespace GameServer.Core.World;

/// <summary>
/// The stats a monster's or boss's projectile skill carries in its Actor skill record (PORTING-POE2.md, "Monster
/// projectiles and other delivered effects", *Why no monster projectile was drawn*). Steam build 26744644, static.
/// <para>
/// The client takes a skill's stats from its record only: the record reader <c>0x1421991a0</c> builds the skill's stats
/// object (vtable <c>0x143595e50</c>, <c>0x1426befd0</c>) from the record's compact list over the owner's stats, and its
/// lookup <c>0x1426bf120</c> is a binary search of that list, then the parent's. An action's stats (<c>0x141980e30</c>)
/// are that object unless the action has its own (<c>+0x1e8</c>, which only the server side fills: <c>0x141982140</c>
/// returns at once when the client flag <c>0x1445e25c5</c> is set). Nothing on the way reads the skill's
/// GrantedEffectStatSets: the client's skill stat builder (<c>0x141e96660</c>) runs for preloading only (the monster
/// variety's resource list <c>0x141d9f780</c> → <c>0x141da0920</c>). So a record without its stats is a skill with none.
/// </para>
/// <para>
/// Every monster projectile goes through ProjectileAction OnContact <c>0x141b190f0</c> → the volley <c>0x141b19bd0</c>,
/// which fires nothing when its count is 0 (<c>0x141b19c93</c>): <c>number_of_projectiles_override</c>, else vtable
/// <c>+0x918</c> → <c>0x141b1b390</c> = max(<c>object_innate_minimum_number_of_projectiles_to_fire_is_1</c> ≠ 0,
/// <c>virtual_base_number_of_projectiles</c> + the additional projectiles (<c>0x141b1b230</c>)). The player fires
/// because Character.ot's Stats have <c>object_innate_minimum_number_of_projectiles_to_fire_is_1 = 1</c>; Monster.ot has
/// no such stat (only RogueExileBase.ot sets it), and our records carried no projectile stat, so every monster volley
/// was empty: Beira's shards, the Flesh Larva's shell, and every other monster projectile, while the hits still landed
/// from the server. The projectile's type comes from the record too: MonsterProjectileSpell's factory reads
/// <c>monster_projectile_variation</c> at <c>0x14144a526</c> (MonsterProjectileWeapon's <c>+0x7b8</c> at
/// <c>0x141bfac42</c>), MonsterMortar its <c>skill_behaviour_variation</c> (<c>0x141beb1b0</c>).
/// </para>
/// <para>
/// What the record carries (what GGG's server sends, as it sends a skill's final stats: PoE1's tooltips show the
/// record's stats too): the stat set's constant stats and its implicit flags (1), the three GrantedEffects columns the
/// skill stat builder turns into stats when they are not 0 (+0x9b → <c>skill_behaviour_variation</c> at
/// <c>0x141e9699f</c>, +0x9f → <c>skill_art_variation</c> at <c>0x141e9696a</c>, +0xa3 → <c>damage_hit_effect_index</c>
/// at <c>0x141e969c3</c>), and the two virtual stats the volley's count needs, as the client's own calculators make
/// them: <c>skill_fires_projectiles</c> (<c>0x14238fd10</c>, registered at <c>0x1400d4fe0</c>:
/// <c>skill_projectiles_are_arrows</c> or <c>base_is_projectile</c> or <c>show_number_of_projectiles</c>) and
/// <c>virtual_base_number_of_projectiles</c> (<c>0x142339540</c>, registered at <c>0x1400ba520</c>: 0 unless the skill
/// fires projectiles; with <c>lightning_strike_base_number_of_projectiles_per_power_charge</c>, max(0, removed power
/// charges × it + <c>base_number_of_projectiles</c>), a monster removing none; else max(1, <c>base_number_of_projectiles</c>)).
/// And <c>unscaled_number_of_additional_projectiles</c> when it is not 0 (its calculator 0x142338b80, which 0x141b1b230
/// adds to the base: <see cref="Poe2ProjectileCount"/>), so a skill with <c>number_of_additional_projectiles</c> (98 monster
/// skills, the Fungus Behemoth's three shells, Balbala's six glaives) fires them all.
/// </para>
/// <para>
/// The stat set's stats and the projectile count go only to the skills whose action fires projectiles (the calculator's
/// rule above, or the MonsterMortar classes). The three variation stats go to every skill that has them
/// (<see cref="VariationStats"/>, 2026-12-04): every action class that works from a row of its own table finds that row
/// through <c>skill_behaviour_variation</c> in the action's stats, so without it the client's action has no row: the
/// GeometryAttack / GeometrySpell base constructor <c>0x141998e60</c> (stat 0x1733 at <c>0x141998ee5</c>, the row
/// lookup <c>0x1423e9a10</c>, its art and shape from the row's +0xc8), ExecuteGEAL (constructor <c>0x1419d5190</c>: 0x1733
/// at <c>0x1419d51fe</c> as text, the ExecuteGEAL Id, its row at +0x418; its preload <c>0x1419d5380</c> the same for the
/// row's MiscAnimated: Beira's EGCarrionCroneRevive, Id "1108", plays CarrionCroneReviveWave, magic_wave.ao),
/// MoveDaemon (factory <c>0x141ce8780</c>, row at +0x418), GeometryTrigger and SpawnObject (PORTING-POE2.md wave 76).
/// A triggered part the server starts on the client (S→C 0x1f9) drew nothing without it.
/// <c>Game_POE2_PROJECTILE_SKILL_STATS=0</c> sends none, as before 2026-12-03.
/// </para>
/// <para>
/// The geometry kinds (<see cref="GeometryKinds"/>) carry their row (<c>skill_behaviour_variation</c>, even with
/// <see cref="VariationStats"/> off) and the other stats their Geometry action reads from the record:
/// <c>geometry_attack_arc_angle</c> (0x1419a0090) and the area factor <c>total_skill_area_of_effect_radius_+%_including_final</c>
/// (0x14197cec0) with its input, as the client's calculators make them; their stat set stays off, as every non-shot
/// skill's (PORTING-POE2.md, "GeometryAttack and GeometrySpell: the record and the shape").
/// <c>Game_POE2_GEOMETRY_SKILL_STATS=0</c> sends those no more.
/// </para>
/// </summary>
public static class Poe2SkillRecordStats
{
    /// <summary>Whether projectile skills' records carry their stats (env <c>Game_POE2_PROJECTILE_SKILL_STATS</c>, on unless
    /// "0").</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PROJECTILE_SKILL_STATS") != "0";

    /// <summary>Whether every skill's record carries its GrantedEffects variations (skill_behaviour_variation,
    /// skill_art_variation, damage_hit_effect_index), not only a projectile or mortar skill's (env
    /// <c>Game_POE2_SKILL_VARIATION_STATS</c>, on unless "0").</summary>
    public static bool VariationStats { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SKILL_VARIATION_STATS") != "0";

    /// <summary>Whether a monster_dodge skill's record carries <c>monster_dodge_direction</c> (on unless <c>Game_POE2_DODGE_DIRECTION=0</c>). The client's action plays by it alone (0x141c61010, stat 0x970): 0 DodgeLeft, 1 DodgeRight, 2 DodgeForward,
    /// else DodgeBack. Without it the stat reads 0 and every dodge goes left (recorded: Phanos' forward dodge), so then the server's does too.</summary>
    public static bool DodgeDirections { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DODGE_DIRECTION") != "0";

    /// <summary>The animation key the client plays for a skill of this kind, given the data's.</summary>
    public static string? PlayedKey(string active, string? animation) => active == "monster_dodge" && !DodgeDirections ? "DodgeLeft" : animation;

    /// <summary>What a skill adds to the hand's maximum attack distance, for the client's range test of an attack (1.0: 0x141d812f0).</summary>
    public const string DistanceBonus = "attack_maximum_action_distance_+";

    /// <summary>Whether every skill's record carries its <see cref="DistanceBonus"/> (env <c>Game_POE2_MONSTER_DISTANCE_BONUS=1</c>). Off: with it
    /// ten monsters never begin one of their slams at a player who stands still (BossReachPoe2Tests).
    /// Without it only the skills whose whole stat set goes out have it, the client walks a monster up to its hand's
    /// distance first, and the server counts the bonus of none but those (<see cref="KnownDistanceBonus"/>).</summary>
    public static bool SendsDistanceBonus { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_DISTANCE_BONUS") == "1";

    /// <summary>The same for the bosses alone, with an attack's own <c>melee_range_+</c> in the hand's distance (env <c>Game_POE2_BOSS_DISTANCE_BONUS</c>, on unless "0").
    /// Recorded once on the official server (27 Dec 2026, 1.0.1): the Miller's slam from 53 cells (his hand 14, the slam 45 more), the Devourer's tail from
    /// up to 76 (46, 50 more). How the client starts them with it was not seen yet.</summary>
    public static bool BossDistance { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_DISTANCE_BONUS") != "0";

    /// <summary>The <see cref="DistanceBonus"/> of a skill as the client has it from the record; 0 when it is not in there.</summary>
    public static int KnownDistanceBonus(IReadOnlyList<(uint Key, int Value)> record) =>
        Poe2SkillStatKeys.ByName.TryGetValue(DistanceBonus, out uint key) ? record.FirstOrDefault(s => s.Key == key).Value : 0;

    /// <summary>How far a WalkEmerge action shows its user from its cell, in world units (read from the skill's stats as the action is made, 1.0.1:
    /// 0x141c78a00).</summary>
    public const string WalkEmergeDistance = "walk_emerge_distance";

    /// <summary>The ActiveSkills kinds of the client's MonsterMortar class (ActionTypes "MonsterMortar", id 0x8af4).</summary>
    public static readonly IReadOnlySet<string> MortarKinds = new HashSet<string>(StringComparer.Ordinal) { "monster_mortar", "monster_mortar_attack" };

    /// <summary><c>skill_fires_projectiles</c> as the client's calculator <c>0x14238fd10</c> makes it from the stat set
    /// (<c>skill_projectiles_are_arrows</c> is virtual, never in a stat set).</summary>
    public static bool FiresProjectiles(IReadOnlyDictionary<string, int>? stats, IReadOnlyCollection<string>? flags) =>
        Has(stats, flags, "base_is_projectile") || Has(stats, flags, "show_number_of_projectiles");

    /// <summary><c>virtual_base_number_of_projectiles</c> as the client's calculator <c>0x142339540</c> makes it.</summary>
    public static int VirtualBaseNumberOfProjectiles(IReadOnlyDictionary<string, int>? stats, IReadOnlyCollection<string>? flags)
    {
        if (!FiresProjectiles(stats, flags)) return 0;
        int b = Value(stats, flags, "base_number_of_projectiles");
        // effective_removed_power_charges_count × the per-charge count + the base; a monster's skill removes none.
        return Value(stats, flags, "lightning_strike_base_number_of_projectiles_per_power_charge") != 0 ? Math.Max(0, b) : Math.Max(1, b);
    }

    /// <summary>Whether geometry skills' records carry their stats (env <c>Game_POE2_GEOMETRY_SKILL_STATS</c>, on unless
    /// "0"; PORTING-POE2.md, "GeometryAttack and GeometrySpell: the record and the shape").</summary>
    public static bool GeometryEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GEOMETRY_SKILL_STATS") != "0";

    /// <summary>Whether a geometry skill's record carries its shape's size (env <c>Game_POE2_GEOMETRY_SIZE_STATS</c>, on unless
    /// "0"; a strip, a circle and a cone were seen with it, no boss yet). The 1.0 client (build 27491293) takes length, radius and width from the record, not from the
    /// row (0x141c36510, 0x141c36200), and without them the distance from the action's start to its aim: the art, which it stretches to
    /// them (0x141c318c0), is drawn that long. Its own builder writes both from the row (0x14229f2d7: +0x30 and +0x34).</summary>
    public static bool GeometrySizes { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GEOMETRY_SIZE_STATS") != "0";

    /// <summary>
    /// The ActiveSkills kinds whose client action finds its row by the record's <c>skill_behaviour_variation</c> (stat
    /// 0x1733) in a Geometry table: ActionTypes 241 "GeometryAttack" / 242 "GeometrySpell" (the Geometry class, creator
    /// 0x14147e330, the row lookup at 0x141999054, GeometryAttack), 297 "GeometryTrigger" (creator 0x1413fbfa0, its lookup
    /// at 0x1413fc0ef), 292 / 293 "GeometryProjectiles(Attack)" and 366 / 367 "GeometryMortars(Attack)". Without the stat
    /// every one of them reads the row whose Id is 0, whatever the skill.
    /// </summary>
    public static readonly IReadOnlySet<string> GeometryKinds = new HashSet<string>(StringComparer.Ordinal)
    {
        "geometry_attack", "geometry_spell", "geometry_spell_channelled", "geometry_attack_channelled", "geometry_trigger",
        "geometry_trigger_attack", "geometry_projectiles_attack", "geometry_projectiles_spell",
        "geometry_projectiles_attack_channelled", "geometry_mortars_spell", "geometry_mortars_attack",
    };

    /// <summary>
    /// <c>total_skill_area_of_effect_+%_including_final</c> as the client's calculator <c>0x1422e7b50</c> (registered at
    /// <c>0x1400a5100</c>) makes it: round((100 + skill_area_of_effect_+%) × max(0, (100 + skill_area_of_effect_+%_final) /
    /// 100) − 100), in single precision, rounded half away from zero. skill_area_of_effect_+% is the virtual sum of
    /// <c>0x1422e5410</c>, which adds <c>base_skill_area_of_effect_+%</c> as it is (<c>0x1422e690a</c>); its other terms are
    /// stats no monster skill's set has.
    /// </summary>
    public static int TotalAreaPercent(IReadOnlyDictionary<string, int>? stats, IReadOnlyCollection<string>? flags)
    {
        float more = MathF.Max(0, (Value(stats, flags, "skill_area_of_effect_+%_final") + 100) / 100f);
        return RoundAway((Value(stats, flags, "base_skill_area_of_effect_+%") + 100) * more - 100);
    }

    /// <summary>
    /// <c>total_skill_area_of_effect_radius_+%_including_final</c>, the Geometry action's area factor (<c>0x14197cec0</c>:
    /// (100 + it) / 100), as the client's calculator <c>0x1422e7c70</c> (registered at <c>0x1400a5160</c>; addresses of build
    /// 26744644, the percent of a skill's radius is <c>0x142738790</c> in 27491293) makes it:
    /// round(isqrt(100 × max(0, 100 + <see cref="TotalAreaPercent"/>)) (<c>0x141979980</c>) × max(0, (100 +
    /// active_skill_area_of_effect_radius_+%_final) / 100) × max(0, (100 + blight_tower_skill_area_of_effect_radius_+%_final)
    /// / 100) − 100).
    /// </summary>
    public static int TotalAreaRadiusPercent(IReadOnlyDictionary<string, int>? stats, IReadOnlyCollection<string>? flags)
    {
        int area = Math.Max(0, TotalAreaPercent(stats, flags) + 100);
        float blight = MathF.Max(0, (Value(stats, flags, "blight_tower_skill_area_of_effect_radius_+%_final") + 100) / 100f);
        float radius = MathF.Max(0, (Value(stats, flags, "active_skill_area_of_effect_radius_+%_final") + 100) / 100f);
        return RoundAway(ISqrt((uint)area * 100) * radius * blight - 100);
    }

    /// <summary>A skill's stats with <paramref name="more"/> added to one of them.</summary>
    public static IReadOnlyDictionary<string, int> Plus(IReadOnlyDictionary<string, int>? stats, string stat, int more) =>
        new Dictionary<string, int>(stats ?? new Dictionary<string, int>()) { [stat] = Value(stats, null, stat) + more };

    /// <summary>A magic or rare monster's skill record with its own modifiers that change the skill's projectiles and area. The client works out
    /// none of a record's stats, so they are the finished ones: <c>number_of_additional_projectiles</c> in the unscaled count of a skill that
    /// fires projectiles, <c>rare_monster_mod_area_of_effect_+%_final</c> (a more of the area, 0x1427372c0) in the total area and its radius.</summary>
    public static IReadOnlyList<(uint Key, int Value)>? WithMonsterModifiers(IReadOnlyList<(uint Key, int Value)>? record, int projectiles, int area)
    {
        if (record is not { Count: > 0 } || projectiles == 0 && area == 0) return record;
        var keys = Poe2SkillStatKeys.ByName;
        var stats = new SortedDictionary<uint, int>();
        foreach (var (key, value) in record) stats.TryAdd(key, value);
        int Of(string name) => keys.TryGetValue(name, out uint key) ? stats.GetValueOrDefault(key) : 0;
        void Set(string name, int value) { if (keys.TryGetValue(name, out uint key)) stats[key] = value; }
        if (projectiles != 0 && AdditionalCount && Of("skill_fires_projectiles") != 0 && !Poe2ProjectileCount.KeepsCount.Any(n => Of(n) != 0))
        {
            Set("unscaled_number_of_additional_projectiles", Of("unscaled_number_of_additional_projectiles") + projectiles);
            if (Of("skill_projectiles_are_arrows") != 0) Set("unscaled_number_of_additional_arrows", Of("unscaled_number_of_additional_arrows") + projectiles);
        }
        if (area != 0)
        {
            const string total = "total_skill_area_of_effect_+%_including_final", radius = "total_skill_area_of_effect_radius_+%_including_final";
            int whole = MoreArea(Of(total), area);
            Set(total, whole);
            Set(radius, RadiusOfArea(whole));
        }
        return [.. stats.Select(s => (s.Key, s.Value))];
    }

    /// <summary>A total area percent with <paramref name="more"/> percent more area.</summary>
    public static int MoreArea(int percent, int more) => RoundAway((percent + 100) * MathF.Max(0, (more + 100) / 100f) - 100);

    /// <summary>The radius percent of a total area percent (+100 % area: isqrt(20000) = 141, so +41 %).</summary>
    public static int RadiusOfArea(int percent) => (int)ISqrt((uint)Math.Max(0, percent + 100) * 100) - 100;

    // 0x141979980 (26744644), 0x141c0f0b0 (27491293): the integer square root (floor).
    static uint ISqrt(uint n)
    {
        uint r = (uint)Math.Sqrt(n);
        while (r * r > n) r--;
        while ((r + 1) * (r + 1) <= n) r++;
        return r;
    }

    // The calculators' rounding: x − ½ below 0, else x + ½, truncated (cvttss2si).
    static int RoundAway(float x) => (int)(x < 0 ? x - 0.5f : x + 0.5f);

    /// <summary>The record stats of a skill (empty unless it fires projectiles, is a mortar or a geometry kind, or when
    /// off). <paramref name="skillId"/>, <paramref name="artVariation"/> and <paramref name="hitEffect"/> are GrantedEffects
    /// +0x9b / +0x9f / +0xa3; <paramref name="mortarVariation"/> is monster-skills.json's mortar row (the skill's
    /// skill_behaviour_variation, else its SkillID), for a file written before "skillId". A geometry skill also carries
    /// <see cref="TotalAreaPercent"/> and <see cref="TotalAreaRadiusPercent"/> when not 0 (its area factor).</summary>
    public static IReadOnlyList<(uint Key, int Value)> For(string active, IReadOnlyDictionary<string, int>? stats,
        IReadOnlyCollection<string>? flags, int skillId = 0, int artVariation = 0, int hitEffect = 0, int? mortarVariation = null,
        IReadOnlyCollection<string>? types = null, GeometryAttackData? shape = null)
    {
        bool fires = FiresProjectiles(stats, flags), shells = Enabled && (fires || MortarKinds.Contains(active));
        bool geometry = GeometryEnabled && GeometryKinds.Contains(active);
        // The client looks for a commanded minion's skill by this flag of its record (0x141c7daa0).
        bool commanded = Enabled && flags?.Contains("is_commandable_skill") == true;
        bool variations = Enabled && VariationStats && (skillId != 0 || artVariation != 0 || hitEffect != 0);
        int bonus = SendsDistanceBonus ? Value(stats, flags, DistanceBonus) : 0;
        int dodge = DodgeDirections && active == "monster_dodge" ? Value(stats, flags, "monster_dodge_direction") : 0;
        int walk = Enabled && active == "walk_emerge" ? Value(stats, flags, WalkEmergeDistance) : 0;
        // The client asks no clear line to the target of a skill whose record carries this (0x141c2ce90): the Crowbell's blow at the shut gate.
        bool noLine = NoLineStat && flags?.Contains(Poe2StartLine.NoLineFlag) == true;
        if (!(shells || geometry || variations || commanded || noLine || bonus != 0 || dodge != 0 || walk != 0)) return [];
        var keys = Poe2SkillStatKeys.ByName;
        var list = new List<(uint Key, int Value)>();
        var seen = new HashSet<uint>();
        void Add(string name, int value)
        {
            if (keys.TryGetValue(name, out uint key) && seen.Add(key)) list.Add((key, value));
        }
        if (shells || commanded)
        {
            foreach (var (name, value) in stats ?? new Dictionary<string, int>()) Add(name, value);
            foreach (string flag in flags ?? []) Add(flag, 1);
        }
        int behaviour = skillId != 0 ? skillId : mortarVariation ?? 0;
        if (behaviour != 0) Add("skill_behaviour_variation", behaviour);
        if (artVariation != 0) Add("skill_art_variation", artVariation);
        if (hitEffect != 0) Add("damage_hit_effect_index", hitEffect);
        if (fires && Enabled)
        {
            Add("skill_fires_projectiles", 1);
            Add("virtual_base_number_of_projectiles", VirtualBaseNumberOfProjectiles(stats, flags));
            if (AdditionalCount && Poe2ProjectileCount.UnscaledAdditionalProjectiles(Poe2ProjectileCount.Stats(stats, flags, types)) is not 0 and var more)
                Add("unscaled_number_of_additional_projectiles", more);
        }
        if (geometry)
        {
            // Only what the Geometry class reads beside its row (the stat set stays off, as for every non-shot skill):
            // its arc stat (0x1419a0090) and its area factor (0x14197cec0) as the client's calculators make it.
            if (Value(stats, flags, "geometry_attack_arc_angle") is int arc and not 0) Add("geometry_attack_arc_angle", arc);
            if (TotalAreaPercent(stats, flags) is int area and not 0) Add("total_skill_area_of_effect_+%_including_final", area);
            if (TotalAreaRadiusPercent(stats, flags) is int radius and not 0) Add("total_skill_area_of_effect_radius_+%_including_final", radius);
            if (GeometrySizes && shape is { Radius: > 0 }) Add("active_skill_base_area_of_effect_radius", shape.Radius);
            if (GeometrySizes && shape is { Width: > 0 }) Add("active_skill_base_secondary_area_of_effect_radius", shape.Width);
        }
        if (bonus != 0) Add(DistanceBonus, bonus);
        if (dodge != 0) Add("monster_dodge_direction", dodge);
        if (noLine) Add(Poe2StartLine.NoLineFlag, 1);
        if (walk != 0) Add(WalkEmergeDistance, walk);
        // One list, each key once, in key order (the record's stats are binary-searched, 0x1426bf120).
        return [.. list.OrderBy(s => s.Key)];
    }

    /// <summary>Whether a monster's skill that needs no clear line says so in its record (env <c>Game_POE2_NO_LINE_STAT=0</c>: not). Seen in our client on 29 Dec 2026: the
    /// Crowbell strikes at his shut gate with it (2 of 2) and stands idle without it (1 of 1, and 6 fights and trials before).</summary>
    public static bool NoLineStat { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_NO_LINE_STAT") != "0";

    /// <summary>Whether a record also carries <c>unscaled_number_of_additional_projectiles</c> (and the player's
    /// projectile gems their count, <see cref="PlayerProjectileStats"/>): env <c>Game_POE2_PROJECTILE_COUNT</c>, on unless
    /// "0".</summary>
    public static bool AdditionalCount { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PROJECTILE_COUNT") != "0";

    /// <summary>What the client walks a player by while it acts (<see cref="Poe2ActionPace"/>), as a stat set names it.</summary>
    public const string WalksWhileActing = "can_perform_skill_while_moving",
        PaceChange = "movement_speed_+%_final_while_performing_action",
        PaceAcceleration = "movement_speed_acceleration_+%_per_second_while_performing_action",
        PaceLocked = "movement_speed_while_performing_action_locked_duration_%",
        PacePenalty = "virtual_movement_speed_penalty_%_while_performing_action";

    // The finals the client multiplies (calculator 0x1426424a0). Left out: a mount and the weapons' ready stance, whose conditions the server does not know.
    private static readonly string[] PenaltyFinals = ["deadeye_movement_speed_penalty_+%_final_while_performing_action",
        "support_mobility_movement_speed_penalty_+%_final_while_performing_action",
        "support_deliberation_movement_speed_penalty_+%_final_while_performing_action",
        GreenSupportsPenalty, "movement_speed_penalty_+%_final_from_rhoa", "skill_movement_speed_penalty_+%_final_from_skill_specific_stat"];

    /// <summary>Gem Studded's, in the player's stats only while the condition holds.</summary>
    public const string GreenSupportsPenalty = "movement_speed_penalty_+%_final_while_performing_action_if_green_support_count_highest";

    /// <summary>The finals of Ready Stance alone (Stats' BelongsActiveSkills ready_stance): its own and those of the weapon in either hand
    /// (local_readied_stance_movement_speed_penalty_+%_final, by its MainHandAlias and OffHandAlias).</summary>
    public const string StancePenaltyMainHand = "main_hand_readied_stance_movement_speed_penalty_+%_final", StancePenaltyOffHand = "off_hand_readied_stance_movement_speed_penalty_+%_final";
    private static readonly string[] StancePenaltyFinals = ["readied_stance_movement_speed_penalty_+%_final", StancePenaltyMainHand, StancePenaltyOffHand];

    /// <summary>What the penalty of the walk during an action is changed by, in percent (the client's calculator of
    /// <see cref="PacePenalty"/>, 0x142641f70): the increases added up, times the finals.</summary>
    /// <param name="stat">The player's and the skill's supports' stats.</param>
    /// <param name="types">The skill's types (ActiveSkillType ids).</param>
    public static int PenaltyChange(Func<string, int> stat, IReadOnlyCollection<string>? types)
    {
        int increases = stat("movement_speed_penalty_+%_while_performing_action");
        foreach (var (type, name) in new[] { ("Spell", "spells"), ("Attack", "attacks"), ("Fire", "fire_skills"), ("Cold", "cold_skills"),
            ("Lightning", "lightning_skills"), ("Chaos", "chaos_skills") })
            if (types?.Contains(type) == true) increases += stat($"movement_speed_penalty_+%_while_performing_{name}");
        bool stance = types?.Contains("ReadiedStance") == true;
        if (stance) increases += stat("movement_speed_penalty_+%_while_performing_ready_stance");
        double factor = Math.Max(0, (100 + increases) / 100.0);
        // is_active_blocking: a raised shield or weapon, whose skill has the type.
        if (types?.Contains("ActiveBlock") == true) factor *= Math.Max(0, (100 + stat("movement_speed_penalty_+%_while_raising_shield")) / 100.0);
        foreach (string name in stance ? [.. PenaltyFinals, .. StancePenaltyFinals] : PenaltyFinals) factor *= Math.Max(0, (100 + stat(name)) / 100.0);
        return (int)Math.Round(factor * 100 - 100, MidpointRounding.AwayFromZero);
    }

    /// <summary>The change of the walk's share during an action, in percent (0x141c21c50): the skill's own with the
    /// penalty's change on it.</summary>
    public static double PaceChangeWith(int change, int penalty) => change * (1 + penalty / 100.0);

    /// <summary>
    /// The stats of a player's skill the client walks by during the action, each when its main stat set has it. The client
    /// reads them from the record only (1.0, build 27491293: 0x141c10820, 0x141c21c50, 0x141c21d20 and 0x142214974 through
    /// 0x141c175b0): without them its share of the walking speed is 1.
    /// </summary>
    /// <param name="stat">The player's and the supports' stats, for <see cref="PacePenalty"/>; null for the skill alone.</param>
    public static IReadOnlyList<(uint Key, int Value)> PlayerPaceStats(Poe2Gems.Effect? effect, Func<string, int>? stat = null)
    {
        if (effect?.Sets is not [var set, ..]) return [];
        var keys = Poe2SkillStatKeys.ByName;
        return [.. new[] { WalksWhileActing, PaceChange, PaceAcceleration, PaceLocked }
            // Not the locked duration on a raised shield: the client would give the speed back once half of the animation has played (0x142222aff
            // on 1.0.1), after about 2 s of holding it. Whether the official record has it is not known.
            .Where(name => keys.ContainsKey(name) && (name != PaceLocked || effect.Id != "ShieldBlockPlayer")).Select(name => (Key: keys[name], Value: Value(set.Stats, set.Flags, name)))
            .Append((Key: keys[PacePenalty], Value: stat is null || Value(set.Stats, set.Flags, PaceChange) == 0 ? 0
                : effect.Id == "ShieldBlockPlayer" && stat(Protocol.Instance.InstanceSessionPoe2.NoRaisedPenalty) != 0 ? -100 : PenaltyChange(stat, effect.Types)))
            .Where(s => s.Value != 0)];
    }

    /// <summary>The stats of a player's gem projectile skill whose fan and count the client reads from the record (the
    /// release, the fan, the count's virtuals): the gem's own values of <see cref="PlayerRecordStatNames"/> and the
    /// virtuals made from them with the supports' additional projectiles (<paramref name="supportAdditional"/>), so the
    /// client's volley fires what the server flies. Empty unless the stat set fires projectiles, or when off.</summary>
    public static IReadOnlyList<(uint Key, int Value)> PlayerProjectileStats(IReadOnlyDictionary<string, int>? stats,
        IReadOnlyCollection<string>? flags, IReadOnlyCollection<string>? types, int supportAdditional, int extraChance = 0, bool dualWielding = false)
    {
        if (!Enabled || !AdditionalCount || !FiresProjectiles(stats, flags)) return [];
        var extra = new Dictionary<string, int> { ["number_of_additional_projectiles"] = supportAdditional, [Poe2PassiveStats.DualWielding] = dualWielding ? 1 : 0 };
        var view = Poe2ProjectileCount.RecordView(Poe2ProjectileCount.Stats(stats, flags, types, extra), innateMinimum: false);
        var keys = Poe2SkillStatKeys.ByName;
        var list = new List<(uint Key, int Value)>();
        foreach (string name in PlayerRecordStatNames)
            if (view(name) is not 0 and var v && keys.TryGetValue(name, out uint key)) list.Add((key, v));
        list.AddRange(ArrowArt(stats, flags, types));
        // The client rolls the extra projectile itself from this (Poe2ProjectileCount.RolledExtra).
        if (extraChance > 0 && keys.TryGetValue(Poe2ProjectileCount.ExtraChanceStat, out uint chance)) list.Add((chance, extraChance));
        return list;
    }

    /// <summary>
    /// The area stats of a player's gem whose client action draws itself from them, from the record only. Unearth's
    /// (ActionTypes BoneCone, 0x141dbdd40 on the 1.0.1 exe): the cone is bone_cone_angle / 360 of a circle (0x141dbdf1a), as
    /// long as active_skill_area_of_effect_radius (0x42b7, read by 0x141c22980 with no fallback to the base stat) and as fast
    /// as unearth_base_cone_speed_multiplier / 100 over total / base radius. Without them all three are 0, and no spikes
    /// were drawn (live 2026-12-25). Contagion's radius likewise. Keys by Stats.datc64 of 1.0.1; other builds are not
    /// checked and get none.
    /// </summary>
    public static IReadOnlyList<(uint Key, int Value)> PlayerAreaStats(string effectId, IReadOnlyDictionary<string, int> stats, double radiusMore)
    {
        if (effectId is not ("UnearthPlayer" or "ContagionPlayer")) return [];
        var list = new List<(uint Key, int Value)>();
        void Add(uint key, int value) { if (value != 0) list.Add((key, value)); }
        int radius = Value(stats, null, "active_skill_base_area_of_effect_radius");
        Add(BaseAreaRadiusStat, radius);
        Add(AreaRadiusStat, RoundAway((float)(radius * radiusMore)));
        Add(BoneConeAngleStat, Value(stats, null, "bone_cone_angle"));
        Add(UnearthConeSpeedStat, Value(stats, null, "unearth_base_cone_speed_multiplier"));
        return list;
    }

    /// <summary>active_skill_base_area_of_effect_radius, active_skill_area_of_effect_radius (the virtual total),
    /// bone_cone_angle and unearth_base_cone_speed_multiplier on 1.0.1.</summary>
    public const uint BaseAreaRadiusStat = 0x42b6, AreaRadiusStat = 0x42b7, BoneConeAngleStat = 0x461f, UnearthConeSpeedStat = 0x471b;

    /// <summary>What a player's projectile record carries (each when not 0): the count's virtuals and inputs
    /// (0x141b1b390), the release's flags and offsets (0x141b19860 / 0x141b19bd0) and the fan's (0x141b29270 → 0x141b359d0).</summary>
    public static readonly IReadOnlyList<string> PlayerRecordStatNames =
    [
        "skill_fires_projectiles", "virtual_base_number_of_projectiles", "unscaled_number_of_additional_projectiles",
        "combined_projectile_count_+permyriad_final", "number_of_projectiles_override", "number_of_projectiles_does_not_get_modified", "modifiers_to_projectile_count_do_not_apply",
        "projectile_uses_contact_position", "projectile_uses_contact_direction", "maintain_projectile_direction_when_using_contact_position",
        // The release pulls the start back to a monster nearer than the bow (Poe2Projectiles.Fire): without the flag the
        // client's arrow began behind a monster standing at the player while the server's struck it.
        "check_for_targets_between_initiator_and_projectile_source",
        "projectiles_not_offset", "projectile_firing_forward_distance_override", "minimum_projectile_target_distance_+",
        "total_projectile_spread_angle_override", "multiple_projectiles_projectile_spread_+%", "fixed_projectile_spread",
        "projectile_remove_default_spread", "minimum_per_projectile_spread_angle_degrees", "reverse_projectile_spread",
    ];

    /// <summary>
    /// The set's flags by which the client finds the arrow's art (1.0, build 27491293: 0x141d0f980, a row of
    /// ArrowSpearOverride). It reads them from the skill's record; without them it finds nothing. Lightning Arrow's action
    /// (0x141cf3aa0) goes on without the art, Tornado Shot's contact (0x141c966b0) reads through the null and the client
    /// ends (0x141c96777, live 2026-12-24). Toxic Growth, Explosive Spear and Storm Lance read through it too; the other
    /// callers check. A spear's art needs its type's flag stat (ActiveSkillType Spear: <see cref="SpearSkill"/>).
    /// </summary>
    public static readonly IReadOnlyList<string> ArrowArtStats = ["has_modular_projectiles_enabled", "skill_can_fire_arrows"];

    public const string SpearSkill = "skill_is_spear_skill";

    /// <summary>What the client's actions divide by without a check, so a record without them ends the client: Temper
    /// Weapon's (0x1417015ef) and Thrashing Vines' (0x1417473e5), the only two in the code of the player skills'
    /// actions.</summary>
    public static readonly IReadOnlyList<string> DivisorStats = ["imbue_weapon_max_exerts", "awakened_forest_spawn_vines_per_X%_cast_time"];

    /// <summary>Whether a player's skill's record carries what its action class reads (<see cref="ActionStats"/>): env
    /// <c>Game_POE2_ACTION_STATS</c>, on unless "0".</summary>
    public static bool ActionStatsEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ACTION_STATS") != "0";

    /// <summary>With them what it reads in methods that many action classes share (how far it knocks back, how long a channel starts and
    /// ends, the dash of a melee attack): env Game_POE2_SHARED_ACTION_STATS=0 leaves these out.</summary>
    public static bool SharedActionStatsEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SHARED_ACTION_STATS") != "0";

    /// <summary>
    /// What the action of Spearfield and Bonespear Field reads beside its area (client keys), which the generated table lacks: how many
    /// spears a use makes (0x141e8cd00 on build 27643583: a seventh of it, rounded up, in each ring), how many stay (0x141e8da30: at 0 the client
    /// keeps the newest), how long one lasts (0x141ee0510: at 0 it never ends) and its own radius. Without the first the client drew no spear, live 2026-12-28.
    /// A spear is a clone with the second set, which ignores the spacing: its list says 0 spears (<see cref="Poe2FurtherSetStats"/>), or each would lay its own.
    /// </summary>
    private static readonly (string Name, uint Key)[] SpearStats =
    [
        ("spear_wall_num_spears", 0x44eb), ("spear_wall_maximum_active_spears", 0x3389), ("bonespear_field_maximum_active_spears", 0x338a),
        ("skill_effect_duration", 0x160), ("active_skill_base_secondary_area_of_effect_radius", 0x42b9), ("active_skill_secondary_area_of_effect_radius", 0x42ba),
    ];

    /// <summary>
    /// What the skill's action class reads (<see cref="Poe2ActionStatReads100"/>): the main set's own stats and flags, and the
    /// finals of them as the client's calculators make them: the radii (0x142738930), the durations (0x14272e9a0, 0x14272ef40),
    /// the longest wall (0x14277c4d0), the fuse, the most stages (0x1427cd070-0x1427cd350: at least 1), the limits (0x142761a50:
    /// (base + virtual_total_limit_+) x 2 with skill_has_double_limit), a totem's range (0x14276bb30), a cascade's length
    /// (0x1427f73d0) and the hands' dash (0x142801680, 0x1428017f0, without what bare hands add),
    /// what the skill's projectiles never do (0x1427902b0, 0x142790be0) and whether it can ambush (0x142739350).
    /// Of a limit's terms only the supports' are known here, as in the server's own limits; a player's further totems are not. The client works none of them out from the record: Flame Wall without its duration and
    /// length drew no wall, live 2026-12-25.
    /// </summary>
    /// <param name="own">The main set's stats at the gem's level.</param>
    /// <param name="stat">Those and the supports', added up.</param>
    /// <param name="area">The supports' factor of a radius.</param>
    /// <param name="lasts">The supports' factor of a duration.</param>
    /// <param name="limitAdded">The supports' base_limit_+.</param>
    public static IEnumerable<(uint Key, int Value)> ActionStats(Poe2Gems.Effect effect, IReadOnlyDictionary<string, int> own, Func<string, int> stat, double area, double lasts, int limitAdded = 0)
    {
        if (!ActionStatsEnabled) yield break;
        IEnumerable<string> names = Poe2ActionStatReads100.ByEffect.GetValueOrDefault(effect.Id) ?? [];
        if (SharedActionStatsEnabled) names = names.Concat(Poe2ActionStatReads100.SharedByEffect.GetValueOrDefault(effect.Id) ?? []);
        // The maximum distance most attack classes share reads it (0x141d812f0); the table has it only where a class' own code does. Without it
        // the client walked Stampede up to the mace's 13 cells instead of 58 (lab part blow16b).
        if (effect.Is("Attack") && own.ContainsKey(DistanceBonus) && !names.Contains(DistanceBonus)) names = names.Append(DistanceBonus);
        // Read on the 1.0.1 exe alone: how long a turn takes with the shield up.
        if (effect.Id == "ShieldBlockPlayer") names = names.Append("active_skill_override_turn_duration_ms");
        var flags = effect.Sets is [var set, ..] ? set.Flags : [];
        foreach (string name in names)
            if (Final(name, own, flags, stat, area, lasts, limitAdded) is not 0 and var value) yield return (Poe2ActionStatReads100.Keys[name], value);
        var sent = new HashSet<uint>();
        foreach (string name in Poe2ActionFinals101.ByEffect.GetValueOrDefault(effect.Id) ?? [])
            if (Final(name, own, flags, stat, area, lasts, limitAdded) is not 0 and var value && sent.Add(Poe2ActionFinals101.Keys[name])) yield return (Poe2ActionFinals101.Keys[name], value);
        foreach (var (of, key) in Limits)
            if (own.ContainsKey($"base_number_of_{of}_allowed") && Final($"number_of_{of}_allowed", own, flags, stat, area, lasts, limitAdded) is not 0 and var most)
                yield return (key, most);
        if (!own.ContainsKey("spear_wall_cm_per_spear")) yield break;
        foreach (var (name, key) in SpearStats)      // (their number is in the table above too: each goes out once)
            if (Final(name, own, flags, stat, area, lasts, limitAdded) is not 0 and var value && sent.Add(key)) yield return (key, value);
    }

    // The most a skill may have of what it makes: number_of_X_allowed, which the client's calculator makes of base_number_of_X_allowed, by its key. An action's start check reads it (Raise Zombie 0x141d99a60 on 27643583): at 0 the client drops the action the server starts,
    // and the player stands still while the zombie rises. The other limits are in the tables above.
    private static readonly (string Of, uint Key)[] Limits =
    [
        ("anvils", 0x47e7), ("arrow_rains", 0x4f9e), ("bone_offerings", 0x47ee), ("earthquakes", 0x4db9), ("frozen_locus", 0x4d86),
        ("grim_pillars", 0x6712), ("husks", 0x71d2), ("living_lightning", 0x574c), ("overcharged_spears", 0x5149),
        ("pain_offerings", 0x47ef), ("power_offerings", 0x47f3), ("raging_spirits", 0x813), ("remote_spear_mines", 0x50ca),
        ("runic_aftershocks", 0x6746), ("shield_walls", 0x4d7b), ("sigil_of_power", 0x495e), ("skeletal_constructs", 0x47f4),
        ("spirits_of_solerai", 0x6e4d), ("tornado_shots", 0x4c9b), ("wardbound_minions", 0x67e5), ("zombies", 0x2ef),
    ];

    /// <summary>The skills' limits the record tells (<see cref="ActionStats"/>), by the stat of the gem's data.</summary>
    internal static IEnumerable<(string Base, uint Key)> LimitKeys => Limits.Select(l => ($"base_number_of_{l.Of}_allowed", l.Key));

    /// <summary>Whether a grenade's record says when it goes off (<c>grenade_fuse_duration</c>): env <c>Game_POE2_GRENADE_FUSE</c>, on
    /// unless "0". The client's action takes the fuse from it (0x141d3f800); without one its grenade bursts where its flight ends.</summary>
    public static bool GrenadeFuse { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GRENADE_FUSE") != "0";

    /// <summary>Whether a grenade's record says that it is one and bounces: env <c>Game_POE2_GRENADE_BOUNCE</c>, on unless "0".</summary>
    public static bool GrenadeBounce { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GRENADE_BOUNCE") != "0";

    /// <summary>What the client's projectile asks of a grenade's record at each touch (1.0.1: 0x141d13d80, 0x141d162c0): whether it is a
    /// grenade, whether it always bounces, and whether a support keeps it from bouncing off the ground. Without
    /// ballistic_projectiles_always_bounce the first touch ends it: filmed, the client burst it 0.1 to 0.2 s after it came down, 2.5 s before the
    /// server's hit. None for a grenade that is refused (<see cref="Protocol.Instance.InstanceSessionPoe2.HangRefused"/>), as with the fuse.</summary>
    public static IEnumerable<(uint Key, int Value)> GrenadeFlight(Poe2Gems.Effect effect, Func<string, int> ofSupports)
    {
        if (!GrenadeBounce || !effect.Is("Grenade")
            || Protocol.Instance.InstanceSessionPoe2.HangRefused(effect.Id, Protocol.Instance.InstanceSessionPoe2.UntriedDefault, Poe2FurtherSetStats.Enabled)) yield break;
        yield return (0x4c11u, 1);                                                                       // skill_is_grenade_skill
        if (effect.FlagsOf(0).Contains("ballistic_projectiles_always_bounce")) yield return (0x4550u, 1);
        if (ofSupports("grenade_skill_does_not_bounce_off_ground") != 0) yield return (0x5018u, 1);
    }

    /// <summary>A stat of a stat set as the record has it: the final the client's calculator makes of the set's
    /// (<see cref="ActionStats"/>), or the set's own value.</summary>
    public static int Final(string name, IReadOnlyDictionary<string, int> own, IReadOnlyCollection<string> flags, Func<string, int> stat, double area, double lasts, int limitAdded)
    {
        static int Whole(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
        int Stages(string most) => own.GetValueOrDefault(most) is not 0 and var n ? Math.Max(1, n - stat("skill_X_fewer_maximum_stages")) : 0;
        int Limit(string most) => own.GetValueOrDefault(most) is not 0 and var n ? (n + limitAdded) * (stat("skill_has_double_limit") != 0 ? 2 : 1) : 0;
        return name switch
        {
            "active_skill_area_of_effect_radius" => Protocol.Instance.SkillModifiers.Radius(own.GetValueOrDefault("active_skill_base_area_of_effect_radius"), area),
            "active_skill_secondary_area_of_effect_radius" => Protocol.Instance.SkillModifiers.Radius(own.GetValueOrDefault("active_skill_base_secondary_area_of_effect_radius"), area),
            "active_skill_tertiary_area_of_effect_radius" => Protocol.Instance.SkillModifiers.Radius(own.GetValueOrDefault("active_skill_base_tertiary_area_of_effect_radius"), area),
            "skill_effect_duration" or "buff_effect_duration" or "skill_ground_effect_duration" => Whole(own.GetValueOrDefault("base_skill_effect_duration") * lasts),
            "virtual_wall_maximum_length" => Whole(own.GetValueOrDefault("wall_maximum_length") * Math.Max(0, 100 + stat("wall_maximum_length_+%")) / 100.0),
            "virtual_blade_vortex_maximum_number_of_hits_per_blade" => own.GetValueOrDefault("blade_vortex_maximum_number_of_hits_per_blade"),
            "skill_detonation_time" or "grenade_fuse_duration" => DetonationMs(stat),
            "virtual_projectiles_nova" => Flag("projectiles_nova"),
            "virtual_projectiles_cannot_fork" => Flag("projectiles_cannot_fork"),
            "virtual_projectiles_cannot_chain" => Flag("base_projectiles_cannot_chain"),
            "virtual_projectiles_cannot_pierce" => Flag("cannot_pierce"),
            "virtual_always_pierce" => Flag("always_pierce"),
            // 0x14280e1f0 on build 27643583, in whole numbers; none for a set without the spacing.
            "spear_wall_num_spears" => own.GetValueOrDefault("spear_wall_cm_per_spear") is > 0 and var cm
                ? Protocol.Instance.SkillModifiers.Radius(own.GetValueOrDefault("active_skill_base_area_of_effect_radius"), area) * 10 / cm : 0,
            "spear_wall_maximum_active_spears" or "bonespear_field_maximum_active_spears" => Limit(name),
            "galvanic_field_beam_delay_ms" => (int)(own.GetValueOrDefault("base_galvanic_field_beam_delay_ms") / (1 + stat("galvanic_field_beam_frequency_+%") / 100f)),
            "virtual_galvanic_field_maximum_number_of_spheres" => Limit("galvanic_field_maximum_number_of_spheres"),   // 0x142760bb0
            "solar_orb_pulse_frequency_ms" => own.GetValueOrDefault("solar_orb_base_pulse_frequency_ms"),
            "virtual_detonating_arrow_max_number_of_stages" => Stages("detonating_arrow_max_number_of_stages"),
            "secondary_skill_effect_duration" => Whole(own.GetValueOrDefault("base_secondary_skill_effect_duration") * lasts),
            "virtual_flameblast_maximum_stages" => Stages("flameblast_maximum_stages"),
            "virtual_incinerate_maximum_stages" => Stages("incinerate_maximum_stages"),
            "virtual_sandstorm_waltz_max_stages" => Stages("sandstorm_waltz_max_stages"),
            "virtual_sandstorm_swipe_max_stages" => Stages("sandstorm_swipe_max_stages"),
            // Without it the client's most is 0 and Supercharged Slam ends its channel as it starts: it slammed 1.2 s before the server (lab 2026-12-27).
            "virtual_channelled_slam_max_stages" => Math.Max(1, stat("channelled_slam_max_stages") + stat("channelled_slam_max_stages_from_quality") - stat("skill_X_fewer_maximum_stages")),
            "virtual_number_of_tornados_allowed" => Limit("number_of_tornados_allowed"),
            // Without its limit in the record the client keeps one: each new one ends the last (0x142225b10).
            "virtual_spike_slam_max_spikes" => Limit("spike_slam_max_spikes"),
            "virtual_firestorm_max_number_of_storms" => Limit("firestorm_max_number_of_storms"),
            "virtual_icestorm_max_number_of_storms" => Limit("icestorm_max_number_of_storms"),
            "living_bomb_number_of_bombs_allowed" => Limit("living_bomb_base_number_of_bombs_allowed"),
            "number_of_ice_volcanos_allowed" => Limit("base_number_of_ice_volcanos_allowed"),
            "volcanic_fissure_maximum_number_of_fissures" => Limit("volcanic_fissure_base_maximum_number_of_fissures"),
            "fury_of_the_mountain_maximum_number_of_fissures" => Limit("fury_of_the_mountain_base_maximum_number_of_fissures"),
            "forge_hammer_maximum_number_of_fissures" => Limit("forge_hammer_base_maximum_number_of_fissures"),
            "virtual_ritual_of_power_maximum_number_of_rituals" => Limit("ritual_of_power_maximum_number_of_rituals"),
            "virtual_lightning_storm_max_number_of_storms" => Limit("lightning_storm_max_number_of_storms"),
            "virtual_batstorm_maximum_number_of_storms_allowed" => Limit("batstorm_maximum_number_of_storms_allowed"),
            "number_of_entangle_roots_allowed" => Limit("base_number_of_entangle_roots_allowed"),
            "number_of_awakened_forests_allowed" => Limit("base_number_of_awakened_forests_allowed"),
            "volcano_number_of_geysers_allowed" => Limit("volcano_base_number_of_geysers_allowed"),
            // How many mushrooms the client lays (0x141cfe5b0 on 1.0.1): without it none.
            "virtual_fungal_terrain_number_of_mushrooms_per_use" => Limit("fungal_terrain_number_of_mushrooms_per_use"),
            "number_of_allowed_bone_storm_projectiles" => stat("base_number_of_allowed_bone_storm_projectiles"),
            "virtual_vine_arrow_pod_limit" => Limit("number_of_vine_arrow_pod_allowed"),
            "virtual_geyser_limit" => Limit("geyser_base_limit"),
            "unleash_the_elements_trigger_frequency_ms" => (int)(own.GetValueOrDefault("unleash_the_elements_base_trigger_frequency_ms") / (1 + stat("unleash_the_elements_trigger_frequency_+%") / 100f)),
            "number_of_totems_allowed" when own.GetValueOrDefault("non_modifiable_totem_limit") is not 0 and var fixedMost => fixedMost,
            "number_of_totems_allowed" => stat("number_of_totems_allowed_is_1") != 0 ? 1 : Math.Max(1, Limit("base_number_of_totems_allowed")),
            "skill_summons_totems" => 1,
            _ when name.StartsWith("number_of_") && name.EndsWith("_allowed") && own.ContainsKey("base_" + name) => (stat("base_" + name) + limitAdded) * (stat("skill_has_double_limit") != 0 ? 2 : 1),
            "totem_range" => Whole(own.GetValueOrDefault("base_totem_range") * Math.Max(0, 100 + stat("totem_range_+%")) / 100.0),
            "cascade_attack_total_distance" => own.GetValueOrDefault("cascade_attack_base_total_distance"),
            // 0x1427eda70, with the type's skill_empowers_other_skills. At 0 the client's empowerment ends as it is made, and
            // Echoing Strikes' and Barrage's then read a null pointer (0x141cab309, live 2026-12-25; 0x1416e2729).
            "virtual_base_number_of_empowers_given_by_this_skill" => 1 + stat("support_empowers_x_additional_other_skills"),
            "virtual_main_hand_melee_dash_range" or "virtual_off_hand_melee_dash_range" => own.GetValueOrDefault("base_melee_dash_range"),
            "skill_can_ambush" => flags.Contains("base_skill_can_ambush") ? 1 : 0,
            _ => own.TryGetValue(name, out int v) ? v : flags.Contains(name) ? 1 : 0,
        };
        int Flag(string of) => flags.Contains(of) || stat(of) != 0 ? 1 : 0;
    }

    /// <summary>
    /// A player's skill's variation stats, each when not 0, as every monster skill's record has them (<see cref="For"/>).
    /// Without skill_art_variation 4 ("Default") the client's Ice Nova took art 0 ("UNUSED"), fell back to 1 ("Water") and
    /// asked it for the animation "frostnova" (0x1416e1fbd): its light stayed on the ground, live 2026-12-25.
    /// </summary>
    public static IEnumerable<(uint Key, int Value)> PlayerVariations(Poe2Gems.Effect effect)
    {
        if (!Enabled || !VariationStats) yield break;
        var keys = Poe2SkillStatKeys.ByName;
        foreach (var (name, value) in new[] { ("skill_behaviour_variation", effect.Variations.Behaviour), ("skill_art_variation", effect.Variations.Art),
            ("damage_hit_effect_index", effect.Variations.HitEffect) })
            if (value != 0 && keys.TryGetValue(name, out uint key)) yield return (key, value);
    }

    /// <summary>1.0 stat keys: skill_detonation_time, virtual_maximum_number_of_frost_bombs, active_skill_area_of_effect_radius.</summary>
    public static uint DetonationTimeStat => 0x54a6u;
    public static uint FrostBombLimitStat => 0x5c6fu;
    public static uint FrostBombRadiusStat => 0x42b7u;

    /// <summary>skill_detonation_time as the client's calculator 0x142822330 makes it, for a skill that is neither a melee
    /// nor a fragment skill (combined_skill_detonation_time_+%, 0x1428221e0, has two more increases for those).</summary>
    /// <param name="stat">The stats of the skill and of its supports, added up.</param>
    public static int DetonationMs(Func<string, int> stat) =>
        (int)(stat("base_skill_detonation_time") * Math.Max(0, (100 + stat("skill_detonation_time_+%")) / 100f)
            * Math.Max(0, (100 + stat("support_fast_forward_detonation_time_+%_final")) / 100f) + 0.5f);

    /// <summary>
    /// What Frost Bomb's action reads from the record (1.0, build 27491293): the bomb lays out its pulses over
    /// skill_detonation_time (0x141cecad0: at 0 s, then 0.2 s x 1.1^n apart), then takes one off the list without a look whether
    /// there is any (0x141cece81). Without the time the list is empty, its count goes to -1 and the next frame reads through a
    /// null (0x14172d5c9): the client ends, live 2026-12-25. With them the bomb limit (0x141cec752, 0x1427fbc60: a new bomb ends the
    /// oldest past it) and the radius its art is scaled to (0x14172dcc7).
    /// </summary>
    /// <param name="stat">The stats of the skill and of its supports, added up.</param>
    /// <param name="radius">The radius with the supports' area.</param>
    public static IReadOnlyList<(uint Key, int Value)> FrostBomb(string effect, Func<string, int> stat, int radius, int limitAdded = 0)
    {
        if (effect != "FrostBombPlayer") return [];
        int limit = FrostBombLimit(stat, limitAdded);
        return [.. new[] { (FrostBombRadiusStat, radius), (DetonationTimeStat, DetonationMs(stat)), (FrostBombLimitStat, limit) }.Where(s => s.Item2 != 0)];
    }

    /// <summary>virtual_maximum_number_of_frost_bombs (0x1427fbc60), <paramref name="limitAdded"/> its virtual_total_limit_+; 0 for a skill that has none.</summary>
    /// <param name="stat">The stats of the skill and of its supports, added up.</param>
    /// <param name="limitAdded">virtual_total_limit_+.</param>
    public static int FrostBombLimit(Func<string, int> stat, int limitAdded = 0) => stat("base_maximum_number_of_frost_bombs") is not 0 and var limit
        ? (limit + limitAdded + stat("maximum_number_of_orbs_+")) * (stat("skill_has_double_limit") != 0 ? 2 : 1) : 0;

    /// <summary>The <see cref="DivisorStats"/> a skill has, for its record.</summary>
    public static IEnumerable<(uint Key, int Value)> Divisors(IReadOnlyDictionary<string, int>? stats)
    {
        foreach (string name in DivisorStats)
            if (Value(stats, null, name) is not 0 and var by && Poe2SkillStatKeys.ByName.TryGetValue(name, out uint key)) yield return (key, by);
    }

    /// <summary>The <see cref="ArrowArtStats"/> a set has and its types' part of them, for the record of a gem's skill or
    /// a weapon's own attack.</summary>
    public static IEnumerable<(uint Key, int Value)> ArrowArt(IReadOnlyDictionary<string, int>? stats, IReadOnlyCollection<string>? flags,
        IReadOnlyCollection<string>? types)
    {
        if (Value(stats, flags, ArrowArtStats[0]) != 0 && types?.Contains("Spear") == true) yield return (Poe2SkillStatKeys.ByName[SpearSkill], 1);
        foreach (string name in ArrowArtStats)
            if (Value(stats, flags, name) is not 0 and var on && Poe2SkillStatKeys.ByName.TryGetValue(name, out uint key)) yield return (key, on);
    }

    /// <summary>Whether a sustained orb's record carries the stats its client action runs on (<see cref="Orb"/>), and the
    /// server's orb follows the same rules: env <c>Game_POE2_ORB_SKILL_STATS</c>, on unless "0" (the record without them and
    /// the earlier orb, as before 2026-12-09).</summary>
    public static bool OrbEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ORB_SKILL_STATS") != "0";

    /// <summary>The ActiveSkills kinds of the two sustained orbs: <c>orb_of_storms</c> (ActiveSkills row 218, ActionTypes 161
    /// "StormCloud", id 0x2959) and <c>solar_orb</c> (row 740, ActionTypes 587 "SolarOrb", id 0x5230).</summary>
    public const string StormCloudKind = "orb_of_storms", SolarOrbKind = "solar_orb";

    /// <summary><c>cast_speed_+%_for_scaling_and_display</c> as the client's calculator <c>0x1422c8160</c> (registered at
    /// <c>0x14009cfc0</c>) makes it: max(−99, round((100 + combined_cast_speed_+%) × max(0, (100 +
    /// combined_cast_speed_+%_final) / 100) − 100)), in single precision, rounded half away from zero.</summary>
    public static int CastSpeedForScaling(int increase, int final)
    {
        float more = MathF.Max(0, (final + 100) / 100f);
        return Math.Max(-99, RoundAway((increase + 100) * more - 100));
    }

    /// <summary><c>orb_of_storms_bolt_frequency_ms</c> as the client's calculator <c>0x142365dd0</c> (registered at
    /// <c>0x1400c7730</c>) makes it: orb_of_storms_base_bolt_frequency_ms / (cast_speed_+%_for_scaling_and_display / 100 + 1),
    /// in single precision, truncated. So the orb strikes faster with cast speed.</summary>
    public static int OrbOfStormsBoltFrequencyMs(int baseMs, int castSpeedForScaling)
    {
        float speed = castSpeedForScaling / 100f + 1f, ms = baseMs / speed;
        return (int)ms;
    }

    /// <summary><c>orb_of_storms_maximum_number_of_orbs</c> / <c>solar_orb_maximum_number_of_orbs</c> as the client's
    /// calculators <c>0x14239c370</c> / <c>0x14239c210</c> make them: 0 without the base, else max(0, (base +
    /// virtual_total_limit_+ + maximum_number_of_orbs_+) × (skill_has_double_limit ? 2 : 1)), truncated. The limit's
    /// terms (<c>0x14230b0c0</c>) are in <paramref name="limitAdded"/>.</summary>
    public static int MaximumOrbs(int baseCount, int limitAdded, bool doubled = false) =>
        baseCount == 0 ? 0 : Math.Max(0, (baseCount + limitAdded) * (doubled ? 2 : 1));

    /// <summary><c>active_skill_area_of_effect_radius</c> / <c>active_skill_secondary_area_of_effect_radius</c> as the
    /// client's calculators <c>0x1422e7e20</c> / <c>0x1422e7fa0</c> make them: the base when it is 0, else max(0, (base +
    /// active_skill_base_radius_+) × max(0, (100 + total_skill_area_of_effect_radius_+%_including_final) / 100)), in single
    /// precision, truncated (the server has no active_skill_base_radius_+).</summary>
    public static int AreaRadius(int baseRadius, int totalRadiusPercent)
    {
        if (baseRadius == 0) return 0;
        float x = baseRadius * MathF.Max(0, (totalRadiusPercent + 100) / 100f);
        return x > 0 ? (int)x : 0;
    }

    /// <summary>
    /// A sustained orb as the client's action runs it, from the gem's stat set and the server's modifiers (null for
    /// another skill, without a duration or a period, or when off). Steam build 26744644, static.
    /// <para>
    /// The 0x1c8 starts the cast; at its contact event the client clones the action (<c>+0x7a0</c>), puts the clone in the
    /// Actor's list <c>+0x270</c> (<c>0x141987cd0</c>) and runs it there every frame (<c>0x141e5259c</c>) until it ends
    /// itself: no server message draws, strikes or ends the orb. Every number comes from the action's stats, which are
    /// the skill record's (see the class summary), so a record without them is an orb without a duration, a hit count, a
    /// limit or a radius.
    /// </para>
    /// <para>
    /// StormCloud (class vtable <c>0x143258ee0</c> over <c>0x14341abd8</c>). The constructor <c>0x141a03c60</c> reads
    /// <c>orb_of_storms_maximum_number_of_hits</c> (hits <c>+0x450</c>, capped when above 0) and <c>skill_effect_duration</c>
    /// / 1000 (<c>+0x458</c>, timed when above 0). The release <c>0x141a04120</c> moves a target nearer than the secondary
    /// radius × <c>orb_of_storms_minimum_placement_range_%</c> / 100 out to that distance (<see cref="StormCloudPlacement"/>);
    /// the action's range <c>0x141a040a0</c> is the secondary radius × <c>orb_of_storms_maximum_placement_range_%</c> / 100.
    /// The start <c>0x141a04830</c> takes the bolt's chain count (<c>0x141a45f50</c>:
    /// <c>unscaled_number_of_chains_for_beams_from_modifiers</c>, with <c>combined_chain_count_+%_final</c>), draws the orb
    /// scaled by <c>active_skill_area_of_effect_radius</c> (<c>0x1414b46a0</c>) and applies the limit <c>0x141a057f0</c>: while
    /// this orb and the Actor's other deployed ones are more than <c>orb_of_storms_maximum_number_of_orbs</c>, the others
    /// end in list order. The tick <c>0x141a04ad0</c>: the orb ends when its caster is further than 4 × the secondary radius
    /// (cells, <c>0x141a04b8d</c>), when its duration has run out or its hits are used up; the bolt timer starts at 0 and
    /// each time it falls below 0 gains <c>orb_of_storms_bolt_frequency_ms</c> / 1000 and fires (<c>0x141a04cf0</c>), so
    /// the first bolt comes on the first frame. A bolt strikes a monster within the radius of the orb (<c>0x141a06960</c>,
    /// a query in cells) and chains from it (<c>0x141a05540</c>, <c>arc_chain_distance</c>); with or without a target it
    /// takes one of the hits and the orb ends at 0.
    /// </para>
    /// <para>
    /// SolarOrb (class vtable <c>0x14325b070</c>, built by the factory <c>0x141404d20</c>, which reads
    /// <c>skill_effect_duration</c> / 1000 into <c>+0x428</c> and <c>solar_orb_pulse_frequency_ms</c> / 1000 into <c>+0x42c</c>).
    /// The tick <c>0x1414aed70</c> counts the time up (<c>+0x424</c>): at each next pulse time it pulses (<c>+0x818</c>) and
    /// adds the frequency, and at the duration it ends, so the first pulse comes one period in. Its limit
    /// <c>0x141af9980</c> reads <c>solar_orb_maximum_number_of_orbs</c>. Its release, radius and drawing are not read yet.
    /// </para>
    /// </summary>
    /// <param name="active">The gem effect's ActiveSkills Id.</param>
    /// <param name="durationMs">The server's duration of the skill (base_skill_effect_duration with the supports').</param>
    /// <param name="totalRadiusPercent"><see cref="TotalAreaRadiusPercent"/> of the server's area modifiers.</param>
    /// <param name="castSpeed"><see cref="CastSpeedForScaling"/> of the record's cast speed stats.</param>
    public static Poe2Orb? Orb(string? active, IReadOnlyDictionary<string, int>? stats, int durationMs, int totalRadiusPercent,
        int castSpeed, int limitAdded, bool doubled = false)
    {
        if (!OrbEnabled || stats is null || durationMs <= 0) return null;
        int Stat(string name) => stats.GetValueOrDefault(name);
        int radius = AreaRadius(Stat("active_skill_base_area_of_effect_radius"), totalRadiusPercent);
        if (active == StormCloudKind && OrbOfStormsBoltFrequencyMs(Stat("orb_of_storms_base_bolt_frequency_ms"), castSpeed) is > 0 and var period)
            return new(true, durationMs, period,
                Stat("orb_of_storms_maximum_number_of_hits"), MaximumOrbs(Stat("orb_of_storms_base_maximum_number_of_orbs"), limitAdded, doubled),
                radius, AreaRadius(Stat("active_skill_base_secondary_area_of_effect_radius"), totalRadiusPercent),
                Stat("orb_of_storms_minimum_placement_range_%"), Stat("orb_of_storms_maximum_placement_range_%"),
                Stat("arc_chain_distance"), Stat("number_of_chains"));
        // solar_orb_pulse_frequency_ms is its base (calculator 0x14239bf80).
        if (active == SolarOrbKind && Stat("solar_orb_base_pulse_frequency_ms") > 0)
            return new(false, durationMs, Stat("solar_orb_base_pulse_frequency_ms"), 0,
                MaximumOrbs(Stat("solar_orb_base_maximum_number_of_orbs"), limitAdded, doubled), radius, 0, 0, 0, 0, 0);
        return null;
    }

    /// <summary>The stats a player's orb gem carries in its record (<see cref="Orb"/>): the keys its client action reads,
    /// with the virtual ones as the client's calculators make them. The base radii go too: the radius helper
    /// <c>0x14197d190</c> reads them instead of the virtual ones when the action has a radius addition of its own
    /// (<c>0x14197d221</c>). A value of 0 is not sent (an absent stat reads 0).</summary>
    public static IReadOnlyList<(uint Key, int Value)> PlayerOrbStats(Poe2Orb? orb, IReadOnlyDictionary<string, int>? stats)
    {
        if (orb is null) return [];
        var keys = Poe2SkillStatKeys.ByName;
        var list = new List<(uint Key, int Value)>();
        void Add(string name, int value)
        {
            if (value != 0 && keys.TryGetValue(name, out uint key)) list.Add((key, value));
        }
        Add("skill_effect_duration", orb.DurationMs);
        if (orb.StormCloud)
        {
            Add("orb_of_storms_bolt_frequency_ms", orb.PeriodMs);
            Add("orb_of_storms_maximum_number_of_hits", orb.Hits);
            Add("orb_of_storms_maximum_number_of_orbs", orb.MaximumOrbs);
            Add("orb_of_storms_minimum_placement_range_%", orb.MinimumPlacementPercent);
            Add("orb_of_storms_maximum_placement_range_%", orb.MaximumPlacementPercent);
            Add("active_skill_area_of_effect_radius", orb.Radius);
            Add("active_skill_secondary_area_of_effect_radius", orb.SecondaryRadius);
            Add("active_skill_base_area_of_effect_radius", stats?.GetValueOrDefault("active_skill_base_area_of_effect_radius") ?? 0);
            Add("active_skill_base_secondary_area_of_effect_radius", stats?.GetValueOrDefault("active_skill_base_secondary_area_of_effect_radius") ?? 0);
            Add("arc_chain_distance", orb.ChainDistance);
            Add("unscaled_number_of_chains_for_beams_from_modifiers", orb.Chains);
        }
        else
        {
            Add("solar_orb_pulse_frequency_ms", orb.PeriodMs);
            Add("solar_orb_maximum_number_of_orbs", orb.MaximumOrbs);
        }
        return [.. list.OrderBy(s => s.Key)];
    }

    /// <summary>
    /// Where the StormCloud release <c>0x141a04120</c> puts the orb: the action's target cell, unless it is nearer the
    /// caster than the minimum placement distance (secondary radius × minimum placement % / 100, a float: <c>0x141a041e1</c>),
    /// then the caster's cell plus the offset scaled to that distance, each component floor(x + ½) in single precision
    /// (<c>0x14016cc10</c>). A target on the caster's own cell goes that distance along the caster's facing on the client
    /// (<c>0x14016d170</c>); the server has no facing for a cast at its own cell and leaves it there.
    /// </summary>
    public static (int X, int Y) StormCloudPlacement((int X, int Y) caster, (int X, int Y) target, int secondaryRadius, int minimumPercent)
    {
        int dx = target.X - caster.X, dy = target.Y - caster.Y;
        if (dx == 0 && dy == 0) return target;
        float minimum = secondaryRadius * minimumPercent / 100f, squared = dx * dx + dy * dy;
        if (!(minimum * minimum > squared)) return target;
        float scale = minimum / MathF.Sqrt(squared);
        return (caster.X + (int)MathF.Floor(dx * scale + 0.5f), caster.Y + (int)MathF.Floor(dy * scale + 0.5f));
    }

    static bool Has(IReadOnlyDictionary<string, int>? stats, IReadOnlyCollection<string>? flags, string name) =>
        Value(stats, flags, name) != 0;

    static int Value(IReadOnlyDictionary<string, int>? stats, IReadOnlyCollection<string>? flags, string name) =>
        stats is not null && stats.TryGetValue(name, out int v) ? v : flags is not null && flags.Contains(name) ? 1 : 0;
}

/// <summary>A sustained orb's numbers as its client action has them (<see cref="Poe2SkillRecordStats.Orb"/>): the
/// StormCloud class (Orb of Storms) or the SolarOrb class. Radii are the client's: it compares them with distances in
/// grid cells as they are (the leash <c>0x141a04b8d</c>, the bolt's query <c>0x141a06960</c>).</summary>
/// <param name="Hits">The bolts the orb has (0: no cap).</param>
/// <param name="Chains">The bolt's chains (the gem's number_of_chains).</param>
public sealed record Poe2Orb(bool StormCloud, int DurationMs, int PeriodMs, int Hits, int MaximumOrbs, int Radius, int SecondaryRadius,
    int MinimumPlacementPercent, int MaximumPlacementPercent, int ChainDistance, int Chains)
{
    /// <summary>The cells beyond which the caster's orb ends: 4 × the secondary radius (the tick <c>0x141a04b8d</c>;
    /// StormCloud only).</summary>
    public int Leash => 4 * SecondaryRadius;

    /// <summary>How far from the caster an Orb of Storms may be placed, in cells: the action's range (vtable +0x278,
    /// 0x141cd5210), the secondary radius × the maximum placement % / 100, truncated; 0 without one.</summary>
    public int PlacementRange => StormCloud ? SecondaryRadius * MaximumPlacementPercent / 100 : 0;

    /// <summary>
    /// The times, in ms after the release, at which the orb fires. StormCloud (<c>0x141a04ad0</c>): the timer starts at 0
    /// and fires when it falls below 0, so at 0, one period, two ... up to the duration, each taking one of the hits
    /// (<c>0x141a04cf0</c>). SolarOrb (<c>0x1414aed70</c>): the next pulse time starts one period in, and the pulse of a
    /// frame comes before its duration check. A bolt due exactly at the duration fires on the client when its frame ends
    /// after that instant, which every frame but one landing on it does.
    /// </summary>
    public IEnumerable<int> FiringTimesMs()
    {
        int fired = 0;
        for (long t = StormCloud ? 0 : PeriodMs; t <= DurationMs && (Hits <= 0 || fired < Hits); t += PeriodMs, fired++)
            yield return (int)t;
    }
}
