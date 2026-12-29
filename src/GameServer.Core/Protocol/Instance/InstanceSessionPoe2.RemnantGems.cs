namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Spirit gems that leave remnants (1.0; the remnants themselves: InstanceSessionPoe2.Infusions.cs). Mana Remnants: "enemies you
/// kill affected by Elemental Ailments have a chance to spawn a Mana Remnant (25 %), and Critically Hitting a target with Elemental
/// Ailments spawns a Mana Remnant every few seconds (2)"; one lasts 8 s and gives 28 to 281 mana, "which can Overflow maximum Mana"
/// (KeywordPopups Overflow: up to 1.5 times it). Grim Feast: below. Siphon Elements: 5 % to leave an infusion's remnant on freezing, shocking or igniting.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ManaRemnantsEffect = "ManaRemnantsPlayer", SiphonElementsEffect = "SiphonElementsPlayer";

    private double _manaRemnantReady;
    private bool _manaOverflows;

    // The most mana the player keeps when its maximum is set anew: what overflowed stays until it is spent.
    internal int ManaKept()
    {
        if (_playerMana <= _maximumMana) _manaOverflows = false;
        return _manaOverflows ? _maximumMana * 3 / 2 : _maximumMana;
    }

    // Its second quality: more of the player's own mana regeneration while it is on.
    private IEnumerable<byte[]> ManaRemnantStats(double now) =>
        _playerLife > 0 && StatsWhileOn(ManaRemnantsEffect)?.GetValueOrDefault("mana_remnants_global_mana_regeneration_rate_granted_+%") is > 0 and var rate
            ? GiveSpiritStats(ManaRemnantsEffect, now, ("mana_regeneration_rate_+%", 0x7d, rate)) : GiveSpiritStats(ManaRemnantsEffect, now);

    private void LeaveManaRemnant(int i, double now)
    {
        if (StatsWhileOn(ManaRemnantsEffect) is not { } stats || SocketedSkill(ManaRemnantsEffect) is not uint skill) return;
        double seconds = stats.GetValueOrDefault("base_remnant_duration_ms") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        LeaveRemnant(MonsterCell(i, now), seconds, skill, now, at => GainOverflowingMana(RemnantGain(stats.GetValueOrDefault("mana_remnants_mana_gain_per_globe"), skill), at),
            look: new(RemnantKindPoe2.Mana));
    }

    private IEnumerable<byte[]> GainOverflowingMana(int gain, double now)
    {
        if (OnlyRegeneratesMana) return [];
        int most = Math.Max(_playerMana, _maximumMana * 3 / 2), before = _playerMana;
        _playerMana = Math.Min(most, _playerMana + gain);
        _manaOverflows = _playerMana > _maximumMana;
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "mana", cause = "remnant", before, after = _playerMana, maximum = _maximumMana, gain });
        return _playerMana == before ? [] : [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool)];
    }

    // The player critically hit the i-th monster, whose ailments are those from before the hit.
    private void ManaRemnantOnCritical(int i, double now)
    {
        if (now < _manaRemnantReady || ElementalAilmentsOn(i, now) == 0 || StatsWhileOn(ManaRemnantsEffect) is not { } stats) return;
        _manaRemnantReady = now + stats.GetValueOrDefault("mana_remnants_spawn_remnant_on_crit_vs_elemental_ailment_enemy_every_X_ms") / 1000.0;
        LeaveManaRemnant(i, now);
    }

    private void ManaRemnantOnKill(int i, double now)
    {
        if (_hitBy is null && StatsWhileOn(ManaRemnantsEffect) is { } stats && ElementalAilmentsOn(i, now) > 0
            && Roll(stats.GetValueOrDefault("mana_remnants_chance_to_spawn_orb_on_killing_enemy_with_elemental_ailment_%"))) LeaveManaRemnant(i, now);
    }

    // ---- Grim Feast ----

    private const string GrimFeastEffect = "GrimFeastPlayer", GrimFeastBuff = "grim_feast";

    private double _grimLife;

    /// <summary>The minion life Grim Feast has stored.</summary>
    public int GrimFeastStored { get { lock (_lock) return (int)_grimLife; } }

    // "Your Reviving Minions store a percentage of their maximum Life (35 %) in a collectible Grim Remnant on death", within the
    // player's presence (the stat's name). One lasts 8 s; what is collected adds up to the level's maximum (47 to 66124).
    private void LeaveGrimRemnant(Minion m, double now)
    {
        if (StatsWhileOn(GrimFeastEffect) is not { } stats || SocketedSkill(GrimFeastEffect) is not uint skill || !InPresence(m, now)
            || !Roll(stats.GetValueOrDefault("grim_remnant_chance_to_spawn_orb_on_minion_death_in_presence_%"))) return;
        double life = m.MaximumLife * stats.GetValueOrDefault("grim_remnant_health_stored_in_globe_%") / 100.0;
        double seconds = stats.GetValueOrDefault("base_remnant_duration_ms") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        LeaveRemnant(MinionCell(m, now), seconds, skill, now, at => StoreGrimLife(life, at), look: new(RemnantKindPoe2.GrimFeast, m.Id));
    }

    private IEnumerable<byte[]> StoreGrimLife(double life, double now)
    {
        if (StatsWhileOn(GrimFeastEffect) is not { } stats) return [];
        _grimLife = Math.Min(stats.GetValueOrDefault("grim_remnant_max_health_stored"), _grimLife + life);
        return ShowGrimLife(now);
    }

    // The gem's buff has the stored life as its value.
    private IEnumerable<byte[]> ShowGrimLife(double now) => SocketedSkill(GrimFeastEffect) is uint skill && SkillKind(skill) is { } k
        ? ShowBuff(PlayerId, GrimFeastBuff, double.PositiveInfinity, now, skill, k.Gem.Effect.Action, values: [GrimFeastStored]) : [];

    private IEnumerable<byte[]> GrimFeastTick()
    {
        if (_grimLife > 0 && (_playerLife <= 0 || !PersistentOn(GrimFeastEffect))) _grimLife = 0;
        return [];
    }

    // Grim Resurrection: "Consume stored Minion Life to Revive your Minions ... as many Minions as possible with total maximum Life equal
    // to or less than the Life stored by Grim Feast, prioritising those with higher maximum Life". Inferred: it consumes all of the
    // stored life, also what no minion used. The others go on waiting for the Reviving timer.
    private IEnumerable<byte[]> GrimResurrection(SkillCastPoe2 cast, double now)
    {
        double left = _grimLife;
        foreach (var dead in _reviving.OrderByDescending(d => d.Life).ToList())
        {
            if (dead.Life > left) continue;
            left -= dead.Life;
            _reviving.Remove(dead);
            _resummons.Add((dead.SkillId, now, true));
        }
        _grimLife = 0;
        return ShowGrimLife(now);
    }

    // The player froze the i-th monster ("{0}% chance per Power"), ignited it ("a non-Ignited target") or shocked it ("a non-Shocked target").
    private void SiphonElement(int i, InfusionPoe2 type, double now)
    {
        if (_hitBy is not null || StatsWhileOn(SiphonElementsEffect) is not { } stats || SocketedSkill(SiphonElementsEffect) is not uint skill) return;
        string how = type switch { InfusionPoe2.Cold => "freezing", InfusionPoe2.Fire => "igniting", _ => "shocking" };
        double chance = stats.GetValueOrDefault($"infusion_remnants_%_chance_to_spawn_{InfusionsPoe2.Word(type)}_infusion_on_{how}_an_enemy");
        if (Roll((int)Math.Round(type == InfusionPoe2.Cold ? chance * PowerOf(i) : chance)))
            LeaveInfusion(type, MonsterCell(i, now), skill, now);
    }
}
