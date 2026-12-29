using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// The remnants the client is told of (InstanceSessionPoe2.RemnantsShown.cs), read back as the client's tasks read them.
public class RemnantsShownPoe2Tests : SpiritKitPoe2
{
    [Fact]
    public void A_remnants_messages_have_the_clients_fields()
    {
        static string Tail(byte[] m) => Convert.ToHexString(m.AsSpan(13));
        Assert.Equal("C1A0" + "0004" + "00000000", Tail(InstanceTasksPoe2.AddRemnants(0x1000, RemnantKindPoe2.Mana)));
        Assert.Equal("C1A0" + "000B" + "00" + "2C010000" + "C8000000" + "0000", Tail(InstanceTasksPoe2.AddRemnant(0x1000, new(RemnantKindPoe2.Mana), (300, 200))));
        Assert.Equal("643B" + "000C" + "00" + "2C010000" + "C8000000" + "0000" + "03", Tail(InstanceTasksPoe2.AddRemnant(0x1000, RemnantLookPoe2.Of(InfusionPoe2.Lightning), (300, 200))));
        Assert.Equal("279F" + "000C" + "00" + "2C010000" + "C8000000" + "0000" + "02", Tail(InstanceTasksPoe2.AddRemnant(0x1000, RemnantLookPoe2.Of(ChargeTypePoe2.Power), (300, 200))));
        Assert.Equal("2467" + "000F" + "00" + "2C010000" + "C8000000" + "0000" + "34120000", Tail(InstanceTasksPoe2.AddRemnant(0x1000, new(RemnantKindPoe2.GrimFeast, 0x1234), (300, 200))));
        Assert.Equal("D0FE" + "0008" + "00000000" + "2E000000", Tail(InstanceTasksPoe2.AddRemnants(0x1000, RemnantKindPoe2.Flame, 46)));
        Assert.Equal("D0FE" + "0013" + "00" + "2C010000" + "C8000000" + "0000" + "02000000" + "00000000", Tail(InstanceTasksPoe2.AddRemnant(0x1000, new(RemnantKindPoe2.Flame, 2), (300, 200))));
        Assert.Equal("BA97" + "0003" + "02" + "0201", Tail(InstanceTasksPoe2.EndRemnant(0x1000, RemnantKindPoe2.Life, 0x102, true)));
        Assert.Equal("BA97" + "0003" + "03" + "0000", Tail(InstanceTasksPoe2.EndRemnant(0x1000, RemnantKindPoe2.Life, 0, false)));
        Assert.Equal([1u, 2u, 3u, 5u, 4u], InfusionsPoe2.All.Select(t => RemnantLookPoe2.Of(t).Extra));
    }

    // Every kind and every way it goes, by the steps of the client's readers: neither a byte short nor one too many.
    [Fact]
    public void The_clients_readers_end_with_the_last_byte_of_every_kinds_messages()
    {
        foreach (var kind in Enum.GetValues<RemnantKindPoe2>().Where(k => k != RemnantKindPoe2.None))
            foreach (bool collected in new[] { true, false })
            {
                var client = new RemnantClient(0x1000);
                client.Read([InstanceTasksPoe2.AddRemnants(0x1000, kind)]);
                for (uint n = 0; n < 5; n++) client.Read([InstanceTasksPoe2.AddRemnant(0x1000, new(kind, n), (300 + (int)n, 200))]);
                Assert.Equal(5, client.All.Count());
                foreach (int at in new[] { 1, 3, 0, 1, 0 }) client.Read([InstanceTasksPoe2.EndRemnant(0x1000, kind, at, collected)]);
                Assert.Empty(client.All);
                Assert.Equal(collected ? (5, 0) : (0, 5), (client.Collected, client.Gone));
            }
    }

