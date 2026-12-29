using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Mana Tempest (action ManaTempest, vtable 0x1436c6a18, build 27491293): "Create a storm of arcane energies that Empowers your
/// Mana-costing Spells while you remain inside it. Maintaining the storm constantly drains your Mana, and spending more causes it to
/// drain faster. The storm will dissipate when you exit it or run out of Mana."
/// <para>From the data: the drain is the level's cost, CostTypes ManaPercentPerMinute (60: 1 % of the maximum a second), and
/// mana_tempest_mana_cost_%_to_add_to_cost_per_second of the Mana and Life spent in the storm; the damage and the splits are the level's;
/// the area takes no modifiers (do_not_apply_area_modifiers).</para>
/// <para>From the client: the storm is an action of its own, which only the server's 0x1fb makes (vtable +0x498, 0x1416d0e90: the centre,
/// a byte), and which looks for the buff mana_tempest_buff on its owner then: the buff goes first. It ends itself when the buff is gone
/// (0x1416d1390). Its events (0x30e, vtable +0x500, 0x1416d1310) are 1 inside, 0 outside. An empowered projectile splits once, at its first
/// hit, to that many other targets within 60 cells of the one struck, drawn at random (0x141cd65e0, 0x141cdcd00); the copies do not split.</para>
/// <para>Ours: the storm stands where the player is at the release; mana_tempest_effects_linger_X_ms is the time the storm and what it
/// does go on after the player has left, who may come back; what is spent and cast then counts as inside; its cooldown runs from the
/// storm's end (the client's mana_tempest_cooldown_paused_buff); the split spark aims first at its chosen target.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string TempestEffect = "ManaTempestPlayer", TempestBuff = "mana_tempest_buff", TempestCooldownBuff = "mana_tempest_cooldown_paused_buff";

    /// <summary>ActionTypes HASH16 of ManaTempest, the skill's action id in the client.</summary>
    public const ushort TempestAction = 0x40;

    /// <summary>How far from the target struck an empowered projectile's copies find theirs (cells, 0x141cdce04).</summary>
    public const double TempestSplitCells = 60;

    private sealed class ManaTempest(SkillCastPoe2 cast, (int X, int Y) centre, double radius, double perSecond, double linger, double from)
    {
        public SkillCastPoe2 Cast => cast;
        public (int X, int Y) Centre => centre;
        public double Radius => radius;
        public double Linger => linger;
        public double PerSecond { get; set; } = perSecond;
        public double Drained { get; set; } = from;      // the drain is paid up to here
        public double Due { get; set; }                  // the part of a point of mana not paid yet
        public double? LeftAt { get; set; }
    }

    private ManaTempest? _tempest;

    /// <summary>The mana a second the player's Mana Tempest drains now (tests, logs); null: there is no storm.</summary>
    public double? ManaTempestDrain { get { lock (_lock) return _tempest?.PerSecond; } }

    private IEnumerable<byte[]> TempestUse(SkillCastPoe2 cast)
    {
        double release = cast.Start + PlayerContact(TempestEffect, cast.SkillId, cast.Seconds, SpellRelease);
        Schedule(release, t => PlaceTempest(cast, t), cancellable: true);
        return [];
    }

    private IEnumerable<byte[]> PlaceTempest(SkillCastPoe2 cast, double now)
    {
        if (_tempest is not null || _playerLife <= 0) return [];
        var stats = SkillStatBag(cast.SkillId);
        // Morgana's Tempest: a storm used on oneself is aimed (0x1427cb530 of build 27491293). Its action reads neither the support's speed nor
        // where a storm begins, so it stands there at once.
        var centre = GemModifiers(cast.SkillId).Stat("self_targeted_storm_skills_target_a_location_instead") != 0 ? cast.AimCell : Walk.Cell(now);
        _tempest = new(cast, centre, stats.GetValueOrDefault("active_skill_base_area_of_effect_radius") * CellsPerRadiusUnit,
            _maximumMana * (cast.Combat?.PerMinute.GetValueOrDefault("ManaPercent") ?? 0) / 100.0 / 60,
            stats.GetValueOrDefault("mana_tempest_effects_linger_X_ms") / 1000.0, now);
        return
        [
            .. ApplyBuff(PlayerId, TempestBuff, double.PositiveInfinity, now, cast.SkillId),
            .. ApplyBuff(PlayerId, TempestCooldownBuff, double.PositiveInfinity, now, cast.SkillId),
            InstanceSkillsPoe2.DetachedAction(PlayerId, TempestAction, cast.SkillId, cast.Sequence, InstanceSkillsPoe2.FirstDetachedClone,
                InstanceSkillsPoe2.StormData(centre.X, centre.Y)),
        ];
    }

    private IEnumerable<byte[]> TempestTick(double now)
    {
        if (_tempest is not { } storm) return [];
        if (_playerLife <= 0 || _playerMana <= 0 || SocketedSkill(TempestEffect) is null) return EndTempest(now);
        var sent = new List<byte[]>();
        bool inside = Distance(Walk.Cell(now), storm.Centre) <= storm.Radius;
        if (inside == storm.LeftAt is not null)
        {
            storm.LeftAt = inside ? null : now;
            sent.Add(InstanceSkillsPoe2.ActionData(PlayerId, TempestAction, storm.Cast.SkillId, storm.Cast.Sequence,
                [(byte)(inside ? 1 : 0)], InstanceSkillsPoe2.FirstDetachedClone));
        }
        if (storm.LeftAt is double left && now - left >= storm.Linger) return [.. sent, .. EndTempest(now)];
        double due = storm.Due + storm.PerSecond * Math.Max(0, now - storm.Drained);
        storm.Drained = now;
        int whole = (int)due;
        storm.Due = due - whole;
        if (whole <= 0) return sent;
        bool empty = whole >= _playerMana;
        int before = _playerMana;
        _playerMana = Math.Max(0, _playerMana - whole);
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "mana", cause = "mana_tempest", before, after = _playerMana, maximum = _maximumMana,
            cost = before - _playerMana }, storm.Cast.SkillId);
        sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool));
        sent.AddRange(PainOfDrain(before - _playerMana, now));
        return empty ? [.. sent, .. EndTempest(now)] : sent;
    }

    private IEnumerable<byte[]> EndTempest(double now)
    {
        if (_tempest is not { } storm) return [];
        _tempest = null;
        // The use's own second is long over by now in the server's copy, which has no pause: it is spent anew.
        var cooldown = CooldownOf(storm.Cast);
        if (!_skillCooldowns.TrySpend(storm.Cast.SkillId, cooldown, now)) _skillCooldowns.Restart(storm.Cast.SkillId, cooldown, now);
        return [.. RemoveBuff(PlayerId, TempestBuff), .. RemoveBuff(PlayerId, TempestCooldownBuff)];
    }

    // The mana and life of a use in the storm make it drain faster.
    private void SpentInTempest(uint skillId, int amount)
    {
        if (_tempest is { } storm && amount > 0 && skillId != storm.Cast.SkillId)
            storm.PerSecond += amount * SkillStatBag(storm.Cast.SkillId).GetValueOrDefault("mana_tempest_mana_cost_%_to_add_to_cost_per_second") / 100.0;
    }

    // What the storm gives a spell that costs mana.
    private SkillCastPoe2 EmpoweredByTempest(SkillCastPoe2 cast)
    {
        if (_tempest is not { } storm || cast.Triggered || !cast.Is("Spell") || cast.SkillId == storm.Cast.SkillId || cast.Combat is not { } combat
            || Poe2PassiveStats.Costs(PassiveStatBag(), combat, cast.Effect?.Types).Mana <= 0) return cast;
        var stats = SkillStatBag(storm.Cast.SkillId);
        return cast with
        {
            TempestGain = stats.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_lightning_with_spells_from_buff"),
            TempestSplits = stats.GetValueOrDefault("mana_tempest_empowered_spells_split_to_X_additional_targets"),
        };
    }

    // "Benefits granted by Mana Tempest also apply to Attacks" (The Thaumic Draw): its buff has two stats of the attacks' own for it
    // (arcane_archer_mana_tempest_non_channelled_skill_base_all_damage_%_to_gain_as_lightning_with_attacks, ..._attacks_split_X_times).
    // Their values are in no table: the spells' are taken, as the text says (inferred).
    private (int Gain, int Splits) TempestForAttack(Poe2Gems.Gem gem, Poe2Gems.Combat? combat)
    {
        if (_tempest is not { } storm || combat is null || gem.Is("Channel") || S(PassiveStatBag(), "mana_tempest_affects_attacks") == 0
            || Poe2PassiveStats.Costs(PassiveStatBag(), combat, gem.Effect.Types).Mana <= 0) return default;
        var stats = SkillStatBag(storm.Cast.SkillId);
        return (stats.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_lightning_with_spells_from_buff"),
            stats.GetValueOrDefault("mana_tempest_empowered_spells_split_to_X_additional_targets"));
    }

    // The first hit of an empowered projectile: its copies fly from the monster struck to others near it.
    private void TempestSplit(SpellCast c, SpellPayload part, ProjectileContinuationPoe2 state, int monster, double speed, double range, double t, RedirectSpark? redirect = null)
    {
        if (c.Cast.TempestSplits <= 0 || state.Split) return;
        state.Split = true;
        var from = MonsterCell(monster, t);
        foreach (var (way, length) in TempestTargets(c.Cast.TempestSplits, monster, from, t, state.Struck))
        {
            var child = state.SplitCopy(monster);
            if (redirect is not null) redirect(way, child, length, made: true);
            else SpellFlyFrom(c, part, (from.X, from.Y), way, speed, range, t, child);
        }
    }

    // The ways from the monster struck to up to so many others near it, drawn at random.
    private IEnumerable<(double X, double Y)> TempestWays(int splits, int monster, (int X, int Y) from, double t) =>
        TempestTargets(splits, monster, from, t, null).Select(target => target.Way);

    private List<((double X, double Y) Way, double Length)> TempestTargets(int splits, int monster, (int X, int Y) from,
        double t, HashSet<int>? struck)
    {
        var ways = new List<((double, double), double)>();
        // Copies inherit the hit list. Do not spend a slot on a target the copy cannot touch.
        var near = Enumerable.Range(0, _monsters.Count).Where(i => i != monster && MeetsShots(i)
            && struck?.Contains(i) != true && Distance(MonsterCell(i, t), from) is > 0 and <= TempestSplitCells).ToList();
        for (int n = 0; n < splits && near.Count > 0; n++)
        {
            int k = _random.Next(near.Count);
            var to = MonsterPosition(near[k], t);
            near.RemoveAt(k);
            double dx = to.X - from.X, dy = to.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
            if (length >= 1e-9) ways.Add(((dx / length, dy / length), length));
        }
        return ways;
    }
}
