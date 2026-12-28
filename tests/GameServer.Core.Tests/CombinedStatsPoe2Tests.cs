using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Stats and rules that several kinds of source share (passives, supports, skills): each source counts once.
public class CombinedStatsPoe2Tests : SkillSurveyKitPoe2
{
    // The support's multiplier first, whole points, then the efficiency as a divisor.
    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void A_support_and_a_passive_change_a_minions_reservation_once_each(int efficiency)
    {
        if (!HitSupports) return;
        var gem = GemNamed("Skeletal Sniper");
        int each = gem.At(20)!.Combat!.Reservation;
        (int Spirit, int Minions) Reserved(string? support)
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch,
                support is null ? [new(gem.Hash, 20, 0)] : [new(gem.Hash, 20, 0), new(GemNamed(support).Hash, 1, 0, 0)], [Still(400, 200, Many)]);
            s.CombatRules = true;
            if (efficiency != 0) s.BonusPlayerStats["base_spirit_reservation_efficiency_+%"] = efficiency;
            for (double t = 0.02; t < 1.5; t += Frame) s.Tick(t);
            return (s.SpiritReserved, s.MinionIds.Count());
        }
        foreach (var (support, percent) in new[] { ((string?)null, 100), ("Hulking Minions", 130) })
        {
            var (spirit, minions) = Reserved(support);
            Assert.True(minions > 0);
            Assert.Equal((int)Math.Round(each * percent / 100 / (1 + efficiency / 100.0), MidpointRounding.AwayFromZero) * minions, spirit);
        }
    }

    // Lord of the Wilds halves the efficiency of what is no minion skill, once, beside the increases' one sum.
    [Fact]
    public void Lord_of_the_Wilds_halves_the_efficiency_once()
    {
        if (!HitSupports) return;
        var stats = new Dictionary<string, int> { ["keystone_lord_of_the_wilds"] = 1, ["base_spirit_reservation_efficiency_+%"] = 20, ["base_reservation_efficiency_+%"] = 5 };
        Assert.Equal(0.625, Poe2PassiveStats.ReservationEfficiency(stats, ["Persistent"]), 6);
        Assert.Equal(1.25, Poe2PassiveStats.ReservationEfficiency(stats, ["CreatesMinion", "Persistent"]), 6);
    }

    [Fact]
    public void Recharge_rate_and_maximum_fire_resistance_count_once()
    {
        if (!HitSupports) return;
        (double Recharge, int Fire) Of(int recharge, int fire)
        {
            var s = Armed("Mace Strike", null);
            if (recharge != 0) s.BonusPlayerStats["energy_shield_recharge_rate_+%"] = recharge;
            if (fire != 0) s.BonusPlayerStats["base_maximum_fire_damage_resistance_%"] = fire;
            return ((double)WornStats.Call(s, "RechargeFactor", 1.0)!, (((int, int Maximum))WornStats.Call(s, "ResistanceSumsLocked", Poe2DamageType.Fire, 1.0)!).Maximum);
        }
        var (plain, more) = (Of(0, 0), Of(30, 5));
        Assert.Equal(plain.Recharge + 0.3, more.Recharge, 6);
        Assert.Equal(plain.Fire + 5, more.Fire);
    }

    // The client's share does not stop at the limit (0x1401c9cb0, 0x140660200): 25 of 20 cells is 50 - 140 x 1.5625.
    [Fact]
    public void A_knockback_past_its_limit_goes_on_falling()
    {
        Assert.Equal(-168, InstanceSessionPoe2.GenericKnockbackPercent(50, -90, 20, 1, 25, 0));
        if (HitSupports) Assert.Equal(0, PushedBy("Ice Nova", null, 25), 1);
    }

    // The increases of a support, of the player and of the grenade are one sum; Short Fuse's own factor stands beside it.
    [Theory]
    [InlineData("Long Fuse I", 20, 0, 3 * 1.7)]
    [InlineData("Long Fuse I", 20, -30, 3 * 1.4)]
    [InlineData("Short Fuse I", 20, 0, 3 * 1.2 * 0.6)]
    [InlineData("Short Fuse I", 20, 30, 3 * 1.5 * 0.6)]
    public void A_fuse_counts_its_support_and_the_players_increases_once_each(string support, int grenade, int detonation, double fuse)
    {
        if (!HitSupports) return;
        double Hits(string? with, int own, int all)
        {
            var s = Armed("Explosive Grenade", with);
            (s.BonusPlayerStats["grenade_fuse_duration_+%"], s.BonusPlayerStats["skill_detonation_time_+%"]) = (own, all);
            double at = Strike(s, 0.5, 12, _ => s.MonsterLife(0) < Many);
            Assert.False(double.IsNaN(at));
            return at;
        }
        Assert.Equal(fuse - 3, Hits(support, grenade, detonation) - Hits(null, 0, 0), 0.05);
    }

    // Twice the power by the player, half of it by Echoing Cry.
    [Fact]
    public void A_warcrys_power_counts_the_players_increase_and_Echoing_Cry_once_each()
    {
        if (!HitSupports) return;
        int Empowers(string? support, int increase)
        {
            var (s, at) = Crier("Infernal Cry", support, MonsterRarity.Rare, 5, 6);
            if (increase != 0) s.BonusPlayerStats["warcry_monster_power_+%"] = increase;
            Assert.True(Cries(s, at));
            return s.EmpoweredAttacks;
        }
        int plain = Empowers(null, 0);
        Assert.True(plain > 0);
        Assert.InRange(Empowers(null, 100), 2 * plain, 2 * plain + 1);
        Assert.Equal(plain, Empowers("Echoing Cry", 100));
    }

    [Theory]
    [InlineData(0, 0, 1.25)]
    [InlineData(20, 0, 1.45)]
    [InlineData(0, 100, 2.5)]      // more would fill the life
    public void A_remnant_counts_its_support_and_the_players_effect_in_one_sum_and_gives_twice_by_chance(int effect, int twice, double more)
    {
        if (!HitSupports) return;
        double life = GemNamed("Life Remnants").At(20)!.Combat!.Sets![0].Stats["life_remnants_gain_per_globe"];
        double Of(string? support, int own, int chance)
        {
            var s = Remnant(support, 1);
            (s.BonusPlayerStats["remnant_effect_+%"], s.BonusPlayerStats["created_remnants_have_%_chance_to_duplicate_pick_up_results"]) = (own, chance);
            return Gained(s, 8, false);
        }
        double gained = Of("Remnant Potency", effect, twice) - Of(null, 0, 0);
        Assert.InRange(gained, life * (more - 1) - 2.5, life * (more - 1) + 2.5);
    }
}
