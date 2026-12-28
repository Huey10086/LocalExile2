using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The player's minion list (client 1.0.1's minion frames): <see cref="Client"/> reads and keeps it as the client does
/// (0x1425403c0, 0x142540740), and its number per skill has to be the server's after every frame.</summary>
public class MinionCountPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Zombie = "Metadata/Monsters/Zombies/PlayerSummoned/PlayerSummonedZombie_", Skeletons = "Metadata/Monsters/Skeletons/PlayerSummoned/",
        Hound = "Metadata/Monsters/Hellhound/HellhoundPlayerSummoned";

    static uint Slot(int slot) => InstanceGemsPoe2.GemSkillId(slot);

    sealed class Client
    {
        public readonly List<(uint Object, uint Skill, uint Type, uint Entry)> List = [];
        public readonly HashSet<uint> Objects = [];
        public int Updates;

        public int Count(uint skill) => List.Count(e => e.Skill == skill);

        public void Take(IEnumerable<byte[]> messages, uint player)
        {
            foreach (var m in messages)
            {
                if (m.Length < 14) continue;
                ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
                uint target = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2));
                if (id == InstanceProtocolPoe2.CreateObjectId) Objects.Add(target);
                // The header is 13 bytes, then the length in one byte or two, the component and its update.
                if (id != InstanceProgressionPoe2.ComponentUpdateId || target != player) continue;
                int at = (m[13] & 0x80) == 0 ? 14 : 15;
                // (Before 1.0 the same flag was the skills'.)
                if (m[at] != InstanceGemsPoe2.ActorComponent || m[at + 1] != (InstanceMinionListPoe2.HasMinions | InstanceGemsPoe2.ActorKeepsAim) || !Poe2Build.Is100) continue;
                Assert.Equal(m.Length - at, at == 14 ? m[13] : (m[13] & 0x3f) << 8 | m[14]);
                Read(m.AsSpan(at + 2));
            }
        }

        void Read(ReadOnlySpan<byte> b)
        {
            Updates++;
            Assert.Equal(0x7fffffffu, BinaryPrimitives.ReadUInt32LittleEndian(b));
            Assert.Equal(0x7fffffffu, BinaryPrimitives.ReadUInt32LittleEndian(b[4..]));
            int n = BinaryPrimitives.ReadUInt16LittleEndian(b[8..]);
            b = b[10..];
            Assert.True(n > 0);
            Assert.Equal(n * 20, b.Length);
            for (; b.Length > 0; b = b[20..])
            {
                uint obj = BinaryPrimitives.ReadUInt32LittleEndian(b), skill = BinaryPrimitives.ReadUInt32LittleEndian(b[4..]),
                    type = BinaryPrimitives.ReadUInt32LittleEndian(b[10..]), entry = BinaryPrimitives.ReadUInt32LittleEndian(b[15..]);
                Assert.True(type < InstanceMinionListPoe2.TypeCount);
                Assert.Equal(0, b[8] | b[9] | b[14]);
                Assert.NotEqual(0u, entry);
                if (b[19] == InstanceMinionListPoe2.Remove) Assert.Equal(1, List.RemoveAll(e => e.Entry == entry));
                else
                {
                    Assert.Equal(InstanceMinionListPoe2.Add, b[19]);
                    Assert.Contains(obj, Objects);                                      // created before it is listed
                    Assert.DoesNotContain(List, e => e.Entry == entry);
                    List.Add((obj, skill, type, entry));
                }
            }
        }
    }

    static Poe2Monster Monster(string id, ushort row, int x, uint life, int damage = 5, int y = 200, byte level = 2)
    {
        var variety = new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 6,
            MovementSpeed: 30, MaxAgroRange: 40);
        return new(id, row, level, new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents, Skills: [new(ActorSkillsPoe2.FirstSkillId, 21391, 26777)]),
            variety, null, new Poe2Monsters.Attack(damage, damage, 1000, 6, 21391, 26777));
    }

    static Poe2Gems.Gem Gem(int row, string effect, Poe2Gems.Combat combat) => new($"Metadata/Items/Gem/{effect}", row, effect, (uint)row, row, row, 3,
        Poe2Gems.SkillKind, 1, 0, 0, 100, new Poe2Gems.Effect(row, effect, (uint)row, effect, effect, Minion: true), [new Poe2Gems.Level(1, 1, [1], combat)]);

    static Poe2Gems.Gem Unearth(int limit = 8, int ms = 15000) => Gem(332, "UnearthPlayer", new(0, 0, [], MinionLevel: 2, MinionLimit: limit, DurationMs: ms));
    static readonly Poe2Gems.Gem RaiseZombie = Gem(494, "RaiseZombiePlayer", new(0, 0, [], MinionLevel: 3, MinionLimit: 2, DurationMs: 20000));
    static readonly Poe2Gems.Gem Warriors = Gem(4289, "SummonSkeletalWarriorsPlayer", new Poe2Gems.Combat(0, 0, [], MinionLevel: 2)
        { Stats = new Dictionary<string, int> { ["minion_base_resummon_time_ms"] = 2000, ["skill_desired_initial_amount"] = 2 } });
    static readonly Poe2Gems.Gem SummonHound = Gem(4451, "SummonInfernalHoundPlayer", new(0, 0, [], MinionLevel: 2));

    static Poe2Monster Corpse(int x) => Monster("Metadata/Monsters/Zombies/Corpse", 1736, x, 0);
    static readonly Poe2Monster Far = Monster("Metadata/Monsters/Zombies/Live", 1735, 380, 30);

    static InstanceSessionPoe2 Session(Poe2Gems.Gem[] socketed, Poe2Monster[] monsters, out Client client, uint life = 5000)
    {
        var table = new Poe2Gems(socketed, []);
        int[] gems = [.. socketed.Select((g, slot) => Poe2Gems.Encode(g.Row, 1, slot))];
        var session = new InstanceSessionPoe2(
            new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: life, Mana: 200, Skills: [.. InstanceGemsPoe2.Skills(table, gems)]),
            monsters: monsters, gems: gems, gemTable: table, minionAt: level => Monster(Poe2Monsters.UnearthMinion, 1706, 0, 40, level: level), random: new Random(1))
        {
            MinionOf = (variety, level) => Monster(variety, 1653, 0, 40, level: level),
        };
        client = new();
        client.Take(session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds), session.PlayerId);
        return session;
    }

    static List<byte[]> Cast(InstanceSessionPoe2 s, double now, int dx, int slot = 0) =>
        [.. s.Handle(Convert.FromHexString("01A500" + Slot(slot).ToString("X8") + "0400FF00" + dx.ToString("X8") + "00000000"), now),
            .. s.Handle(InstanceCombatPoe2Tests.Release, now)];

    // Runs the frames: the client's list is the server's minions, at most one frame late (a monster's hit and a resummon come
    // after the minions' own work of the frame).
    static void Run(InstanceSessionPoe2 s, Client c, double from, double to)
    {
        for (double t = from; t <= to; t += 0.033)
        {
            var before = s.MinionIds.Order().ToList();
            c.Take(s.Tick(t), s.PlayerId);
            var listed = c.List.Select(e => e.Object).Order().ToList();
            if (!listed.SequenceEqual(before)) Assert.Equal(s.MinionIds.Order(), listed);
        }
    }

    [Fact]
    public void The_update_is_what_client_1_0_1_reads()
    {
        // The object header, compact length 0x34 (component, flags, two values, count, 2 × 20), Actor, the list's flag with the one that keeps the aim; the
        // two "none", 2 changes; the object, skill 0x115, 0, MinionType 72, 0, the entry and what it does. Little-endian.
        Assert.Equal("02F9" + "00010203" + "00000000" + "00" + "0000" + "34" + "09" + "0A" + "FFFFFF7F" + "FFFFFF7F" + "0200"
            + "44332211" + "15010000" + "0000" + "48000000" + "00" + "44332211" + "01"
            + "45332211" + "15010000" + "0000" + "48000000" + "00" + "45332211" + "00",
            Convert.ToHexString(InstanceMinionListPoe2.Update(0x10203, [new(0x11223344, 0x115, 72, Removed: true), new(0x11223345, 0x115, 72)])));
    }

    [Fact]
    public void Every_minion_skill_has_its_MinionType_row()
    {
        Assert.Equal(72u, InstanceMinionListPoe2.TypeOf(Poe2Monsters.UnearthMinion));
        Assert.Equal(7u, InstanceMinionListPoe2.TypeOf(Zombie));
        Assert.Equal(9u, InstanceMinionListPoe2.TypeOf(Skeletons + "SkeletonClericPlayerSummoned_"));
        Assert.Equal(59u, InstanceMinionListPoe2.TypeOf(Hound));
        Assert.Equal(19u, InstanceMinionListPoe2.TypeOf(Poe2SkillKinds.RagingSpirit));
        Assert.Null(InstanceMinionListPoe2.TypeOf("Metadata/Monsters/Zombies/Live"));
        // Their skills name no row: they stay out of the list.
        string[] unnamed = [Poe2SkillKinds.Of("SpiritsOfSoleraiPlayer")!.Variety!, Poe2SkillKinds.Of("RavenousSwarmPlayer")!.Variety!];
        Assert.All(unnamed, v => Assert.Null(InstanceMinionListPoe2.TypeOf(v)));
        Assert.All(Poe2SkillKinds.Varieties.Except(unnamed), v => Assert.InRange(InstanceMinionListPoe2.TypeOf(v) ?? uint.MaxValue, 1u, InstanceMinionListPoe2.TypeCount - 1u));
    }

    [Fact]
    public void Unearths_raise_and_the_end_of_its_minions_time_are_counted()
    {
        var s = Session([Unearth(ms: 3000)], [Corpse(208), Corpse(210), Corpse(212), Far], out var c);
        c.Take(Cast(s, 0, 10), s.PlayerId);
        Assert.Equal(0, c.Count(Slot(0)));
        if (!Poe2Build.Is101)        // nothing is sent to the clients before 1.0.1
        {
            for (double t = 0.033; t < 5; t += 0.033) c.Take(s.Tick(t), s.PlayerId);
            Assert.Equal(0, c.Updates);
            return;
        }
        Run(s, c, 0.033, 2);
        Assert.Equal(3, c.Count(Slot(0)));
        Assert.All(c.List, e => Assert.Equal(72u, e.Type));
        Assert.Equal(1, c.Updates);                                                        // only what changes is sent
        Run(s, c, 2.033, 5);
        Assert.Empty(s.MinionIds);
        Assert.Empty(c.List);
        Assert.Equal(2, c.Updates);
    }

    [Fact]
    public void The_limit_replaces_the_oldest_and_the_number_stays()
    {
        if (!Poe2Build.Is101) return;
        var s = Session([Unearth(limit: 2)], [Corpse(212), Corpse(214), Corpse(186), Far], out var c);
        c.Take(Cast(s, 0, 10), s.PlayerId);
        Run(s, c, 0.033, 2);
        uint[] first = [.. c.List.Select(e => e.Object)];
        Assert.Equal(2, first.Length);
        c.Take(Cast(s, 2, -10), s.PlayerId);
        Run(s, c, 2.033, 4);
        Assert.Equal(2, c.Count(Slot(0)));
        Assert.Equal(first[1], c.List[0].Object);                                          // the oldest gone, the new one last
        Assert.DoesNotContain(c.List[1].Object, first);
    }

    [Fact]
    public void A_killed_minion_is_no_longer_counted()
    {
        if (!Poe2Build.Is101) return;
        var s = Session([Unearth()], [Corpse(210), Corpse(212), Monster("Metadata/Monsters/Zombies/Live", 1735, 235, 100_000, damage: 25)], out var c);
        c.Take(Cast(s, 0, 10), s.PlayerId);
        Run(s, c, 0.033, 1);
        Assert.Equal(2, c.Count(Slot(0)));
        var seen = new HashSet<int>();
        for (double t = 1; t < 14; t += 0.1)
        {
            Run(s, c, t, t + 0.08);
            seen.Add(c.Count(Slot(0)));
        }
        Assert.Equal([0, 1, 2], seen.Order());                                             // both killed before their 15 s
    }

    [Fact]
    public void The_players_death_ends_the_count()
    {
        if (!Poe2Build.Is101) return;
        var s = Session([Unearth()], [Corpse(210), Monster("Metadata/Monsters/Zombies/Live", 1735, 203, 100_000, damage: 25)], out var c, life: 1);
        c.Take(Cast(s, 0, 10), s.PlayerId);
        bool listed = false;
        for (double t = 0.033; t < 14 && s.PlayerLife > 0; t += 0.033) { c.Take(s.Tick(t), s.PlayerId); listed |= c.List.Count > 0; }
        Assert.True(listed && s.PlayerLife <= 0);
        c.Take(s.Tick(14.1), s.PlayerId);
        Assert.Empty(c.List);
    }

    [Fact]
    public void Each_skill_is_counted_apart_and_persistent_minions_return_to_the_count()
    {
        if (!Poe2Build.Is101) return;
        var s = Session([Unearth(limit: 1), RaiseZombie, Warriors, SummonHound], [Corpse(210), Corpse(212), Corpse(188), Far], out var c);
        Run(s, c, 0.033, 1);
        Assert.Equal([0, 0, 2, 1], Enumerable.Range(0, 4).Select(i => c.Count(Slot(i))));
        c.Take(Cast(s, 1, -10, slot: 1), s.PlayerId);
        Run(s, c, 1.033, 3);
        c.Take(Cast(s, 3, 10), s.PlayerId);
        Run(s, c, 3.033, 5);
        Assert.Equal([1, 1, 2, 1], Enumerable.Range(0, 4).Select(i => c.Count(Slot(i))));
        Assert.Equal([72u, 7u, 9u, 59u], Enumerable.Range(0, 4).Select(i => c.List.First(e => e.Skill == Slot(i)).Type));

        // The next area is a new session, its client list empty: the persistent minions are listed again, under new objects.
        var next = Session([Unearth(limit: 1), RaiseZombie, Warriors, SummonHound], [Far], out var after);
        Assert.Empty(after.List);
        Run(next, after, 0.033, 1);
        Assert.Equal([0, 0, 2, 1], Enumerable.Range(0, 4).Select(i => after.Count(Slot(i))));
    }

    [Fact]
    public void A_persistent_minion_killed_leaves_the_count_until_it_is_back()
    {
        if (!Poe2Build.Is101) return;
        var s = Session([Warriors], [Monster("Metadata/Monsters/Zombies/Live", 1735, 208, 100_000, damage: 50)], out var c);
        var seen = new List<int>();
        for (double t = 0.033; t < 14; t += 0.1)
        {
            Run(s, c, t, t + 0.08);
            if (seen.Count == 0 || seen[^1] != c.Count(Slot(0))) seen.Add(c.Count(Slot(0)));
        }
        int down = seen.FindIndex(n => n == 2);
        Assert.True(down >= 0);
        int fewer = seen.FindIndex(down, n => n < 2);
        Assert.True(fewer > 0 && seen.Skip(fewer).Zip(seen.Skip(fewer + 1)).Any(p => p.Second > p.First), string.Join(' ', seen));
    }
}

