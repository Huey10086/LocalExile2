using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// Freythorn's ritual altars, by the one visit recorded on the official server (28 Dec 2026, 1.0.1).
[Collection(SharedState.Name)]
public class RitualAltarsPoe2Tests
{
    const string Guard = "Metadata/Monsters/LeagueRitual/HumanoidFaction/CrazedCannibalPicts/PictMaleAxe";
    static readonly (int X, int Y)[] Altars = [(300, 300), (600, 300), (300, 600), (600, 600)];   // the last is the boss's
    static readonly int[] Guards = [6, 7, 13, 10];
    const string Plain = "Metadata/Monsters/CrazedCannibalPicts/PictMaleAxe";

    sealed record Sent(double At, int Id, uint Object, byte[] Bytes);

    sealed class Scene
    {
        public required InstanceSessionPoe2 S;
        public List<Sent> All = [];
        public double Now;
        public int King => Guards.Sum();

        public void Run(double seconds)
        {
            for (double end = Now + seconds; Now < end; Now += 0.02) Keep(S.Tick(Now));
        }

        public void Keep(IEnumerable<byte[]> sent)
        {
            foreach (var m in sent) if (m.Length >= 6) All.Add(new(Now, BinaryPrimitives.ReadUInt16BigEndian(m), BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)), m));
        }

        public void Kill(params int[] monsters) { foreach (int k in monsters) Keep(S.DamageMonsterQuietly(k, 100_000, Now)); }
        public void Click(int altar) => Keep((IEnumerable<byte[]>)WornStats.Call(S, "UseRitualAltar", S.ServerObjects.ToList().FindIndex(o => (o.GridX, o.GridY) == Altars[altar]), Now)!);
        public int[] Of(int altar) => [.. Enumerable.Range(Guards.Take(altar).Sum(), Guards[altar])];
        public int[] Up => [.. Enumerable.Range(0, King).Where(S.MonsterAlive)];
        public int State(int altar) => S.RitualAltarsNow[altar].State;
        public int Near => King + 1;       // one of the area's own 90 cells from the first altar
        public int Far => King + 2;        // and one 110 from the second
        public int[] Made => [King + 3, King + 4, King + 5];
        public uint Object(string type) => S.ServerObjectId(S.ServerObjects.Select((o, i) => (o, i)).Single(x => x.o.TypePath == type).i);
    }

    // With a data folder the King is the real one: his row, his skills, his clips.
    static Scene Made(IReadOnlyCollection<(int X, int Y)>? finished = null, string? data = null)
    {
        var table = data is null ? null : Poe2Bosses.Load(Path.Combine(data, "bosses.json"));
        var kind = new Poe2Monsters.Variety(Guard, 2340, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 1);
        var monsters = new List<Poe2Monster>();
        for (int a = 0; a < 4; a++)
            for (int n = 0; n < Guards[a]; n++)
                monsters.Add(new(Guard, 2340, 11, new MonsterObjectPoe2(Altars[a].X + n * 2, Altars[a].Y + 20, 100, MonsterObjectPoe2.BaseComponents), kind));
        if (table is null)
            monsters.Add(new(Act1BossScripts.KingInTheMists, 1, 11, new MonsterObjectPoe2(600, 620, 3567, MonsterObjectPoe2.BaseComponents), kind with { Id = Act1BossScripts.KingInTheMists }) { Dormant = true });
        else
        {
            var real = Poe2Monsters.Load(Path.Combine(data!, "monster-varieties.json"))[Act1BossScripts.KingInTheMists];
            var attack = new Poe2Monsters.Attack(10, 10, 1000, real.MaximumAttackDistance, 1, 1);
            monsters.Add(new(Act1BossScripts.KingInTheMists, 1, 11, new MonsterObjectPoe2(600, 620, 3567, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: ["boss_life_bar", "light", "disable_life_bar", "first_aggro", "dead", "emerge"], Skills: Poe2Bosses.SkillsFor(table.Find(Act1BossScripts.KingInTheMists)!, 11, attack)),
                real with { Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, new(11, 100, 10, 10, 10, 10, 10), attack) { Dormant = true });
        }
        foreach (int x in new[] { 210, 710 }) monsters.Add(new(Plain, 2340, 11, new MonsterObjectPoe2(x, 300, 100, MonsterObjectPoe2.BaseComponents), kind with { Id = Plain }));
        // What the ritual at the third makes.
        foreach (string made in Poe2RitualAltars.Fabrications)
            monsters.Add(new(made, 2341, 11, new MonsterObjectPoe2(300, 600, 62, MonsterObjectPoe2.BaseComponents), kind with { Id = made }) { Dormant = true });
        var placed = Altars.Select((a, i) => new Poe2Areas.PlacedObject(i == 3 ? Poe2RitualAltars.BossAltar : Poe2RitualAltars.Altar, null, null, a.X, a.Y, 0)).ToList();
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: data is null ? 450 : 580, GridY: data is null ? 450 : 590, Life: 5_000_000), monsters: monsters, serverObjects: Poe2RitualAltars.Of(placed, finished), random: new Random(3))
            { SightRange = false /* it clicks from afar */, BossTable = table ?? Poe2Bosses.Empty, AnimationClips = data is null ? Poe2AnimationClips.Shared : Poe2AnimationClips.Load(Path.Combine(data, "animation-clips.json")) };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var scene = new Scene { S = s };
        scene.Run(0.1);
        return scene;
    }

    // Kills the altar's guards, clicks, and kills all it calls.
    static void Finish(Scene c, int altar)
    {
        c.Kill(c.Of(altar));
        c.Run(0.1);
        c.Click(altar);
        c.Run(26);
        c.Kill([.. c.Up.Concat(c.Made.Where(c.S.MonsterAlive)).Except(Enumerable.Range(altar + 1, 3 - altar).SelectMany(c.Of))]);
        c.Run(0.1);
    }

    [Fact]
    public void With_four_left_an_altar_opens_and_the_click_calls_its_guards_again()
    {
        var c = Made();
        Assert.Equal([7, 7, 13, 10], c.S.RitualAltarsNow.Select(a => a.Guards));   // the area's own within 100 cells too
        c.Kill(c.Far, c.Near, c.Of(0)[1]);
        c.Run(0.1);
        Assert.Equal([2, 0, 0, 0], c.S.RitualAltarsNow.Select(a => a.Fed));
        c.Run(0.1);
        Assert.Equal(0, c.State(0));
        c.Click(0);
        Assert.Equal(0, c.State(0));
        c.Kill(c.Of(0)[2]);
        c.Run(0.1);
        Assert.Equal(1, c.State(0));
        c.Kill([c.Of(0)[0], .. c.Of(0)[3..]]);
        c.Run(0.1);
        double click = c.Now;
        c.Click(0);
        Assert.Equal(2, c.State(0));
        int before = c.All.Count;
        c.Run(5);
        uint[] ids = [.. c.Of(0).Select(k => c.S.MonsterId(k))];
        var made = c.All.Skip(before).Where(m => m.Id == 0x2f7 && ids.Contains(m.Object)).Select(m => m.At - click).ToList();
        double[] recorded = [2.0, 2.27, 2.50, 2.77, 3.0, 3.25];
        Assert.Equal(recorded.Length, made.Count);
        for (int k = 0; k < recorded.Length; k++) Assert.InRange(made[k], recorded[k] - 0.01, recorded[k] + 0.05);
        c.Kill(c.Of(0));
        c.Run(0.1);
        Assert.Equal(3, c.State(0));
    }

    [Fact]
    public void Each_altar_calls_those_of_the_ones_before_too_and_the_king_comes_out_of_the_last()
    {
        var c = Made();
        c.Kill(c.Near);
        uint field = c.Object(Poe2RitualAltars.ForceField);
        // The boss's needs the other three.
        c.Kill(c.Of(3));
        c.Run(0.1);
        Assert.Equal(0, c.State(3));
        Finish(c, 0);
        Finish(c, 1);
        Assert.DoesNotContain(c.All, m => m.Id == 0x2fa && m.Object == field);
        Finish(c, 2);
        Assert.Single(c.All, m => m.Id == 0x2fa && m.Object == field);
        // (The third's 26, and the three its ritual makes, which the boss's does not call.)
        Assert.Equal([6, 13, 29], c.S.RitualAltarsNow.Take(3).Select(a => a.Called));
        Assert.Equal(1, c.State(3));
        c.Click(3);
        c.Run(26);
        Assert.Equal(36, c.S.RitualAltarsNow[3].Called);
        Assert.Equal(36, c.Up.Length);
        uint king = c.S.MonsterId(c.King);
        Assert.DoesNotContain(c.All, m => m.Id == 0x2f7 && m.Object == king);
        c.Kill(c.Up);
        double last = c.Now;
        c.Run(1);
        var came = Assert.Single(c.All, m => m.Id == 0x2f7 && m.Object == king);
        Assert.InRange(came.At - last, 0.24, 0.32);
        Assert.Equal(2, c.State(3));   // it goes on until he is dead
    }

    // Recorded once, 28 Dec, 1.0.1: one magic among the called of the third altar, the thirteenth, and one of the last, the thirty-fourth; normal again at its next call.
    [Fact]
    public void The_last_two_altars_call_one_magic_each()
    {
        var c = Made();
        c.Kill(c.Near);
        int[] Magic() => [.. Enumerable.Range(0, c.King).Where(k => c.S.MonsterAlive(k) && c.S.CurrentObject(k).Rarity == MonsterRarity.Magic)];
        for (int a = 0; a < 4; a++)
        {
            c.Kill(c.Of(a));
            c.Run(0.1);
            double click = c.Now;
            int before = c.All.Count;
            c.Click(a);
            c.Run(26);
            uint[] ids = [.. Enumerable.Range(0, c.King).Concat(c.Made).Select(k => c.S.MonsterId(k))];
            var made = c.All.Skip(before).Where(m => m.Id == 0x2f7 && ids.Contains(m.Object)).ToList();
            var calls = Poe2RitualAltars.Calls[a];
            Assert.Equal(calls.Count, made.Count);
            for (int n = 0; n < calls.Count; n++) Assert.InRange(made[n].At - click - 2.0, calls[n].At - 0.01, calls[n].At + 0.05);
            if (a < 2) Assert.Empty(Magic());
            else Assert.Equal(made[a == 2 ? 12 : 33].Object, c.S.MonsterId(Assert.Single(Magic())));
            c.Kill([.. c.Up.Concat(c.Made.Where(c.S.MonsterAlive)).Except(Enumerable.Range(a + 1, 3 - a).SelectMany(c.Of))]);
            c.Run(0.1);
        }
    }

    // In the recorded order of the kinds, at their places, when the guards were fought in that order.
    [Fact]
    public void The_recorded_calls_hold_the_guards_that_fell_before()
    {
        string[] Sorted(IEnumerable<string> kinds) => [.. kinds.Order(StringComparer.Ordinal)];
        var fallen = new List<string>();
        for (int a = 0; a < 4; a++)
        {
            fallen.AddRange(a < 3 ? Poe2RitualAltars.Guards[a] : Poe2RitualAltars.BossGuards);
            Assert.Equal(Sorted(fallen), Sorted(Poe2RitualAltars.Calls[a].Select(x => x.Kind).Where(x => !Poe2RitualAltars.IsFabrication(x))));
        }
        Assert.Equal(Sorted(Poe2RitualAltars.Fabrications), Sorted(Poe2RitualAltars.Calls[2].Select(x => x.Kind).Where(Poe2RitualAltars.IsFabrication)));
    }

    // Recorded once: created in his start clip with no 0x1c8 for it, and his first move 0.65 s after his creation.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_king_is_created_in_his_start(bool on)
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses.json"))) root = Path.GetDirectoryName(root)!;
        string data = Path.Combine(root, "data", "poe2");
        if (!File.Exists(Path.Combine(data, "animation-clips.json"))) return;
        bool before = InstanceSessionPoe2.BornActingOn;
        InstanceSessionPoe2.BornActingOn = on;
        try
        {
            var c = Made(data: data);
            for (int a = 0; a < 3; a++) Finish(c, a);
            c.Kill(c.Of(3));
            c.Run(0.1);
            c.Click(3);
            c.Run(26);
            c.Kill(c.Up);
            c.Run(4);
            uint king = c.S.MonsterId(c.King);
            int number = Poe2Bosses.Load(Path.Combine(data, "bosses.json")).Find(Act1BossScripts.KingInTheMists)!.Skills.ToList().FindIndex(k => k.Id == InstanceSessionPoe2.IntroStanceEffect);
            uint skill = ActorSkillsPoe2.FirstSkillId + (uint)number;
            byte[] order = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(order, skill);
            var came = Assert.Single(c.All, m => m.Id == 0x2f7 && m.Object == king);
            var told = c.All.Where(m => m.Id == InstanceSkillsPoe2.ActionStartedId && m.Object == king).ToList();
            // The clip in his record: the row ChangeToStance1 (100) in stance2, whose number is 1.
            Assert.Equal(on, Convert.ToHexString(came.Bytes).Contains("03640001", StringComparison.Ordinal));
            Assert.Equal(on ? 0 : 1, told.Count(m => m.Bytes.AsSpan().IndexOf(order) >= 0));
            double first = told.First(m => m.Bytes.AsSpan().IndexOf(order) < 0).At - came.At;
            Assert.InRange(first, on ? 0.62 : 1.2, on ? 0.72 : 1.5);
        }
        finally { InstanceSessionPoe2.BornActingOn = before; }
    }

    [Fact]
    public void One_called_again_takes_a_fifth_at_first_and_all_after_six_seconds()
    {
        var c = Made();
        c.Kill(c.Of(0));
        c.Run(0.1);
        c.Click(0);
        c.Run(2.02);
        int first = Assert.Single(c.Up, k => k < 6);
        var hurt = (int damage) => (int)WornStats.Call(c.S, "RitualAdjustDamage", first, damage, c.Now)!;
        Assert.InRange(hurt(1000), 195, 215);
        c.Run(3);
        Assert.InRange(hurt(1000), 580, 625);
        c.Run(3.1);
        Assert.Equal(1000, hurt(1000));
        Assert.Equal(0.6, (double)WornStats.Call(c.S, "RitualExperienceOf", first)!);
        Assert.Equal(1.0, (double)WornStats.Call(c.S, "RitualExperienceOf", 7)!);
    }

    // The official messages, but for the object's number.
    [Fact]
    public void The_progress_and_the_states_are_sent_as_the_official_ones()
    {
        var progress = InstanceSessionPoe2.RitualProgressOf(7, 0.185f);
        Assert.Equal("0C0134610E4600010C" + Convert.ToHexString(BitConverter.GetBytes(0.185f)), Convert.ToHexString(progress)[26..]);
        var altar = Poe2RitualAltars.Of([new(Poe2RitualAltars.BossAltar, null, null, 5, 5, 0)])[0];
        Assert.Equal("04000100010000000300", Convert.ToHexString(altar.WithState("current_state", 1).WithState("interaction_enabled", 1).WithState("encounters_finished", 3).StateMachineData()));
        Assert.Equal((7, 8), (altar.ComponentIndex("InteractionAction"), altar.ComponentIndex("StateMachine")));
        Assert.True(Poe2RitualAltars.Of([new(Poe2RitualAltars.Altar, null, null, 5, 5, 0)]).All(o => o.Blob().Length > 20));
    }

    // While a ritual runs the exits are shut and nobody gets out of the ring; both end with it.
    [Fact]
    public void A_ritual_shuts_the_exits_and_the_ring()
    {
        var c = Made();
        var way = new AreaTransitionObjectPoe2(500, 300, Poe2Areas.ById("G1_11")!.Hash);
        object? Take() => WornStats.Call(c.S, "TakeExit", way, c.Now);
        bool Open(int x, int y) => ((Func<int, int, bool>?)typeof(InstanceSessionPoe2).GetField("_playerWalkable", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(c.S))!(x, y);
        c.Kill(c.Near);
        c.Kill(c.Of(0));
        c.Run(0.1);
        Assert.True(Open(375, 300));
        c.Click(0);
        Assert.Contains(Poe2RitualAltars.ExitsShut, c.S.QuestFlags);
        Assert.Null(Take());
        Assert.True(Open(369, 300) && Open(300, 300) && Open(300, 231));
        Assert.False(Open(375, 300) || Open(300, 225) || Open(228, 304));
        c.Run(6);
        c.Kill(c.Up.Intersect(c.Of(0)).ToArray());
        c.Run(0.1);
        Assert.DoesNotContain(Poe2RitualAltars.ExitsShut, c.S.QuestFlags);
        c.Run(1.1);
        Assert.True(Open(375, 300));
        Assert.NotNull(Take());
    }

    // Altars finished on an earlier visit to the instance stay finished.
    [Fact]
    public void Finished_altars_stay_finished_in_their_instance()
    {
        var c = Made(finished: [Altars[0], Altars[2]]);
        Assert.Equal([3, 0, 3, 0], c.S.RitualAltarsNow.Select(a => a.State));
        Assert.Equal([Altars[0], Altars[2]], c.S.FinishedRitualAltars);
        Assert.Equal(2, c.S.ServerObjects.Count(o => o.TypePath == Poe2RitualAltars.Light));
        Assert.Equal(2, c.S.ServerObjects.Single(o => o.TypePath == Poe2RitualAltars.BossAltar).State("encounters_finished"));
        Finish(c, 1);
        Assert.Equal(3, c.S.ServerObjects.Single(o => o.TypePath == Poe2RitualAltars.BossAltar).State("encounters_finished"));

        var kept = new Poe2InstanceMonsters();
        var visit = kept.Enter("a", TimeSpan.FromMinutes(8), () => []);
        kept.Leave(visit, _ => false, [Altars[1]]);
        kept.Leave(kept.Enter("a", TimeSpan.FromMinutes(8), () => []), _ => false, []);
        Assert.Equal([Altars[1]], kept.Altars("a"));
        Assert.Empty(kept.Altars("b"));
    }

    // The lengths of the official creations (28 Dec, 1.0.1): the light 33 (15 of them) and 45 with its size (12), the blocker 35 (4), the force field 24 (3).
    // The altar's 388 and the ring's 188 hold statistics and a buff of the server's own that the client's code cannot tell: here they are 170 and 166.
    [Fact]
    public void The_blocker_and_the_force_field_are_as_long_as_the_official_ones()
    {
        var c = Made();
        c.S.Buffs = new Poe2Buffs([new Poe2Buffs.Buff("ritual_blank_buff", 1641, false, null, 1, false, [])]);
        c.Kill(c.Near);
        c.Kill(c.Of(0));
        c.Run(0.1);
        c.Click(0);
        Assert.Contains(c.All, m => m.Id == 0x2f7 && m.Bytes.Length == 35 + 18);
        Assert.Equal(24, Poe2RitualAltars.Of([.. Altars.Select((a, i) => new Poe2Areas.PlacedObject(i == 3 ? Poe2RitualAltars.BossAltar : Poe2RitualAltars.Altar, null, null, a.X, a.Y, 0))])
            .Single(o => o.TypePath == Poe2RitualAltars.ForceField).Blob().Length);
        // The buff of the click, byte for byte but for the numbers of the object and the message.
        var buff = c.All.Last(m => m.Id == 0x1eb && m.Object == c.S.ServerObjectId(0)).Bytes;
        Assert.EndsWith("00030669000000000000000000015700000002000000" + "00000000", Convert.ToHexString(buff));
    }
}
