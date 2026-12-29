using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The stats of gear about Impale and Decay.</summary>
[Collection(SharedState.Name)]
public class ItemStatImpalePoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static readonly (string, int) Never = ("critical_strike_chance_+%", -100), Always = ("critical_strike_chance_+%", 1_000_000);

    // What the Impales on the monster store after one swing of a mace with these mods; `on` stores 1000 each before it.
    static (InstanceSessionPoe2 S, double At, double[] Stored) Swing((string, int)[] local, (string, int)[]? player = null, int on = 0, Action<InstanceSessionPoe2>? before = null)
    {
        var (s, at, _) = ItemStatUniqueHitsPoe2Tests.Swing(local, [Never, .. player ?? []], before: w =>
        {
            before?.Invoke(w);
            if (on > 0) _ = w.ImpaleMonster(0, 1000 / 0.3, on, 0, 0.5).Count();
        });
        return (s, at, [.. s.MonsterImpales(0, at)]);
    }

    static readonly (string, int) Impales = ("local_hits_with_this_weapon_inflict_X_impales", 1);

    [Fact]
    public void Hits_of_the_weapon_impale_and_so_extract_none()
    {
        if (Off) return;
        Assert.Empty(Swing([]).Stored);
        Assert.Single(Swing([Impales]).Stored);
        Assert.Equal((2, 4), (Swing([], on: 3).Stored.Length, Swing([Impales], on: 3).Stored.Length));
    }

    [Fact]
    public void Hits_of_the_weapon_impale_frozen_monsters_alone()
    {
        if (Off) return;
        (string, int) stat = ("local_hits_with_this_weapon_inflict_X_impales_against_frozen_enemies", 1);
        Assert.Single(Swing([stat], before: s => SkillsEastWorldPoe2.Freeze(s, 0, 20)).Stored);
        Assert.Empty(Swing([stat]).Stored);
    }

    [Fact]
    public void Critical_hits_alone_impale()
    {
        if (Off) return;
        (string, int) stat = ("inflict_impale_X_times_on_critical_hit", 1);
        Assert.Single(ItemStatUniqueHitsPoe2Tests.Swing([], [stat, Always]) is var (s, t, _) ? s.MonsterImpales(0, t) : []);
        Assert.Empty(Swing([], [stat]).Stored);
    }

    [Fact]
    public void Slams_impale_as_often_as_the_mace_says()
    {
        if (Off) return;
        int Used(string? gem, int value)
        {
            var type = ItemWorldPoe2.Plain("One Hand Mace");
            var mace = ItemWorldPoe2.Item(type, value > 0 ? [ItemWorldPoe2.With(("local_slams_inflict_X_impales", value))] : []) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
            var s = ItemWorldPoe2.World([mace], monsters: ItemWorldPoe2.Dummies(null, (205, 200)), gems: gem is null ? null : [new(Bench.GemOf(gem).Hash, 20, 0)]);
            var (damage, seconds) = ItemWorldPoe2.Attack(s, 1, skill: gem is null ? Poe2StartingSkills.WeaponAttackId : InstanceGemsPoe2.GemSkillId(0));
            Assert.True(damage > 0);
            return s.MonsterImpales(0, 1 + seconds).Count;
        }
        Assert.Equal((2, 0, 0), (Used("LeapSlamPlayer", 2), Used("LeapSlamPlayer", 0), Used(null, 2)));
    }

    [Fact]
    public void Cold_counts_as_physical_for_the_magnitude()
    {
        if (Off) return;
        (string, int)[] cold = [("attack_minimum_added_cold_damage", 90), ("attack_maximum_added_cold_damage", 90)];
        double plain = Swing([Impales], cold).Stored.Single(), all = Swing([Impales], [.. cold, ("base_cold_damage_can_impale", 1)]).Stored.Single();
        Assert.Equal(Math.Round(90 * PlainAttackPoe2.Grown) * 0.3, all - plain, 0.01);     // 30 % of the cold damage dealt
        Assert.Equal(1.5, Swing([Impales], [("impale_magnitude_+%", 50)]).Stored.Single() / plain, 0.001);
    }

    [Fact]
    public void Magnitude_with_spells_counts_for_spells_alone()
    {
        if (Off) return;
        var s = ItemWorldPoe2.World([], monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
        s.BonusPlayerStats["spell_impale_magnitude_+%"] = 40;
        s.BonusPlayerStats["impale_magnitude_+%"] = 20;
        _ = s.ImpaleMonster(0, 1000, 1, 0, 0.5, spell: true).Count() + s.ImpaleMonster(0, 1000, 1, 0, 0.5).Count();
        Assert.Equal([480, 360], s.MonsterImpales(0, 1).Select(x => Math.Round(x, 6)));
    }

    [Fact]
    public void The_surpassing_chance_extracts_more()
    {
        if (Off) return;
        const string Stat = "surpassing_chance_%_to_extract_up_to_an_additional_impale_stack";
        Assert.Equal((4, 3, 2), (Swing([], on: 5).Stored.Length, Swing([], [(Stat, 100)], on: 5).Stored.Length, Swing([], [(Stat, 200)], on: 5).Stored.Length));
        // Its part below a hundred is rolled; the roll of these worlds is the highest.
        Assert.Equal(4, Swing([], [(Stat, 99)], on: 5).Stored.Length);
    }

    [Fact]
    public void More_impales_stay_on_a_monster()
    {
        if (Off) return;
        var s = ItemWorldPoe2.World([], monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
        s.BonusPlayerStats["number_of_additional_maximum_impale_stacks"] = 5;
        _ = s.ImpaleMonster(0, 1000, 40, 0, 0.5).Count();
        Assert.Equal(25, s.MonsterImpales(0, 1).Count);
    }

    [Fact]
    public void Extracted_damage_comes_back_as_life_over_four_seconds()
    {
        if (Off) return;
        const string Stat = "recover_x%_of_damage_you_extract_from_impales_as_life_over_4_seconds";
        double Back(int percent, double seconds)
        {
            var (s, at, _) = Swing([], [(Stat, percent), ("base_maximum_life", 5000)], on: 1, before: w => w.SetPools(life: 100));
            double t = Bench.Play(s, at, at + seconds);
            return s.PlayerLife;
        }
        Assert.Equal(100, Back(20, 2) - Back(0, 2), 3.5);
        Assert.Equal(200, Back(20, 4.2) - Back(0, 4.2), 1.5);
        Assert.Equal(200, Back(20, 8) - Back(0, 8), 1.5);
    }

    [Fact]
    public void Decay_is_inflicted_faster()
    {
        if (Off) return;
        double Decay(int value)
        {
            var use = Bench.Strike(Bench.Scenes["plain"], new Dictionary<string, int> { ["decay_inflicted_+%"] = value }, "ContagionPlayer");
            double before = use.Session.MonsterDecay(0);
            Bench.Play(use.Session, use.At, use.At + 1.5);
            return use.Session.MonsterDecay(0) - before;
        }
        Assert.True(Decay(0) > 0);
        Assert.Equal(1.4, Decay(40) / Decay(0), 0.001);
    }
}
