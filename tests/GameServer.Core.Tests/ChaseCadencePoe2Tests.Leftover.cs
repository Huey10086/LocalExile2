using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// What a clip leaves between the server's cell of a monster and the client's object, without the glide (S->C 0x1e0) that the official server does not send after an attack.
public sealed partial class ChaseCadencePoe2Tests
{
    const BindingFlags Inner = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    // At each action's start: how far the client's object is from the server's cell. Glides: the 0x1e0 to them. Jumps: how often the client's object was put on a cell.
    internal sealed record Left(List<(double At, int Who, double Cells)> Starts, int Glides, int Jumps);

    /// <summary>A fight with the client's side beside it: its object walks by the messages (<see cref="Shown"/>), and an action's clip moves it by the same rule as the
    /// server's (Poe2ClipMove) but from where it is there and towards where she is there: <paramref name="off"/> cells beside the server's place of her, from one side to the
    /// other with each of her stands. A table charge and an action whose way is not in its clip take it as far as the server goes. She runs 60 cells (35 a second) every 5 s.
    /// <paramref name="fight"/>: another fight, by the server's dice and by where in her 10 s round she is as it begins (the King's tree has a fixed order of moves, so the dice change nothing there).
    /// <paramref name="leakEvery"/>: a fault to look for, one cell more between the two at every so many actions.</summary>
    static Left Leftover(string id, int many, int off, double seconds, Action<string>? line = null, int fight = 0, int leakEvery = 0)
    {
        var v = Varieties.Value[id];
        var s = World(true, [.. Enumerable.Range(0, many).Select(i => Real(v, 300 + i % 3 * 14, 300 + i / 3 * 14))], Table.Value, Clips.Value, seed: fight + 1);
        double later = fight * 10.0 / Runs;
        (s.ChaseByOrder, s.AreaPushes) = (true, false);      // (she goes her own way here, so nobody shoves her)
        if (Script(id) is { } script) s.OverrideBoss(id, script with { Intro = script.Intro is { } intro ? intro with { TriggerCells = 1000 } : null, Arena = null });
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        (int X, int Y) Way(double now)
        {
            double t = now + later, part = Math.Clamp((t % 5 - 3) * 35 / 60, 0, 1);
            return (330 + (int)Math.Round(60 * ((int)(t / 5) % 2 == 0 ? part : 1 - part)), 300);
        }
        var states = (IList)typeof(InstanceSessionPoe2).GetField("_monsterStates", Inner)!.GetValue(s)!;
        object? RunOf(int i) => states[i]!.GetType().GetField("ClipMove", Inner)!.GetValue(states[i]);
        static object? Of(object from, string field) => from.GetType().GetField(field, Inner)!.GetValue(from);
        double Reach(int i) => (double)typeof(InstanceSessionPoe2).GetMethod("MonsterReach", Inner)!.Invoke(s, [i, null])!;
        var shown = Enumerable.Range(0, many).Select(i => { var p = s.MonsterWalkOf(i).Position(0); return new Shown(p.X, p.Y, s.MonsterWalkOf(i)); }).ToArray();
        var clips = new (object? Run, Poe2ClipMove? Move)[many];
        var chases = new bool[many];
        // An action whose order says neither "from here" (bit 0) nor bit 6 is walked to until its range holds (PORTING-POE2.md, "Where a started action walks in").
        var walksIn = new BossMovePoe2?[many];
        var place = typeof(InstanceSessionPoe2).GetMethods(Inner).Single(m => m.Name == "BossPlace");
        var bosses = (IDictionary)typeof(InstanceSessionPoe2).GetField("_bosses", Inner)!.GetValue(s)!;
        bool InRange(int i, BossMovePoe2 move, (int X, int Y) her)
        {
            (int X, int Y) from = ((int)Math.Round(shown[i].X), (int)Math.Round(shown[i].Y));
            return ((int, int))place.Invoke(s, [i, bosses[i], move, from, her])! == from;
        }
        var was = shown.Select(c => (c.X, c.Y)).ToArray();
        var turns = new List<(int I, int Dx, int Dy, int X, int Y, double Speed)>();
        s.MonsterTrace = told =>
        {
            if (Move.Match(told) is not { Success: true } m) return;
            int N(int g) => int.Parse(m.Groups[g].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (Enumerable.Range(0, many).FirstOrDefault(i => s.MonsterId(i) == (uint)N(1), -1) is >= 0 and var i)
                turns.Add((i, N(2), N(3), N(4), N(5), double.Parse(m.Groups[6].Value, System.Globalization.CultureInfo.InvariantCulture)));
        };
        var left = new List<(double, int, double)>();
        int glides = 0, jumps = 0;
        double Apart(int i, double now) { var p = s.MonsterWalkOf(i).Position(now); return Math.Sqrt(Math.Pow(p.X - shown[i].X, 2) + Math.Pow(p.Y - shown[i].Y, 2)); }
        for (int k = 0; k * Tick < seconds; k++)
        {
            double now = k * Tick;
            var at = Way(now);
            s.Walk.Place(at.X, at.Y, now);
            (int X, int Y) her = (at.X, at.Y + ((int)((now + later + 2) / 5) % 2 == 0 ? off : -off));
            var body = new Poe2Pathfinder.Body(her.X, her.Y, Poe2ClientReach.Player.Size);
            bool Into(int i, (int X, int Y) a, (int X, int Y) b) => Enumerable.Range(-1, many + 1).Where(j => j != i)
                .Select(j => j < 0 ? body : new Poe2Pathfinder.Body((int)Math.Round(shown[j].X), (int)Math.Round(shown[j].Y), s.BodySizeOf(j)))
                .Any(o => Poe2Bodies.Blocks(b, s.BodySizeOf(i), o) && !Poe2Bodies.Blocks(a, s.BodySizeOf(i), o));
            void Begin(int i)
            {
                if (clips[i] is not { Run: { } run, Move: { } clip }) return;
                (int X, int Y) from = ((int)Math.Round(shown[i].X), (int)Math.Round(shown[i].Y)), aim = (bool)Of(run, "Follows")! ? her : ((int, int))Of(run, "Aim")!;
                if (from != aim) typeof(Poe2ClipMove).GetProperty("Facing", Inner)!.SetValue(clip, Math.Atan2(aim.Y - from.Y, aim.X - from.X));
                clip.PushedTo(from);
            }
            var messages = s.Tick(now);
            for (int i = 0; i < many; i++)
            {
                if (chases[i])
                {
                    if (Math.Sqrt(Math.Pow(her.X - shown[i].X, 2) + Math.Pow(her.Y - shown[i].Y, 2)) <= Reach(i)) (chases[i], shown[i].Walks) = (false, false);
                    else shown[i].To(her, s.MonsterWalkOf(i).Speed, now);
                }
                if (walksIn[i] is { } move)
                {
                    if (InRange(i, move, her)) { (walksIn[i], shown[i].Walks) = (null, false); Begin(i); }
                    else shown[i].To(her, Math.Max(1, v.MovementSpeed) * s.MonsterSpeedScale, now);
                }
                shown[i].Step(now, (a, b) => Into(i, a, b));
            }
            foreach (var t in turns) line?.Invoke($"{now:0.00} TURN {t}");
            foreach (var t in turns.Where(t => !s.MonsterWalkOf(t.I).ByOrder)) { shown[t.I].Order(t.Dx, t.Dy, t.X, t.Y, t.Speed, now); clips[t.I].Move = null; }
            turns.Clear();
            foreach (var m in messages)
            {
                if (m.Length < 6 || Enumerable.Range(0, many).FirstOrDefault(i => s.MonsterId(i) == BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)), -1) is not (>= 0 and var i)) continue;
                ushort head = BinaryPrimitives.ReadUInt16BigEndian(m);
                if (head == InstanceSkillsPoe2.ActionStartedId)
                {
                    var told = Read(m, now, i, at, (shown[i].X, shown[i].Y));
                    line?.Invoke(FormattableString.Invariant($"{now:0.00} ORDER {i} {told.Skill} flags {m[14]:x} at {told.At} to {told.Aim} apart {Apart(i, now):0.0}"));
                    if (Math.Sqrt(Math.Pow(told.At.X - shown[i].X, 2) + Math.Pow(told.At.Y - shown[i].Y, 2)) >= 46) { (shown[i].X, shown[i].Y) = told.At; jumps++; }
                    (clips[i].Move, shown[i].Walks, walksIn[i]) = (null, false, null);
                    if (told.Skill == InstanceSessionPoe2.MoveSkillId) { shown[i].To(told.Aim, s.MonsterWalkOf(i).Speed, now); chases[i] = false; continue; }
                    chases[i] = s.MonsterWalkOf(i).ByOrder && s.MonsterWalkOf(i).HoldsOrder;
                    if (!chases[i]) left.Add((now, i, Apart(i, now)));
                    if (leakEvery > 0 && left.Count % leakEvery == 0) shown[i].X += Math.Sign(shown[i].X - s.MonsterWalkOf(i).Position(now).X) is var side && side != 0 ? side : 1;
                    if ((m[14] & 0x41) == 0 && !chases[i] && v.MovementSpeed > 0 && bosses.Contains(i) && Of(bosses[i]!, "Current") is BossMoveCastPoe2 { Move: var its } && !InRange(i, its, her)) walksIn[i] = its;
                }
                else if (head == InstanceSkillsPoe2.ActionBegins(1)[1] + (InstanceSkillsPoe2.ActionBegins(1)[0] << 8)) { if (chases[i]) left.Add((now, i, Apart(i, now))); }
                else if (head is 0x1dd or 0x1e0)
                {
                    if (head == 0x1e0) glides++; else jumps++;
                    (shown[i].X, shown[i].Y) = s.MonsterWalkOf(i).Position(now);
                }
            }
            for (int i = 0; i < many; i++)
            {
                var there = s.MonsterWalkOf(i).Position(now);
                if (RunOf(i) is { } run && !ReferenceEquals(run, clips[i].Run))
                {
                    clips[i] = (run, null);
                    if (Of(run, "Move") is Poe2ClipMove move and not Poe2TableCharge)
                    {
                        var own = (Poe2ClipMove)typeof(object).GetMethod("MemberwiseClone", Inner)!.Invoke(move, null)!;
                        foreach (var name in (string[])["_rotateTo", "_way"])
                        {
                            var field = typeof(Poe2ClipMove).GetField(name, Inner)!;
                            object list = field.GetValue(move)!;
                            field.SetValue(own, list is Array a ? a.Clone() : Activator.CreateInstance(list.GetType(), list));
                        }
                        clips[i].Move = own;
                        Begin(i);
                    }
                }
                else if (walksIn[i] is not null) { }
                else if (clips[i].Move is { } clip)
                {
                    clip.Step(Tick * (double)Of(clips[i].Run!, "Rate")!, (bool)Of(clips[i].Run!, "Follows")! ? her : ((int, int))Of(clips[i].Run!, "Aim")!,
                        (a, b, stops) => !(stops is "Everything" or "ObjectsOnly" && Into(i, a, b)));
                    (shown[i].X, shown[i].Y) = clip.Cell;
                }
                else if (!shown[i].Walks && !s.MonsterWalkOf(i).Walking) (shown[i].X, shown[i].Y) = (shown[i].X + there.X - was[i].X, shown[i].Y + there.Y - was[i].Y);
                was[i] = there;
                line?.Invoke(FormattableString.Invariant($"{now:0.00} {i} her {her.X},{her.Y} he {there.X:0.0},{there.Y:0.0} client {shown[i].X:0.0},{shown[i].Y:0.0} {(shown[i].Walks ? "walks" : "")} {(clips[i].Move is null ? "" : "clip")} {(s.MonsterWalkOf(i).Walking ? "WALK" : "")} run {RunOf(i) is not null}"));
            }
        }
        return new(left, glides, jumps);
    }


    static T With<T>(bool noGlide, bool legs, Func<T> what)
    {
        var before = (InstanceSessionPoe2.BossesKeepFromGliding, InstanceSessionPoe2.BossLegsByOrder);
        (InstanceSessionPoe2.BossesKeepFromGliding, InstanceSessionPoe2.BossLegsByOrder) = (noGlide, legs);
        try { return what(); }
        finally { (InstanceSessionPoe2.BossesKeepFromGliding, InstanceSessionPoe2.BossLegsByOrder) = before; }
    }

    // `glided`: whether the glide came at all before. (Not here: the King's first form, who has no walk to take a difference along, with and without the glide; and the
    // Executioner, whose leftover grows a little in this model in every form.)
    [Theory]
    [InlineData(Act1BossScripts.Miller, 1, true)]
    [InlineData("Metadata/Monsters/RustKing/TheRustKingBoss", 1, false)]
    [InlineData(Act1BossScripts.Devourer, 1, false)]
    [InlineData(Act1BossScripts.Beira, 1, false)]
    [InlineData(Act1BossScripts.Crowbell, 1, true)]
    [InlineData(Act1BossScripts.KingInTheMistsTreant, 1, false)]
    public void Without_the_glide_what_a_clip_leaves_does_not_grow(string id, int many, bool glided)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        Assert.Equal(glided, With(false, false, () => Leftover(id, many, 0, 90)).Glides > 0);
        var (grew, sure, glides, told) = Growth(id, many);
        Assert.Equal(0, glides);
        Assert.False(sure, $"it grows by {grew:0.00} cells: {told}");
    }

    // The test above sees a gap that does grow: one cell more at each tenth action, on the two who have no gap of their own. (Not on those who walk between their moves: the walk
    // takes such a cell along, and the same fault leaves the King's tree at 2 to 3 cells from the first minutes on instead of growing.)
    [Theory]
    [InlineData(Act1BossScripts.Devourer)]
    [InlineData(Act1BossScripts.Beira)]
    public void A_gap_that_grows_is_seen(string id)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var (grew, sure, _, told) = Growth(id, 1, leakEvery: 10);
        Assert.True(sure, $"{grew:0.00} cells: {told}");
    }

    const int Runs = 6;
    const double FightSeconds = 600;

    /// <summary>Six fights of ten minutes: by how much the mean gap of a fight's last third is larger than its first third's, on average, and whether that is growth: more than half a
    /// cell, and more than four times its standard error over the fights (the Miller's six differ by -0.6 to 2.1, 0.7 on average or 1.8 errors, and that is chance: over 40 minutes, twelve
    /// fights, his mean stays between 2.4 and 3.4 cells with no trend; the faults of the test below are at 6 and more). (Two largest gaps of one fight of 90 s say little: the King's tree had 1.8 and then 1.8, and with its first slam
    /// a fraction of a second sooner 1.8 and then 2.4, while over ten minutes, from eight starts, no minute had more than 2.6 and the median was 0.6 in each third.)</summary>
    static (double Grew, bool Sure, int Glides, string Told) Growth(string id, int many, int leakEvery = 0) => With(true, false, () =>
    {
        var fights = new Left[Runs];
        Parallel.For(0, Runs, new ParallelOptions { MaxDegreeOfParallelism = 6 }, run => fights[run] = Leftover(id, many, 0, FightSeconds, fight: run, leakEvery: leakEvery));
        double Third(Left f, int third)
        {
            var gaps = f.Starts.Where(x => (int)(x.At * 3 / FightSeconds) == third).Select(x => x.Cells).ToList();
            Assert.True(gaps.Count > 20, $"{gaps.Count} actions");
            return gaps.Average();
        }
        var by = fights.Select(f => Third(f, 2) - Third(f, 0)).ToList();
        double grew = by.Average(), error = Math.Sqrt(by.Sum(x => Math.Pow(x - grew, 2)) / (Runs - 1) / Runs);
        return (grew, grew > 0.5 && grew > 4 * error, fights.Sum(f => f.Glides),
            string.Join("; ", fights.Select(f => FormattableString.Invariant($"{Third(f, 0):0.00} {Third(f, 1):0.00} {Third(f, 2):0.00}"))));
    });

    // (How far a pack's are apart in this model is not checked: beside the recordings, 1 cell in the middle, it shows too much.)
    [Fact]
    public void A_pack_is_never_glided()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var now = With(true, false, () => Leftover("Metadata/Monsters/StonebackRhoa/BrambleRhoa", 4, 0, 60));
        Assert.True(now.Starts.Count > 40 && now.Glides == 0, $"{now.Starts.Count} actions, {now.Glides} glides");
    }

    [Theory]
    [InlineData("Metadata/Monsters/RustKing/TheRustKingBoss")]
    [InlineData(Act1BossScripts.KingInTheMistsTreant)]
    public void A_boss_whose_legs_are_orders_is_nearer_to_the_servers_cell(string id)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        double Mean(bool legs) => With(true, legs, () => Leftover(id, 1, 0, 90)).Starts.Average(x => x.Cells);
        var (turns, orders) = (Mean(false), Mean(true));
        Assert.True(orders < turns * 0.6, $"direction moves {turns:0.00}, orders {orders:0.00}");
    }
}
