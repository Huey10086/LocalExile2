using System.Buffers.Binary;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Entangle (client table 0x1438a9240): "Conjures a rootbound fissure that crawls forward, damaging enemies in its path. While the fissure
/// persists, vines lash out from it and attach to nearby enemies, damaging and Slowing them." The fissure runs from the player towards the aim for
/// its whole length wherever the aim is (0x141cafb4f lays a second path when the first is over 5 cells short), over joints 7 to 15 cells apart
/// (0x141cb0d19). It is there in 0.8 seconds whatever its length (0x141cafe23), each piece in its share of them, and each piece stays for the
/// skill's duration from when it began (0x141cb0091). An overgrown piece ages at entangle_duration_speed_+%_when_wet (0x141cb08cf).
/// The server sends it as a detached action whose data lists the pieces (0x141cb1b90).
/// </summary>
/// <remarks>Inferred: an enemy is hit once by a fissure, when it touches it; a vine takes the enemy in reach with the fewest vines; a vine hits once,
/// as it attaches; the slows of an enemy's vines add up (they are one stat). An additional fissure has the same start and aim (the path's seed counts
/// the fissures of one action, 0x141cafa75). Ours: the path is straight up to a wall, where the client's own search (0x141cb0c70) winds round it by
/// noise; how often the pieces are looked at.</remarks>
public sealed partial class InstanceSessionPoe2
{
    public const string EntangleEffect = "EntanglePlayer";
    internal const string EntangleVine = "EntangleVinePlayer", EntangleVineBuff = "entangle_attached_vine";

    /// <summary>The seconds a fissure takes to its end (0x141cafe23).</summary>
    public const double FissureGrowth = 0.8;

    /// <summary>SkillArtVariations' row `entangle`: the vine's effect is looked up through it (EntangleVine's list, 0x141b38bf9).</summary>
    private const uint EntangleArt = 613;
    private const double FissureStep = 0.05, WorldPerCell = 250 / 23.0;

    /// <summary>A piece of a fissure: when it begins to grow, how long that takes, how much of its time is left at the rate of one that is not overgrown.</summary>
    internal sealed class FissurePiece((int X, int Y) from, (int X, int Y) to, double starts, double grows, double left)
    {
        public (int X, int Y) From => from;
        public (int X, int Y) To => to;
        public double Starts => starts;
        public double Grows => grows;
        public double Left { get; set; } = left;
        public bool Overgrown { get; set; }
        public (double X, double Y) Front(double now)
        {
            double share = grows <= 0 ? 1 : Math.Clamp((now - starts) / grows, 0, 1);
            return (from.X + (to.X - from.X) * share, from.Y + (to.Y - from.Y) * share);
        }
    }

    internal sealed class VineFissure(uint skill, ushort action, ushort sequence, byte index, List<FissurePiece> pieces)
    {
        public uint Skill => skill;
        public ushort Action => action;
        public ushort Sequence => sequence;
        public byte Index => index;
        public List<FissurePiece> Pieces => pieces;
        public HashSet<int> Struck { get; } = [];
        public double NextVine { get; set; }
        public bool Ended { get; set; }

        /// <summary>Whether a piece of it has been overgrown: the fissure is one plant (InstanceSessionPoe2.ExplosiveGrowth.cs).</summary>
        public bool Overgrew { get; set; }
    }

    internal sealed record AttachedVine(int Monster, ushort Instance, (double X, double Y) Root, double Longest, double Until, int Slow, bool Shown, bool Viper = false);

    internal readonly List<VineFissure> _vineFissures = [];
    internal readonly List<AttachedVine> _vines = [];
    private bool _vinesTick;

    /// <summary>The player's fissures, oldest first: each one's pieces from end to end (tests).</summary>
    public IReadOnlyList<IReadOnlyList<((int X, int Y) From, (int X, int Y) To, bool Overgrown)>> VineFissures
    {
        get { lock (_lock) return [.. _vineFissures.Select(f => f.Pieces.Select(p => (p.From, p.To, p.Overgrown)).ToList())]; }
    }

    /// <summary>The vines that hold the monster (tests).</summary>
    public int VinesOn(int i) { lock (_lock) return _vines.Count(v => v.Monster == i && !v.Viper); }

