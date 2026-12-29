using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Hits timed by the client's animation clock (PORTING-POE2.md, "Hit timing from animation data"; Poe2AnimationClock,
/// Poe2AnimationClips): a monster's or minion's action lands when the clip the client plays for it reaches its contact
/// (its "contact" event, else its Circle damage pattern's sweep reaching the target), at the client's clip rate, and
/// lasts the clip. A swing the data cannot time keeps the earlier rule and is logged once as a gap (Game_POE2_ANIMATION_CLOCK=0
/// turns the clock off).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The clips the session times its monsters' actions with.</summary>
    public Poe2AnimationClips AnimationClips { get; set; } = Poe2AnimationClips.Shared;

    /// <summary>The action sequence of a server action without one of its own (0xffff, what every monster 0x1c8 carried
    /// before; seed 0xffff picks one fixed entry of each pool).</summary>
    public const ushort NoActionSequence = 0xffff;

    /// <summary>
    /// Whether the monsters' and minions' actions carry their own sequence (env <c>Game_POE2_ACTION_SEQUENCES=0</c>: all
    /// 0xffff, as before). GGG's servers number them (PoE1 live 2026-10-30, ranged-monster-actions-port.md: a Sand
    /// Spitter's spits 0x80bc, 0x80bd, …, its hits carrying the spit's sequence). The client copies the 0x1c8's u16 to the
    /// action's +0x122 (0x142159684) and seeds the clip choice with it (0x141e64460 / 0x141e63e00, the request's +8), so
    /// a monster plays the whole variety of its pool; the server's prediction (<see cref="Poe2AnimationClips.Swing"/>)
    /// draws with the same seed.
    /// </summary>
    public static bool ActionSequences { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ACTION_SEQUENCES") != "0";

    private readonly Dictionary<uint, ushort> _actionSequences = [];

    /// <summary>
    /// The sequence of the next action of object <paramref name="objectId"/>: its own counter with bit 15 set, as GGG's
    /// (0x80bc, 0x80bd, … on one monster), 0x8001 to 0xfffe and round again (0xffff stays "none"); 0xffff with
    /// <see cref="ActionSequences"/> off. The counter's start on GGG's servers is not known (any value seeds the same way).
    /// </summary>
    private ushort NextActionSequence(uint objectId)
    {
        int n = _actionSequences.GetValueOrDefault(objectId) % 0x7ffe + 1;
        _actionSequences[objectId] = (ushort)n;
        return ActionSequence(n);
    }

    // The sequence its next action will have: what a use rolls from before its 0x1c8 is made.
    internal ushort UpcomingSequence(uint objectId) => ActionSequence(_actionSequences.GetValueOrDefault(objectId) % 0x7ffe + 1);

    /// <summary>Whether the player's actions carry <see cref="InstanceSkillsPoe2.StartAtOnce"/> (env <c>Game_POE2_ACTIONS_AT_ONCE</c>, on
    /// unless "0"). Without it the client keeps a repeat waiting until its own last swing is over and asks only then whether she can pay:
    /// by that time it has the lower mana, and the last swing the mana pays for hits without being played.</summary>
    public static bool ActionsAtOnce { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ACTIONS_AT_ONCE") != "0";

    // The sequence of the player's last 0x1c8, the action the client plays now: a hit, a re-aim or a channel's end names it.
    private ushort _clientSequence = NoActionSequence;

    /// <summary>
    /// The player's action started (0x1c8), numbered like a monster's (<see cref="NextActionSequence"/>). The client seeds
    /// every roll of an action with its sequence and the caster, so one number for all uses (0xffff until 2026-12-25) made
    /// each roll come out the same every time: an 82 % chance always, a 50 % one never. It tests only the sign (1.0:
    /// 0x142533673, 0x1425336f0, 0x14253372b, 0x14221fdcd, 0x14198a0e6, 0x142211013) and compares for equality with what
    /// 0x1cb, 0x1cc and 0x1cd name.
    /// </summary>
    private byte[] StartPlayerAction(int x, int y, int targetX, int targetY, uint skillId, ushort flags, uint? target = null)
    {
        if (ActionsAtOnce) flags |= InstanceSkillsPoe2.StartAtOnce;
        NoteActionOf(skillId, observationTime);
        SpendGlory(skillId, observationTime);
        // The client starts no action for it: the form, the stance and the sequence of the action in progress stay.
        if (IsInstant(skillId)) return Naming(target, InstanceSkillsPoe2.ActionStarted(PlayerId, x, y, targetX, targetY, ShownSkill(skillId), flags, target, NextActionSequence(PlayerId)));
        NoteForm(skillId, observationTime);
        NoteStanceUse(skillId, observationTime);
        ArmedUse(skillId, (x, y), (targetX, targetY), target, observationTime);
        _clientSequence = NextActionSequence(PlayerId);
        BeginManaRun(skillId, observationTime);     // InstanceSessionPoe2.ManaOverTime.cs
        uint shown = ShownSkill(skillId);           // a shot's name is there for one asking
        BeginAimTurn(shown, (x, y), (targetX, targetY), target is not null, observationTime);     // InstanceSessionPoe2.AimTurn.cs
        return Naming(target, InstanceSkillsPoe2.ActionStarted(PlayerId, x, y, targetX, targetY, shown, flags, target, _clientSequence));
    }

    /// <summary>The sequence of an object's <paramref name="n"/>-th action (1-based), as <see cref="NextActionSequence"/>
    /// numbers them.</summary>
    public static ushort ActionSequence(int n) => ActionSequences ? (ushort)(0x8000 | ((n - 1) % 0x7ffe + 1)) : NoActionSequence;

    /// <summary>The sequence a monster's melee action hit (0x1cd) carries: with the clock, the sequence of the swing it
    /// belongs to (kind 0x11, apply now and matched to that action: PoE1's 0x1af kind 3 "process now"), sent at the
    /// clip's contact; without it, none (kind 0x01), as before.</summary>
    private ushort? MeleeHitSequence(int i) => Poe2AnimationClips.Enabled ? _monsterStates[i].SwingSequence : null;

    /// <summary>
    /// When an action of <paramref name="monster"/> that plays ACT key <paramref name="key"/> lands and how long it lasts
    /// (seconds from its start at action speed 1), its swing aimed from <paramref name="at"/> at <paramref name="target"/>
    /// and started with action sequence <paramref name="sequence"/> (the clip choice's seed); null when the clock is off or
    /// the data has a gap (noted once per variety and key).
    /// </summary>
    private (double Contact, double Duration)? ClockedAction(Poe2Monster monster, string? key, (int X, int Y) at,
        (int X, int Y) target, int attackMs, bool melee, ushort sequence) =>
        ClockedSwing(monster, key, at, target, attackMs, melee, sequence) is { } t ? (t.ContactSeconds, t.DurationSeconds) : null;

    /// <summary>The ACT key the client plays for a monster's plain melee whose GrantedEffects row names no Animation
    /// (the ActiveSkills "melee" effects 1195–1199 and the like: 177 of the 250 varieties with a melee in
    /// monster-varieties.json): Animation.datc64 row 1, "Melee". Live 2026-12-01 (logs/combat-client-20261201b.log,
    /// poe2-hit-timing.js on PlayAnimation 0x141e66040): every 0x1c8 of such a skill asked row 1 (307 swings started at
    /// once; the 280 the client first walked into range asked row 4, Run, then row 1), and the contact or trail the clip
    /// fired was that variety's Melee pool entry picked by <see cref="Poe2AnimationClock.Select"/> with the action's
    /// sequence (80 of 80). Before, such a swing had no key, so it was a clock gap timed by the averaged contactMs (a
    /// Werewolf Prowler's 727 ms where its attack_01 hits at 697 and its attack_02 at 758). The code: an attack action's
    /// row (0x141a4df00, called from the action start 0x141a4a500 through 0x141a48200 / 0x141a4ef50) is the skill's
    /// GrantedEffects Animation when it names one, else the action class's vtable +0x720 (the Melee class 0x14321e7c0:
    /// 0x140108820, 1), else Channel (93) for a channelled skill (+0x300), SpellAreaOfEffect (33) for a spell (+0x10 = 1),
    /// Melee for an attack, Idle otherwise. A row the ACT lacks then falls back through Animation.dat
    /// (<see cref="Poe2AnimationClips.PlayedKey"/>).</summary>
    public const string DefaultMeleeKey = "Melee";

    /// <summary>The ACT key of a spell whose GrantedEffects row names no Animation.</summary>
    public const string DefaultSpellKey = "SpellAreaOfEffect";

    /// <summary>Whether a monster's melee hit on the player goes to the client queued (0x1cd kind bit 0 clear, the swing's
    /// own sequence: <see cref="InstanceSkillsPoe2.ActionHit"/>) when the swing is timed by its clip's "contact" event or
    /// by its damage pattern's sweep (<see cref="ClientPlaysQueued"/>), two server frames before that moment, so that the
    /// client plays it at the frame its own animation reaches the contact or its own sweep reaches the player, however
    /// late the client started the swing (live 2026-12-01: 280 of 870 monster actions started only after the client
    /// walked the monster into range first, median 230 ms, up to 2 s, and their hits played that much before the visible
    /// strike). The damage's messages (the life update first) follow at the server's strike (<see cref="MeleeHitOnPlayer"/>).
    /// Env Game_POE2_MONSTER_HIT_SYNC=0 turns it off (the hit then applies at once at the server's contact, as before).</summary>
    public static bool MonsterHitSync { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_HIT_SYNC") != "0";

    /// <summary>How long before its contact a queued melee hit is decided and sent (seconds): two server frames. The client
    /// handles a frame's messages before it advances its animations (Agents/docs/protocol/07 §6), and the clip of an action
    /// read in a frame already advances in that frame, so it runs one frame ahead of the server's count from the 0x1c8:
    /// live 2026-12-01 the contact events fired 0–8 ms before their clip time after the 0x1c8 was read (a Werewolf
    /// Prowler's 697 ms contact at 689 ms, the read of the server's next frame 693 ms in). A hit in the server frame two
    /// before the contact's is therefore read before the frame whose advance fires the contact.</summary>
    public const double QueuedHitLeadSeconds = 2 * FrameMs / 1000.0;

    // A swing's timing on the clock, whether the client plays a queued hit at that moment of its own (ClientPlaysQueued)
    // and, for one timed by its damage pattern, its sweep.
    private (double Contact, double Duration, bool Queueable, SweptSwing? Sweep)? ClockedHit(Poe2Monster monster, string? key, (int X, int Y) at,
        (int X, int Y) target, int attackMs, bool melee, ushort sequence, bool meleeAction = true) =>
        ClockedSwing(monster, key, at, target, attackMs, melee, sequence, near: true) is { } t
            ? (t.ContactSeconds, t.DurationSeconds, ClientPlaysQueued(t.Source, meleeAction),
                SweepOf(t, key, at, target, attackMs, sequence, AnimationClips.StrikeShares(monster.Variety?.AttackEffect ?? -1, t.SweepSets))) : null;

    /// <summary>
    /// A swing timed by its damage patterns' sweeps: the ACT key, attack time and action sequence that pick its clip, the
    /// monster's cell and the cell it was aimed at, when each pattern passes over that cell (null: never) and how long the
    /// swing lasts (seconds of action time). The sweeps turn from the facing of the swing's start, not of the contact
    /// (1.0's 0x141d53a20: the 0x1c8's target cell, action +0x178, less the actor's cell, written once to the swing state's
    /// +0x18), and take an entity only while the frame's slice of the arc passes over its cell (the slices of 0x141d64c20,
    /// the test 0x141d76320: the smaller dot product with the slice's two edge normals is not negative). So what has walked
    /// out of the arc is missed, and what walks along it is struck later. A clip's patterns are swept each on its own (the
    /// driver 0x141d58a70 is handed one pattern), and an entity goes to the hit unless the pattern's list already holds it
    /// (0x141d54810): what the first sweep missed, the second can strike.
    /// </summary>
    internal sealed record SweptSwing(string Key, int AttackMs, ushort Sequence, (int X, int Y) From, (int X, int Y) Aim,
        IReadOnlyList<double?> Sweeps, double Lasts)
    {
        /// <summary>The action speed the swing runs at, for one that keeps it to its end (a kit's, a boss's:
        /// <see cref="ScheduleSweep"/>); the plain swing follows its clock.</summary>
        public double Rate { get; init; } = 1;

        /// <summary>The place and direction its patterns are swept from now, for a swing one of whose patterns takes them anew; null: the start's.</summary>
        public SwingState? State { get; init; }

        /// <summary>The way it is swung now.</summary>
        public (int X, int Y) Facing => State is { } s ? (s.Aim.X - s.From.X, s.Aim.Y - s.From.Y) : (Aim.X - From.X, Aim.Y - From.Y);

        /// <summary>What each sweep deals of the swing's hit when every one strikes for itself
        /// (<see cref="Poe2AnimationClips.StrikeShares(string?, IReadOnlyList{int?})"/>); null: the swing hits once, whole.</summary>
        public double[]? Shares { get; init; }

        /// <summary>How many sweeps before each keep whom they struck from it (<see cref="Poe2AnimationClips.Pattern.Excludes"/>).</summary>
        public IReadOnlyList<int> Excludes { get; init; } = [];

        /// <summary>Which of the patterns go with the monster: their sweep starts from the cell it has reached by then, with the same facing;
        /// the others' from the cell the swing began on (PORTING-POE2.md, "A clip that moves its actor").</summary>
        public IReadOnlyList<bool> Follows { get; init; } = [];

        /// <summary>The damage patterns themselves, for what else they do to those they strike (<see cref="Poe2SwingPush"/>).</summary>
        public IReadOnlyList<Poe2AnimationClips.Pattern> Patterns { get; init; } = [];
    }

    /// <summary>The place and direction of a swing (the client's swing state, action +0x500: +0x10 and +0x18, 1.0.1). Written at the action's start, and when a
    /// pattern begins that has defer_damage_prediction (or the skill melee_defer_damage_prediction): if he has moved since or the pattern has
    /// update_target_direction, by the way his body faces then (0x141d67d50). The patterns after it keep that.</summary>
    internal sealed class SwingState((int X, int Y) from, (int X, int Y) aim, (int Pattern, double At)[] renews)
    {
        public (int X, int Y) From = from, Aim = aim;
        public bool Renewed;
        public int Next;
        // Which patterns take it anew, and when each begins (seconds of action time).
        public (int Pattern, double At)[] Renews { get; } = renews;
    }

    private static bool DefersSwing(IEnumerable<string>? flags) => flags?.Contains("melee_defer_damage_prediction", StringComparer.Ordinal) == true;

    // `defers`: the skill has melee_defer_damage_prediction, so every pattern may take the place anew.
    private SweptSwing? SweepOf(Poe2AnimationClips.SwingTiming? t, string? key, (int X, int Y) at, (int X, int Y) aim,
        int attackMs, ushort sequence, double[]? shares = null, bool defers = false)
    {
        if (t is not { Source: "sweep" } || key is null) return null;
        var patterns = AnimationClips.ClipOf(t.Ao, t.Clip)?.Patterns ?? [];
        var renews = !ClipFaces ? [] : patterns.Select((p, n) => (Pattern: n, At: (p.Keys is [[var first, ..], ..] ? first : 0) * t.DurationSeconds))
            .Where(p => defers || (patterns[p.Pattern].Anew & 1) != 0).OrderBy(p => p.At).ToArray();
        return new(key, attackMs, sequence, at, aim, t.SweepsSeconds, t.DurationSeconds) { Shares = shares, Excludes = t.SweepExcludes,
            Follows = [.. patterns.Select(p => !p.Stays)], Patterns = patterns, State = renews.Length > 0 ? new(at, aim, renews) : null };
    }

    // The swing as it is swept at action time `upTo`: its place and direction taken anew by the patterns that have begun by then.
    private SweptSwing Renewed(int i, SweptSwing swing, double upTo, (int X, int Y) present)
    {
        if (swing.State is not { } state) return swing;
        for (; state.Next < state.Renews.Length && upTo >= state.Renews[state.Next].At; state.Next++)
        {
            int how = swing.Patterns[state.Renews[state.Next].Pattern].Anew;
            if (present == state.From && (how & 2) == 0) continue;
            // By the target's cell when it says so and no window of the clip has turned him; else by his body.
            double? body = ClipMoveOf(i, swing.Sequence) is { } run ? run.Move.Facing : _monsterStates[i].Faced is { } faced && faced.Sequence == swing.Sequence ? faced.Angle : null;
            (double x, double y) = body is { } angle ? (Math.Cos(angle), Math.Sin(angle))
                : (how & 4) != 0 && present != swing.Aim ? (swing.Aim.X - present.X, swing.Aim.Y - present.Y) : (state.Aim.X - state.From.X, state.Aim.Y - state.From.Y);
            double length = Math.Sqrt(x * x + y * y);
            if (length == 0) continue;
            // (Far off, so that whole cells keep the angle: only the direction counts, Poe2AnimationClock.SwingFacing.)
            (state.From, state.Aim, state.Renewed) = (present, (present.X + (int)Math.Round(1000 * x / length), present.Y + (int)Math.Round(1000 * y / length)), true);
        }
        return state.Renewed ? swing with { From = state.From, Aim = state.Aim } : swing;
    }

    /// <summary>
    /// A swing's sweeps followed over a target that moves: when the next of them strikes it, each tested for itself. Once
    /// per look, with when each passes over the target's cell now and the action time the look reaches to.
    /// </summary>
    internal sealed class SweepFollower(int patterns)
    {
        // Whether each sweep was still to reach the target at the last look, and the action time that look reached to.
        private readonly bool[] _ahead = [.. Enumerable.Repeat(true, patterns)];
        private double _sweptTo;
        // The sweeps that have struck: each strikes a target once.
        private readonly bool[] _struck = new bool[patterns];
        private int _next = -1;

        /// <summary>Which sweep the last <see cref="Strike"/> was; -1: none yet.</summary>
        public int Last { get; private set; } = -1;

        /// <summary>The sweep of the last <see cref="Next"/>'s strike has struck, and with it those after it that leave out whom
        /// it struck.</summary>
        /// <returns>What it deals of the hit.</returns>
        public double Strike(SweptSwing? swing)
        {
            if (_next < 0) return 1;
            _struck[Last = _next] = true;
            for (int p = _next + 1; p < _struck.Length && p < swing?.Excludes.Count; p++) _struck[p] |= swing.Excludes[p] >= p - _next;
            return swing?.Shares is { } shares ? shares[_next] : 1;
        }

        /// <summary>The first strike to come or due (seconds of action time), or null when none is in sight: a sweep that
        /// has yet to pass the target's cell, or one the target has crossed (still coming to it at the last look, behind it
        /// now). A sweep that had passed, or did not cover, the target before does not strike what is behind it.</summary>
        public double? Next(IReadOnlyList<double?> times, double upTo)
        {
            double? strike = null;
            _next = -1;
            for (int p = 0; p < _ahead.Length; p++)
            {
                if (_struck[p]) continue;
                double? at = p < times.Count ? times[p] : null;
                bool strikes = at > _sweptTo || at is not null && _ahead[p];
                if (strikes && !(at >= strike)) (strike, _next) = (at, p);
                // (A hit due by a rounding error only is still to come, and so is one due that waits for an earlier sweep's.)
                _ahead[p] = strikes || at > upTo - 1e-6;
            }
            _sweptTo = upTo;
            return strike;
        }
    }

    // When each sweep of the i-th monster's swing passes over `cell` (seconds of action time; null, or no entry: never).
    // Farther than `reach` none does: the range gates a sweep's candidates.
    // `present`: where the monster is then, for the patterns that go with it.
    private IReadOnlyList<double?> SweepTimes(int i, SweptSwing swing, (int X, int Y) cell, double reach, (int X, int Y) present)
    {
        var times = SweepTimes(i, swing, cell, reach);
        if (present == swing.From || !swing.Follows.Contains(true)) return times;
        var there = SweepTimes(i, swing with { From = present, Aim = Facing(swing.From, swing.Aim, present) }, cell, reach);
        return [.. swing.Sweeps.Select((_, p) => (swing.Follows[p] ? there : times).ElementAtOrDefault(p))];
    }

    private IReadOnlyList<double?> SweepTimes(int i, SweptSwing swing, (int X, int Y) cell, double reach)
    {
        if (Distance(swing.From, cell) > reach) return [];
        if (_monsters[i].Variety is not { } v) return swing.Sweeps;
        var (t, gap) = TimedSwing(_monsters[i], v, swing.Key, swing.From, swing.Aim, cell, swing.AttackMs, true, swing.Sequence);
        return t is not null ? t.SweepsSeconds : gap!.EndsWith(Poe2AnimationClips.NotCovered, StringComparison.Ordinal) ? [] : swing.Sweeps;
    }

    // Moves the contact of the i-th monster's swept swing to where its target is now: the client tests each frame's slice
    // of the arc against the target's cell then (SweptSwing). The slice of this tick ends where the hit is decided, two
    // frames ahead for a queued one.
    private void FollowSweep(int i, MonsterState s, ActionClock clock, double now)
    {
        if (s.Sweep is not { } swing || s.Hit is null || s.Throw || clock.Rate <= 0) return;
        (int X, int Y) cell;
        if (s.SwingTarget is not uint id) cell = Walk.Cell(now);
        else if (FindMinion(id) is { } minion) cell = MinionCell(minion, now);
        else return;
        double upTo = clock.Elapsed(now) + (s.HitQueued ? QueuedHitLeadSeconds * clock.Rate : 0);
        if (upTo >= swing.Lasts) TraceSweepMissed(i, s, swing, now);
        var present = ActionCell(i, s.SwingFrom, s.SwingSequence, now + (s.HitQueued ? QueuedHitLeadSeconds : 0));
        s.ClockContact = s.Follower!.Next(SweepTimes(i, Renewed(i, swing with { From = s.SwingFrom }, upTo, present), cell, MonsterReach(i) + DodgeSlack, present), upTo)
            ?? double.PositiveInfinity;
    }

    // What the plain swing's strike deals of its hit, its sweep done with.
    private static double StrikeOf(MonsterState s) =>
        s is { Throw: false, Clock: not null, Follower: { } follower } ? follower.Strike(s.Sweep) : 1;

    // The plain swing of a combo goes on to its next strike (SweptSwing.Shares); any other has hit.
    private void NextStrike(int i, MonsterState s, double now)
    {
        if (s is not { Hit: null, Throw: false, Sweep.Shares: not null, Clock: { } clock }) return;
        s.Hit = s.ClockContact = double.PositiveInfinity;
        FollowSweep(i, s, clock, now);
        s.Hit = clock.Deadline(s.ClockContact);
    }

    // The same for a kit's or a boss's swept melee begun at `start`, which runs on the schedule: looks at the target's cell
    // every frame until a sweep strikes it (`strike`: the time it is decided, `lead` seconds before the hit's own, and the
    // hit's, with what it deals of the hit) or the swing is over; a combo's (SweptSwing.Shares) go on to the next. `target` null: the swing is off.
    private void ScheduleSweep(int i, SweptSwing swing, double start, double lead, double reach,
        Action<double, Func<double, IEnumerable<byte[]>>> schedule, Func<double, (int X, int Y)?> target,
        Func<double, double, double, IEnumerable<byte[]>> strike, Action<double>? missed = null)
    {
        var follower = new SweepFollower(swing.Sweeps.Count);
        bool struck = false;
        void Look(double at, double elapsed) => schedule(at, t =>
        {
            if (target(t) is not { } cell) return [];
            double upTo = elapsed + lead * swing.Rate;
            var present = ClipFaces && ClipMoveOf(i, swing.Sequence) is { } run ? run.Move.Cell : ActionCell(i, swing.From, swing.Sequence, t + lead);
            double? contact = follower.Next([.. SweepTimes(i, Renewed(i, swing, upTo, present), cell, reach, present).Select(c => c is double x ? Math.Min(x, swing.Lasts) : c)], upTo);
            double wait = contact is double due ? (due - upTo) / swing.Rate : double.PositiveInfinity;
            if (wait <= 1e-6)
            {
                double share = follower.Strike(swing);
                struck = true;
                if (swing.Shares is not null) Look(t, elapsed);
                return OfSweep(i, swing, follower.Last, swing.Rate, () => strike(t, t + lead + Math.Min(wait, 0), share));
            }
            if (upTo >= swing.Lasts)
            {
                if (!struck) missed?.Invoke(t);
                return [];
            }
            double step = Math.Min(wait, FrameMs / 1000.0);
            Look(t + step, elapsed + step * swing.Rate);
            return [];
        });
        Look(start, 0);
    }

    /// <summary>
    /// Whether the client plays a monster's queued hit (0x1cd kind 0x10) at the moment the server timed the swing by
    /// (<paramref name="source"/>, <see cref="Poe2AnimationClips.SwingTiming.Source"/>):
    /// <list type="bullet">
    /// <item>"contact": the clip's contact event runs the attack action's hit (0x141a487a0, the vtable +0x7b0 of the Melee
    /// class 0x14321e7c0 and of the other attack actions) → 0x14197d780, which plays the queued entries of the action's
    /// sequence and index whose count is the action's hit counter (+0x141, then incremented; the queue compares
    /// sequence, index and count, 0x141993040);</item>
    /// <item>"sweep", for the Melee class (<paramref name="meleeAction"/>): its swing driver (0x141a1ade0) pushes the
    /// pattern's shape for the frame's progress range, each entity the shape takes is recorded once per pattern
    /// (0x141a166c0, 0x141a17b60) and handed to vtable +0x838 (0x141a16550), which calls +0x840 (0x141a162a0) →
    /// 0x141a4d810 → 0x14197d6b0 (twice for a two-handed swing, 0x141a4ecb0 = 3): that plays the queued entry of the
    /// action's sequence, index and count for that very target (0x14198d720 finds it by target +0x94 too) without moving
    /// the counter. So a sweep plays the player's queued hit in the frame its own sweep reaches the player.</item>
    /// </list>
    /// A queued hit the action never reaches waits for the action's end (0x141e53890) or its clone's removal
    /// (0x141e5a7c0). (The damage-pattern step named 0x141a20110 before is not this: it is one skill's area check,
    /// called only from 0x14159f810, that plays a square round a cell.)
    /// </summary>
    internal static bool ClientPlaysQueued(string source, bool meleeAction) =>
        source == "contact" || source == "sweep" && meleeAction;

    // Whether the i-th monster's melee hit on the player, timed as `clocked`, goes queued (MonsterHitSync).
    private bool QueuesHit(int i, bool queueable, uint? target) =>
        MonsterHitSync && MonsterHitEvent && queueable && target is null && MeleeHitSequence(i) is { } q && q != NoActionSequence;

    // The same with the clip's whole timing (every contact event: a boss barrage's releases).
    private Poe2AnimationClips.SwingTiming? ClockedSwing(Poe2Monster monster, string? key, (int X, int Y) at,
        (int X, int Y) target, int attackMs, bool melee, ushort sequence, bool near = false)
    {
        if (!Poe2AnimationClips.Enabled || monster.Variety is not { } v) return null;
        if (key is null)
        {
            Poe2AnimationClips.NoteGap($"{v.Id}", "the skill names no Animation key in the clips file");
            return null;
        }
        var (t, gap) = TimedSwing(monster, v, key, at, target, target, attackMs, melee, sequence, near);
        if (t is null)
        {
            Poe2AnimationClips.NoteGap($"{v.Id} {key}", gap!);
            return null;
        }
        return t;
    }

    // The timing of a swing from `at` aimed at `aim`, on a target at `struck`.
    private (Poe2AnimationClips.SwingTiming? Timing, string? Gap) TimedSwing(Poe2Monster monster, Poe2Monsters.Variety v, string key,
        (int X, int Y) at, (int X, int Y) aim, (int X, int Y) struck, int attackMs, bool melee, ushort sequence, bool near = false)
    {
        // The sweep turns from the client's own facing (Poe2AnimationClock.SwingFacing: the 0x1c8's target cell less the
        // monster's, scaled to its attack distance and rounded) and reaches by its melee range (MeleeRange: the actor's
        // scale, its size and the player's body).
        var facing = Poe2AnimationClock.SwingFacing((aim.X - at.X, aim.Y - at.Y), v.MaximumAttackDistance);
        return AnimationClips.Swing(Stanced(monster, v.Id, key), key, sequence, monster.Object.Model, facing, (struck.X - at.X, struck.Y - at.Y),
            attackMs / 1000.0, melee, SweepReach(v), near);
    }

    private static Poe2AnimationClock.Reach SweepReach(Poe2Monsters.Variety v) => new(v.ModelSizeMultiplier / 100.0, v.Body.Size, Poe2ClientReach.Player);

    // How long the i-th monster's action that plays ACT key `key` lasts on the client (seconds at action speed 1), its clip
    // timed or not (Poe2AnimationClips.ActionSeconds); 0 when the clock is off or the clips do not know it.
    private double ClipSecondsOf(int i, string? key, double seconds, ushort sequence) =>
        Poe2AnimationClips.Enabled && key is not null && _monsters[i].Variety is { } v
            && AnimationClips.ActionSeconds(Stanced(i, key), key, sequence, _monsters[i].Object.Model, seconds) is double s ? s : 0;

    // The ACT key of a variety's GrantedEffects row (its melee: Melee; the sling: Snipe).
    private string? AnimationKeyOf(Poe2Monster monster, int effect) =>
        monster.Variety is { } v && effect >= 0
            ? AnimationClips.KeyOf(v.Id, effect) ?? (effect == v.AttackEffect && AnimationClips.HasVariety(v.Id) ? DefaultMeleeKey : null)
            : null;

    // The i-th monster's swing in progress on the clock: settles its rate (its action speed; 0 while frozen) and
    // derives its hit and its end from the clip's contact and length (the Actor body's progress factor applies to the
    // swing under way, as PoE1's 0x141ea3840 does).
    private void RetimeSwing(int i, double now)
    {
        var s = _monsterStates[i];
        if (s.Clock is not { } clock) return;
        clock.SetRate(now, IsMonsterFrozen(i, now) || IsTimeStopped(i, now) ? 0 : MonsterActionSpeed(i, now) * s.SwingSpeed);
        FollowSweep(i, s, clock, now);
        if (s.Hit is not null) s.Hit = clock.Deadline(s.ClockContact);
        double end = clock.Deadline(s.ClockDuration);
        s.FreeAt = s.NextDecision = end;
        ChainEnds(i, end);
        if (now < end) return;
        s.Clock = null;
        if (s.Hit is double.PositiveInfinity) s.Hit = null;     // its sweep passed over nothing
    }
}
