using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The named buffs single unique weapons and shields give: Druidic Prowess, Explosive Rhythm and Fervour, Entropic Wasting, Reckoning,
/// Redblade Ferocity. What each does and its limit are KeywordPopups' and BuffDefinitions'; what those leave open is named as ours.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Druidic Prowess --------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups DruidicProwess: "10% increased Skill Speed and causes Hits with Spell Damage to grant 3 Rage per stack for
    /// 10 seconds. Each stack has an independent duration. Maximum 3 stacks."</summary>
    public const int MostProwess = 3, ProwessSpeed = 10, ProwessRage = 3;
    public const double ProwessSeconds = 10;
    private readonly List<double> _prowess = [];    // when each ends
    private int _rageTowardsGain;

    /// <summary>The Druidic Prowess the player has.</summary>
    public int DruidicProwess(double now) { lock (_lock) return _prowess.Count(t => now < t); }

    // "Gain 1 Druidic Prowess for every {0} total Rage spent".
    private IEnumerable<byte[]> ProwessOfRage(int spent, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "gain_druidic_prowess_per_X_rage_spent") is not (> 0 and var each)) return [];
        _rageTowardsGain += spent;
        int gained = _rageTowardsGain / each;
        _rageTowardsGain %= each;
        return GainProwess(gained, now);
    }

    private IEnumerable<byte[]> GainProwess(int gained, double now)
    {
        if (gained <= 0) return [];
        for (int k = 0; k < Math.Min(gained, MostProwess); k++)
        {
            if (_prowess.Count >= MostProwess) _prowess.RemoveAt(0);     // the oldest makes room (ours)
            _prowess.Add(now + ProwessSeconds);
        }
        return ProwessChanged(now);
    }

    private IEnumerable<byte[]> ProwessChanged(double now)
    {
        ForgetCombatStats();
        return [.. _prowess.Count == 0 ? RemoveBuff(PlayerId, "druidic_prowess") : ApplyBuff(PlayerId, "druidic_prowess", _prowess[^1] - now, now, stacks: _prowess.Count), .. BuiltUpChanged(now)];
    }

    private void ProwessSpellHit(double now)
    {
        if (_prowess.Count > 0 && _hitBy is null) _stormMessages.AddRange(AddRage(ProwessRage * _prowess.Count, now));
    }

    // ---- Explosive Rhythm and Fervour -------------------------------------------------------------------------------

    /// <summary>KeywordPopups ExplosiveRhythm: "Each Explosive Rhythm Buff grants 10% increased Cooldown Recovery Rate to your Grenade
    /// Skills"; ExplosiveFervour: 15 % increased Attack Speed for each different Grenade Skill used Recently, Grenade Skills do not expend
    /// their Cooldown and fire one more projectile, Grenades explode on any impact, and no Rhythm is gained; for the item's 10 seconds.</summary>
    public const int MostRhythm = 10, RhythmCooldown = 10, FervourSpeed = 15;
    public const double FervourSeconds = 10;
    private int _rhythm, _grenadesUsed;
    private double _fervourUntil = double.NegativeInfinity;
    private readonly Dictionary<uint, double> _grenadeUsedAt = [];

    /// <summary>The Explosive Rhythm the player has, and whether Explosive Fervour is on.</summary>
    public (int Rhythm, bool Fervour) GrenadeRhythm(double now) { lock (_lock) return (_rhythm, now < _fervourUntil); }

    private bool Fervour(double now) => now < _fervourUntil;

    // A grenade skill is used: "Gain 1 Explosive Rhythm every {0} time you use a Grenade Skill / Remove all on reaching 10 to gain
    // Explosive Fervour for 10 Seconds".
    private void GrenadeUsed(uint skillId, Poe2Gems.Gem gem, double now)
    {
        if (!gem.Is("Grenade")) return;
        _grenadeUsedAt[skillId] = now;
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "gain_stack_of_disorderly_conduct_every_x_grenade_skills_used") is not (> 0 and var every)) return;
        if (Fervour(now)) { ForgetCombatStats(); _stormMessages.AddRange(BuiltUpChanged(now)); return; }
        if (++_grenadesUsed < every) return;
        _grenadesUsed = 0;
        ForgetCombatStats();
        if (++_rhythm < MostRhythm)
        {
            _stormMessages.AddRange([.. ApplyBuff(PlayerId, "disorderly_conduct", double.PositiveInfinity, now, stacks: _rhythm), .. BuiltUpChanged(now)]);
            return;
        }
        (_rhythm, _fervourUntil) = (0, now + FervourSeconds);
        _stormMessages.AddRange([.. RemoveBuff(PlayerId, "disorderly_conduct"), .. BuiltUpChanged(now)]);
    }

    // ---- Entropic Wasting -------------------------------------------------------------------------------------------

    /// <summary>BuffDefinitions entropic_wasting: BuffLimit 10.</summary>
    public const int MostWasting = 10;
    private int _entropicWasting;
    private double _nextWasting = double.NaN, _perfectAt = double.NegativeInfinity;

    /// <summary>The Entropic Wasting the player has.</summary>
    public int EntropicWasting { get { lock (_lock) return _entropicWasting; } }

    // "Gain 1 Entropic Wasting every {0} seconds if you haven't Perfectly Timed a Skill Recently".
    private IEnumerable<byte[]> WastingTick(Dictionary<string, int> s, double now)
    {
        if (S(s, "gain_a_stack_of_entropic_wasting_every_x_ms_unless_you_have_perfectly_timed_a_skill_recently") is not (> 0 and var ms))
        {
            _nextWasting = double.NaN;
            return _entropicWasting == 0 ? [] : LoseWasting();
        }
        if (double.IsNaN(_nextWasting)) _nextWasting = now + ms / 1000.0;
        if (now < _nextWasting) return [];
        _nextWasting = now + ms / 1000.0;
        if (now - _perfectAt < RecentlySeconds || _entropicWasting >= MostWasting) return [];
        _entropicWasting++;
        return ApplyBuff(PlayerId, "entropic_wasting", double.PositiveInfinity, now, stacks: _entropicWasting);
    }

    private IEnumerable<byte[]> LoseWasting()
    {
        _entropicWasting = 0;
        return RemoveBuff(PlayerId, "entropic_wasting");
    }

    // A skill was timed perfectly: "Lose all Entropic Wasting when you Perfectly Time a Skill".
    private void PerfectlyTimed(double now)
    {
        _perfectAt = now;
        if (_entropicWasting > 0 && S(PassiveStatBag(), "remove_all_entropic_wasting_on_perfectly_timing_a_skill") != 0) _stormMessages.AddRange(LoseWasting());
    }

    // ---- Reckoning --------------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups Reckoning: "grants your Strikes Splash Damage with 20% more area of effect per stack. Lose all stacks of
    /// Reckoning when you use a Strike Skill. Maximum 10 stacks".</summary>
    public const int MostReckoning = 10, ReckoningArea = 20;
    private int _reckoning;

    /// <summary>The Reckoning the player has.</summary>
    public int Reckoning { get { lock (_lock) return _reckoning; } }

    // "Gain {0} Reckoning when Hit by an Enemy".
    private IEnumerable<byte[]> GainReckoning(double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "gain_X_reckoning_when_hit") is not (> 0 and var gain)) return [];
        _reckoning = Math.Min(MostReckoning, _reckoning + gain);
        return ApplyBuff(PlayerId, "reckoning", double.PositiveInfinity, now, stacks: _reckoning);
    }

    private int TakeReckoning(Poe2Gems.Gem gem)
    {
        if (_reckoning == 0 || !gem.Is("Strike") && !gem.Is("MeleeSingleTarget")) return 0;
        int had = _reckoning;
        _reckoning = 0;
        _stormMessages.AddRange(RemoveBuff(PlayerId, "reckoning"));
        return had;
    }

    // ---- Redblade Ferocity ------------------------------------------------------------------------------------------

    private double _ferocityUntil = double.NegativeInfinity;

    /// <summary>Whether the player has Redblade Ferocity: "a buff that causes your Shield Skills to always Critically Hit".</summary>
    public bool RedbladeFerocity(double now) => now < _ferocityUntil;

    // "Gain Redblade Ferocity for {1} seconds when your Warcry counts at least {0} Power".
    private IEnumerable<byte[]> FerocityOfWarcry(int power, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "unique_shield_redblade_banner_warcry_power_threshold") is not (> 0 and var least) || power < least) return [];
        double seconds = S(PassiveStatBag(), "unique_shield_redblade_banner_ferocity_duration_ms") / 1000.0;
        _ferocityUntil = now + seconds;
        return ApplyBuff(PlayerId, "redblade_ferocity", seconds, now);
    }

    private bool FerocityCrits(uint skillId, double now) => RedbladeFerocity(now) && _hitBy is null && GemOf(skillId)?.Gem.Is("ShieldSkill") == true;

    // ---- All of them ------------------------------------------------------------------------------------------------

    // What they add to the player's stats (BuiltUpModifiers).
    private IEnumerable<(string Id, uint Key, int Value)> UniqueBuffModifiers()
    {
        foreach (var stat in ShieldModifiers().Concat(ShrineModifiers()).Concat(CopiedModifierStats())) yield return stat;
        if (_pinnacleDamage != 0) yield return (PinnacleDamage, 22228, _pinnacleDamage);
        foreach (var stat in FeastModifiers()) yield return stat;
        foreach (var stat in SacramentModifiers()) yield return stat;
        if (_prowess.Count > 0) yield return ("skill_speed_+%", StatKeyOf("skill_speed_+%"), ProwessSpeed * _prowess.Count);
        if (_rhythm > 0) yield return ("grenade_skill_cooldown_speed_+%", Poe2Build.Stat(19275), RhythmCooldown * _rhythm);
        if (_fervourUntil > observationTime && _grenadeUsedAt.Values.Count(t => observationTime - t < RecentlySeconds) is > 0 and var kinds)
            yield return ("attack_speed_+%", StatKeyOf("attack_speed_+%"), FervourSpeed * kinds);
        if (_fervourUntil > observationTime) yield return ("grenade_skill_number_of_additional_projectiles", Poe2Build.Stat(19282), 1);
    }

    private bool _fervourWas;
    private int _fervourKinds;

    private IEnumerable<byte[]> UniqueBuffTick(Dictionary<string, int> s, double now)
    {
        if (_prowess.RemoveAll(t => now >= t) > 0) foreach (var m in ProwessChanged(now)) yield return m;
        OverloadTick(now);
        foreach (var m in RaisedShieldTick(s, now)) yield return m;
        foreach (var m in FlameTick(s, now)) yield return m;
        foreach (var m in ShrineTick(s, now)) yield return m;
        foreach (var m in CopiedModifiersTick(now)) yield return m;
        foreach (var m in WeaponSurgeTick(now)) yield return m;
        foreach (var m in PinnacleTick(now)) yield return m;
        foreach (var m in FeastTick(now)) yield return m;
        foreach (var m in SacramentTick(now)) yield return m;
        foreach (var m in FragmentTick(s, now)) yield return m;
        foreach (var m in WastingTick(s, now)) yield return m;
        int kinds = Fervour(now) ? _grenadeUsedAt.Values.Count(t => now - t < RecentlySeconds) : 0;
        if (_fervourWas == Fervour(now) && kinds == _fervourKinds) yield break;
        (_fervourWas, _fervourKinds) = (Fervour(now), kinds);
        ForgetCombatStats();
        foreach (var m in BuiltUpChanged(now)) yield return m;
    }
}
