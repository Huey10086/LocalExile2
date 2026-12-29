using System.Collections.Concurrent;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Rare Time-Lost jewels, as the server rolls them, at the tree's real sockets: every radius modifier of their pools counts on every
/// allocated small passive or notable inside, once for each jewel, and on nothing else. What a passive then has to give is worked out here
/// from the tables, not asked of the server.</summary>
[Collection(SharedState.Name)]
public class RadiusJewelsPoe2Tests(ITestOutputHelper output) : SharedState
{
    const uint Tree = 24;
    static bool Off => !ItemWorldPoe2.Ready || PresetWorldPoe2.PassiveTree.Jewels.Slots.Count == 0;
    static Poe2JewelSockets Sockets => PresetWorldPoe2.PassiveTree.Jewels;

    static readonly (string Mod, string[] From, string To)[] Turned =
    [
        ("JewelRadiusIncLightningColdToFire", ["lightning_damage_+%", "cold_damage_+%"], "fire_damage_+%"),
        ("JewelRadiusIncLightningFireToCold", ["lightning_damage_+%", "fire_damage_+%"], "cold_damage_+%"),
        ("JewelRadiusIncColdFreToLightning", ["cold_damage_+%", "fire_damage_+%"], "lightning_damage_+%"),
    ];

    static string KindOf(Poe2Passives.Node p) => p.Keystone ? "keystone" : p.Notable ? "notable" : p.Attribute ? "attribute" : "small";

    // The jewel's modifiers, each with what a refined catalyst's quality and the jewel's own magnitudes add to it.
    static List<(string Mod, List<(string Id, int Value)> Stats)> Mods(SavedItem jewel)
    {
        string? tag = jewel.Craft is { QualityType: not 0 and var type } ? WholeItemsPoe2.Catalysts.Value.First(c => c.Hash == type).Tag : null;
        var rows = jewel.Mods!.Select(m => (Row: WholeItemsPoe2.Of(m.Hash), m.Values)).ToList();
        int Magnitude(string kind) => rows.SelectMany(r => r.Row.Stats.Zip(r.Values)).Where(s => s.First == $"local_non_unique_item_explicit_{kind}_mod_magnitudes_+%").Sum(s => s.Second);
        return [.. rows.Select(r =>
        {
            int more = (tag is not null && r.Row.Tags.Contains(tag) ? jewel.Craft!.Quality : 0) + Magnitude(r.Row.Kind);
            return (r.Row.Id, r.Row.Stats.Zip(r.Values, (id, v) => (id, Sockets.Unscalable.Contains(id) ? v : v * (100 + more) / 100)).ToList());
        })];
    }

    // What the passives grant with these jewels, each at its socket. A radius of 1000, 1150 or 1300, x 0.84 on the tree.
    static Dictionary<string, int> Granted(IEnumerable<(ushort Node, int Set)> allocated, IReadOnlyList<SavedItem> jewels, int set, Action<string>? seen = null)
    {
        var sum = new Dictionary<string, int>();
        foreach (var (node, on) in allocated)
        {
            if (on != 0 && on != set + 1) continue;
            var passive = PresetWorldPoe2.Passives.Find(node)!;
            string kind = KindOf(passive);
            var stats = passive.Stats.Select(s => (s.Id, s.Value)).ToList();
            int effect = 0, over = 0;
            (string[] From, string To)? turned = null;
            foreach (var jewel in jewels.OrderBy(j => j.X))
            {
                var mods = Mods(jewel);
                int Own(string stat) => mods.SelectMany(m => m.Stats).Where(s => s.Id == stat).Sum(s => s.Value);
                // A Sinister socket has no radius (0x1422be91c).
                if (Sockets.Slots[jewel.X].Sinister || Sockets.Slots[jewel.X].Near.Where(n => n.Node == node).Select(n => (float?)n.Distance).FirstOrDefault() is not { } distance
                    || distance > (int)((1000 + Own("local_jewel_effect_base_radius")) * 0.84f)) continue;
                over++;
                if (kind is "small" or "notable") effect += Own($"local_jewel_{kind}_passive_in_radius_effect_+%");
                foreach (var (id, given) in mods)
                    if (Sockets.RadiusMods.GetValueOrDefault(id) == (kind == "small" ? 1 : kind == "notable" ? 2 : -1)) { stats.AddRange(given); seen?.Invoke(id); }
                foreach (var t in Turned) if (mods.Any(m => m.Mod == t.Mod)) { turned ??= (t.From, t.To); seen?.Invoke(t.Mod); }
            }
            if (over > 0) seen?.Invoke($"{kind} in {over}");
            if (over > 0 && on != 0) seen?.Invoke($"{kind} on a weapon set");
            foreach (var g in stats.GroupBy(s => turned is { } t && t.From.Contains(s.Id) ? t.To : s.Id))
                sum[g.Key] = sum.GetValueOrDefault(g.Key) + (effect == 0 || Sockets.Unscalable.Contains(g.Key) ? g.Sum(s => s.Value) : (int)((effect / 100f + 1f) * g.Sum(s => s.Value)));
        }
        return sum;
    }

