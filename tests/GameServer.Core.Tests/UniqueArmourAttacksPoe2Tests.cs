using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.UniqueArmourUnarmedPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>Lines of unique helmets and gloves that change a hit by its target, or a melee skill (InstanceSessionPoe2.UniqueArmourAttacks.cs).</summary>
[Collection(SharedState.Name)]
public class UniqueArmourAttacksPoe2Tests : SharedState
{
    const uint Punch = Poe2StartingSkills.PunchId;
    static readonly Lazy<double> Fists = new(() => PlainAttackPoe2.Share("MeleeUnarmedPlayer", 100));     // of the fists' and the added damage
    static InstanceSessionPoe2 Bare(string? gem = null, string? weapon = null, params (string, int)[] stats) => UniqueArmourUnarmedPoe2Tests.World(null, gem, null, weapon, stats);
    static uint Gem => InstanceGemsPoe2.GemSkillId(0);
    static bool Off => !PresetWorldPoe2.Ready;

    sealed class Always(int value) : SteadyRandom(0) { public override int Next(int maxValue) => value; }

    static void Chill(InstanceSessionPoe2 s, double slow)
    {
        var a = WornStats.Call(s, "SpellAilmentOf", 0)!;
        a.GetType().GetField("Slow")!.SetValue(a, slow);
        a.GetType().GetField("ChillUntil")!.SetValue(a, 1000.0);
    }

