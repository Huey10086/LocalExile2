using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the client draws only when it is told of it (build 27491293): the runes of Ruzhan's Gambit, the knives of Kelari's volley and the
/// floating swords of Seething Metal. Their objects have no model, or the client makes them itself (no_serialise). Each behind a switch
/// of its own; not seen in the client yet.
/// <list type="bullet">
/// <item><b>Runes</b> (action DjinnFireRune): when the sword lands, S→C 0x1fb for the djinn. The client takes the clone it has of that
/// sequence, the one the sword flew with, or makes it (0x142533d6c), draws the wave (0x1417716d0) and rolls the places itself
/// (0x141f60ec0, <see cref="RunePlaces"/>). It arms each rune, sets it off and draws the tornado without the server.</item>
/// <item><b>Knives</b> (DjinnKnifeThrow): the same message with every knife's cell and time (0x141f62c20); its burst is drawn at speed
/// 0.31 / time.</item>
/// <item><b>Swords</b> (SeethingMetalProjectile): a triggered action (S→C 0x1f9) for each generation, whose four numbers (0x141f7d9b7) name the
/// clone that keeps the swords, 0 for the first, and how many come. The client flies them round the player, ends each after the skill's
/// duration (0x141f7dbe0) and fires them itself as an attack from Ready Stance starts (0x141f7e910).</item>
/// <item><b>Coins</b> (GameObjectTasks DjinnCoinManager, <see cref="InstanceTasksPoe2.DjinnCoins"/>): each djinn is a coin that turns round
/// the player until it acts, and one again when its action is over.</item>
/// </list>
/// Ours: the sword and the knives land after a flight at <see cref="MinionShotCellsPerSecond"/>.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>ActionTypes HASH16.</summary>
    internal const ushort FireRuneAction = 52117, KnifeThrowAction = 59265;

    /// <summary>Whether the client is told of the runes, the knives and the swords (env <c>Game_POE2_FIRE_RUNES</c>,
    /// <c>Game_POE2_DJINN_KNIVES</c> and <c>Game_POE2_FLOATING_SWORDS</c>; on unless "0").</summary>
    public bool FireRunesShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FIRE_RUNES") != "0";
    /// <inheritdoc cref="FireRunesShown"/>
    public bool DjinnKnivesShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DJINN_KNIVES") != "0";
    /// <inheritdoc cref="FireRunesShown"/>
    public bool FloatingSwordsShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FLOATING_SWORDS") != "0";

    /// <summary>Whether the djinns are coins round the player until they act (env <c>Game_POE2_DJINN_COINS</c>; on unless "0").</summary>
    public bool DjinnCoinsShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DJINN_COINS") != "0";

    /// <summary>From a rune's coming to its arming (0x141f61580: 0.25 s).</summary>
    internal const double RuneArmingSeconds = 0.25;

    // ---- What the messages carry ----

    /// <summary>The wave of runes (0x141771d90): six raw u32. The cell it goes out from, the projectile's number, the runes of each
    /// projectile, those left over (the first projectile's), and the projectiles.</summary>
    internal static byte[] RuneWaveData((int X, int Y) at, int runes) =>
        new LoginWriter().RawU32((uint)at.X).RawU32((uint)at.Y).RawU32(0).RawU32((uint)runes).RawU32(0).RawU32(1).ToArray();

    /// <summary>The knives (0x141f62c20): the thrower's cell, their count, and of each the cell and the seconds until its burst, a raw
    /// float (0x1417722a0).</summary>
    internal static byte[] KnivesData((int X, int Y) from, IReadOnlyList<(int X, int Y)> knives, float seconds)
    {
        var w = new LoginWriter().RawU32((uint)from.X).RawU32((uint)from.Y).RawU32((uint)knives.Count);
        foreach (var (x, y) in knives) w.RawU32((uint)x).RawU32((uint)y).RawU32(BitConverter.SingleToUInt32Bits(seconds));
        return w.ToArray();
    }

    // ---- The coins ----

    // MiscAnimated WaterDjinnCoin (row 9708), FireDjinnCoin (9943), SandDjinnCoin (9944): HASH32, by the end of the djinn's variety.
    private static uint? CoinOf(Minion m) => m.Monster.VarietyId is not { } id ? null
        : id.EndsWith("/WaterDjinn", StringComparison.Ordinal) ? 3939721232 : id.EndsWith("/FireDjinn", StringComparison.Ordinal) ? 2151751219
        : id.EndsWith("/SandDjinn", StringComparison.Ordinal) ? 2953339458 : null;

    // A djinn with a coin does not walk: it is in the coin, and a walk might break that (whether the client takes one for an action is not known).
    private bool InCoin(Minion m) => DjinnCoinsShown && CoinOf(m) is not null;

    private readonly Dictionary<uint, bool> _djinnCoins = [];   // the client's list by the djinn's object id, and whether the coin is whole there
    private bool _djinnCoinsTold;

    // Ours: the key is the djinn's object id, as nothing in the client reads it but to find the coin again; and the coin is whole again
    // when the djinn's action ends.
    private IEnumerable<byte[]> ShowDjinnCoins(double now)
    {
        if (!DjinnCoinsShown && _djinnCoins.Count == 0) yield break;
        foreach (uint gone in _djinnCoins.Keys.Where(id => !DjinnCoinsShown || FindMinion(id) is null).ToList())
        {
            _djinnCoins.Remove(gone);
            yield return InstanceTasksPoe2.DropDjinnCoin(PlayerId, gone);
        }
        if (!DjinnCoinsShown) yield break;
        foreach (var m in _minions)
        {
            if (CoinOf(m) is not uint art) continue;
            bool whole = now >= m.FreeAt;
            if (!_djinnCoins.TryGetValue(m.Id, out bool was))
            {
                if (m.Walk.Stop(now) is { } stop) yield return SendWalk(m.Id, m.Walk, stop, now);
                if (!_djinnCoinsTold) yield return InstanceTasksPoe2.AddDjinnCoins(PlayerId);
                _djinnCoinsTold = true;
                yield return InstanceTasksPoe2.AddDjinnCoin(PlayerId, m.Id, art, m.Id, whole);
            }
            else if (whole && !was) yield return InstanceTasksPoe2.FormDjinnCoin(PlayerId, m.Id);
            _djinnCoins[m.Id] = whole;
        }
    }

    // ---- The runes' places ----

    /// <summary>The client's places for a wave's runes and when each comes (0x141f60ec0). The first is where the sword lands; each other has
    /// five tries for a way of half the runes' radius up to the area's and an angle from the negative y axis on, cut short before what
    /// is too narrow for a rune, and fails when the ground there is or when it lies in another's radius. The radii are cells, as the client
    /// reads them. <paramref name="passes"/> and <paramref name="ground"/>: the projectile and the walk value of a cell.</summary>
    internal static List<((int X, int Y) At, double Delay)> RunePlaces(Poe2TinyMt roll, (int X, int Y) aim, int count, int rune, int area,
        Func<int, int, int> passes, Func<int, int, int> ground)
    {
        var places = new List<((int X, int Y) At, double Delay)>();
        if (count <= 0) return places;
        places.Add((aim, 0));
        for (int k = 1; k < count; k++)
            for (int tries = 0; tries < 5; tries++)
            {
                float far = roll.Range(rune >> 1, area), turn = roll.Uniform(0f, 2 * MathF.PI);
                (int X, int Y) cell = (aim.X + (int)MathF.Floor(far * MathF.Sin(turn) + 0.5f), aim.Y + (int)MathF.Floor(-far * MathF.Cos(turn) + 0.5f));
                cell = LastWide(aim, cell, rune, passes);
                if (ground(cell.X, cell.Y) < rune || places.Exists(p => Square(p.At, cell) < rune * rune)) continue;
                places.Add((cell, Math.Sqrt(Square(aim, cell)) * 500 / area / 1000));
                break;
            }
        return places;

        static int Square((int X, int Y) a, (int X, int Y) b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
    }

    // The last cell of the client's line (0x141f66050) before one whose value is under the width; the goal itself when already the first is.
    private static (int X, int Y) LastWide((int X, int Y) from, (int X, int Y) to, int wide, Func<int, int, int> value)
    {
        int dx = Math.Abs(to.X - from.X), dy = Math.Abs(to.Y - from.Y);
        bool steep = dy > dx;
        var (along, side, end, far) = steep ? (from.Y, from.X, to.Y, to.X) : (from.X, from.Y, to.X, to.Y);
        int length = Math.Max(dx, dy), breadth = Math.Min(dx, dy), step = along < end ? 1 : -1, sideways = Math.Sign(far - side), error = -(length / 2);
        var last = to;
        for (int k = 0; k <= length; k++)
        {
            (int X, int Y) cell = steep ? (side, along) : (along, side);
            if (value(cell.X, cell.Y) < wide) return last;
            last = cell;
            along += step;
            error += breadth;
            if (error <= 0) continue;
            side += sideways;
            error -= length;
        }
        return last;
    }

    // The two layers the client asks (0x142189720: a value of 5 has no limit). Without them: open or closed.
    private int PassValue(int x, int y) => ShotGrid is not { } g ? _walkable?.Invoke(x, y) == false ? 0 : 255
        : x < 0 || y < 0 || x >= g.Width || y >= g.Height ? 0 : g.Cells[y * g.Width + x] is var v && v == 5 ? 255 : v;

    private int GroundValue(int x, int y) => _walkArea is { } area ? area.Walk(x, y) : _walkable?.Invoke(x, y) == false ? 0 : 255;

    // djinn_fire_rune_minimum_target_distance: a nearer aim is pushed away (0x141f607b0).
    private static (int X, int Y) NoNearer((int X, int Y) from, (int X, int Y) aim, double least)
    {
        double far = Distance(from, aim);
        return far <= 0 || far >= least ? aim
            : (from.X + (int)Math.Floor((aim.X - from.X) / far * least + 0.5), from.Y + (int)Math.Floor((aim.Y - from.Y) / far * least + 0.5));
    }

    // ---- Seething Metal ----

    // The sequence of the action whose clone keeps the swords in the client, or null: there are none.
    private ushort? _swordKeeper;

    // The action itself is number 1 (0x1425356c6), so its first clone, the keeper, is number 2. Its data must never be missing:
    // the client reads it without a check.
    private IEnumerable<byte[]> ShowSwords(uint skill, int more, double now)
    {
        if (!FloatingSwordsShown || more <= 0 || SecondEffect(skill, "SeethingMetalProjectilePlayer") is not { } gem
            || SetOffSkill(skill, gem, 1) is not var (id, record)) yield break;
        if (record is not null) yield return record;
        ushort sequence = NextActionSequence(PlayerId);
        var at = Walk.Cell(now);
        yield return InstanceSkillsPoe2.TriggeredAction(PlayerId, id, sequence, at.X, at.Y, TriggeredPartFlags,
            data: _swordKeeper is ushort keeper ? [keeper, InstanceSkillsPoe2.FirstDetachedClone, more, 0] : [0, 0, more, 0]);
        _swordKeeper ??= sequence;
    }
}