    // The share of its walk speed the vines leave the monster; the vipers of Cloud of Vipers have a stat of their own.
    private double MonsterVined(int i, double now) =>
        _vines.Count == 0 ? 1 : HeldBy(i, viper: false, now) * HeldBy(i, viper: true, now);

    private double HeldBy(int i, bool viper, double now) =>
        Math.Max(0, 1 + _vines.Where(v => v.Monster == i && v.Viper == viper && now < v.Until).Sum(v => v.Slow) / 100.0 * MonsterSlowShare(i));

    private IEnumerable<byte[]> OpenFissures(SpellCast c, SpellPayload main, (double X, double Y) from, double now)
    {
        var sent = new List<byte[]>();
        int count = 1 + ModifiersOf(c.Cast).Stat(FurtherFissures) + SureAndChance(c.Def.First.Stat("skill_additional_fissure_chance_%") + ModifiersOf(c.Cast).Stat("skill_additional_fissure_chance_%"));
        for (int n = 0; n < count; n++) sent.AddRange(OpenFissure(c, main, ((int)Math.Round(from.X), (int)Math.Round(from.Y)), (byte)n, now));
        return sent;
    }

    // A chance over 100 % is sure for each whole hundred.
    private int SureAndChance(int percent) => percent <= 0 ? 0 : percent / 100 + (_random.Next(100) < percent % 100 ? 1 : 0);

    private IEnumerable<byte[]> OpenFissure(SpellCast c, SpellPayload main, (int X, int Y) from, byte index, double now)
    {
        var p = c.Def.First;
        double length = SkillModifiers.Radius(main.Radius, c.Area) * CellsPerRadiusUnit, dx = c.Aim.X, dy = c.Aim.Y, far = Math.Sqrt(dx * dx + dy * dy);
        if (far < 1) (dx, dy, far) = (1, 0, 1);
        (int X, int Y) At(double along) => (from.X + (int)Math.Round(dx / far * along), from.Y + (int)Math.Round(dy / far * along));
        var end = BossBodyMovesPoe2.LastWalkable(from, At(length), WalkableCell);
        double whole = Distance(end, from);
        // The joints; a rest under 3 cells is not laid (0x141cb1645).
        var joints = new List<(int X, int Y)> { from };
        for (double along = 0; whole - along >= 3;)
        {
            along = Math.Min(whole, along + 7 + 8 * _random.NextDouble());
            joints.Add(along >= whole ? end : At(along));
        }
        if (joints.Count < 2) return [];
        double total = joints.Zip(joints.Skip(1)).Sum(j => Distance(j.First, j.Second)), begins = now;
        bool overgrown = c.Overgrown || PlantByChance(now);
        var pieces = new List<FissurePiece>();
        foreach (var (a, b) in joints.Zip(joints.Skip(1)))
        {
            double grows = FissureGrowth * Distance(a, b) / total;
            pieces.Add(new FissurePiece(a, b, begins, grows, p.DurationMs / 1000.0) { Overgrown = overgrown });
            begins += grows;
        }
        ushort action = (ushort)(c.Cast.Effect?.Action ?? 0), sequence = NextActionSequence(PlayerId);
        var fissure = new VineFissure(c.SkillId, action, sequence, index, pieces) { NextVine = now };
        var sent = new List<byte[]>();
        if (action != 0)
            sent.Add(InstanceSkillsPoe2.DetachedAction(PlayerId, action, c.SkillId, sequence, InstanceSkillsPoe2.FirstDetachedClone, FissureData(fissure, now)));
        _vineFissures.Add(fissure);
        int limit = Math.Max(1, p.Stat("base_number_of_entangle_roots_allowed", 1) + ModifiersOf(c.Cast).LimitAdded);
        while (_vineFissures.Count(f => f.Skill == c.SkillId) > limit) sent.AddRange(EndFissure(_vineFissures.First(f => f.Skill == c.SkillId)));
        if (overgrown) sent.AddRange(FissureOvergrew(fissure, now));
        sent.AddRange(TendFissure(c, main, fissure, now, 0));
        return sent;
    }

    private IEnumerable<byte[]> FissureOvergrew(VineFissure fissure, double now)
    {
        var turned = fissure.Pieces.Where(p => p.Overgrown).ToList();
        if (fissure.Overgrew || turned.Count == 0) return [];
        fissure.Overgrew = true;
        var piece = turned[turned.Count / 2];
        return PlantOvergrew(fissure.Skill, ((piece.From.X + piece.To.X) / 2, (piece.From.Y + piece.To.Y) / 2), now);
    }

