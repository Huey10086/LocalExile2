using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Ferocious Roar (InstanceSessionPoe2.FerociousRoar.cs) at its first and last gem level.</summary>
public class FerociousRoarPoe2Tests
{
    const string Roar = "FerociousRoarMetaPlayer", Maul = "BearMaulPlayer", Seismic = "SeismicCryPlayer", Infernal = "InfernalCryPlayer";

    // The roar in slot 0, with a warcry in its socket, and Maul in slot 1.
    static InstanceSessionPoe2 World(int level, IReadOnlyList<Poe2Monster> monsters, string? socketed = null, string first = Roar)
    {
        List<SavedGem> gems = [new(Gem(first).Hash, level, 0), new(Gem(Maul).Hash, 1, 1)];
        if (socketed is not null) gems.Add(new(Gem(socketed).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Druid, gems, monsters, random: new Random(1 + Seed));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.CombatRules = true;
        s.Arrange("wear", 0.01, Base(Gem(Roar).Weapons![0]));
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 0.9);
        return s;
    }

    static T Private<T>(InstanceSessionPoe2 s, string field) => (T)typeof(InstanceSessionPoe2).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;

    static Poe2Monster Armoured(int x, int y) => Still(x, y) with { LevelStats = new(60, 1000, 0, 0, 0, 0, 50_000) };

    static Poe2Monster[] Crowd(int count) => [.. Enumerable.Range(0, count).Select(i => Still(206 + 4 * (i % 8), 190 + 4 * (i / 8)))];

    // "Gain 2 Rage per enemy Power in range": seven metres, whatever the attacks' cap says.
    [Theory]
    [Trait("Confirms", Roar)]
    [InlineData(1, 0, 0)]
    [InlineData(1, 1, 2)]
    [InlineData(20, 7, 14)]
    public void It_gains_Rage_for_each_enemy_Power_in_range(int level, int near, int rage)
    {
        if (!Ready) return;
        double edge = InstanceSessionPoe2.AreaCells(70);
        var s = World(level, [.. Crowd(near), Still(200, 200 + (int)edge + 8)]);
        Use(s, 1, 2.4, 5);
        Assert.Equal(rage, s.CurrentRage);
        Assert.Equal(near > 0 ? 1 : 0, s.EmpoweredAttacks);
        Assert.Equal(Poe2ShapeShiftForm.Bear, Private<Poe2ShapeShiftForm>(s, "_form"));
        // The last cell of its range.
        s = World(level, [Still(200 + (int)edge - 1, 200)]);
        Use(s, 1, 2.4, 5);
        Assert.Equal(2, s.CurrentRage);
    }

    [Theory]
    [Trait("Confirms", Roar)]
    [InlineData(1, 8, 1)]
    [InlineData(20, 17, 2)]
    [InlineData(1, 64, 8)]
    [InlineData(20, 80, 8)]
    public void It_empowers_an_attack_for_each_eight_Power_up_to_sixty_four(int level, int enemies, int attacks)
    {
        if (!Ready) return;
        var s = World(level, Crowd(enemies));
        Use(s, 1, 2.4, 5);
        Assert.Equal(attacks, s.EmpoweredAttacks);
    }

    // An empowered attack's hits break armour, three times as much on a normal enemy; the next attack does not.
    [Theory]
    [Trait("Confirms", Roar)]
    [InlineData(1, 3)]
    [InlineData(20, 3996)]
    public void An_empowered_attack_breaks_armour(int level, int each)
    {
        if (!Ready) return;
        var s = World(level, [Armoured(206, 200)]);
        var broken = Private<Dictionary<int, int>>(s, "_armourBroken");
        Use(s, 0.95, 2.9, 5, slot: 1, target: 0);
        int own = broken.GetValueOrDefault(0);
        Use(s, 3, 4.5, 5);
        Assert.Equal(1, s.EmpoweredAttacks);
        Assert.Equal(own, broken.GetValueOrDefault(0));
        double before = s.MonsterLife(0);
        Use(s, 4.5, 7, 5, slot: 1, target: 0);
        Assert.True(s.MonsterLife(0) < before);
        Assert.Equal(0, s.EmpoweredAttacks);
        Assert.Equal(2 * own + 3 * each, broken[0]);
        Use(s, 7, 9.5, 5, slot: 1, target: 0);
        Assert.Equal(3 * own + 3 * each, broken[0]);
    }

