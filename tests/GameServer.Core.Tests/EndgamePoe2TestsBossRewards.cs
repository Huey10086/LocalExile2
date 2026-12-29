using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;

namespace GameServer.Core.Tests;

/// <summary>A map boss's own waystone and experience (Mods MonsterMapBossT1 to T3): only in a waystone's map, only for the bosses
/// that have the mod, and every other roll of the kill as without them.</summary>
public class EndgamePoe2TestsBossRewards
{
    const string Boss = "Metadata/Monsters/BoneCultists/BoneCultist_Necromancer/BoneCultist_NecromancerBossMAP";
    const string SlainExperience = "monster_slain_experience_+%";

    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 2, "Scroll of Wisdom", 0x1001, 1, 1, 1, 2083,
        ["Base", "Usable", "Stack"], 40);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = Enumerable.Range(1, 16).Select(Waystone).Prepend(Wisdom).ToDictionary(t => t.Id);

    static Poe2Items.ItemType Waystone(int tier) => new("Metadata/Items/Maps/MapKeyTier" + tier, 811 + tier, "Waystone", (uint)(0x2000 + tier), 1, 1,
        tier == 1 ? 58 : 64 + tier, 801, ["Base", "Mods"], WaystoneTier: tier);

    // The boss of MapSulphuricCaverns with its mods of data/poe2/bosses-late.json, without its moves.
    static readonly Poe2BossesLate.Boss Late = new(Boss, 1, "Lord of the Pit", [new("MapSulphuricCaverns", "Sulphuric Caverns", 65, "map")],
        Mods:
        [
            new("MonsterUniqueT2Boss", new() { [SlainExperience] = 0, ["monster_dropped_item_rarity_+%"] = 1600 }),
            new("MonsterMapBossT2", new() { ["monster_map_key_of_at_least_same_tier_as_current_map_drop_chance_%"] = 25, [SlainExperience] = 7500 }),
        ]);

    /// <summary>One value for each roll of a chance, the first of every choice.</summary>
    sealed class Fixed(double value) : SteadyRandom(1)
    {
        public override double NextDouble() => value;
        public override int Next(int max) => 0;
        public override int Next(int min, int max) => min;
    }

    [Theory]
    [InlineData(25.0, 0.2499, 1)]
    [InlineData(25.0, 0.2501, 0)]
    [InlineData(37.5, 0.3749, 1)]
    [InlineData(37.5, 0.3751, 0)]
    public void One_roll_decides_and_the_waystone_is_of_the_maps_tier(double chance, double roll, int waystones)
    {
        // No quantity, so no other item: the waystone is the boss's.
        var context = new Poe2DropContext(75, ItemQuantity: -100, ItemLevelBonus: 2) { BossWaystone = (chance, 11) };
        var drops = Poe2Drops.Roll(new Poe2DropTables(Types), context, new Fixed(roll));

        Assert.Equal(Enumerable.Repeat((Waystone(11).Hash, 77), waystones), drops.Select(d => (d.TypeHash, (int)d.ItemLevel)));
    }

    [Fact]
    public void The_registry_keeps_the_rewards_of_a_boss_without_a_script_and_none_for_the_others()
    {
        var registry = new BossRegistryPoe2();
        var plain = Late with { Id = "Metadata/Monsters/CrowBell/CrowBellBossMap_", Mods = [Late.Mods![0]] };

        InstanceSessionPoe2.RegisterLate(registry, new Dictionary<string, Poe2BossesLate.Boss> { [Late.Id] = Late, [plain.Id] = plain });

        Assert.Null(registry.Find(Boss));
        Assert.Equal((25, 7500), (registry.RewardsOf(Boss)!.MapKeyChance, registry.RewardsOf(Boss)!.ExperiencePercent));
        Assert.Null(registry.RewardsOf(plain.Id));
    }

    [Fact]
    public void The_boss_gives_its_waystone_in_a_map_only_and_the_other_drops_stay()
    {
        var run = Poe2Waystones.Run(9, []);
        int own = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var without = Kill(seed, run, rewards: false).Drops;
            Assert.Equal(without, Kill(seed, null).Drops);                    // the campaign
            Assert.Equal(without, Kill(seed, run, next: true).Drops);         // the first of two forms
            var with = Kill(seed, run).Drops;
            Assert.Equal(without, with.Take(without.Count));
            Assert.All(with.Skip(without.Count), d => Assert.Equal(Waystone(9).Hash, d));
            own += with.Count - without.Count;
        }
        Assert.InRange(own, 75, 125);   // 25 % of 400
    }

    [Fact]
    public void The_maps_waystone_chance_raises_the_boss_s()
    {
        // + 300 % on 25 %: every kill.
        var run = Poe2Waystones.Run(9, []) with { WaystoneChance = 300 };
        Assert.All(Enumerable.Range(0, 50), seed => Assert.Equal(Waystone(9).Hash, Kill(seed, run).Drops[^1]));
    }

    [Fact]
    public void The_boss_gives_its_experience_on_top_of_its_rarity_s_in_a_map_only()
    {
        var run = Poe2Waystones.Run(9, []);

        // 100 at its level, + 750 % for a unique monster, + 7500 % for the map boss: one sum.
        Assert.Equal(850u, Kill(1, null).Experience);
        Assert.Equal(850u, Kill(1, run, rewards: false).Experience);
        Assert.Equal(850u, Kill(1, run, next: true).Experience);
        Assert.Equal(8350u, Kill(1, run).Experience);
    }

    static (List<uint> Drops, uint Experience) Kill(int seed, Poe2Waystones.MapRun? run, bool rewards = true, bool next = false)
    {
        var variety = new Poe2Monsters.Variety(Boss, 1736, [.. MonsterObjectPoe2.BaseComponents], ExperienceMultiplier: 850) { OwnExperience = 100 };
        var rolled = new Poe2MonsterRarity.Rolled(MonsterRarity.Unique, [], [],
            new Dictionary<string, int> { [SlainExperience] = 750, ["monster_dropped_item_quantity_+%"] = 2400 });
        var boss = new Poe2Monster(Boss, 1736, 2, new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique },
            variety, new Poe2Monsters.LevelStats(2, 1, 0, 100, 0, 0, 0)) { Rolled = rolled };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [boss], itemTypes: Types, random: new Random(seed), levelStarts: [0, 1_000_000])
        {
            MapRun = run,
            BossRewards = id => rewards && id == Boss ? Poe2BossesLate.RewardsOf(Late) : null,
        };
        if (next)
            session.OverrideBoss(Boss, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one")], NextVariety = "Metadata/Monsters/Unknown/NextForm" });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        session.DamageMonsterQuietly(0, 1000, 1).ToList();
        Assert.Equal(0, session.MonsterLife(0));
        return ([.. session.GroundItems.OrderBy(g => g.Key).Select(g => g.Value.Item.TypeHash)], session.Experience);
    }
}
