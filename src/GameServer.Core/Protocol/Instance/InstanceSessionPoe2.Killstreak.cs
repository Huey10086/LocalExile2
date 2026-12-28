using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Killstreak, Reaper's Touch and Haunted (KeywordPopups of these names and GameConstants, build 27491293), each from the player's stats,
/// so that nodes, items and gems all bring them.
/// <list type="bullet">
/// <item>Killstreak: gain_X_killstreak_per_monster_power_on_kill for each Power of an enemy the player kills. "If you go 8 seconds without
/// killing an enemy, your Killstreak resets to the highest milestone you've achieved"; a milestone's reward stays as long as the area. The
/// rewards are the game's own stats where it has one (evasion_rating_and_energy_shield_+%_final_from_killstreak,
/// recover_x_life_on_hit_with_opening_strike_against_target, enemies_in_presence_are_haunted, base_opening_strike_threshold_+%).</item>
/// <item>Reaper's Touch: at most 100; each hit on a normal or magic enemy spends one and kills it; all go after 10 seconds without a new
/// one (by the text; GameConstants ReapersTouchDuration is 6, whose reader was not found).</item>
/// <item>Haunted: detection range 20 % smaller, and the damaging ailments inflicted on such an enemy deal 10 % more.</item>
/// </list>
/// Inferred: a minion's kill does not count, and the 100 % increased Culling Strike threshold of the last milestone holds for the unique
/// enemies it names. Open: how the client is told the count.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>GameConstants KillstreakDuration, and the popup's milestones.</summary>
    public const double KillstreakSeconds = 8;
    public static readonly IReadOnlyList<int> KillstreakMilestones = [25, 60, 100, 150, 250, 400, 600, 800, 1000];
    /// <summary>What a critical-less second adds from 600 on, up to the cap (killstreak_inevitable_criticals_…_per_second and …_cap).</summary>
    public const int InevitablePerSecond = 5, InevitableMost = 40;

    private const string KillstreakEffect = "killstreak";
    private const int HauntingMilestone = 150;
    private int _killstreak, _killstreakBest;
    private double _killstreakAt, _inevitableFrom = double.PositiveInfinity;

    /// <summary>The player's Killstreak.</summary>
    public int Killstreak { get { lock (_lock) return _killstreak; } }

    private IEnumerable<byte[]> KillstreakOnKill(int i, double now)
    {
        if (_hitBy is not null || BagStat("gain_X_killstreak_per_monster_power_on_kill") is not (> 0 and var each)) return [];
        _killstreak += (int)(each * PowerOf(i));
        _killstreakAt = now;
        int best = KillstreakMilestones.LastOrDefault(m => m <= _killstreak), had = _killstreakBest;
        if (best <= had) return [];
        _killstreakBest = best;
        if (had < 600 && best >= 600) _inevitableFrom = now;
        List<byte[]> sent = had < 60 && best >= 60 ? [.. GainReapersTouch(20, now)] : [];
        (int At, (string, uint, int) Stat)[] rewards =
        [
            (25, ("evasion_rating_and_energy_shield_+%_final_from_killstreak", Poe2Build.Stat(0x731b), 15)),
            (100, ("recover_x_life_on_hit_with_opening_strike_against_target", Poe2Build.Stat(0x6e9f), 5)),
            (HauntingMilestone, ("enemies_in_presence_are_haunted", Poe2Build.Stat(0x7447), 1)),
            (250, ("skill_speed_+%", Poe2Build.Stat(0x4ca8), 8)),
            (400, ("chance_to_intimidate_enemies_in_presence_on_killing_blow_%", Poe2Build.Stat(10594), 100)),
            (800, ("base_opening_strike_threshold_+%", Poe2Build.Stat(0x6e8f), 50)),
        ];
        sent.AddRange(GiveSpiritStats(KillstreakEffect, now, [.. rewards.Where(r => r.At <= best && r.Stat.Item2 != 0).Select(r => r.Stat)]));
        return sent;
    }

    private double _gatheringFrom = double.PositiveInfinity;   // since when has_killstreak_inevitable_criticals is there

    private void KillstreakRunsOut(double now)
    {
        if (BagStat("has_killstreak_inevitable_criticals") == 0) _gatheringFrom = double.PositiveInfinity;
        else if (double.IsPositiveInfinity(_gatheringFrom)) _gatheringFrom = now;
        if (_killstreak > _killstreakBest && now - _killstreakAt >= KillstreakSeconds) _killstreak = _killstreakBest;
    }

    // "Gain 5% increased Critical Hit chance per second up to 40%, resetting when you Critically Hit".
    // A coin's: "Gain {1}% increased Critical Hit Chance each second, up to {2}%", the seconds times the percent up to the cap
    // (killstreak_inevitable_criticals_current_count, 0x14273e36c). Inferred: with both, each counts for itself.
    private int InevitableCriticals(double now)
    {
        int Gathered(double from, int each, int most) => double.IsPositiveInfinity(from) ? 0
            : Math.Clamp((int)(now - Math.Max(_criticalAt, from) + 1e-6) * each, 0, most);
        return (_killstreakBest < 600 ? 0 : Gathered(_inevitableFrom, InevitablePerSecond, InevitableMost))
            + (double.IsPositiveInfinity(_gatheringFrom) ? 0 : Gathered(_gatheringFrom, BagStat("killstreak_inevitable_criticals_critical_strike_chance_+%_per_second"),
                BagStat("killstreak_inevitable_criticals_critical_strike_chance_+%_cap")));
    }

    // "Culling Strike against Unique Enemies, with 100% increased Culling Strike Threshold".
    private bool KillstreakCulls(int i, int before, double now) => _killstreakBest >= 1000 && _hitBy is null && _monsters[i].Object.Rarity == MonsterRarity.Unique
        && SkillModifiers.InCullRange((int)MonsterRarity.Unique, before / (double)Math.Max(1, SpellMaximumLife(i)), CullThreshold(i, now) + 1);

    // ---- Reaper's Touch ----

    public const int MostReapersTouch = 100;
    public const double ReapersTouchSeconds = 10;
    private const string ReapersTouchBuff = "reapers_touch";
    private int _reapersTouch;
    private double _reapersTouchUntil;

    /// <summary>The player's stacks of Reaper's Touch.</summary>
    public int ReapersTouch(double now) { lock (_lock) return now < _reapersTouchUntil ? _reapersTouch : 0; }

    internal IEnumerable<byte[]> GainReapersTouch(int count, double now)
    {
        if (count <= 0) return [];
        _reapersTouch = Math.Min(MostReapersTouch, (now < _reapersTouchUntil ? _reapersTouch : 0) + count);
        _reapersTouchUntil = now + ReapersTouchSeconds;
        return ShowReapersTouch(now);
    }

    private IEnumerable<byte[]> ShowReapersTouch(double now) => _reapersTouch <= 0 ? RemoveBuff(PlayerId, ReapersTouchBuff)
        : ApplyBuff(PlayerId, ReapersTouchBuff, _reapersTouchUntil - now, now, stacks: _reapersTouch);

    // A hit of the player's on a normal or magic enemy.
    private bool SpendsReapersTouch(int i, double now)
    {
        if (_hitBy is not null || _reapersTouch <= 0 || now >= _reapersTouchUntil || _monsters[i].Object.Rarity is not (MonsterRarity.Normal or MonsterRarity.Magic)) return false;
        _reapersTouch--;
        _stormMessages.AddRange(ShowReapersTouch(now));
        return true;
    }

    // "Gain {0} Reaper's Touch per Power of slain Rare or Unique enemies".
    private IEnumerable<byte[]> ReapersTouchOnKill(int i, double now) => _hitBy is null && MonsterRareOrUnique(i)
        ? GainReapersTouch((int)(BagStat("gain_X_reapers_touch_per_monster_power_of_slain_rare_or_unique_enemies") * PowerOf(i)), now) : [];

    // ---- Haunted ----

    /// <summary>GameConstants HauntedIncreasedStealthDetectionRadius and HauntedMoreDamagingAilmentEffectOnSelf.</summary>
    public const int HauntedDetectionPercent = -20, HauntedAilmentPercent = 10;
    private const string HauntedBuff = "haunted";
    private readonly HashSet<int> _hauntedByPresence = [];

    public bool MonsterHaunted(int i, double now) => HasBuff(MonsterId(i), HauntedBuff, now);

    internal IEnumerable<byte[]> Haunt(int i, double seconds, double now) => ApplyBuff(MonsterId(i), HauntedBuff, seconds, now);

    private IEnumerable<byte[]> HauntTick(double now)
    {
        // Client 1.0.1 has no such stat any more (Poe2Build.StatsGone101), and what it sends has no key: the milestone itself haunts.
        bool haunts = _playerLife > 0 && (_killstreakBest >= HauntingMilestone || BagStat("enemies_in_presence_are_haunted") != 0);
        var byShades = EnemiesByShades(now);
        if (!haunts && _hauntedByPresence.Count == 0 && !byShades.Any()) return [];
        var sent = new List<byte[]>();
        var near = haunts ? EnemiesInPresence(now).ToHashSet() : [];
        near.UnionWith(byShades);
        foreach (int i in _hauntedByPresence.Where(i => !near.Contains(i)).ToList())
        {
            _hauntedByPresence.Remove(i);
            sent.AddRange(RemoveBuff(MonsterId(i), HauntedBuff));
        }
        foreach (int i in near) if (_hauntedByPresence.Add(i)) sent.AddRange(Haunt(i, double.PositiveInfinity, now));
        return sent;
    }

    private static bool DamagingAilment(string key) => key is "ignite" or ChaosIgnite or "bleeding"
        || key.StartsWith("poison:", StringComparison.Ordinal) || key.StartsWith(NecroticPoison + ":", StringComparison.Ordinal);

    // ---- Opening Blows ----

    // "Gain {0} Life on Opening Blow".
    private IEnumerable<byte[]> LifeOnOpeningBlow(int i, int before) => _hitBy is null && BagStat("recover_x_life_on_hit_with_opening_strike_against_target") is > 0 and var life
        && OpeningBlow(i, before) && Poe2PassiveStats.LifeRecoveryAllowed(PassiveStatBag()) ? RecoverPlayer(InstanceCombatPoe2.LifePool, life) : [];
}
