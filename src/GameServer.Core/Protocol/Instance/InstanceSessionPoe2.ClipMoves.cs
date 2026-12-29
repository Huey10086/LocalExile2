using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The moves of the monsters' own clips (an .ao MoveEventType; PORTING-POE2.md, "A clip that moves its monster"). The
/// client starts one at its event (0x1421d2ba0 → 0x142332230): the vector times the actor's scale, turned by the object's
/// facing then (0x1420fe630), in a straight line over the event's time, up to a wall or a body. Between the events the
/// object turns to its target by the clip's turn events (0x141c16110), so each part of a combo has its own direction.
/// A clip whose moves start inside such a turn is not left to chance: a combo that runs straight through the player has her
/// behind it within a degree, and to which side it turns then would hang on the client's frames. So that action names no
/// target object, only her cell, and the server turns it (S→C 0x1cb) as the clip turns it to her, to a side it chose, and
/// sends the direction a move starts in early enough to be reached (<see cref="SettleSeconds"/>).
/// The clips of <see cref="ShownClipMoves"/> are followed so. Every other clip of a boss is followed as the client plays it by
/// itself (<see cref="BossClipMovesEnabled"/>): no message, the action names the player, and the turns are the clip's.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the clips' own moves are followed (env <c>Game_POE2_CLIP_MOVES</c>, on unless "0").</summary>
    public bool ClipMovesEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CLIP_MOVES") != "0";

    private const string Siro = "Metadata/Monsters/GemlingPetMiniboss/GemlingPetMiniboss.ao";

    // The last direction before a move is sent this long before it, and is the one the object has turned to a little
    // earlier: what is between is for the message's way and the client's frame. A re-aim's cell lies far off, as the client
    // takes it from where its own object is.
    private const double LastTurnSeconds = 0.16, SettleSeconds = 0.08, TurnEverySeconds = 0.06;
    private const int TurnCells = 150;

    /// <summary>Whether every clip's move is followed and not only the shown ones (env <c>Game_POE2_CLIP_MOVES=all</c>), for
    /// measuring; no 0x1dd follows the others.</summary>
    public bool AllClipMoves { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CLIP_MOVES") == "all";

    /// <summary>Whether the clips of every boss are followed and not only the shown ones (env <c>Game_POE2_BOSS_CLIP_MOVES</c>, on
    /// unless "0"): the client makes each of these moves whether or not the server knows of it. By this rule the recorded actions of
    /// 144 bosses were replayed against the client's own cells (2026-12-27; PORTING-POE2.md, "Every boss's clips").</summary>
    public bool BossClipMovesEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_CLIP_MOVES") != "0";

    // Seen not to be what the client plays: Avelyne's dance on the maps (four times another clip, 5.15 s long, without a move).
    private static readonly HashSet<(string Ao, string Clip)> NotPlayedAsKnown =
        [("Metadata/Monsters/WifeMonster/VampireQueenBossMAP.ao", "dance_01")];

    /// <summary>Clips whose root motion the client plays back first and then ahead, the other way round than its values say: the Raven Trickster's
    /// lightning, all four filmed uses (6 cells away from her and back; his fire and his wall go as they say). Why is not known.</summary>
    public static readonly IReadOnlySet<(string Ao, string Clip)> PlayedBackwards = new HashSet<(string, string)>
        { ("Metadata/Monsters/DeliriumTangmazu/TangmazuBoss.ao", "phase02_lightning_spammable_01") };

    /// <summary>Whether the turns of a followed boss's clip are sent (env <c>Game_POE2_CLIP_STEER</c>, on unless "0"); off, a clip
    /// that turns into its moves is not followed by default.</summary>
    public bool ClipSteerEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CLIP_STEER") != "0";

    /// <summary>The clips (rig, clip) followed by default: those whose rule was replayed against the client's own cells.</summary>
    public static readonly IReadOnlySet<(string Ao, string Clip)> ShownClipMoves = new HashSet<(string, string)>
    {
        ("Metadata/Monsters/Wretches/StatueWretch.ao", "attack_01"),
        (Siro, "slip_attack_01"), (Siro, "slip_attack_02"), (Siro, "gem_blast_combo_01"),
        (Siro, "attack_01"), (Siro, "attack_02"), (Siro, "whirling_leap_01"),       // by their root motion
        ("Metadata/Monsters/SwollenMiller/SwollenMiller.ao", "combo_01"),
    };

    private sealed class ClipMoveRun
    {
        public required Poe2ClipMove Move;
        public required (int X, int Y) Aim;
        public required bool Follows;                   // the action has the player as its target object
        public required double Rate, Last;
        public required ushort Sequence;
        public required (int X, int Y) From;
        public required double Started;                 // the facing at its start
        public double TurnAt;                           // when the next re-aim is due
        public double? Held;                            // the direction of the move that is about to start
        public int Side, Window = -1;
        public bool Done;
        public bool Settles = true;                     // the glide after its last move (else the boss's own settle, after the action)
        public (int X, int Y)? Pushed;                  // the cell a push puts it on while it plays
        public double? SettleAt;                        // when the client's object is brought to the server's cell
        public bool Stun;                               // a heavy stun's clip (StunCarries)
        public BossMoveCastPoe2? Hits;                  // the charge's hit, when it runs into the player
        public Action<(int X, int Y), double>? Meets;   // the same of an ordinary monster's
        public bool NamesNobody;                    // a charge taken along by a fellow's
        public int Reach;                               // the cells round it that hit takes
    }

    // The followed move of the clip the i-th monster's action plays, the rate it plays at beside the action's, and whether it is a shown one; null when
    // nothing is followed.
    private (Poe2ClipMove Move, double Own, bool Shown, string Ao, string Clip)? ClipMoveFor(int i, string? key, (int X, int Y) at, (int X, int Y) aim, int attackMs,
        ushort sequence, bool steer, bool always = false)
    {
        if (!ClipSteerEnabled) steer = false;
        if (!ClipMovesEnabled || !Poe2AnimationClips.Enabled || key is null || _monsters[i].Variety is not { } variety
            || AnimationClips.Played(Stanced(i, key), key, sequence, _monsters[i].Object.Model, attackMs / 1000.0) is not { } t) return null;
        bool shown = AllClipMoves || ShownClipMoves.Contains((t.Ao, t.Clip));
        bool boss = _bosses.ContainsKey(i);
        if (!shown && !always && !((boss ? BossClipMovesEnabled : MonsterClipMovesOn && MonsterClipRule) && !NotPlayedAsKnown.Contains((t.Ao, t.Clip)))) return null;
        if (AnimationClips.ClipOf(t.Ao, t.Clip) is not { } clip || clip is not { BodyMoves.Length: > 0 } and not { Root.Length: > 1 }) return null;
        if (!shown && !boss && !always && !NeedsTheWholeRule(clip)) return null;
        if (PlayedBackwards.Contains((t.Ao, t.Clip)) && clip.Root is { } root) clip = clip with { Root = [.. root.Select(r => -r)] };
        var moves = clip.BodyMoves ?? [];
        // Towards the target through bodies, or over what is in the way, or by the action's own step: the client's distances for these are not
        // known. (One towards the target that bodies stop goes as any other: recorded for Morwyn and Torvian, it ends where the two touch, 8.5
        // cells apart, or goes its whole way when she has left it.)
        if (moves.Any(m => m.ToTarget && m.Stops != "Everything" || m.Stops == "LeapOver") || !shown && clip.Moves?.Any(m => m.Dash) == true) return null;
        // (A clips file from before the turns were read would send the combo straight on.)
        if (!AllClipMoves && t.Clip == "gem_blast_combo_01" && clip.Turns is null) return null;
        // The clip's own rate: an action timed by something else than its clip plays it faster or slower.
        double own = t.Seconds > 0 ? clip.Length / 1000.0 / t.Seconds : 1;
        int touch = MonsterBody(i).ObjectSize + Poe2ClientReach.Player.Size;
        var move = new Poe2ClipMove(clip, at, aim, BossScale(i)) { Touch = touch };
        if (!shown && !move.Goes) return null;
        if (shown && move.TurnsIntoMoves)
        {
            if (steer) move = new(clip, at, aim, BossScale(i)) { Touch = touch, Steered = true };
            else if (!AllClipMoves) return null;
        }
        move.Pace = own;
        return (move, own, shown, t.Ao, t.Clip);
    }

    // `ownWay`: an ordinary monster's action that moves it by its class (MonsterMove.CarriesItself); only a shown clip is followed then.
    private void StartClipMove(int i, string? key, (int X, int Y) at, (int X, int Y) aim, int attackMs, ushort sequence, double rate,
        double now, bool steer = false, bool ownWay = false)
    {
        var s = _monsterStates[i];
        s.ClipMove = null;
        if (ClipMoveFor(i, key, at, aim, attackMs, sequence, steer) is not { } made || ownWay && !made.Shown) return;
        var move = made.Move;
        s.ClipMove = new()
        {
            Move = move, Aim = aim, Sequence = sequence, From = at, Started = move.Facing, Follows = aim == Walk.Cell(now), Rate = rate * made.Own,
            Last = now, Settles = made.Shown,
        };
        if (made.Ao == "Metadata/Monsters/Wretches/StatueWretch.ao") s.ClipMovedFrom = at;
    }

    // Whether a shape takes a player who stays although the clip carries the boss off before its contact (Aurelian's retreat: 31 cells); null when
    // nothing carries him. Yes too when it does so from none of the distances the move is used from.
    private bool? ReachesAfterClipMove(int i, string key, (int X, int Y) at, (int X, int Y) aim, (int X, int Y) player, int attackMs, double contact,
        Poe2Bosses.Skill skill, GeometrySkill shape, StrikePlace? strikeAt, (int Least, int Most, int? Ahead) range)
    {
        ushort sequence = UpcomingSequence(MonsterId(i));
        if (ClipMoveFor(i, key, at, aim, attackMs, sequence, false) is not { Shown: false } made) return null;
        var lands = MonsterLands(i);
        return CarriedTakes(i, made.Move, contact * made.Own, shape, strikeAt, at, aim, player, lands)
            || !CarriedReaches(i, key, attackMs, sequence, contact, skill, shape, strikeAt, range);
    }

    // Whether the shape takes a player who stays from any of the distances its move is used from, after the clip has carried the boss.
    private bool CarriedReaches(int i, string key, int attackMs, ushort sequence, double contact, Poe2Bosses.Skill skill, GeometrySkill shape, StrikePlace? strikeAt,
        (int Least, int Most, int? Ahead) range)
    {
        if (ClipMoveFor(i, key, (0, 0), (1, 0), attackMs, sequence, false) is not { } made) return true;
        if (_clipReach.TryGetValue((i, skill.Id, made.Clip, strikeAt is not null, range.Least), out bool known)) return known;
        return _clipReach[(i, skill.Id, made.Clip, strikeAt is not null, range.Least)] = Enumerable.Range(range.Least, Math.Max(0, range.Most - range.Least + 1)).Any(d =>
            ClipMoveFor(i, key, (0, 0), (range.Ahead ?? d, 0), attackMs, sequence, false) is { } there
            && CarriedTakes(i, there.Move, contact * there.Own, shape, strikeAt, (0, 0), (range.Ahead ?? d, 0), (d, 0), null));
    }

    private bool CarriedTakes(int i, Poe2ClipMove move, double clipSeconds, GeometrySkill shape, StrikePlace? strikeAt, (int X, int Y) from, (int X, int Y) to,
        (int X, int Y) target, Func<int, int, bool>? open)
    {
        int apart = MonsterBody(i).Size + Poe2ClientReach.Player.Size;
        move.Step(clipSeconds, to, (_, there, stops) => !(stops is "Everything" or "Terrain" && open is not null && !open(there.X, there.Y))
            && !(stops is "Everything" or "ObjectsOnly" && Math.Pow(there.X - target.X, 2) + Math.Pow(there.Y - target.Y, 2) < apart * apart));
        return Poe2GeometryAttack.Reaches(shape, null, move.Cell, to, target, BossScale(i), strikeAt, from, (Math.Cos(move.Facing), Math.Sin(move.Facing)));
    }

    // The strike point, or null (his own cell) when from it the shape takes nobody ahead after his clip has carried him, and from his own cell it does:
    // as Poe2GeometryAttack.StrikeAt decides for a boss who stands (Paulius' slam_02, Azmadi's slam_rupture_03: 6 and 8 cells ahead, then 16 and 9 more).
    private StrikePlace? CarriedStrikeAt(int i, string? key, int attackMs, ushort sequence, double contact, Poe2Bosses.Skill skill, GeometrySkill shape, StrikePlace? strikeAt,
        (int Least, int Most, int? Ahead) range) =>
        strikeAt is not null && key is not null && Poe2GeometryAttack.StartDistance && ClipMoveFor(i, key, (0, 0), (1, 0), attackMs, sequence, false) is { Shown: false }
            && !CarriedReaches(i, key, attackMs, sequence, contact, skill, shape, strikeAt, range)
            && CarriedReaches(i, key, attackMs, sequence, contact, skill, shape, null, range) ? null : strikeAt;

    private readonly Dictionary<(int Boss, string Skill, string Clip, bool AtStrike, int Least), bool> _clipReach = [];

    /// <summary>Whether a followed clip ends with the client's object brought to the server's cell (S→C 0x1e0, a glide at its
    /// walking speed; nothing moves when it is there already), so that no difference is carried into the next action (env
    /// <c>Game_POE2_CLIP_SETTLE</c>, on unless "0").</summary>
    public bool ClipSettleEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CLIP_SETTLE") != "0";

    // The glide has the time a walk over these cells takes: what the rule's own error comes to (95 of 100 looks).
    private const double SettleCells = 3;

    /// <summary>Whether a boss is settled only after an action that may have moved him (env <c>Game_POE2_SETTLE_ONLY_MOVED</c>, on unless "0": after every one).</summary>
    public bool SettleOnlyMoved { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SETTLE_ONLY_MOVED") != "0";

    /// <summary>Whether bosses and monsters are left where their action ended on the client, without the glide to the server's cell (env <c>Game_POE2_BOSS_NO_GLIDE</c>,
    /// on unless "0"). The official server sends 0x1e0 after no attack (28 Dec 2026, 1.0.1: 349 in 799,116 messages, 334 to flying or drifting things, the 15 to monsters each
    /// in the frame of a 0x1fc). The client showed ours as a slide in the idle clip (up to 22 cells). What a clip leaves between the two is
    /// not taken back: a direction walk keeps a lag along its line (<see cref="BossLegsByOrder"/> walks it off).</summary>
    public static bool BossesKeepFromGliding { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_NO_GLIDE") != "0";

    // A boss's walk that has gone nowhere for this long is stopped and settled; and a boss is settled at most this often
    // (both ours), so that a chase does not become a row of stops.
    private const double StuckSeconds = 0.5, SettleEverySeconds = 1;

    /// <summary>
    /// The client's object of a standing or stopping boss is brought to the server's cell, whatever moved it: a clip that is not
    /// followed, a walk one of the two had to take round a body and the other had not, a walk cut off by an action. The
    /// server cannot see the client's cell, so it asks after each of these (<c>MayDiffer</c>); the glide does nothing when he is
    /// there. Empty when nothing is due. Not for a boss that never walks or whose height is its own (a glide ends on the ground).
    /// </summary>
    private List<byte[]> SettleBoss(int i, BossState b, double now)
    {
        var s = _monsterStates[i];
        double speed = (_monsters[i].Variety?.MovementSpeed ?? 0) * MonsterSpeedScale;
        if (!ClipSettleEnabled || b.Script.Immobile || speed <= 0 || b.Object.StateHeight is not null || now - b.SettledAt < SettleEverySeconds) return [];
        var sent = new List<byte[]>();
        if (BossesKeepFromGliding)
        {
            (b.MayDiffer, b.SettledAt, b.Stands) = (false, now, (MonsterCell(i, now), now));
            return s.Walk.Stop(now) is { } halt ? [SendWalk(MonsterId(i), s.Walk, halt, now)] : [];
        }
        if (s.Walk.Stop(now) is { } stop) sent.Add(SendWalk(MonsterId(i), s.Walk, stop, now));
        var cell = MonsterCell(i, now);
        double seconds = SettleCells / speed;
        s.FreeAt = Math.Max(s.FreeAt, now + seconds);
        // (Straight on: he goes on as soon as the glide is over, not at his next turn to decide.)
        s.NextDecision = BossStraightOn && s.NextDecision <= now + 1.5 * DecisionSeconds ? now + seconds : Math.Max(s.NextDecision, now + seconds);
        (b.MayDiffer, b.SettledAt, b.Stands) = (false, now, (cell, now));
        s.Walk.Synced(now);
        sent.Add(InstanceMovementPoe2.MoveTo(MonsterId(i), cell.X, cell.Y, (float)seconds));
        return sent;
    }

    /// <summary>Whether an ordinary monster's table charge runs, starts and hits by its row as a boss's does (env <c>Game_POE2_MONSTER_CHARGES</c>, on unless "0": it is
    /// carried to beside the player at its hit's time).</summary>
    public bool MonsterCharges { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_CHARGES") != "0";

    // The row of an ordinary monster's charge, when the clips know how it runs (the Quadrilla's and the Vaal Savage Brute's are not known).
    private Poe2AnimationClips.TableCharge? TableChargeOf(int i, MonsterMove move) =>
        MonsterCharges && ClipMovesEnabled && Poe2AnimationClips.Enabled && move.Charge is { } skill && !_bosses.ContainsKey(i)
            && AnimationClips.TableCharges.TryGetValue(skill.SkillId.ToString(System.Globalization.CultureInfo.InvariantCulture), out var row)
            && Known(i, "ChargeEnd") && (!row.Start || Known(i, "ChargeStart")) ? row : null;

    private bool Known(int i, string key) => AnimationClips.Played(Stanced(i, key), key, 1, _monsters[i].Object.Model, 1) is { } t && AnimationClips.ClipOf(t.Ao, t.Clip) is not null;

    // A table_charge (Poe2TableCharge), of any boss: one class in the client, shown with Siro's. The client plays all its parts one after the other, however long the
    // server takes it to be; the boss is busy until its end has played.
    // `runs`: a shield_charge whose record carries no charge stats goes the same way (measured on the client, Agents/docs/poe2-act1-bosses.md, "Live client":
    // the Miller's leave at 0.8 s in ChargeStart, run at his own speed, 16 cells a second, and stop at the player's body).
    private bool StartTableCharge(int i, Poe2Bosses.Skill? skill, bool runs, (int X, int Y) at, (int X, int Y) aim, ushort sequence, double rate, double now)
    {
        var s = _monsterStates[i];
        bool shield = runs && skill is { Active: "shield_charge" };
        if (!shield && skill is not { Active: "table_charge" or DriveByCharge } || !ClipMovesEnabled || !Poe2AnimationClips.Enabled || _monsters[i].Variety is not { } variety) return false;
        // A drive_by_charge (client vtable 0x143888100) has no row. Its start and end play like a table charge's, the run between them goes to the
        // cell of its aim (0x1417b4920) at the actor's own speed with base_movement_velocity_+%. Recorded once (tour-RathbreakerMA, 10.0 s): 12.4
        // cells in 0.17 s for 45 x 1.7 = 76.5 a second, and up to her very cell, so her body does not stop the run.
        bool drives = skill!.Active == DriveByCharge;
        var row = shield ? new Poe2AnimationClips.TableCharge(true, variety.MovementSpeed / MonsterWalk.UnitsToCells, 0, Haste: 0) : drives ? new Poe2AnimationClips.TableCharge(true, variety.MovementSpeed * MonsterSpeedScale * s.SpeedRoll
                * (1 + (skill.Stats?.GetValueOrDefault("base_movement_velocity_+%") ?? 0) / 100.0) / MonsterWalk.UnitsToCells, 0)
            : AnimationClips.TableCharges.GetValueOrDefault(skill.SkillId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (row is null || ClipOf("ChargeEnd") is not { } end) return false;
        var start = row.Start ? ClipOf("ChargeStart") : null;
        if (row.Start && start is null) return false;
        var move = new Poe2TableCharge(start?.Clip, end.Clip, at, aim, BossScale(i), row, through: drives, own: variety.MovementSpeed * MonsterSpeedScale * s.SpeedRoll,
            // (The step's seconds have the action speed in them already.)
            moves: Poe2Bosses.ChargeMoves && !drives && !shield ? () => MonsterMoveSpeed(i, s.ClipMove?.Last ?? now) / MonsterActionSpeed(i, s.ClipMove?.Last ?? now) + Poe2Bosses.ChargeMove(skill) / 10000.0 : null,
            loop: (ClipOf("Charge")?.Clip.Length ?? 0) / 1000.0, paced: variety.MovementSpeed * MonsterSpeedScale / BossScale(i));
        // (An ordinary monster's is over with a push, a stun or its fight, as its other clips' moves are.)
        s.ClipMove = new() { Move = move, Aim = aim, Sequence = sequence, From = at, Started = move.Facing, Follows = false, Rate = rate, Last = now, Settles = _bosses.ContainsKey(i), Reach = row.Reach };
        s.FreeAt = s.NextDecision = now + move.Left / rate;
        return true;

        (string Ao, string Name, Poe2AnimationClips.Clip Clip)? ClipOf(string key) =>
            AnimationClips.Played(Stanced(i, key), key, sequence, _monsters[i].Object.Model, 1) is { } t && AnimationClips.ClipOf(t.Ao, t.Clip) is { } clip
                ? (t.Ao, t.Clip, clip) : null;
    }

    // The charge runs on: busy to its end; its hit lands when it touches the player while it runs.
    private void StepTableCharge(int i, ClipMoveRun run, Poe2TableCharge charge, double now)
    {
        var s = _monsterStates[i];
        // (No glide between the run and its end, however far the two are apart: it turns the client's object, and the end's move back
        // then goes the wrong way. The settle after the last move is the only one.)
        if (run.Rate > 0) s.FreeAt = s.NextDecision = Math.Max(s.FreeAt, now + charge.Left / run.Rate);
        if (run.Meets is { } meets && charge is { Began: true, Ending: false } && Distance(charge.Cell, Walk.Cell(now)) <= Math.Max(run.Reach + AreaToPlayer, MonsterBody(i).Size + Poe2ClientReach.Player.Size + 1))
        {
            run.Meets = null;
            meets(charge.Cell, now);
            // (The hit on the target it names ends the run, 0x141c9fb70.)
            if (!run.NamesNobody) charge.Struck();
        }
        if (run.Hits is not { } cast || !_bosses.TryGetValue(i, out var b)) return;
        if (!charge.Began || Distance(charge.Cell, Walk.Cell(now)) > MonsterBody(i).Size + Poe2ClientReach.Player.Size + 1 + DodgeSlack) return;
        run.Hits = null;
        charge.Struck();
        WithBossHit(cast.Move.HitEffect ?? cast.Move.Effect, () => { ScheduleBossHit(i, b, cast with { At = Walk.Cell(now) }, now); return []; });
    }

    // The glide to the server's cell once the moves are over (not for the Wretch, whose 0x1dd is its own).
    private byte[]? SettleClipMove(int i, ClipMoveRun run, double now)
    {
        var s = _monsterStates[i];
        if (run.SettleAt is not double due || FrameBegins() < due) return null;
        run.SettleAt = null;
        var cell = MonsterCell(i, now);
        if (s.Walk.Walking) return null;
        float seconds = (float)(SettleCells / Math.Max(1, (_monsters[i].Variety?.MovementSpeed ?? 1) * MonsterSpeedScale));
        s.FreeAt = Math.Max(s.FreeAt, now + seconds);
        s.NextDecision = Math.Max(s.NextDecision, now + seconds);
        s.Walk.Synced(now);
        if (_bosses.TryGetValue(i, out var b) && run.Done) (b.MayDiffer, b.SettledAt) = (false, now);
        return InstanceMovementPoe2.MoveTo(MonsterId(i), cell.X, cell.Y, seconds);
    }

    private byte[]? StepClipMove(int i, double now)
    {
        var s = _monsterStates[i];
        if (s.ClipMove is { Done: true } over) return SettleClipMove(i, over, now);
        if (s.ClipMove is not { } run) return null;
        // An ordinary monster's is over with a push, a stun or its fight, as the simple moves of MonsterClipMoves.cs are.
        if (!run.Settles && !run.Stun && !_bosses.ContainsKey(i) && (s.MovesIn != run.Sequence || MonsterStunned(i, now)))
        {
            s.ClipMove = null;
            return null;
        }
        double seconds = Math.Max(0, now - run.Last) * run.Rate;
        run.Last = now;
        if (IsMonsterFrozen(i, now) || IsTimeStopped(i, now)) return null;
        var before = run.Move.Cell;
        var lands = MonsterLands(i);    // the client's walk-map cut (0x142336950): the object's size + 1
        if (run.Rate > 0) run.Move.Pace = run.Rate;
        if (_bosses.ContainsKey(i) && run.Move is not Poe2TableCharge)
        {
            if (_pushedTo.TryGetValue(i, out var push) && now < push.Until)
            {
                run.Pushed = push.End;
                if (run.Move.Wait(seconds, run.Follows ? Walk.Cell(now) : run.Aim)) return null;
                _pushedTo.Remove(i);
            }
            if (run.Pushed is { } put)
            {
                run.Move.PushedTo(put);
                s.Walk.Place(put, now);
                before = put;
            }
            run.Pushed = null;
        }
        run.Move.Step(seconds, run.Follows ? Walk.Cell(now) : run.Aim, (here, there, stops) =>
            !(stops is "Everything" or "Terrain" && lands is not null && !lands(there.X, there.Y))
            && !(stops is "Everything" or "ObjectsOnly" && MonsterBodiesEnabled
                && Poe2Bodies.WalkUntilBlocked([here, there], MonsterBody(i).Size, BodiesRound(i, now))[^1] != there)
            && !(stops is "Everything" or "ObjectsOnly" && MonsterBodiesEnabled && !ShovesPast(i, here, there, now, ChargePush(run.Move))));
        if (run.Move.Cell != before) s.Walk.Place(run.Move.Cell, now);
        if (run.Move is Poe2TableCharge charge) StepTableCharge(i, run, charge, now);
        run.Done = run.Move.Over;
        if (run.Done && run.Settles && ClipSettleEnabled && !BossesKeepFromGliding && s.ClipMovedFrom is null)
        {
            // The glide goes into the client's first frame that begins when its own last move is over, and the next decision waits for it.
            run.SettleAt = s.FrameFrom = now;
            BossBusy(i, now + 1e-6);
        }
        return run.Move.Steered ? TurnClipMove(i, run, now) : SettleClipMove(i, run, now);
    }

    // The re-aim due now: the clip's own turn to the player, sent a little ahead of it.
    private byte[]? TurnClipMove(int i, ClipMoveRun run, double now)
    {
        int window = run.Move.Window;
        if (window != run.Window) (run.Window, run.TurnAt, run.Held) = (window, now, null);
        if (window < 0 || run.Rate <= 0 || run.Done) return null;
        // (The first move goes to where the action aimed: its turn is over before it could be sent.)
        var (moving, next) = run.Move.Ahead(window);
        if (!moving) return null;
        double left = next / run.Rate ?? double.PositiveInfinity;
        if (left > LastTurnSeconds) run.Held = null;
        else if (run.Held is null) (run.Held, run.TurnAt) = (run.Move.Towards(Walk.Cell(now), window, (left - SettleSeconds) * run.Rate, ref run.Side), now);
        if (now < run.TurnAt) return null;
        run.TurnAt = now + TurnEverySeconds;
        double direction = run.Held ?? run.Move.Towards(Walk.Cell(now), window, 2 * TurnEverySeconds * run.Rate, ref run.Side);
        var cell = run.Move.Cell;
        (int X, int Y) to = (cell.X + (int)Math.Round(Math.Cos(direction) * TurnCells), cell.Y + (int)Math.Round(Math.Sin(direction) * TurnCells));
        run.Move.Steer(Math.Atan2(to.Y - cell.Y, to.X - cell.X));
        return InstanceHeldPoe2.ActionTarget(MonsterId(i), to.X, to.Y, run.Sequence);
    }

    internal Poe2AnimationClips.TableCharge? ChargeRowOf(int i, MonsterMove move) => TableChargeOf(i, move);

    internal (bool Began, bool Ending)? ChargeOf(int i) =>
        _monsterStates[i].ClipMove is { Done: false, Move: Poe2TableCharge charge } ? (charge.Began, charge.Ending) : null;

    // The followed clip of the i-th monster's action `sequence`, which its hits come from.
    private ClipMoveRun? ClipMoveOf(int i, ushort sequence) =>
        _monsterStates[i].ClipMove is { } run && run.Sequence == sequence ? run : null;

    // Where a cast's hits come from now and what they face: its start and its aim, unless its clip moves the monster.
    // The aim is the action's target cell, as the client's points 4, 5 and 11 are (FollowAim), and the facing goes apart from it; only the shown
    // clips keep the aim ahead of them that they were tried with.
    internal ((int X, int Y) From, (int X, int Y) At, (double X, double Y)? Facing) HitsFrom(int i, BossMoveCastPoe2 cast)
    {
        if (ClipMoveOf(i, cast.Sequence) is not { } run)
            return (cast.From, cast.AimNow, cast.FacesNow is { } faced && !cast.AimFollows ? Unit(faced.X - cast.From.X, faced.Y - cast.From.Y) : null);
        var cell = run.Move.Cell;
        if (!run.Settles) return (cell, cast.AimNow, (Math.Cos(run.Move.Facing), Math.Sin(run.Move.Facing)));
        double far = Math.Max(1, Distance(cast.From, cast.At));
        return (cell, (cell.X + (int)Math.Round(Math.Cos(run.Move.Facing) * far), cell.Y + (int)Math.Round(Math.Sin(run.Move.Facing) * far)), null);
    }

    // A cell as a sweep that was timed at the action's start sees it: from the monster's cell and facing now.
    private (int X, int Y) InSwing(int i, BossMoveCastPoe2 cast, (int X, int Y) cell)
    {
        if (ClipFaces || ClipMoveOf(i, cast.Sequence) is not { } run) return cell;       // (the sweep itself knows: Renewed)
        double dx = cell.X - run.Move.Cell.X, dy = cell.Y - run.Move.Cell.Y, back = run.Started - run.Move.Facing;
        double cos = Math.Cos(back), sin = Math.Sin(back);
        return (run.From.X + (int)Math.Round(cos * dx - sin * dy), run.From.Y + (int)Math.Round(sin * dx + cos * dy));
    }

    // At the monster's first decision after a clip that moved it; nothing when it stands where the clip began.
    private byte[]? PlaceAfterClipMove(int i, double now)
    {
        var s = _monsterStates[i];
        if (s.ClipMovedFrom is not { } began) return null;
        (s.ClipMovedFrom, s.ClipMove) = (null, null);
        var cell = MonsterCell(i, now);
        if (cell == began) return null;
        s.Walk.Synced(now);
        return InstanceMovementPoe2.Teleport(MonsterId(i), cell.X, cell.Y);
    }
}
