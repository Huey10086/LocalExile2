using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Shockchain Arrow, Magnetic Salvo and Storm Lance at their first and last level (InstanceSessionPoe2.LightningObjects.cs).</summary>
public class SkillsEastLightningObjectsPoe2Tests
{
    const string Chain = "ShockchainArrowPlayer", Salvo = "MagneticSalvoPlayer", Rod = "LightningRodPlayer", Lance = "StormLancePlayer", Fire = "ExplosiveSpearPlayer";

    static uint Second => InstanceGemsPoe2.GemSkillId(1);
    static double Radius(string gem, int level, int set, string which = "") => InstanceSessionPoe2.AreaCells(Data(gem, level, set, $"active_skill_base_{which}area_of_effect_radius"));

    // Shocked by nothing but the test, so that no damage changes.
    static void Shock(InstanceSessionPoe2 s, int i, double until)
    {
        var a = WornStats.Call(s, "SpellAilmentOf", i)!;
        a.GetType().GetField("ShockUntil")!.SetValue(a, until);
    }

    static List<(int X, int Y)> Rods(InstanceSessionPoe2 s, double now) => [.. s.LightningRods.Where(r => now < r.Until).Select(r => r.Cell)];

    static bool Shocked(InstanceSessionPoe2 s, int i, double now)
    {
        var a = WornStats.Call(s, "SpellAilmentOf", i)!;
        return now < (double)a.GetType().GetField("ShockUntil")!.GetValue(a)!;
    }

    // ---- Shockchain Arrow ----

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_arrow_chains_from_a_shocked_enemy_with_a_shockwave_each_and_ends_as_a_rod(int level)
    {
        if (!Ready) return;
        // Farther from each other than the shockwave reaches.
        int apart = (int)Radius(Chain, level, 1) + 6, chains = Data(Chain, level, 0, "shockchain_arrow_X_additional_chains_on_first_hitting_shocked_or_electrocuted_enemy");
        InstanceSessionPoe2 Fight() => InFight(Chain, level, 1, [.. Enumerable.Range(0, chains + 2).Select(k => Still(225, 200 + apart * k))]);
        var plain = Fight();
        Assert.Equal([0], Use(plain, 1, 4, target: 0, monsters: chains + 2).Select(l => l.Monster));
        Assert.Empty(Rods(plain, 4));

        var s = Fight();
        Shock(s, 0, 30);
        var lost = Use(s, 1, 4, target: 0, monsters: chains + 2);
        for (int k = 0; k <= chains; k++) Assert.Equal(1, lost.Count(l => l.Monster == k && lost.Where(x => x.Monster == k).Min(x => x.At) == l.At));
        Assert.Equal(Enumerable.Range(0, chains + 1), lost.Select(l => l.Monster).Distinct().Order());
        Assert.False(Shocked(s, 0, 4));
        Assert.Equal([(225, 200 + apart * chains)], Rods(s, 4));
        Assert.Empty(Rods(s, 4 + Data(Chain, level, 0, "base_skill_effect_duration") / 1000.0));
    }

    // "always_pierce_non_shocked_enemies_if_targeting_shocked_enemy" (0x141d0dc65).
    [Theory]
    [Trait("Confirms", Chain)]
    [InlineData(1)]
    [InlineData(20)]
    public void The_arrow_goes_through_others_only_to_a_shocked_enemy(int level)
    {
        if (!Ready) return;
        List<int> Struck(bool shocked)
        {
            var s = InFight(Chain, level, 1, Still(215, 200), Still(245, 200));
            if (shocked) Shock(s, 1, 30);
            return [.. Use(s, 1, 4, target: 1, monsters: 2).OrderBy(l => l.At).Select(l => l.Monster).Distinct()];
        }
        Assert.Equal([0], Struck(false));
        Assert.Equal([0, 1], Struck(true));
    }

