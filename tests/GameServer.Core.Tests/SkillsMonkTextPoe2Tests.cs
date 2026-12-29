using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;
using static GameServer.Core.Tests.SkillsMonkWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The lines that the texts of the Monk's gems have in common, each in a fight at gem level 1 and 20 against the gem's data:
/// cost, attack speed, damage conversion, share of the weapon's damage, dash range, radius.</summary>
public class SkillsMonkTextPoe2Tests
{
    const string Resist = "base_{0}_damage_resistance_%";

    static Poe2Monster Resisting(int x, int y, string type) => Still(x, y) with
    {
        Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { [string.Format(Resist, type)] = 75 }),
    };

    // Under the combat rules (as the Gateway runs): each type of the damage meets its own resistance.
    static InstanceSessionPoe2 Fight(string[] gems, int level, int seed, int quality, params Poe2Monster[] monsters)
    {
        var s = Monk(gems, level, seed, quality, monsters);
        s.CombatRules = true;
        return s;
    }

    static Poe2Gems.Combat Combat(string id, int level) => Gem(id).At(level)!.Combat!;

    [Theory]
    [InlineData("KillingPalmPlayer")]
    [InlineData("FallingThunderPlayer")]
    [InlineData("GlacialCascadePlayer")]
    [InlineData("FrozenLocusPlayer")]
    [InlineData("StaggeringPalmPlayer")]
    [InlineData("GaleStrikePlayer")]
    [InlineData("TempestFlurryPlayer")]
    [InlineData("IceStrikePlayer")]
    [InlineData("VaultingImpactPlayer")]
    [InlineData("SiphoningStrikePlayer")]
    [InlineData("StormWavePlayer")]
    [InlineData("WaveOfFrostPlayer")]
    [InlineData("ShatteringPalmPlayer")]
    [InlineData("WhirlingAssaultPlayer")]
    [InlineData("HandOfChayulaPlayer")]
    [InlineData("FlickerStrikePlayer")]
    public void An_attack_costs_its_mana_and_takes_its_time(string id)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var s = Fight([id], level, 1, 0, Still(204, 200));
            s.Arrange("mana", 0.01, "off");
            s.Tick(1);
            int before = s.PlayerMana;
            s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 204, 200), 1);
            s.Tick(1);
            Assert.Equal(Combat(id, level).Mana, before - s.PlayerMana);
            var c = Combat(id, level);
            double expected = Math.Max(Gem(id).Effect.Stat(c, 0, "skill_minimum_use_time_ms"), BaseMs(id, level) / (1 + c.AttackSpeed / 100.0)) / 1000;
            Assert.InRange((double)Field(s, "_attackFreeAt")! - 1, expected * 0.97, expected * 1.03);
        }
    }

    // The weapon's time, or the skill's own beside it.
    static double BaseMs(string id, int level) =>
        Staff.Weapon!.AttackMs + Combat(id, level).AddedAttackMs;

    // Three quarters of the part of a type are gone with a resistance of 75 %.
    static void IsOfType(string type, double percent, Func<int, Func<int, int, Poe2Monster>, double> hit) =>
        Assert.InRange(1 - Mean(k => hit(k, (x, y) => Resisting(x, y, type))) / Mean(k => hit(k, (x, y) => Still(x, y))), percent / 100 * 0.75 - 0.03, percent / 100 * 0.75 + 0.03);

    [Theory]
    [InlineData("FallingThunderPlayer", "lightning")]
    [InlineData("GlacialCascadePlayer", "cold")]
    [InlineData("TempestFlurryPlayer", "lightning")]
    [InlineData("IceStrikePlayer", "cold")]
    [InlineData("StormWavePlayer", "lightning")]
    [InlineData("WaveOfFrostPlayer", "cold")]
    [InlineData("ShatteringPalmPlayer", "cold")]
    [InlineData("HandOfChayulaPlayer", "chaos")]
    public void The_first_hit_converts_its_share_of_the_physical_damage(string id, string type)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
            IsOfType(type, Data(id, level, 0, $"active_skill_base_physical_damage_%_to_convert_to_{type}"),
                (seed, at) => Use(Fight([id], level, seed, 0, at(206, 200)), 1, 3, target: 0, monsters: 1)[0].Life);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Falling_Thunders_projectiles_pierce_all_and_are_lightning(int level)
    {
        if (!Ready) return;
        const string id = "FallingThunderPlayer";
        // Past the cone, one behind the other; aimed within its own distance, or she would go up to them (the moving clip).
        InstanceSessionPoe2 Charged(int seed, params Poe2Monster[] monsters)
        {
            var s = Fight([id], level, seed, 0, monsters);
            Charge(s, 1, 0.9);
            return s;
        }
        Assert.Equal([0, 1, 2], Use(Charged(1, Still(250, 200), Still(256, 200), Still(262, 200)), 1, 4, x: 12, monsters: 3).Select(l => l.Monster).Distinct().Order());
        IsOfType("lightning", Data(id, level, 1, "active_skill_base_physical_damage_%_to_convert_to_lightning"),
            (seed, at) => Use(Charged(seed, at(250, 200)), 1, 4, x: 12, monsters: 1)[0].Life);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_further_parts_convert_what_the_strike_and_they_themselves_do(int level)
    {
        if (!Ready) return;
        const string Convert = "active_skill_base_physical_damage_%_to_convert_to_";
        IsOfType("cold", Data("GlacialCascadePlayer", level, 1, Convert + "cold"), (seed, at) => Use(Fight(["GlacialCascadePlayer"], level, seed, 0, at(258, 200)), 1, 3.9, x: 40, monsters: 1)[0].Life);
        IsOfType("lightning", Data("SiphoningStrikePlayer", level, 1, Convert + "lightning"), (seed, at) =>
        {
            var s = Fight(["SiphoningStrikePlayer"], level, seed, 0, Still(206, 200), at(206, 218));
            Shock(s, 0, 100);
            return Use(s, 1, 1.9, target: 0, monsters: 2).First(l => l.Monster == 1).Life;
        });
        IsOfType("cold", Data("FrozenLocusPlayer", level, 1, Convert + "cold"), (seed, at) =>
        {
            var s = Fight(["FrozenLocusPlayer"], level, seed, 0, at(206, 200));
            Use(s, 1, 3, x: 10);
            int before = (int)s.MonsterLife(0);
            Call(s, "StrikeStanding", ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>().Single(), 100_000, 100_000, 3.0);
            return before - (int)s.MonsterLife(0);
        });
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("KillingPalmPlayer")]
    [InlineData("FallingThunderPlayer")]
    [InlineData("StaggeringPalmPlayer")]
    [InlineData("IceStrikePlayer")]
    [InlineData("TempestFlurryPlayer")]
    [InlineData("SiphoningStrikePlayer")]
    [InlineData("VaultingImpactPlayer")]
    [InlineData("GlacialCascadePlayer")]
    [InlineData("GaleStrikePlayer")]
    [InlineData("WaveOfFrostPlayer")]
    [InlineData("HandOfChayulaPlayer")]
    [InlineData("StormWavePlayer")]
    [InlineData("WhirlingAssaultPlayer")]
    [InlineData("ShatteringPalmPlayer")]
    [InlineData("FlickerStrikePlayer")]
    public void The_first_hit_deals_its_levels_share(string id)
    {
        if (!Ready) return;
        // Against a strike that deals another share: the weapon's damage is the same, so an amount wrong at both levels shows too.
        foreach (int level in new[] { 1, 20 })
        {
            string other = id == "IceStrikePlayer" ? "StaggeringPalmPlayer" : "IceStrikePlayer";
            double Hit(string gem, int seed) => Use(Fight([gem], level, seed, 0, Still(206, 200)), 1, 3, target: 0, monsters: 1)[0].Life;
            double expected = Share(id, level, 0) / Share(other, level, 0);
            Assert.InRange(Mean(k => Hit(id, k), 80) / Mean(k => Hit(other, k), 80), expected * 0.92, expected * 1.08);
        }
    }

    [Theory]
    [InlineData("KillingPalmPlayer")]
    [InlineData("StaggeringPalmPlayer")]
    [InlineData("SiphoningStrikePlayer")]
    [InlineData("ShatteringPalmPlayer")]
    [InlineData("HandOfChayulaPlayer")]
    [InlineData("IceStrikePlayer")]
    public void It_dashes_as_far_as_its_range_and_walks_the_rest(string id)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            double At(int x) => Use(Fight([id], level, 1, 0, Still(x, 200)), 1, 6, target: 0, monsters: 1)[0].At;
            int dash = Data(id, level, 0, "base_melee_dash_range");
            double near = At(205);
            Assert.InRange(At(200 + dash) - near, -0.02, 0.02);
            Assert.True(At(200 + dash + 45) - near > 0.15);       // it walked up first
        }
    }

    [Theory]
    [InlineData("VaultingImpactPlayer")]
    [InlineData("WaveOfFrostPlayer")]
    [InlineData("StormWavePlayer")]
    [InlineData("GaleStrikePlayer")]
    public void It_reaches_its_radius_and_no_farther(string id)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            int radius = (int)InstanceSessionPoe2.AreaCells(Data(id, level, 0, "active_skill_base_area_of_effect_radius"));
            // Vaulting Impact's is round the place it lands, 20 cells ahead.
            int from = id == "VaultingImpactPlayer" ? 220 : 200;
            // Storm Wave's fissure ends round, by its width (inferred).
            int over = id == "StormWavePlayer" ? 20 : 9;
            var s = Fight([id], level, 1, 0, Still(from + radius - 2, 200), Still(from + radius + over, 200));
            Assert.Equal([0], Use(s, 1, 4, x: 20, monsters: 2).Select(l => l.Monster).Distinct());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Killing_and_Staggering_Palm_go_on_to_what_they_can_finish(int level)
    {
        if (!Ready) return;
        foreach (string id in new[] { "KillingPalmPlayer", "StaggeringPalmPlayer" })
        {
            var s = Fight([id], level, 1, 0, Still(206, 200), Still(216, 206), Still(210, 214));
            // Two of the three can be finished; the third is left alone.
            foreach (int i in new[] { 0, 1 })
                if (id == "KillingPalmPlayer") SetLife(s, i, Many / 100 * 4);
                else Prime(s, i, 1);
            var lost = Use(s, 1, 4, target: 0, monsters: 3);
            Assert.Equal([0, 1], lost.Select(l => l.Monster).Distinct().Order());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Staggering_Forces_projectile_pierces_all(int level)
    {
        if (!Ready) return;
        var s = Fight(["StaggeringPalmPlayer", "IceStrikePlayer"], level, 1, 0, Still(206, 200), Still(228, 200), Still(234, 200), Still(240, 200));
        Prime(s, 0, 1);
        Use(s, 1, 4, target: 0);
        var lost = Use(s, 4, 5.4, target: 0, monsters: 4, skill: SkillAt(1));
        Assert.Equal([1, 2, 3], lost.Where(l => l.Monster > 0).Select(l => l.Monster).Order());     // each of them once
    }

    // The use of the given part of a sequence (0, 1, 2 ...), after the ones before it without a pause: the life it takes, and how long it lasts.
    static (double Life, double Seconds) Part(InstanceSessionPoe2 s, int part)
    {
        double t = 1;
        for (int k = 0; ; k++)
        {
            s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 206, 200), t);
            Assert.Equal(k, s.ComboPart);
            double end = (((uint, int, double End)?)Field(s, "_comboStrike"))!.Value.End;
            int before = (int)s.MonsterLife(0);
            for (double at = t; at < end; at += 0.005) s.Tick(at);
            if (k == part) return (before - (int)s.MonsterLife(0), end - t);
            t = end + 0.01;
        }
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("IceStrikePlayer", "cold", 2, 1)]
    [InlineData("IceStrikePlayer", "cold", 2, 20)]
    [InlineData("TempestFlurryPlayer", "lightning", 3, 1)]
    [InlineData("TempestFlurryPlayer", "lightning", 3, 20)]
    public void The_final_strike_converts_its_own_share_and_takes_its_own_time(string id, string type, int last, int level)
    {
        if (!Ready) return;
        {
            int final = Data(id, level, 0, "statset_index_for_final_animation_combo_index");
            IsOfType(type, Data(id, level, final, $"active_skill_base_physical_damage_%_to_convert_to_{type}"), (seed, at) => Part(Fight([id], level, seed, 0, at(206, 200)), last).Life);
            double less = 1 + Data(id, level, final, "supplementary_stat_container_attack_speed_+%_final") / 100.0;
            double first = Part(Fight([id], level, 1, 0, Still(206, 200)), 0).Seconds;
            Assert.InRange(Part(Fight([id], level, 1, 0, Still(206, 200)), last).Seconds, first / less * 0.97, first / less * 1.03);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Tempest_Flurrys_third_use_takes_its_own_time(int level)
    {
        if (!Ready) return;
        const string id = "TempestFlurryPlayer";
        double less = 1 + Data(id, level, 1, "supplementary_stat_container_attack_speed_+%_final") / 100.0, first = Part(Fight([id], level, 1, 0, Still(206, 200)), 0).Seconds;
        Assert.InRange(Part(Fight([id], level, 1, 0, Still(206, 200)), 2).Seconds, first / less * 0.97, first / less * 1.03);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gathering_Storms_dash_and_shockwave_convert_what_they_say(int level)
    {
        if (!Ready) return;
        const string id = "GatheringStormPlayer", Convert = "active_skill_base_physical_damage_%_to_convert_to_lightning";
        double Of(SkillsEastPerfectTimingPoe2Tests.When when, int seed, Poe2Monster m) =>
            SkillsEastPerfectTimingPoe2Tests.Hold(Fight([id], level, seed, 0, m), when, 1, target: null, x: 60).Lost.Sum(l => (double)l.Life);
        IsOfType("lightning", Data(id, level, 0, Convert), (seed, at) => Of(SkillsEastPerfectTimingPoe2Tests.When.Early, seed, at(203, 200)));
        // Perfectly timed, the dash and one shockwave strike it.
        double dash = Share(id, level, 1), wave = Share(id, level, 2);
        IsOfType("lightning", (dash * Data(id, level, 1, Convert) + wave * Data(id, level, 2, Convert)) / (dash + wave),
            (seed, at) => Of(SkillsEastPerfectTimingPoe2Tests.When.Late, seed, at(203, 200)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Frozen_Locus_bursts_as_far_as_its_radius(int level)
    {
        if (!Ready) return;
        int radius = (int)InstanceSessionPoe2.AreaCells(Data("FrozenLocusPlayer", level, 1, "active_skill_base_area_of_effect_radius"));
        // Where the crystal stands, then the same again with an enemy just inside and one outside.
        var probe = Fight(["FrozenLocusPlayer"], level, 1, 0);
        Use(probe, 1, 3, x: 10);
        var c = Assert.Single(probe.StandingObjects).Cell;
        var s = Fight(["FrozenLocusPlayer"], level, 1, 0, Still(c.X, c.Y + radius - 2), Still(c.X, c.Y + radius + 9));
        Use(s, 1, 3, x: 10);
        int[] before = [(int)s.MonsterLife(0), (int)s.MonsterLife(1)];
        Call(s, "StrikeStanding", ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>().Single(), 100_000, 100_000, 3.0);
        Assert.True(s.MonsterLife(0) < before[0]);
        Assert.Equal(before[1], (int)s.MonsterLife(1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Vaulting_Impact_does_not_daze_with_the_staffs_chance_either(int level)
    {
        if (!Ready) return;
        var type = ItemWorldPoe2.Types.Values.First(t => t.Wieldable == 16 && t.Implicits is { } own && own.Any(m => m.Stats[0].Id == "local_weapon_daze_chance_%"));
        var chance = type.Implicits!.First(m => m.Stats[0].Id == "local_weapon_daze_chance_%");
        var staff = ItemWorldPoe2.Item(type, implicits: [new SavedMod(chance.Hash, [chance.Stats[0].Max])]) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
        bool Dazes(string id)
        {
            var s = ItemWorldPoe2.World([staff], CharacterClass.Monk, [Still(210, 200)], [new SavedGem(Gem(id).Hash, level, 0)], roll: 0.5);
            s.MaimRandom = new ItemWorldPoe2.Always(0);
            Assert.NotEmpty(Use(s, 1, 3, target: 0, monsters: 1));
            return s.MonsterDazed(0, 3);
        }
        Assert.True(Dazes("IceStrikePlayer"));
        Assert.False(Dazes("VaultingImpactPlayer"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Killing_Palm_gives_its_charges_for_a_Unique_and_no_more(int level)
    {
        if (!Ready) return;
        var s = Fight(["KillingPalmPlayer"], level, 1, 0, Still(210, 200, rarity: MonsterRarity.Unique));
        s.BonusPlayerStats["max_power_charges"] = 5;                  // room for more than it gives
        SetLife(s, 0, Many / 100 * 4);
        Use(s, 1, 4, target: 0);
        Assert.Equal(0, (int)s.MonsterLife(0));
        Assert.Equal(Data("KillingPalmPlayer", level, 0, "skill_grant_X_power_charges_against_unique_monsters"), s.Charges(ChargeTypePoe2.Power, 4));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Staggering_Force_fires_its_number_of_projectiles(int level)
    {
        if (!Ready) return;
        var s = Fight(["StaggeringPalmPlayer", "IceStrikePlayer"], level, 1, 0, Still(206, 200));
        Prime(s, 0, 1);
        Use(s, 1, 4, target: 0);
        var shots = (System.Collections.ICollection)Field(s, "_skillProjectiles")!;
        int most = 0;
        Use(s, 4, 5.4, target: 0, monsters: 1, skill: SkillAt(1), each: _ => most = Math.Max(most, shots.Count));
        Assert.Equal(PresetWorldPoe2.Gems.Triggered("StaggeringPalmProjectilePlayer")!.Effect.Stat(null, 0, "base_number_of_projectiles"), most);
    }

    [Theory]
    [InlineData("IceStrikePlayer", 2)]
    [InlineData("TempestFlurryPlayer", 3)]
    public void The_final_strike_reaches_farther(string id, int last)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            // Swings at the ground: how far away each part still strikes an enemy.
            bool Strikes(int part, int x)
            {
                var s = Fight([id], level, 1, 0, Still(x, 200));
                s.ClipMoves = false;   // each strike from the same place: its clip's step at the ground is not the reach
                double t = 1;
                for (int k = 0; ; k++)
                {
                    s.Handle(PresetWorldPoe2.UseAt(Skill, 5, 0), t);
                    Assert.Equal(k, s.ComboPart);
                    double end = (((uint, int, double End)?)Field(s, "_comboStrike"))!.Value.End;
                    int before = (int)s.MonsterLife(0);
                    for (double at = t; at < end; at += 0.005) s.Tick(at);
                    if (k == part) return (int)s.MonsterLife(0) < before;
                    t = end + 0.01;
                }
            }
            int Farthest(int part) => Enumerable.Range(205, 40).Last(x => Strikes(part, x));
            int final = Data(id, level, 0, "statset_index_for_final_animation_combo_index"), more = Gem(id).Effect.Sets![final].Stats["melee_range_+"];     // beside the main set's
            // Tempest Flurry's is a circle round a point 139 units ahead (its clip's pattern), the others' ranges are from the player.
            double ahead = id == "TempestFlurryPlayer" ? 139 / Poe2AnimationClock.UnitsPerCell : 0;
            Assert.InRange(Farthest(last) - Farthest(0) - ahead, more - 1.5, more + 1.5);
        }
    }

    static double ShockedUntil(InstanceSessionPoe2 s, int i)
    {
        object a = Call(s, "SpellAilmentOf", i)!;
        return (double)a.GetType().GetField("ShockUntil")!.GetValue(a)!;
    }

    // The ailment threshold of every monster level (without the table it is the monster's life).
    static void Threshold(InstanceSessionPoe2 s, int threshold) =>
        s.HitTypes = new([.. Enumerable.Repeat((0, threshold), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Storm_Wave_shocks_twice_as_often(int level)
    {
        if (!Ready) return;
        const string id = "StormWavePlayer";
        double lightning = Data(id, level, 0, "active_skill_base_physical_damage_%_to_convert_to_lightning") / 100.0, more = 1 + Data(id, level, 0, "active_skill_shock_chance_+%_final") / 100.0;
        // One hit of a seed: its lightning damage, and whether it shocks.
        (bool Shocks, double Lightning) Hit(int seed, int threshold)
        {
            var s = Fight([id], level, seed, 0, Still(210, 200));
            Threshold(s, threshold);
            int life = Use(s, 1, 2.2, monsters: 1)[0].Life;
            return (ShockedUntil(s, 0) > 1, life * lightning);
        }
        // A threshold against which the hits' own chance is about a sixth, so that twice that is far from certain.
        int threshold = (int)(Mean(k => Hit(k, 1_000_000).Lightning, 20) * Poe2CombatRules.ShockChanceMultiplier / 100 * 6);
        const int Hits = 600;
        var hits = new (bool Shocks, double Lightning)[Hits + 1];                 // both are asked of the same hits
        Parallel.For(1, Hits + 1, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k => hits[k] = Hit(k, threshold));
        double expected = Mean(k => hits[k].Lightning, Hits) / threshold * Poe2CombatRules.ShockChanceMultiplier / 100 * more;
        double found = Mean(k => hits[k].Shocks ? 1 : 0, Hits);
        Assert.InRange(expected, 0.15, 0.6);
        Assert.InRange(found / expected, 0.8, 1.2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Siphoning_Strike_knocks_back_and_stuns_more_and_never_shocks(int level)
    {
        if (!Ready) return;
        const string id = "SiphoningStrikePlayer", other = "IceStrikePlayer";
        (int Pushed, double Stun, bool Shocked) Of(string gem, int seed)
        {
            var s = Fight([gem], level, seed, 0, Still(204, 200, rarity: MonsterRarity.Unique));
            s.StunBar = true;
            int life = Use(s, 1, 2.2, target: 0, monsters: 1)[0].Life;
            // Lightning damage far beyond the monster's threshold: a skill that can shock does.
            var low = Fight([gem], level, seed, 0, Still(204, 200));
            Threshold(low, 100);
            low.BonusPlayerStats["attack_minimum_added_lightning_damage"] = low.BonusPlayerStats["attack_maximum_added_lightning_damage"] = 100_000;
            Use(low, 1, 2.2, target: 0);
            return (s.MonsterCell(0, 2.2).X - 204, s.MonsterStunShare(0) / life, ShockedUntil(low, 0) > 1);
        }
        var (pushed, _, shocked) = Of(id, 1);
        var (still, _, control) = Of(other, 1);
        Assert.True(pushed > 0);
        Assert.Equal(0, still);
        Assert.Equal((false, true), (shocked, control));
        // Only the physical part of a hit takes the physical damage's more of stun, its cold part builds up none, and the two convert differently.
        const string Convert = "active_skill_base_physical_damage_%_to_convert_to_";
        double Physical(string gem) => 1 + (StunPoe2.PlayerPhysicalMore - 1) * (1 - Gem(gem).Effect.Sets![0].Stats.Where(x => x.Key.StartsWith(Convert)).Sum(x => x.Value) / 100.0)
            - Gem(gem).Effect.Sets![0].Stats.GetValueOrDefault(Convert + "cold") / 100.0;
        double more = (1 + Data(id, level, 0, "active_skill_hit_damage_stun_multiplier_+%_final") / 100.0) * Physical(id) / Physical(other);
        Assert.InRange(Mean(k => Of(id, k).Stun) / Mean(k => Of(other, k).Stun), more * 0.93, more * 1.07);
    }

    [Theory]
    [InlineData("SiphoningStrikePlayer")]
    [InlineData("GatheringStormPlayer")]
    [InlineData("TempestFlurryPlayer")]
    [InlineData("WhirlingAssaultPlayer")]
    public void The_client_gets_its_added_melee_range(string id)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            double Range(string gem) => AttackPoe2.Of(Fight([gem], level, 1, 0).PlayerSkills.First(k => k.Id == Skill))!.Range;
            Assert.Equal(Data(id, level, 0, "melee_range_+"), Range(id) - Range("IceStrikePlayer"));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gathering_Storms_dash_shockwaves_and_bell_reach_their_radii(int level)
    {
        if (!Ready) return;
        const string id = "GatheringStormPlayer", bellGem = "TempestBellPlayer";
        int Radius(int set) => (int)InstanceSessionPoe2.AreaCells(Data(id, level, set, "active_skill_base_area_of_effect_radius"));
        int[] Struck(SkillsEastPerfectTimingPoe2Tests.When when, params int[] sides) =>
            [.. SkillsEastPerfectTimingPoe2Tests.Hold(Fight([id], level, 1, 0, [.. sides.Select(y => Still(230, 200 + y))]), when, sides.Length, target: null, x: 60).Lost.Select(l => l.Monster).Distinct().Order()];
        int dash = Radius(0), wave = Radius(2), burst = Radius(3);
        Assert.Equal([0], Struck(SkillsEastPerfectTimingPoe2Tests.When.Early, dash - 2, dash + 9));
        // The first stands in the dash's way and sends the shockwave.
        Assert.Equal([0, 1], Struck(SkillsEastPerfectTimingPoe2Tests.When.Late, dash - 2, dash - 2 + wave - 2, dash - 2 + wave + 9));

        uint bell = InstanceGemsPoe2.GemSkillId(1);
        InstanceSessionPoe2 WithBell(params Poe2Monster[] monsters)
        {
            var on = Fight([id, bellGem], level, 1, 0, monsters);
            GiveCombo(on, bell, 4, 1);
            Use(on, 1, 3, x: 3, skill: bell);
            return on;
        }
        var stands = Assert.Single(WithBell().StandingObjects).Cell;     // ahead of the cell the slam's clip has carried him to
        var s = WithBell(Still(stands.X, 200 + burst - 2), Still(stands.X, 200 + burst + 9));
        Assert.Equal(stands, Assert.Single(s.StandingObjects).Cell);
        var lost = SkillsEastPerfectTimingPoe2Tests.Hold(s, SkillsEastPerfectTimingPoe2Tests.When.Late, 2, target: null, x: 60, at: 3).Lost;
        Assert.Equal([0], lost.Select(l => l.Monster).Distinct());
    }
}
