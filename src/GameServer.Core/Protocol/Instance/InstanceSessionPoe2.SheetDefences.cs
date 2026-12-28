using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's defences on the character sheet. The client derives none of them from the base_* stats: the panel (its
/// resistances 0x1407c2c90, the others CharacterPanelStats rows 11 to 102) shows the final stats it is sent, 0 without
/// them. They are the numbers a hit on the player is reckoned with (<see cref="PlayerResistance"/> with the area's penalty
/// and the cap, <see cref="PlayerArmour"/>, <see cref="PlayerEvasion"/>, <see cref="PlayerBlockChance"/>), from the same
/// functions, so the sheet and the damage cannot differ. None of the client's 4317 stat calculators adds one of these keys to
/// the stats it is made of. Only with <see cref="CombatRules"/>, without which a hit uses no defences.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The final stats' client numbers (1.0): resistance, uncapped, maximum.</summary>
    public static readonly IReadOnlyDictionary<Poe2DamageType, (uint Capped, uint Uncapped, uint Maximum)> ResistanceKeys =
        new Dictionary<Poe2DamageType, (uint, uint, uint)>
        {
            [Poe2DamageType.Cold] = (0x12b, Poe2Build.Stat(0x7e0), 0x8d), [Poe2DamageType.Fire] = (0x12c, Poe2Build.Stat(0x7df), 0x8b),
            [Poe2DamageType.Lightning] = (0x12d, Poe2Build.Stat(0x7e1), 0x8f), [Poe2DamageType.Chaos] = (0x12e, Poe2Build.Stat(0x7e2), 0x91),
        };

    /// <summary>block_%, chance_to_evade_%_estimate with its effective one, and
    /// display_estimated_physical_damage_reduction_%.</summary>
    public const uint BlockKey = 0x3ad;
    public const uint EvadeEstimateKey = 0x2b4;
    public static uint EffectiveEvadeEstimateKey => Poe2Build.Stat(0x5b02);
    public const uint PhysicalReductionEstimateKey = 0x2dd;

    /// <summary>The other stats that show the block chance: display_effective_block_% (the panel's big number,
    /// CharacterPanelStats row 37), projectile_block_% and display_effective_projectile_block_%. The effective ones are the
    /// chance with virtual_extra_block_rolls ("Lucky", 0x14263c37f); projectiles are blocked as
    /// other hits are, and the client shows them apart as soon as one of the pairs differs (0x14263ce50).</summary>
    public static readonly IReadOnlyList<uint> BlockShownKeys = [Poe2Build.Stat(0x54ee), ProjectileBlockKey, Poe2Build.Stat(0x54f1)];
    private static uint ProjectileBlockKey => Poe2Build.Stat(0x429);

    /// <summary>item_found_rarity_+% and display_skill_increased_item_rarity_+%: the player's item rarity as the client's
    /// calculators sum it (<see cref="Poe2ItemFind"/>). The panel shows the second (CharacterPanelStats row 613, "On Kill
    /// Effects": "Slain monster item drop Rarity modifier").</summary>
    public const uint ItemFoundRarityKey = 0x325, ItemRarityShownKey = 0x28f;

    /// <summary>The highest level of the monster the sheet's estimates are made against (character_sheet_monster_level,
    /// 0x1427540f0: the player's level, at most 82).</summary>
    public const int SheetMonsterMaxLevel = 82;

    /// <summary>DefaultMonsterStats, for the estimates' reference hit (its Damage, whole: 0x1427541f0) and accuracy
    /// (0x142b94bc0). Empty: the two estimates are not sent.</summary>
    public IReadOnlyList<Poe2Monsters.LevelStats> MonsterLevels { get; set; } = [];

    private List<(uint Key, int Value)> _sheetDefences = [];
    private bool _skillSlotsTold;   // from then on the client is told when they are gone, too
    private double _sheetDefencesAt = double.NegativeInfinity;

    private List<(uint Key, int Value)> SheetDefencesLocked(double now)
    {
        if (!CombatRules || !Poe2Build.Is100) return [];
        var s = CombatStatsLocked(now);
        var (armour, evasion) = ArmourAndEvasionLocked(now);
        var stats = new List<(uint, int)>
        {
            (Poe2CharacterStats.Armour, Whole(armour)), (Poe2CharacterStats.EvasionRating, Whole(evasion)), (BlockKey, PlayerBlockChance(now)),
        };
        int block = PlayerBlockChance(now);
        int effective = EffectiveBlock(block, now);
        stats.AddRange(BlockShownKeys.Select(key => (key, key == ProjectileBlockKey ? block : effective)));
        foreach (var (type, keys) in ResistanceKeys)
        {
            var (uncapped, maximum) = ResistanceSumsLocked(type, now);
            stats.Add((keys.Capped, Poe2CombatRules.CappedResistance(uncapped, maximum)));
            stats.Add((keys.Uncapped, uncapped));
            stats.Add((keys.Maximum, Math.Min(Poe2CombatRules.AbsoluteMaxResistance, maximum)));
        }
        stats.Add((ItemFoundRarityKey, Poe2ItemFind.FoundRarity(s)));
        stats.Add((ItemRarityShownKey, Poe2ItemFind.PlayerRarity(s)));
        if (AdditionalSkillSlots is var slots && (slots > 0 || _skillSlotsTold)) { stats.Add((InstanceGemsPoe2.AdditionalSkillSlots, slots)); _skillSlotsTold = true; }
        if (_maximumWard > 0) stats.Add((Poe2CharacterStats.WardRecoveryPerMinute, WardPerMinute(now)));   // the panel's, and the client's own regeneration
        if (_maximumDivinity > 0) stats.Add((Poe2CharacterStats.DivinityRecoveryPerMinute, DivinityPerMinute(now)));
        int deflection = DeflectionLocked(now);
        stats.Add((DeflectionKey, deflection));
        stats.Add((DamageDeflectedKey, DamageDeflected(now)));
        if (MonsterLevels.FirstOrDefault(l => l.Level == Math.Min(_level, SheetMonsterMaxLevel)) is { } reference)
        {
            int evade = Whole(100 * (1 - MonsterHitShare(reference.Accuracy, evasion, s)));
            stats.Add((EvadeEstimateKey, evade));
            stats.Add((EffectiveEvadeEstimateKey, 100 - LandsWithLuck(100 - evade)));
            int deflect = Whole(100 * DeflectChance(reference.Accuracy, deflection));
            stats.Add((DeflectEstimateKey, deflect));
            stats.Add((EffectiveDeflectEstimateKey, Whole(100 * WithLuck(DeflectChance(reference.Accuracy, deflection), DeflectLuck(now)))));
            stats.Add((PhysicalReductionEstimateKey, Whole(100 * PhysicalReduction((int)reference.Damage, armour, evasion, s))));
        }
        if (PanelTotals) AddPanelTotals(stats, now, armour, s);
        return stats;

        static int Whole(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
    }

    // The stats of an update of the player's sheet, with the final defences in place of the sheet's own (its armour and
    // evasion are the worn pieces' alone). Every update of the sheet goes through here.
    internal IEnumerable<byte[]> SheetUpdate(IReadOnlyList<(uint Key, int Value)> stats)
    {
        _sheetDefences = SheetDefencesLocked(observationTime);
        _sheetDefencesAt = observationTime;
        return InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, WithSheetDefences(stats), _player.WeaponSetStats, _weaponSet);
    }

    // The update with only what differs from `before`, the last sheet sent; none when nothing does.
    private IEnumerable<byte[]> SheetChanges(IReadOnlyList<(uint Key, int Value)> before, IReadOnlyList<(uint Key, int Value)> stats)
    {
        var known = new Dictionary<uint, int>();
        foreach (var (key, value) in WithSheetDefences(before)) known[key] = value;
        _sheetDefences = SheetDefencesLocked(observationTime);
        _sheetDefencesAt = observationTime;
        var changed = WithSheetDefences(stats).Where(s => !known.TryGetValue(s.Key, out int value) || value != s.Value).ToList();
        return changed.Count == 0 ? [] : InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, changed, _player.WeaponSetStats, _weaponSet);
    }

    private IReadOnlyList<(uint Key, int Value)> WithSheetDefences(IReadOnlyList<(uint Key, int Value)> stats)
    {
        stats = WithStateStats(stats);
        if (_sheetDefences.Count == 0) return stats;
        var keys = _sheetDefences.Select(d => d.Key).ToHashSet();
        return [.. stats.Where(s => !keys.Contains(s.Key)), .. _sheetDefences];
    }

    // The defences that change by themselves: the area entered, a charm's resistance, "recently". Looked at as often as the
    // summed stats are renewed; the whole list, as the equipment's update sends it.
    private IEnumerable<byte[]> SheetDefencesTick(double now)
    {
        if (now >= _sheetDefencesAt && now - _sheetDefencesAt < CombatStatsSeconds) return [];
        return SheetDefencesNow(now);
    }

    // With the change itself, not at the next look: the client rolls the hits at the player against the evasion it has
    // been sent, and Wind Dancer's stages come and go between two looks.
    private IEnumerable<byte[]> SheetDefencesNow(double now)
    {
        _sheetDefencesAt = now;
        var current = SheetDefencesLocked(now);
        if (current.SequenceEqual(_sheetDefences)) return [];
        _sheetDefences = current;
        return InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, WithSheetDefences(_player.Stats ?? []), _player.WeaponSetStats, _weaponSet).Concat(SprintStatsAgain());
    }
}
