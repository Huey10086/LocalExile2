using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Shrines: what an area draws, the click, the effect and its end, the Omen of Answered Prayers
/// (poe2-items-crafting.md, "Shrines"). On the real tables; without them a test checks nothing.</summary>
[Collection(SharedState.Name)]
public sealed class ShrinePoe2Tests
{
    static readonly bool Ready = PresetWorldPoe2.Ready && File.Exists(PresetWorldPoe2.Table("shrines.json"));
    static readonly Lazy<Poe2Shrines.Table> Table = new(() => Poe2Shrines.Load(PresetWorldPoe2.Table("shrines.json")));
    static readonly Lazy<Poe2Buffs> Buffs = new(() => Poe2Buffs.Load(PresetWorldPoe2.Table("buffs.json")));

    static Poe2Shrines.Shrine Of(string id) => Table.Value.Shrines.Single(s => s.Id == id);

    // The ground under it is closed, as the server lays it (Poe2Shrines.ClientModel).
    static bool Open(int x, int y) => (x - 230) * (x - 230) + (y - 200) * (y - 200) > 36;

    static InstanceSessionPoe2 World(string id, List<int>? used = null, SavedItem[]? items = null, int seed = 3, int from = 220)
    {
        Poe2Shrines.Placed placed = new(0, 230, 200, Of(id));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(from, 200, Life: 1000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior), null)),
            walkSpeed: 36.7, walkable: Open, random: new Random(seed), itemTypes: PresetWorldPoe2.Items, gemTable: PresetWorldPoe2.Gems, mods: PresetWorldPoe2.Mods, items: items,
            serverObjects: [Poe2Shrines.ObjectOf(Table.Value, placed, used: false)!])
        { Shrines = [placed], ShrineTable = Table.Value.Shrines, OnShrineUsed = n => used?.Add(n), Buffs = Buffs.Value,
            WalkArea = new Poe2Pathfinder.Area(460, 460, (x, y) => Open(x, y) ? 255 : 0) };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static List<byte[]> Click(InstanceSessionPoe2 s, ref double now)
    {
        List<byte[]> sent = [.. s.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + s.ServerObjectId(0).ToString("X8") + 230.ToString("X8") + 200.ToString("X8")), now)];
        for (double end = now + 1.5; now < end; now += 0.05) sent.AddRange(s.Tick(now));
        return sent;
    }

    [Fact]
    public void The_shrines_are_the_clients()
    {
        if (!Ready) return;
        Assert.Equal(12, Table.Value.Shrines.Count);
        Assert.All(Table.Value.Shrines, s => Assert.Equal(45, s.Seconds));
        Assert.Equal([("skill_speed_+%", Poe2Build.Stat(19624), 60), ("base_movement_velocity_+%", 173u, 40), ("has_shrine_effect", Poe2Build.Stat(5396), 1)], Of("AccelerationShrine").Stats);
        Assert.DoesNotContain(Table.Value.Shrines, s => s.Id is "GoldShrine" or "CorruptShrine");
        Assert.All(Table.Value.Shrines, s => Assert.NotNull(Buffs.Value.Find(s.Buff)));
    }

    [Fact]
    public void An_area_has_shrines_by_its_chance_and_each_kind_by_its_weight()
    {
        if (!Ready) return;
        Assert.Equal((12, 15), (Table.Value.Areas["MapAugury"].Chance, Table.Value.Areas["MapAugury"].Repeat));
        Assert.False(Table.Value.Areas.ContainsKey("G1_2"));
        int with = Enumerable.Range(0, 2000).Count(n => Poe2Shrines.InArea(Table.Value, "MapAugury", (_, _) => true, 500, 500, [(100, 100)], [], new Random(n)).Count > 0);
        Assert.InRange(with, 240 - 5 * Math.Sqrt(240), 240 + 5 * Math.Sqrt(240));
        var random = new Random(4);
        double total = Table.Value.Shrines.Sum(s => s.Weight);
        var drawn = Enumerable.Range(0, 20000).Select(_ => Poe2Shrines.Draw(Table.Value.Shrines, random)!).ToList();
        foreach (var s in Table.Value.Shrines)
        {
            double expected = 20000 * s.Weight / total;
            Assert.InRange(drawn.Count(d => d == s), expected - 5 * Math.Sqrt(expected), expected + 5 * Math.Sqrt(expected));
        }
    }

    // From either side, though the ground under it is closed; and never where it would shut a way.
    [Theory]
    [InlineData(200)]
    [InlineData(255)]
    public void A_shrine_is_reached_over_open_ground_only(int from)
    {
        if (!Ready) return;
        List<int> used = [];
        var s = World("AccelerationShrine", used, from: from);
        double now = 0;
        Click(s, ref now);
        Assert.Equal([0], used);
        var at = s.Walk.Cell(now);
        Assert.True(Open(at.X, at.Y), $"{at}");

        bool Way(int x, int y) => x is >= 0 and < 500 && y is >= 0 and < 500 && (y is >= 100 and < 120 || x is >= 300 and < 400);   // 20 wide, and a hall
        var placed = Enumerable.Range(0, 300).SelectMany(n => Poe2Shrines.InArea(Table.Value, "MapAugury", Way, 500, 500, [], [], new Random(n))).ToList();
        Assert.NotEmpty(placed);
        Assert.All(placed, p => Assert.InRange(p.X, 300 + Poe2Shrines.Room, 399 - Poe2Shrines.Room));
    }

    [Fact]
    public void The_component_names_the_shrine_and_that_it_is_used()
    {
        Assert.Equal("35" + "00" + "00" + "03000000", Convert.ToHexString(new ShrinePart(53, false, []).Data()));
        Assert.Equal("B5" + "00" + "02" + "3639" + "03000000", Convert.ToHexString(new ShrinePart(53, true, [54, 57]).Data()));
        Assert.Equal("FF00", Convert.ToHexString(new ShrinePart(0xff, true, []).Data()));
        Assert.Equal("B5" + "00" + "00" + "03000000" + "02010000", Convert.ToHexString(new ShrinePart(53, true, []).Update(0x102)));   // the update: who used it
        if (!Ready) return;
        string blob = Convert.ToHexString(Poe2Shrines.ObjectOf(Table.Value, new(0, 1, 2, Of("ColdShrine")), used: true)!.Blob());
        Assert.Contains((Of("ColdShrine").Row | 0x80).ToString("X2") + "00" + "00" + "03000000" + "02" + (Poe2Build.Is101 ? "01" : "00") + "00", blob);     // then MinimapIcon, InteractionAction, tasks
    }

    [Fact]
    public void A_click_gives_the_effect_once_and_it_ends_after_its_time()
    {
        if (!Ready) return;
        List<int> used = [];
        var s = World("AccelerationShrine", used);
        double now = 0;
        int before = s.CombatStats(now).GetValueOrDefault("skill_speed_+%");
        var sent = Click(s, ref now);
        Assert.Equal([0], used);
        Assert.True(s.ServerObject(0).Shrine!.Used);
        Assert.Equal(before + 60, s.CombatStats(now).GetValueOrDefault("skill_speed_+%"));
        Assert.True(s.HasBuff(s.PlayerId, "shrine_acceleration_2", now));
        Assert.Contains(sent, m => Convert.ToHexString(m).EndsWith((Of("AccelerationShrine").Row | 0x80).ToString("X2") + "00" + "00" + "03000000" + Convert.ToHexString(BitConverter.GetBytes(s.PlayerId)), StringComparison.Ordinal));
        Click(s, ref now);
        Assert.Equal([0], used);
        for (; now < 44; now += 0.25) s.Tick(now);
        Assert.Equal(before + 60, s.CombatStats(now).GetValueOrDefault("skill_speed_+%"));
        for (; now < 47; now += 0.25) s.Tick(now);
        Assert.Equal(before, s.CombatStats(now).GetValueOrDefault("skill_speed_+%"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_omen_of_answered_prayers_gives_one_other_effect_and_is_used_up(bool active)
    {
        if (!Ready) return;
        var omen = PresetWorldPoe2.Items[Poe2Shrines.OmenOfAnsweredPrayers];
        var s = World("ResistanceShrine", items: [new SavedItem(1, 0, 0, omen.Hash, 1)]);
        double now = 0;
        uint id = s.MainInventory.Single(e => e.Item.TypeHash == omen.Hash).Id;
        if (active) s.Handle(Convert.FromHexString("007000" + 1.ToString("X8") + id.ToString("X8")), now);
        Click(s, ref now);
        var on = Table.Value.Shrines.Where(k => s.HasBuff(s.PlayerId, k.Buff, now)).ToList();
        Assert.Contains(Of("ResistanceShrine"), on);
        Assert.Equal(active ? 2 : 1, on.Count);
        Assert.Equal(active ? 0 : 1, s.MainInventory.Count(e => e.Item.TypeHash == omen.Hash));
        Assert.Equal(on.Where(k => k.Id != "ResistanceShrine").Select(k => k.Row), s.ServerObject(0).Shrine!.Additional);
    }

    [Fact]
    public void The_diamond_shrine_makes_every_attack_critical()
    {
        if (!Ready) return;
        var s = World("DiamondShrine");
        double now = 0;
        Assert.InRange(s.PlayerAttackCriticalChance(0, now), 0, 50);
        Click(s, ref now);
        Assert.Equal(100, s.PlayerAttackCriticalChance(0, now));
    }
}
