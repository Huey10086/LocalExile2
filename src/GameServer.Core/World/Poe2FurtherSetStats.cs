using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// What a skill record says of the skill's further stat sets. The record has one stats list for each; the client builds it over the
/// main set's list (0x142574642) and looks a stat up in it (0x142b60d80): the list's own value if it has one, even 0, else the
/// main list's. Nothing adds up there and nothing reads the game's tables, so an empty list makes a further set the main set again.
/// Cluster Grenade's small grenades then lacked is_cluster_grenade_bomblet and each let go the next one, without end (0x141d3f0b0;
/// live 2026-12-26: "Deadlock detected", 29 GB).
/// <para>A list has what differs from the main list as it is sent: the set's own stats and flags with what it inherits
/// (<see cref="Poe2Gems.Effect.Stat"/>), 0 for what it ignores, and the finals the client's calculators make of them.</para>
/// </summary>
public static class Poe2FurtherSetStats
{
    /// <summary>Whether the lists are filled: env <c>Game_POE2_FURTHER_SET_STATS</c>, on unless "0".</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FURTHER_SET_STATS") != "0";

    /// <summary>Whether the lists of monsters' and bosses' skills are filled too: env <c>Game_POE2_MONSTER_SET_STATS</c>, on unless "0".</summary>
    public static bool Monsters { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_SET_STATS") != "0";

    /// <summary>Whether that goes for a set too that repeats a value of its main set (<see cref="Repeats"/>): only with
    /// <c>Game_POE2_MONSTER_SET_STATS=all</c>. By the client's composing the two add up (Blazing Lance's wall: 4 s and 4 s), which is not
    /// proven for monsters, and the client draws by the number it gets.</summary>
    public static bool RepeatedMonsterSets { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_SET_STATS") == "all";

    /// <summary>Whether a further set has a value of its own for a stat of the main set, which it does not ignore.</summary>
    public static bool Repeats(Poe2Gems.Effect effect, int set) => effect.Sets is { } sets
        && sets[set].Stats.Keys.Any(stat => sets[0].Stats.ContainsKey(stat) && !sets[set].Ignores.Contains(stat));

    /// <summary>The client's key of a stat a further set names; null for one of no set.</summary>
    public static uint? KeyOf(string stat) => Poe2StatSetKeys100.ByName.TryGetValue(stat, out uint key) ? Protocol.Poe2Build.Stat(key) : null;

    // The finals of one base stat, by that stat. The flags' calculators (0x1427900e0, 0x142790be0, 0x1427902b0, 0x1427b60b0,
    // 0x1427b6800) also read what only a player's own stats have. A buff's and a ground's duration (0x1427334b0, 0x142730610)
    // take increases of their own, which are left out here.
    private static readonly IReadOnlyDictionary<string, string[]> Finals = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["active_skill_base_area_of_effect_radius"] = ["active_skill_area_of_effect_radius"],
        ["active_skill_base_secondary_area_of_effect_radius"] = ["active_skill_secondary_area_of_effect_radius"],
        ["active_skill_base_tertiary_area_of_effect_radius"] = ["active_skill_tertiary_area_of_effect_radius"],
        ["base_skill_effect_duration"] = ["skill_effect_duration", "buff_effect_duration", "skill_ground_effect_duration"],
        ["base_secondary_skill_effect_duration"] = ["secondary_skill_effect_duration"],
        ["base_skill_detonation_time"] = ["skill_detonation_time", "grenade_fuse_duration"],
        ["wall_maximum_length"] = ["virtual_wall_maximum_length"],
        ["blade_vortex_maximum_number_of_hits_per_blade"] = ["virtual_blade_vortex_maximum_number_of_hits_per_blade"],
        ["base_melee_dash_range"] = ["virtual_main_hand_melee_dash_range"],
        ["projectiles_nova"] = ["virtual_projectiles_nova"],
        ["projectiles_cannot_fork"] = ["virtual_projectiles_cannot_fork"],
        ["base_projectiles_cannot_chain"] = ["virtual_projectiles_cannot_chain"],
        ["cannot_pierce"] = ["virtual_projectiles_cannot_pierce"],
        ["always_pierce"] = ["virtual_always_pierce"],
        ["base_galvanic_field_beam_delay_ms"] = ["galvanic_field_beam_delay_ms"],
        ["galvanic_field_maximum_number_of_spheres"] = ["virtual_galvanic_field_maximum_number_of_spheres"],
        ["solar_orb_base_pulse_frequency_ms"] = ["solar_orb_pulse_frequency_ms"],
        ["detonating_arrow_max_number_of_stages"] = ["virtual_detonating_arrow_max_number_of_stages"],
        // Whirling Slash's and Whirlwind Lance's storm: the client's radius (0x141db9320) and stages (0x141db8960) are the set's own; without it none.
        ["sandstorm_swipe_max_stages"] = ["virtual_sandstorm_swipe_max_stages"],
        // The set of Spearfield's spears ignores the spacing: a spear, a clone of the action, then lays none of its own.
        ["spear_wall_cm_per_spear"] = ["spear_wall_num_spears"],
    };

    /// <summary>One list for each further set of the effect, in the order of the record's rows; null without one, or when off.</summary>
    /// <param name="main">The main list as it is sent.</param>
    /// <param name="supports">The supports' sum of a stat.</param>
    /// <param name="projectiles">The projectile stats the record has for a set with these stats and flags.</param>
    public static IReadOnlyList<IReadOnlyList<(uint Key, int Value)>>? Of(Poe2Gems.Effect effect, Poe2Gems.Combat? level,
        IReadOnlyList<(uint Key, int Value)>? main, Func<string, int> supports, SkillModifiers modifiers,
        Func<IReadOnlyDictionary<string, int>, IReadOnlyCollection<string>, IReadOnlyList<(uint Key, int Value)>> projectiles)
    {
        if (!Enabled || !Protocol.Poe2Build.Is100 || effect.Sets is not { Count: > 1 } sets) return null;
        var sent = new Dictionary<uint, int>();
        foreach (var (key, value) in main ?? []) sent[key] = value;
        var mainProjectiles = projectiles(effect.StatsOf(level, 0), effect.FlagsOf(0));
        var lists = new List<IReadOnlyList<(uint Key, int Value)>>();
        for (int k = 1; k < sets.Count; k++)
        {
            var stats = effect.StatsOf(level, k);
            var flags = effect.FlagsOf(k);
            var own = new SortedDictionary<uint, int>();
            // The volley's, where the set's is another than the main set's.
            var volley = projectiles(stats, flags);
            foreach (uint key in mainProjectiles.Concat(volley).Select(s => s.Key).Distinct())
            {
                int now = ValueOf(volley, key);
                if (now != ValueOf(mainProjectiles, key)) own[key] = now;
            }
            var named = sets[k].Stats.Keys.Concat(sets[k].Flags).Concat(sets[k].Ignores)
                .Concat(level?.Sets?.FirstOrDefault(s => s.Set == k)?.Stats.Keys ?? []).Distinct();
            foreach (string name in named)
            {
                if (KeyOf(name) is not { } key) continue;
                own[key] = stats.TryGetValue(name, out int v) ? v : flags.Contains(name) ? 1 : 0;
                foreach (string final in Finals.GetValueOrDefault(name) ?? [])
                    own[KeyOf(final)!.Value] = Poe2SkillRecordStats.Final(final, stats, flags, n => stats.GetValueOrDefault(n) + supports(n),
                        modifiers.RadiusMultiplier, modifiers.DurationMultiplier, modifiers.LimitAdded);
            }
            lists.Add([.. own.Where(s => s.Value != sent.GetValueOrDefault(s.Key)).Select(s => (s.Key, s.Value))]);
        }
        return lists;
    }

    /// <summary>A monster's or a boss's skill record with the lists of its further stat sets, by the client's tables
    /// (<see cref="Poe2MonsterSetStats100"/>); the record itself for a skill without one, or when off. A monster has no supports.</summary>
    public static GrantedSkillPoe2 ForMonster(GrantedSkillPoe2 record)
    {
        if (!Monsters || record.AdditionalStatSetRows is not { Count: > 0 } || !Poe2MonsterSetStats100.ByRow.TryGetValue(record.EffectsPerLevelRow, out var effect)) return record;
        var lists = Of(effect, null, record.RecordStats, _ => 0, new SkillModifiers(), (stats, flags) => MonsterVolley(effect, stats, flags));
        return record with { FurtherSetStats = lists is null ? null : [.. lists.Select((list, k) => RepeatedMonsterSets || !Repeats(effect, k + 1) ? list : [])] };
    }

    // What Poe2SkillRecordStats.For makes of a set that fires projectiles.
    private static IReadOnlyList<(uint Key, int Value)> MonsterVolley(Poe2Gems.Effect effect, IReadOnlyDictionary<string, int> stats, IReadOnlyCollection<string> flags)
    {
        if (!Poe2SkillRecordStats.Enabled || !Poe2SkillRecordStats.FiresProjectiles(stats, flags)) return [];
        var keys = Poe2SkillStatKeys.ByName;
        int more = Poe2SkillRecordStats.AdditionalCount ? Poe2ProjectileCount.UnscaledAdditionalProjectiles(Poe2ProjectileCount.Stats(stats, flags, effect.Types)) : 0;
        return [(keys["skill_fires_projectiles"], 1), (keys["virtual_base_number_of_projectiles"], Poe2SkillRecordStats.VirtualBaseNumberOfProjectiles(stats, flags)),
            (keys["unscaled_number_of_additional_projectiles"], more)];
    }

    private static int ValueOf(IReadOnlyList<(uint Key, int Value)> list, uint key)
    {
        foreach (var s in list) if (s.Key == key) return s.Value;
        return 0;
    }
}
