using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's endurance, frenzy and power charges (PORTING-POE2.md, wave 83; <see cref="SkillChargesPoe2"/>). A gain
/// shows the type's charge buff (0x1eb, BuffDefinitions frenzy_charge / power_charge / endurance_charge) with the count
/// in its stacks and the time left; a use of a skill that consumes a type (<see cref="SkillChargesPoe2.ConsumedBy"/>)
/// takes them in K0's engine before the behaviour runs, which reads how many with <see cref="ConsumedCharges"/>; the buff
/// goes (0x1ec) or is shown again with the rest. All end together when the type's timer runs out (the buff's own end).
/// The sources (kills, heavy stuns, skills, supports, passives, charms) are wave 95's (InstanceSessionPoe2.ChargeSources.cs);
/// <see cref="GainCharges"/> is the entry for them (and for tests).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal readonly SkillChargesPoe2 _charges = new();
    private readonly int[] _consumedCharges = new int[3];

    /// <summary>The player's charges of a type at <paramref name="now"/>.</summary>
    public int Charges(ChargeTypePoe2 type, double now) { lock (_lock) return _charges.Count(type, now); }

    /// <summary>How many charges of a type the use being played consumed (0 when it took none): for the behaviours
    /// whose effect scales with them.</summary>
    internal int ConsumedCharges(ChargeTypePoe2 type) => _consumedCharges[(int)type];

    /// <summary>Gives the player <paramref name="amount"/> charges of a type (up to the maximum; the timer is refreshed)
    /// and returns the charge buff with the new count. Takes the session's lock.</summary>
    public IReadOnlyList<byte[]> GainCharges(ChargeTypePoe2 type, int amount, double now)
    {
        lock (_lock) return [.. GainChargesNow(type, amount, now)];
    }

    // Wave 95: the maximum, the duration and the gain modifiers come from the player's stats (ChargeSources.cs).
    internal IEnumerable<byte[]> GainChargesNow(ChargeTypePoe2 type, int amount, double now) => GainChargesWithStats(type, amount, now, null);

    /// <summary>Whether the charges of a mark, of a use that ends Parried, of a perfectly timed hit and of Blood Rage are their skill's, so that
    /// its supports (Charge Profusion, Lunar Bombardment) and its quality count (<c>Game_POE2_SKILL_CHARGES=0</c>: nobody's).</summary>
    public static bool SkillCharges { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SKILL_CHARGES") != "0";

    private IEnumerable<byte[]> GainSkillCharges(uint skillId, ChargeTypePoe2 type, int amount, double now) =>
        GainChargesWithStats(type, amount, now, null, SkillCharges ? SkillStatBag(skillId) : null);

    private const string KeepsCharges = "charge_skip_consume_chance_%", KeepsPowerCharges = "base_power_charge_skip_consume_chance_%";

    // Takes up to `most` charges of a type: the buff goes, or comes back with the rest and its time left.
    // `keep`: the chance of each not to be removed though it counts (Perpetual Charge).
    internal IEnumerable<byte[]> ConsumeCharges(ChargeTypePoe2 type, int most, double now, out int taken, int keep = 0)
    {
        taken = Math.Min(most, _charges.Count(type, now));
        if (taken > 0) _chargesConsumed[(int)type].Add(now, taken);      // one that is kept counts as consumed too
        if (taken > 0) GainSurges(taken, now);
        List<byte[]> recovered = taken > 0 ? [.. RecoverForCharges(type, taken), .. StacksForCharges(type, taken, now), .. SurgesOfCharges(taken, now)] : [];
        if (Poe2PassiveStats.Enabled) keep += PassiveStatBag().GetValueOrDefault(KeepsCharges);
        int gone = Enumerable.Range(0, taken).Count(_ => !Roll(keep));
        if (gone == 0) return recovered;
        _charges.Consume(type, gone, now);
        int left = _charges.Count(type, now);
        return [.. recovered, .. left > 0
            ? ApplyBuff(PlayerId, SkillChargesPoe2.BuffId(type), _charges.Ends(type) - now, now, stacks: left)
            : RemoveBuff(PlayerId, SkillChargesPoe2.BuffId(type))];
    }

    // "Recover {0}% of maximum Life for each Endurance Charge consumed", "of maximum Mana when you consume a Power Charge" (each one).
    private List<byte[]> RecoverForCharges(ChargeTypePoe2 type, int taken)
    {
        if (!Poe2PassiveStats.Enabled || _playerLife <= 0) return [];
        var stats = PassiveStatBag();
        if (type == ChargeTypePoe2.Endurance && stats.GetValueOrDefault("recover_%_life_per_endurance_charge_consumed") is > 0 and var life && _playerLife < LifeKept() && !LifeHeld)
        {
            _playerLife = Math.Min(LifeKept(), _playerLife + (int)(_maximumLife * (long)life * taken / 100));
            return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife)];
        }
        if (type == ChargeTypePoe2.Power && stats.GetValueOrDefault("recover_x%_of_maximum_mana_when_you_consume_a_power_charge") is > 0 and var mana && _playerMana < _maximumMana && !OnlyRegeneratesMana)
        {
            _playerMana = Math.Min(_maximumMana, _playerMana + (int)(_maximumMana * (long)mana * taken / 100));
            return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool)];
        }
        return [];
    }

    /// <summary>Thrilling Chase: "Benefits from consuming Frenzy Charges for your Skills have 50% chance to be doubled". The skill
    /// counts the charges it took twice; the charges are gone once. Heightened Charges: the same for every charge of its skill, one
    /// chance with the player's (inferred). What only asks whether a charge was consumed (Ferocity) stays as it is
    /// (0x141d81537).</summary>
    private int ChargeBenefit(ChargeTypePoe2 type, int taken, uint skillId)
    {
        if (taken <= 0) return taken;
        taken += ChargesCountedMore(type, skillId);
        int chance = (type == ChargeTypePoe2.Frenzy ? PassiveStatBag().GetValueOrDefault("chance_%_to_double_effect_of_removing_frenzy_charges") : 0)
            + GemModifiers(skillId).Stat("chance_%_to_double_effect_of_removing_charges");
        return chance > 0 && ChargeRandom.NextDouble() * 100 < chance ? taken * 2 : taken;
    }

    // K0's engine, after the cost and the cooldown: the charges the cast's skill and supports consume.
    private List<byte[]> ConsumeSkillCharges(SkillCastPoe2 cast, double now)
    {
        Array.Clear(_consumedCharges);
        var sent = new List<byte[]>();
        var own = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in cast.Effect?.Sets ?? []) { own.UnionWith(set.Stats.Keys); own.UnionWith(set.Flags); }
        foreach (var set in cast.Combat?.Sets ?? []) own.UnionWith(set.Stats.Keys);
        var modifiers = cast.Supports.Count > 0 ? ModifiersOf(cast).Stats : [];
        // What the supports ask for was taken with the cost (ConsumeSupportCharges); here they only forbid or keep.
        var supports = modifiers.Keys.Where(k => k.StartsWith("cannot_consume", StringComparison.Ordinal));
        foreach (var (type, most) in SkillChargesPoe2.ConsumedBy(own, supports))
        {
            int keep = modifiers.GetValueOrDefault(KeepsCharges);
            if (type == ChargeTypePoe2.Power) keep += cast.Effect?.Sets?.Sum(s => s.Stats.GetValueOrDefault(KeepsPowerCharges)) ?? 0;   // Hollow Form's quality
            sent.AddRange(ConsumeCharges(type, most, now, out int taken, keep));
            _consumedCharges[(int)type] = ChargeBenefit(type, taken, cast.SkillId);
        }
        return sent;
    }

    // What the last use of a skill took for its supports, by type.
    private readonly Dictionary<uint, int[]> _supportCharges = [];

    /// <summary>1.0 stats the client's action reads from the skill's record when it starts (0x141d81460): one charge each, and
    /// what it gives (the speed of the action, a critical chance the damage calculation reads).</summary>
    internal static readonly (string Stat, uint Key)[] SupportChargeStats100 =
    [
        ("support_consume_X_endurance_charges_on_use", 0x4f4du), ("skill_consume_frenzy_charge_to_gain_skill_speed_+%_final", 0x4e62u),
        ("skill_consume_frenzy_charge_to_armour_break_for_%_of_physical_damage", 0x555eu),
        ("skill_consume_power_charge_to_gain_critical_strike_chance_+%_final", 0x4e53u), ("support_consume_power_charge_to_gain_curse_duration_+%_final", 0x506fu),
    ];

    // With the cost of every use, an attack's as well as a spell's or a curse's: the charges its supports consume. Loading a
    // crossbow and a channel that goes on take none.
    private IEnumerable<byte[]> ConsumeSupportCharges(uint skillId, double now)
    {
        if (_channel is { Until: null } on && on.Skill == skillId || Loads(skillId)) return [];
        _supportCharges.Remove(skillId);
        var m = GemModifiers(skillId);
        if (m.IsEmpty) return [];
        var sent = new List<byte[]>();
        foreach (var (type, most) in SkillChargesPoe2.ConsumedBy([], m.Stats.Keys))
        {
            int count = type == ChargeTypePoe2.Endurance && m.Stat("support_consume_X_endurance_charges_on_use") is > 0 and var own ? own : most;
            sent.AddRange(ConsumeCharges(type, count, now, out int taken, m.Stat(KeepsCharges)));
            if (!_supportCharges.TryGetValue(skillId, out var by)) _supportCharges[skillId] = by = new int[3];
            by[(int)type] = ChargeBenefit(type, taken, skillId);
        }
        // Rally: "recover X % of maximum Life per Endurance Charge consumed".
        if (m.Stat("consume_endurance_charges_on_use_to_recover_%_maximum_life_per_charge") * SupportCharges(skillId, ChargeTypePoe2.Endurance) is > 0 and var percent
            && _playerLife > 0 && _playerLife < LifeKept() && !LifeHeld)
        {
            _playerLife = Math.Min(LifeKept(), _playerLife + (int)(_maximumLife * (long)percent / 100));
            sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
        }
        return sent;
    }

    private int SupportCharges(uint skillId, ChargeTypePoe2 type) => _supportCharges.TryGetValue(skillId, out var by) ? by[(int)type] : 0;

    // A support's value that needs the charge its last use consumed: 0 without it.
    private int WithCharge(uint skillId, ChargeTypePoe2 type, string stat) => SupportCharges(skillId, type) > 0 ? GemModifiers(skillId).Stat(stat) : 0;

    // Ferocity: "more skill speed"; the client divides the action's time by the same factor.
    private double ChargedSpeed(uint skillId) => (1 + WithCharge(skillId, ChargeTypePoe2.Frenzy, "skill_consume_frenzy_charge_to_gain_skill_speed_+%_final") / 100.0) * CadenceSpeed(skillId) * ShiftingSpeed(skillId) * FellingSpeed(skillId);   // Rage III's: SupportsPoe2.Modifiers

    // Potential: "more Critical Hit chance".
    private double ChargedCritical(uint skillId) => 1 + WithCharge(skillId, ChargeTypePoe2.Power, "skill_consume_power_charge_to_gain_critical_strike_chance_+%_final") / 100.0;

    // Whether the use only loads the crossbow.
    private bool Loads(uint skillId) => (BoltsNow(skillId) <= 0 || !_shoots) && GemOf(skillId) is { } g && AttacksPoe2.ShapeOf(g.Gem, GemCombat(skillId)) == AttackShapePoe2.Ammo;
}
