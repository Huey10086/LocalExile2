using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A skill kept to a weapon set swaps to it when it is used (client 27491293, static). The player's choice, the boxes "Used with weapon
/// set N", is byte +0xa of the skill's entry in the skill list; the client's skill panel reads it (0x140bdfe30, 0x140bef3b0,
/// 0x140bf8500, 0x140dfef00), and its skill bar when a skill has one record per set (0x142522df0, 0x14229f650). The use (0x1401e3710) sends the skill's id and nothing before it, and the client's own swap message (wire
/// 0x10c, 0x1424f9db0) comes from the swap key, the inventory's tabs and the panel only: so the swap is the server's. The client's lookup
/// (0x14229f7c0) stays with the set in hand when the skill can be used there and takes another set that can otherwise; the same here. The
/// lowest such set is ours, and so is that the swap comes when the use starts and not when it is pressed. A hit still under way when the
/// set changes is worked out with the new set, as after a swap by key.
/// The client sends no use of a skill it holds for unusable, and it tests the weapon of the hands the skill's record names: the low six
/// bits of its source byte (+0xdc) are the set (0x1422a0f10, the three hand records at +0x2e0). So the record of a skill that swaps
/// names the set it swaps to, whatever set is in hand, with that set's values; with the hands of the moment an attack for the other
/// set's weapon was never sent (live 2026-12-27). The client could also hold one record for each set, its id with 0x40 | set
/// (0x14229f7c0): whether the official server sends those is not known, and one record is enough for the use.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a use swaps to its skill's weapon set (env <c>Game_POE2_SKILL_SET_SWAP</c>; on unless "0": seen in the
    /// real client 2026-12-27).</summary>
    public static bool SkillSetSwap { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SKILL_SET_SWAP") != "0";

    // The set a use of the skill swaps to; null when it stays with the one in hand.
    private byte? SetWanted(uint skillId)
    {
        // A use of an ammunition's record names its set (InstanceSessionPoe2.AmmunitionSets.cs).
        byte? wanted = PerSet && _namedSet is { } named && named < WeaponSetCount && IsAmmunition(skillId) ? named
            : SkillSetSwap && Poe2Build.Is100 ? SetForSkill(skillId) : null;
        return wanted == _weaponSet ? null : wanted;
    }

    /// <summary>How long after the action's end by this clock a use may swap: the client ends the action by its own clock, a frame or so
    /// apart (ours).</summary>
    public const double SwapAfterAction = 0.05;

    // The client swaps by itself only when it plays no action (0x142216f30), and complains when it is told to during one and then ends it
    // ("Actor::OnCurrentWeaponSetChanged( {} ) called while performing an action; this may indicate desync", 0x142217430; live 2026-12-26).
    // So a use that swaps does not cut the action in progress as another use may, but waits for its end. A stance or a channel has no end
    // of its own: there it is as before.
    private double? SwapFreeAt(uint skillId) =>
        _playerAction is { } a && double.IsFinite(a.End) && GemOf(a.SkillId)?.Gem.Effect.Is("Channel") != true && SetWanted(skillId) is not null
            ? a.End + SwapAfterAction : null;

    private bool SwapWaits(uint skillId, double now) => SwapFreeAt(skillId) is { } free && now < free;

    // A use with the swap before it. One the server refuses (no mana) sends nothing, and so does its swap: the old set is taken again.
    private IReadOnlyList<byte[]> UseWithItsSet(ReadOnlySpan<byte> message, uint skillId, double now)
    {
        byte had = _weaponSet;
        var (life, mana, shield, action) = (_playerLife, _playerMana, _playerEnergyShield, _playerAction);
        var combo = _combo.ToList();
        var swapped = SwapForSkill(skillId) ?? [];
        var answers = HandleInput(message, now, gated: true);
        if (answers.Count > 0 || !ReferenceEquals(action, _playerAction) || WalksUp(now) || _queuedUse is not null) return [.. swapped, .. answers];
        SwapWeaponSet(had);
        (_playerLife, _playerMana, _playerEnergyShield) = (life, mana, shield);
        foreach (var (id, count) in combo) _combo[id] = count;
        return [];
    }

    // What the swap for a use answers, before the use's own answer; null when the set in hand is the skill's.
    private List<byte[]>? SwapForSkill(uint skillId)
    {
        if (SetWanted(skillId) is not { } set) return null;
        var sent = SwapWeaponSet(set).ToList();
        _namedSet = null;
        sent.RemoveAt(sent.Count - 1);      // the client asked for no swap and waits for no answer to one
        return sent;
    }

    // The set whose hands a gem skill's record has, when it is not the set in hand (ammunition has records of its own, AmmunitionSets.cs).
    private byte? SetOfRecord(uint skillId) =>
        SkillSetSwap && Poe2Build.Is100 && SetForSkill(skillId) is { } set && set != _weaponSet && !(PerSet && IsAmmunition(skillId)) ? set : null;

    // The saved boxes come after the gems: the records of the skills they keep from the set in hand are made again.
    private void RecordsWithTheirSets()
    {
        if (!SkillSetSwap || _keptFromSets.Count == 0 || _player.Skills is not { } skills) return;
        _player = _player with { Skills = RecordsTogether<IReadOnlyList<GrantedSkillPoe2>>(() =>
            [.. skills.Select(s => SetOfRecord(s.Id) is not null && GemSkill(s.Id, HandOf(skills)) is { } own ? WithPanelDamage(own) : s)]) };
    }

    private T UnderSetOf<T>(byte set, Func<T> make)
    {
        // A record's writing must not decide when the cached stats are renewed (WithPanelDamage).
        var own = StatsKept;
        T made = default!;
        try
        {
            UnderSet(set, () =>
            {
                var kept = BorrowStats();
                try { made = make(); }
                finally { ReturnStats(kept); }
            });
        }
        finally { StatsKept = own; }
        return made;
    }

    // The player's summed stats with the conditions and the worn items they were made of.
    private sealed record SummedStats(Dictionary<string, int>? Combat, double At, (Dictionary<string, int>? OfSheet, Dictionary<string, int>? All) Passive,
        List<KeyValuePair<string, int>>? Levels, Poe2CharacterStats.Sheet? Sheet,
        (int, int, int, int, int, int, int, PlacedBanner?, Dictionary<string, int>, IReadOnlyList<(string, int)>, int, bool) SheetOf, Item?[] SheetWorn,
        Dictionary<string, int>? Unconditional, List<(Poe2ConditionalStats.Row Row, int Value)> Conditional, int[] States,
        HashSet<byte> UnmetRows, (int Level, byte Set, int Passives, int Quests, int Bonus, Poe2CraftingData Limits)? UnmetOf, Item?[] UnmetWorn);

    private SummedStats StatsKept
    {
        get => new(_combatStats, _combatStatsAt, _passiveStatBag, _gemLevelStats, _sheet, _sheetOf, _sheetWorn, _unconditional, _conditional, _conditionalStates, _unmetRows, _unmetOf, _unmetWorn);
        set => (_combatStats, _combatStatsAt, _passiveStatBag, _gemLevelStats, _sheet, _sheetOf, _sheetWorn, _unconditional, _conditional, _conditionalStates, _unmetRows, _unmetOf, _unmetWorn)
            = (value.Combat, value.At, value.Passive, value.Levels, value.Sheet, value.SheetOf, value.SheetWorn, value.Unconditional, value.Conditional, value.States, value.UnmetRows, value.UnmetOf, value.UnmetWorn);
    }

    // For a record's writing, which must not decide when the summed stats are renewed: what they are now, to be given back after it.
    private SummedStats BorrowStats()
    {
        var own = StatsKept;
        if (_statsOfSets?.GetValueOrDefault(_weaponSet) is { } shared) StatsKept = shared;
        return own;
    }

    private void ReturnStats(SummedStats own)
    {
        if (_statsOfSets is { } sets && (_combatStats is not null || !sets.ContainsKey(_weaponSet))) sets[_weaponSet] = StatsKept;
        StatsKept = own;
    }

    // Records written together share the summed stats of each weapon set: nothing they are made of changes meanwhile, and a character of
    // ninety levels has some hundred modifiers to sum up for each of its skills.
    private Dictionary<byte, SummedStats>? _statsOfSets;
    private Dictionary<byte, Dictionary<string, int>>? _bagsOfSets;
    private Dictionary<(byte Set, double At), (Dictionary<string, int> Stats, Dictionary<string, int> Unconditional, List<(Poe2ConditionalStats.Row Row, int Value)> Conditional, int[] States)>? _combatSums;

    // Another of the worn items gives nothing (UnmetRows): what was summed up with it is no longer so.
    private void ForgetSumsOfSet()
    {
        _statsOfSets?.Remove(_weaponSet);
        _bagsOfSets?.Remove(_weaponSet);
        foreach (var key in _combatSums?.Keys.Where(k => k.Set == _weaponSet).ToList() ?? []) _combatSums!.Remove(key);
    }

    private T RecordsTogether<T>(Func<T> make)
    {
        if (_statsOfSets is not null) return make();
        (_statsOfSets, _bagsOfSets, _combatSums) = ([], [], []);
        try { return WithOneSheet(make); }
        finally { (_statsOfSets, _bagsOfSets, _combatSums) = (null, null, null); }
    }

    // The hands of the set in hand, from what they hold.
    private InstanceGemsPoe2.Hand HandNow() =>
        HandOf([.. Poe2StartingSkills.For(ClassRow, MainHand, OffHandWeapon, _gemTable, _weaponSet, OffHand?.Wieldable ?? 0).Select(WithPlainSpeed)]);

    // The weapon set a gem's skill is used with; null for another skill, a persistent one (its boxes are its switch), or when no set takes it.
    private byte? SetForSkill(uint skillId)
    {
        if (!InstanceGemsPoe2.IsGemSkill(skillId) || GemOf(skillId) is not { } g || SkillKind(skillId) is { } k && IsPersistent(k.Info)) return null;
        int chosen = WeaponSetsOf(skillId);
        bool Takes(int set) => (chosen >> set & 1) != 0 && (HandsTake(g.Gem, (byte)set) || set == _weaponSet && HandsTakeAnyway(g.Gem));
        if (Takes(_weaponSet)) return _weaponSet;
        for (int set = 0; set < WeaponSetCount; set++) if (Takes(set)) return (byte)set;
        return null;
    }

    private bool HandsTake(Poe2Gems.Gem gem, byte set) =>
        AttacksPoe2.WeaponAllows(gem, WornType(Poe2Equipment.MainRow(set))?.Wieldable ?? 0)
        || WornType(Poe2Equipment.OffRow(set)) is { } off && AttacksPoe2.WeaponAllows(gem, off.Wieldable ?? 0);

    // What lets the hands of now use a skill for other weapons (AttackRefused).
    private bool HandsTakeAnyway(Poe2Gems.Gem gem) => HollowPalm && HollowPalmPoe2.Fits(gem)
        || gem.Is("Grenade") && Poe2PassiveStats.GrenadeWith(PassiveStatBag(), MainHandBase?.Wieldable ?? 0);
}
