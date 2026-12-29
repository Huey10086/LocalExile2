using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What a raised unique shield does to those before it (Window to Paradise, Eyes of the Runefather), and the Sacrificial Flames that
/// Oro's Sacrifice counts.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- The raised shield ------------------------------------------------------------------------------------------

    /// <summary>"Inflict Elemental Exposure to enemies 3 metres in front of you for 4 seconds, every 0.25 seconds while Raised".</summary>
    private const int WindowUnits = 30;
    private const double WindowEvery = 0.25;

    /// <summary>KeywordPopups RunefathersChallenge: "a Debuff which raises the Power of affected targets by 5". It names no duration,
    /// nor does BuffDefinitions' row: it lasts while they live (inferred).</summary>
    public const int ChallengePower = 5;
    private const double ChallengeEvery = 2;    // "no more than once every 2 seconds"

    private double _bastionAt = double.NegativeInfinity;
    private double _windowAt = double.NegativeInfinity, _challengedAt = double.NegativeInfinity;
    private readonly HashSet<int> _challenged = [];
    private int _boasts;

    /// <summary>The Runefather's Boasts the player has: each +1 to Armour, Evasion Rating and Stun Threshold.</summary>
    public int RunefathersBoasts { get { lock (_lock) return _boasts; } }

    /// <summary>Whether the i-th monster has the Runefather's Challenge.</summary>
    public bool MonsterChallenged(int i) { lock (_lock) return _challenged.Contains(i); }

    // Those in the half circle before the shield (ours: no text or stat gives the width of "in front"): it faces where it was raised to.
    private IEnumerable<int> BeforeTheShield(SkillCastPoe2 block, int units, double now)
    {
        var from = Walk.Cell(now);
        double radius = AreaCells(units);
        return Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, from, radius, now)
            && MonsterCell(i, now) is var c && (double)(c.X - from.X) * block.Aim.X + (double)(c.Y - from.Y) * block.Aim.Y >= 0).ToList();
    }

    // Raised (RaiseBlock): a targe is with Parry (Eyes of the Runefather is one).
    private IEnumerable<byte[]> OnShieldRaised(SkillCastPoe2 block, double now)
    {
        if (!Poe2PassiveStats.Enabled || now - _challengedAt < ChallengeEvery
            || S(PassiveStatBag(), "apply_ancients_challenge_in_front_facing_radius_on_raise_shield") is not (> 0 and var units)) yield break;
        _challengedAt = now;
        foreach (int i in BeforeTheShield(block, units, now)) foreach (var m in ChallengeMonster(i, now)) yield return m;
    }

    private IEnumerable<byte[]> RaisedShieldTick(IReadOnlyDictionary<string, int> s, double now)
    {
        if (_block is not { } block) yield break;
        // Bastion of Light and Window of Paradise can be active at the same time.
        if (RaiseShieldHeld && ShieldUp(now) && now - _bastionAt >= 0.25
            && S(s, "inflict_blind_on_enemies_within_x_meters_while_shield_is_raised") is > 0 and var metres)
        {
            _bastionAt = now;
            foreach (int i in BeforeTheShield(block, metres * 10, now))
                if (MonsterTargetable(i, now))
                    foreach (var m in BlindMonster(i, now, block.SkillId)) yield return m;
        }
        if (now - _windowAt < WindowEvery || S(s, "unique_shield_window_of_paradise_apply_elemental_exposure_while_raised") == 0) yield break;
        _windowAt = now;
        foreach (int i in BeforeTheShield(block, WindowUnits, now)) foreach (var m in ExposeMonster(i, ExposureSeconds, now)) yield return m;
    }

    private IEnumerable<byte[]> ChallengeMonster(int i, double now) =>
        MonsterAlive(i) && _challenged.Add(i) ? ApplyBuff(MonsterId(i), "ancients_challenge", double.PositiveInfinity, now, values: [ChallengePower]) : [];

    // "Off-hand Hits inflict Runefather's Challenge": the shield's own attacks are the off hand's.
    private IEnumerable<byte[]> ChallengeOnHit(int i, IReadOnlyDictionary<string, int> s, uint skillId, double now) =>
        S(s, "off_hand_apply_ancients_challenge_on_hit") != 0 && GemOf(skillId)?.Gem.Is("ShieldSkill") == true ? ChallengeMonster(i, now) : [];

    // "Gain 1 Runefather's Boast per Power of targets affected by Runefather's Challenge you kill". They are "lost when you die or
    // change area" (a new area is a new session).
    private void BoastOfKill(int i, double now)
    {
        if (!_challenged.Contains(i)) return;
        int power = WholePower(i);
        _challenged.Remove(i);
        if (_hitBy is not null || !Poe2PassiveStats.Enabled || S(PassiveStatBag(), "runefathers_boast_maximum_stacks") is not (> 0 and var most) || _boasts >= most) return;
        _boasts = Math.Min(most, _boasts + power);
        _stormMessages.AddRange(ApplyBuff(PlayerId, "runefathers_boast_stack", double.PositiveInfinity, now, stacks: _boasts, values: [_boasts, _boasts, _boasts]));
        ForgetCombatStats();
        _stormMessages.AddRange(BuiltUpChanged(now));
    }

    // ---- Sacrificial Flame ------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups SacrificialFlame: "Maximum 3 Sacrificial Flame. Sacrificial Flame expires if you do not gain any for 12
    /// seconds."</summary>
    public const int MostSacrificialFlames = 3;
    public const double SacrificialFlameSeconds = 12;
    private int _flames;
    private double _flamesUntil = double.NegativeInfinity, _flameChargeAt = double.PositiveInfinity;

    /// <summary>The Sacrificial Flames the player has.</summary>
    public int SacrificialFlames { get { lock (_lock) return _flames; } }

    // Infernal Step's gain_1_sacrificial_flame_on_skill_use: it counts from the next use on (ours, as Gathering Winds' Tailwind).
    private IEnumerable<byte[]> GainFlame(Poe2Gems.Gem gem, double now)
    {
        if (gem.Effect.Sets is not [var main, ..] || !main.Flags.Contains("gain_1_sacrificial_flame_on_skill_use")) return [];
        _flamesUntil = now + SacrificialFlameSeconds;
        bool more = _flames < MostSacrificialFlames;
        if (more)
        {
            if (++_flames == MostSacrificialFlames) _flameChargeAt = double.NaN;
            ForgetCombatStats();
        }
        return [.. ApplyBuff(PlayerId, "sacrificial_flame", SacrificialFlameSeconds, now, stacks: _flames), .. more ? BuiltUpChanged(now) : []];
    }

    // "Gain 1 Frenzy Charge every {0} second while at maximum Sacrificial Flame", and the flames' end.
    private IEnumerable<byte[]> FlameTick(IReadOnlyDictionary<string, int> s, double now)
    {
        if (_flames == 0) yield break;
        if (now >= _flamesUntil)
        {
            (_flames, _flameChargeAt) = (0, double.PositiveInfinity);
            ForgetCombatStats();
            foreach (var m in BuiltUpChanged(now)) yield return m;
            yield break;
        }
        if (_flames < MostSacrificialFlames || S(s, "gain_frenzy_charge_every_x_ms_at_maximum_sacrificial_flame") is not (> 0 and var ms)) yield break;
        if (double.IsNaN(_flameChargeAt)) _flameChargeAt = now + ms / 1000.0;
        if (now < _flameChargeAt) yield break;
        _flameChargeAt += ms / 1000.0;
        foreach (var m in GainChargesWithStats(ChargeTypePoe2.Frenzy, 1, now, null)) yield return m;
    }

    // ---- All of them ------------------------------------------------------------------------------------------------

    private IEnumerable<(string Id, uint Key, int Value)> ShieldModifiers()
    {
        if (_boasts > 0)
        {
            yield return ("base_physical_damage_reduction_rating", 111, _boasts);
            yield return ("base_evasion_rating", 114, _boasts);
            yield return ("stun_threshold_+", Poe2Build.Stat(18110), _boasts);
        }
        if (_flames > 0) yield return ("sacrificial_flame_count", Poe2Build.Stat(27307), _flames);
    }

    private void ForgetShieldBuffs()
    {
        (_boasts, _flames, _flameChargeAt) = (0, 0, double.PositiveInfinity);
        ForgetShrines();
        _copiedModifiers.Clear();
        ForgetCombatStats();
    }
}
