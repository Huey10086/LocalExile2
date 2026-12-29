using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Experience from kills and the level it reaches (PORTING-POE2.md, wave 24).
public sealed partial class InstanceSessionPoe2
{
    internal IReadOnlyList<uint> _levelStarts = [];
    internal Action<int>? _onLevel;
    private Action<uint, uint>? _onProgress;
    internal uint _experience;
    internal int _level;
    internal int _maximumLife, _maximumEnergyShield;
    internal int _maximumMana;

    /// <summary>The player's total experience (the server's).</summary>
    public uint Experience { get { lock (_lock) return _experience; } }

    /// <summary>The player's level from <see cref="Experience"/> (1 without the experience table).</summary>
    public int Level { get { lock (_lock) return _level; } }

    private void InitExperience(IReadOnlyList<uint>? levelStarts, Action<int>? onLevel)
    {
        (_levelStarts, _onLevel, _experience) = (levelStarts ?? [], onLevel, _player.Experience);
        _level = Progression.LevelFor(_experience, _levelStarts);
        (_maximumLife, _maximumMana, _maximumEnergyShield, _maximumWard) = ((int)_player.Life, (int)_player.Mana, (int)_player.EnergyShield, (int)_player.Ward);
    }

    // The experience and the gold go to the save together whenever either moves (wave 29).
    internal void ProgressChanged()
    {
        if (_saveTogether is { } noted) _saveTogether = noted with { Progress = true };
        else _onProgress?.Invoke(_experience, _gold);
    }

    /// <summary>PoE2's own progression rules (wave 107, <see cref="Poe2ProgressionRules"/>): the endgame death penalty
    /// and the level 95+ penalty. Off unless Game_POE2_PROGRESSION_RULES=1.</summary>
    public bool ProgressionRules { get; set; } = Poe2ProgressionRules.Enabled;

    // The death's experience penalty (wave 107): in the endgame, 10 % of the level's experience, never below its start;
    // the client is sent the new total (0x2f9) and the save follows. Called once per death, at its first tick.
    private IReadOnlyList<byte[]> DeathExperiencePenalty()
    {
        if (!ProgressionRules || !Poe2ProgressionRules.DeathPenaltyApplies(_area)) return [];
        uint loss = Poe2ProgressionRules.DeathExperienceLoss(_experience, _levelStarts);
        if (loss == 0) return [];
        using var together = SaveTogether();   // the omen and the experience it kept
        byte[]? omen = SpendOmen(OmenAmelioration);
        if (omen is not null)
        {
            loss = (uint)(loss * AmeliorationLeaves);
            ItemsChanged();
        }
        _experience -= loss;
        ProgressChanged();
        byte[] total = InstanceProgressionPoe2.PlayerExperience(PlayerId, _experience);
        return omen is null ? [total] : [omen, total];
    }

    // A kill's experience, as PoE1's server: DefaultMonsterStats' Experience at the monster's level × the variety's
    // ExperienceMultiplier, with the level penalty (S→C 0x2f9 on the player). A new level refills life and mana at the
    // class's new maximums.
    private IEnumerable<byte[]> GainExperience(int monster)
    {
        var m = _monsters[monster];
        if (m.LevelStats is not { } stats || _playerLife <= 0) yield break;
        int multiplier = m.Variety?.ExperienceMultiplier ?? 100;
        // A map boss's own experience is the same stat as its rarity's, which the multiplier already holds: the two add up.
        if (MapBossRewards(monster) is { ExperiencePercent: > 0 and var bosses })
            multiplier = (int)Math.Round(multiplier * (1 + bosses / (100.0 + (m.Rolled?["monster_slain_experience_+%"] ?? 0))));
        uint gain;
        if (Progression.RecordedRule)
            gain = Progression.RecordedExperience(stats.Experience, m.Variety?.OwnExperience ?? m.Variety?.ExperienceMultiplier ?? 100,
                Poe2MonsterRarity.ExperienceFactor(m.Rolled, MapBossRewards(monster)?.ExperiencePercent ?? 0), MonsterEffectiveness(monster), _level, m.Level);
        else
            gain = WithEffectiveness(Progression.MonsterExperience(stats.Experience, multiplier, MonsterRarity.Normal, _level, m.Level), monster);
        if (m.PackExperience != 1) gain = Progression.CutExperience(gain, m.PackExperience);   // 217 x 1.5 gave 325
        // Cut like the other steps, after the level rule: 577 × 0.4 gave 230 (68 gains at four altars; recorded on the official server, 28 Dec, 1.0.1).
        if (RitualExperienceOf(monster) is < 1 and var again) gain = Progression.CutExperience(gain, again);
        if (ProgressionRules) gain = Poe2ProgressionRules.WithHighLevelFactor(gain, _level);   // wave 107
        // virtual_experience_gain_+%: "{0}% increased Experience gain" and, of the level, "per 5 Player levels" with its parts.
        var own = PlayerStatBag();
        int more = S(own, "experience_gain_+%") + S(own, "experience_gain_+%_per_5_levels") * _level / 5;
        if (more != 0) gain = (uint)Math.Max(0, Math.Round(gain * (1 + more / 100.0), MidpointRounding.AwayFromZero));
        uint after = Progression.AddExperience(_experience, gain, _levelStarts);
        if (after == _experience) yield break;
        _experience = after;
        yield return InstanceProgressionPoe2.PlayerExperience(PlayerId, _experience);
        int level = Progression.LevelFor(_experience, _levelStarts);
        if (level <= _level) { ProgressChanged(); yield break; }
        _level = level;
        ForgetCombatStats();
        if (WrapGloves() is { } wrapped) yield return wrapped;
        var sheet = CurrentSheet();
        (_maximumLife, _maximumMana, _playerMana) = (sheet.MaximumLife, sheet.MaximumMana, sheet.MaximumMana);
        _playerLife = LifeKept();
        (_maximumEnergyShield, _playerEnergyShield, _shieldOwed) = (sheet.MaximumEnergyShield, sheet.MaximumEnergyShield, 0);
        (_maximumWard, _maximumDivinity) = (sheet.MaximumWard, sheet.MaximumDivinity);
        KeepSheetStats(sheet);
        foreach (var statsMessage in SheetUpdate(sheet.Stats).Concat(SprintStatsAgain())) yield return statsMessage;
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
        if (_maximumEnergyShield > 0) yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _maximumMana, InstanceCombatPoe2.ManaPool);
        foreach (var wardMessage in FillWard().Concat(FillDivinity())) yield return wardMessage;
        yield return PassivesMessage();
        foreach (var granted in SyncGrantedGems()) yield return granted;
        foreach (var record in PassiveSkillRecordsChanged()) yield return record;   // the accuracy grows with the level
        _onLevel?.Invoke(level);
        ProgressChanged();
    }
}
