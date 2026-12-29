using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Monsters imprisoned in essences: what an area draws, the three clicks, the essence and its flag
/// (poe2-items-crafting.md, "Essence prisons"). On the real tables; without them a test checks nothing.</summary>
[Collection(SharedState.Name)]
public sealed class EssencePrisonPoe2Tests
{
    static readonly bool Ready = PresetWorldPoe2.Ready && File.Exists(PresetWorldPoe2.Table("essence-prisons.json"));
    static readonly Lazy<Poe2EssencePrisons.Table> Table = new(() => Poe2EssencePrisons.Load(PresetWorldPoe2.Table("essence-prisons.json")));
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() => Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json")));
    static readonly Lazy<IReadOnlyList<Poe2Monsters.LevelStats>> Levels = new(() => Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json")));
    static readonly Lazy<Poe2MonsterRarity.Table> Mods = new(() => Poe2MonsterRarity.Load(PresetWorldPoe2.Table("monster-mods.json")));

    const string Flag = "G2_10_2_EssenceReward_PickedUp";
    static readonly Poe2EssencePrisons.RoomPlace Room = Poe2EssencePrisons.Rooms.Single(r => r.Flag == Flag);

    static IReadOnlyList<Poe2EssencePrisons.Placed> OfRoom() => Poe2EssencePrisons.InArea(Table.Value, "-", 18, (_, _) => true, 0, 0,
        [new(Room.Object, null, null, 230, 200, 0)], [], [], new Random(1));

    static InstanceSessionPoe2 World(IReadOnlyList<Poe2EssencePrisons.Placed> prisons, HashSet<int> emptied, params string[] flags) => World(prisons, emptied, 0, out _, flags);

    static InstanceSessionPoe2 World(IReadOnlyList<Poe2EssencePrisons.Placed> prisons, HashSet<int> emptied, ushort varietyHash, out IReadOnlyList<byte[]> entered, params string[] flags)
    {
        var pack = Varieties.Value.Values.Where(v => MonsterObjectPoe2.CanSerialize(v.Components) && v.AttackEffect >= 0).OrderBy(v => v.Id, StringComparer.Ordinal).First().Id;
        var made = Enumerable.Range(0, 4).SelectMany(n => Poe2Monsters.InArea([new(pack, null, null, 238 + 2 * n, 206, 0)], Varieties.Value, 18, Levels.Value, []))
            .Select(m => m with { Dormant = true, EssencePrison = 0, VarietyHash = varietyHash }).ToList();
        var row = Poe2Classes.Of(CharacterClass.Warrior);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(225, 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(row, null)), random: new Random(3),
            monsters: Poe2MonsterRarity.Apply(Mods.Value, made, _ => 0, [MonsterRarity.Rare], new Random(2)), itemTypes: PresetWorldPoe2.Items, gemTable: PresetWorldPoe2.Gems,
            mods: PresetWorldPoe2.Mods, questFlags: flags, levelStarts: [.. Enumerable.Range(0, 100).Select(l => (uint)l * 40_000_000)],
            serverObjects: [.. prisons.SelectMany(p => Poe2EssencePrisons.SmallOf(Table.Value, p, emptied.Contains(p.Number)).Prepend(Poe2EssencePrisons.ObjectOf(Table.Value, p, emptied.Contains(p.Number))!))])
        { EssencePrisons = prisons, OnPrisonEmptied = n => emptied.Add(n) };
        entered = [.. s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds)];
        return s;
    }

    static byte[] Click(uint id, int x, int y) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + x.ToString("X8") + y.ToString("X8"));

    static List<byte[]> Run(InstanceSessionPoe2 s, ref double now, double seconds)
    {
        List<byte[]> sent = [];
        for (double end = now + seconds; now < end; now += 0.05) sent.AddRange(s.Tick(now));
        return sent;
    }

    static int Awake(InstanceSessionPoe2 s) => Enumerable.Range(0, 4).Count(i => !s.IsDormant(i) && s.MonsterLife(i) > 0);

    static List<uint> Essences(InstanceSessionPoe2 s) =>
        [.. s.GroundItems.Where(i => i.Value.Item.TypeHash == PresetWorldPoe2.Items[Room.Essence!].Hash).Select(i => i.Key)];

    [Fact]
    public void An_area_draws_its_essences_by_the_clients_levels_and_weights()
    {
        if (!Ready) return;
        Assert.Null(Poe2EssencePrisons.Draw(Table.Value, 11, new Random(1)));
        foreach (int level in new[] { 12, 40, 72, 80 })
        {
            var open = Table.Value.Essences.Where(e => e.WeightAt(level) > 0).ToList();
            Assert.Equal(level >= 72 ? 3 : level >= 40 ? 1 : 0, open.Max(e => e.Tier));
            double total = open.Sum(e => e.WeightAt(level));
            var random = new Random(level);
            foreach (var g in Enumerable.Range(0, 20000).Select(_ => Poe2EssencePrisons.Draw(Table.Value, level, random)!).GroupBy(e => e))
            {
                double expected = 20000 * g.Key.WeightAt(level) / total;
                Assert.InRange(g.Count(), expected - 5 * Math.Sqrt(expected) - 1, expected + 5 * Math.Sqrt(expected) + 1);
            }
        }
        var perfect = Table.Value.Essences.Single(e => e.Type.EndsWith("CurrencyPerfectEssenceLife", StringComparison.Ordinal));
        Assert.Equal((0, 25, 25, 38), (perfect.WeightAt(71), perfect.WeightAt(72), perfect.WeightAt(76), perfect.WeightAt(77)));
    }

    [Fact]
    public void An_area_has_one_by_its_chance()
    {
        if (!Ready) return;
        Assert.Equal((13, 10), (Table.Value.Areas["G2_1"].Chance, Table.Value.Areas["G2_1"].Repeat));
        int with = Enumerable.Range(0, 2000).Count(n => Poe2EssencePrisons.InArea(Table.Value, "G2_1", 16, (_, _) => true, 500, 500, [], [(100, 100)], [], new Random(n)).Count > 0);
        double expected = 2000 * 0.13;
        Assert.InRange(with, expected - 5 * Math.Sqrt(expected), expected + 5 * Math.Sqrt(expected));
        Assert.False(Table.Value.Areas.ContainsKey("G1_1"));
    }

    [Fact]
    public void The_crystal_is_created_with_its_essences_by_their_hash()
    {
        // The client's reader 0x141914fd0: corrupted, the variety, the essences, the monster's id.
        Assert.Equal("01" + "3412" + "02" + "EEAE435E" + "07000000" + "02010000",
            Convert.ToHexString(new MonolithPart([0x5E43AEEE, 7], Corrupted: true, 0x1234, 0x102).Data()));
        Assert.Equal("00" + "0000" + "00" + "00000000", Convert.ToHexString(new MonolithPart([]).Data()));
        if (!Ready) return;
        var prison = OfRoom().Single();
        var s = World([prison], []);
        Assert.NotNull(s.ServerObject(0).State("num_essences"));
        Assert.Equal(1, s.ServerObject(0).State("num_essences"));
        Assert.Equal(0, s.ServerObject(0).State("has_greater"));
        string part = "00" + "0000" + "01" + Convert.ToHexString(BitConverter.GetBytes(prison.Essences.Single().Hash)) + "00000000";
        Assert.EndsWith(part + "00", Convert.ToHexString(s.ServerObject(0).Blob()));      // BaseEvents and Functions have no data; then the tasks
    }

    [Fact]
    public void The_third_click_frees_the_monster_and_its_death_gives_the_essence_once()
    {
        if (!Ready) return;
        var prisons = OfRoom();
        HashSet<int> emptied = [];
        var s = World(prisons, emptied);
        double now = 0;
        for (int click = 1; click <= 3; click++)
        {
            Assert.Equal(0, Awake(s));
            Assert.Equal(click, s.ServerObject(0).TransitionState);
            s.Handle(Click(s.ServerObjectId(0), 230, 200), now);
            Run(s, ref now, 1.5);
        }
        Assert.Equal(4, s.ServerObject(0).TransitionState);
        Assert.Equal(4, Awake(s));
        Assert.Empty(Essences(s));
        Assert.Empty(emptied);
        s.Arrange("killall", now);
        Run(s, ref now, 1);
        uint essence = Assert.Single(Essences(s));
        Assert.Equal([0], emptied);
        Assert.DoesNotContain(Flag, s.QuestFlags);
        var at = s.GroundItems[essence];
        s.Handle(Click(essence, at.GridX, at.GridY), now);
        Run(s, ref now, 5);
        Assert.Empty(Essences(s));
        Assert.Contains(Flag, s.QuestFlags);

        // Another visit: broken for one who left the essence behind, not there for one who took it.
        Assert.Equal(4, World(prisons, emptied).ServerObject(0).TransitionState);
        Assert.False(World(prisons, [], Flag).ServerObject(0).Present(new HashSet<string> { Flag }));
    }

    [Fact]
    public void The_rare_monster_stands_in_the_crystal_for_its_label_and_is_let_go_in_place()
    {
        if (!Ready) return;
        static bool Created(byte[] m, uint id) => (m[0] << 8 | m[1]) == InstanceProtocolPoe2.CreateObjectId && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == id;
        bool was = Poe2EssencePrisons.NamesEnabled;
        try
        {
            // Off, or on without the variety's hash (the client takes the name for given): nothing of it is sent.
            foreach (var (on, hash) in new[] { (false, (ushort)0x1234), (true, (ushort)0) })
            {
                Poe2EssencePrisons.NamesEnabled = on;
                var plain = World(OfRoom(), [], hash, out var without);
                Assert.DoesNotContain(without, m => Enumerable.Range(0, 4).Any(k => Created(m, plain.MonsterId(k))));
                Assert.Equal((0, 0u), (plain.ServerObject(0).Monolith!.Variety, plain.ServerObject(0).Monolith!.MonsterId));
            }

            Poe2EssencePrisons.NamesEnabled = true;
            var s = World(OfRoom(), [], 0x1234, out var entered);
            int rare = Enumerable.Range(0, 4).Single(k => entered.Any(m => Created(m, s.MonsterId(k))));
            uint id = s.MonsterId(rare), crystal = s.ServerObjectId(0);
            var sent = entered.ToList();
            int monster = sent.FindIndex(m => Created(m, id)), stone = sent.FindIndex(m => Created(m, crystal));
            byte[] link = InstanceGealPoe2.SetValues(crystal, ("monster", InstanceGealPoe2.Value.Object(id)));
            int linked = sent.FindIndex(m => AtFramesEndPoe2.Same(m, link));
            Assert.True(monster < stone && stone < linked, $"{monster} {stone} {linked}");
            Assert.Equal((0x1234, id), (s.ServerObject(0).Monolith!.Variety, s.ServerObject(0).Monolith!.MonsterId));
            Assert.Contains(Convert.ToHexString(s.ServerObject(0).Monolith!.Data()), Convert.ToHexString(sent[stone]));
            var o = s.CurrentObject(rare);
            Assert.Equal(MonsterRarity.Rare, o.Rarity);
            Assert.EndsWith(Convert.ToHexString((o with { GridX = 230, GridY = 200, ExtraStats = [.. o.ExtraStats, (0x365, 1), (0x126fu, 1)] }).Blob()), Convert.ToHexString(sent[monster]));
            Assert.True(s.IsDormant(rare));

            double now = 0;
            List<byte[]> later = [];
            for (int click = 0; click < 3; click++)
            {
                Assert.True(s.IsDormant(rare));
                later.AddRange(s.Handle(Click(crystal, 230, 200), now));
                later.AddRange(Run(s, ref now, 1.5));
            }
            Assert.Equal(4, Awake(s));
            Assert.DoesNotContain(later, m => Created(m, id));
            Assert.Contains(later, m => m.SequenceEqual(InstanceCombatPoe2.StatsUpdate(id, [(0x365, 0), (0x126fu, 0)])));
            Assert.All(Enumerable.Range(0, 4).Where(k => k != rare), k => Assert.Single(later, m => Created(m, s.MonsterId(k))));
        }
        finally { Poe2EssencePrisons.NamesEnabled = was; }
    }

    // Recorded on the official server, 28 Dec, 1.0.1, once (a Lesser Essence of Ice): the helper in the breaking's frame, its trigger 3.41 s later, two orbs 40 to 45
    // cells round it half a second apart, thirty shots out of the first 0.86 s after it came; all over with the rare's death, but the orbs.
    [Fact]
    public void A_cold_essence_brings_its_helper_with_orbs_and_a_nova()
    {
        if (!Ready) return;
        var kits = Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json"));
        var helper = Assert.Single(Poe2ModHelper.OfEssences(["MonsterLesserEssenceModCold1"], 12, Varieties.Value, kits));
        Assert.Empty(Poe2ModHelper.OfEssences(["MonsterLesserEssenceModFire1"], 12, Varieties.Value, kits));
        var pack = Varieties.Value.Values.Where(v => MonsterObjectPoe2.CanSerialize(v.Components) && v.AttackEffect >= 0).OrderBy(v => v.Id, StringComparer.Ordinal).First().Id;
        var rare = Poe2MonsterRarity.Apply(Mods.Value, [.. Poe2Monsters.InArea([new(pack, null, null, 230, 200, 0)], Varieties.Value, 12, Levels.Value, [])], _ => 0, [MonsterRarity.Rare], new Random(2))
            .Select(m => m with { Dormant = true, EssencePrison = 0, Helpers = [helper], Object = m.Object with { Life = 1_000_000 } }).ToList();
        var prisons = OfRoom();
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(225, 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior), null)), random: new Random(3),
            monsters: rare, serverObjects: [Poe2EssencePrisons.ObjectOf(Table.Value, prisons[0], false)!]) { EssencePrisons = prisons };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        double now = 0;
        for (int click = 0; click < 2; click++) { s.Handle(Click(s.ServerObjectId(0), 230, 200), now); Run(s, ref now, 1.5); }
        static uint Id(byte[] m) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2));
        static int Code(byte[] m) => m[0] << 8 | m[1];
        static uint TypeOf(byte[] m) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13));
        uint ghost = InstanceEntities.ObjectTypeHash(helper.Monster.TypePath), orb = InstanceEntities.ObjectTypeHash(helper.Orbs!.Orb.Type);
        double broke = now;
        List<(double At, byte[] M)> all = [.. s.Handle(Click(s.ServerObjectId(0), 230, 200), now).Select(m => (0.0, m))];
        for (; now < broke + 6.3; now += InstanceSessionPoe2.FrameMs / 1000.0) all.AddRange(s.Tick(now).Select(m => (now - broke, m)));
        var came = Assert.Single(all, x => Code(x.M) == InstanceProtocolPoe2.CreateObjectId && TypeOf(x.M) == ghost);
        var woke = all.First(x => Code(x.M) == InstanceProtocolPoe2.CreateObjectId && Id(x.M) == s.MonsterId(0));
        Assert.Equal(woke.At, came.At);
        uint id = Id(came.M);
        Assert.InRange(all.Count(x => Code(x.M) == InstanceMovementPoe2.TeleportId && Id(x.M) == id), 150, 195);       // every frame
        var acts = all.Where(x => Code(x.M) == InstanceSkillsPoe2.TriggeredActionId && Id(x.M) == id).ToList();
        uint Skill(byte[] m) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13));
        Assert.Equal([helper.Orbs.TriggerId, helper.Orbs.SpawnId, helper.Orbs.SpawnId, helper.Orbs.NovaId, helper.Orbs.NovaId], acts.Select(x => Skill(x.M)));
        double[] times = [3.41, 3.44, 3.94, 4.30, 4.80];
        Assert.All(acts.Zip(times), x => Assert.InRange(x.First.At - came.At, x.Second - 0.05, x.Second + 0.08));
        var orbs = all.Where(x => Code(x.M) == InstanceProtocolPoe2.CreateObjectId && TypeOf(x.M) == orb).ToList();
        Assert.Equal(2, orbs.Count);
        Assert.True(orbs.All(x => x.M.Length - 18 == 50 - 11), string.Join(" ", orbs.Select(x => Convert.ToHexString(x.M))));       // recorded: 50 bytes; 11 are taken for a script variable's
        Assert.Equal(2, all.Count(x => Code(x.M) == ChestObjectPoe2.ClipId && Id(x.M) == Id(orbs[0].M) && x.M[13] == 0));

        // The rare's death takes the helper with it.
        s.Arrange("killall", now);
        Run(s, ref now, 1);
        Assert.Equal(0, s.ModHelperCount);
    }

    // Recorded on the official server, 28 Dec, 1.0.1, once: the small crystal's creation has 50 bytes; ours has 39, as the 11 bytes of the
    // script variable "monster" (in the recording part of the creation, seen in the big one's bytes) go out here in a message of their own.
    // Its monster stands in it, and each click cracks it on the same tick as the big one, until all are free where they stood.
    [Fact]
    public void The_small_crystals_hold_the_others_and_crack_with_the_big_one()
    {
        if (!Ready || !Table.Value.Objects.ContainsKey(Poe2EssencePrisons.SmallPath)) return;
        var stood = Enumerable.Range(0, 4).Select(n => (238 + 2 * n, 206)).ToList();
        var s = World([.. OfRoom().Select(p => p with { Small = stood })], [], 0x1234, out var entered);
        var small = Enumerable.Range(1, 4).ToList();
        Assert.All(small, i => Assert.Equal(Poe2EssencePrisons.SmallPath, s.ServerObject(i).TypePath));
        Assert.All(small, i => Assert.Equal(50 - 11, s.ServerObject(i).Blob().Length));
        // The rare one's own cell has a crystal here too, without a monster: the Gateway makes none there.
        var held = small.Where(i => s.ServerObject(i).Monolith!.MonsterId != 0).ToList();
        Assert.Equal(3, held.Count);
        Assert.Equal(4, Enumerable.Range(0, 4).Count(k => entered.Any(m => (m[0] << 8 | m[1]) == InstanceProtocolPoe2.CreateObjectId
            && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(k))));
        double now = 0;
        for (int stage = 2; stage <= 4; stage++)
        {
            Assert.Equal(0, Awake(s));
            s.Handle(Click(s.ServerObjectId(0), 230, 200), now);
            Run(s, ref now, 1.5);
            Assert.All(small.Append(0), i => Assert.Equal(stage, s.ServerObject(i).TransitionState));
        }
        Assert.Equal(4, Awake(s));
    }

    [Fact]
    public void A_prison_left_before_its_monster_died_is_whole_again()
    {
        if (!Ready) return;
        HashSet<int> emptied = [];
        var s = World(OfRoom(), emptied);
        double now = 0;
        for (int click = 0; click < 3; click++) { s.Handle(Click(s.ServerObjectId(0), 230, 200), now); Run(s, ref now, 1.5); }
        Assert.Equal(4, Awake(s));
        var again = World(OfRoom(), emptied);
        Assert.Equal(1, again.ServerObject(0).TransitionState);
        Assert.Equal(0, Awake(again));
    }
}