    static readonly (string, int)[] Cold = [("attack_minimum_added_cold_damage", 100), ("attack_maximum_added_cold_damage", 100)];
    const string FireOfCold = "non_skill_cold_damage_%_to_gain_as_fire_per_1%_chill_effect_on_enemy";

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(0.2, 0, 0)]
    [InlineData(0.2, 1, 20)]
    [InlineData(0.305, 1, 30)]
    [InlineData(0.5, 1, 50)]
    [InlineData(0.2, 2, 40)]
    public void Cold_damage_is_gained_as_fire_by_the_chill_on_the_target(double slow, int each, int fire)
    {
        if (Off) return;
        int Attack(int increase = 0)
        {
            var s = Bare(stats: [.. Cold, (FireOfCold, each), ("fire_damage_+%", increase)]);
            Chill(s, slow);
            return Hit(s, Punch);
        }
        // The fists' 8 and 100 cold, by Punch's share; each of the three types is rolled whole and rounded down.
        void Deals(int parts, int dealt) => Assert.InRange(dealt, parts * Fists.Value - 1.5 * 3, parts * Fists.Value + 0.5 * 3);
        Deals(108 + fire, Attack());
        Deals(108 + 2 * fire, Attack(100));     // the increases of fire damage count for it
        int Spell(int percent)
        {
            var s = Bare(gem: "IceNovaPlayer", stats: [(FireOfCold, percent)]);
            Chill(s, slow);
            return Hit(s, Gem);
        }
        int plain = Spell(0);
        Assert.True(plain > 0);
        Assert.Equal(plain * (100 + fire) / 100.0, Spell(each), 1.0);
    }

    [Fact]
    public void A_share_of_the_physical_damage_of_hits_is_blood_loss()
    {
        if (Off) return;
        const string stat = "%_of_physical_hit_damage_you_deal_causes_additional_blood_loss";
        (string, int)[] physical = [.. Cold, ("attack_minimum_added_physical_damage", 992), ("attack_maximum_added_physical_damage", 992)];
        foreach (int percent in new[] { 0, 10, 50 })
        {
            var s = Bare(stats: [.. physical, (stat, percent)]);
            Assert.Equal(1100 * Fists.Value, Hit(s, Punch), 1.0);
            Assert.Equal(1000 * Fists.Value * percent / 100.0, s.MonsterBloodLoss(0), 0.5);
        }
        var spell = Bare(gem: "BoneBlastPlayer", stats: [(stat, 50)]);
        int lost = Hit(spell, Gem);
        Assert.True(lost > 0);
        Assert.Equal(lost * 0.5, spell.MonsterBloodLoss(0), 0.5);
        var ice = Bare(gem: "IceNovaPlayer", stats: [(stat, 10)]);
        Assert.True(Hit(ice, Gem) > 0);
        Assert.Equal(0, ice.MonsterBloodLoss(0));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(10, 9, 2)]
    [InlineData(10, 10, 0)]
    [InlineData(20, 19, 2)]
    [InlineData(20, 20, 0)]
    public void Aftershocks_leave_jagged_ground_by_their_chance(int chance, int roll, int grounds)
    {
        if (Off) return;
        // Tectonic Slams: a pair of aftershocks with every slam.
        var s = SlamSupportsPoe2Tests.World("Leap Slam", ["Tectonic Slams"], (212, 200));
        s.BonusPlayerStats["aftershocks_create_jagged_ground_chance_%"] = chance;
        s.MaimRandom = new Always(roll);
        SlamSupportsPoe2Tests.Slam(s, 0.2, 212, 200);
        double contact = SlamSupportsPoe2Tests.Losses(s, 0, 0.22, 1.6)[0].At;
        Assert.Empty(s.GroundEffectsNow);       // the slam itself leaves none
        SlamSupportsPoe2Tests.Losses(s, 0, 1.6, contact + 1);
        Assert.Equal(grounds, s.GroundEffectsNow.Count);
        foreach (var g in s.GroundEffectsNow) Assert.Equal(4.0, g.Ends - contact - 0.85, 0.02);
    }

    const string Reversed = "enemy_knockback_direction_is_reversed", Sunders = "inflict_sundered_armour_on_knock_back";

    // Bare hands of 1000 physical damage that knock back what bleeds.
    static InstanceSessionPoe2 Pusher(params (string, int)[] stats)
    {
        var s = Bare(stats: [("attack_minimum_added_physical_damage", 992), ("attack_maximum_added_physical_damage", 992),
            ("knockback_chance_%_against_bleeding_enemies_with_hits", 100), .. stats]);
        s.BleedMonster(0, 0.001, 1000, 0.9);
        return s;
    }

    [Fact]
    public void Knockback_can_go_towards_the_player()
    {
        if (Off) return;
        int Lands(params (string, int)[] stats)
        {
            var s = Pusher(stats);
            s.MonsterBodiesEnabled = false;     // the player beside it would be in its way
            Assert.Equal(1000 * Fists.Value, Hit(s, Punch), 1.0);
            for (double t = Now; t < Now + 0.3; t += 0.02) s.Tick(t);   // before the next strike pushes it back from the other side
            return s.MonsterCell(0, Now + 0.3).X;
        }
        Assert.True(Lands() > 205);
        Assert.True(Lands((Reversed, 1)) < 205, $"{Lands((Reversed, 1))} {Lands()}");
    }

    [Fact]
    public void Knocking_back_fully_broken_armour_sunders_it()
    {
        if (Off) return;
        // The damage of two hits, and until when the armour is sundered from the first on.
        (int First, int Second, double Seconds) Two(bool broken, params (string, int)[] stats)
        {
            var s = Pusher([(Reversed, 1), .. stats]);   // reversed: it stays in reach
            if (broken) WornStats.Set(s, "_armourFullyBrokenUntil", new Dictionary<int, double> { [0] = 1000 });
            int first = Hit(s, Punch), life = s.MonsterLife(0);
            double at = Now, t = at;
            s.Handle(Convert.FromHexString("01AC00"), at);      // the key is up: no second punch by itself
            for (; t < at + 1; t += 0.02) s.Tick(t);
            var c = s.MonsterCell(0, t);
            double until = Enumerable.Range(0, 4000).Select(n => at + n / 100.0).TakeWhile(x => x < at + 0.05 || s.MonsterSundered(0, x)).Last() - at;
            s.Handle(PresetWorldPoe2.UseOn(Punch, s.MonsterId(0), c.X, c.Y), t);
            for (double end = t + 4; t < end && s.MonsterLife(0) == life; t += 0.02) s.Tick(t);
            return (first, life - s.MonsterLife(0), until);
        }
        // Times Punch's share: its hit is whole before the broken armour's part and rounded down after it.
        void Deal(int first, int second, (int First, int Second, double Seconds) two)
        {
            Assert.Equal(first * Fists.Value, two.First, 2.01);
            Assert.Equal(second * Fists.Value, two.Second, 2.01);
        }
        Deal(1000, 1000, Two(false, (Sunders, 1)));
        Deal(1250, 1250, Two(true));
        var sundered = Two(true, (Sunders, 1));
        Deal(1250, 1500, sundered);      // 25 % for the broken armour and 25 % more of the same sum
        Assert.Equal(15, sundered.Seconds, 0.1);
        var longer = Two(true, (Sunders, 1), ("armour_break_and_sundered_armour_duration_+%", 100), ("broken_armour_and_sundered_armour_debuff_effect_+%", 100));
        Deal(1500, 2000, longer);
        Assert.Equal(30, longer.Seconds, 0.1);
    }

    // What the client asks the player for on its own: it is told while the item is worn, and that it is gone after.
    [Theory]
    [InlineData(Reversed, 0xa10, 1)]
    [InlineData("extra_gore", 0x423, 1)]
    [InlineData("blood_price_extra_blood", 0x6a99, 1)]
    [InlineData("footstep_effect_variation", 0x54b, 119)]
    [InlineData("lightning_coil_replace_damage_hit_effect_index", 0x595f, 110)]
    [InlineData("use_thunderfist_art_variation", 0x58b5, 1)]
    [InlineData("cannon_ball_footsteps", 0x588d, 1)]
    [InlineData("has_gloomform_visuals", 0x6afa, 1)]
    [InlineData("banished_knight_armour_break_art_variation", 0x2277, 1)]
    public void The_client_is_told_the_stats_it_shows_itself(string stat, uint key, int value)
    {
        if (Off) return;
        int Told(params (string, int)[] stats)
        {
            var s = Bare(weapon: PlayerStatBenchPoe2.BaseOf(5), stats: stats);
            return ((PlayerObjectPoe2)SkillsEastWorldPoe2.Field(s, "_player")!).Stats!.FirstOrDefault(x => x.Key == key).Value;
        }
        Assert.Equal((0, value), (Told(), Told((stat, value))));
    }

    [Fact]
    public void Shocked_ground_is_dropped_while_moving()
    {
        if (Off) return;
        const string stat = "unique_boots_secondary_ground_shock_while_moving";
        InstanceSessionPoe2 Walker(int worn)
        {
            var s = Bare(stats: [(stat, worn)]);
            s.GroundEffectsEnabled = true;
            return s;
        }
        var still = Walker(1);
        for (double t = 1; t < 4; t += 0.05) still.Tick(t);
        Assert.Empty(still.GroundEffectsNow);                 // only while moving
        foreach (int worn in new[] { 0, 1 })
        {
            var s = Walker(worn);
            // 10 cells a second past the monster at (205, 200), for 3 seconds.
            for (double t = 1; t < 4; t += 0.05) { s.Walk.Place(200 + (int)((t - 1) * 10), 200, t); s.Tick(t); }
            var lying = s.GroundEffectsNow.ToList();
            if (worn == 0) { Assert.Empty(lying); Assert.Equal(1, s.MonsterShockFactor(0, 4), 6); continue; }
            Assert.InRange(lying.Count, 4, 6);
            Assert.All(lying, g => Assert.Equal("ShockedGround", g.Type));
            Assert.Equal(1.2, s.MonsterShockFactor(0, 4), 6);   // BaseShockMagnitude 20
            double first = lying.Min(g => g.Ends);
            Assert.InRange(first, 9.5, 10);                     // laid half a second after the first look, and for 8 seconds
            for (double t = 4; t < 13; t += 0.05) s.Tick(t);
            Assert.Empty(s.GroundEffectsNow);
        }
    }

    [Fact]
    public void Warcries_explode_the_corpses_in_their_area()
    {
        if (Off) return;
        // The corpse at (205, 200); one enemy beside it, one that no explosion reaches, and a corpse the warcry does not reach.
        (int Beside, int Far, int Corpses) Cry(int share)
        {
            var s = ItemWorldPoe2.World([], monsters: ItemWorldPoe2.Dummies(null, (205, 200), (212, 200), (260, 260), (262, 260)),
                gems: [new SavedGem(PlayerStatBenchPoe2.GemOf("InfernalCryPlayer").Hash, 1, 0)]);
            s.BonusPlayerStats["corpses_in_your_area_of_effect_explode_dealing_%_maximum_life_physical_damage_on_warcry"] = share;
            s.Arrange("wear", 0.01, PlayerStatBenchPoe2.BaseOf(5));
            s.Arrange("mana", 0.01, "on");
            WornStats.SetMonsterLife(s, 0, 0);
            WornStats.SetMonsterLife(s, 3, 0);
            s.Tick(0.9);
            int beside = s.MonsterLife(1), far = s.MonsterLife(2);
            s.Handle(PresetWorldPoe2.UseAt(Gem, 5, 0), 1);
            for (double t = 1; t < 4; t += 1 / 30.0) s.Tick(t);
            return (beside - s.MonsterLife(1), far - s.MonsterLife(2), ((System.Collections.ICollection)WornStats.Call(s, "AllCorpses", 4.0)!).Count);
        }
        Assert.Equal((0, 0, 2), Cry(0));
        Assert.Equal((10_000_000, 0, 1), Cry(10));      // a tenth of 100 million
        Assert.Equal((20_000_000, 0, 1), Cry(20));
    }

    // The seconds from a slam to its aftershock.
    static double Fuse(params (string, int)[] stats)
    {
        var s = Bare(gem: "EarthquakePlayer", weapon: PlayerStatBenchPoe2.BaseOf(5), stats: stats);
        Assert.True(Hit(s, Gem) > 0);
        double from = Now, t = from;
        s.Handle(Convert.FromHexString("01AC00"), from);
        for (int life = s.MonsterLife(0); t < from + 6 && s.MonsterLife(0) == life; t += 0.01) s.Tick(t);
        return t - from;
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(-25, 3)]
    [InlineData(-75, 1)]
    public void Melee_skills_detonate_sooner(int change, double seconds)
    {
        if (Off) return;
        Assert.Equal(seconds, Fuse(("melee_skill_detonation_time_+%", change)), 0.05);
        Assert.Equal(seconds, Fuse(("skill_detonation_time_+%", change)), 0.05);
    }

    // The action of the Explosive Spear counts its 2.5 seconds by the record; it is no melee skill.
    [Fact]
    public void The_record_of_a_skill_has_the_changed_fuse()
    {
        if (Off) return;
        int Record(params (string, int)[] stats) => Bare(gem: "ExplosiveSpearPlayer", weapon: PlayerStatBenchPoe2.BaseOf(5), stats: stats).PlayerSkills.Single(r => r.Id == Gem)
            .SkillStats!.FirstOrDefault(x => x.Key == Poe2SkillRecordStats.DetonationTimeStat).Value;
        Assert.Equal((2500, 1875, 2500), (Record(), Record(("skill_detonation_time_+%", -25)), Record(("melee_skill_detonation_time_+%", -25))));
    }
}
