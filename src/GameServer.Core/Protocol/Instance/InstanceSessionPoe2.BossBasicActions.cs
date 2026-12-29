namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The bosses' basic actions on the framework (PORTING-POE2.md, wave 89; <see cref="BossBasicActionsPoe2"/>): the stance
/// change a phase starts with, the stance a reset returns to, and the Emerge of a dormant monster woken by a summon or a
/// hand-over. Each is a 0x1c8 action start naming the basic action's skill id; behind
/// <see cref="BossBasicActionsPoe2.Enabled"/>.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>How long a stance change keeps the boss busy when its phase gives no EnterSeconds of its own (ours: the
    /// clips are not timed).</summary>
    public const double BasicActionSeconds = 1.0;

    /// <summary>Whether this session's bosses play their basic actions (default: <see cref="BossBasicActionsPoe2.Enabled"/>,
    /// on unless env Game_POE2_BOSS_BASIC_ACTIONS=0).</summary>
    public bool BossBasicActions { get; init; } = BossBasicActionsPoe2.Enabled;

    /// <summary>The basic action the i-th monster plays now (the session's lock held), and it is busy for
    /// <paramref name="seconds"/>. Nothing when switched off or its variety does not declare it.</summary>
    internal IEnumerable<byte[]> PlayBasicAction(int i, string action, double now, double seconds)
    {
        // (A summoned monster's Emerge: declared by its type's .ot too, animation-clips.json emergeMs; as is the end of a waiting stance, LeavesItsWait.)
        if (!BossBasicActions || !BossBasicActionsPoe2.Declares(_monsters[i].VarietyId, action)
            && !(action == "Emerge" && AnimationClips.VarietyOf(_monsters[i].VarietyId)?.EmergeMs is not null)
            && !(action == "ChangeToStance1" && !_bosses.ContainsKey(i) && LeavesItsWait(i))) yield break;
        if (BossBasicActionsPoe2.Message(MonsterId(i), MonsterCell(i, now), action) is not { } message) yield break;
        // (Recorded 2026-12-27, our client, 19:18:00: the client's Miller stood in his ChangeToStance2 for 2.48 s while the server's
        // walked on, 31 cells ahead at its end.)
        if (HaltsWalk(i, now) is { } halt) yield return halt;
        // (A stance change with a clip lasts as long as that: recorded 2026-12-27, our client, the Miller's ran 2.51 s, his charge was sent
        // after 1.03 s, the client never began it and the server ran it 41 cells far.)
        if (action.StartsWith("ChangeToStance", StringComparison.Ordinal)) seconds = Math.Max(seconds, StanceSeconds(i, action));
        if (seconds > 0)
        {
            seconds /= MonsterActionSpeed(i, now);
            BossBusy(i, now + seconds);
            if (_bosses.TryGetValue(i, out var b)) b.ActsUntil = now + seconds;
        }
        Speaks(i, action, VoiceLines.Of(_monsters[i].VarietyId, null, AnimationClips.ClipNames(Stanced(i, action), action)), now);
        NoteStance(i, action);
        yield return message;
    }

    // How long the clip of a stance change lasts in the client; 0 without one: then the change is over at once (0x142223e60). ChangeToStance1's is the
    // entrance (BossIntroStanceChange) while he has not changed yet; the way back to it is a clip of the stance he is in (Viper's caster_to_spear_01).
    private double StanceSeconds(int i, string key) =>
        key == "ChangeToStance1" && (!StanceClips || StanceOf(i) is null && !StandsInItsStance(i)) ? 0 : (AnimationClips.KeyLengthMs(Stanced(i, key), key) ?? 0) / 1000.0;

    // An action outside a boss's moves begins where he is: his walk ends, as before a move (StartMove).
    internal byte[]? HaltsWalk(int i, double now) =>
        _monsterStates[i].Walk.Stop(now) is { } stop ? SendWalk(MonsterId(i), _monsterStates[i].Walk, stop, now) : null;

    // The ACT stance the i-th monster is created in (MonsterVarieties Stance, animation-clips.json "stance"), or null.
    private string? CreationStance(int i) => AnimationClips.VarietyOf(_monsters[i].VarietyId)?.Stance;

    // On entering a phase (from EnterPhase): its stance change (never into the stance the boss is created in: Beira's
    // stance2 is her pre-emerge idle, not a phase form).
    private IEnumerable<byte[]> BossPhaseBasicAction(int i, BossPhasePoe2 phase, int index, double now)
    {
        if (BossBasicActionsPoe2.ForPhase(_monsters[i].VarietyId, phase, CreationStance(i)) is not { } action) yield break;
        double seconds = Math.Max(BasicActionSeconds, phase.EnterEffect is null ? phase.EnterSeconds : 0), clip = StanceSeconds(i, action);
        bool sent = false;
        foreach (var m in PlayBasicAction(i, action, now, seconds))
        {
            sent = true;
            yield return m;
        }
        // The client moves him by this clip too (Ignagduk's fall off her broom: 600 units), the way he faces: the message has no aim. (Inferred from the
        // entrances and the phases' own skills; no such change is recorded yet.)
        if (!sent || clip <= 0 || !_bosses.TryGetValue(i, out var b)) yield break;
        var (s, at) = (_monsterStates[i], MonsterCell(i, now));
        double facing = s.Facing ?? _monsters[i].Object.Rotation - Math.PI / 2;
        (int X, int Y) aim = (at.X + (int)Math.Round(Math.Cos(facing) * TurnCells), at.Y + (int)Math.Round(Math.Sin(facing) * TurnCells));
        StartClipMove(i, action, at, aim, (int)Math.Round(clip * 1000), NoActionSequence, MonsterActionSpeed(i, now), now);
        if (s.ClipMove is { } run) (run.Follows, b.MayDiffer) = (false, true);
    }

    // At the start of the fight (from StartFight): a boss created in a stance of its own changes to stance 1 (BossBase.ot,
    // introsequence: "boss starts off in stance2, then does change to stance1 when a proximity trigger is triggered").
    // The boss's own skill for it is BossBase.ot's starting effect CTS1BossFightStart (GrantedEffects 2735, ActiveSkills
    // change_to_stance1, ActionTypes ChangeToStance1; bosses.json's "starting" skill), which the ACT's creation stance
    // block plays as its ChangeToStance1 key (Draven's emerge_01, the Executioner's emerge_01 ...); without it, the
    // ChangeToStance1 basic action its .ot declares (Beira, the Executioner, the Crowbell). It keeps the boss busy for
    // that clip (else BasicActionSeconds).
    private IEnumerable<byte[]> BossIntroStanceChange(int i, BossState b, double now)
    {
        if (CrowbellOf(i) is { } crowbell)
        {
            foreach (var m in CrowbellRises(crowbell, b, now)) yield return m;
            yield break;
        }
        if (BossBasicActionsPoe2.StanceNumber(CreationStance(i)) is not > 1) yield break;
        double seconds = AnimationClips.KeyLengthMs(_monsters[i].VarietyId, "ChangeToStance1") is int ms ? ms / 1000.0 : BasicActionSeconds;
        if (b.Data?.SkillId(IntroStanceEffect) is uint skill)
        {
            b.LeftCreationStance = true;
            ArrivesUnhurt(i, seconds, now);
            var at = MonsterCell(i, now);
            BossBusy(i, now + seconds);
            IntroCarries(i, b, at, seconds, now);
            NoteStance(i, "ChangeToStance1");
            yield return InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, at.X, at.Y, skill, MonsterActionFlags);
            foreach (var m in EmergeFromStance(i, b, now)) yield return m;
            yield break;
        }
        if (BossBasicActionsPoe2.ForIntro(_monsters[i].VarietyId, CreationStance(i)) is not { } action) yield break;
        foreach (var m in PlayBasicAction(i, action, now, seconds))
        {
            ArrivesUnhurt(i, seconds, now);
            b.LeftCreationStance = true;
            yield return m;
        }
        if (b.LeftCreationStance) IntroCarries(i, b, MonsterCell(i, now), seconds, now);
    }

    /// <summary>Whether the clip a boss begins the fight with carries him as its MoveEvents say (env <c>Game_POE2_INTRO_CLIP_MOVES=0</c>: he stays).</summary>
    public bool IntroClipMoves { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_INTRO_CLIP_MOVES") != "0";

    // The client plays the entrance's own moves by itself, as every clip's: the Queen of Filth comes out of her pool so (emerge_01: 238 units with
    // nothing in the way of them, then 276 up to a wall; times her scale). The action aims at his own cell, so he goes the way he was created
    // facing (inferred: the client turns nobody to the cell he stands on).
    private void IntroCarries(int i, BossState b, (int X, int Y) at, double seconds, double now)
    {
        if (!IntroClipMoves) return;
        double facing = _monsters[i].Object.Rotation - Math.PI / 2;
        (int X, int Y) aim = (at.X + (int)Math.Round(Math.Cos(facing) * TurnCells), at.Y + (int)Math.Round(Math.Sin(facing) * TurnCells));
        StartClipMove(i, "ChangeToStance1", at, aim, (int)Math.Round(seconds * 1000), NoActionSequence, 1, now);
        EntersOntoPath(i, b);
        if (_monsterStates[i].ClipMove is not null) b.MayDiffer = true;     // brought to the server's cell once he stands
    }

    // The events of an entrance's clip from which on the boss can be met: the Arbiter's "damageable" (8.7 s of 13.9), Viper's and Lumerius'
    // collision, which is off from the clip's first moment (31.7 s of 33.2; the end).
    private static readonly string[] MayBeHitFrom = ["damageable", "start_collidable", "enable_collision", "bb_enable_collision"];

    // In his entrance a boss takes no damage, so no hit there brings him to a phase: to the event of his clip that says so, without one to
    // the clip's end (inferred from those that have it; no file says so of the others).
    private void ArrivesUnhurt(int i, double seconds, double now)
    {
        if (!PhaseFlow) return;
        double until = seconds;
        foreach (var name in MayBeHitFrom)
            if (AnimationClips.KeyEventMs(_monsters[i].VarietyId, "ChangeToStance1", name) is [.., var ms]) { until = Math.Min(seconds, ms / 1000.0); break; }
        MakeUntargetable(i, until, now);
    }

    // Without a ChangeToStance1 clip the client changes the stance at once (0x141fb8d30: 0x142226490 finds no key 0x64). A type
    // that has an Emerge instead (Zalmarath: stance2 is the first frame of emerge_01) rises with that, once: the Emerge action
    // plays its clip and leaves the stance alone (0x141f4ff40), so it comes after the change. Its state `emerged` goes to 1.
    private IEnumerable<byte[]> EmergeFromStance(int i, BossState b, double now)
    {
        string variety = _monsters[i].VarietyId;
        if (b.Risen || _monsters[i].Emerge is { Emerges: true } || AnimationClips.KeyLengthMs(variety, "ChangeToStance1") is not null
            || AnimationClips.KeyLengthMs(variety, "Emerge") is null) yield break;
        foreach (var m in PlayBasicAction(i, "Emerge", now, EmergeSeconds(i)))
        {
            if (PhaseFlow) MakeUntargetable(i, EmergeSeconds(i), now);
            b.Risen = true;
            yield return m;
        }
        if (b.Risen && b.Object.State("emerged") is not null) foreach (var m in SetBossState(i, "emerged", 1)) yield return m;
    }

    /// <summary>BossBase.ot's starting effect for its introsequence (ChangeToStance1BossFightStart).</summary>
    public const string IntroStanceEffect = "CTS1BossFightStart";

    // On a reset (from ResetBoss): back to the stance the boss is created in when the fight left it (Beira: stance2), else
    // to stance 1 after a phase's stance change.
    private IEnumerable<byte[]> BossResetBasicAction(int i, int phaseBefore, bool leftCreationStance, double now) =>
        (leftCreationStance ? BossBasicActionsPoe2.ToStance(_monsters[i].VarietyId, CreationStance(i))
            : phaseBefore > 0 ? BossBasicActionsPoe2.ForReset(_monsters[i].VarietyId) : null) is { } action
            ? PlayBasicAction(i, action, now, 0) : [];

    // A dormant monster woken (from WakeDormant): its Emerge when its type has one, busy for the Emerge clip its ACT names
    // when the data times it (the Putrid Wolf's transform_to_corrupted_wolf_01, 6.8 s; the treant's morph_01, 10.5 s), else
    // BasicActionSeconds.
    // Every type that declares the action and has a clip for it (animation-clips.json emergeMs: the Miller's Drowned climb out
    // of the ground), a boss of the table too unless the client would find no clip.
    private IEnumerable<byte[]> WakeBasicAction(int k, double now)
    {
        string id = _monsters[k].VarietyId;
        var clips = AnimationClips.VarietyOf(id);
        if (SummonedEmerge && clips?.EmergeMs is int ms) return PlayBasicAction(k, "Emerge", now, StandsInItsStance(k) ? EmergeSeconds(k) : ms / 1000.0);
        return BossBasicActionsPoe2.Declares(id, "Emerge") && (clips is null || AnimationClips.Finds(clips, "Emerge", null))
            ? PlayBasicAction(k, "Emerge", now, EmergeSeconds(k))
            : [];
    }

    // The stance a summoned monster's type is made for (MonsterVarieties Stance), where its creation did not tell the client (CreatedStance): it stands in the
    // default one until its ChangeToStance comes. Read in the client: without a clip of its own that action sets the stance and is over at once
    // (0x142223e60). Recorded 2026-12-27 (1.0.0 and 1.0.1): the Executioner's axe helpers, made for stance2, taunted in the default stance, whose
    // Taunt is a clip that loops: the action never ended and none of their later ones was shown. A boss's stances are its script's.
    // It goes out when the Emerge is over, and its first action after it: told together with the Emerge the client never began it (our client,
    // 20:02:50, all three of them).
    private IEnumerable<byte[]> WakeStance(int k, double now)
    {
        if (_bosses.ContainsKey(k) || StandsInItsStance(k) || CreationStance(k) is not { } stance || BossBasicActionsPoe2.StanceNumber(stance) is not > 1
            || BossBasicActionsPoe2.ToStance(_monsters[k].VarietyId, stance) is not { } action) return [];
        double risen = _monsterStates[k].FreeAt;
        if (risen <= now) return Changes(now);
        Schedule(risen, t => _dormant[k] || !MonsterAlive(k) ? [] : Changes(t));
        return [];

        // Without a clip it is over at once, but the client starts no other action in the first 0.03 s of one (0x141e4f922).
        IEnumerable<byte[]> Changes(double t)
        {
            _monsterStates[k].FrameFrom = FrameBegins() + ActionStartLockout;
            return PlayBasicAction(k, action, t, 0);
        }
    }

    /// <summary>Whether every summoned monster whose type has an Emerge plays it (env <c>Game_POE2_SUMMON_EMERGE</c>, on unless
    /// "0"), not only the bosses' table.</summary>
    public bool SummonedEmerge { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SUMMON_EMERGE") != "0";

    /// <summary>How long the k-th monster's Emerge keeps it busy: its ACT's Emerge clip (animation-clips.json), else
    /// <see cref="BasicActionSeconds"/>.</summary>
    internal double EmergeSeconds(int k) =>
        AnimationClips.KeyLengthMs(_monsters[k].VarietyId, "Emerge") is int ms and > 0 ? ms / 1000.0 : BasicActionSeconds;
}
