using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Devourer's fight against the one recording of the official server (27 Dec 2026, 1.0.1): the order of his actions, his pauses, where his
/// burrows end, the tail's visits and the grubs. The arena here is made up: 28 points on a circle, three in its middle.</summary>
[Collection(SharedState.Name)]
public class DevourerRecordedPoe2Tests() : IDisposable
{
    const string Blood = "MPAMudBurrowerBloodProj", Burrow = "MudBurrowerBurrowSpam", Epic = "MudBurrowerEpicBurrowNoRetarget", Goop = "MudBurrowerGoopGT", Spray = "MPAMudBurrowerSprayProj";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly (int X, int Y) Centre = (400, 400);
    readonly (bool Recorded, bool Distance, bool Pushes) _before = (DevourerRecordedPoe2.Enabled, Poe2SkillRecordStats.BossDistance, InstanceSessionPoe2.PlayerKnockback);
    public void Dispose() => (DevourerRecordedPoe2.Enabled, Poe2SkillRecordStats.BossDistance, InstanceSessionPoe2.PlayerKnockback) = _before;

    static string? Data()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    static (int X, int Y) Edge(int n) => ((int)Math.Round(Centre.X + 70 * Math.Cos(n * Math.PI / 14)), (int)Math.Round(Centre.Y + 70 * Math.Sin(n * Math.PI / 14)));
    static readonly (int X, int Y)[] Middle = [(385, 400), (400, 412), (415, 400)];

    sealed record Act(double At, string Who, string Skill, (int X, int Y) From);
    sealed record Seen(List<Act> Acts, List<(double At, string Kind, bool Came, int Index)> Objects, List<(double At, string? By, int Lost)> Hurt, InstanceSessionPoe2 Session)
    {
        public List<(double At, (int X, int Y) Cell)> Placed { get; } = [];
    }