/// <summary>How many minions of a persistent gem the player keeps out: the number the skill panel's plus and minus send
/// (C→S 0x67, one byte per weapon set).</summary>
public class MinionDesiredNumberPoe2Tests
{
    const string Snipers = "SummonSkeletalSnipersPlayer";

    // The client's message for one skill, a number for each weapon set.
    static byte[] Want(int first, int second, int third = 0) =>
        Convert.FromHexString($"006700{Slot():X8}000000000000000007{first:X2}{second:X2}{third:X2}" + new string('0', 96));

    static InstanceSessionPoe2 Witch(string effect, int level, int spirit)
    {
        var s = Fight(effect, level, [Still(400, 400)], CharacterClass.Witch, [], []);
        s.BonusSpirit += spirit - s.SpiritMaximum;
        Run(s, 0.1, 3);
        return s;
    }

    static int Each(string effect, int level) => Gem(effect).At(level)!.Combat!.Reservation;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_chosen_number_rises_and_each_reserves(int level)
    {
        if (!Ready) return;
        int each = Each(Snipers, level);
        var s = Witch(Snipers, level, 5 * each);
        Assert.Equal((1, each), (s.MinionIds.Count, s.SpiritReserved));
        s.Handle(Want(4, 4), 3);
        Assert.Equal(4 * each, s.SpiritReserved);
        Run(s, 3, 8);
        Assert.Equal(4, s.MinionIds.Count);
        s.Handle(Want(2, 2), 8);
        Assert.Equal((2, 2 * each), (s.MinionIds.Count, s.SpiritReserved));
        Run(s, 8, 20);
        Assert.Equal(2, s.MinionIds.Count);                                // those sent away do not come back
        s.Handle(Want(0, 0), 20);
        Assert.Equal((0, 0), (s.MinionIds.Count, s.SpiritReserved));
    }

