using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Oil Barrage (build 27643583, the client's class at vtable 0x1437e7dd8): the wyvern spits a group of projectiles one after the other.
/// <list type="bullet">
/// <item>Its start clip lasts channel_start_duration_as_%_of_use_time of the attack's time. Without a Power Charge the group leaves in that
/// clip's unleashed_slow_zone, one more attack time follows, and the action is over; the oil lies where each comes down.</item>
/// <item>A Power Charge taken as it begins makes it a channel (0x141c622c0): the start clip has no shots, then every round of the loop clip has
/// a group, with the third stat set's damage and no oil. A round takes as much longer as the zone is slowed, for the channel's time stands
/// still meanwhile (0x141d8b1e0).</item>
/// <item>From the first shot on, the next charge is taken every electric_spit_empowered_channel_consume_power_charge_per_X_ms; the channel ends
/// when there is none (0x141c624b0, 0x141677f40).</item>
/// <item>Each shot's aim is moved by up to half of barrage_base_spread_arc_override to either side in x and in y, times 0.45: the means of
/// three rolls (0x141d10bc0).</item>
/// </list>
/// Inferred: that a shot comes down where it was aimed (projectiles_fire_at_ground, projectile_ballistic_angle_from_target_distance) unless it
/// meets an enemy or a wall before. Ours: let go, the channel goes on to the end of its group, the first one included. Not ported: the secondary explosions
/// (electric_spit_maximum_secondary_explosions), whose cause is not found in the client's code.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string OilBarrageEffect = "OilBarragePlayer", OilBarrageOil = "OilBarrageOilPlayer", OilBarrageEmpowered = "OilBarrageEmpoweredPlayer";
    private const int ElectricOilSet = 2;

    // spit.atl: spit_start_01's contact and slow zone (as shares of its length), the contact of spit_loop_empowered_01, whose zone is all of it,
    // the lock of spit_end_01, and where every contact is.
    private const double SpitStartMs = 933, SpitContact = 743 / SpitStartMs, SpitZone = 715.0984 / SpitStartMs, SpitLoopContact = 4 / 300.0, SpitEndLock = 105.7108 / 533;
    internal static readonly (float X, float Y) SpitFrom = (0f, -115.72929f);
    private const float SpitSpread = 0.45f;     // 0x143bf0bc0

    private sealed class OilBarrage(SkillCastPoe2 cast, bool electric)
    {
        public SkillCastPoe2 Cast => cast;
        public bool Electric => electric;
        public (int X, int Y) Place = cast.Monster is null ? cast.AimCell : default;
        public double Due;                      // the end of the group it is at
        public uint Shots;                      // that have left
        public bool LetGo, Ended;
    }

    private OilBarrage? _barrage;

    private bool OilBarrages(uint skillId, double now) => _barrage is { Ended: false, Electric: true } b && b.Cast.SkillId == skillId && now < b.Due + RampageBeat;

    static void RegisterOilBarrage(SkillRegistryPoe2 registry) =>
        registry.Add(OilBarrageEffect, new SkillBehaviourPoe2((s, cast) => s.BeginOilBarrage(cast))
        {
            Echo = false, ReAim = (s, cast) => s.SteerOilBarrage(cast.SkillId, cast.AimCell, cast.Now),
            Release = (s, cast) => { if (s._barrage is { } b && b.Cast.SkillId == cast.SkillId) b.LetGo = true; return []; },
        });

    private IEnumerable<byte[]> BeginOilBarrage(SkillCastPoe2 cast)
    {
        // No stat of the gem says that it takes a charge, its type SkillConsumesPowerChargesOnUse does.
        var sent = ConsumeCharges(ChargeTypePoe2.Power, MayTake(cast.SkillId, 1), cast.Now, out int taken, GemModifiers(cast.SkillId).Stat(KeepsCharges)).ToList();
        var b = _barrage = new OilBarrage(cast, taken > 0);
        if (cast.Monster is int i) b.Place = MonsterCell(i, cast.Now);
        double use = cast.Seconds, start = use * UseShare(cast, "channel_start_duration_as_%_of_use_time");
        if (b.Electric)
        {
            _noPowerUntil = double.PositiveInfinity;    // cannot_gain_power_charges_during_skill
            HoldOilBarrage(b, cast.Start + start);
            Schedule(b.Due, t => SpitGroup(b, t), cancellable: true);
        }
        else
        {
            double longer = SpitShots(b, cast.Start, start, SpitZone, SpitContact);
            HoldOilBarrage(b, cast.Start + start + longer + use, beat: 0);
        }
        byte[] begins = StartPlayerAction(cast.From.X, cast.From.Y, cast.AimCell.X, cast.AimCell.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target);
        if (!b.Electric) CutRunningCost();      // no channel: it costs what the use does
        return [begins, .. sent];
    }

    // The channel's action goes on until its next group; the held key's own repeat waits behind it.
    private void HoldOilBarrage(OilBarrage b, double due, double beat = RampageBeat)
    {
        b.Due = due;
        _attackFreeAt = due + beat;
        if (_playerAction is { } action && action.SkillId == b.Cast.SkillId) _playerAction = action with { End = _attackFreeAt };
    }

    // A group in a clip that begins at `from`: evenly over the zone, which begins at the share `zone` and ends with the clip, and which is played
    // slower for each shot after the first (as an attack's that Barrage repeats, Poe2PlayerClips.Repeats). By how much longer the clip takes.
    private double SpitShots(OilBarrage b, double from, double seconds, double zone, double contact)
    {
        int repeats = AttackProjectileCount(b.Cast.SkillId, b.Cast.Combat?.Hits is [var hit, ..] ? hit.Projectiles : 1, _clientSequence) - 1;
        if (repeats <= 0)
        {
            Schedule(from + seconds * contact, t => SpitOil(b, t), cancellable: true);
            return 0;
        }
        double longer = Math.Max(repeats * Poe2PlayerClips.RepeatSlowSeconds, repeats * Poe2PlayerClips.RepeatSlowShare * seconds), window = seconds * (1 - zone) + longer;
        for (int k = 0; k <= repeats; k++) Schedule(from + seconds * zone + k * window / repeats, t => SpitOil(b, t), cancellable: true);
        return longer;
    }

    private List<byte[]> SpitGroup(OilBarrage b, double now)
    {
        if (_barrage != b || b.Ended) return [];
        if (b is { LetGo: true, Shots: > 0 } || _playerLife <= 0) return EndOilBarrage(b, now);
        var sent = new List<byte[]>();
        if (_held is { Target: { } target } held && held.SkillId == b.Cast.SkillId && MonsterIndex(target) is int i) sent.AddRange(SteerOilBarrage(held.SkillId, MonsterCell(i, now), now));
        double longer = SpitShots(b, now, b.Cast.Seconds, 0, SpitLoopContact);
        HoldOilBarrage(b, now + b.Cast.Seconds + longer);
        Schedule(b.Due, t => SpitGroup(b, t), cancellable: true);
        return sent;
    }

    private List<byte[]> SpitOil(OilBarrage b, double now)
    {
        if (_barrage != b || b.Ended || _playerLife <= 0) return [];
        if (b is { Electric: true, Shots: 0 }) DrainCharges(b, now);
        uint shot = b.Shots++;
        if (b.Cast.Gem is not { } gem || TriggeredUse(b.Cast.SkillId, gem, now) is not { Combat.Hits: [var hit, ..] } made) return [];
        int set = b.Electric ? ElectricOilSet : 0;
        var use = made with { Seconds = b.Cast.Seconds, Sequence = _clientSequence, Electric = b.Electric };
        var from = Walk.Cell(now);
        var off = SpitOffset(use, set, shot);
        (int X, int Y) aim = (b.Place.X + off.X, b.Place.Y + off.Y);
        int Stat(string stat) => use.Value(set, stat);
        var row = Poe2Spells.ProjectileRows.GetValueOrDefault(OilBarrageEffect);
        var stats = ReleaseStatsOf(f => use.Has(set, f), Stat("projectile_firing_forward_distance_override"), Stat("minimum_projectile_target_distance_+"), row?.CandidateRadius, OilBarrageEffect);
        if (Poe2Projectiles.Fire(from, aim, SpitFrom, Poe2Projectiles.Facing(from, aim) ?? 0f, stats, ReleaseSeed(use.Sequence), ShotOpen(),
            stats.CheckTargetsBetween ? ProjectileCandidates(now) : null) is not { } fired) return [];
        var (start, lands) = (fired.SpawnCell, Poe2Projectiles.CellOf(fired.Target));
        double length = Distance(start, lands);
        if (length <= 0) return [];
        var (low, high) = set == use.SetOfHit(0) ? use.Damage(set, hit.Multiplier) : use.Damage(set);
        var hits = new VolleyHitsPoe2();
        var onward = AttackContinuation(use, hit, now)?.Join(hits.Launch(gem.Effect.Id));
        _skillProjectiles.Add(new SkillProjectile
        {
            X = start.X, Y = start.Y, Ux = (lands.X - start.X) / length, Uy = (lands.Y - start.Y) / length, Release = now, Length = length, FromPlayer = false,
            Facing = Math.Atan2(lands.Y - from.Y, lands.X - from.X), Use = use, Set = set, Follows = true, Lands = true, Explodes = true,
            Radius = AreaCells(hit.Radius), PierceLeft = hit.Pierce, Minimum = low, Maximum = high, Stun = hit.Stun, AimCell = aim, UseFrom = from,
            CollisionRadius = row?.CollisionRadius ?? Poe2Spells.BaseProjectileCollisionRadius,
            CellsPerSecond = AttackProjectileSpeed(OilBarrageEffect) * ProjectileSpeedFactor(b.Cast.SkillId),
            Continuation = onward, Hits = onward?.Hits ?? hits,
        });
        return [];
    }

    // The client's rolls (0x141d10bc0): x and y in turn, three each, of the action's sequence, its clone, its repeats and the shots before.
    private (int X, int Y) SpitOffset(AttackUse use, int set, uint shot)
    {
        if (use.Has(set, "no_barrage_projectile_spread")) return (0, 0);
        float arc = use.Value(set, "barrage_base_spread_arc_override") * (100 + use.Modifiers.Stat("barrage_support_projectile_spread_+%")) / 100f, x = 0, y = 0;
        if (arc <= 0) return (0, 0);
        var rolls = new Poe2TinyMt(use.Sequence, 0, 0, shot);
        for (int k = 0; k < 3; k++) (x, y) = (x + rolls.Uniform(0, arc), y + rolls.Uniform(0, arc));
        int Cells(float sum) => (int)MathF.Floor((int)(sum / 3 - arc / 2) * SpitSpread + 0.5f);
        return (Cells(x), Cells(y));
    }

    private void DrainCharges(OilBarrage b, double now)
    {
        double every = SkillStatBag(b.Cast.SkillId).GetValueOrDefault("electric_spit_empowered_channel_consume_power_charge_per_X_ms") / 1000.0;
        if (every > 0) Schedule(now + every, Drain, cancellable: true);

        IEnumerable<byte[]> Drain(double t)
        {
            if (_barrage != b || b.Ended) return [];
            var sent = ConsumeCharges(ChargeTypePoe2.Power, MayTake(b.Cast.SkillId, 1), t, out int taken, GemModifiers(b.Cast.SkillId).Stat(KeepsCharges)).ToList();
            if (taken == 0) return [.. sent, .. EndOilBarrage(b, t)];
            Schedule(t + every, Drain, cancellable: true);
            return sent;
        }
    }

    // The cursor or the target moved: in lockstep the client's action turns there once the server answers, as Flame Breath's does.
    private IEnumerable<byte[]> SteerOilBarrage(uint skillId, (int X, int Y) place, double now)
    {
        if (!ActionSteer || !OilBarrages(skillId, now) || _barrage is not { LetGo: false } b || place == b.Place || now < b.Cast.Start) return [];
        b.Place = place;
        return [InstanceHeldPoe2.ActionTarget(PlayerId, place.X, place.Y, _clientSequence)];
    }

    private List<byte[]> EndOilBarrage(OilBarrage b, double now)
    {
        b.Ended = true;
        _noPowerUntil = Math.Min(_noPowerUntil, now);
        CutRunningCost();
        _attackFreeAt = now + b.Cast.Seconds * UseShare(b.Cast, "channel_end_duration_as_%_of_use_time") * SpitEndLock;
        if (_playerAction is { } action && action.SkillId == b.Cast.SkillId) _playerAction = action with { End = _attackFreeAt };
        if (_paceOpen) EndPace(now);
        return [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)];
    }
}