    static double Cells((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    // A fight of so many seconds with a player who stays, every move open from the start; null without the game's data.
    static Seen? Fight(double seconds, int seed, (int X, int Y) player, bool recorded = true, bool places = true, Func<BossScriptPoe2, BossScriptPoe2>? with = null, Action<InstanceSessionPoe2, double, Seen>? each = null, Action<double, byte[]>? message = null)
    {
        if (Data() is not { } data) return null;
        string In(string file) => Path.Combine(data, file);
        DevourerRecordedPoe2.Enabled = recorded;
        var (clips, table, kinds) = (Poe2AnimationClips.Load(In("animation-clips.json")), Poe2Bosses.Load(In("bosses.json")), Poe2Monsters.Load(In("monster-varieties.json")));
        if (table.Find(Act1BossScripts.DevourerTail) is null) return null;
        var level = new Poe2Monsters.LevelStats(3, 100, 10, 10, 10, 10, 10);
        Poe2Monster Made(string id, bool dormant)
        {
            var kind = kinds[id];
            var attack = new Poe2Monsters.Attack(10, 10, 1000, kind.MaximumAttackDistance, 1, 1);
            var at = Edge(14);
            return new(id, 1, 3, new MonsterObjectPoe2(at.X, at.Y, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], Skills: table.Find(id) is { } boss ? Poe2Bosses.SkillsFor(boss, 3, attack) : null),
                kind with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, level, attack) { Dormant = dormant };
        }
        var script = Act1BossScripts.DevourerScript;
        List<Poe2Monster> monsters = [Made(Act1BossScripts.Devourer, false), .. script.Adds.SelectMany(a => Enumerable.Repeat(a.Variety, a.Count)).Select(v => Made(v, true))];
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: player.X, GridY: player.Y, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(seed))
        { AreaPushes = false,
            AnimationClips = clips, BossTable = table, MonsterSkillsEnabled = true, VoiceLines = Poe2VoiceLines.Empty,
            BossMarkers = !places ? [] : [.. Enumerable.Range(0, 28).Select(n => Edge(n)).Select(p => new Poe2Areas.PlacedObject(InstanceSessionPoe2.BossMarkerType, null, null, p.X, p.Y, 0)),
                .. Middle.Select(p => new Poe2Areas.PlacedObject(InstanceSessionPoe2.BossMarkerType + "2", null, null, p.X, p.Y, 0))],
        };
        script = script with { Phases = [.. script.Phases.Select(p => p with { Moves = [.. p.Moves.Select(m => m with { OpensBelow = 1 })] })] };
        s.OverrideBoss(Act1BossScripts.Devourer, with?.Invoke(script) ?? script);
        s.OverrideBoss(Act1BossScripts.DevourerTail, Act1BossScripts.DevourerTailScript);
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var seen = new Seen([], [], [], s);
        double life = s.PlayerLife;
        for (int k = 0; k * 0.02 < seconds; k++)
        {
            double t = k * 0.02;
            foreach (var m in s.Tick(t))
            {
                message?.Invoke(t, m);
                ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
                if (id == InstanceSkillsPoe2.ActionStartedId)
                {
                    int who = Enumerable.Range(0, monsters.Count).FirstOrDefault(i => s.MonsterId(i) == BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)), -1);
                    if (who < 0 || table.Find(monsters[who].VarietyId) is not { } boss) continue;
                    uint skill = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7));
                    seen.Acts.Add(new(t, monsters[who].VarietyId, boss.Skills.FirstOrDefault(x => boss.SkillId(x.Id) == skill)?.Id ?? $"{skill}", s.MonsterCell(who, t)));
                }
                else if (id == InstanceMovementPoe2.TeleportId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(0))
                    seen.Placed.Add((t, (BinaryPrimitives.ReadInt32BigEndian(m.AsSpan(13)), BinaryPrimitives.ReadInt32BigEndian(m.AsSpan(17)))));
                else if (id is 0x2f7 or 0x2fa && Enumerable.Range(0, monsters.Count).FirstOrDefault(i => s.MonsterId(i) == BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)), -1) is >= 0 and var what)
                    seen.Objects.Add((t, monsters[what].VarietyId, id == 0x2f7, what));
            }
            if (s.PlayerLife < life) seen.Hurt.Add((t, seen.Acts.LastOrDefault(a => a.Who == Act1BossScripts.Devourer)?.Skill, (int)(life - s.PlayerLife)));
            life = s.PlayerLife;
            each?.Invoke(s, t, seen);
        }
        return seen;
    }

    // Recorded: each dive leaves a body and its hole as it ends, each coming up a hole; a hole goes when another opens near it, a body when a tail takes its place.
    [Theory]
    [InlineData(5)]
    [InlineData(11)]
    public void His_burrows_leave_holes_and_bodies(int seed)
    {
        var made = new List<(double At, uint Id, uint Type)>();
        var gone = new Dictionary<uint, double>();
        if (Fight(200, seed, Far, message: (t, m) =>
        {
            ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
            if (id == 0x2fa) gone[BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2))] = t;
            if (id != 0x2f7) return;
            foreach (var type in new[] { Act1BossScripts.DevourerHole, Act1BossScripts.DevourerBodyHole, Act1BossScripts.DevourerBody })
                if (m.AsSpan().IndexOf(Hash(type)) >= 0)
                    made.Add((t, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)), InstanceEntities.ObjectTypeHash(type)));
        }) is not { } seen) return;
        var acts = Of(seen, Act1BossScripts.Devourer);
        List<(double At, uint Id, uint Type)> All(string type) => [.. made.Where(o => o.Type == InstanceEntities.ObjectTypeHash(type))];
        var dives = acts.Where(a => a.Skill == Burrow && a.At < 195).ToList();
        var bodies = All(Act1BossScripts.DevourerBody);
        Assert.Equal(dives.Count, bodies.Count(b => b.At < 195.7));
        Assert.All(dives.Zip(bodies), p => Assert.InRange(p.Second.At - p.First.At, 0.6, 0.66));
        Assert.Equal(bodies.Count, All(Act1BossScripts.DevourerBodyHole).Count);
        Assert.True(All(Act1BossScripts.DevourerHole).Count >= 1 + acts.Count(a => a.Skill is Burrow or Epic && a.At < 195));
        // The oldest body goes with each tail that comes.
        var tails = seen.Objects.Where(o => o.Kind == Act1BossScripts.DevourerTail && o.Came).Select(o => o.At).ToList();
        Assert.NotEmpty(tails);
        Assert.Equal(tails, bodies.Where(b => gone.ContainsKey(b.Id)).Select(b => gone[b.Id]).ToList());
        // A hole that goes does so a second after another opened.
        var holes = made.Where(o => o.Type != InstanceEntities.ObjectTypeHash(Act1BossScripts.DevourerBody)).ToList();
        Assert.Contains(holes, h => gone.ContainsKey(h.Id));
        Assert.All(holes.Where(h => gone.ContainsKey(h.Id)), h => Assert.Contains(holes, n => Math.Abs(gone[h.Id] - n.At - Act1BossScripts.HoleFades) < 0.05));
    }

    static byte[] Hash(string type)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, InstanceEntities.ObjectTypeHash(type));
        return bytes;
    }

    [Fact]
    public void His_tail_is_a_unique_monster() => Assert.Contains(Act1BossScripts.DevourerTail, Act1BossScripts.DevourerScript.UniqueAdds);

    static List<Act> Of(Seen seen, string who) => [.. seen.Acts.Where(a => a.Who == who && !uint.TryParse(a.Skill, out _))];
    static bool InTheMiddle((int X, int Y) at) => Middle.Any(m => Cells(m, at) <= 3);
    static readonly (int X, int Y) Far = (395, 430);

    [Theory]
    [InlineData(5)]
    [InlineData(11)]
    public void He_burrows_by_turns_to_the_middle_and_the_edge_and_the_barrage_and_the_burrow_follow(int seed)
    {
        if (Fight(300, seed, Far) is not { } seen) return;
        var acts = Of(seen, Act1BossScripts.Devourer);
        Assert.True(acts.Count(a => a.Skill == Epic) >= 8, $"{acts.Count(a => a.Skill == Epic)} eruptions");
        for (int k = 0; k + 1 < acts.Count; k++)
        {
            bool middle = InTheMiddle(acts[k].From);
            if (acts[k].Skill == Epic) Assert.Equal(middle ? Burrow : Goop, acts[k + 1].Skill);
            if (acts[k].Skill == Epic) Assert.NotEqual(middle, InTheMiddle(acts[k + 1].From));
            if (acts[k].Skill == Burrow) Assert.False(middle);
            if (acts[k].Skill == Goop) Assert.True(middle);
            // Where he is up again is one of the arena's points, and never the one he left.
            if (acts[k].Skill is Epic or Burrow)
            {
                var up = acts[k + 1].From;
                Assert.True(Middle.Concat(Enumerable.Range(0, 28).Select(Edge)).Min(p => Cells(p, up)) <= 1.5, $"{acts[k].At}: up at {up}");
                Assert.True(Cells(acts[k].From, up) > 10);
            }
        }
        var eruptions = acts.Where(a => a.Skill == Epic).Select(a => a.At).ToList();
        Assert.All(eruptions.Zip(eruptions.Skip(1)), p => Assert.True(p.Second - p.First >= 14, $"{p}"));       // its cooldown in the data
    }

    // Recorded: his place jumps 20 cells as the dive of 0.65 s ends, and to the other end as he comes up, 60 cells a second later.
    [Theory]
    [InlineData(5)]
    [InlineData(11)]
    public void A_burrow_places_him_as_the_dive_ends_and_as_he_comes_up(int seed)
    {
        if (Fight(200, seed, Far) is not { } seen || Data() is not { } data) return;
        var dives = Of(seen, Act1BossScripts.Devourer).Where(a => a.Skill == Burrow && a.At < 195).ToList();
        Assert.NotEmpty(dives);
        foreach (var dive in dives)
        {
            var jumps = seen.Placed.Where(p => p.At > dive.At && p.At < dive.At + 4).Take(2).ToList();
            Assert.True(jumps.Count == 2, $"{dive.At:0.00}: {jumps.Count} jumps");
            Assert.InRange(jumps[0].At - dive.At, 0.58, 0.66);
            Assert.InRange(Cells(dive.From, jumps[0].Cell), 19, 21);
            Assert.InRange(Cells(jumps[0].Cell, jumps[1].Cell) / 60 - (jumps[1].At - dive.At - 0.65), -0.06, 0.06);
        }
        var skill = Poe2Bosses.Load(Path.Combine(data, "bosses.json")).Find(Act1BossScripts.Devourer)!.Skills.First(k => k.Id == Burrow);
        Assert.Contains(skill.RecordStats(), r => r.Key == Poe2SkillStatKeys.ByName["emerge_speed_+%"] && r.Value == 100);
    }

    [Fact]
    public void One_clip_follows_the_other_but_for_a_short_stand_now_and_then()
    {
        if (Fight(300, 5, Far) is not { } seen || Data() is not { } data) return;
        var lengths = Poe2AnimationClips.Load(Path.Combine(data, "animation-clips.json"));
        var acts = Of(seen, Act1BossScripts.Devourer);
        // Blood shots alone: the clip's length is the same each time, so what goes beyond the shortest is his rest.
        var gaps = acts.Zip(acts.Skip(1)).Where(p => p.First.Skill == Blood).Select(p => p.Second.At - p.First.At).ToList();
        double clip = gaps.Min();
        Assert.True(gaps.Count >= 15, $"{gaps.Count} shots");
        Assert.All(gaps, g => Assert.True(g - clip is <= 0.05 or (>= 0.52 and <= 0.82), $"a rest of {g - clip:0.00} s"));
        Assert.True(gaps.Count(g => g - clip > 0.05) <= gaps.Count / 3, "he stands too often");
    }

    /// <summary>A tail she kills does not stay away: recorded, each visit is a new object (none died there).</summary>
    [Fact]
    public void A_killed_tail_comes_again()
    {
        double came = double.NaN;
        int kills = 0;
        if (Fight(300, 5, Far, each: (s, t, seen) =>
        {
            if (seen.Objects.LastOrDefault(o => o.Kind == Act1BossScripts.DevourerTail) is not { Came: true } last || last.At == came || t < last.At + 1.5) return;
            came = last.At;
            Assert.True(s.MonsterAlive(1));
            WornStats.SetMonsterLife(s, 1, 1);
            WornStats.Call(s, "HitMonsterOnce", 1, 100, 100, 0, (200, 200), false, t);
            Assert.False(s.MonsterAlive(1));
            kills++;
        }) is not { } seen) return;
        Assert.True(kills >= 3, $"{kills} tails came");
        Assert.True(Of(seen, Act1BossScripts.DevourerTail).Count(a => a.Skill.Contains("Slam", StringComparison.Ordinal)) >= 1);
    }

    [Fact]
    public void His_tail_comes_where_he_has_burrowed_slams_once_and_goes_again()
    {
        Poe2SkillRecordStats.BossDistance = true;       // else the client would not start the far slam, and neither does the server
        if (Fight(300, 5, Far) is not { } seen) return;
        var tail = seen.Objects.Where(o => o.Kind == Act1BossScripts.DevourerTail).ToList();
        var slams = Of(seen, Act1BossScripts.DevourerTail).Where(a => a.Skill.Contains("Slam", StringComparison.Ordinal)).ToList();
        Assert.True(tail.Count(o => o.Came) >= 4, $"{tail.Count(o => o.Came)} visits");
        for (int k = 0; k + 1 < tail.Count; k += 2)
        {
            Assert.True(tail[k].Came && !tail[k + 1].Came, "one tail at a time");
            Assert.InRange(tail[k + 1].At - tail[k].At, 5.6, 14);       // recorded: 5.6 to 9.3 s; 12 s and the way down at most is ours
            var (up, down) = (tail[k].At, tail[k + 1].At);
            // (Out of its reach it waits in vain, as recorded from 78 cells on.)
            int expected = Cells(seen.Acts.First(a => a.At >= up && a.Who == Act1BossScripts.DevourerTail).From, Far) <= 75 ? 1 : 0;
            Assert.True(slams.Count(s => s.At >= up && s.At <= down) == expected, $"{slams.Count(s => s.At >= up && s.At <= down)} slams from {up:0.00} to {down:0.00}, {string.Join(", ", seen.Acts.Where(a => a.At >= up && a.At <= down && a.Who == Act1BossScripts.DevourerTail).Select(a => $"{a.Skill} {a.From} {a.At:0.00}"))}");
        }
        Assert.True(slams.Count >= 4, $"{slams.Count} slams");
        Assert.DoesNotContain(Of(seen, Act1BossScripts.DevourerTail), a => a.Skill == "MudBurrowerTailSweepGA");
    }

    [Fact]
    public void Four_grubs_come_with_each_eruption_and_each_slam_of_the_tail()
    {
        Poe2SkillRecordStats.BossDistance = true;
        if (Fight(100, 5, Far) is not { } seen) return;
        var causes = Of(seen, Act1BossScripts.Devourer).Where(a => a.Skill == Epic).Select(a => a.At + 3.0)
            .Concat(Of(seen, Act1BossScripts.DevourerTail).Where(a => a.Skill.Contains("Slam", StringComparison.Ordinal)).Select(a => a.At + 0.5)).Order().ToList();
        var grubs = seen.Objects.Where(o => o.Came && o.Kind.Contains("Grub", StringComparison.Ordinal)).GroupBy(o => o.At).ToList();
        Assert.Equal(4, grubs.Count);       // sixteen are all there are while none dies
        Assert.All(grubs, g => Assert.Equal(4, g.Count()));
        Assert.All(grubs.Zip(causes), p => Assert.InRange(p.First.Key, p.Second - 0.06, p.Second + 0.06));
    }

    [Theory]
    [InlineData(Blood)]
    [InlineData(Goop)]
    [InlineData(Spray)]
    public void Who_stands_still_is_hit(string skill)
    {
        // The one attack alone, without tail or grubs. The barrage has its way to the middle before it.
        var kept = skill == Goop ? new[] { Epic, Goop } : [skill];
        if (Fight(40, 5, Far, with: s => s with { Adds = [], Phases = [.. s.Phases.Select(p => p with { Moves = [.. p.Moves.Where(m => kept.Contains(m.Effect)).Select(m => m.Effect == Epic ? m with { Use = null } : m)] })] }) is not { } seen) return;
        int used = Of(seen, Act1BossScripts.Devourer).Count(a => a.Skill == skill), struck = seen.Hurt.Count(h => h.By == skill);
        Assert.True(used > 0, "never used");
        // Each ball by itself: of the barrage more than one a use (recorded eight to twelve of 14), as of the spray.
        Assert.True(struck >= (skill == Blood ? used - 1 : 2 * used), $"{struck} hits of {used}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_stands_where_he_comes_up_is_in_nobodys_way_until_then_and_put_out_to_his_edge(bool pushes)
    {
        InstanceSessionPoe2.PlayerKnockback = pushes;
        // Beside the middle point he comes up at, 5 cells off; the other two are farther than his size.
        (int X, int Y) her = (400, 407);
        var way = new List<(double At, double Cells, (int X, int Y) Cell)>();
        if (Fight(6, 5, her, with: s => s with { Adds = [], Phases = [.. s.Phases.Select(p => p with { Moves = [.. p.Moves.Where(m => m.Effect == Epic).Take(1).Select(m => m with { FollowUp = null, Use = m.Use, Goes = (_, _) => Middle[1] })] })] },
            each: (s, t, seen) => { if (Of(seen, Act1BossScripts.Devourer) is [var first, ..]) way.Add((t - first.At, Cells(s.PlayerCellAt(t), s.MonsterCell(0, t)), s.PlayerCellAt(t))); }) is not { } seen) return;
        Assert.NotEmpty(way);
        var under = way.Where(w => w.At is > 1.3 and < 2.9).ToList();
        Assert.All(under, w => Assert.Equal((5, her), (w.Cells, w.Cell)));
        Assert.Contains(seen.Hurt, h => h.By == Epic);
        var after = way.Where(w => w.At is > 3.15 and < 3.4).ToList();
        if (!pushes) { Assert.All(after, w => Assert.Equal(her, w.Cell)); return; }
        Assert.All(after, w => Assert.InRange(w.Cells, 12, 13.5));                              // recorded: 12.2
        Assert.All(after, w => Assert.Equal(400, w.Cell.X));                                    // straight away from his middle
        Assert.Contains(way.Where(w => w.At is > 2.99 and < 3.14), w => w.Cells is > 5.5 and < 11.5);   // a slide, no jump
    }

    [Fact]
    public void Without_the_arenas_points_he_burrows_to_her_as_before()
    {
        if (Fight(60, 5, Far, places: false) is not { } seen) return;
        var acts = Of(seen, Act1BossScripts.Devourer);
        int epic = acts.FindIndex(a => a.Skill == Epic);
        Assert.InRange(epic, 0, acts.Count - 2);
        Assert.True(Cells(acts[epic + 1].From, Far) < 20, $"up at {acts[epic + 1].From}");
    }

    [Fact]
    public void The_switch_brings_the_guides_fight_back()
    {
        DevourerRecordedPoe2.Enabled = false;
        var before = Act1BossScripts.DevourerScript;
        Assert.Equal(2, before.Phases.Count);
        Assert.Null(before.Rest);
        Assert.DoesNotContain(before.Phases.SelectMany(p => p.Moves), m => m.Effect == Spray);
        Assert.Contains(Act1BossScripts.DevourerTailScript.Phases[0].Moves, m => m.Effect == "MudBurrowerTailSweepGA");
        DevourerRecordedPoe2.Enabled = true;
        Assert.Contains(Act1BossScripts.DevourerScript.Phases.SelectMany(p => p.Moves), m => m.Effect == Spray);
    }
}
