using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// A monster's resistance to one damage type, as the client adds one up (Agents/docs/poe2-damage-order.md, step 9).
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The i-th monster's resistance now (percent, before penetration): what its type has at its rarity and level
    /// (<see cref="Poe2MonsterResistances"/>), its modifiers and auras and all its curses in one sum,
    /// less its exposures, with what the player's storms and nodes do to it, then the cap. <paramref name="added"/>: what the hit's circumstances add to that sum.</summary>
    internal int MonsterResistance(int i, Poe2DamageType type, double now, int added = 0) => Poe2MonsterModEffects.Resistance(
        s => ModAndAuraStat(i, s), type,
        (_monsters[i].Variety?.BaseResistance(type, MonsterRarityOf(i), _monsters[i].Level) ?? 0) + CurseLowering(i, type, now) - MonsterExposure(i, type, now)
            + (double.IsFinite(now) ? NodeResistance(i, type, now) + (type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning ? StormResistance(i, now) : 0) : 0) + added);

    /// <summary>How much of the player's resistance (after its cap, to 0 at most) the i-th monster's hits penetrate, from its modifiers, its
    /// auras and the map's: the stats of the player's own hits, "Damage Penetrates {0}% ... Resistance".</summary>
    internal int MonsterPenetration(int i, Poe2DamageType type) => type switch
    {
        Poe2DamageType.Fire => ModAndAuraStat(i, "base_reduce_enemy_fire_resistance_%") + ElementalPenetration(i),
        Poe2DamageType.Cold => ModAndAuraStat(i, "base_reduce_enemy_cold_resistance_%") + ElementalPenetration(i),
        Poe2DamageType.Lightning => ModAndAuraStat(i, "base_reduce_enemy_lightning_resistance_%") + ElementalPenetration(i),
        Poe2DamageType.Chaos => ModAndAuraStat(i, "base_reduce_enemy_chaos_resistance_%"),
        _ => 0,
    };

    private int ElementalPenetration(int i) => ModAndAuraStat(i, "base_penetrate_elemental_resistances_%") + ModAndAuraStat(i, "reduce_enemy_elemental_resistance_%");

    // What the curses on it give that resistance (below 0): each is a stat of its own buff, so different ones add up. Each after the
    // curse's share on that monster, in whole points as its buff shows it.
    private int CurseLowering(int i, Poe2DamageType type, double now)
    {
        double share = MonsterCurseShare(i);
        int sum = 0;
        foreach (var d in DebuffsOn(i, now))
            foreach (var (element, value) in d.Resist)
                if (element != Poe2SkillKinds.Element.Physical && Poe2MonsterModEffects.Types(element).Contains(type))
                    sum += (int)Math.Round(value * share, MidpointRounding.AwayFromZero);
        return sum;
    }

    // ---- What the client shows of it ----

    // fire_, cold_, lightning_ and chaos_damage_resistance_% (1.0's Stats rows + 1). The icons under a monster's life bar go by them, read
    // from the monster's own stats (1.0: 0x140478aa0): from 40 % the strong one, above 0 the plain one, below 0 the weak one, none at 0. The
    // client does not know a monster's resistances by itself (it only loads the table), so without these it shows none.
    private static readonly (Poe2DamageType Type, uint Key)[] ShownResistanceStats =
        [(Poe2DamageType.Fire, 0x12c), (Poe2DamageType.Cold, 0x12b), (Poe2DamageType.Lightning, 0x12d), (Poe2DamageType.Chaos, 0x12e)];

    /// <summary>The client is told the monsters' resistances (default on; env <c>Game_POE2_MONSTER_RESISTANCE_ICONS=0</c>: no icon, as before).
    /// The stat it reads is the capped one, curses and exposures in it (0x14271f8f0); penetration is the hit's and not in it.</summary>
    public bool ShowsResistances { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_RESISTANCE_ICONS") != "0";

    private readonly Dictionary<int, int[]> _shownResistances = [];

    // The i-th monster's resistances as they are now, when they are not what the client has. `now` null: the object is new, it has no stats of
    // this kind and nothing lies on it yet.
    private IEnumerable<byte[]> ShowResistances(int i, double? now)
    {
        if (!ShowsResistances || !CombatRules || !Poe2Build.Is100) yield break;
        if (now is null) _shownResistances.Remove(i);
        int[] had = _shownResistances.GetValueOrDefault(i) ?? [0, 0, 0, 0];
        int[] has = [.. ShownResistanceStats.Select(s => MonsterResistance(i, s.Type, now ?? double.PositiveInfinity))];
        if (has.SequenceEqual(had)) yield break;
        _shownResistances[i] = has;
        yield return InstanceCombatPoe2.StatsUpdate(MonsterId(i), [.. ShownResistanceStats.Select((s, k) => (s.Key, has[k])).Where((_, k) => has[k] != had[k])]);
    }

    private readonly HashSet<int> _resistancesMoved = [];

    // Curses, exposures and auras come and go: those monsters are looked at each tick, and once more after the last of it ended.
    private IEnumerable<byte[]> ShownResistancesTick(double now)
    {
        if (!ShowsResistances || !CombatRules || !Poe2Build.Is100) yield break;
        var moved = _debuffs.Where(d => d.Value.Count > 0).Select(d => d.Key).Concat(_exposed.Where(e => now < e.Value.Until).Select(e => e.Key.Monster)).Concat(_auraOn.Keys).Concat(_exposedInPresence).ToHashSet();
        // A storm and an ignite leave no trace in those lists.
        var stats = CombatStatsLocked(now);
        if (S(stats, "enemies_in_your_storms_have_resist_all_elements_%") != 0 || Poe2PassiveStats.Enabled && S(stats, "ignites_apply_fire_resistance_+") != 0)
            moved.UnionWith(Enumerable.Range(0, _monsters.Count));
        foreach (int i in moved.Union(_resistancesMoved).Where(MonsterAlive).ToList())
            foreach (var m in ShowResistances(i, now)) yield return m;
        _resistancesMoved.Clear();
        _resistancesMoved.UnionWith(moved);
    }
}
