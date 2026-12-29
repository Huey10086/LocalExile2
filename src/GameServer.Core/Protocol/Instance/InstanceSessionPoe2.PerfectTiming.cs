using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Channelled attacks that are let go with Perfect Timing (1.0, build 27491293): Snipe, Perfect Squall, Gathering Storm and Perfect Strike. The use starts a
/// channel; letting go starts the action's end, and that is where the attack happens. By the client:
/// <list type="bullet">
/// <item>the channel's clip lasts the attack's time × <c>skill_animation_duration_multiplier_override</c> (0x141e68eb0);</item>
/// <item>let go is perfect from the clip's "leeway" event on, until the skill's window has passed after its "max_stage" one
/// (0x141ed7e30, 0x141ed7d60). That these are the names of the two event hashes 0x8ea2 and 0xe440 is inferred: the other way
/// round no late release would ever fail;</item>
/// <item>the window is <c>perfect_strike_timing_window_base_ms</c> × (100 + <c>perfect_timing_window_ms_+%</c>) / 100, 100 ms at
/// least (0x1427ffbf0), times how much the clip is stretched: over the action's speed (1.0.1: 0x141effea0, 0x1420046c0), for the
/// bows' also × <c>skill_animation_duration_multiplier_override</c> (0x141f40550); 0.1 s at least (0x141ee8b30).</item>
/// </list>
/// Inferred: that the end lasts <c>channel_end_duration_as_%_of_use_time</c>
/// × <c>channel_skill_end_animation_duration_multiplier_permyriad</c> of the attack's time. Without the clip's events (a
/// player-clips.json written before them) the skills stay what they were: a plain shot, a plain rush.
///
/// Detonating Arrow is let go the same way, but gains a stage at each "gain_stage" event of its clip, up to
/// <c>detonating_arrow_max_number_of_stages</c> (0x14166add0): each gives its fire damage, the last the explosion. Inferred: that
/// the clip lasts the attack's time, as those do. Worldcutter: InstanceSessionPoe2.Worldcutter.cs. The least of each is the client's minimum_channel_time_ms (InstanceSessionPoe2.ChannelCost.cs).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SnipeBlast = "SnipeExplosionPlayer", SnipeFrozenBlast = "SnipeFrozenExplosionPlayer", StormDash = "GatheringStormPlayer", PerfectStrike = "PerfectStrikePlayer",
        StagedArrow = "DetonatingArrowPlayer", Squall = "PerfectSquallPlayer", MostStages = "detonating_arrow_max_number_of_stages";

    private static readonly string[] TimedSkills = ["SnipePlayer", StormDash, StagedArrow, Squall, PerfectStrike, SuperchargedSlam, Worldcutter];

    private sealed class TimedChannel(uint skill, AttackPoe2 weapon, int? monster, (int X, int Y) aim, double start, double least, double from, double to, double end)
    {
        public uint Skill { get; } = skill;
        public AttackPoe2 Weapon { get; } = weapon;
        public int? Monster = monster;
        public (int X, int Y) Aim = aim;
        public (int X, int Y) AimFrom;          // where the player was as he aimed there: the channel's clip may move him
        public double Start { get; private set; } = start;
        public double Least { get; } = least;   // let go before it, it ends then
        public double From { get; private set; } = from;
        public double To { get; private set; } = to;
        public double End { get; } = end;       // how long the end lasts
        public double? LetGo;
        public bool Charges { get; init; }        // Plasma Blast: fires at To, unless let go before Least
        public double[] Stages { get; init; } = [];   // when it gains each
    }

    private TimedChannel? _timed;
    private (bool Perfect, double Seconds, int? Stages)? _timedEnd;   // while the attack of a channel let go is begun

    /// <summary>When letting go of the channel in progress is perfect; null without one.</summary>
    public (double From, double To)? PerfectWindow { get { lock (_lock) return _timed is { Stages: [] } t ? (t.From, t.To) : null; } }

    /// <summary>When the channel in progress gains each of its stages; empty without any.</summary>
    public IReadOnlyList<double> ChannelStages { get { lock (_lock) return _timed?.Stages ?? []; } }

    /// <summary>When the channel in progress can end at the soonest; null without one.</summary>
    public double? ChannelLeast { get { lock (_lock) return _timed is { } t ? t.Start + t.Least : null; } }

    private bool BeginTimed(uint skillId, Poe2Gems.Gem gem, AttackPoe2 weapon, Poe2Gems.Combat? combat, int? monster, (int X, int Y) aim, double now)
    {
        if (!HitDebuffs || !TimedSkills.Contains(gem.Effect.Id) || gem.Effect.Sets is not [var main, ..]) return false;
        int Of(string stat) => main.Stats.GetValueOrDefault(stat);
        double use = PlayerAttackClock(skillId, weapon, combat).Seconds, start = Math.Max(now, _attackFreeAt);
        double channel = use * (Of("skill_animation_duration_multiplier_override") is > 0 and var longer ? longer
            : gem.Effect.Id == StagedArrow ? 2 : 1);     // the staged arrow's class doubles it when no stat says it (0x141c518b0)
        if (gem.Effect.Id == SuperchargedSlam)
        {
            if (SlamStages(skillId, main, channel, start) is not { } stages) return false;
            _timed = new(skillId, weapon, monster, aim, start, Of("base_minimum_channel_time_ms") / 1000.0, double.MaxValue, double.MaxValue,
                Of("channel_skill_end_animation_duration_override_ms") / 1000.0) { Stages = stages, AimFrom = Walk.Cell(now) };
            if (monster is int first) Provoke(first);
            _attackFreeAt = Math.Max(start + channel, stages[^1]);
            PaceCharge(skillId, start);
            return true;
        }
        double end = use * (Of("channel_end_duration_as_%_of_use_time") is > 0 and var share ? share / 100.0 : 1)
            * (Of("channel_skill_end_animation_duration_multiplier_permyriad") is > 0 and var faster ? faster / 10_000.0 : 1);
        if ((gem.Effect.Id == Worldcutter ? Of(CleaveStages) : Of(MostStages)) is > 0 and var most)
        {
            if ((gem.Effect.Id == Worldcutter ? [.. CleaveMarks.Select(mark => mark * channel)]
                : PlayerClips.StageMarks(ClassRow.ObjectType, gem.Effect.Id, MainHand?.Stance, OffHand?.Stance, channel)) is not { } stages) return false;
            double least = ShortestChannel(skillId);
            if (gem.Effect.Id == StagedArrow && stages is [var first, ..]) least = Math.Max(least, first);     // the client lets go of none without a stage (0x141c51750)
            _timed = new(skillId, weapon, monster, aim, start, least, double.PositiveInfinity, double.PositiveInfinity, end)
                { Stages = [.. stages.Take(most).Select(s => start + s)], AimFrom = Walk.Cell(now) };
            MoveByClip(gem.Effect.Id, start, channel, Walk.Cell(now), aim);
            if (monster is int at) Provoke(at);
            _attackFreeAt = start + channel;
            return true;
        }
        if (PlayerClips.PerfectMarks(ClassRow.ObjectType, gem.Effect.Id, MainHand?.Stance, OffHand?.Stance, channel) is not { } marks) return false;
        // As long as the clip is stretched: the attack's time over the weapon's own, and the skill's multiplier.
        double own = weapon.AttackMs > 0 ? (weapon.AttackMs + (combat?.AddedAttackMs ?? 0)) / 1000.0 : Poe2AttackTime.MissingBaseSeconds;
        double window = Math.Max(LeastWindow, WindowMs(skillId, gem) / 1000.0 * channel / own);
        _timed = new(skillId, weapon, monster, aim, start, ShortestChannel(skillId), start + marks.Leeway, start + marks.MaxStage + window, end) { AimFrom = Walk.Cell(now) };
        MoveByClip(gem.Effect.Id, start, channel, Walk.Cell(now), aim);
        if (GemModifiers(skillId).Stat("support_stomping_ground") != 0 && TriggeredUse(skillId, gem, now) is { } steps && _timed is var on)
            StompClip(steps, gem.Effect.Id, start, channel, () => ReferenceEquals(_timed, on));
        if (monster is int m) Provoke(m);
        _attackFreeAt = start + channel;
        PaceCharge(skillId, start);
        return true;
    }

    private const string WiderWindow = "perfect_timing_window_ms_+%", WiderByFlask = "local_flask_grant_perfect_timing_window_+%_during_flask_effect";
    private const double LeastWindow = 0.1;

    /// <summary>virtual_perfect_strike_timing_window_ms.</summary>
    internal static uint PerfectWindowStat => 0x4901u;

    // The skill's window before its clip's speed (1.0.1: 0x1428144e0); 0 for a skill without one.
    private int WindowMs(uint skillId, Poe2Gems.Gem gem) =>
        gem.Effect.Sets is not [var main, ..] || main.Stats.GetValueOrDefault("perfect_strike_timing_window_base_ms") is not (> 0 and var own) ? 0
            : Math.Max(100, (int)Math.Round(own * (100 + gem.Effect.Sets.Sum(s => s.Stats.GetValueOrDefault(WiderWindow)) + GemModifiers(skillId).Stat(WiderWindow) + TasalioWindow(skillId)
                + PlayerStatBag().GetValueOrDefault(WiderWindow) + FlaskDuring(WiderByFlask)) / 100.0, MidpointRounding.AwayFromZero));

    // The client's action reads the final from its record: without it its window was always the least, 0.1 s.
    private GrantedSkillPoe2 WithPerfectWindow(GrantedSkillPoe2 record, Poe2Gems.Gem gem) =>
        WindowMs(record.Id, gem) is not (> 0 and var ms) ? record
            : record with { SkillStats = [.. (record.SkillStats ?? []).Where(s => s.Key != PerfectWindowStat), (PerfectWindowStat, ms)] };

    private int _windowOfFlask;

    // A flask that widens the window began or ended.
    private IEnumerable<byte[]> FlaskChangesWindow()
    {
        int now = FlaskDuring(WiderByFlask);
        if (now == _windowOfFlask) return [];
        _windowOfFlask = now;
        return PassiveSkillRecordsChanged();
    }

    // A stun or a freeze cuts the channel, and what it costs: the hold starts a new one after it.
    private void CutTimed(double now)
    {
        CutRunningCost();
        if (_timed is null) return;
        _timed = null;
        _attackFreeAt = Math.Min(_attackFreeAt, now);
    }

    private void LetGoTimed(double now)
    {
        if (_timed is { LetGo: null } t) t.LetGo = now;
    }

    private IEnumerable<byte[]> TimedTick(double now)
    {
        if (_timed is not { } t) yield break;
        if (t.Charges)
        {
            foreach (var m in ChargeTick(t, now)) yield return m;
            yield break;
        }
        if (t.Stages is [.., var full] && now >= full && t.LetGo is null && GemOf(t.Skill)?.Gem.Effect.Id == SuperchargedSlam) t.LetGo = full;
        if (t.Stages is [.., var last] && now >= last + CleaveHeldSeconds && t.LetGo is null && GemOf(t.Skill)?.Gem.Effect.Id == Worldcutter) t.LetGo = last + CleaveHeldSeconds;
        if (t.LetGo is null)
        {
            if (_held is { } held && held.SkillId == t.Skill)
            {
                t.Monster = held.Target is uint id ? MonsterSlot(id) : null;
                if (held.Target is null && t.Aim != held.Aim) (t.Aim, t.AimFrom) = (held.Aim, Walk.Cell(now));
                yield break;
            }
            t.LetGo = now;   // the hold ended without the button (a walk)
        }
        double at = Math.Max(t.LetGo.Value, t.Start + t.Least);
        if (now < at) yield break;
        bool walked = WalksCharging(t.Skill);
        _timed = null;
        EndClipMove(now);
        var stands = Walk.Cell(now);
        // At a monster it has no aim of its own: one that died during the channel leaves its place.
        t.Aim = t.Monster is int gone && _monsterLife[gone] <= 0 && MonsterCell(gone, now) is var fell ? (fell.X - stands.X, fell.Y - stands.Y)
            : (t.Aim.X + t.AimFrom.X - stands.X, t.Aim.Y + t.AimFrom.Y - stands.Y);
        _attackFreeAt = at;
        _timedEnd = (t.LetGo >= t.From && t.LetGo <= t.To, t.End, GemOf(t.Skill)?.Gem.Effect.Id is StagedArrow or SuperchargedSlam or Worldcutter ? t.Stages.Count(s => s <= at) : null);
        foreach (var m in PerfectionOn(t.Skill, _timedEnd.Value.Perfect, now)) yield return m;
        int stacks = _tasalio;
        foreach (var m in TasalioOn(t.Skill, _timedEnd.Value.Perfect, now)) yield return m;
        if (_tasalio != stacks) foreach (var m in PassiveSkillRecordsChanged()) yield return m;     // the next window
        try { BeginSkillAttack(t.Skill, t.Weapon, t.Monster is int i && _monsterLife[i] > 0 ? i : null, t.Aim, at); }
        finally { _timedEnd = null; }
        if (walked) Walk.PauseUntil(_attackFreeAt);
        ChannelDropped(t.Skill, at);   // the attack was refused
        if (t.LetGo >= t.From && t.LetGo <= t.To) foreach (var m in FlasksOfPerfectTiming(at)) yield return m;
        yield return InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence);
    }

    /// <summary>Perfection (KeywordPopups PerfectionBuff): "lasts for 10 seconds and can stack up to 3 times, granting 8% more
    /// Damage per stack", to every skill; failing any Perfect Timing takes all of it. A further stack starts the time anew (inferred).</summary>
    public const int PerfectionMore = 8, PerfectionStacks = 3;

    /// <inheritdoc cref="PerfectionMore"/>
    public const double PerfectionSeconds = 10;

    private const string PerfectionBuff = "perfection_buff";
    private int _perfection;
    private double _perfectionUntil;

    private IEnumerable<byte[]> PerfectionOn(uint skillId, bool perfect, double now)
    {
        int gained = perfect ? GemModifiers(skillId).Stat("gain_X_perfection_on_successful_perfect_timing") : 0;
        if (perfect && gained <= 0) return [];
        if (now >= _perfectionUntil) _perfection = 0;
        _perfection = perfect ? Math.Min(PerfectionStacks, _perfection + gained) : 0;
        if (_perfection == 0) return [.. RemoveBuff(PlayerId, PerfectionBuff), .. GiveSpiritStats(PerfectionBuff, now)];
        _perfectionUntil = now + PerfectionSeconds;
        return [.. ApplyBuff(PlayerId, PerfectionBuff, PerfectionSeconds, now, stacks: _perfection), .. GiveSpiritStats(PerfectionBuff, now, ("perfection_damage_+%_final", 0x5335u, PerfectionMore * _perfection))];
    }

    private IEnumerable<byte[]> PerfectionTick(double now)
    {
        if (_perfection == 0 || now < _perfectionUntil) return [];
        _perfection = 0;
        return GiveSpiritStats(PerfectionBuff, now);
    }

    private double[]? TimedContacts(string effectId, (bool Perfect, double Seconds, int? Stages) end) =>
        PlayerClips.Contact(ClassRow.ObjectType, effectId + (end.Perfect ? "|perfect" : "|end"), MainHand?.Stance, OffHand?.Stance, end.Seconds).Timing?.Contacts;

    // Snipe: "Releasing with Perfect Timing causes the arrow to explode on impact and Consume Freeze on directly Hitting.
    // Consuming Freeze enhances the explosion": the frozen set's explosion then takes the other's place.
    private IEnumerable<byte[]> SnipeExplodes(AttackUse use, int set, (int X, int Y) point, int? struck, double now)
    {
        if (!use.Perfect) return [];
        bool frozen = struck is int i && FrozenForSkills(i, now);
        if (frozen != (use.Id(set) == SnipeFrozenBlast)) return [];
        var sent = new List<byte[]>();
        if (frozen) sent.AddRange(ConsumeFreeze(struck!.Value, now));
        sent.AddRange(AttackArea(use, set, point, SetRadius(use, set), now));
        return sent;
    }

    // Gathering Storm: the dash damages what stands along the way. With Perfect Timing it is the second set's, each enemy it
    // passes releases a shockwave (gathering_storm_perfect_aoe_limit at most), and the bells on the way burst and leave Shocked
    // Ground. Ours: all of the damage happens at the end clip's contact, where the player then is.
    private void DashThrough(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact, double start, double seconds)
    {
        int dash = use.Perfect ? 1 : 0;
        int range = use.Value(dash, "base_melee_dash_range");
        // It goes its whole range, past the place aimed at: the real client went 75 cells at a place 52 away (2026-12-27).
        var end = PlayerMoveEnd(from, aim == (0, 0) ? aim : GeometryTriggerRun.ScaleTo(aim, range), range);
        // Where the dash ends he strikes once more, as far ahead as his weapon reaches (which grows as the area's radius does), over
        // half the radius to each side (0x141ff53f0, 0x141ffb9b0). The client does not show whether that strikes again whom the dash
        // has struck (it plays the hits it is sent): ours, each enemy once.
        double length = Math.Max(1, Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y)), far = SetRange(use, dash) * use.Modifiers.RadiusMultiplier;
        (int X, int Y) ahead = (end.X + (int)Math.Round(aim.X / length * far), end.Y + (int)Math.Round(aim.Y / length * far));
        if (use.Modifiers.Stat("support_stomping_ground") != 0) StompClip(use, use.Gem.Effect.Id + (use.Perfect ? "|perfect" : "|end"), start, seconds, () => true);
        // He crosses from the end clip's dash_start on, and is there at its contact: in the real client 75 cells in 0.2 s, from 0.2 s before the server's
        // contact on (2026-12-27, two uses). That he goes evenly is read off those films.
        if (ClipMoves && AllGlides && PlayerClips.DashStartsAt(ClassRow.ObjectType, use.Gem.Effect.Id + (use.Perfect ? "|perfect" : "|end"), MainHand?.Stance, OffHand?.Stance, seconds) is { } dashes
            && start + dashes < contact)
            ScheduleAction(start + dashes, t =>
            {
                if (_playerLife <= 0) return;
                var at = Walk.Cell(t);
                _backflip = new(at, end, t, contact, OfClip: true);
                _ownWay = (at, end, contact, OwnWaySlack);
            }, cancellable: true);
        Schedule(contact, t =>
        {
            SetDown(end, t);
            double radius = SetRadius(use, 0) + AreaSlack, half = SetRadius(use, 0) / 2;
            var (min, max) = use.Damage(dash);
            var sent = new List<byte[]>();
            var passed = Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0 && (FromLine(MonsterCell(i, t), from, end) <= radius + MonsterBody(i).TargetingSize
                    || FromLine(MonsterCell(i, t), end, ahead) <= half + MonsterBody(i).TargetingSize))
                .Select(i => (Monster: i, Cell: MonsterCell(i, t))).ToList();
            foreach (var (i, _) in passed) sent.AddRange(HitMonster(i, min, max, 0, from, melee: true, t, use, dash));
            if (!use.Perfect) return sent;
            foreach (var (_, cell) in passed.Take(use.Value(0, "gathering_storm_perfect_aoe_limit")))
                sent.AddRange(AttackArea(use, 2, cell, SetRadius(use, 2), t));
            foreach (var bell in _standing.Where(o => o.Bell && FromLine(o.Cell, from, end) <= radius + o.Size).ToList())
            {
                ShatterStanding(bell, t);
                double wide = SetRadius(use, 3);
                sent.AddRange(AttackArea(use, 3, bell.Cell, wide, t));
                sent.AddRange(AddGround(new("ShockedGround", 0, bell.Cell, wide, use.Value(3, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier,
                    Hostile: false, Dot: [], Key: $"storm:{use.SkillId}"), t));
            }
            return sent;
        }, cancellable: true);
    }
}