    private IEnumerable<byte[]> EndFissure(VineFissure fissure)
    {
        fissure.Ended = true;
        _vineFissures.Remove(fissure);
        // The class's own message: 0 ends the action (0x141cb2694).
        return fissure.Action == 0 ? []
            : [InstanceSkillsPoe2.DetachedActionEvent(PlayerId, fissure.Action, fissure.Skill, fissure.Sequence, InstanceSkillsPoe2.FirstDetachedClone, [0])];
    }

    private IEnumerable<byte[]> TendFissure(SpellCast c, SpellPayload main, VineFissure fissure, double now, double passed)
    {
        if (fissure.Ended) return [];
        var p = c.Def.First;
        var sent = new List<byte[]>();
        double overgrownRate = 1 + p.Stat("entangle_duration_speed_+%_when_wet") / 100.0;
        foreach (var piece in fissure.Pieces.Where(x => x.Starts <= now && x.Left > 0))
        {
            piece.Left -= Math.Min(passed, now - piece.Starts) * (piece.Overgrown ? overgrownRate : 1);
            if (!piece.Overgrown && (OvergrowingGround(piece.From, now) || OvergrowingGround(piece.Front(now), now))) piece.Overgrown = true;
        }
        sent.AddRange(FissureOvergrew(fissure, now));     // also one that a flask turned
        var live = fissure.Pieces.Where(x => x.Starts <= now && x.Left > 1e-9).ToList();
        if (live.Count == 0 && fissure.Pieces.All(x => x.Starts <= now)) return EndFissure(fissure);
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && !fissure.Struck.Contains(i) && MonsterCell(i, now) is var cell
                && live.Any(x => SpellSegmentDistance(cell, x.From, x.Front(now)) <= Math.Max(0.5, MonsterBody(i).TargetingSize)))
            {
                fissure.Struck.Add(i);
                sent.AddRange(SpellHit(c, main, i, live[0].From, now));
            }
        double every = p.Stat("entangle_apply_vines_every_X_ms") / 1000.0;
        for (; every > 0 && fissure.NextVine <= now + 1e-9; fissure.NextVine += every) sent.AddRange(AttachVine(c, live, now));
        Schedule(now + FissureStep, t => TendFissure(c, main, fissure, t, t - now));
        return sent;
    }

    private IEnumerable<byte[]> AttachVine(SpellCast c, List<FissurePiece> live, double now)
    {
        if (c.Def.Parts.FirstOrDefault(x => x.Id == EntangleVine) is not { } vine) return [];
        double reach = SkillModifiers.Radius(c.Def.First.SecondaryRadius, c.Area) * CellsPerRadiusUnit;
        int most = vine.Stat("entangle_vines_maximum_number_of_vines_allowed"), more = vine.Stat("entangle_vines_additional_number_of_vines_allowed_when_wet");
        (int I, int Has, double Far, (double X, double Y) Root)? best = null;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i)) continue;
            int has = _vines.Count(v => v.Monster == i && !v.Viper && now < v.Until);
            var cell = MonsterCell(i, now);
            foreach (var piece in live)
            {
                if (has >= most + (piece.Overgrown ? more : 0)) continue;
                var root = OnSegment(cell, piece.From, piece.Front(now));
                double far = Math.Sqrt((cell.X - root.X) * (cell.X - root.X) + (cell.Y - root.Y) * (cell.Y - root.Y));
                if (far > reach + MonsterBody(i).TargetingSize || best is { } b && (has, far).CompareTo((b.Has, b.Far)) >= 0) continue;
                best = (i, has, far, root);
            }
        }
        if (best is not { } to) return [];
        var sent = new List<byte[]>();
        double lasts = vine.Stat("entangle_vine_duration_ms") / 1000.0;
        int slow = vine.Stat("entangle_base_movement_speed_+%_final_per_applied_stack");
        Attach(to.I, to.Root, SkillModifiers.Radius(vine.Radius, c.Area) * CellsPerRadiusUnit, lasts, slow, EntangleVineBuff, EntangleArt, c.SkillId, sent, now);
        sent.AddRange(SpellHit(c, vine, to.I, to.Root, now));
        return sent;
    }

    // One more vine or viper on the monster.
    private void Attach(int i, (double X, double Y) root, double longest, double lasts, int slow, string buff, uint art, uint skillId, List<byte[]> sent, double now, bool viper = false)
    {
        ushort instance = _nextBuffInstance++;
        if (_nextBuffInstance == 0) _nextBuffInstance = 1;
        var def = Buffs.Find(buff);
        // The list of EntangleVine (0x141b38bb0): the root's cell, how far about it the end is drawn, one that is not read, the art's variation and row.
        uint[] list = [(uint)(int)Math.Round(root.X), (uint)(int)Math.Round(root.Y), 0, 0, 0, art];
        bool shown = def is not null && def.Sendable(list.Length) && (!viper || CloudOfVipersShown);
        if (shown)
            sent.Add(InstanceBuffsPoe2.AddBuff(MonsterId(i), instance, (ushort)def!.Row, PlayerId, 0, seconds: (float)lasts, skillId: skillId,
                values: [slow], extra: def.Extra ? (ushort)0 : null, data: list));
        _vines.Add(new AttachedVine(i, instance, root, longest, now + lasts, slow, shown, viper));
        if (_vinesTick) return;
        _vinesTick = true;
        Schedule(now + FissureStep, TendVines);
    }

    // A vine lets go after its time, when it is stretched too far ("Vines can stretch to a 2 metre length before breaking") or when its enemy dies.
    private IEnumerable<byte[]> TendVines(double now)
    {
        var sent = new List<byte[]>();
        foreach (var v in _vines.ToList())
        {
            bool alive = MonsterAlive(v.Monster);
            if (alive && now < v.Until - 1e-9 && MonsterCell(v.Monster, now) is var cell
                && Math.Sqrt((cell.X - v.Root.X) * (cell.X - v.Root.X) + (cell.Y - v.Root.Y) * (cell.Y - v.Root.Y)) <= v.Longest + MonsterBody(v.Monster).TargetingSize) continue;
            _vines.Remove(v);
            if (v.Shown && alive) sent.Add(InstanceBuffsPoe2.RemoveBuff(MonsterId(v.Monster), v.Instance));
        }
        _vinesTick = _vines.Count > 0;
        if (_vinesTick) Schedule(now + FissureStep, TendVines);
        return sent;
    }

    private static (double X, double Y) OnSegment((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy, t = l2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
        return (a.X + dx * t, a.Y + dy * t);
    }

    /// <summary>What the client reads of a fissure (0x141cb1b90, written by 0x141cb18a0): u8 1, u8 which of its action, u8 overgrown, then little-endian f32
    /// its angle, its length and how long it has grown, u8 0, u8 how many pieces; each piece f32 x 4 its ends in world units, u8 overgrown, f32 what is
    /// left of its growth, the growth, the wait before it, its duration, u8 0; at last u16 0 (the enemies it holds).</summary>
    internal static byte[] FissureData(VineFissure fissure, double now)
    {
        var data = new List<byte>();
        void Float(double v) { var b = new byte[4]; BinaryPrimitives.WriteSingleLittleEndian(b, (float)v); data.AddRange(b); }
        var pieces = fissure.Pieces;
        var (from, to) = (pieces[0].From, pieces[^1].To);
        double angle = Math.Atan2(to.Y - from.Y, to.X - from.X) + Math.PI / 2;
        data.AddRange([1, fissure.Index, pieces.All(x => x.Overgrown) ? (byte)1 : (byte)0]);
        Float(angle < 0 ? angle + 2 * Math.PI : angle);
        Float(pieces.Sum(x => Distance(x.From, x.To)) * WorldPerCell);
        Float(0);
        data.AddRange([0, (byte)pieces.Count]);
        foreach (var x in pieces)
        {
            foreach (int v in new[] { x.From.X, x.From.Y, x.To.X, x.To.Y }) Float((v + 0.5) * WorldPerCell);
            data.Add(x.Overgrown ? (byte)1 : (byte)0);
            Float(x.Grows);
            Float(x.Grows);
            Float(x.Starts - now);
            Float(x.Left);
            data.Add(0);
        }
        data.AddRange([0, 0]);
        return [.. data];
    }
}
