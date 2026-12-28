using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Stealth and Ambushing (KeywordPopups Stealth, Ambushing, HighAlert; build 27491293). In Stealth no enemy knows of the player:
/// <list type="bullet">
/// <item>it ends when the player deals or takes Hit damage, uses a skill, or an enemy detects it. A skill of the type
/// DoesNotBreakStealth, one that throws a trap, a mark, and a warcry with your_warcries_do_not_break_stealth keep it
/// (0x1427392a0);</item>
/// <item>an enemy with a clear line to the player inside its detection radius (0x1427394e0) reaches out for it: from
/// <see cref="DetectionStart"/> on, 1 / <see cref="DetectionSeconds"/> a second, never faster than <see cref="DetectionSpeed"/> units a second
/// (0x1423e0df0). At 1 it has found the player; outside the radius it starts anew. A sprint in the radius is found at once;</item>
/// <item>no cooldown recovers but those of the type TicksCooldownInStealth, and the traps get one use back on entering;</item>
/// <item>there is no Presence, and no enemy sets off a trap;</item>
/// <item>every enemy in <see cref="HighAlertRadius"/> units is on High Alert for <see cref="HighAlertSeconds"/>.</item>
/// </list>
/// An attack used in Stealth that breaks it is Ambushing: its hits have server_only_skill_gets_ambushing_bonuses. A channel with
/// channelled_skill_does_not_break_stealth_until_channelling_ends (Snipe, Perfect Draw) is used, for Stealth and Darkness, when its
/// channelling ends: let go, its attack is Ambushing if the player is still hidden. No code of the client reads that stat. Inferred:
/// a channel dropped without its attack (a dodge, another skill) ends Stealth too, and spends no Darkness.
/// Inferred: a unique monster stands instead of lashing out; the detection radius leaves the monster's height out (its
/// monster_height is in no table that is read).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>GameConstants Stealth…DetectionRadius, in radius units.</summary>
    public const int DetectionRadius = 45, BlindedDetectionRadius = 15, UniqueDetectionRadius = 120;

    /// <summary>GameConstants StealthBaseDetectionTimeMs, StealthDetectionGracePeriodTime.</summary>
    public const double DetectionSeconds = 1.25, DetectionGraceSeconds = 0.5;

    /// <summary>GameConstants StealthDetectionMaximumSpeed; the share a detection starts at (0x1423e0333).</summary>
    public const double DetectionSpeed = 60, DetectionStart = 0.1;

    /// <summary>GameConstants HighAlertEnemiesOnStealthBrokenRadius, …Duration, …DetectionRadiusPluspercent.</summary>
    public const int HighAlertRadius = 80, HighAlertPercent = 30;
    public const double HighAlertSeconds = 8;

    /// <summary>The flag by which the client's calculators know an Ambushing hit.</summary>
    public const string AmbushingFlag = "server_only_skill_gets_ambushing_bonuses";

    private const string StealthBuff = "stealth", HighAlertBuff = "high_alert",
        KeepsUntilReleased = "channelled_skill_does_not_break_stealth_until_channelling_ends";

    private double? _stealthUntil;
    private double _stealthGraceUntil, _stealthFrom, _stealthBrokenAt = double.NegativeInfinity;
    private readonly Dictionary<int, double> _detections = [];
    private readonly Dictionary<int, double> _dulledUntil = [];
    private readonly HashSet<uint> _ambushing = [];      // the skills whose last use was Ambushing
    private uint? _stealthChannel;                       // a use that keeps Stealth until its channelling ends
    private readonly Dictionary<uint, int> _darknessUsed = [];      // what their last use counts as having consumed

    private bool _hasGainedStealth;      // has_gained_stealth, by its name: since the player entered the area (inferred)

    private bool CountsAsFromStealth => BagStat("skills_are_used_from_stealth") != 0 || BagStat("base_skills_count_as_used_from_stealth") != 0;

    public bool InStealth { get { lock (_lock) return _stealthUntil is not null; } }

    /// <summary>How far the i-th monster's detection has come (0: none, 1: found).</summary>
    public double DetectionOf(int i) { lock (_lock) return _detections.GetValueOrDefault(i); }

    internal bool MonsterOnHighAlert(int i, double now) => HasBuff(MonsterId(i), HighAlertBuff, now);

    /// <summary>The player enters Stealth: until it is broken, or for a time (a skill's). In Stealth already: the longer time.</summary>
    internal IEnumerable<byte[]> EnterStealth(double now, double seconds = double.PositiveInfinity, double? graceSeconds = null, uint skillId = 0)
    {
        if (_playerLife <= 0 || seconds <= 0) return [];
        double until = now + seconds * Longer("stealth_duration_+%");
        bool had = _stealthUntil is not null;
        _hasGainedStealth = true;
        _stealthUntil = Math.Max(until, _stealthUntil ?? 0);
        _stealthGraceUntil = Math.Max(_stealthGraceUntil, now + (graceSeconds ?? DetectionGraceSeconds));
        List<byte[]> sent = [.. ApplyBuff(PlayerId, StealthBuff, _stealthUntil.Value - now, now, skillId)];
        if (had) return sent;
        _stealthFrom = now;
        _detections.Clear();
        ForgetCombatStats();
        // "Enemies that are currently fighting you will immediately lose track of you".
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i)) continue;
            var s = _monsterStates[i];
            (s.Aggro, s.Grudge) = (false, null);
            if (s.Target is null && s.Walk.Stop(now) is { } stop) sent.Add(SendWalk(MonsterId(i), s.Walk, stop, now));
            if (InArea(i, Walk.Cell(now), AreaCells(HighAlertRadius), now)) sent.AddRange(ApplyBuff(MonsterId(i), HighAlertBuff, HighAlertSeconds, now, skillId));
        }
        foreach (var trap in (_player.Skills ?? []).Where(s => GemOf(s.Id) is { } g && g.Gem.Is("ThrowsTrap")))
            _skillCooldowns.Refund(trap.Id, now);
        // Teachings of the Brotherhood: the recharge's wait, shorter by so much.
        if (BagStat("consume_all_power_charges_on_entering_stealth_to_gain_reapers_touch_per_power_charge_consumed") is > 0 and var touch)
        {
            sent.AddRange(ConsumeCharges(ChargeTypePoe2.Power, int.MaxValue, now, out int taken));
            sent.AddRange(GainReapersTouch(taken * touch, now));
        }
        sent.AddRange(GainTailwind(skillId, BagStat("gain_X_tailwind_stacks_when_entering_stealth"), now));
        _lastHitAt += BagStat("energy_shield_recharge_current_delay_+ms_on_entering_stealth") / 1000.0;
        return [.. sent, .. BuiltUpChanged(now), .. SupportsOnStealth(skillId, now)];
    }

    /// <summary>The player's Stealth ends; <paramref name="by"/>: the monster that found it.</summary>
    internal IEnumerable<byte[]> BreakStealth(double now, int? by = null)
    {
        if (_stealthUntil is null) return [];
        _stealthUntil = null;
        _stealthGraceUntil = 0;
        _stealthBrokenAt = now;
        _detections.Clear();
        ForgetCombatStats();
        if (by is int i) Provoke(i);
        return [.. EndStalking(now), .. RemoveBuff(PlayerId, StealthBuff), .. BuiltUpChanged(now), .. StealthLost(now)];
    }

    // A use of a skill: what it is to Stealth, and whether it is Ambushing.
    private void NoteStealthUse(uint skillId, double now)
    {
        _ambushing.Remove(skillId);
        _darknessUsed.Remove(skillId);
        if (SkillStatBag(skillId).GetValueOrDefault(KeepsUntilReleased) != 0) _stealthChannel = skillId;
        else StealthUsed(skillId, now);
    }

    // The attack of such a channel begins (or of one that this server plays without a channel).
    private void ChannelLetGo(uint skillId, double now)
    {
        if (_stealthChannel != skillId) return;
        _stealthChannel = null;
        StealthUsed(skillId, now);
    }

    // Such a channel is over without its attack.
    private void ChannelDropped(uint skillId, double now)
    {
        if (_stealthChannel != skillId) return;
        _stealthChannel = null;
        _stormMessages.AddRange(BreakStealth(now));
    }

    private void StealthUsed(uint skillId, double now)
    {
        var gem = GemOf(skillId)?.Gem;
        bool attack = IsAttackUse(skillId);
        bool ambushes = attack || gem is not null && SkillStatBag(skillId).GetValueOrDefault("base_skill_can_ambush") != 0;
        if (ambushes && CountsAsFromStealth) _ambushing.Add(skillId);
        if (_stealthUntil is not null && !KeepsStealth(skillId, gem) && !AttackCoolsDown(skillId, now))
        {
            if (ambushes) _ambushing.Add(skillId);
            _stormMessages.AddRange(BreakStealth(now));
        }
        // "Ambushing Attacks expend all of your Darkness to deal 2% more damage per Darkness expended."
        // Detonate is none, but its text gives its detonations "damage from your Darkness"; that this expends it too is inferred.
        if (!ambushes || AttackCoolsDown(skillId, now)) return;
        int spent = _ambushing.Contains(skillId) ? ExpendForAmbush(now, _stormMessages)
            : attack && DarknessToAmbush(skillId) is > 0 and var some ? SpendDarkness(some, now, _stormMessages) : 0;
        if (spent <= 0) return;
        _ambushing.Add(skillId);
        int counted = _darknessUsed[skillId] = DarknessPoe2.Counted(spent, PassiveStatBag().GetValueOrDefault("skills_count_as_consuming_darkness_amount_+%"),
            SkillStatBag(skillId).GetValueOrDefault("skill_count_as_consuming_darkness_amount_+%_final"));
        _stormMessages.AddRange(RageFromDarkness(skillId, counted, now));
    }

    // Whether a use of the skill is an attack, a gem's or the weapon's own.
    private bool IsAttackUse(uint skillId) => GemOf(skillId)?.Gem is { } gem ? _gemTable.Tags(gem).Contains(Poe2SkillKinds.AttackTag)
        : _player.Skills?.FirstOrDefault(s => s.Id == skillId) is { } own && AttackPoe2.Of(own) is not null;

    private bool KeepsStealth(uint skillId, Poe2Gems.Gem? gem)
    {
        if (gem is null) return false;
        var kind = SkillKind(skillId)?.Info.Kind;
        return gem.Is("DoesNotBreakStealth") || gem.Is("ThrowsTrap") || kind is Poe2SkillKinds.Kind.Mark or Poe2SkillKinds.Kind.Persistent
            || gem.Is("Warcry") && BagStat("your_warcries_do_not_break_stealth") != 0;
    }

    // Whether an attack's hits are Ambushing: its use broke Stealth.
    private bool Ambushes(uint skillId) => _ambushing.Contains(skillId);

    // "taking Hit damage".
    private IEnumerable<byte[]> HitBreaksStealth(int damage, double now) =>
        damage <= 0 || _hitDeflected && BagStat("deflected_hits_do_not_break_stealth") != 0 ? [] : BreakStealth(now);

    /// <summary>How near the i-th monster finds the player, in radius units (0x1427394e0).</summary>
    internal double DetectionRadiusOf(int i, double now)
    {
        // Dulled (Into the Shadows) counts as Blinded; a greater Blind Effect takes more off.
        double greater = MonsterBlinded(i, now) ? 100 * _blinds.GetValueOrDefault(i, (BlindPercent, true)).Percent / BlindPercent - 100 : 0;
        double radius = MonsterBlinded(i, now) || _dulledUntil.TryGetValue(i, out double dulled) && now < dulled
            ? BlindedDetectionRadius * Math.Max(0, 100 - greater) / 100
            : _monsters[i].Object.Rarity == MonsterRarity.Unique ? UniqueDetectionRadius : DetectionRadius;
        int increase = MonsterModStat(i, "stealth_detection_radius_+%") + (MonsterOnHighAlert(i, now) ? HighAlertPercent : 0)
            + (MonsterHaunted(i, now) ? HauntedDetectionPercent : 0);
        // "Enemies within 10 metres of you have {0}% reduced Stealth Detection Range".
        if (BagStat("enemies_in_10m_stealth_detection_radius_+%") is not 0 and var near && Distance(MonsterCell(i, now), Walk.Cell(now)) <= AreaCells(100))
            increase += near;
        return radius * Math.Max(0, 100 + increase) / 100;
    }

    private IEnumerable<byte[]> StealthTick(double now)
    {
        if (_stealthUntil is not double until) return [];
        double passed = Math.Max(0, now - _stealthFrom);
        _stealthFrom = now;
        _skillCooldowns.Shift(passed, id => GemOf(id)?.Gem.Is("TicksCooldownInStealth") != true);
        if (now >= until || _playerLife <= 0) return BreakStealth(now);
        if (now < _stealthGraceUntil || now < _undetectedUntil || BagStat("stealth_undetectable") != 0) return [];
        var player = Walk.Cell(now);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAliveInWorld(i) || DetectionRadiusOf(i, now) is var units && Distance(MonsterCell(i, now), player) > AreaCells(units)
                || !StraightWay(MonsterCell(i, now), player))
            {
                _detections.Remove(i);
                continue;
            }
            if (_sprinting) return ShadeSacrificed(now) ?? BreakStealth(now, i);
            double speed = Math.Min(1, DetectionSpeed / (units / DetectionSeconds));
            double come = _detections.TryGetValue(i, out double had) ? had + passed * speed / DetectionSeconds : DetectionStart;
            if (come >= 1) return ShadeSacrificed(now) ?? BreakStealth(now, i);
            _detections[i] = come;
        }
        return [];
    }
}