    [Theory]
    [Trait("Confirms", Roar)]
    [InlineData(1, 19)]
    [InlineData(20, 85)]
    public void Its_cooldown_is_eight_seconds_and_an_endurance_charge_passes_it(int level, int mana)
    {
        if (!Ready) return;
        Assert.Equal(mana, Gem(Roar).At(level)!.Combat!.Mana);
        var s = World(level, Crowd(1));
        // When the last of them began.
        double Last() => Private<Dictionary<uint, double>>(s, "_warcriesAt").GetValueOrDefault(Slot());
        Use(s, 1, 2.5, 5);
        double first = Last();
        Assert.InRange(first, 0.9, 2.5);
        Use(s, 2.5, first + 7.7, 5);
        Use(s, first + 7.8, first + 7.95, 5);
        Assert.Equal(first, Last());
        Use(s, first + 8.1, first + 9.5, 5);
        double second = Last();
        Assert.InRange(second, first + 8, first + 9.5);
        s.GainCharges(ChargeTypePoe2.Endurance, 1, first + 9.5);
        Use(s, first + 10, first + 11.5, 5);
        double third = Last();
        Assert.InRange(third, first + 10, first + 11.5);
        Use(s, first + 12, first + 14, 5);
        Assert.Equal(third, Last());
    }

    // The warcry in its socket comes instead: no Rage, its own damage and area with what the roar adds.
    [Theory]
    [Trait("Confirms", Roar)]
    [InlineData(1, 30)]
    [InlineData(20, 87)]
    public void A_warcry_in_its_socket_is_triggered_instead_with_more_damage_and_area(int level, int increase)
    {
        if (!Ready) return;
        double radius = InstanceSessionPoe2.AreaCells(Gem(Seismic).Effect.Stat(Gem(Seismic).At(1)!.Combat, 0, "active_skill_base_area_of_effect_radius"));
        int beyond = (int)(radius * Math.Sqrt(1.5)) - 1;
        Assert.True(beyond > radius + 4);
        (double Near, double Far, int Rage) Dealt(bool inside)
        {
            double near = 0, far = 0;
            int rage = 0;
            for (Seed = 0; Seed < 40; Seed++)
            {
                var s = inside ? World(level, [Still(206, 200), Still(200 + beyond, 200)], Seismic) : World(1, [Still(206, 200), Still(200 + beyond, 200)], first: Seismic);
                Use(s, 1, 2.4, 5);
                near += Lost(s, 0) / 40; far += Lost(s, 1) / 40;
                rage += s.CurrentRage;
            }
            Seed = 0;
            return (near, far, rage);
        }
        var (alone, roared) = (Dealt(false), Dealt(true));
        Assert.True(alone.Near > 0);
        Assert.Equal(0, alone.Far);
        Assert.Equal(0, roared.Rage);
        Assert.Equal(alone.Near * (1 + increase / 100.0), roared.Near, alone.Near * 0.03);
        Assert.True(roared.Far > 0);
    }

    // The attacks that the socketed warcry empowers deal so much increased damage, too.
    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Roar)]
    [InlineData(1, 30)]
    [InlineData(20, 87)]
    public void Attacks_empowered_by_the_warcry_in_its_socket_deal_more_damage(int level, int increase)
    {
        if (!Ready) return;
        double Struck(bool inside)
        {
            double all = 0;
            for (Seed = 0; Seed < 80; Seed++)
            {
                var s = inside ? World(level, [Still(206, 200)], Infernal) : World(1, [Still(206, 200)], first: Infernal);
                s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
                s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1_000;   // whole numbers say little else
                Use(s, 1, 2.5, 5);
                Assert.Equal(1, s.EmpoweredAttacks);
                double before = s.MonsterLife(0);
                Use(s, 2.5, 5, 5, slot: 1, target: 0);
                all += before - s.MonsterLife(0);
            }
            Seed = 0;
            return all;
        }
        double plain = Struck(false);
        Assert.True(plain > 0);
        Assert.Equal(1 + increase / 100.0, Struck(true) / plain, 0.04);
    }
}