    // The panel's "not enough Spirit to summon desired amount": as many as fit, the rest when there is Spirit for them.
    [Fact]
    public void As_many_as_the_spirit_is_enough_for()
    {
        if (!Ready) return;
        int each = Each(Snipers, 20);
        var s = Witch(Snipers, 20, 2 * each + 1);
        s.Handle(Want(5, 5), 3);
        Run(s, 3, 8);
        Assert.Equal((2, 2 * each), (s.MinionIds.Count, s.SpiritReserved));
        s.BonusSpirit += 2 * each;
        Run(s, 8, 14);
        Assert.Equal((4, 4 * each), (s.MinionIds.Count, s.SpiritReserved));
        s.BonusSpirit -= 3 * each;
        Run(s, 14, 16);
        Assert.Equal((1, each), (s.MinionIds.Count, s.SpiritReserved));
    }

    // Skeletal Warriors start with two (skill_desired_initial_amount).
    [Fact]
    public void A_skill_starts_with_its_own_number()
    {
        if (!Ready) return;
        var s = Witch("SummonSkeletalWarriorsPlayer", 1, 1000);
        Assert.Equal(2, s.MinionIds.Count);
        s.Handle(Want(1, 1), 3);
        Assert.Single(s.MinionIds);
    }

    // The number of each weapon set is saved with the switches; a save without numbers keeps the skill's own.
    [Fact]
    public void The_number_is_saved_for_each_weapon_set()
    {
        if (!Ready) return;
        var s = Witch(Snipers, 20, 1000);
        Assert.Equal([7], Saved(s));
        s.Handle(Want(3, 6, 1), 3);
        int[] saved = Saved(s);
        Assert.Equal([7 | 3 << 16 | 6 << 21 | 1 << 26], saved);

        int Out(int[] switches)
        {
            var again = Fight(Snipers, 20, [Still(400, 400)], CharacterClass.Witch, [], []);
            again.BonusSpirit = 1000;
            typeof(InstanceSessionPoe2).GetProperty(nameof(InstanceSessionPoe2.SkillSwitches))!.SetValue(again, switches);
            Assert.Equal(switches, Saved(again));
            Run(again, 0.1, 6);
            Assert.Equal(switches, Saved(again));
            return again.MinionIds.Count;
        }
        Assert.Equal(3, Out(saved));
        Assert.Equal(1, Out([7]));
        Assert.Equal(0, Out([0]));
    }

