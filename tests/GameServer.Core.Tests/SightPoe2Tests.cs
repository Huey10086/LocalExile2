using System.Buffers.Binary;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Monsters come and go with the player's distance (InstanceSessionPoe2.Sight.cs, Game_POE2_SIGHT_RANGE), by the tiles recorded on the official
/// server (28 Dec 2026, 1.0.1), and stand still meanwhile.</summary>
[Collection(SharedState.Name)]
public class SightPoe2Tests(ITestOutputHelper output) : SharedState
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
    const int Life = 1000;

    // She stands at (1000, 1000), on the tile of the cells 989 to 1011.
    static (InstanceSessionPoe2 Session, IReadOnlyList<byte[]> Entry) Enter(bool on, params int[] xs)
    {
        var variety = new Poe2Monsters.Variety(Zombie, 1736, MonsterObjectPoe2.BaseComponents, null, AttackSpeed: 1000, MaximumAttackDistance: 4,
            MovementSpeed: 7, MaxAgroRange: 40);
        var monsters = xs.Select(x => new Poe2Monster(Zombie, 1736, 2, new MonsterObjectPoe2(x, 1000, Life, MonsterObjectPoe2.BaseComponents), variety,
            null, new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777))).ToArray();
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 1000, GridY: 1000, Life: 58), monsters: monsters, random: new Random(1)) { SightRange = on };
        return (s, s.Handle(AreaGenerated, 0));
    }

    IReadOnlyList<byte[]> _put = [];

    static uint Id(InstanceSessionPoe2 s, int i) => s.MonsterId(i);
    static ushort Kind(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);
    static bool Names(byte[] m, uint id) => m.Length >= 6 && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == id;
    static bool Creates(IEnumerable<byte[]> sent, uint id) => sent.Any(m => Kind(m) == InstanceProtocolPoe2.CreateObjectId && Names(m, id));
    static bool Removes(IEnumerable<byte[]> sent, uint id) => sent.Any(m => Kind(m) == InstanceProtocolPoe2.RemoveObjectId && Names(m, id));

    static List<byte[]> To(InstanceSessionPoe2 s, double now, int x)
    {
        var (result, sent) = s.Arrange("tp", now, $"{x}", "1000");
        Assert.True(result.Ok);
        return [.. sent, .. s.Tick(now + 0.01)];
    }

    [Theory]
    [InlineData(12, 0, true)]
    [InlineData(13, 0, false)]
    [InlineData(-9, 0, true)]
    [InlineData(-10, 0, false)]
    [InlineData(0, 12, true)]
    [InlineData(0, 13, false)]
    [InlineData(2, -9, true)]
    [InlineData(3, -9, false)]
    [InlineData(-8, 5, true)]
    [InlineData(9, -4, true)]
    [InlineData(11, -4, false)]
    [InlineData(-7, -7, false)]
    public void The_set_is_the_recorded_one(int dx, int dy, bool seen) => Assert.Equal(seen, SightPoe2.Sees(dx, dy));

    [Fact]
    public void Lower_ground_is_seen_farther_up_and_Freythorn_farther_still()
    {
        Assert.False(SightPoe2.Sees(7, 7));
        Assert.True(SightPoe2.Sees(7, 7, lower: 20));
        Assert.False(SightPoe2.Sees(7, 7, lower: -20));
        Assert.True(SightPoe2.Sees(8, 8, lower: 50));
        Assert.True(SightPoe2.Sees(12, 11, area: "G1_12"));
        Assert.False(SightPoe2.Sees(12, 12, area: "G1_12"));
        Assert.False(SightPoe2.Sees(-10, 0, area: "G1_12"));
    }

    [Fact]
    public void On_entering_only_those_in_sight_are_there()
    {
        var (s, entry) = Enter(true, 1287, 1288, 782, 781);
        Assert.Equal([true, false, true, false], Enumerable.Range(0, 4).Select(i => Creates(entry, Id(s, i))));
        Assert.Equal([true, false, true, false], Enumerable.Range(0, 4).Select(s.ClientHas));
        Assert.Equal(Life, s.MonsterLife(1));
    }

    [Fact]
    public void Without_the_switch_all_are_there_and_stay()
    {
        var (s, entry) = Enter(false, 1000, 5000);
        Assert.True(Creates(entry, Id(s, 0)) && Creates(entry, Id(s, 1)));
        Assert.False(Removes(To(s, 1, 3000), Id(s, 0)));
    }

    [Fact]
    public void Crossing_a_tile_first_gives_what_comes_and_then_takes_what_goes()
    {
        var (s, _) = Enter(true, 800, 1290);
        Assert.DoesNotContain(To(s, 1, 1011), m => Kind(m) is InstanceProtocolPoe2.CreateObjectId or InstanceProtocolPoe2.RemoveObjectId);
        var sent = To(s, 2, 1012);
        int come = sent.FindIndex(m => Kind(m) == InstanceProtocolPoe2.CreateObjectId && Names(m, Id(s, 1)));
        int go = sent.FindIndex(m => Kind(m) == InstanceProtocolPoe2.RemoveObjectId && Names(m, Id(s, 0)));
        Assert.True(come >= 0 && go > come);
    }

    [Fact]
    public void One_out_of_sight_stands_still_unhurt_and_unmentioned_and_comes_back_with_the_life_it_had()
    {
        var (s, _) = Enter(true, 1030);
        uint id = Id(s, 0);
        s.LeaveMonsterLife(0, 400);
        Assert.True(Removes(To(s, 1, 3000), id));
        var at = s.MonsterPosition(0, 1.1);
        Assert.Empty(s.DamageMonster(0, 100, 2));
        for (double t = 2; t < 60; t += 0.5) Assert.DoesNotContain(s.Tick(t), m => Names(m, id));
        Assert.Equal(400, s.MonsterLife(0));
        Assert.Equal(at, s.MonsterPosition(0, 60));
        var back = To(s, 61, 1000);
        Assert.True(Creates(back, id));
        var blob = back.First(m => Kind(m) == InstanceProtocolPoe2.CreateObjectId && Names(m, id));
        Assert.True(blob.AsSpan().IndexOf(new byte[] { 0x90, 0x01, 0, 0 }) > 0);     // 400
    }

    [Fact]
    public void A_buff_waits_with_its_monster()
    {
        var (s, _) = Enter(true, 1030);
        uint id = Id(s, 0);
        const string buff = "chilled";
        s.Buffs = PresetWorldPoe2.BuffRows;
        s.ScheduleAction(0.5, t => _put = [.. s.ApplyBuff(id, buff, 5, t, values: [-10])]);
        s.Schedule(0.5, _ => _put);
        var given = Assert.Single(s.Tick(0.5), m => Kind(m) == InstanceBuffsPoe2.AddBuffId && Names(m, id));
        To(s, 1.5, 3000);
        for (double t = 2; t < 30; t += 0.5) s.Tick(t);
        var again = Assert.Single(To(s, 30, 1000), m => Kind(m) == InstanceBuffsPoe2.AddBuffId && Names(m, id));
        int at = Enumerable.Range(13, given.Length - 16).First(k => BinaryPrimitives.ReadSingleBigEndian(given.AsSpan(k)) == 5);
        Assert.Equal(4, BinaryPrimitives.ReadSingleBigEndian(again.AsSpan(at)), 0.1);
        Assert.True(s.HasBuff(id, buff, 33));
        for (double t = 30.1; t < 36; t += 0.1) s.Tick(t);
        Assert.False(s.HasBuff(id, buff, 36));
    }

    // The layout of the record is read in the 1.0.1 client.
    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    public void A_buff_comes_back_in_the_creation_record_with_the_time_it_had_left(bool on, bool nobodys, bool message)
    {
        bool was = InstanceSessionPoe2.SightBuffsInRecord;
        InstanceSessionPoe2.SightBuffsInRecord = on;
        try
        {
            var (s, _) = Enter(true, 1030);
            uint id = Id(s, 0);
            const string buff = "hidden_monster";
            s.Buffs = PresetWorldPoe2.BuffRows;
            s.Schedule(0.5, t => nobodys ? s.ApplyBuff(id, buff, 5, t, sourceId: InstanceSessionPoe2.NobodysBuff) : s.ApplyBuff(id, buff, 5, t));
            Assert.Contains(s.Tick(0.5), m => Kind(m) == InstanceBuffsPoe2.AddBuffId && Names(m, id));
            To(s, 1.5, 3000);
            var back = To(s, 30, 1000);
            Assert.Equal(message, back.Any(m => Kind(m) == InstanceBuffsPoe2.AddBuffId && Names(m, id)));
            var made = Assert.Single(back, m => Kind(m) == InstanceProtocolPoe2.CreateObjectId && Names(m, id));
            byte[] row = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(row, (ushort)s.Buffs.Find(buff)!.Row);
            // u16 number, u8, u16 row, u16 visual, f32 time, f32 rate 1
            bool held = Enumerable.Range(20, made.Length - 40).Any(k => made.AsSpan(k, 2).SequenceEqual(row)
                && BinaryPrimitives.ReadSingleLittleEndian(made.AsSpan(k + 4)) is > 3.8f and < 4.1f && BinaryPrimitives.ReadSingleLittleEndian(made.AsSpan(k + 8)) == 1);
            Assert.Equal(!message, held);
        }
        finally { InstanceSessionPoe2.SightBuffsInRecord = was; }
    }

    [Fact]
    public void One_that_was_after_her_waits_where_it_was_and_goes_on_after_her_with_an_order_of_its_own()
    {
        var (s, _) = Enter(true, 1030);
        uint id = Id(s, 0);
        for (double t = 0.1; t < 2; t += 0.05) s.Tick(t);
        To(s, 2, 3000);
        var stood = s.MonsterPosition(0, 2.1);
        for (double t = 2.1; t < 20; t += 0.05) s.Tick(t);
        Assert.Equal(stood, s.MonsterPosition(0, 20));
        List<byte[]> sent = To(s, 20, 990);     // within its range: beyond it gives up
        for (double t = 20.1; t < 23; t += 0.05) sent.AddRange(s.Tick(t));
        int made = sent.FindIndex(m => Kind(m) == InstanceProtocolPoe2.CreateObjectId && Names(m, id));
        Assert.True(made >= 0, "not made again");
        Assert.True(sent.FindIndex(m => Kind(m) is InstanceSkillsPoe2.ActionStartedId or InstanceMovementPoe2.DirectionMoveEchoId && Names(m, id)) > made);
        Assert.True(s.MonsterPosition(0, 23).X < stood.X - 5);
    }

    [Fact]
    public void A_body_comes_back_as_a_body()
    {
        var (s, _) = Enter(true, 1030);
        uint id = Id(s, 0);
        s.LeaveMonsterLife(0, 0);
        Assert.True(Removes(To(s, 1, 3000), id));
        Assert.True(Creates(To(s, 5, 1000), id));
        Assert.Equal(0, s.MonsterLife(0));
    }

    [Fact]
    public void The_trainers_killall_reaches_those_out_of_sight_and_they_are_bodies_when_she_comes()
    {
        var (s, _) = Enter(true, 1030, 5000);
        Assert.True(s.Arrange("killall", 1).Result.Ok);
        Assert.Equal(0, s.MonsterLife(1));
        Assert.True(Creates(To(s, 2, 5000), Id(s, 1)));
    }

    // Six hundred monsters over 4800 cells, she runs along them: the client has exactly those the server thinks it has, and hears of no other.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Along_six_hundred_monsters_the_client_hears_only_of_those_it_has(bool on)
    {
        var (s, entry) = Enter(on, [.. Enumerable.Range(0, 600).Select(i => 1000 + i * 8)]);
        var ids = Enumerable.Range(0, 600).ToDictionary(i => Id(s, i));
        var there = new HashSet<uint>();
        void Take(IEnumerable<byte[]> sent)
        {
            foreach (var m in sent)
            {
                if (m.Length < 13 || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) is var id && !ids.ContainsKey(id)) continue;
                if (Kind(m) == InstanceProtocolPoe2.CreateObjectId) Assert.True(there.Add(id));
                else if (Kind(m) == InstanceProtocolPoe2.RemoveObjectId) Assert.True(there.Remove(id));
                else if (Kind(m) is >= 0x1c5 and <= 0x1ee or 0x64 or 0x2f9) Assert.Contains(id, there);
            }
        }
        Take(entry);
        var times = new List<double>();
        for (int k = 1; k <= 1500; k++)
        {
            double t = k / 30.0;
            s.Walk.Place(1000 + k * 3, 1000, t);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var sent = s.Tick(t);
            times.Add(watch.Elapsed.TotalMilliseconds);
            Take(sent);
            Assert.Equal(there.Count, Enumerable.Range(0, 600).Count(s.ClientHas));
        }
        Assert.Equal(on, there.Count < 100);
        times.Sort();
        output.WriteLine($"tick, sight range {on}: median {times[750]:0.00} ms, 99 % {times[1485]:0.00} ms, most {times[^1]:0.00} ms; {there.Count} there at the end");
    }

    [Theory]
    [InlineData(true, uint.MaxValue)]
    [InlineData(false, 0u)]
    public void Objects_are_made_and_removed_at_the_frames_end_and_what_is_said_of_a_new_one_too(bool on, uint cause)
    {
        bool was = InstanceProtocolPoe2.ObjectsAtEnd;
        InstanceProtocolPoe2.ObjectsAtEnd = on;
        try
        {
            var (s, entry) = Enter(true, 1030);
            uint id = Id(s, 0);
            Assert.All(entry.Where(m => Kind(m) == InstanceProtocolPoe2.CreateObjectId), m => Assert.Equal(cause, Cause(m)));
            s.Buffs = PresetWorldPoe2.BuffRows;
            s.Schedule(0.5, t => s.ApplyBuff(id, "chilled", 60, t, values: [-10]));
            s.Tick(0.5);
            Assert.Equal(cause, Cause(Assert.Single(To(s, 1, 3000), m => Kind(m) == InstanceProtocolPoe2.RemoveObjectId && Names(m, id))));
            var back = To(s, 5, 1000);
            Assert.All(back.Where(m => Kind(m) is InstanceProtocolPoe2.CreateObjectId or InstanceBuffsPoe2.AddBuffId && Names(m, id)), m => Assert.Equal(cause, Cause(m)));
            Assert.Contains(back, m => Kind(m) == InstanceBuffsPoe2.AddBuffId && Names(m, id));
        }
        finally { InstanceProtocolPoe2.ObjectsAtEnd = was; }
    }

    static uint Cause(byte[] m) => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(6));

    [Fact]
    public void Switched_off_meanwhile_all_come_back()
    {
        var (s, _) = Enter(true, 5000);
        Assert.False(s.ClientHas(0));
        s.SightRange = false;
        Assert.True(Creates(s.Tick(1), Id(s, 0)));
    }
}
