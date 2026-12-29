using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The numbers of the Warrior's gems' texts, written out: how much of the weapon's damage each blow deals, how far the areas of the
/// further stat sets reach, what of them is fire, how much they stun. The player stands at (200, 200).</summary>
[Collection(SharedState.Name)]
public class WarriorTextPoe2Tests : SharedState
{
    public WarriorTextPoe2Tests() { if (Ready) Poe2Uniques.Current = ItemWorldPoe2.Uniques; }

    const string Cry = "InfernalCryPlayer", Quake = "EarthquakePlayer", Hammer = "ForgeHammerPlayer", Stampede = "StampedePlayer", Sunder = "SunderPlayer";
    static readonly System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

    static void Near(double expected, double actual, double part = 0.01) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    static T Field<T>(InstanceSessionPoe2 s, string name) => (T)typeof(InstanceSessionPoe2).GetField(name, Hidden)!.GetValue(s)!;

    static double Stun(InstanceSessionPoe2 s, int i) => ((StunPoe2.Poise)WornStats.Call(s, "PoiseOf", i)!).Buildup;

    // The mace with a modifier in place of the plain one.
    static void Rearm(InstanceSessionPoe2 s, SavedMod mod)
    {
        var type = PresetWorldPoe2.Items[Base(5)];
        var sent = new List<byte[]>();
        SceneSetup.Undress(s, 0.15, sent);
        // A unique's modifier would not be restored on a rare.
        var item = Poe2Items.Create(type, 1) with { Rarity = ItemRarity.Rare, Mods = [new ItemMod(ModSection.Explicit, mod.Hash, mod.Values)] };
        Assert.True(SceneSetup.PutOn(s, item, type, (byte)Poe2Equipment.Weapon1Row, sent));
        SceneSetup.Dressed(s, sent);
    }

    // The last whole cell at which an area of the radius still finds a body.
    static int Edge(InstanceSessionPoe2 s, int units) =>
        (int)(InstanceSessionPoe2.AreaCells(units) + InstanceSessionPoe2.AreaSlack + ((Poe2ClientReach.Body)WornStats.Call(s, "MonsterBody", 0)!).TargetingSize);

    // A column of enemies above (x, 200), 3 to 45 cells away.
    static Poe2Monster[] Column(int x) => [.. Enumerable.Range(3, 43).Select(y => Still(x, 200 + y))];
    static int Farthest(IEnumerable<(double At, int Monster, double Life)> hits) => hits.Max(h => h.Monster) + 3;

    // "Attack Damage: 50% of Base" and so on, against the weapon, by what the mace's own attack deals of it.
    [Theory]
    [InlineData("ArmourBreakerPlayer", 0.5, 1.81)]
    [InlineData("RollingSlamPlayer", 0.75, 2.72)]
    [InlineData("MoltenForgeFallPlayer", 0.9, 3.67)]
    [InlineData("EarthquakePlayer", 0.4, 1.25)]
    [InlineData("EarthshatterPlayer", 0.45, 1.4)]
    [InlineData("PerfectStrikePlayer", 1.1, 3.43)]
    [InlineData("LeapSlamPlayer", 1.1, 4.49)]
    [InlineData("ForgeHammerPlayer", 1.85, 5.77)]
    [InlineData("VolcanicFissurePlayer", 0.63, 1.66)]
    [InlineData("SuperchargedSlamPlayer", 0.7 * 1.4, 2.54 * 1.4)]       // one stage, 40 % more
    [InlineData("HammerOfTheGodsPlayer", 5.8, 15.29)]
    [InlineData("SunderPlayer", 1.6, 6.53)]
    [InlineData("StampedePlayer", 0.4, 1.25)]
    [InlineData("RollingSlamPlayer", 1.5, 5.43, true)]
    [InlineData("EarthquakePlayer", 1.84, 6.66, true)]
    public void A_blow_deals_its_share_of_the_weapons_damage(string effect, double first, double twentieth, bool last = false)
    {
        if (!Ready) return;
        foreach (var (level, share) in new[] { (1, first), (20, twentieth) })
        {
            InstanceSessionPoe2 World(int x) { var s = Fight(effect, level, 0, [Still(x, 200)]); s.FillGlory(1); return s; }
            double own = Hits(World(205), 1, 3, 1, target: 0, skill: Poe2StartingSkills.WeaponAttackId).First().Life / PlainAttackPoe2.Grown;
            int x = effect switch { Stampede => 214, "RollingSlamPlayer" or Sunder => 212, _ => 206 };
            var hits = effect == "PerfectStrikePlayer" ? Hits(World(x), 1, 8, 1, target: 0, hold: 4) : Hits(World(x), 1, 8, 1, aim: (effect == Stampede ? 50 : x - 200, 0));
            Near(share * own, (last ? hits[^1] : hits[0]).Life);
        }
    }

