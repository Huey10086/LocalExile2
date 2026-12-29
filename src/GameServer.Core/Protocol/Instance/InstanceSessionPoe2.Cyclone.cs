namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    static partial void RegisterAttackSkills(SkillRegistryPoe2 registry)
    {
        RegisterBladePlunge(registry);
        RegisterMonkBuffs(registry);
        RegisterBladeVortex(registry);
        RegisterMountainFury(registry);
        RegisterRampage(registry);
        RegisterChariot(registry);
        RegisterFlameBreath(registry);
        RegisterOilBarrage(registry);
        RegisterDuplicity(registry);
        RegisterBloodRage(registry);
        RegisterToxicDomain(registry);
        RegisterIceTipped(registry);
        RegisterWarbands(registry);
        RegisterRunicSkills(registry);
        RegisterDjinnSkills(registry);
        RegisterExtraction(registry);
        foreach (string cyclone in new[] { "CyclonePlayer", "ArcticCyclonePlayer" })
            registry.Add(cyclone, new SkillBehaviourPoe2((s, cast) => s.Spin(cast))
            {
                Echo = false, WhileMoving = true, Release = (s, cast) => s.StopSpin(cast),
            });
        registry.Add(HollowFormEffect, new SkillBehaviourPoe2((s, cast) => s.ChannelHollowForm(cast))
        {
            Echo = false, WhileMoving = true, Release = (s, cast) => s.StopSpin(cast),
        });
    }

    // Shiversting's Arctic Cyclone is the same action class (ActionTypes 200) with other numbers, and sets of its own names.
    private static bool IsCyclone(string? effect) => effect is "CyclonePlayer" or "ArcticCyclonePlayer";

    static partial void RegisterBladeVortex(SkillRegistryPoe2 registry);
    static partial void RegisterDuplicity(SkillRegistryPoe2 registry);

    // One continuous animation, with repeated area hits at the weapon's supported
    // attack rate. Replaying the start on every tick restarts the wind-up.
    private SkillCastPoe2? _spin;

    private IEnumerable<byte[]> Spin(SkillCastPoe2 cast)
    {
        if (!cast.Repeat || _spin is null)   // the first spin, or the next one after a stun
        {
            _spin = cast;
            var aim = cast.AimCell;
            yield return StartPlayerAction(cast.From.X, cast.From.Y,
                aim.X, aim.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target);
            _spinGround.Clear();
            _cycloneBloodUntil = 0;
            CoatCycloneInSand(cast);
            CoatCycloneInBlood(cast);
            Schedule(cast.Start, t => SpinOverGround(cast, _spin, t));
        }
        // The client's one action goes on: a turn must not end it between two spins.
        else if (_playerAction is { } action && action.SkillId == cast.SkillId && _paceOpen)
            _playerAction = action with { End = cast.Start + cast.Seconds };
        _cycloneBlood = [];
        double radius = SpinRadius(cast);
        Schedule(cast.Start + cast.Seconds * 0.5, t => StrokeUse(cast, t) is { } use ? SpinHit(use, Walk.Cell(t), radius, t)
            : AreaHitNow(cast, Walk.Cell(t), radius, cast.HitDamage(), t, null), cancellable: true);
    }

    /// <summary>Whether a Cyclone's hit (0x1cd) names the action that spins, as a strike's does (Game_POE2_CYCLONE_HIT_ACTION=0 turns it off).
    /// Seen in the real client on 2026-12-27: the whirl goes on without a break while its hits land.</summary>
    public static bool CycloneHitAction { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CYCLONE_HIT_ACTION") != "0";

    // One stroke as the attack it is, with both weapons, by the player's stats at the stroke. A warcry empowers the whole channel (one use).
    // `copy`: the Reflection whose stroke it is; the owner's action, way and warcry are not its own.
    private AttackUse? StrokeUse(SkillCastPoe2 cast, double now, uint? copy = null)
    {
        if (cast is not { Gem: { } gem, Weapon: { } weapon }) return null;
        bool empowered = copy is null && _empoweredUse && _empoweredSkill == cast.SkillId;
        var use = InHand(WithPlayerDamage(new AttackUse(cast.SkillId, gem, cast.Combat, weapon, GemModifiers(cast.SkillId), false)
        {
            Aim = cast.Aim, Sequence = copy is null ? cast.Sequence : NoActionSequence, Seconds = cast.Seconds, Actor = copy,
            Way = copy is null ? WayOf(cast.SkillId) : null, Unbound = copy is null && !CycloneHitAction,
            Hand = cast.Skill.HandStats is { } own ? InstanceGemsPoe2.DamageRange(own) : default,
            FireGain = empowered ? _empowerFire : 0, ChaosGain = empowered ? _empowerChaos : 0, ColdAdded = empowered ? _empowerCold : default,
        }, now), now);
        return copy is null ? OfGround(use, now) : use;     // the ground is under the player's own spin
    }

    private IEnumerable<byte[]> SpinHit(AttackUse use, (int X, int Y) centre, double radius, double now)
    {
        var (low, high) = use.Damage(0);
        foreach (int i in MonstersInRadius(centre, radius, now))
        {
            foreach (var m in HitMonster(i, low, high, 0, centre, melee: true, now, use)) yield return m;
            if (use.Actor is null) foreach (var m in GroundOfSpin(i, now)) yield return m;
        }
        foreach (var m in BreakChestsIn(centre, radius)) yield return m;
    }

    // A tap can send start and release in the same frame. Let one stroke play.
    // A subsequent skill, including a new spin, owns its own release.
    private IEnumerable<byte[]> StopSpin(SkillCastPoe2 cast)
    {
        if (_spin is not { } first || first.SkillId != cast.SkillId) return [];
        _spin = null;
        double end = first.Start + first.Seconds;
        if (cast.Now >= end) return FinishSpin(first, cast.Now);
        Schedule(end, t => _spin is null && _clientActionSkill == first.SkillId ? FinishSpin(first, t) : [], cancellable: true);
        return [];
    }

    // How long the end of a channel lasts (0x141d79bb0, of every channel): that share of the use time, without what two weapons do to it when the
    // skill says so.
    private double ChannelEndSeconds(SkillCastPoe2 cast)
    {
        double seconds = cast.Seconds * UseShare(cast, "channel_end_duration_as_%_of_use_time");
        return OffHandWeapon is not null && cast.Effect?.Flag(0, "channel_end_ignores_dual_wielding_attack_speed_modifiers") == true
            ? seconds * Math.Max(0, 1 + UseShare(cast, "active_skill_attack_speed_+%_final_while_dual_wielding")) : seconds;
    }

    private byte[][] FinishSpin(SkillCastPoe2 cast, double now)
    {
        _attackFreeAt = now + ChannelEndSeconds(cast);
        if (_playerAction is { } action && action.SkillId == cast.SkillId) _playerAction = action with { End = _attackFreeAt };
        if (_paceOpen) EndPace(now);
        return [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)];
    }
}
