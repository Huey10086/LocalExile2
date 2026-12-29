using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>The Vermin Lord in his generated level: his entrance brings him onto the ring where she waits, the fields shut round both, and none of his
/// actions leaves him off the arena's ground.</summary>
[Collection("Private campaign")]
public sealed class BossPathPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_Vermin_Lord_keeps_to_his_ring(uint seed)
    {
        bool extras = MonsterObjectPoe2.AllowNoDataExtras, enabled = Poe2BossPath.Enabled;
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;
            Poe2BossPath.Enabled = true;
            var now = Fight(seed);
            output.WriteLine($"now: {now}");
            Assert.True(now.WithHer && now.Rolls > 0 && now.Moves > 20, now.ToString());
            Assert.Equal(0, now.Off);
            Assert.Equal(0, now.Askew);
            Assert.True(now.Stood >= 10, now.ToString());     // (10 and 14 places; without the repair he struck none at 1 and at 4 of them)
            Assert.True(now.Idle == 0, now.ToString());
            Poe2BossPath.Enabled = false;
            var before = Fight(seed);
            output.WriteLine($"before: {before}");
            Assert.False(before.WithHer);       // the fight waited until she had gone into the exit's room
        }
        finally { (MonsterObjectPoe2.AllowNoDataExtras, Poe2BossPath.Enabled) = (extras, enabled); }
    }

    // WithHer: the fight began and the fields shut with both on the ring. Off: ticks with him off the ground that is joined to her. Askew: moves
    // begun across the tunnel. Stood: places where she stood against his body; Idle: those where he chose blow after blow and struck none.
    sealed record Seen(bool WithHer, int Moves, int Rolls, int Off, int Askew, int Stood, int Idle, string Told);

    Seen Fight(uint seed)
    {
        const string rat = "Metadata/Monsters/RatKing/RatKing";
        string Data(string file) => LocalStage.Of(Path.Combine("data", "poe2", file));
        var types = new Dictionary<string, Poe2ServerObjects.ObjectType>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in (string[])["server-objects.json", "server-objects-later.json"])
            foreach (var (id, type) in Poe2ServerObjects.Load(Data(file))) types[id] = type;
        var varieties = Poe2Monsters.Load(Data("monster-varieties-later.json"));
        var levels = Poe2Monsters.LoadLevels(LocalStage.Of(Poe2Monsters.DefaultLevelsPath));
        var table = Poe2Bosses.Load(LocalStage.Of(Poe2Bosses.DefaultPath));
        var area = Poe2Areas.ById("G5_3_1")!;
        var level = ServerLevelsPoe2.From(bundles.Generate("G5_3_1", seed)).WithOwnGrids();
        var (_, objects) = Program.Poe2Layout("local-test", area.Hash, seed, level);
        var served = Poe2ArenaDoors.Served(Poe2ServerObjects.InArea(level.Objects!, types, []), executionerDead: false);
        DoodadHull? HullOf(string m) => DoodadHull.Load(p => bundles.File(p) is { } b ? TerrainText.Decode(b) : null, m);
        var (behind, sent, doors) = Program.Poe2ClosedByDoors(level, served, HullOf, on: true);
        var (closed, fields) = Program.Poe2ArenaFields(behind, sent, HullOf, on: true, own: doors.Count > 0);
        var spots = table.SpotsOf(area.Id, level.Bosses, objects, [.. level.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))]);
        var placed = table.Place(area.Id, objects, spots, new HashSet<string>()).Where(o => o.Type == rat).ToList();
        var bosses = Poe2Monsters.InArea(placed, varieties, area.Level, levels, []);
        var path = Poe2BossPath.Of(level.Objects!)!;
        var spot = (X: bosses[0].Object.GridX, Y: bosses[0].Object.GridY);
        int entry = path.Nearest(spot);
        var cells = closed.Cells!;
        // She waits 60 cells to one side of where he comes out.
        var her = path[entry + 7];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: her.X, GridY: her.Y, Life: 500_000_000), monsters: bosses, walkable: closed.Walkable,
            random: new Random(7), serverObjects: sent, area: area)
        {
            BossTable = table, DoorGrounds = doors, FieldGrounds = fields, WalkArea = Poe2Pathfinder.Area.FromGrid(cells, level.Width, level.Height), BossPath = path,
            AnimationClips = Poe2AnimationClips.Load(Data("animation-clips.json")),
        };
        var record = Poe2BossesLate.Load(Data("bosses-late.json"))[rat];
        session.OverrideBoss(rat, InstanceSessionPoe2.Act5(record, InstanceSessionPoe2.LateScript(record, levels)));
        int moves = 0, rolls = 0, off = 0, askew = 0;
        double now = 0;
        string took = "";
        session.BossChoiceLog = line => took = line.Split("took=")[1].Split(' ')[0];
        bool Acts(byte[] m) => m.Length > 12 && m[0] == InstanceSkillsPoe2.ActionStartedId >> 8 && m[1] == (InstanceSkillsPoe2.ActionStartedId & 0xff)
            && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == session.MonsterId(0);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        bool Shut() => session.ServerObjects.Any(o => o.TypePath == InstanceSessionPoe2.BossForceFieldDoor && o.TransitionState == 2);
        for (; now < 12 && !Shut(); now += 1 / 30.0) session.Tick(now);
        string told = $"shut {Shut()} at {now:0.0} s, fighting {session.BossFighting(0)}, he at {session.MonsterCell(0, now)}, she at {her}";
        if (!Shut()) return new(false, 0, 0, 0, 0, 0, 0, told);
        var ring = Joined(her);
        bool with = ring[Index(session.MonsterCell(0, now))];
        // She goes round the ring, faster than he walks, stands a while, and comes within 27 cells of him: the roll is a move for one that near.
        int step = entry + 7;
        for (int k = 0; now < 240; now += 1 / 30.0, k++)
        {
            if (k % 15 == 0 && k / 300 % 3 == 0) { var next = path[++step]; session.Walk.Place(next.X, next.Y, now); }
            else if (k % 150 == 0 && session.BossHeading(0) is { } faces)
            {
                var he = session.MonsterCell(0, now);
                int near = path.Nearest(he);
                var ahead = path.Towards(near, 1);
                step = near + (ahead.X * faces.X + ahead.Y * faces.Y > 0 ? 3 : -3);
                session.Walk.Place(path[step].X, path[step].Y, now);
            }
            bool acts = session.Tick(now).Any(Acts);
            var at = session.MonsterCell(0, now);
            if (!ring[Index(at)] && off++ == 0) told += $"; off at {now:0.0} s {at} after {took}";
            if (!acts) continue;
            moves++;
            if (took == "EAARatKingRollingSlam") rolls++;
            // (The thrown ball alone turns him to her.)
            if (took != "EASRatKingVomitBall" && session.BossHeading(0) is { } way && path.Along(at, way) is var along && along.X * way.X + along.Y * way.Y < 0.97
                && askew++ == 0) told += $"; askew at {now:0.0} s {at} {way} {took}";
        }
        // She stands still against his body, before him and to one side, while he is beside the path's middle (rehearsal of 29 Dec, seed 9: he chose a blow every
        // 0.75 s for a minute, turned along the path for it, forgot it and tried to walk through her). All round the ring, on both sides of it.
        int stood = 0, idle = 0, choices = 0;
        session.BossChoiceLog = line => { took = line.Split("took=")[1].Split(' ')[0]; choices++; };
        for (int n = 0; n < path.Count; n += 4)
            foreach (int beside in (int[])[-8, 8])
                foreach (int sign in (int[])[1, -1])
                {
                    var on = path.Towards(n, 1);
                    double length = Math.Sqrt(on.X * on.X + on.Y * on.Y);
                    (double X, double Y) way = (on.X / length, on.Y / length);
                    (int X, int Y) Cell((int X, int Y) of, double ahead, double left) =>
                        ((int)Math.Round(of.X + ahead * way.X - left * way.Y), (int)Math.Round(of.Y + ahead * way.Y + left * way.X));
                    var he = Cell(path[n], 0, beside);
                    // 34 cells apart, their two bodies: 18 along the path and 29 across it, over its middle.
                    var by = Cell(he, 18 * sign, -29 * Math.Sign(beside));
                    if (!ring[Index(he)] || !ring[Index(by)]) continue;
                    session.PlaceMonster(0, he, now);
                    session.Walk.Place(by.X, by.Y, now);
                    int acted = 0, before = choices;
                    for (double until = now + 8; now < until; now += 1 / 30.0) if (session.Tick(now).Any(Acts)) acted++;
                    stood++;
                    if (acted > 1 || choices - before < 6) continue;
                    if (idle++ < 3) told += $"; from {he} with her at {by}: {choices - before} choices, {acted} actions in 8 s";
                }
        return new(with, moves, rolls, off, askew, stood, idle, told);


        int Index((int X, int Y) c) => c.Y * level.Width + c.X;
        bool[] Joined((int X, int Y) from)
        {
            var seen = new bool[cells.Length];
            var on = new Stack<int>([Index(from)]);
            while (on.TryPop(out int i))
            {
                if (seen[i] || cells[i] == 0) continue;
                seen[i] = true;
                foreach (int n in (int[])[i - 1, i + 1, i - level.Width, i + level.Width]) if (n >= 0 && n < cells.Length) on.Push(n);
            }
            return seen;
        }
    }
}
