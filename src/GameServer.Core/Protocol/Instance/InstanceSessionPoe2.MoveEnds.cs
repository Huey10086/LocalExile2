using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Where the movements of a body that is not walking end: leaps, charges and jumps back of the player, the monsters' leaps and
// charges. All by the client's one rule (Poe2MoveEnd; PORTING-POE2.md, "Where a leap or a charge ends").
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The area's projectile layer (the client's terrain layer 1): what a leap or a charge may cross. Null (an area the
    /// server knows from a capture alone): the walk layer stands in, so the movement stops at the first closed cell.</summary>
    public Poe2Pathfinder.Area? ProjectileLayer { get; init; }

    // The end of a player's movement from `from` along `direction` (relative, its length the wanted distance), at most `cells`
    // far: the last cell it can stand on before the first the movement cannot cross. A closed quest gate stops it too.
    private (int X, int Y) PlayerMoveEnd((int X, int Y) from, (int X, int Y) direction, double cells)
    {
        var to = MoveAim(from, direction, cells);
        if (_playerWalkable is not { } lands) return to;
        return Poe2MoveEnd.Of(from, to, lands, ProjectileLayer is { } layer ? (x, y) => layer.Walk(x, y) >= 1 && !QuestBlocked(x, y) : lands);
    }

    // The end of a jump back. Disengage's line (0x141e93a90 -> 0x142193d70) stops at the first cell whose walk value is below 2,
    // so it crosses no gap. Escape Shot's own code is not read: it stops at the first closed cell.
    private (int X, int Y) PlayerJumpBackEnd((int X, int Y) from, (int X, int Y) direction, double cells, bool disengage)
    {
        var to = MoveAim(from, direction, cells);
        if (_playerWalkable is not { } open) return to;
        Func<int, int, bool> clear = disengage && WalkArea is { } area ? (x, y) => area.Walk(x, y) >= 2 && open(x, y) : open;
        return Poe2MoveEnd.Of(from, to, clear, clear);
    }

    // A clip's movement of the mode Everything does not start when bodies close both of the first two cells of its line (0x142336a30 with
    // 0x142336c70, by both sizes), also one away from the body. The real client's Comet and the first stretch of Disengage stayed so beside a
    // Viper Legionnaire (size 5, 4.2 cells away) and went from one 30 cells away; Escape Shot, which leaps, went from both (2026-12-27).
    private bool HeldByBodies((int X, int Y) from, (int X, int Y) to, double now)
    {
        (int X, int Y)[] first = [.. LineCells(from, to).Take(2)];
        if (first.Length < 2) return false;
        var bodies = BodiesNear(from, now, pushed: true);
        return first.All(cell => Poe2Bodies.Blocked(cell, Poe2ClientReach.Player.Size, bodies));
    }

    // Moves the player as the clip of his jump back does (its move events; aim: what he faces), each stretch from where the last
    // one ended; the client moves itself. Until when he dodges, null when the clip does not say. False without the clip's data.
    private bool JumpByClip(string effectId, double start, double seconds, (int X, int Y) aim, out double? dodgesUntil, out double landsAt)
    {
        (dodgesUntil, landsAt) = (null, start);
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        if (length == 0 || PlayerClips.Movement(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, seconds) is not var (moves, until)) return false;
        dodgesUntil = start + until;
        landsAt = start + moves.Max(m => m.To);   // inferred: he lands where the clip moves him no further
        double x = aim.X / length, y = aim.Y / length;
        foreach (var move in moves)
        {
            double cells = -move.Y / UnitsPerCell;
            ScheduleAction(start + move.From, t =>
            {
                var from = Walk.Cell(t);
                var way = ((int)Math.Round(x * cells), (int)Math.Round(y * cells));
                var to = move.Leaps ? PlayerMoveEnd(from, way, double.PositiveInfinity) : BackflipReach(from, (x, y), cells);
                if (move.Bodies && !move.Leaps && HeldByBodies(from, to, t)) return;
                _backflip = new(from, to, t, t + move.To - move.From, Pace: PaceOf(move, Math.Abs(cells), Distance(from, to)));
            }, cancellable: true);
        }
        return true;
    }

    /// <summary>Whether the clips of the player's attacks move him on the server as they do in the client. On by default; env
    /// <c>Game_POE2_CLIP_MOVES=0</c> turns it off.</summary>
    public bool ClipMoves { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CLIP_MOVES") != "0";

    // The skill whose clip has a movement that is not made here. Starborn Onslaught's clip goes 36.8 cells back while its action leaps
    // to the target: its class's own code is not read.
    private static bool MovesItself(Poe2Gems.Effect effect) => effect.Id is "StarbornOnslaughtPlayer";

    // Moves the player as the clip of an attack does. The client runs the clip's move events itself (0x1423323e0), so nothing is
    // sent. from: where he starts it; aim: what he faces; reach: the attack's own maximum distance (vtable +0x278); step: its step distance
    // (+0x2b0); steps: how near to the target no step is made (+0x288 less the step).
    private void MoveByClip(string effectId, double start, double seconds, (int X, int Y) from, (int X, int Y) aim, int? monster = null, int reach = 0, int step = 0, int? part = null, int steps = 0, bool walked = false)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        if (ClipMoves && length > 0) GlideByClip(effectId, start, seconds, (from.X + aim.X, from.Y + aim.Y), monster, reach, part, walked, steps);
        if (!ClipMoves || length == 0 || PlayerClips.Movement(ClassRow.ObjectType, ReadiedClip(effectId)!, MainHand?.Stance, OffHand?.Stance, seconds, part) is not var (moves, _)) return;
        (int X, int Y) goal = (from.X + aim.X, from.Y + aim.Y);
        foreach (var move in moves)
        {
            if (move.End == Poe2PlayerClips.MoveEnd.Unknown) continue;
            ScheduleAction(start + move.From, t =>
            {
                if (_playerLife <= 0) return;
                var at = Walk.Cell(t);
                if (move.End == Poe2PlayerClips.MoveEnd.Way)
                {
                    // A walk goes on through an attack used while moving (inferred: the clip is then an upper body's).
                    if (reach > 0 || !Walk.Walking) BeginClipMove(at, (aim.X / length, aim.Y / length), -move.Y / UnitsPerCell, t, move);
                    return;
                }
                bool living = monster is int i && _monsterLife[i] > 0;
                // The client reads the action's cell (+0x178) when the step begins (0x14234ce55 on build 27643583), so a turn before that moves its end;
                // the way is laid out once then (0x14234ae00, called by the event's two constructors only), so a later one does not.
                var target = living ? MonsterCell(monster!.Value, t) : TurnedAim(goal, t) ?? goal;
                // At the ground the same range test as at a monster (0x1423344fe), without a size. The byte +0x188 (0x14233445f) would ask for the whole
                // step there; that it is clear is inferred from the real client (2026-12-27): Earthshatter and Volcanic Fissure stood still at a place
                // 61 cells away once their record had the gem's 50 cells of distance, and stepped before; Rapid Assault made no second step.
                double far = Distance(at, target), way = Poe2MoveEnd.Step(far, steps, step, living ? MonsterBody(monster!.Value).TargetingSize : 0);
                if (move.End == Poe2PlayerClips.MoveEnd.Target || way <= 0 || far == 0) return;   // no clip of the player's stops at the target
                (double X, double Y) unit = ((target.X - at.X) / far, (target.Y - at.Y) / far);
                if (!HeldAwayFrom(target, at))      // no step then (0x14233435e); near a right angle the client has it either way
                    BeginClipMove(at, unit, way, t, move, living ? cell => Distance(cell, target) < reach : null);
                _ownWay = (at, BackflipReach(at, unit, way), start + seconds, OwnWaySlack);
            }, cancellable: true);
        }
    }

    // Rake's dash where it has no enemy is cut to 20 cells (0x14201e0e0) and the gem's own distance (0x141f20ae0): with its -3 the 17 cells the real client
    // went at a place 45 cells away, step and dash together, and was there at the contact (2026-12-27, two uses). That the 17 count the step is taken
    // from that film; that a nearer place ends it is inferred.
    private const int RakeGroundCells = 20;

    private void RakeTheGround(string effectId, double start, double seconds, (int X, int Y) from, (int X, int Y) aim, double contact, int cells)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        if (!ClipMoves || !AllGlides || length == 0 || PlayerClips.Movement(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, seconds) is not ([var step, ..], _)
            || start + step.To >= contact) return;
        ScheduleAction(start + step.To + 0.001, t =>
        {
            var at = Walk.Cell(t);
            double left = Math.Min(cells, length) - Distance(from, at);
            if (_playerLife <= 0 || left < 1) return;
            // Bodies stop it as they stop the step (inferred).
            BeginClipMove(at, (aim.X / length, aim.Y / length), left, t, step with { From = t, To = contact });
            _ownWay = (at, BackflipReach(at, (aim.X / length, aim.Y / length), left), start + seconds, OwnWaySlack);
        }, cancellable: true);
    }

    private bool HeldAwayFrom((int X, int Y) target, (int X, int Y) from) =>
        Walk.Walking && Walk.Direction is var (dx, dy) && dx * (target.X - from.X) + dy * (target.Y - from.Y) < 0;

    // Skills whose way is made elsewhere: Whirling Assault's when its clip does not make it.
    private bool HasItsOwnWay(string effectId, double seconds) => effectId is WhirlingAssault && !WhirlsByClip(seconds);

    // Whether Rolling Slam rolls as far as its clip says. Two uses of the real client (recorded 2026-12-26, 0.7 s each) went 12.7 cells, at
    // places 14 and 1.4 cells away alike: the clip's 24 cells by its rate, 13. Without the clip's data _slamTravel takes him 5 cells.
    private bool RollsByClip(string effectId, double seconds) => effectId == "RollingSlamPlayer" && ClipMoves
        && PlayerClips.Glides(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, seconds).Length > 0;

    /// <summary>The skills whose clip carries the player along on the server also without the others: those the real client has been recorded with.</summary>
    public static readonly IReadOnlySet<string> ShownGlides = new HashSet<string> { "SunderPlayer", "RollingSlamPlayer" };

    /// <summary>Whether every attack's clip does, as the client's code says of all of them and as it showed for 51 skills on open ground on
    /// 2026-12-27. On by default; env <c>Game_POE2_PLAYER_GLIDES=0</c> leaves only the shown ones.</summary>
    public bool AllGlides { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PLAYER_GLIDES") != "0";

    // Out of a walk these two went as much further as a glide that begins at the walk's speed does (the real client, 2026-12-27). Sunder, Boneshatter and
    // Tempest Flurry did not, though their clips say the same: the two have a moving clip that their action takes
    // by itself (SlamMovingClip); this reckoning stands in for it where the data has none.
    private static readonly HashSet<string> FasterOutOfAWalk = ["RollingSlamPlayer", "FallingThunderPlayer"];

    /// <summary>Whether Rolling Slam and Falling Thunder play their own moving clip (Animation.dat's list _10 of the two: DoubleSlamMoving,
    /// LightningStrikeMoving), which carries him farther and sooner. On by default; env <c>Game_POE2_SLAM_MOVING_CLIP=0</c> turns it off.</summary>
    public bool SlamMovingClip { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SLAM_MOVING_CLIP") != "0";

    // From a stand, too, where the target is farther than the action's own distance (0x141c20aa0: the way less the target's size above +0x280). Of the 17
    // Rolling Slams recorded from a stand (our own lab, 29 Dec, 1.0.1) the five up to 17.7 cells away played the plain clip, the twelve from 20.4 on the
    // moving one; its distance is the gem's 20. Falling Thunder's same rule is inferred. When Rolling Slam takes its third clip, DoubleSlamMovingNear,
    // is not known: it was in none of them.
    private bool SlamPlaysItsMovingClip(string effectId, uint skillId, AttackPoe2 weapon, Poe2Gems.Combat? combat, (int X, int Y) from, (int X, int Y) aim, int? monster) =>
        SlamMovingClip && FasterOutOfAWalk.Contains(effectId)
        && Distance(from, (from.X + aim.X, from.Y + aim.Y)) - (monster is int i ? MonsterBody(i).TargetingSize : 0) > ActionMaximum(skillId, weapon, combat);

    // Carries the player along as the clip's PathfindActionComponentType events do (0x141d7cba4 -> 0x141ed5850): from where he then stands
    // towards the monster struck, or the place aimed at, by the way a roll takes (CarriedTrack). The client does so by itself.
    // walked: he came out of a walk into reach. Only then the curve changes how far he goes (0x141ed5d44: he must be moving): a glide that is not
    // FromWalk goes further by his movement speed (0x141ed7728, movement_velocity_+permyriad; the real client's Bloodied Blade, 2026-12-27), one
    // that is begins at his walk's speed. That second was seen of Falling Thunder and Rolling Slam alone.
    // Beside a living monster, from where no step is made to it (Poe2MoveEnd.Step), Whirling Slash carries him nowhere: the real client then plays
    // WhirlwindSpear, elsewhere WhirlwindSpearMoving (2026-12-27, 11 and 45 cells away). That the step decides is inferred.
    private void GlideByClip(string effectId, double start, double seconds, (int X, int Y) goal, int? monster, int reach, int? part, bool walked, int steps)
    {
        if (HasItsOwnWay(effectId, seconds) || !AllGlides && !ShownGlides.Contains(effectId)) return;
        foreach (var glide in PlayerClips.Glides(ClassRow.ObjectType, ReadiedClip(effectId)!, MainHand?.Stance, OffHand?.Stance, seconds, part))
            ScheduleAction(start + glide.From, t =>
            {
                if (_playerLife <= 0 || reach <= 0 && Walk.Walking) return;
                var at = Walk.Cell(t);
                if (effectId == WhirlingSlash && monster is int beside && _monsterLife[beside] > 0 && Distance(at, MonsterCell(beside, t)) <= steps + MonsterBody(beside).TargetingSize) return;
                var target = monster is int i && _monsterLife[i] > 0 ? MonsterCell(i, t) : ((int X, int Y)?)null;
                var to = target ?? goal;
                double far = Distance(at, to);
                if (far == 0) return;
                int cells = Poe2MoveEnd.Glide(glide, target is null ? null : far, reach);
                if (cells <= 0) return;
                double end = t + glide.To - glide.From, side = glide.Way.Back ? -1 : 1, faster = Math.Max(0, _walkSpeed * (end - t) - cells);
                bool fromWalk = walked && FasterOutOfAWalk.Contains(effectId) && ReadiedClip(effectId) == effectId && glide.Way.FromWalk && glide.Way.Curve.Length > 1;
                double further = walked && !glide.Way.FromWalk ? cells * Math.Max(-1, MovementPermyriad / 10000.0) * Poe2MoveEnd.Weight(glide.Way.Curve, 1) : 0;
                // His pace is the clip's root's own (the films of 2026-12-27, 0.4 to 1 cell off on average for 13 skills; where the client takes it
                // from is not read). Without the course in the data, what comes nearest: as the curve says where it falls straight to the end (Sunder,
                // Boneshatter), else evenly. Rolling Slam and Falling Thunder out of a walk went evenly.
                double Pace(double time) => glide.Way.Course.Length > 1 ? Poe2MoveEnd.Course(glide.Way.Course, time)
                    : glide.Way.Curve is [_, _] ? Poe2MoveEnd.Share(glide.Way.Curve, time) : time;
                double Gone(double time) => fromWalk ? cells * time + faster * Poe2MoveEnd.Weight(glide.Way.Curve, time) : (cells + further) * Pace(time);
                (double X, double Y) way = (side * (to.X - at.X) / far, side * (to.Y - at.Y) / far);
                var spin = effectId == SpiralVolley ? PlayerClips.VolleyWindow(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, seconds) : null;
                double GoneAt(double time) => Gone((time - t) / (end - t));
                var bodies = BodiesNear(at, t, pushed: true);
                var track = spin is var (first, last) && last > first ? SpiralTrack(Centre(at), way, GoneAt, t, end, (start + first, start + last), bodies)
                    : CarriedTrack(Centre(at), way, GoneAt, t, end, moving: false, bodies);
                _backflip = new(at, CellOf(track[^1]), t, end, OfClip: true, Track: track);
                _ownWay = (at, _backflip.To, start + seconds, OwnWaySlack);
            }, cancellable: true);
    }

    private const string Pounce = "WolfPouncePlayer", VaultingImpact = "VaultingImpactPlayer", WhirlingSlash = "WhirlingSlashPlayer";

    // Of all leaps Pounce's alone gives its flight a test of its own for where to stop (0x141ebb6e0 sets 0x141ec8e90): a cell that a body is on. The
    // others fly over them. The player is a wolf by then, whose body is of size 5 (seen in the real client).
    private const int WolfBody = 5;
    private bool _leapStopped;

    // As far as Pounce leaps (0x141ebba30: 60 and the step, which it has not).
    private const int PounceCells = 60;

    // The run-up of a leap's clip and what it moves after the landing; between the two he is in the air. The clip's own landing is its event
    // hit_ground, which player-clips.json does not have: it stands 20 ms or less from the start of the second (read in the clips).
    private (Poe2PlayerClips.Stretch RunUp, double Lands)? LeapClip(string effectId, double seconds) =>
        PlayerClips.Movement(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, seconds) is ([{ From: 0, End: Poe2PlayerClips.MoveEnd.Way, Leaps: false } up, .., { Leaps: false } last], _)
            && last.From > up.To ? (up, last.From) : null;

    // When a leap whose clip has no contact lands, and strikes.
    private double? LandsByClip(string effectId, double seconds) => LeapClip(effectId, seconds)?.Lands;

    // Vaulting Impact strikes ahead of where it lands: as far as its clip's contact is. Inferred from the real client on 2026-12-27: aimed 61 cells
    // away, its reach being 56, he lands after 37, and the contact is 19 ahead.
    private (int X, int Y) BeforeTheBlow(string effectId, double seconds, (int X, int Y) from, (int X, int Y) blow)
    {
        double ahead = PlayerContactAt(effectId, seconds) is { } at ? -at.Y / UnitsPerCell : 0, way = Distance(from, blow);
        return ahead <= 0 || way == 0 ? blow : PlayerMoveEnd(from, (blow.X - from.X, blow.Y - from.Y), Math.Max(0, way - ahead));
    }

    // The way of a leap: the clip's run-up, then evenly through the air until the landing, as the real client goes (2026-12-27: Leap Slam, Thunderous
    // Leap, Pounce, Molten Crash, Vaulting Impact), where he stood here until the landing.
    // stops: the first living body on his way ends the flight (BackflipTick). False without the clip's data: he then stands until the landing.
    private bool LeapByClip(string effectId, double start, double seconds, (int X, int Y) from, (int X, int Y) aim, (int X, int Y) land, double lands, bool stops = false)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        if (!ClipMoves || length == 0 || LeapClip(effectId, seconds) is not var (up, _) || start + up.To >= lands) return false;
        _leapStopped = false;
        double cells = Math.Min(-up.Y / UnitsPerCell, Distance(from, land));
        ScheduleAction(start, t => BeginClipMove(Walk.Cell(t), (aim.X / length, aim.Y / length), cells, t, up, size: stops ? WolfBody : Poe2ClientReach.Player.Size), cancellable: true);
        ScheduleAction(start + up.To + 0.001, t =>
        {
            if (_playerLife > 0) _backflip = new(Walk.Cell(t), land, t, lands, OfClip: true, Stops: stops);
        }, cancellable: true);
        return true;
    }

    // The last cell of a flight before a living body, from where he is to where he would be; null when none stops him. As in ClipReach, out of
    // one he stands in he may go.
    private (int X, int Y)? StopsBefore((int X, int Y) from, (int X, int Y) to, double now)
    {
        var bodies = BodiesNear(from, now, pushed: true);
        var at = from;
        foreach (var cell in LineCells(from, to))
        {
            if (IntoABody(at, cell, bodies, WolfBody) && _playerWalkable?.Invoke(at.X, at.Y) != false) return at;   // over a gap he flies on, as its test asks for open ground
            at = cell;
        }
        return null;
    }

    // What a leap's clip still moves after its landing, and Gathering Storm's end clip after its dash (its events dash_start and dash_end,
    // 0x141f1f840, are the action's, the movement follows them): from `land`, or where he is, the action's own way being the one to it.
    private void RunOut(string effectId, double start, double seconds, (int X, int Y) aim, double lands, (int X, int Y)? land = null)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        if (!ClipMoves || length == 0 || PlayerClips.Movement(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, seconds) is not var (moves, _)
            || moves is not [.., { End: Poe2PlayerClips.MoveEnd.Way, Leaps: false } last] || start + last.To <= lands + 0.01) return;
        ScheduleAction(Math.Max(lands, start + last.From) + 0.001, t =>
        {
            if (_playerLife > 0 && !(land is null && _leapStopped)) BeginClipMove(land ?? Walk.Cell(t), (aim.X / length, aim.Y / length), -last.Y / UnitsPerCell, t, last);
        }, cancellable: true);
    }

    // A clip's movement along `unit`, `cells` far (negative: back), up to the first wall, the first body when bodies stop it, or the
    // first cell that is `near` enough. It keeps its speed, so a shorter one ends sooner.
    private void BeginClipMove((int X, int Y) from, (double X, double Y) unit, double cells, double now, Poe2PlayerClips.Stretch move, Func<(int X, int Y), bool>? near = null, int? size = null)
    {
        if (cells < 0) (unit, cells) = ((-unit.X, -unit.Y), -cells);
        var at = ClipReach(from, unit, cells, move.Bodies ? BodiesNear(from, now, pushed: true) : [], near, size);
        if (at == from) return;
        double far = Distance(from, at);
        _backflip = PaceOf(move, cells, far, move.Course is { } course && course.Min() < 0 ? Distance(from, ClipReach(from, (-unit.X, -unit.Y), -course.Min() * cells, [])) : 0) is { } pace ? new(from, at, now, now + move.To - move.From, OfClip: true, Pace: pace)
            : new(from, at, now, now + (move.To - move.From) * Math.Min(1, far / cells), OfClip: true);
    }

    // A movement without a way of its own goes as the clip's root does (0x142333a70; the real client's Worldcutter, 2026-12-27: 1, 2 and 3 cells back
    // per axis after 0.23, 0.37 and 0.53 s of a channel of 2.67 s). far: how much of its `cells` it has; there it stands for the rest of the time.
    // back: how far it may go behind where it began, up to a wall. An attack's clip turns round as its root does: the real client's Furious Slam went
    // 5 cells back and then 9 on from where it began. Without it the way only goes on.
    private static Func<double, double>? PaceOf(Poe2PlayerClips.Stretch move, double cells, double far, double? back = null) =>
        move.Course is not { } course || far <= 0 ? null
            : back is { } most ? time => Math.Clamp(Poe2MoveEnd.Root(course, time) * cells / far, -most / far, 1)
            : time => Math.Min(1, Poe2MoveEnd.Course(course, time) * cells / far);

    private (int X, int Y) ClipReach((int X, int Y) from, (double X, double Y) unit, double cells, List<Poe2Pathfinder.Body> bodies, Func<(int X, int Y), bool>? near = null, int? size = null)
    {
        var (end, at) = (BackflipReach(from, unit, cells), from);
        // Well inside a living one, where a leap has landed him on it, he stays: the real client's Leap Slam and Molten Crash ran on from no living
        // target, only over open ground (2026-12-27). Near its edge he may be free in the client (IntoABody); how near is ours.
        if (bodies.Any(b => Distance(from, (b.X, b.Y)) < b.Size + (size ?? Poe2ClientReach.Player.Size) - BodyLeeway)) return from;
        foreach (var cell in LineCells(from, end))
        {
            if (IntoABody(at, cell, bodies, size ?? Poe2ClientReach.Player.Size)) break;
            at = cell;
            if (near?.Invoke(at) == true) break;
        }
        return at;
    }

    private const int BodyLeeway = 3;

    // Out of a body he stands in he may go, not further into it (inferred: the server's monster is a cell or more off the client's).
    private static bool IntoABody((int X, int Y) at, (int X, int Y) cell, List<Poe2Pathfinder.Body> bodies, int size) =>
        bodies.Any(b => Poe2Bodies.Blocks(cell, size, b) && Distance(cell, (b.X, b.Y)) < Distance(at, (b.X, b.Y)));

    // The attack ends or is dropped: its clip moves the player no further.
    private void EndClipMove(double now)
    {
        if (_backflip is not { OfClip: true }) return;
        BackflipTick(now);
        _backflip = null;
    }

    // The cell `direction` (relative) leads to, at most `cells` far.
    private static (int X, int Y) MoveAim((int X, int Y) from, (int X, int Y) direction, double cells)
    {
        double length = Math.Sqrt((double)direction.X * direction.X + (double)direction.Y * direction.Y);
        if (length > cells) direction = GeometryTriggerRun.ScaleTo(direction, (float)cells);
        return (from.X + direction.X, from.Y + direction.Y);
    }

    // The cells the i-th monster can end a leap or a charge on (null without a walk map): it needs its object size + 1.
    private Func<int, int, bool>? MonsterLands(int i)
    {
        if (WalkArea is not { } area) return _walkable;
        int need = MonsterBody(i).ObjectSize + 1;
        return (x, y) => area.Walk(x, y) >= need;
    }

    // The cells the i-th monster's movement crosses: a leap (0x141d2bd70) needs its object size + 1 in the projectile layer, a
    // charge (0x141c11ff0's third argument) any open cell.
    private Func<int, int, bool>? MonsterCrosses(int i, bool leap)
    {
        if (ProjectileLayer is not { } layer) return _walkable;
        int need = leap ? MonsterBody(i).ObjectSize + 1 : 1;
        return (x, y) => layer.Walk(x, y) >= need;
    }
}