    // A Rattling Sceptre's 100 Spirit, a Sniper gem of level 1 (90) and an Arsonist gem of level 3 (50): the Arsonist that found no
    // room was never switched on (the client sends no switch without the Spirit), so taking the Sniper out does not bring it. The
    // player's switch does. Alone from the start it comes by itself.
    [Fact]
    public void A_minion_gem_that_found_no_room_waits_for_the_players_switch()
    {
        if (!Ready) return;
        const string arsonists = "SummonSkeletalArsonistsPlayer";
        var alone = Witch(arsonists, 3, 100);
        Assert.Equal((1, 50), (alone.MinionIds.Count, alone.SpiritReserved));

        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch,
            [new SavedGem(Gem(Snipers).Hash, 1, 0), new SavedGem(Gem(arsonists).Hash, 3, 1)], [Still(400, 400)]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.BonusSpirit += 100 - s.SpiritMaximum;
        Run(s, 0.1, 3);
        Assert.Equal([Slot(0)], s.ActivePersistent);
        WornStats.Call(s, "LeaveSlot", (byte)0);
        Run(s, 3, 10);
        Assert.Empty(s.MinionIds);
        s.Handle(Convert.FromHexString($"006700{Slot(1):X8}000000000000000007010101" + new string('0', 96)), 10);
        Run(s, 10, 13);
        Assert.Equal([Slot(1)], s.ActivePersistent);
        Assert.Equal((1, 50), (s.MinionIds.Count, s.SpiritReserved));
    }

    static int[] Saved(InstanceSessionPoe2 s) => (int[])WornStats.Call(s, "CurrentSwitches")!;
}