    [Fact]
    public void The_arrow_and_its_shockwave_have_their_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Chain, 0, (level, k) => Use(InFight(Chain, level, k, Still(225, 200)), 1, 3, target: 0, monsters: 1).Single().Life);
        DealsItsShare(Chain, 1, (level, k) =>
        {
            // The one beside is in the shockwave's area; the arrow's own chain to it comes later.
            var s = InFight(Chain, level, k, Still(225, 200), Still(225, 200 + (int)Radius(Chain, level, 1) - 1));
            Shock(s, 0, 30);
            return Use(s, 1, 3, target: 0, monsters: 2).First(l => l.Monster == 1).Life;
        });
    }

    // ---- Magnetic Salvo ----

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_missile_explodes_at_a_lightning_rod_and_destroys_it(int level)
    {
        if (!Ready) return;
        // Beside the rod, out of a missile's own area and within the explosion's.
        int beside = 200 + (int)Radius(Salvo, level, 1) - 1;
        Assert.True(beside - 200 > Radius(Salvo, level, 0));
        double Beside(bool rod, int seed, out int left)
        {
            var s = InFight([Salvo, Chain], level, seed, Still(230, 200), Still(230, beside));
            if (rod)
            {
                Shock(s, 0, 30);
                Use(s, 1, 2.9, target: 0, skill: Second);
                Assert.NotEmpty(Rods(s, 2.9));
                foreach (var cell in Rods(s, 2.9)) Assert.InRange(cell.Y, 199, beside + 1);
            }
            // Far behind the rod: only a missile that goes to it comes down there.
            var lost = Use(s, 3, 6, x: 70, monsters: 2);
            left = Rods(s, 6).Count;
            return lost.Sum(l => (double)l.Life);
        }
        Assert.True(Beside(true, 1, out int none) > 0);
        Assert.Equal(0, none);
        Assert.Equal(0, Beside(false, 1, out _));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Missiles_have_their_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Salvo, 0, (level, k) => Use(InFight(Salvo, level, k, Still(230, 200)), 1, 5, x: 30, monsters: 1).First().Life);
        DealsItsShare(Salvo, 1, (level, k) =>
        {
            var s = InFight([Salvo, Chain], level, k, Still(230, 200));
            Shock(s, 0, 30);
            Use(s, 1, 2.9, target: 0, skill: Second);
            Assert.Single(Rods(s, 2.9));
            // The first missile goes to the rod where the monster stands, the others come down far behind it.
            return Use(s, 3, 6, x: 70, monsters: 1).Single().Life;
        });
    }

    // ---- Storm Lance ----

    static InstanceSessionPoe2 Spear(int level, int seed, bool charged, params (int X, int Y)[] at)
    {
        var s = InFight([Lance, Fire], level, seed, [.. at.Select(c => Still(c.X, c.Y))]);
        s.GroundEffectsEnabled = true;
        if (charged) s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
        return s;
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(20, 6)]
    public void The_spear_zaps_at_its_frequency_for_its_duration_and_the_bolts_chain(int level, int chains)
    {
        if (!Ready) return;
        Assert.Equal(chains, Data(Lance, level, 2, "number_of_chains"));
        double every = Data(Lance, level, 0, "overcharged_spear_base_frequency_ms") / 1000.0, seconds = Data(Lance, level, 0, "base_skill_effect_duration") / 1000.0;
        // Out of the spear's way; each a chain's length from the one before.
        int first = 200 + (int)Radius(Lance, level, 0) - 2;
        var s = Spear(level, 1, false, [.. Enumerable.Range(0, chains + 2).Select(k => (225, first + 25 * k))]);
        var lost = Use(s, 1, 9.5, x: 25, monsters: chains + 2);
        var zaps = lost.Where(l => l.Monster == 0).Select(l => l.At).ToList();
        Assert.Equal((int)(seconds / every + 1e-6), zaps.Count);
        for (int k = 1; k < zaps.Count; k++) Assert.InRange(zaps[k] - zaps[k - 1], every - 0.02, every + 0.02);
        Assert.Equal(Enumerable.Range(0, chains + 1), lost.Select(l => l.Monster).Distinct().Order());
        Assert.Empty(s.StormLances(9.5));
    }

    [Fact]
    public void A_spear_strikes_nobody_while_the_client_is_paused_and_has_its_bolts_left_after_it()
    {
        if (!Ready) return;
        double every = Data(Lance, 1, 0, "overcharged_spear_base_frequency_ms") / 1000.0, seconds = Data(Lance, 1, 0, "base_skill_effect_duration") / 1000.0;
        var s = Spear(1, 1, false, (225, 200 + (int)Radius(Lance, 1, 0) - 2));
        int zaps = Use(s, 1, 2.6, x: 25, monsters: 1).Count;
        void Count(double from, double until)
        {
            for (double t = from; t < until; t += 0.01)
            {
                int before = s.MonsterLife(0);
                s.Tick(t);
                if (s.MonsterLife(0) != before) zaps++;
            }
        }
        int had = zaps;
        HeldSkillsPoe2TestsLockout.Pause(s, true, 2.6);
        Count(2.6, 22.6);
        Assert.Equal(had, zaps);
        HeldSkillsPoe2TestsLockout.Pause(s, false, 22.6);
        Assert.Single(s.StormLances(s.GameTime(22.6)));
        Count(22.6, 29.5);
        Assert.Equal((int)(seconds / every + 1e-6), zaps);
        Assert.Empty(s.StormLances(s.GameTime(29.5)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void With_a_Frenzy_Charge_it_zaps_more_often_then_detonates_and_leaves_Shocked_Ground(int level)
    {
        if (!Ready) return;
        double every = Data(Lance, level, 1, "overcharged_spear_base_frequency_ms") / 1000.0, seconds = Data(Lance, level, 1, "base_skill_effect_duration") / 1000.0;
        int far = 200 + (int)Radius(Lance, level, 0, "secondary_") - 1;   // reached by the detonation alone: the spear lodges at (228, 199)
        var s = Spear(level, 1, true, (228, far));
        var lost = Use(s, 1, 5, x: 25, monsters: 1);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 1.5));
        Assert.Single(lost);
        Assert.Contains(s.GroundEffectsNow, g => g.Type == "ShockedGround");

        var near = Spear(level, 1, true, (225, 200 + (int)Radius(Lance, level, 0) - 2));
        var zaps = Use(near, 1, 5, x: 25, monsters: 1).Select(l => l.At).Distinct().ToList();
        Assert.InRange(zaps.Count, (int)(seconds / every + 1e-6), (int)(seconds / every + 1e-6) + 1);
        Assert.InRange(zaps[1] - zaps[0], every - 0.02, every + 0.02);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_Detonator_skill_sets_it_off_and_a_fourth_spear_takes_the_firsts_place(int level)
    {
        if (!Ready) return;
        var s = Spear(level, 1, false, (228, 200 + (int)Radius(Lance, level, 0, "secondary_") - 1));
        Use(s, 1, 2.6, x: 25);
        Assert.Single(s.StormLances(2.6));
        var lost = Use(s, 2.6, 6, x: 25, monsters: 1, skill: Second);
        Assert.Empty(s.StormLances(6));
        Assert.NotEmpty(lost);

        var many = Spear(level, 1, false, (225, 100));
        for (int k = 0; k < 4; k++) Use(many, 1 + 1.3 * k, 2.3 + 1.3 * k, x: 20 + 5 * k);
        Assert.Equal(Data(Lance, level, 0, "base_number_of_overcharged_spears_allowed"), many.StormLances(6.2).Count);
        Assert.DoesNotContain((220, 200), many.StormLances(6.2));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_spear_its_bolts_and_its_volley_have_their_levels_share()
    {
        if (!Ready) return;
        double[] Fights(int level, bool charged, (int, int) at) => [.. Use(Spear(level, MiddleDice, charged, at), 1, 5, x: 25, monsters: 1).Select(l => (double)l.Life)];
        void Grows(int set, Func<int, double> life)
        {
            double ratio = Share(Lance, 20, set) / Share(Lance, 1, set);
            Assert.InRange(life(20) / life(1), ratio * 0.94, ratio * 1.06);
        }
        int near = 200 + (int)Radius(Lance, 1, 0) - 2, far = 200 + (int)Radius(Lance, 1, 0, "secondary_") - 1;
        DealsItsShare(Lance, 0, (level, k) => Use(Spear(level, k, false, (212, 200)), 1, 1.9, x: 45, monsters: 1).First().Life);
        Grows(2, level => Fights(level, false, (225, near)).Average());
        Grows(3, level => Fights(level, true, (228, far)).Average());
    }

    /// <summary>In the real client the mirage of a thrown spear was made and gone in the next frame: a spear's own strike is no projectile.</summary>
    [Fact]
    public void A_projected_mirage_throws_the_spear_attack_socketed_in_it()
    {
        if (!Ready) return;
        const string Projected = "MetaMirageArcherPlayer";
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Huntress, [new(Gem(Projected).Hash, 20, 0), new(Gem(Lance).Hash, 20, 0, 1)], [Still(225, 200)], new Random(1));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("wear", 0.01, Best(17));
        s.Arrange("free", 0.01);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 0, 0), 0.1);
        s.Handle(Release, 0.12);
        for (double t = 0.14; t < 2; t += 0.02) s.Tick(t);
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 10), 2);
        s.Handle(Release, 2.02);
        s.Tick(2.1);
        Assert.NotNull(s.Mirage);
        // Its record is the player's own: without the frequency the client's lodged spear never leaves its loop.
        uint frequency = Poe2FurtherSetStats.KeyOf("overcharged_spear_base_frequency_ms")!.Value;
        Assert.Contains(s._mirage!.Skill.SkillStats!, x => x.Key == frequency && x.Value > 0);
        for (double t = 2.12; t < 6; t += 0.02) s.Tick(t);
        Assert.True(s.Mirage!.Value.Shots > 1);
        Assert.True(s.MonsterLife(0) < before);
        for (double t = 6; t < 9; t += 0.02) s.Tick(t);
        Assert.Null(s.Mirage);
    }
}
