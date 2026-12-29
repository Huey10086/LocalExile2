using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Delwyn in his hunt (InstanceSessionPoe2.TormentedSpirits.cs): recorded once on the official server, 28 Dec, 1.0.1. From 1.08 s after the spirit's first action he
/// runs to a point some 18 cells short of her (14 to 23, told anew each frame), is set beside her when he is far behind, strikes at the monsters on the way (his one
/// skill, MeleeAtAnimationSpeed) and says his lines.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // MonsterVarieties: MovementSpeed 39. (Recorded: 39.7 cells a second.)
    internal const double DelwynSpeed = 39, DelwynShortOfHer = 18, DelwynSetsOff = 1.08;
    // He was set 8 cells from her at some 130 cells, and was not at 112 a while before.
    internal const double DelwynLostBeyond = 120;
    // "Stay on it!" 14.85 s after the start and 19.93 s after that; "It's gettin' away!" once, when it had stood waiting for her for 4.85 s.
    internal const double DelwynUrges = 14.85, DelwynUrgesAgain = 19.93, DelwynWarnsAfter = 4.85;

    /// <summary>Whether he strikes at monsters in the hunt (env <c>Game_POE2_DELWYN_FIGHTS</c>, on unless "0").</summary>
    public static bool DelwynFights { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DELWYN_FIGHTS") != "0";

    // Recorded once (30 blows that struck): he turns to a monster up to 60 cells off, strikes from 19 cells (16 to 20 as he stops), it lands 0.42 s after (0.35 to
    // 0.65), the next blow follows 1.05 s after the last (0.98 to 1.19 while he stands). It strikes his target and at most one more: in 8 of the 12 blows with
    // another monster within 25 cells the nearest one; that it always does here is ours.
    internal const double DelwynSees = 60, DelwynStrikesWithin = 19, DelwynLands = 0.42, DelwynAgain = 1.05, DelwynSweeps = 25;

    private double _delwynStrikes;
    private int _delwynTarget = -1;

    // The monster he fights: the one he had while it lives and is near, else the nearest.
    private int? DelwynFoe((int X, int Y) at, double now)
    {
        if (!DelwynFights) return null;
        bool May(int i) => SpiritMayTake(i) && MonsterTargetable(i, now) && Distance(MonsterCell(i, now), at) <= DelwynSees;
        if (_delwynTarget >= 0 && May(_delwynTarget)) return _delwynTarget;
        _delwynTarget = -1;
        for (int i = 0; i < _monsters.Count; i++)
            if (May(i) && (_delwynTarget < 0 || Distance(MonsterCell(i, now), at) < Distance(MonsterCell(_delwynTarget, now), at))) _delwynTarget = i;
        return _delwynTarget < 0 ? null : _delwynTarget;
    }

    private IEnumerable<byte[]> DelwynStrikes(int him, Poe2Monsters.Attack blow, int foe, (int X, int Y) at, double now)
    {
        uint id = ServerObjectId(him);
        var to = MonsterCell(foe, now);
        ushort sequence = NextActionSequence(id);
        _delwynStrikes = now + DelwynAgain;
        yield return InstanceSkillsPoe2.ActionStarted(id, at.X, at.Y, to.X, to.Y, blow.SkillId, 0, MonsterId(foe), sequence);
        Schedule(now + DelwynLands, t =>
        {
            var sent = new List<byte[]>();
            var struck = new List<int> { foe };
            struck.AddRange(Enumerable.Range(0, _monsters.Count).Where(i => i != foe && SpiritMayTake(i) && MonsterTargetable(i, t) && Distance(MonsterCell(i, t), at) <= DelwynSweeps)
                .OrderBy(i => Distance(MonsterCell(i, t), at)).Take(1));
            foreach (int i in struck)
            {
                if (!MonsterAlive(i) || !MonsterTargetable(i, t)) continue;
                var c = MonsterCell(i, t);
                byte angle = (byte)((int)Math.Round(Math.Atan2(c.Y - at.Y, c.X - at.X) * 128 / Math.PI) & 0xff);
                sent.Add(InstanceSkillsPoe2.ActionHit(id, MonsterId(i), 0x4201, angle, sequence, applyNow: false));
                sent.AddRange(DamageMonster(i, _random.Next(blow.MinimumDamage, blow.MaximumDamage + 1), t));
            }
            return sent;
        });
    }

    // NPCTextAudio, by their Ids: Delwyn_Wild_StartHuntFirstTime, _DuringHunt_Random, _SacredWispTurnsRed_Random, _SacredWispImbue_Random; NPCs 724.
    private const ushort DelwynNpc = 724;
    internal const ushort LineStart = 16498, LineStayOnIt = 16269, LineGettingAway = 16428, LinePrey = 16362;

    private MonsterWalk? _delwynWalk;
    private double _delwynDecides, _delwynUrges, _spiritStoodSince = double.NaN;
    private bool _delwynWarned;

    /// <summary>Where he is in the hunt; null before it.</summary>
    public (int X, int Y)? DelwynAt(double now) => _delwynWalk?.Cell(now);

    private byte[] DelwynSays(int him, ushort line) => InstanceNpcsPoe2.TextAudio(ServerObjectId(him), DelwynNpc, line);

    // With the spirit's first action.
    private IEnumerable<byte[]> DelwynSetsOut(double now)
    {
        if (ObjectOf(Poe2ClientFunctions.Delwyn) is not (>= 0 and var him)) return [];
        _delwynWalk = new MonsterWalk(_objects[him].GridX, _objects[him].GridY, DelwynSpeed);
        (_delwynDecides, _delwynUrges) = (now + DelwynSetsOff, now + DelwynUrges);
        return [DelwynSays(him, LineStart)];
    }

    private IEnumerable<byte[]> DelwynTick(double now)
    {
        if (_delwynWalk is not { } walk || ObjectOf(Poe2ClientFunctions.Delwyn) is not (>= 0 and var him)) return [];
        uint id = ServerObjectId(him);
        var sent = new List<byte[]>();
        if (_spiritStage is SpiritStage.Over)
        {
            if (walk.Stop(now) is { } halt) sent.Add(SendWalk(id, walk, halt, now));
            StandsNow();
            _delwynWalk = null;
            return sent;
        }
        if (now < _delwynDecides) return sent;
        _delwynDecides = now + 0.1;
        if (_spiritStage is SpiritStage.Fleeing)
        {
            if (!_spiritStands) _spiritStoodSince = double.NaN;
            else if (double.IsNaN(_spiritStoodSince)) _spiritStoodSince = now;
            else if (!_delwynWarned && now - _spiritStoodSince >= DelwynWarnsAfter) { _delwynWarned = true; sent.Add(DelwynSays(him, LineGettingAway)); }
            if (now >= _delwynUrges) { _delwynUrges = now + DelwynUrgesAgain; sent.Add(DelwynSays(him, LineStayOnIt)); }
        }
        var (at, her) = (walk.Cell(now), Walk.Cell(now));
        double apart = Distance(at, her);
        if (apart > DelwynLostBeyond && _spiritStage is SpiritStage.Fleeing)
        {
            var beside = KiteCellAt(her, at, 8) ?? her;
            walk.Place(beside, now);
            StandsNow();
            sent.Add(InstanceMovementPoe2.Teleport(id, beside.X, beside.Y));
            return sent;
        }
        if (_objects[him].Monster?.Attack is { } blow && DelwynFoe(at, now) is { } foe)
        {
            if (now < _delwynStrikes) { StandsNow(); return sent; }
            var foeAt = MonsterCell(foe, now);
            double off = Distance(at, foeAt);
            if (off <= DelwynStrikesWithin)
            {
                if (walk.Stop(now) is { } stands) sent.Add(SendWalk(id, walk, stands, now));
                sent.AddRange(DelwynStrikes(him, blow, foe, at, now));
                StandsNow();
                return sent;
            }
            (her, apart) = (foeAt, off);     // up to it as he goes up to her
        }
        if (apart <= DelwynShortOfHer + (walk.Walking ? 0 : 5))
        {
            if (walk.Stop(now) is { } stop) sent.Add(SendWalk(id, walk, stop, now));
            StandsNow();
            return sent;
        }
        var to = her;
        if (_walkable is { } open && !GridPath.Clear(open, at, her))
        {
            // His straight steps cut corners: from a cell with no open neighbour the search finds nothing, so it starts on the nearest open one.
            var way = GridPath.Route(open, open(at.X, at.Y) ? at : OpenNear(open, at), her, 6, 60_000);
            if (way.Count == 0) return sent;
            int n = way.FindIndex(c => Distance(c, at) >= 12);
            to = way[n < 0 ? way.Count - 1 : n];
        }
        else to = ((int)Math.Round(her.X + (at.X - her.X) * DelwynShortOfHer / apart), (int)Math.Round(her.Y + (at.Y - her.Y) * DelwynShortOfHer / apart));
        if (walk.Go(to, now) is { } order) sent.Add(SendWalk(id, walk, order, now));
        StandsNow();
        return sent;

        static (int X, int Y) OpenNear(Func<int, int, bool> open, (int X, int Y) c)
        {
            for (int r = 1; r <= 12; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx += Math.Abs(dy) == r ? 1 : 2 * r)
                        if (open(c.X + dx, c.Y + dy)) return (c.X + dx, c.Y + dy);
            return c;
        }

        void StandsNow() => _objects[him] = _objects[him] with { GridX = walk.Cell(now).X, GridY = walk.Cell(now).Y };
    }
}
