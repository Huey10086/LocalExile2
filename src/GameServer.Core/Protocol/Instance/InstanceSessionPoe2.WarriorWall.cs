using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Shield Wall (1.0, build 27491293; the client's action ShieldBarricade, vtable 0x1438465a0): "Ram your Shield into the ground, throwing up
/// an Earthen wall. Enemies can attack your wall segments, and your Slams, Warcries, and Shield Charge will instantly shatter them all. The
/// segments explode when shattered, damaging enemies in front of and around them."
/// <list type="bullet">
/// <item>The use itself strikes nobody: its one hit is the explosion's. The segments' life, their time, how many walls may stand and the
/// explosion's two radii are the gem's own; the segment's type is ShieldBarricade.ot.</item>
/// <item>The explosion covers 160 degrees of the main radius ahead of the segment and the secondary radius all round it (0x142043910).</item>
/// <item>A slam, a warcry or Shield Charge shatters the segments that it reaches (0x141e77091, 0x141d9aba5, 0x14200df32), and the client
/// keeps on which side of the wall's line the striker stands (0x14203de00). Its reader is not found: that the explosion goes away from the
/// striker is inferred.</item>
/// <item>Its middle is where the clip's contact event is, 49 units ahead (0x14203dc10 asks 0x1420fe960 for it), whatever the weapon.</item>
/// <item>The action lays out no segments, so their places are inferred as Frost Wall's (one step of wall_expand_delay_ms per 14 of the
/// length, a segment more on each side, 7 apart); the model's own line is 100 units at a scale of 80 %, 7.4 cells.</item>
/// <item>Inferred: several explosions hit an enemy once each; a wall past the limit and one whose time is up go without exploding.</item>
/// <item>"Enemies can attack your wall segments": a monster's swing takes life from those in its reach on the side it strikes to, and one
/// whose way a segment bars strikes at that (whom monsters choose is not in the client: inferred). ShieldBarricade.ot is Frost Wall's base:
/// blocking, pushiness_size 4, actor_dies_on_push, so a large monster walks through and breaks it (<see cref="Poe2Bodies.PushesIceCrystals"/>).
/// One that an enemy breaks explodes away from the player too (inferred), without the 100 % more of the player's own skills, and in its first
/// half second with shield_wall_damage_+%_final_for_first_500_ms_when_not_killed_by_self.</item>
/// <item>The client is sent each segment's object, Frost Wall's (which the real client has shown) with the shared state "triggered" at the type's
/// default. A segment stands in the monsters' way only while the client has it. Whether it bars the player is open.</item>
/// <item>Fortress lays the wall in a circle of its length round its middle, as the client's Flame Wall does; the action itself reads neither
/// stat, so that is inferred, as is that each segment then faces outwards. Ahn's Citadel: from the middle on along the aim, inferred too.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ShieldWallEffect = "ShieldWallPlayer";

    /// <summary>The segment's type, its object_size, and how long its Death clip barricadeWall_Explode_01 plays.</summary>
    public const string ShieldWallObject = "Metadata/MiscellaneousObjects/FrostWall/ShieldBarricade";
    public const double ShieldWallSize = 2, ShieldWallShatterSeconds = 1;

    /// <summary>The length of wall per step of its growth, and the angle its explosion covers (degrees).</summary>
    public const int ShieldWallStep = 14, ShieldWallAngle = 160;

    private sealed class WallSegment(AttackUse use, int wall, (int X, int Y) cell, (double X, double Y) ahead, double from, double until, double life)
    {
        public AttackUse Use => use;
        public int Wall => wall;
        public (int X, int Y) Cell => cell;
        public (double X, double Y) Ahead => ahead;
        public double From => from;
        public double Until => until;
        public double Left { get; set; } = life;
        public uint Id { get; set; }
    }

    private readonly List<WallSegment> _shieldWall = [];
    private int _shieldWalls;

    /// <summary>The segments of the player's Shield Walls: which wall, where, and from when until when.</summary>
    public IReadOnlyList<(int Wall, (int X, int Y) Cell, double From, double Until)> ShieldWallSegments
    {
        get { lock (_lock) return [.. _shieldWall.Select(o => (o.Wall, o.Cell, o.From, o.Until))]; }
    }

    /// <summary>The life each segment has left, in the order of <see cref="ShieldWallSegments"/>.</summary>
    public IReadOnlyList<double> ShieldWallLife
    {
        get { lock (_lock) return [.. _shieldWall.Select(o => o.Left)]; }
    }

    private bool AddShieldWall(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact, double seconds)
    {
        if (!HitDebuffs || use.Gem.Effect.Id != ShieldWallEffect) return false;
        double far = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        (double X, double Y) ahead = far > 0 ? (aim.X / far, aim.Y / far) : (1, 0);
        var centre = Ahead(from, aim, SlamReach(use, ShieldWallEffect, seconds));
        Schedule(contact, t =>
        {
            int allowed = Math.Max(1, use.Value(0, "base_number_of_shield_walls_allowed") + use.Modifiers.Stat("base_number_of_shield_walls_allowed"));
            var standing = _shieldWall.Select(o => o.Wall).Distinct().Order().ToList();
            foreach (int old in standing.Take(standing.Count - allowed + 1)) DropWall(o => o.Wall == old);
            int wall = ++_shieldWalls, life = Math.Max(1, use.Value(0, "shield_wall_maximum_life"));
            int length = (int)(use.Value(0, "wall_maximum_length") * Math.Max(0, 100 + use.Modifiers.Stat("wall_maximum_length_+%")) / 100.0), steps = length / ShieldWallStep;
            double apart = steps == 0 ? 0 : length / 2.0 / steps, delay = use.Value(0, "wall_expand_delay_ms") / 1000.0;
            double until = t + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
            double circle = use.Modifiers.Stat("wall_is_created_in_a_circle_instead") != 0 ? length / (2 * Math.PI) : 0;
            // Ahn's Citadel: from the middle on along the aim, as the client's Flame Wall (inferred as Fortress'), faced to one side.
            bool along = circle == 0 && use.Modifiers.Stat("wall_is_created_along_a_fissure_instead") != 0;
            int round = Math.Max(1, 2 * steps);
            for (int k = 0; k <= steps; k++)
                foreach (int side in k == 0 || circle > 0 && 2 * k == round ? new[] { 1 } : [1, -1])
                {
                    double turn = Math.Atan2(ahead.Y, ahead.X) + side * k * 2 * Math.PI / round;
                    (double X, double Y) faces = circle > 0 ? (Math.Cos(turn), Math.Sin(turn)) : along ? (-ahead.Y, ahead.X) : ahead;
                    int place = along ? steps + side * k : k;
                    (int X, int Y) cell = circle > 0 ? ((int)Math.Round(centre.X + circle * faces.X), (int)Math.Round(centre.Y + circle * faces.Y))
                        : along ? ((int)Math.Round(centre.X + ahead.X * apart * place), (int)Math.Round(centre.Y + ahead.Y * apart * place))
                        : ((int)Math.Round(centre.X - ahead.Y * apart * k * side), (int)Math.Round(centre.Y + ahead.X * apart * k * side));
                    if (!WalkableCell(cell.X, cell.Y)) continue;
                    var segment = new WallSegment(use, wall, cell, faces, t + place * delay, until, life);
                    _shieldWall.Add(segment);
                    Schedule(segment.From, at =>
                    {
                        if (_shieldWall.Contains(segment))
                            segment.Id = PlaceSkillObject(ShieldWallObject, cell, at, owner: PlayerId, life: life,
                                rotation: (float)(Math.PI - Math.Atan2(faces.X, faces.Y)));
                        return [];
                    });
                }
            return [];
        }, cancellable: true);
        return true;
    }

    private void DropWall(Func<WallSegment, bool> which)
    {
        foreach (var o in _shieldWall.Where(which).ToList())
        {
            _shieldWall.Remove(o);
            if (o.Id != 0) _stormMessages.Add(RemoveWorldObject(o.Id));
        }
    }

    // A slam, a warcry or Shield Charge of the player's over an area.
    private List<byte[]> ShatterWall(Func<(int X, int Y), double, bool> covers, double now, string by, int strike, (int X, int Y)? striker = null)
    {
        var sent = new List<byte[]>();
        if (_shieldWall.Count == 0) return sent;
        var player = striker ?? Walk.Cell(now);
        var broken = _shieldWall.Where(o => now >= o.From && now < o.Until && covers(o.Cell, ShieldWallSize)).ToList();
        foreach (var o in broken) sent.AddRange(BreakSegment(o, player, 1 + o.Use.Value(0, "shield_wall_damage_+%_final_when_slammed") / 100.0, now, by, strike));
        sent.AddRange(WallWaves(broken, now));
        return sent;
    }

    private IEnumerable<byte[]> BreakSegment(WallSegment o, (int X, int Y) player, double more, double now, string by = "enemy", int strike = 0)
    {
        if (!_shieldWall.Remove(o)) return [];
        // For the lab's reading tool: it bursts as it is shattered; `strike` is the use that did it (0 for a warcry and an enemy).
        MonsterTrace?.Invoke(FormattableString.Invariant(
            $"lab-wall {o.Cell.X},{o.Cell.Y} shattered {now:0.000} raised {o.From:0.000} by {by} {strike} object {o.Id} use {o.Use.Sequence}"));
        if (o.Id != 0)
        {
            _stormMessages.Add(InstanceCombatPoe2.LifeUpdate(o.Id, 0));
            _removals.Add((now + ShieldWallShatterSeconds, o.Id));
        }
        bool behind = (player.X - o.Cell.X) * o.Ahead.X + (player.Y - o.Cell.Y) * o.Ahead.Y <= 0;
        return BurstWall(o, behind ? o.Ahead : (-o.Ahead.X, -o.Ahead.Y), more, now).Concat(HatchStones(o.Use.SkillId, o.Cell, now));
    }

    // ---- The enemies' side of it ----

    private static bool Stands(WallSegment o, double t) => t >= o.From && t < o.Until;

    // What an enemy takes from a segment.
    private IEnumerable<byte[]> EnemyStrikesWall(WallSegment o, double damage, double now)
    {
        if (damage <= 0 || !_shieldWall.Contains(o)) return [];
        o.Left -= damage;
        if (o.Left <= 0)
            return BreakSegment(o, Walk.Cell(now), now < o.From + 0.5
                ? Math.Max(0, 1 + o.Use.Value(0, "shield_wall_damage_+%_final_for_first_500_ms_when_not_killed_by_self") / 100.0) : 1, now);
        if (o.Id != 0) _stormMessages.Add(InstanceCombatPoe2.LifeUpdate(o.Id, (int)Math.Ceiling(o.Left)));
        return [];
    }

    // The i-th monster's swing from `at` towards `aim`.
    private IEnumerable<byte[]> SwingReachesWall(int i, Poe2Monsters.Attack attack, (int X, int Y) at, (int X, int Y) aim, double now)
    {
        var sent = new List<byte[]>();
        foreach (var o in _shieldWall.Where(o => Stands(o, now) && Distance(at, o.Cell) <= MonsterReach(i) + ShieldWallSize
            && (aim.X - at.X) * (o.Cell.X - at.X) + (aim.Y - at.Y) * (o.Cell.Y - at.Y) >= 0).ToList())
            sent.AddRange(EnemyStrikesWall(o, _random.Next(attack.MinimumDamage, Math.Max(attack.MinimumDamage, attack.MaximumDamage) + 1) * MonsterDamageMore(i, now), now));
        return sent;
    }

    // Whether the segment keeps the i-th monster from walking on.
    private bool Bars(WallSegment o, int i, double t) => o.Id != 0 && Stands(o, t) && !BreaksIce(i);

    private IEnumerable<Poe2Pathfinder.Body> WallBefore(int i, double t) => _shieldWall.Where(o => Bars(o, i, t))
        .Select(o => new Poe2Pathfinder.Body(o.Cell.X, o.Cell.Y, (int)ShieldWallSize));

    // The player goes round his own wall: the real client did (2026-12-27, Rolling Slam at a place behind it: 27 cells along the wall and round its
    // end), where the server walked straight through and struck two seconds before him.
    private IEnumerable<Poe2Pathfinder.Body> OwnWall(double t) => _shieldWall.Where(o => o.Id != 0 && Stands(o, t))
        .Select(o => new Poe2Pathfinder.Body(o.Cell.X, o.Cell.Y, (int)ShieldWallSize));

    // The ground without the segments that bar the i-th monster.
    private Func<int, int, bool> RoundWall(int i, Func<int, int, bool> open) => _shieldWall.Count == 0 || BreaksIce(i) ? open
        : (x, y) => open(x, y) && !_shieldWall.Any(o => Bars(o, i, _iceClock) && Distance(o.Cell, (x, y)) <= ShieldWallSize);

    // The segment the i-th monster strikes at: the nearest in its reach on the straight way to a foe it does not reach.
    private WallSegment? BarredBy(int i, (int X, int Y) at, (int X, int Y) foe, double now) => _shieldWall.Count == 0 || _monsters[i].Attack is null
        || Distance(at, foe) <= MonsterReach(i, _monsterStates[i].Target) ? null
        : _shieldWall.Where(o => Bars(o, i, now) && Distance(at, o.Cell) <= MonsterReach(i) + ShieldWallSize
            && FromLine(o.Cell, at, foe) <= ShieldWallSize + MonsterBody(i).Size).MinBy(o => Distance(at, o.Cell));

    // The large monsters that walk into a segment.
    private IEnumerable<byte[]> MonstersBreakWall(double now)
    {
        if (_shieldWall.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var o in _shieldWall.Where(o => Stands(o, now)).ToList())
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || !BreaksIce(i)) continue;
                var cell = _monsterStates[i].Walk.KnownCell(now);
                if (cell == _monsterStates[i].Walk.KnownCell(now - 0.1) || !Poe2Bodies.Blocks(cell, MonsterBody(i).Size, new(o.Cell.X, o.Cell.Y, (int)ShieldWallSize))) continue;
                sent.AddRange(EnemyStrikesWall(o, double.MaxValue, now));
                break;
            }
        return sent;
    }

    private IEnumerable<byte[]> BurstWall(WallSegment o, (double X, double Y) way, double more, double now)
    {
        var use = Stronger(o.Use, more);
        var (min, max) = use.Damage(0);
        double length = SetRadius(use, 0) + AreaSlack, most = Math.Cos(ShieldWallAngle / 2.0 * Math.PI / 180),
            round = AreaCells(SkillModifiers.Radius(use.Value(0, "active_skill_base_secondary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier)) + AreaSlack;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i)) continue;
            var cell = MonsterCell(i, now);
            double far = Distance(cell, o.Cell);
            bool ahead = InArea(i, o.Cell, length, now) && ((cell.X - o.Cell.X) * way.X + (cell.Y - o.Cell.Y) * way.Y) >= far * most;
            if (!ahead && !InArea(i, o.Cell, round, now)) continue;
            foreach (var m in HitMonster(i, min, max, 0, o.Cell, melee: false, now, use, 0)) yield return m;
        }
    }
}