    static InstanceSessionPoe2 World(IEnumerable<(ushort Node, int Set)> allocated, IEnumerable<SavedItem> items, IReadOnlyList<Poe2Monster>? monsters = null) =>
        PresetWorldPoe2.WithTree(CharacterClass.Warrior, [.. allocated.SelectMany(a => a.Set == 0 ? new int[] { a.Node } : [a.Node, Poe2Passives.EncodeWeaponSet(a.Node, (byte)a.Set)])],
            items: [.. items], monsters: monsters);

    static string Apart(IReadOnlyDictionary<string, int> expected, IReadOnlyDictionary<string, int> actual) => string.Join("; ", expected.Keys.Union(actual.Keys)
        .Where(k => expected.GetValueOrDefault(k) != actual.GetValueOrDefault(k)).Take(8).Select(k => $"{k} {actual.GetValueOrDefault(k)} instead of {expected.GetValueOrDefault(k)}"));

    static IReadOnlyList<Poe2Items.ItemType> TimeLost => [.. ItemWorldPoe2.Types.Values.Where(t => t.Id is "Metadata/Items/Jewels/JewelRadiusStr" or "Metadata/Items/Jewels/JewelRadiusDex" or "Metadata/Items/Jewels/JewelRadiusInt"
        || t.Id.StartsWith("Metadata/Items/Jewels/JewelRadius", StringComparison.Ordinal) && Poe2Items.IsGeneralGearBase(t)).DistinctBy(t => t.Hash).OrderBy(t => t.Row)];

    static bool OfLiquid(Poe2ModTable.Mod m) => m.Source == "liquid" && (Turned.Any(t => t.Mod == m.Id) || Sockets.RadiusMods.ContainsKey(m.Id) || m.Stats.Any(s => s.Id.EndsWith("fix_mod_magnitudes_+%", StringComparison.Ordinal)));