    [Theory]
    [InlineData(1, 7, 10)]
    [InlineData(20, 223, 335)]
    public void Seismic_cry_deals_its_own_damage(int level, int least, int most)
    {
        if (!Ready) return;
        foreach (double roll in (double[])[0, 0.9999])
        {
            var s = Fight("SeismicCryPlayer", level, 0, [Still(212, 200)], roll: roll, added: 0);
            Assert.InRange(Assert.Single(Hits(s, 1, 3, 1, aim: (1, 0))).Life, (roll == 0 ? least : most) - 1, (roll == 0 ? least : most) + 1);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Earthshatters_fissure_is_a_metre_wide_to_either_side_and_the_pillar_shatters_over_two(int level)
    {
        if (!Ready) return;
        var s = Fight("EarthshatterPlayer", level, 0, Column(225), others: (Cry, 1));
        Assert.Equal(Edge(s, 10), Farthest(Hits(s, 1, 3, 43, aim: (25, 0))));
        // The pillar stands where the fissure was aimed, beside the column.
        Assert.Equal(Edge(s, 20), Farthest(Hits(s, 3, 5, 43, aim: (1, 0), slot: 1)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Shield_charges_impact_reaches_its_radius(int level)
    {
        if (!Ready) return;
        // It ends at the first enemy, 60 cells on; the column stands where he is at the impact. After it he runs on behind the enemy he pushed.
        static int Impact(InstanceSessionPoe2 s, int enemy)
        {
            int life = s.MonsterLife(enemy);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 1);
            bool held = true;
            for (double t = 1.001; t < 4; t += 0.001)
            {
                if (held && t >= 1.05) { held = false; s.Handle(Release, t); }
                s.Tick(t);
                if (s.MonsterLife(enemy) < life) return s.Walk.Cell(t).X;
            }
            throw new InvalidOperationException("no impact");
        }
        int x = Impact(Fight("ShieldChargePlayer", level, 0, [Still(260, 200)]), 0);
        var s = Fight("ShieldChargePlayer", level, 0, [.. Column(x).Select((m, k) => k < 8 ? Still(100, 100 + k) : m), Still(260, 200)]);
        var hits = Hits(s, 1, 4, 44, aim: (6, 0));
        Assert.Equal(x, Impact(Fight("ShieldChargePlayer", level, 0, [.. Column(x).Select((m, k) => k < 8 ? Still(100, 100 + k) : m), Still(260, 200)]), 43));
        Assert.Equal(Edge(s, 24), Farthest(hits.Where(h => h.Monster < 43)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_wave_of_sunder_is_wider_than_the_last_and_its_shockwaves_reach_their_radius(int level)
    {
        if (!Ready) return;
        // Measured from where he stands; his clip takes the waves with him, which the last lines ask.
        double start = Hits(Fight(Sunder, level, 0, [Still(207, 200)]).FromAStand(), 1, 5, 1, aim: (10, 0)).Single().At;
        // Whether the k-th wave itself hits an enemy that far from the middle of its area.
        bool Struck(int wave, int x, int y) =>
            Hits(Fight(Sunder, level, 0, [Still(x, 200 + y)]).FromAStand(), 1, 5, 1, aim: (10, 0)).Any(h => Math.Abs(h.At - start - wave * 0.135) < 0.03);
        foreach (var (wave, x, units) in new[] { (0, 207, 9), (1, 219, 11), (4, 267, 17) })
        {
            int edge = Edge(Fight(Sunder, level, 0, [Still(x, 200)]), units);
            Assert.Equal((true, false), (Struck(wave, x, edge), Struck(wave, x, edge + 1)));
        }
        // An enemy beside the wave, reached by the shockwave of the one in it.
        bool Shaken(int y) => Hits(Fight(Sunder, level, 0, [Still(200, 201), Still(200, 201 + y)]).FromAStand(), 1, 5, 2, aim: (10, 0)).Any(h => h.Monster == 1 && h.At < start + 0.05);
        int far = Edge(Fight(Sunder, level, 0, [Still(207, 200)]), 12);
        Assert.Equal((true, false), (Shaken(far), Shaken(far + 1)));
        // One 25 cells away is out of the first wave from a stand, and in it when his clip carries him.
        bool First(InstanceSessionPoe2 s) => Hits(s, 1, 5, 1, aim: (10, 0)).Any(h => h.At < start + 0.05);
        Assert.False(First(Fight(Sunder, level, 0, [Still(225, 200)]).FromAStand()));
        if (PresetWorldPoe2.Clips.HasGlides) Assert.True(First(Fight(Sunder, level, 0, [Still(225, 200)])));
    }

    // Aimed straight ahead, the clip carries him past one who stands aside, with a body of its own; he is struck as from where the swing began (ours).
    // Not the fissures of Earthshatter and Volcanic Fissure: the client's code begins them where he then stands (0x141e7ddd0).
    [Theory]
    [InlineData("SunderPlayer", 6)]
    [InlineData("BoneshatterPlayer", 12)]
    [InlineData("EarthquakePlayer", 6)]
    [InlineData("RollingSlamPlayer", 6)]
    public void A_slam_does_not_pass_who_stood_in_its_reach(string effect, int far)
    {
        if (!Ready) return;
        int aside = (int)Math.Round(far * Math.Sqrt(0.5));
        Assert.NotEmpty(Hits(Fight(effect, 20, 0, [Solid(200 + aside, 200 + aside)]), 1, 5, 1, aim: (far, 0)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Stampedes_steps_and_its_slam_reach_their_radii(int level)
    {
        if (!Ready) return;
        int Reach(int x, int near)
        {
            var s = Fight(Stampede, level, 0, Column(x));
            var hits = Hits(s, 1, 4, 43, aim: (50, 0));
            return Farthest(hits.Where(h => h.At < hits[0].At + 0.02)) - Edge(s, near);
        }
        // The first step falls 14.6 cells on. The slam: 46.6 of the run, 9.7 of the leap by its contact and 8.8 ahead of him, in whole cells 66.
        Assert.InRange(Reach(214, 12), -1, 0);
        Assert.InRange(Reach(266, 32), -1, 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Stampedes_slam_explodes_the_ground_that_begins_within_its_radius(int level)
    {
        if (!Ready) return;
        // Earthquake's patch (radius 18) lies about (210, 200). He comes from the left, so that the ground of his steps lies on the slam's other side.
        bool Explodes(double middle)
        {
            var s = Fight(Stampede, level, 0, [Still(210, 200)], others: (Quake, 1));
            Hits(s, 1, 2.5, 1, slot: 1, aim: (10, 0));
            Assert.Equal(0.6, s.MonsterOnJagged(0, 2.5), 3);
            var patch = Assert.Single(s.GroundEffectsNow);
            s.Walk.Place((int)Math.Round(patch.Centre.X - middle - 66), 200, 2.5);     // the slam is 66 cells on from there: 47 of the run, 10 of the leap, 9 ahead
            // The slam falls 1.43 s after the use; the ground slows for a tick and a half after it is gone.
            int hits = Hits(s, 2.5, 4.6, 1, aim: (10, 0)).Count;
            bool gone = s.MonsterOnJagged(0, 4.6) == 1;
            Assert.True(hits > 0 == gone, $"{hits} hits, the ground gone: {gone}, {middle:0.0} cells, patch at {patch.Centre.X:0.0}, player at {s.Walk.Cell(4.6).X}");
            return hits > 0;
        }
        double both = InstanceSessionPoe2.AreaCells(32) + InstanceSessionPoe2.AreaCells(18);
        Assert.Equal((true, false), (Explodes(both - 2), Explodes(both + 2)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_ground_of_stampedes_steps_lasts_six_seconds(int level)
    {
        if (!Ready) return;
        var s = Fight(Stampede, level, 0, [Still(214, 206)]);
        double step = Hits(s, 1, 1.5, 1, aim: (50, 0))[0].At;
        // The slam would make it explode: it does not come.
        WornStats.Call(s, "CancelScheduled", 1.5);
        Hits(s, 1.5, step + 5.9, 1);
        Assert.Equal(0.6, s.MonsterOnJagged(0, step + 5.9), 3);
        // It slows for a tick and a half after the last one.
        Hits(s, step + 5.9, step + 6.6, 1);
        Assert.Equal(1, s.MonsterOnJagged(0, step + 6.6));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_forge_hammers_fissures_have_their_width_their_limit_and_their_aftershock(int level)
    {
        if (!Ready) return;
        var s = Fight(Hammer, level, 0, Column(255), others: (Quake, 1));
        void Shatter(double t) => WornStats.Call(s, "ShatterHammer", (225, 200), 30.0, t);
        // Shattered at (225, 200), one of the five fissures runs on below the column.
        Hits(s, 1, 3, 43, aim: (25, 0));
        Assert.True(s.HammerLodged(3));
        Shatter(3);
        var first = Hits(s, 3, 4, 43);
        Assert.Equal(Edge(s, 10), Farthest(first));
        Assert.Equal(5, s.MoltenFissures(4));
        // Slammed, they deal 70 % less once more (40 % in 1.0.1).
        s.Walk.Place(215, 200, 4);
        var again = Hits(s, 4, 6, 43, aim: (10, 0), slot: 1);
        Near(first[0].Life * 0.6, again.Last(h => h.Monster == first[0].Monster).Life);
        // "Limit 10 Fissures".
        for (int k = 0; k < 2; k++)
        {
            Field<SkillCooldownsPoe2>(s, "_skillCooldowns").Clear(Slot());
            s.Walk.Place(200, 200, 6 + 2 * k);
            Hits(s, 6 + 2 * k, 7.9 + 2 * k, 43, aim: (25, 0));
            Assert.True(s.HammerLodged(7.9 + 2 * k));
            Shatter(7.9 + 2 * k);
            Assert.Equal(10, s.MoltenFissures(7.9 + 2 * k));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_forge_hammer_is_recalled_seven_tenths_faster(int level)
    {
        if (!Ready) return;
        var s = Fight(Hammer, level, 0, [Still(300, 200)]);
        Hits(s, 1, 4, 1, aim: (30, 0));
        double thrown = s.LastPlayerAction!.Value.Seconds;
        Hits(s, 4, 6, 1, aim: (30, 0));
        Near(thrown / 1.7, s.LastPlayerAction!.Value.Seconds);
    }

    // A set converts what the main set does and its own on top: 30 + 70 % for the hammer's fissures, 40 + 40 % for the wave of a Perfect
    // Strike. A fire Exposure (-30 % resistance) raises that part by 30 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_further_sets_convert_more_to_fire(int level)
    {
        if (!Ready) return;
        double Fissure(bool exposed)
        {
            var s = Fight(Hammer, level, 0, [Still(255, 200)], rules: true);
            Hits(s, 1, 3, 1, aim: (25, 0));
            if (exposed) _ = s.ExposeMonster(0, 30, 2.9).ToList();
            WornStats.Call(s, "ShatterHammer", (225, 200), 30.0, 3.0);
            return Hits(s, 3, 4, 1).First().Life;
        }
        double Wave(bool exposed)
        {
            var s = Fight("PerfectStrikePlayer", level, 0, [Still(206, 200), Still(230, 200)], rules: true);
            if (exposed) _ = s.ExposeMonster(1, 30, 0.9).ToList();
            return Perfect(s, 2).First(h => h.Monster == 1).Life;
        }
        Near(1.30, Fissure(true) / Fissure(false));
        Near(1.24, Wave(true) / Wave(false));
    }

    // Let go in the middle of the perfect window.
    static List<(double At, int Monster, double Life)> Perfect(InstanceSessionPoe2 s, int monsters)
    {
        var c = s.MonsterCell(0, 1);
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), c.X, c.Y), 1);
        var (from, to) = s.PerfectWindow!.Value;
        double release = (from + to) / 2;
        for (double t = 1.02; t < release; t += 1 / 60.0) s.Tick(t);
        s.Handle(Release, release);
        return Hits(s, release, release + 2, monsters);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_perfect_wave_reaches_35_units_farther_and_the_end_takes_35_percent_of_the_use(int level)
    {
        if (!Ready) return;
        // The mace's range and 35 on top, in the client's units; the wave runs straight on from the player.
        bool Waved(int x) { var s = Fight("PerfectStrikePlayer", level, 0, [Still(206, 200), Still(x, 200)]); return Perfect(s, 2).Any(h => h.Monster == 1); }
        int range = 206;
        while (range < 300 && Waved(range + 1)) range++;
        var world = Fight("PerfectStrikePlayer", level, 0, [Still(206, 200)]);
        int hand = AttackPoe2.Of(world.PlayerSkills.First(k => k.Id == Slot()))!.Range;
        int body = (int)((Poe2ClientReach.Body)WornStats.Call(world, "MonsterBody", 0)!).TargetingSize;
        Assert.InRange(range - 200, hand + 35 - 1, hand + 35 + InstanceSessionPoe2.ReachSlack + body + 1);

        double use = world.PlayerSkills.First(k => k.Id == Slot()).RecordStats!.First(k => k.Key == Poe2AttackTime.MainHandTotalBaseAttackDurationStat).Value / 1000.0 / 0.3;
        // Where the action began and how long it holds the player from the moment the button is let go.
        var c = world.MonsterCell(0, 1);
        world.Handle(PresetWorldPoe2.UseOn(Slot(), world.MonsterId(0), c.X, c.Y), 1);
        double release = (world.PerfectWindow!.Value.From + world.PerfectWindow!.Value.To) / 2;
        for (double t = 1.02; t < release; t += 1 / 60.0) world.Tick(t);
        world.Handle(Release, release);
        world.Tick(release);
        Near(0.35 * use, Field<double>(world, "_attackFreeAt") - release, 0.02);
    }

    // "+50% more Stun buildup": what a point of damage builds up, against a blow without it.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Rolling_slams_first_blow_and_shield_charges_crash_stun_half_as_much_again(int level)
    {
        if (!Ready) return;
        double PerDamage(string effect, int slot)
        {
            var s = Fight(effect, level, 0, [Still(212, 200, life: 2_000_000_000)], wear: [Base(5)], rules: true, others: (Quake, 1));
            double at = Hits(Copy(), 1, 4, 1, aim: (12, 0), slot: slot)[0].At;
            var first = Assert.Single(Hits(s, 1, at + 0.02, 1, aim: (12, 0), slot: slot));
            return Stun(s, 0) / first.Life;
            InstanceSessionPoe2 Copy() => Fight(effect, level, 0, [Still(212, 200, life: 2_000_000_000)], wear: [Base(5)], rules: true, others: (Quake, 1));
        }
        Near(PerDamage("RollingSlamPlayer", 1) * 1.5, PerDamage("RollingSlamPlayer", 0));

        var charge = Fight("ShieldChargePlayer", level, 0, [Still(215, 200, life: 2_000_000_000), Still(215, 212, life: 2_000_000_000)], wear: [Base(5), Base(12)], rules: true);
        var hits = Hits(charge, 1, 3, 2, aim: (5, 0));
        double met = hits.Where(h => h.Monster == 0).Sum(h => h.Life), beside = hits.Where(h => h.Monster == 1).Sum(h => h.Life);
        Near(Stun(charge, 1) / beside * (beside + 1.5 * (met - beside)), Stun(charge, 0));
    }

    // "50% (88% at level 20) more Stun buildup" of Leap Slam.
    [Theory]
    [InlineData(1, 1.5)]
    [InlineData(20, 1.88)]
    public void Leap_slam_stuns_more(int level, double more)
    {
        if (!Ready) return;
        double PerDamage(int slot)
        {
            var s = Fight("LeapSlamPlayer", level, 0, [Still(212, 200, life: 2_000_000_000)], wear: [Base(5)], rules: true, others: (Quake, 1));
            return Hits(s, 1, 3, 1, aim: (12, 0), slot: slot).Sum(h => h.Life) is var life ? Stun(s, 0) / life : 0;
        }
        Near(PerDamage(1) * more, PerDamage(0));
    }

    [Theory]
    [InlineData("LeapSlamPlayer")]
    [InlineData("SunderPlayer")]
    public void It_cannot_break_armour(string effect)
    {
        if (!Ready) return;
        foreach (int level in (int[])[1, 20])
        {
            int Broken(int slot)
            {
                var s = Fight(effect, level, 0, [Still(208, 200, rarity: MonsterRarity.Unique).With(armour: 5000)], rules: true, others: (Quake, 1));
                Rearm(s, ItemWorldPoe2.With(("local_apply_X_armour_break_on_hit", 100)));      // "Breaks 100 Armour on Hit"
                Assert.NotEmpty(Hits(s, 1, 3, 1, aim: (8, 0), slot: slot));
                return 5000 - s.MonsterArmour(0, 3);
            }
            Assert.Equal((0, 100), (Broken(0), Broken(1)));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Volcanic_fissure_branches_twice(int level)
    {
        if (!Ready) return;
        var s = Fight("VolcanicFissurePlayer", level, 0, [Still(215, 200)]);
        Hits(s, 1, 4, 1, aim: (20, 0));
        var of = Field<System.Collections.IList>(s, "_moltenFissures")[0]!;
        Assert.Equal(3, ((System.Collections.IList)of.GetType().GetField("Lines")!.GetValue(of)!).Count);
    }

    // "20% Surpassing chance to cause an Aftershock": with 80 % from elsewhere every slam has one, and only one.
    [Theory]
    [InlineData("VolcanicFissurePlayer", 1)]
    [InlineData("VolcanicFissurePlayer", 20)]
    [InlineData(Stampede, 1)]
    [InlineData(Stampede, 20)]
    public void The_qualitys_chance_of_an_aftershock_is_a_fifth(string effect, int level)
    {
        if (!Ready) return;
        var s = Fight(effect, level, 20, [effect == Stampede ? Still(271, 226) : Still(215, 200)]);
        s.BonusPlayerStats["your_slam_aftershock_chance_%"] = 80;
        for (int k = 0; k < 30; k++)
        {
            s.Walk.Place(200, 200, 1 + k * 4);
            Assert.Equal(2, Hits(s, 1 + k * 4, 5 + k * 4, 1, aim: (effect == Stampede ? 50 : 20, 0), step: 1 / 30.0).Count);
        }
    }

    // "Guard granted per 5 enemy Power (max Power): 2 (20)": two unique enemies have 40.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(20, 92)]
    public void Fortifying_crys_guard_counts_twenty_power_at_most(int level, int each)
    {
        if (!Ready) return;
        foreach (int uniques in (int[])[1, 2])
        {
            var s = Fight("FortifyingCryPlayer", level, 0, [.. Enumerable.Range(0, uniques).Select(k => Still(206, 200 + 6 * k, rarity: MonsterRarity.Unique))]);
            Hits(s, 1, 2.5, uniques, aim: (1, 0));
            Assert.Equal(each * 4, s.PlayerGuard(2.5));
        }
    }

    // A stun or a freeze before the contact ends the client's action, and the blow with it.
    [Theory]
    [InlineData("EarthquakePlayer", 1)]
    [InlineData("EarthquakePlayer", 20)]
    [InlineData("RollingSlamPlayer", 1)]
    [InlineData("RollingSlamPlayer", 20)]
    [InlineData("SunderPlayer", 1)]
    [InlineData("SunderPlayer", 20)]
    public void A_stun_before_the_contact_loses_the_blow(string effect, int level)
    {
        if (!Ready) return;
        // Sunder's clip takes him past one who stands in his body, and its shockwave begins ahead of where he then is.
        int away = effect == Sunder ? 12 : 6;
        int Lost(string? by)
        {
            var s = Fight(effect, level, 0, [Still(200 + away, 200)]);
            s.StunMessages = true;
            s.StunRandom = new ItemWorldPoe2.Always(0);
            int before = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 1);
            s.Handle(Release, 1.02);
            s.Tick(1.05);
            Assert.Equal(before, s.MonsterLife(0));
            if (by == "freeze") WornStats.Call(s, "FreezePlayer", 1.05);
            else if (by == "stun")
            {
                WornStats.Call(s, "StunPlayer", 0, s.PlayerLife / 2, new Poe2Monsters.Attack(1, 1, 1000, 7, 0, 0), 1.05);
                Assert.True(s.PlayerStunned(1.06));
            }
            for (double t = 1.06; t < 4; t += 0.01) s.Tick(t);
            return before - s.MonsterLife(0);
        }
        Assert.True(Lost(null) > 0);
        Assert.Equal(0, Lost("stun"));
        Assert.Equal(0, Lost("freeze"));
    }
}