    // The same for the swarm's manager: 0x141944850, and 0x141afb770 with 0x141afbbb0.
    [Fact]
    public void The_clients_reader_ends_with_the_last_byte_of_the_swarms_messages()
    {
        var add = new TaskData(InstanceTasksPoe2.AddSwarms(0x1000, 7));
        Assert.Equal((7u, 0), (add.U32(), (int)add.U16()));
        add.End();
        foreach (var (what, message) in new[] { (0, InstanceTasksPoe2.SetSwarmSkill(0x1000, 9)), (1, InstanceTasksPoe2.AddSwarm(0x1000, 9)),
            (2, InstanceTasksPoe2.SwarmClip(0x1000, 9, false)), (3, InstanceTasksPoe2.SwarmClip(0x1000, 9, true)), (4, InstanceTasksPoe2.SwarmSpeed(0x1000, 9, 24)) })
        {
            var data = new TaskData(message);
            Assert.Equal((what, 9u), (data.U16(), data.U32()));
            if (what == 4) Assert.Equal(24f, BitConverter.UInt32BitsToSingle(data.U32()));
            data.End();
        }
    }

    [Fact]
    public void Nothing_is_sent_of_remnants_without_the_switch()
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "ManaRemnantsPlayer", 1, monsters: Still(300, 1_000_000));
        s.RemnantsShown = false;
        var client = new RemnantClient(s.PlayerId);
        WornStats.Call(s, "LeaveManaRemnant", 0, 2.0);
        client.Read(SkillsWestWorldPoe2.Run(s, 2, 12).Select(m => m.Message));
        Assert.Empty(client.Tasks);
    }

    [Theory]
    [InlineData("ManaRemnantsPlayer", 0xc1a0)]
    [InlineData("LifeRemnantsPlayer", 0xba97)]
    [InlineData("ScrapCollectorPlayer", 0xd187)]
    public void A_gems_remnant_is_shown_where_it_lies_until_its_time_is_over(string gem, int kind)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, gem, 20, monsters: Still(300, 1_000_000));
        s.RemnantsShown = true;
        var client = new RemnantClient(s.PlayerId);
        for (int n = 0; n < 20 && s.Remnants.Count == 0; n++)
            WornStats.Call(s, gem switch { "ManaRemnantsPlayer" => "LeaveManaRemnant", "LifeRemnantsPlayer" => "LeaveLifeRemnant", _ => "LeaveScraps" },
                gem == "ScrapCollectorPlayer" ? (300, 200) : 0, 2.0);
        int left = s.Remnants.Count;
        client.Read(SkillsWestWorldPoe2.Run(s, 2, 2.1).Select(m => m.Message));
        Assert.Equal((ushort)kind, Assert.Single(client.Tasks).Key);
        Assert.Equal(s.Remnants.Order(), client.All.Order());
        client.Read(SkillsWestWorldPoe2.Run(s, 2.1, 20).Select(m => m.Message));
        Assert.Empty(s.Remnants);
        Assert.Empty(client.All);
        Assert.Equal((0, left), (client.Collected, client.Gone));
    }

    // No real client has been seen with Grim Feast's globe: it lies there, but nothing tells the client of it.
    [Fact]
    public void Grim_Feasts_remnant_stays_unshown_without_its_own_switch()
    {
        if (!Ready) return;
        var s = Warriors(20);
        (s.RemnantsShown, s.GrimFeastShown) = (true, false);
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, -20, 0), 2);
        Run(s, 2, 2.4);
        Dies(s, 2.4);
        var client = new RemnantClient(s.PlayerId);
        client.Read(SkillsWestWorldPoe2.Run(s, 2.4, 3.5).Select(m => m.Message));
        Assert.Empty(client.Tasks);
    }

    [Fact]
    public void Grim_Feasts_remnant_names_the_dead_minion_and_goes_to_the_player()
    {
        if (!Ready) return;
        var s = Warriors(20);
        s.RemnantsShown = s.GrimFeastShown = true;
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, -20, 0), 2);
        Run(s, 2, 2.4);
        uint minion = s.MinionsOf(Slot(0))[0];
        Dies(s, 2.4);
        var client = new RemnantClient(s.PlayerId);
        client.Read(SkillsWestWorldPoe2.Run(s, 2.4, 2.5).Select(m => m.Message));
        var (x, y, extra) = Assert.Single(client.Tasks[0x2467]);
        Assert.Equal(minion, extra);
        client.Read(SkillsWestWorldPoe2.Run(s, 2.5, 3.5).Select(m => m.Message));
        Assert.False(s.Rolling(3.5));                             // a roll holds the player's position
        Assert.Single(client.All);
        PutOnRemnant(s, x, y, 3.5);
        client.Read(SkillsWestWorldPoe2.Run(s, 3.5, 3.7).Select(m => m.Message));
        Assert.Empty(client.All);
        Assert.Equal((1, 0), (client.Collected, client.Gone));
    }

    // Many of several kinds at once, collected and run out in any order, the player's death among them.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_clients_lists_stay_in_step_with_the_servers(int seed)
    {
        if (!Ready) return;
        var random = new Random(seed);
        var s = Fight("ArmourBreakerPlayer", 1, "ManaRemnantsPlayer", 1, monsters: Still(300, 1_000_000));
        s.RemnantsShown = true;
        var client = new RemnantClient(s.PlayerId);
        double now = 2;
        int most = 0;
        for (int n = 0; n < 1500; n++, now += 1 / 30.0)
        {
            if (random.Next(3) == 0)
            {
                (int, int) cell = (200 + random.Next(-12, 13), 200 + random.Next(-12, 13));
                if (random.Next(2) == 0) s.LeaveInfusion(InfusionsPoe2.All[random.Next(5)], cell, 0, now);
                else s.LeaveRemnant(cell, random.NextDouble() * 5, 0, now, _ => [],
                    look: random.Next(3) switch { 0 => new(RemnantKindPoe2.Darkness), 1 => RemnantLookPoe2.Of(ChargeTypePoe2.Power), _ => default });
            }
            if (random.Next(20) == 0) PutOnRemnant(s, 200 + random.Next(-12, 13), 200 + random.Next(-12, 13), now);
            if (n == 1000) WornStats.Call(s, "ClearInfusions");
            client.Read(s.Tick(now));
            Assert.Equal(Drawn(s).Order(), client.All.Order());
            most = Math.Max(most, client.All.Count());
        }
        Assert.True(most > 10 && client.Collected > 20 && client.Gone > 20, $"{most} {client.Collected} {client.Gone}");
    }

    // The player's body is 4 cells: beside a monster of 5 it stands 9 or 10 cells from what lies under it.
    [Theory]
    [InlineData(5, 10, true)]
    [InlineData(5, 12, false)]
    [InlineData(0, 4, true)]
    [InlineData(0, 6, false)]
    public void A_remnant_under_a_living_monster_is_collected_from_its_edge(int size, int off, bool collected)
    {
        if (!Ready) return;
        const string Foe = "Metadata/Monsters/Test/Large";
        var s = Fight("ArmourBreakerPlayer", 1, "ManaRemnantsPlayer", 1, monsters: new Poe2Monster(Foe, 1736, 2, new MonsterObjectPoe2(300, 200, 1_000_000, MonsterObjectPoe2.BaseComponents),
            new Poe2Monsters.Variety(Foe, 1736, [.. MonsterObjectPoe2.BaseComponents], SecondarySize: size)));
        WornStats.Call(s, "LeaveManaRemnant", 0, 2.0);
        PutOnRemnant(s, 300 - off, 200, 2.0);
        s.Tick(2.1);
        Assert.Equal(collected ? 0 : 1, s.Remnants.Count);
    }

    // The server's remnants that have a look.
    static IEnumerable<(int X, int Y)> Drawn(InstanceSessionPoe2 s)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        foreach (object r in (System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_remnants", all)!.GetValue(s)!)
            if (((RemnantLookPoe2)r.GetType().GetProperty("Look", all)!.GetValue(r)!).Kind != RemnantKindPoe2.None)
                yield return ((int, int))r.GetType().GetProperty("Cell", all)!.GetValue(r)!;
    }

    static void PutOnRemnant(InstanceSessionPoe2 s, int x, int y, double now)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        object walk = s.GetType().GetField("Walk", all)?.GetValue(s) ?? s.GetType().GetProperty("Walk", all)!.GetValue(s)!;
        walk.GetType().GetMethods(all).First(m => m.Name == "Place" && m.GetParameters().Length == 3).Invoke(walk, [x, y, now]);
    }
}