    // The liquid modifiers have no weight of their own: each goes on jewels in the place of the last modifier of its kind. Every second jewel has
    // 20 % quality of a refined catalyst that one of its modifiers answers to.
    static List<SavedItem> Jewels()
    {
        var made = TimeLost.SelectMany(t => WholeItemsPoe2.Rares(t).Items.Select(i => WholeItemsPoe2.Saved(i, t, inventory: Tree) with { Craft = null })).ToList();
        var liquid = ItemWorldPoe2.Mods.Mods.Where(OfLiquid).SelectMany(m => new[] { m, m, m }).ToList();
        made.AddRange(liquid.Select((m, i) =>
        {
            var on = made[i * 5 % made.Count];
            var instead = on.Mods!.LastOrDefault(x => WholeItemsPoe2.Of(x.Hash).Kind == m.Kind);
            return on with { Mods = [.. on.Mods!.Where(x => x != instead), new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])] };
        }).ToList());
        return [.. made.Select((j, i) => i % 2 == 0 && WholeItemsPoe2.Catalysts.Value.Where(c => c.Classes.Contains("Jewel") && j.Mods!.Any(m => WholeItemsPoe2.Of(m.Hash).Tags.Contains(c.Tag))).ToList() is { Count: > 0 } of
            ? j with { Craft = new SavedCraft(Quality: 20, QualityType: of[i / 2 % of.Count].Hash) } : j)];
    }

    [Fact]
    public void Every_radius_modifier_counts_on_each_allocated_passive_inside()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var jewels = Jewels();
        byte[] cells = [.. Enumerable.Range(0, Sockets.Slots.Count).Where(c => Sockets.Slots[c].Takes((int)ItemRarity.Rare) && Sockets.Slots[c].Near.Count > 0).Select(c => (byte)c)];
        // The sockets with others so near that two jewels reach the same passives.
        byte[][] near = [[2, 6], [4, 9], [0, 13], [31, 33], [40, 42], [48, 62]];
        var faults = new ConcurrentBag<string>();
        var seen = new ConcurrentDictionary<string, int>();
        // In the first world of each pair the two widest jewels, with every passive in reach: what the sample may miss (an attribute in two).
        var widest = jewels.OrderByDescending(j => Mods(j).SelectMany(m => m.Stats).Where(s => s.Id == "local_jewel_effect_base_radius").Sum(s => s.Value)).Take(2).ToList();
        const int Each = 4;
        int worlds = jewels.Count * Each / 5;
        Parallel.For(0, worlds, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k =>
        {
            var random = new Random(k);
            byte[] at = [.. near[k % near.Length].Concat(cells.OrderBy(_ => random.Next())).Distinct().Take(5)];
            var held = at.Select((cell, i) => (k < near.Length && i < 2 ? widest[i] : jewels[(k * 5 + i) * 7 % jewels.Count]) with { X = cell }).ToList();
            // Of all passives up to a little past the largest radius some are allocated, some of these on one of the weapon sets.
            var allocated = at.SelectMany(c => Sockets.Slots[c].Near.TakeWhile(n => n.Distance < 1300)).Select(n => n.Node).Distinct().Where(_ => random.Next(10) < 6 || k < near.Length)
                .Select(n => (n, PresetWorldPoe2.Passives.Find(n) is { Keystone: false, Attribute: false } && random.Next(4) == 0 ? random.Next(1, 3) : 0))
                .Concat(at.Select(c => (Sockets.Slots[c].Node, 0))).ToList();
            void Is(string step, InstanceSessionPoe2 s, IReadOnlyDictionary<string, int> bare, IReadOnlyList<SavedItem> with, int set)
            {
                var expected = new Dictionary<string, int>(bare);
                foreach (var (id, value) in Granted(allocated, with, set, x => seen.AddOrUpdate(x, 1, (_, n) => n + 1))) expected[id] = expected.GetValueOrDefault(id) + value;
                foreach (var (id, value) in Granted(allocated, [], set)) expected[id] = expected.GetValueOrDefault(id) - value;
                if (Apart(expected, s.PlayerStatBag()) is { Length: > 0 } wrong)
                    faults.Add($"{step}: {wrong}\n    {string.Join(" / ", with.Select(j => $"{j.X}: " + string.Join("; ", Mods(j).Select(m => $"{m.Mod} {string.Join(",", m.Stats.Select(s => s.Value))}"))))}");
                // What the client was sent of every stat is what the sheet says now.
                var client = ((PlayerObjectPoe2)WornStats.Get(s, "_player")!).Stats!.ToLookup(x => x.Key, x => x.Value);
                if (step != "loaded" && s.Sheet.Stats.GroupBy(x => x.Key).Where(g => client[g.Key].LastOrDefault() != g.Last().Value).Take(3).ToList() is { Count: > 0 } stale)
                    faults.Add($"{step}: the client holds {string.Join(", ", stale.Select(g => $"{g.Key} {client[g.Key].LastOrDefault()} instead of {g.Last().Value}"))}");
            }
            var none = World(allocated, []);
            var first = none.PlayerStatBag();
            var s = World(allocated, [.. held.Skip(1), held[0] with { InventoryId = ItemWorldPoe2.Main, X = 0 }]);
            Is("loaded", s, first, [.. held.Skip(1)], 0);
            s.Handle(ItemWorldPoe2.PickUp(ItemWorldPoe2.Main, s.MainInventory[0].Id), 1);
            s.Handle(ItemWorldPoe2.Place(Tree, held[0].X), 1);
            Is("one more put in", s, first, held, 0);
            foreach (var x in new[] { s, none }) x.Handle(new LoginWriter().U16(InstanceEquipmentPoe2.SwapWeaponSetId).U8(0).U8(1).ToArray(), 2);
            Is("in the other weapon set", s, none.PlayerStatBag(), held, 1);
            s.Handle(ItemWorldPoe2.PickUp(Tree, s.TreeJewels.First(j => j.X == held[0].X).Id), 3);
            Is("taken out again", s, none.PlayerStatBag(), [.. held.Skip(1)], 1);
        });
        var wanted = TimeLost.SelectMany(t => WholeItemsPoe2.Rares(t).Wanted).Select(m => m.Id).Where(Sockets.RadiusMods.ContainsKey).Concat(Turned.Select(t => t.Mod))
            .Concat(ItemWorldPoe2.Mods.Mods.Where(m => OfLiquid(m) && Sockets.RadiusMods.ContainsKey(m.Id)).Select(m => m.Id)).Distinct().ToList();
        string[] places = ["small in 1", "small in 2", "notable in 1", "notable in 2", "attribute in 1", "attribute in 2", "keystone in 1", "small on a weapon set", "notable on a weapon set"];
        output.WriteLine($"{TimeLost.Count} bases, {jewels.Count} jewels, {worlds} characters, {wanted.Count} modifiers, the rarest counted {wanted.Min(w => seen.GetValueOrDefault(w))} times; {string.Join(", ", places.Select(p => $"{p}: {seen.GetValueOrDefault(p)}"))}");
        Assert.DoesNotContain(wanted.Concat(places), w => !seen.ContainsKey(w));
        Assert.True(faults.IsEmpty, $"{faults.Count} faults:\n{string.Join("\n", faults.Order(StringComparer.Ordinal).Take(30))}");
    }

    // ---- In a fight -------------------------------------------------------------------------------------------------------------------

    static SavedItem At(byte cell, params (string Mod, int[] Values)[] mods) => new(Tree, cell, 0, TimeLost[0].Hash, 1, 80, (byte)ItemRarity.Rare, 1, [.. mods.Select(m => ItemWorldPoe2.Mod(m.Mod, m.Values))]);

    // Socket 31 (node 36578): the small 33974 and 51847 with 8 % attack damage, the notable 31189 with 20 %, which socket 33 (42961) reaches too,
    // and 64665, 8 %, at 907. The small 50084 with 10 % is near the Sinister socket 28 (39087).
    public static TheoryData<string, int, int> Hits => new()
    {
        { "small", 24, 0 }, { "larger radius", 30, 0 }, { "notable", 8 + 8 + 24, 0 }, { "not allocated", 12, 0 }, { "two jewels", 29, 0 }, { "in a Sinister socket", 10, 0 },
        { "on the weapon set in use", 10, 0 }, { "on the other weapon set", 0, 0 }, { "critical hits from a notable", 20, 9 }, { "critical hits from two jewels", 20, 18 }, { "with larger suffixes", 20, 14 },
    };

    [Theory]
    [MemberData(nameof(Hits))]
    public void A_hit_has_what_the_jewels_make_the_passives_grant(string at, int increased, int critical)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        const string Attack = "JewelRadiusAttackDamage", Small = "JewelRadiusSmallNodeEffect", Notable = "JewelRadiusNotableEffectNew", Large = "JewelRadiusMediumSize", Critical = "JewelRadiusCriticalDamage";
        ((ushort, int)[] Nodes, SavedItem[] Jewels) made = at switch
        {
            "small" => ([(36578, 0), (33974, 0), (51847, 0)], [At(31, (Attack, [2]), (Small, [24]))]),                          // (8 + 2) x 1.24, twice
            "larger radius" => ([(36578, 0), (33974, 0), (51847, 0), (64665, 0)], [At(31, (Attack, [2]), (Large, [150, 1]))]),        // three times 8 + 2
            "notable" => ([(36578, 0), (33974, 0), (51847, 0), (31189, 0)], [At(31, (Notable, [24]))]),                          // 20 x 1.24
            "not allocated" => ([(36578, 0), (33974, 0)], [At(31, (Attack, [2]), (Small, [24]), (Notable, [24]))]),
            "two jewels" => ([(36578, 0), (42961, 0), (31189, 0)], [At(31, (Notable, [24])), At(33, (Notable, [24]))]),           // 20 x 1.48
            "in a Sinister socket" => ([(39087, 0), (50084, 0)], [At(28, (Attack, [2]))]),
            "on the weapon set in use" => ([(36578, 0), (33974, 1)], [At(31, (Attack, [2]))]),
            "on the other weapon set" => ([(36578, 0), (33974, 2)], [At(31, (Attack, [2]))]),
            "critical hits from a notable" => ([(36578, 0), (31189, 0)], [At(31, (Critical, [9]))]),
            "critical hits from two jewels" => ([(36578, 0), (42961, 0), (31189, 0)], [At(31, (Critical, [9])), At(33, (Critical, [9]))]),
            _ => ([(36578, 0), (31189, 0)], [At(31, (Critical, [9]), ("CraftedJewelSuffixEffect", [60]))]),                    // 9 x 1.6
        };
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var s = World(made.Nodes, made.Jewels, ItemWorldPoe2.Dummies(null, (205, 200)));
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["global_always_hit"] = 1;
        s.CombatRules = true;
        Assert.True(s.Arrange("wear", 0.01, mace.Id).Result is { Ok: true });
        // The highest roll is no critical hit, the lowest is one, of double damage and what is added to it.
        WornStats.Roll(s, new ItemWorldPoe2.Always(critical == 0 ? 0.999999 : 0));
        double most = critical == 0 ? mace.Weapon!.MaximumDamage : mace.Weapon!.MinimumDamage;
        // The attack deals its share of it at the character's level.
        double strikes = PlainAttackPoe2.Share(mace, 90);
        Assert.Equal(Math.Round(most * (100 + increased) / 100 * strikes) * (critical == 0 ? 1 : (200 + critical) / 100.0), ItemWorldPoe2.Attack(s, 1).Damage, critical == 0 ? 0.001 : 1.01);
    }
}
