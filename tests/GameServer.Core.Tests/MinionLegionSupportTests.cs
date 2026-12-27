using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed class MinionLegionSupportTests
{
    const int Warriors = 4370, Legion = 4119, LegionTwo = 4120, Army = 4290, Instability = 4291, Splash = 5170,
        Brain = 4114, Muster = 4757, AuraOnly = 4989;
    const string Warrior = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned";

    static Poe2Supports.Support Gem(int row, Dictionary<string, int> stats) =>
        new(row, $"Support{row}", $"Support{row}", 1, 1, ["CreatesMinion"], [], [], false, false, [new(1, 100, stats)]);

    static readonly Poe2Supports Data = new(
    [
        Gem(Legion, new() { ["minion_fire_damage_%_of_maximum_life_taken_per_minute"] = 600,
            ["support_minions_ignite_for_%_max_life"] = 10, ["infernal_legion_minion_burning_effect_radius"] = 15 }),
        Gem(LegionTwo, new() { ["minion_fire_damage_%_of_maximum_life_taken_per_minute"] = 600,
            ["support_minions_ignite_for_%_max_life"] = 10, ["infernal_legion_minion_burning_effect_radius"] = 20,
            ["minion_fire_damage_resistance_%"] = 20 }),
        Gem(Army, new() { ["minion_elemental_resistance_%"] = 30 }),
        Gem(Instability, new() { ["explode_on_low_life_%_maximum_life_to_deal"] = 15 }),
        // Model just the shared ignite stats, independent of any specific companion's blind aura.
        Gem(AuraOnly, new() { ["support_minions_ignite_for_%_max_life"] = 10, ["infernal_legion_minion_burning_effect_radius"] = 20 }),
        Gem(Brain, new() { ["minions_cannot_be_damaged"] = 1, ["minions_deal_no_damage"] = 1 }),
        Gem(Muster, new() { ["support_undead_minion_damage_+%_final_per_different_persistent_undead_minion"] = 7 }),
        Gem(Splash, new() { ["minion_melee_splash"] = 1 })
    ], [new(Warriors, "SummonSkeletalWarriorsPlayer", ["Minion", "CreatesMinion", "Persistent", "CreatesUndeadMinion"], ["Attack", "Hit", "Melee"], false)]);

    static Poe2Monster Actor(string id, ushort row, int x, uint life, int damage, int reach = 6)
    {
        var v = new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000,
            MaximumAttackDistance: reach, MovementSpeed: 30, MaxAgroRange: 40);
        return new(id, row, 2, new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents,
            Skills: [new(ActorSkillsPoe2.FirstSkillId, 21391, 26777)]), v, null, new Poe2Monsters.Attack(damage, damage, 1000, reach, 21391, 26777));
    }

    static InstanceSessionPoe2 Session(int[] supports, int amount = 1, int damage = 0, int reach = 6, bool extra = false)
    {
        const string effect = "SummonSkeletalWarriorsPlayer";
        var combat = new Poe2Gems.Combat(0, 0, [], MinionLevel: 2)
        {
            Stats = new Dictionary<string, int> { ["skill_desired_initial_amount"] = amount, ["minion_base_resummon_time_ms"] = 3000 }
        };
        var table = Poe2Gems.WithSupports(new(
        [
            new Poe2Gems.Gem("Metadata/Items/Gem/Warrior", Warriors, effect, Warriors, Warriors, Warriors, 3, Poe2Gems.SkillKind, 1,
                0, 0, 100, new Poe2Gems.Effect(Warriors, effect, Warriors, effect, effect, Minion: true), [new Poe2Gems.Level(1, 1, [1], combat)]),
            .. Data.Supports.Select(s => new Poe2Gems.Gem($"Metadata/Items/Gems/SupportGem{s.Row}", s.Row, s.Name, (uint)s.Row,
                s.Row, s.Row, 1, Poe2Gems.SupportKind, 1, 100, 0, 0, new Poe2Gems.Effect(s.Row, s.Effect, (uint)s.Row, null, null),
                [new Poe2Gems.Level(1, (uint)s.Row, [(uint)s.Row], new Poe2Gems.Combat(0, 0, []))], GemType: 1))
        ], []), Data);
        int[] gems = [Poe2Gems.Encode(Warriors, 1, 0), .. supports.Select((row, socket) => Poe2Gems.EncodeSupport(row, 1, 0, socket))];
        var enemies = new List<Poe2Monster> { Actor("Near", 1735, 203, 5000, damage) };
        if (extra) enemies.Add(Actor("Neighbour", 1736, 205, 5000, 0));
        enemies.Add(Actor("Far", 1737, 310, 5000, 0));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100000, Skills: [.. InstanceGemsPoe2.Skills(table, gems)]),
            monsters: enemies, gems: gems, gemTable: table, random: new Random(1))
            { MinionOf = (id, level) => id == Warrior ? Actor(Warrior, 1653, 0, 1000, 20, reach) : null };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        s.Tick(.1);
        return s;
    }

    [Theory]
    [InlineData(Legion, 900)]
    [InlineData(LegionTwo, 920)]
    public void Self_burn_is_fire_damage_and_keeps_sub_tick_remainders(int gem, int life)
    {
        var s = Session([gem]);
        var id = Assert.Single(s.MinionIds);
        for (int i = 1; i <= 144; i++) s.Tick(.1 + i / 144d);
        Assert.Equal(life, s.MinionLife(id));
    }

    [Fact]
    public void Legion_uses_the_strongest_ignite_and_respects_radius_and_army_resistance()
    {
        var s = Session([LegionTwo, Army], amount: 2);
        var id = Assert.Single(s.MinionIds);
        s.Tick(.7);
        s.Tick(1.1);
        Assert.Equal(2, s.MinionIds.Count);
        Assert.Equal(950, s.MinionLife(id));
        Assert.Equal(20d, s.MonsterSpellDot(0), 5);
        Assert.Equal(0, s.MonsterSpellDot(1));
    }

    [Theory]
    [InlineData(Poe2DamageType.Fire, 915)]
    [InlineData(Poe2DamageType.Lightning, 915)]
    [InlineData(Poe2DamageType.Cold, 915)]
    [InlineData(Poe2DamageType.Chaos, 900)]
    public void Army_reduces_only_the_elemental_share_of_an_incoming_hit(Poe2DamageType element, int expected)
    {
        var s = Session([Army], damage: 100);
        var id = Assert.Single(s.MinionIds);
        var hit = new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int> { [element] = 50 }, new Dictionary<string, int>());
        s.HitTypes = new Poe2HitTypes([], new Dictionary<string, Poe2HitTypes.VarietyHits> { ["Near"] = new(hit, null) });
        for (int i = 1; i <= 200 && s.MinionLife(id) == 1000; i++) s.Tick(.1 + i * .05);
        Assert.Equal(expected, s.MinionLife(id));
    }

    [Fact]
    public void Continuous_burn_crosses_low_life_even_between_ticks_and_schedules_one_revival()
    {
        var s = Session([Legion, Instability]);
        var first = Assert.Single(s.MinionIds);
        s.Tick(10.2);
        Assert.Empty(s.MinionIds);
        Assert.True(s.MonsterLife(0) <= 4850);
        s.Tick(13.21);
        Assert.NotEqual(first, Assert.Single(s.MinionIds));
    }

    [Fact]
    public void Ignite_does_not_require_a_self_burn()
    {
        var s = Session([AuraOnly]);
        s.Tick(1.1);
        Assert.Equal(1000, s.MinionLife(Assert.Single(s.MinionIds)));
        Assert.Equal(20d, s.MonsterSpellDot(0), 5);
    }

    [Fact]
    public void Brain_takes_and_deals_no_damage_even_after_many_melee_swings()
    {
        var s = Session([Brain], damage: 100);
        var first = Assert.Single(s.MinionIds);
        for (int i = 1; i <= 160; i++) s.Tick(.1 + i * .05);
        Assert.Equal(1000, s.MinionLife(first));
        Assert.Equal(5000, s.MonsterLife(0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Muster_counts_one_reviving_type_once_even_with_duplicate_skeletons(int count)
    {
        var s = Session([Muster], amount: count);
        for (int i = 1; i <= 160 && s.MonsterLife(0) == 5000; i++) s.Tick(.1 + i * .05);
        Assert.Equal(count, s.MinionIds.Count);
        Assert.Equal(21, 5000 - s.MonsterLife(0));
    }

    [Theory]
    [InlineData(650, 150)]
    [InlineData(1000, 0)]
    public void Instability_explodes_only_at_low_life_and_not_on_a_one_shot(int hit, int extra)
    {
        var s = Session([Instability], damage: hit);
        var id = Assert.Single(s.MinionIds);
        int before = 0;
        for (int i = 1; i <= 200 && s.MinionLife(id) != null; i++)
        {
            before = s.MonsterLife(0);
            s.Tick(.1 + i * .05);
        }
        Assert.Null(s.MinionLife(id));
        Assert.Equal(extra, before - s.MonsterLife(0));
        Assert.Equal(5000, s.MonsterLife(1));
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(40, false)]
    public void Splash_only_hits_neighbours_of_the_original_melee_target(int reach, bool hitsTwo)
    {
        var s = Session([Splash], reach: reach, extra: true);
        for (int i = 1; i <= 160 && s.MonsterLife(0) + s.MonsterLife(1) == 10000; i++) s.Tick(.1 + i * .05);
        Assert.Equal(hitsTwo ? 9960 : 9980, s.MonsterLife(0) + s.MonsterLife(1));
        Assert.Equal(5000, s.MonsterLife(2));
    }
}
