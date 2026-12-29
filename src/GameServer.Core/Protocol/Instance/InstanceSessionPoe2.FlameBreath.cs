using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Flame Breath (build 27643583, the client's class at vtable 0x143913a50): the wyvern's channel, "immolating enemies with a jet of fire".
/// <list type="bullet">
/// <item>Its start clip lasts channel_start_duration_as_%_of_use_time of the attack's time (0x141d8af30). The contact event of the attack's clip
/// after it turns the jet on (0x1417aff40), which then burns once each attack time (0x1417b06a0, 0x141d96a80).</item>
/// <item>A burn is a cone from where she is, as long as the area's radius less 38 cells, and 0.4887 radians wide; when the jet has turned
/// further than that since the last burn, as wide as it turned, up to 4.19 (0x141ed1910). At its end, or at the last open cell before it, is a
/// circle of the secondary radius (0x141ed1dd0).</item>
/// <item>A Power Charge taken as she begins empowers the whole channel: Rage costs half, and half of the damage is gained as Lightning.</item>
/// <item>It ends with the button, with the last Rage once that is owed (InstanceSessionPoe2.ChannelCost.cs), and not before its shortest time.</item>
/// </list>
/// Inferred: that the attack's clip keeps its own pace at any speed (it is made to go round, and an attack time is an eighth of the weapon's), and
/// so does the end's; that a burn hits an enemy once when both the cone and the circle have it. Ours: the jet points at the aim at once, where the
/// client turns the head there within a fraction of a second.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string FlameBreathEffect = "WyvernFlameBreathPlayer";

    // flame_breath.atl: the contact of flame_breath_01_attack, the end of the lock of flame_breath_end_01.
    private const double BreathContact = 0.744870662689209, BreathFreeAfter = 0.4013606905937195;

    // The cone (0x141ed1910): what its length has less than the radius, its width and the most it has by turning (0x143bf12e8).
    private const int BreathShorter = 38;
    private const double BreathWidth = 0.48869219, BreathWidest = 4.1887903;

    private sealed class Breath(SkillCastPoe2 cast, double least, bool empowered)
    {
        public SkillCastPoe2 Cast => cast;
        public double Least => least;           // when it may end
        public bool Empowered => empowered;
        public double Due;                      // its next burn
        public double? Angle;                   // where the jet pointed at the last one
        public (int X, int Y) Aim = cast.Aim;   // from her, the last one of the hold
        public (int X, int Y)? Place;           // the cell of the last re-aim
        public bool LetGo, Ended;
    }

    private Breath? _breath;

    private bool Breathes(uint skillId, double now) => _breath is { Ended: false } b && b.Cast.SkillId == skillId && now < b.Due + RampageBeat;

    static void RegisterFlameBreath(SkillRegistryPoe2 registry) =>
        registry.Add(FlameBreathEffect, new SkillBehaviourPoe2((s, cast) => s.BeginBreath(cast))
        {
            Echo = false, WhileMoving = true, ReAim = (s, cast) => s.SteerBreath(cast.SkillId, cast.AimCell, cast.Now), Release = (s, cast) => s.LetBreathGo(cast.SkillId, cast.Now),
        });

    private IEnumerable<byte[]> BeginBreath(SkillCastPoe2 cast)
    {
        // No stat of the gem says that it takes a charge, its type SkillConsumesPowerChargesOnUse does.
        var sent = ConsumeCharges(ChargeTypePoe2.Power, MayTake(cast.SkillId, 1), cast.Now, out int taken, GemModifiers(cast.SkillId).Stat(KeepsCharges)).ToList();
        var b = _breath = new Breath(cast, cast.Start + LeastChannel(cast.SkillId), taken > 0);
        double on = cast.Start + cast.Seconds * UseShare(cast, "channel_start_duration_as_%_of_use_time") + BreathContact;
        HoldBreath(b, on + cast.Seconds);
        Schedule(b.Due, t => Burn(b, t), cancellable: true);
        return [StartPlayerAction(cast.From.X, cast.From.Y, cast.AimCell.X, cast.AimCell.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target), .. sent];
    }

    // The action goes on until its next burn; the held key's own repeat waits behind it.
    private void HoldBreath(Breath b, double due)
    {
        b.Due = due;
        _attackFreeAt = due + RampageBeat;
        if (_playerAction is { } action && action.SkillId == b.Cast.SkillId) _playerAction = action with { End = _attackFreeAt };
    }

    private List<byte[]> Burn(Breath b, double now)
    {
        if (_breath != b || b.Ended || _playerLife <= 0) return [];
        var sent = new List<byte[]>();
        if (b.Cast.Gem is { } gem && TriggeredUse(b.Cast.SkillId, gem, now, added: b.Empowered ? BreathGain(b.Cast.SkillId) : null) is { } made)
        {
            var use = made with { Seconds = b.Cast.Seconds, Sequence = _clientSequence };
            var at = Walk.Cell(now);
            if (!b.LetGo && _held is { } held && held.SkillId == b.Cast.SkillId && AimOfHold(held, at, now) is var aim) b.Aim = (aim.X - at.X, aim.Y - at.Y);
            double angle = b.Aim == (0, 0) ? b.Angle ?? Math.Atan2(_actionFacing.Y, _actionFacing.X) : Math.Atan2(b.Aim.Y, b.Aim.X);
            double turned = b.Angle is { } last ? Math.IEEERemainder(angle - last, Math.Tau) : 0;
            bool swept = Math.Abs(turned) > BreathWidth;
            double middle = swept ? angle - turned / 2 : angle, wide = swept ? Math.Min(Math.Abs(turned), BreathWidest) : BreathWidth;
            b.Angle = angle;
            // The client adds both radii to cells as they are (0x141ed1f4f, 0x141ed221c).
            double Radius(string stat) => SkillModifiers.Radius(use.Value(0, stat), use.Modifiers.RadiusMultiplier);
            double length = Math.Max(0, Radius("active_skill_base_area_of_effect_radius") - BreathShorter), round = Radius("active_skill_base_secondary_area_of_effect_radius");
            var end = BackflipReach(at, (Math.Cos(angle), Math.Sin(angle)), length);
            var (low, high) = use.Damage(0);
            foreach (int i in Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && (InArea(i, end, round, now) || InJet(i, at, middle, wide, length, now))).ToList())
                sent.AddRange(HitMonster(i, low, high, use.Combat?.Hits is [var hit, ..] ? hit.Stun : 0, at, melee: false, now, use));
            _actionFacing = ((int)Math.Round(Math.Cos(angle) * 100), (int)Math.Round(Math.Sin(angle) * 100));
        }
        HoldBreath(b, now + b.Cast.Seconds);
        Schedule(b.Due, t => Burn(b, t), cancellable: true);
        return sent;
    }

    private bool InJet(int i, (int X, int Y) from, double middle, double wide, double length, double now)
    {
        if (IsAway(i)) return false;
        var (x, y) = MonsterCell(i, now);
        double far = Distance((x, y), from), size = MonsterBody(i).TargetingSize;
        if (far > length + size) return false;
        if (far <= size) return true;
        double off = Math.Abs(Math.IEEERemainder(Math.Atan2(y - from.Y, x - from.X) - middle, Math.Tau));
        return off <= wide / 2 + Math.Asin(Math.Min(1, size / far));
    }

    private Dictionary<string, int> BreathGain(uint skillId) => new()
    {
        ["non_skill_base_all_damage_%_to_gain_as_lightning"] = SkillStatBag(skillId).GetValueOrDefault("wyvern_devour_empowered_flame_breath_base_all_damage_%_to_gain_as_lightning"),
    };

    // What the channel's Rage a minute is multiplied by.
    private double BreathRage(uint skillId) => _breath is { Empowered: true, Ended: false } b && b.Cast.SkillId == skillId
        ? 1 + SkillStatBag(skillId).GetValueOrDefault("wyvern_devour_empowered_flame_breath_rage_consumption_+%") / 100.0 : 1;

    // The cursor moved: in lockstep the client's jet turns there once the server answers, as Rampage does (SteerRampage).
    private IEnumerable<byte[]> SteerBreath(uint skillId, (int X, int Y) place, double now)
    {
        if (!ActionSteer || !Breathes(skillId, now) || _breath is not { LetGo: false } b || place == b.Place || now < b.Cast.Start) return [];
        b.Place = place;
        return [InstanceHeldPoe2.ActionTarget(PlayerId, place.X, place.Y, _clientSequence)];
    }

    private IEnumerable<byte[]> LetBreathGo(uint skillId, double now)
    {
        if (_breath is not { Ended: false } b || b.Cast.SkillId != skillId || b.LetGo) return [];
        b.LetGo = true;
        if (now >= b.Least) return EndBreath(b, now);
        Schedule(b.Least, t => _breath == b && !b.Ended ? EndBreath(b, t) : [], cancellable: true);
        return [];
    }

    private List<byte[]> EndBreath(Breath b, double now)
    {
        b.Ended = true;
        _attackFreeAt = now + BreathFreeAfter;
        if (_playerAction is { } action && action.SkillId == b.Cast.SkillId) _playerAction = action with { End = _attackFreeAt };
        if (_paceOpen) EndPace(now);
        return [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)];
    }
}
