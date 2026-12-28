using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skills that unique boots trigger, through the ways of the weapons' (InstanceSessionPoe2.UniqueWeaponTriggers.cs): Mountain's Wake
/// of Kaom's Roots by standing and moving, Thunderous Impact of Thunderstep where a leap lands, Decompose of Corpsewade by walking
/// (InstanceSessionPoe2.SpellGas.cs). And of Lightning Coil: Valako's Charge by
/// the lightning damage taken.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string MountainsWakeStat = "unique_kaoms_roots_trigger_mountains_wake_every_X_ms_while_moving", MountainsWakeEffect = "TriggeredMountainsWakePlayer";
    internal const string ThunderousImpactStat = "unique_trigger_thunderous_impact_on_landing", ThunderousImpactEffect = "TriggeredThunderousImpactPlayer";
    // unyielding_stance is the buff whose name is Crushing Pressure; its BuffLimit is the text's 15.
    private const string PressureStat = "unique_kaoms_roots_gain_unyielding_stance_every_X_ms_while_not_moving", PressureBuff = "unyielding_stance";
    private const int MaximumPressure = 15;

    private int _pressure;
    private double _pressureTimer, _itemTriggersFrom = double.NaN;
    private bool _pressureMoves;
    private (double X, double Y)? _pressureAt;

    /// <summary>The player's Crushing Pressure.</summary>
    public int CrushingPressure { get { lock (_lock) return _pressure; } }

    private static int ItemSkillNumber(string effect) => Array.FindIndex(ItemSkills.All, k => k.Effect == effect);

    private IEnumerable<byte[]> ItemTriggersTick(double now)
    {
        double passed = double.IsNaN(_itemTriggersFrom) ? 0 : Math.Max(0, now - _itemTriggersFrom);
        _itemTriggersFrom = now;
        if (_sprinting) _sprintedAt = now;
        return [.. MountainsWakeTick(passed, now), .. ValakosChargeTick(now), .. DecomposeTick(now)];
    }

    // "Gain 1 Crushing Pressure every 0.25 seconds while stationary, up to a maximum of 15. Consume 1 Crushing Pressure to Trigger Mountain's
    // Wake every 0.2 seconds while moving": where the player is then. The first of each comes one interval after the change (inferred).
    private IEnumerable<byte[]> MountainsWakeTick(double passed, double now)
    {
        var sent = new List<byte[]>();
        int gain = 0, use = 0;
        if (_playerLife > 0 && ItemSkill(ItemSkillNumber(MountainsWakeEffect)) is not null)
            (gain, use) = (WeaponLocal(Poe2Equipment.BootsRow, PressureStat), WeaponLocal(Poe2Equipment.BootsRow, MountainsWakeStat));
        if (gain <= 0 || use <= 0)
        {
            if (_pressure > 0) sent.AddRange(RemoveBuff(PlayerId, PressureBuff));
            (_pressure, _pressureTimer, _pressureAt) = (0, 0, null);
            return sent;
        }
        var at = Walk.Position(now);
        bool moves = _pressureAt is { } last && (Math.Abs(last.X - at.X) > 1e-6 || Math.Abs(last.Y - at.Y) > 1e-6);
        _pressureAt = (at.X, at.Y);
        if (moves != _pressureMoves) (_pressureMoves, _pressureTimer) = (moves, 0);
        _pressureTimer += passed;
        double every = (moves ? use : gain) / 1000.0;
        int before = _pressure;
        for (; _pressureTimer >= every - 1e-9; _pressureTimer -= every)
        {
            if (!moves) { _pressure = Math.Min(MaximumPressure, _pressure + 1); continue; }
            if (_pressure == 0) continue;
            _pressure--;
            sent.AddRange(SlamHere(ItemSkillNumber(MountainsWakeEffect), now));
        }
        if (_pressure == before) return sent;
        sent.AddRange(_pressure == 0 ? RemoveBuff(PlayerId, PressureBuff) : ApplyBuff(PlayerId, PressureBuff, double.PositiveInfinity, now, stacks: _pressure));
        return sent;
    }

    // The k-th skill as a slam where the player is, with its aftershocks.
    private List<byte[]> SlamHere(int k, double now, Func<AttackUse, AttackUse>? change = null)
    {
        var sent = new List<byte[]>();
        if (TriggerItemSkill(k, -1, now, sent) is null || ItemAttack(k, now) is not { } use) return sent;
        if (change is not null) use = change(use);
        var at = Walk.Cell(now);
        double radius = SetRadius(use, 0);
        sent.AddRange(AttackArea(use, 0, at, radius, now));
        var (min, max) = use.Damage(0);
        AfterSlam(use, new SkillHit(now, at, null, radius + AreaSlack, false, min, max, 0, null, 0, Use: use), at, now);
        return sent;
    }

    // ---- Lightning Coil ----

    // The modifier that grants it names no other stat (its value is the look of the hits taken).
    internal const string ValakosChargeStat = "lightning_coil_replace_damage_hit_effect_index", ValakosChargeEffect = "ValakosChargePlayer";
    private double _valakosCharge;

    /// <summary>The lightning damage that has built up for Valako's Charge.</summary>
    public double ValakosCharge { get { lock (_lock) return _valakosCharge; } }

    // "Triggers after you take a total of {0} Lightning Hit Damage" (cast_on_damage_taken_threshold): of hits alone, by what they took after
    // the defences, as the charms count it (inferred).
    private void ChargeUp(int amount)
    {
        if (ItemSkill(ItemSkillNumber(ValakosChargeEffect)) is not null) _valakosCharge += amount;
    }

    // "Reaching full charge expends all charge to Trigger this skill, creating a Chaining lightning bolt that arcs to nearby enemies": within
    // the skill's radius. While it cools down, or no enemy is near, the charge stays (inferred).
    private IEnumerable<byte[]> ValakosChargeTick(double now)
    {
        var sent = new List<byte[]>();
        if (_valakosCharge <= 0) return sent;
        int k = ItemSkillNumber(ValakosChargeEffect);
        if (_playerLife <= 0 || ItemSkill(k) is not { } own) { _valakosCharge = 0; return sent; }
        if (_valakosCharge < TriggerChance(own, "cast_on_damage_taken_threshold")) return sent;
        var from = Walk.Cell(now);
        if (SpellNearest(from, AreaCells(TriggerChance(own, "active_skill_base_area_of_effect_radius")), [], now, line: true) is not int first
            || TriggerItemSpell(k, first, MonsterCell(first, now), now, sent) is not { } bolt || PartOf(bolt, "ValakosChargeArcPlayer") is not { } arc) return sent;
        _valakosCharge = 0;
        sent.AddRange(SpellChain(bolt, arc, from, first, arc.Chains, now));
        return sent;
    }

    // ---- Thunderstep ----

    private double _sprintedAt = double.NegativeInfinity;

    // "Recently" is the past 4 seconds (KeywordPopups Recently).
    private bool SprintedRecently(double now) => now - _sprintedAt <= 4;

    // "Skills which leap into the air Trigger Thunderous Impact when you land".
    private IEnumerable<byte[]> ThunderousLanding(double now) => ItemSkill(ItemSkillNumber(ThunderousImpactEffect)) is null ? []
        : SlamHere(ItemSkillNumber(ThunderousImpactEffect), now, use => SprintedRecently(now) ? use with { AreaMore = use.Value(0, "skill_area_of_effect_+%_final_if_sprinted_recently") } : use);

    // slam_aftershocks_+_if_sprinted_recently: so many more than the chance gives.
    private int SprintAftershocks(AttackUse use, double now) => SprintedRecently(now) ? use.Value(0, "slam_aftershocks_+_if_sprinted_recently") : 0;
}
