using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A monster on its way shoves the player along (InstanceSessionPoe2.AreaPushing.cs), with the real monsters and clips. As recorded once on the official
/// server (27 Dec 2026, 1.0.1; a wolf's lunge): the distance stays at the edge of both sizes, she is neither entered nor thrown back, and the hit lands.</summary>
[Collection(SharedState.Name)]
public sealed class AreaPushingPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public AreaPushingPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const string SpearWoman = "Metadata/Monsters/Mutewind/MutewindWomanSpearCorroded__", Leap = "EmptyActionMutewindBanditLeap";
    const string Prowler = "Metadata/Monsters/Werewolves/WerewolfProwler1", Approach = "MeleeAtAnimationSpeed2";
    const string Priest = "Metadata/Monsters/UndeadMarakethPriest/UndeadMarakethPriest", Wraith = "Metadata/Monsters/Wraith/WraithSpookyCold";
    const double Began = 4, UnitsPerCell = 250.0 / 23;
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() =>
        new[] { "monster-varieties.json", "monster-varieties-later.json" }.SelectMany(f => Poe2Monsters.Load(PresetWorldPoe2.Table(f))).DistinctBy(v => v.Key).ToDictionary());
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));
    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Poe2Monsters.LevelStats Level = new(30, 100_000, 100, 10, 1000, 10, 10);
    static bool Ready => SkillsWestWorldPoe2.Ready;

    static object? Of(object from, string field) => from.GetType().GetField(field, Any)!.GetValue(from);
    static void Put(object to, string field, object? value) => to.GetType().GetField(field, Any)!.SetValue(to, value);
    static object State(InstanceSessionPoe2 s, int i) => ((IList)Of(s, "_monsterStates")!)[i]!;

    static Poe2Monster Monster(string id, int x, int y)
    {
        var variety = Varieties.Value[id];
        var m = new Poe2Monster(id, 1736, 30, new MonsterObjectPoe2(x, y, 100_000, variety.Components), variety, Level,
            Poe2Monsters.AttackOf(variety, Level), Poe2Monsters.RangedOf(variety, Level));
        return m with { Kit = Poe2MonsterSkills.Build(Kits.Value.Find(id), m) };
    }

    // The monster, which decides nothing by itself, and the player on open ground but where `closed`.
    static InstanceSessionPoe2 World((int X, int Y) player, bool on, Func<int, int, bool>? closed, params Poe2Monster[] monsters)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: player.X, GridY: player.Y, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(1)) { MonsterSkillsEnabled = true, HitTypes = HitTypes.Value, AnimationClips = Clips.Value, MonsterClipMovesOn = true, PlayerBodiesEnabled = true, AreaPushes = on };
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (x, y) => closed?.Invoke(x, y) == true ? 0 : 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        for (int i = 0; i < monsters.Length; i++) Put(State(s, i), "NextDecision", 1000.0);
        To(s, 0.1, Began);
        return s;
    }

    static void To(InstanceSessionPoe2 s, double from, double until)
    {
        for (double t = from; t < until - 1e-9; t += 1 / 30.0) _ = s.Tick(t).Count;
        _ = s.Tick(until).Count;
    }

    // One use of a skill of its kit; how long the action lasts.
    static double Uses(InstanceSessionPoe2 s, string effect, (int X, int Y) aim)
    {
        object kit = typeof(InstanceSessionPoe2).GetMethods(Any).First(m => m.Name == "KitOf").Invoke(s, [0])!;
        object state = typeof(InstanceSessionPoe2).GetMethods(Any).First(m => m.Name == "KitStateOf").Invoke(s, [0])!;
        var move = ((MonsterKit)kit).Moves.First(x => x.Effect == effect);
        var sent = (IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethods(Any).First(m => m.Name == "KitUse")
            .Invoke(s, [0, kit, state, move, s.MonsterCell(0, Began), aim, aim, Began, false])!;
        _ = sent.Count();
        double ends = (double)Of(State(s, 0), "FreeAt")!;
        Put(State(s, 0), "NextDecision", 1000.0);
        return ends - Began;
    }

    static bool TellsHerCell(byte[] m) => m.Length > 6 && m[0] == 0 && m[1] is (byte)InstanceMovementPoe2.DirectionMoveEchoId
        && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == 0x1000;

    static int Life(InstanceSessionPoe2 s) => (int)Of(s, "_playerLife")!;

    static double Apart(InstanceSessionPoe2 s, double t)
    {
        var (a, b) = (s.MonsterCell(0, t), s.PlayerCellAt(t));
        return Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
    }

    // A rhoa's charges into a player who stood, his cells as our own client showed them (labs of 29 Dec), her first and her last.
    public static IEnumerable<object[]> Charges()
    {
        yield return [(383, 1328), (382, 1315), new (int X, int Y)[] { (410, 1355), (409, 1354), (408, 1353), (407, 1352), (405, 1350), (404, 1349), (403, 1348), (401, 1346), (400, 1345), (399, 1344), (397, 1342), (396, 1341), (395, 1340), (394, 1339), (392, 1337), (391, 1336), (390, 1335), (388, 1333), (387, 1332), (386, 1331), (385, 1330), (384, 1329), (383, 1328), (382, 1327), (381, 1326), (380, 1325), (379, 1324), (378, 1323), (377, 1322), (376, 1321) }];
        yield return [(881, 1070), (870, 1082), new (int X, int Y)[] { (915, 1060), (914, 1060), (912, 1061), (910, 1062), (909, 1062), (907, 1062), (905, 1063), (904, 1063), (902, 1064), (900, 1064), (899, 1065), (897, 1065), (896, 1066), (894, 1066), (892, 1067), (891, 1067), (889, 1068), (887, 1068), (886, 1069), (885, 1069), (884, 1070), (883, 1070), (882, 1070), (881, 1071), (880, 1071), (879, 1071), (878, 1071), (877, 1072), (876, 1072), (875, 1072), (874, 1073), (873, 1073), (872, 1073), (871, 1074), (870, 1074) }];
    }

    /// <summary>Head on the first step decides on which side of him she ends: it leads away from the cell he steps onto.</summary>
    [Theory]
    [MemberData(nameof(Charges))]
    public void A_mover_shoves_away_from_the_cell_it_steps_onto((int X, int Y) she, (int X, int Y) end, (int X, int Y)[] his)
    {
        var (at, before) = (she, she);
        for (int k = 1; k < his.Length; k++)
        {
            var he = his[k - 1];
            foreach (var cell in Poe2Projectiles.LineCells(his[k - 1], his[k]))
            {
                if (cell == he) continue;
                Poe2Shove.Body mover = new(0, he, 4, 40), her = new(1, at, 4, Poe2Shove.PlayerPushiness);
                if (Poe2Shove.Before(mover, cell, [her])! is [var put]) at = put.Cell;
                if (Poe2Shove.Aside(mover, cell, [her with { Cell = before }])! is [var old]) before = old.Cell;
                he = cell;
            }
        }
        Assert.InRange(Math.Max(Math.Abs(at.X - end.X), Math.Abs(at.Y - end.Y)), 0, 1);
        Assert.True(Math.Max(Math.Abs(before.X - end.X), Math.Abs(before.Y - end.Y)) >= 5, $"by the cell he leaves: {before}");
    }

    // The prowler (body 6, pushiness 60) lunges at a player (4, 30) who stands on its way. "wall": rock four cells behind her.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void A_lunge_shoves_her_along_at_its_edge(bool on, bool wall)
    {
        if (!Ready) return;
        const int stands = 214;
        var wolf = Monster(Prowler, 200, 200);
        Assert.Equal((6, 60), (wolf.Variety!.Body.Size, wolf.Variety.Pushiness));
        var s = World((stands, 200), on, wall ? (x, _) => x >= stands + 4 : null, wolf);
        if (wall) Put(s, "_playerWalkable", (Func<int, int, bool>)((x, _) => x < stands + 4));
        int before = Life(s);
        double seconds = Uses(s, Approach, (stands, 200)), least = double.PositiveInfinity;
        var her = s.PlayerCellAt(Began);
        var fastest = 0.0;
        for (double t = Began; t < Began + seconds; t += 1 / 30.0)
        {
            Assert.Equal(0, s.Tick(t).Count(TellsHerCell));          // (recorded: the server says nothing of her cell after a shove, 28 Dec, 1.0.1)
            least = Math.Min(least, Apart(s, t));
            var now = s.PlayerCellAt(t);
            fastest = Math.Max(fastest, now.X - her.X);
            Assert.True(now.X >= her.X, "never back towards it");
            her = now;
        }
        var end = s.MonsterCell(0, Began + seconds);
        string all = $"least {least:0.0} she {her} it {end} fastest step {fastest}";
        Assert.True(least >= (on ? 9 : 4), all);       // (off: its clip carries it to her own size, as before)
        Assert.True(Life(s) < before, all);
        if (!on) Assert.Equal((stands, 200), her);
        else if (wall) Assert.InRange(her.X, stands, stands + 3);
        else
        {
            Assert.True(her.X > stands + 1, all);
            Assert.InRange(her.Y, 198, 202);                         // straight away from it, not aside: only a charge's row says otherwise
            Assert.InRange(Apart(s, Began + seconds), 9, 11.5);      // at its edge, not thrown off it
            Assert.True(fastest <= 6, all);
        }
    }

    // Recorded (27 and 28 Dec, 1.0.1; the Miller's charge and a Bramble Rhoa's): a charge comes within the reach of a walking player and she rolls on in her line, not put aside,
    // and no message moves her. So her cells in the roll are those of a world without pushing, where the lunge comes as near.
    [Fact]
    public void Nobody_is_shoved_out_of_a_roll()
    {
        if (!Ready) return;
        (List<(int X, int Y)> Way, double Least, int Told) Rolled(bool on, double after, double beside)
        {
            var s = World((214, 200), on, null, Monster(Prowler, 200, 200));
            Uses(s, Approach, (214, 200));
            To(s, Began, Began + after);
            var way = new List<(int X, int Y)>();
            double least = double.PositiveInfinity;
            int told = 0;
            // Past it, so many degrees beside the way straight at it (the message carries a direction).
            var toward = (X: -(int)Math.Round(40 * Math.Cos(beside * Math.PI / 180)), Y: (int)Math.Round(40 * Math.Sin(beside * Math.PI / 180)));
            s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, toward.X, toward.Y), Began + after);
            for (double t = Began + after + 0.02; t < Began + after + 0.4; t += 0.02)
            {
                told += s.Tick(t).Count(TellsHerCell);
                way.Add(s.PlayerCellAt(t));
                least = Math.Min(least, Apart(s, t));
            }
            return (way, least, told);
        }
        int met = 0;
        var seen = new List<string>();
        foreach (double beside in new[] { 40.0, 55, 70 })
        foreach (double after in new[] { 0, 0.04, 0.08, 0.12 })      // (before it has moved her: from the same cell in both worlds)
        {
            var (with, without) = (Rolled(true, after, beside), Rolled(false, after, beside));
            Assert.Equal(without.Way, with.Way);
            Assert.Equal(0, with.Told);
            Assert.True(with.Way[^1].Y > 205, "no roll");
            seen.Add($"{beside} {after:0.00}: {with.Least:0.0}");
            if (with.Least < 10) met++;                          // the two sizes, 6 and 4
        }
        Assert.True(met > 0, "it never came within its reach of her: " + string.Join(", ", seen));
    }

    // A client that sends walk records tells her place itself: what walks over her here may stand elsewhere there.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_client_that_reports_is_not_shoved(bool reports, bool shoved)
    {
        if (!Ready) return;
        var s = World((220, 200), true, null, Monster(Prowler, 200, 200));
        s.WalkRecords = true;
        s.Walk.ByRecords = reports;
        s.MonsterWalkOf(0).Go((260, 200), Began);
        To(s, Began, Began + 1.5);
        Assert.Equal(shoved, s.PlayerCellAt(Began + 1.5) != (220, 200));
        Assert.True(s.MonsterCell(0, Began + 1.5).X > 230, "it does not get past her");
    }

    // A walk's step does the same; one that is hardly more pushy than she is stopped by her.
    [Theory]
    [InlineData(60, true)]
    [InlineData(39, false)]
    public void A_walk_shoves_only_whom_it_outweighs(int pushiness, bool shoves)
    {
        if (!Ready) return;
        var wolf = Monster(Prowler, 200, 200);
        wolf = wolf with { Variety = wolf.Variety! with { Pushiness = pushiness } };
        var s = World((220, 200), true, null, wolf);
        s.MonsterWalkOf(0).Go((260, 200), Began);
        To(s, Began, Began + 1.5);
        var her = s.PlayerCellAt(Began + 1.5);
        Assert.Equal(shoves, her != (220, 200));
        Assert.True(Apart(s, Began + 1.5) >= 9);
    }

    [Fact]
    public void The_area_message_sets_the_bit_only_with_the_switch()
    {
        bool was = AreaInstancePoe2.Pushes;
        try
        {
            AreaInstancePoe2.Pushes = false;
            Assert.Equal("000000", Convert.ToHexString(new AreaInstancePoe2(1, 1, 7, 1).Encode(), 19, 3));
            AreaInstancePoe2.Pushes = true;
            Assert.Equal("000080", Convert.ToHexString(new AreaInstancePoe2(1, 1, 7, 1).Encode(), 19, 3));
        }
        finally { AreaInstancePoe2.Pushes = was; }
    }
}
