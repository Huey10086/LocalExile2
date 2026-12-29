using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The quality of the Sorceress' gems, each spell at 20 % against the same without, by the amount its quality stat says.</summary>
[Collection(SharedState.Name)]
public class CasterQualityPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SharedState
{
    const int Big = 100_000_000;
    const double Cells = InstanceSessionPoe2.CellsPerRadiusUnit;

    internal static InstanceSessionPoe2 Cast(string effect, int level, int quality, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Sorceress, []);
        s.CombatRules = true;
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.9999));
        s.CombatRandom = s.ChargeRandom = new ItemWorldPoe2.Always(0.9999);
        if (quality > 0)
        {
            var gems = (SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)typeof(InstanceSessionPoe2)
                .GetField("_gems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
            gems[0] = (gems[0].Gem.WithQuality(quality), gems[0].Level);
        }
        return s;
    }

    static int Chains(string effect, int level) => Gem(effect).At(level)!.Combat!.Sets![0].Stats["number_of_chains"];

    // "Chains {0} times": Arc two more at 20 %, one at 10 %; Orb of Storms three more, each of its bolts for itself (the first counted).
    [Theory]
    [InlineData("ArcPlayer", 1, 10, 1)]
    [InlineData("ArcPlayer", 1, 20, 2)]
    [InlineData("ArcPlayer", 20, 20, 2)]
    [InlineData("OrbOfStormsPlayer", 1, 20, 3)]
    [InlineData("OrbOfStormsPlayer", 20, 20, 3)]
    public void It_chains_more_often(string effect, int level, int quality, int more)
    {
        if (!Ready) return;
        int Struck(int q)
        {
            var s = Cast(effect, level, q, [.. Enumerable.Range(0, 24).Select(k => Still(216 + 5 * (k / 4), 193 + 5 * (k % 4), Big, level: 1))]);
            Use(s, 1, 3.5, 20);
            return Enumerable.Range(0, 24).Count(i => Lost(s, i, Big) > 0);
        }
        int chains = Chains(effect, level);
        Assert.Equal(1 + chains, Struck(0));
        Assert.Equal(1 + chains + more, Struck(quality));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Pure_power_changes_the_maximum_lightning_roll(int level)
    {
        if (!Ready) return;
        double Hit(int more)
        {
            var s = Cast("LightningConduitPlayer", level, 0, Still(230, 200, Big, level: 1));
            s.BonusPlayerStats["witch_passive_maximum_lightning_damage_+%_final"] = more;
            Use(s, 1, 4, 30);
            return Lost(s, 0, Big);
        }
        double plain = Hit(0);
        Assert.True(plain > 0);
        Assert.InRange(Hit(10) - plain * 1.1, -1, 1);
        Assert.InRange(Hit(100) - plain * 2, -1, 1);
    }

    // "{0}% more Lightning Damage": 20 % at 20 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_conduit_hits_harder(int level)
    {
        if (!Ready) return;
        double Hit(int q)
        {
            var s = Cast("LightningConduitPlayer", level, q, Still(230, 200, Big, level: 1));
            Use(s, 1, 4, 30);
            return Lost(s, 0, Big);
        }
        double plain = Hit(0);
        Assert.Equal(Gem("LightningConduitPlayer").At(level)!.Combat!.Sets![0].Damage["lightning"].Max, plain);
        Assert.InRange(Hit(20) - plain * 1.2, -1, 1);
    }

    static double TempestEnds(InstanceSessionPoe2 s, double from)
    {
        double t = from;
        for (; t < from + 9 && s.ManaTempestDrain is not null; t += 0.01) Run(s, t, t + 0.0001);
        return t;
    }

    // mana_tempest_effects_linger_X_ms: 2 seconds after the player has left, 4 at 20 % quality.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Mana_tempest_lingers_two_seconds_longer(int level)
    {
        if (!Ready) return;
        double Lasts(int q)
        {
            var s = Cast("ManaTempestPlayer", level, q, Still(300, 200, Big, level: 1));
            Use(s, 1, 3, 20);
            Assert.NotNull(s.ManaTempestDrain);
            s.Arrange("tp", 3, "240", "200");
            return TempestEnds(s, 3) - 3;
        }
        Assert.Equal(2, Lasts(0), 0.06);
        Assert.Equal(4, Lasts(20), 0.06);
    }

    // Its cast time, and its cooldown of a second from the storm's end on.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Mana_tempest_takes_its_cast_time_and_cools_down_from_its_end(int level)
    {
        if (!Ready) return;
        var gem = Gem("ManaTempestPlayer");
        double cast = gem.Effect.CastMs / 1000.0, cooldown = gem.At(level)!.Combat!.CooldownMs / 1000.0;
        Assert.True(cast > 0 && cooldown > 0);
        bool Stands(double after)
        {
            var s = Cast("ManaTempestPlayer", level, 0, Still(300, 200, Big, level: 1));
            Use(s, 1, 3, 20);
            Assert.Equal(cast, s.LastPlayerAction!.Value.Seconds, 3);
            Assert.NotNull(s.ManaTempestDrain);
            s.Arrange("tp", 3, "240", "200");
            double end = TempestEnds(s, 3);
            Use(s, end + after, end + after + 2, 20);
            return s.ManaTempestDrain is not null;
        }
        Assert.False(Stands(cooldown - 0.1));
        Assert.True(Stands(cooldown + 0.1));
        output.WriteLine($"cast {cast}, cooldown {cooldown}");
    }

    // ---- Flameblast's stages ----

    // A stage each cast time while it is held, ten at most: 75 % more damage and 6 units more radius for each, on the 20 it begins with.
    static double Blast(int level, int quality, double hold, int at, out InstanceSessionPoe2 s)
    {
        s = Cast("FlameblastPlayer", level, quality, Still(200 + at, 200, Big, level: 1));
        Use(s, 1, 1 + hold + 1.5, 30, hold: hold);
        return Lost(s, 0, Big);
    }

    static int Stages(double damage, int most) => (int)Math.Round((damage / most - 1) / 0.75);

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Flameblast_grows_by_its_stages(int level)
    {
        if (!Ready) return;
        int most = Gem("FlameblastPlayer").At(level)!.Combat!.Sets![0].Damage["fire"].Max, before = -1;
        foreach (double hold in new[] { 0.6, 1.1, 1.6, 2.1, 3, 6 })
        {
            double damage = Blast(level, 0, hold, 3, out _);
            int n = Stages(damage, most);
            output.WriteLine($"level {level} held {hold}: {damage}, {n} stages");
            Assert.InRange(damage - most * (1 + 0.75 * n), -1, 1);
            Assert.InRange(n, Math.Min(10, (int)(hold / 0.25) - 1), Math.Min(10, (int)(hold / 0.25) + 1));
            Assert.True(n > before || n == 10);
            before = n;
            double radius = (20 + 6 * n) * Cells;
            Assert.True(Blast(level, 0, hold, (int)radius - 1, out _) > 0);
            Assert.Equal(0, Blast(level, 0, hold, (int)radius + 12, out _));
        }
        Assert.Equal(10, before);
    }

    // "{0}% more Cast Speed": the ten stages of 2.5 s are there after 2.5 / 1.2 s at 20 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Flameblasts_quality_builds_its_stages_faster(int level)
    {
        if (!Ready) return;
        int most = Gem("FlameblastPlayer").At(level)!.Combat!.Sets![0].Damage["fire"].Max;
        double First(int quality, int stages)
        {
            for (double hold = 0.5; hold < 4; hold += 1 / 30.0)
                if (Stages(Blast(level, quality, hold, 3, out _), most) >= stages) return hold;
            return double.NaN;
        }
        double plain = First(0, 8) - First(0, 3), quick = First(20, 8) - First(20, 3);
        output.WriteLine($"five stages: {plain} s, with quality {quick} s");
        Assert.Equal(1.25, plain, 0.05);
        Assert.Equal(1.25 / 1.2, quick, 0.05);
    }

    // The client times a cast by its record, the server by the combat: the quality's cast speed is in both, and once (the client sums it in
    // combined_cast_speed_+%_final). Lightning Warp has it as its other quality.
    [Theory]
    [InlineData("FlameblastPlayer", 1, false, 20)]
    [InlineData("FlameblastPlayer", 20, false, 20)]
    [InlineData("BonestormPlayer", 1, false, 10)]
    [InlineData("BonestormPlayer", 20, false, 10)]
    [InlineData("AbyssalPactPlayer", 1, false, 20)]
    [InlineData("AbyssalPactPlayer", 20, false, 20)]
    [InlineData("LightningWarpPlayer", 1, true, 20)]
    [InlineData("LightningWarpPlayer", 20, true, 20)]
    public void The_client_is_told_the_cast_speed_the_server_casts_with(string effect, int level, bool further, int percent)
    {
        if (!Ready) return;
        (int Final, double Client, double Server) Timed(int quality)
        {
            var gem = quality > 0 ? Gem(effect).WithQuality(quality, further) : Gem(effect);
            var stats = InstanceGemsPoe2.Skill(gem, level, 0)!.Stats!;
            int Told(uint key) => stats.Where(x => x.Key == key).Select(x => x.Value).SingleOrDefault();
            int final = Told(InstanceGemsPoe2.CombinedCastSpeedFinalStat);
            return (final, Told(InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat) / 1000.0 / ((1 + Told(InstanceGemsPoe2.CombinedCastSpeedStat) / 100.0) * (1 + final / 100.0)),
                InstanceSessionPoe2.ActionSeconds(gem.Effect, InstanceGemsPoe2.SupportedCombat(gem, level, null), null));
        }
        var (plain, quick) = (Timed(0), Timed(20));
        Assert.Equal((0, percent), (plain.Final, quick.Final));
        Assert.True(plain.Server > 0);
        Assert.Equal(plain.Server, plain.Client, 6);
        Assert.Equal(quick.Server, quick.Client, 6);
        Assert.Equal(1 + percent / 100.0, plain.Server / quick.Server, 6);
    }

    // ---- Spark ----

    // "Projectiles fired at the same time can Hit the same target no more than once per second": the cast's one hit list is cleared a
    // second after the launch (client 0x141f48667: a timer from the launch, not from the hit). Three hundred sparks at 0.8 to 1.2 times their
    // speed: close by all come within the first second, one hit; where the slow ones come after it, a second one.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_spark_hits_again_once_the_casts_first_second_is_over(int level)
    {
        if (!Ready) return;
        int most = Gem("SparkPlayer").At(level)!.Combat!.Sets![0].Damage["lightning"].Max;
        (double Hits, List<double> At, double Launch) Fly(int x)
        {
            var s = Cast("SparkPlayer", level, 0, Still(200 + x, 200, Big, level: 1));
            s.BonusPlayerStats["number_of_additional_projectiles"] = 300;
            List<double> at = [];
            Use(s, 1, 1.01, 40);
            double had = 0, launch = 0;
            s.Handle(Release, 1.011);                                        // one cast only
            for (double t = 1.02; t < 5; t += 1 / 120.0)
            {
                Run(s, t, t + 0.0001);
                if (launch == 0 && s.LastSparks.Count > 0) launch = t;
                if (Lost(s, 0, Big) is var now && now != had) { at.Add(t); had = now; }
            }
            output.WriteLine($"{level}, {x} cells: {had / most} hits, launch {launch:0.00}, at {string.Join(" ", at.Select(a => a.ToString("0.00")))}");
            return (had / most, at, launch);
        }
        Assert.Equal(1, Fly(20).Hits);
        List<double> gaps = [];
        foreach (int x in new[] { 40, 60, 72, 76, 80, 84, 88 })
        {
            var (hits, times, launch) = Fly(x);
            Assert.Equal(times.Count, hits, 6);                              // never two at once
            var windows = times.Select(t => (int)Math.Floor(t - launch + 0.01)).ToList();
            Assert.Equal(windows.Distinct().Count(), windows.Count);         // and never two in one second since the launch
            gaps.AddRange(times.Zip(times.Skip(1), (a, b) => b - a));
        }
        Assert.NotEmpty(gaps);
        Assert.Contains(gaps, g => g < 0.95);                                // which is not a second since the last hit
    }

    // "{0}% increased Projectile Speed": 30 % at 20 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Sparks_fly_faster(int level)
    {
        if (!Ready) return;
        double Speed(int q)
        {
            var s = Cast("SparkPlayer", level, q, Still(200, 300, Big, level: 1));
            Use(s, 1, 2.5, 40);
            var legs = s.LastSparks[0].Flight.Legs;
            return legs.Sum(l => Math.Sqrt(Math.Pow(l.To.X - l.From.X, 2) + Math.Pow(l.To.Y - l.From.Y, 2))) / legs.Sum(l => l.End - l.Start);
        }
        Assert.Equal(1.3, Speed(20) / Speed(0), 0.03);
    }

    // The time of the first loss of life over 30 cells more of way.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Eye_of_winter_flies_faster(int level)
    {
        if (!Ready) return;
        double First(int q, int x)
        {
            var s = Cast("EyeOfWinterPlayer", level, q, Still(200 + x, 200, Big, level: 1));
            Use(s, 1, 1.01, 60);
            for (double t = 1.01; t < 8; t += 1 / 120.0) { Run(s, t, t + 0.0001); if (Lost(s, 0, Big) > 0) return t; }
            return double.NaN;
        }
        double plain = First(0, 50) - First(0, 20), quick = First(20, 50) - First(20, 20);
        output.WriteLine($"30 cells: {plain}, {quick}");
        Assert.Equal(1.3, plain / quick, 0.06);
    }

    // ---- radius ----

    // "+{0} to radius": Firestorm 0.2 m, Ball Lightning 0.4 m at 20 %: the edge moves out by as much. Firestorm's is a bolt's: it falls on
    // the one enemy at the storm's rim, and the second stands outside the storm.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("BallLightningPlayer", 1, 4)]
    [InlineData("BallLightningPlayer", 20, 4)]
    [InlineData("FirestormPlayer", 1, 2)]
    [InlineData("FirestormPlayer", 20, 2)]
    public void Its_radius_grows(string effect, int level, int units)
    {
        if (!Ready) return;
        int Key(int q) => Poe2Spells.Resolve(q > 0 ? Gem(effect).WithQuality(q) : Gem(effect), level)!.First.Stat("active_skill_base_area_of_effect_radius");
        Assert.Equal(units, Key(20) - Key(0));
        double Edge(int q)
        {
            int last = 0;
            for (int y = 1; y < 60; y++)
            {
                var s = effect == "FirestormPlayer" ? Cast(effect, level, q, Still(230, 226 + y, Big, level: 1), Still(230, 226, Big, level: 1))
                    : Cast(effect, level, q, Still(230, 200 + y, Big, level: 1));
                WornStats.Set(s, "_random", new Random(3));
                Use(s, 1, 9, 30);
                if (Lost(s, 0, Big) > 0) last = y;
            }
            return last;
        }
        double plain = Edge(0), wide = Edge(20);
        output.WriteLine($"{effect} {level}: {plain} -> {wide} cells, {units * Cells:0.0} expected");
        Assert.InRange(wide - plain, units * Cells - 1.01, units * Cells + 1.01);
    }

    // ---- others ----

    // "up to a maximum of {0}%": 10 more at 20 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Frost_bomb_exposes_up_to_sixty(int level)
    {
        if (!Ready) return;
        foreach (var (q, percent) in new[] { (0, 50), (10, 55), (20, 60) })
        {
            var s = Cast("FrostBombPlayer", level, q, Still(240, 200, Big, level: 1));
            int highest = 0;
            Use(s, 1, 1.05, 40);
            for (double t = 1.05; t < 7; t += 1 / 30.0) { Run(s, t, t + 0.001); highest = Math.Max(highest, s.MonsterExposure(0, Poe2DamageType.Fire, t)); }
            output.WriteLine($"{level} quality {q}: {highest}");
            Assert.InRange(highest, Math.Min(percent, 50), percent);
            if (q == 0) Assert.Equal(50, highest); else Assert.True(highest > 50);
        }
    }

    // "{0}% increased Curse Magnitudes": 10 % at 20 %.
    [Theory]
    [InlineData(1, 40)]
    [InlineData(20, 59)]
    public void Elemental_weakness_weighs_more(int level, int percent)
    {
        if (!Ready) return;
        double More(int q)
        {
            var s = Cast("ElementalWeaknessPlayer", level, q, Still(240, 200, Big, level: 20), Still(400, 200, Big, level: 20));
            Use(s, 1, 4, 40);
            return s.MonsterTakenMore(0, Poe2SkillKinds.Element.Fire, 4) - s.MonsterTakenMore(1, Poe2SkillKinds.Element.Fire, 4);
        }
        Assert.Equal(percent / 100.0, More(0), 6);
        Assert.InRange(More(20), Math.Floor(percent * 1.1) / 100 - 1e-6, Math.Ceiling(percent * 1.1) / 100 + 1e-6);
    }

    // "{0}% increased Cooldown Recovery Rate": 20 % at 20 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Frost_wall_is_ready_sooner(int level)
    {
        if (!Ready) return;
        double Between(int q)
        {
            var s = Cast("FrostWallPlayer", level, q, Still(300, 200, Big, level: 1));
            var starts = Use(s, 1, 30, 30, hold: 29).Where(m => BinaryPrimitives.ReadUInt16BigEndian(m.Message) == InstanceSkillsPoe2.ActionStartedId).Select(m => m.At).ToList();
            Assert.True(starts.Count > 2);
            return (starts[^1] - starts[0]) / (starts.Count - 1);
        }
        double cooldown = Gem("FrostWallPlayer").At(level)!.Combat!.CooldownMs / 1000.0, plain = Between(0), quick = Between(20);
        output.WriteLine($"{level}: cooldown {cooldown}, {plain} -> {quick}");
        Assert.Equal(cooldown - cooldown / 1.2, plain - quick, 0.07);
    }

    // "{0}% more Damage for each previous Ember fired in sequence": 2 more at 20 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Embers_grow_more_in_sequence(int level)
    {
        if (!Ready) return;
        double[] Hits(int q)
        {
            var s = Cast("EmberFusilladePlayer", level, q, Still(230, 200, Big, level: 1));
            List<double> seen = [];
            double had = 0;
            Use(s, 1, 1.01, 30, hold: 3);
            for (double t = 1.01; t < 9; t += 1 / 120.0)
            {
                if (t is > 4 and < 4.01) s.Handle(Release, t);
                Run(s, t, t + 0.0001);
                if (Lost(s, 0, Big) is var now && now != had) { seen.Add(now - had); had = now; }
            }
            return [.. seen];
        }
        double[] plain = Hits(0), more = Hits(20);
        output.WriteLine($"{string.Join(" ", plain)} | {string.Join(" ", more)}");
        Assert.Equal(plain.Length, more.Length);
        Assert.True(plain.Length > 1);
        Assert.Equal(plain[0], more[0]);
        int k = plain.Length - 1;
        Assert.Equal(1 + 0.05 * k, plain[^1] / plain[0], level == 1 ? 0.06 : 0.005);
        Assert.Equal((1 + 0.07 * k) / (1 + 0.05 * k), more[^1] / plain[^1], level == 1 ? 0.03 : 0.005);
    }

    // "Fires 2 additional Projectiles" at a chance of 10 % at 20 % (0.5 % a percent), rolled as the client does with the action's sequence.
    [Theory]
    [InlineData("FireballPlayer", 1)]
    [InlineData("FireballPlayer", 20)]
    [InlineData("FrostDartsPlayer", 1)]
    [InlineData("FrostDartsPlayer", 20)]
    public void One_cast_in_ten_fires_two_more(string effect, int level)
    {
        if (!Ready) return;
        // The first use after this many: its sequence, and what it strikes in a ring of enemies round the aim, one for each projectile.
        (uint Sequence, int Struck) Use1(int q, int before)
        {
            var ring = Enumerable.Range(-30, 61).Select(k => Still(200 + (int)Math.Round(60 * Math.Cos(k * 0.05)), 200 + (int)Math.Round(60 * Math.Sin(k * 0.05)), Big, level: 1)).ToArray();
            var s = Cast(effect, level, q, ring);
            ((Dictionary<uint, ushort>)typeof(InstanceSessionPoe2).GetField("_actionSequences", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!)[s.PlayerId] = (ushort)before;
            uint sequence = Convert.ToUInt32(WornStats.Call(s, "UpcomingSequence", s.PlayerId));
            return (sequence, Use(s, 1, 4, 60).Count(m => BinaryPrimitives.ReadUInt16BigEndian(m.Message) == InstanceSkillsPoe2.ActionHitId));
        }
        bool Two(uint sequence, int chance) => Poe2ProjectileCount.RolledVolley(0, chance, 0, sequence, InstanceSessionPoe2.DefaultPlayerId).Extra == 2;
        int plain = Use1(0, 0).Struck, more = 0;
        for (int before = 0; before < 30; before++)
        {
            var (sequence, struck) = Use1(20, before);
            Assert.Equal(Two(sequence, 10), struck > plain);
            if (struck > plain) more++;
        }
        output.WriteLine($"{effect} {level}: plain {plain}, more in {more} of 30");
        Assert.InRange(more, 1, 8);
    }

    // "{0}% chance to create an additional Infusion Remnant": 10 % at 20 %, by the dice.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Snap_leaves_a_second_remnant_one_time_in_ten(int level)
    {
        if (!Ready) return;
        int Left(int q, double dice)
        {
            var s = Cast("SnapPlayer", level, q, Still(250, 200, Big, level: 1));
            s.CombatRandom = s.ChargeRandom = new ItemWorldPoe2.Always(dice);
            InfusionsPoe2Tests.Afflict(s, 0, "ShockUntil", 9);
            Use(s, 1, 3, 50, target: 0);
            return s.Remnants.Count;
        }
        Assert.Equal((1, 2, 1), (Left(0, 0.05), Left(20, 0.05), Left(20, 0.15)));
    }

    // The second quality: 20 % more area at 20 %, 9 % more radius: 17 for 16, both cut to whole numbers as the client cuts them.
    [Fact]
    public void The_second_quality_of_Snap_widens_its_blast()
    {
        if (!Ready) return;
        double Reach(int q)
        {
            var s = Cast("SnapPlayer", 20, 0, Still(250, 200, Big, level: 1));
            var gems = (SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)typeof(InstanceSessionPoe2)
                .GetField("_gems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
            if (q > 0) gems[0] = (gems[0].Gem.WithQuality(q, further: true), gems[0].Level);
            var lines = new List<string>();
            s.MonsterTrace = lines.Add;
            InfusionsPoe2Tests.Afflict(s, 0, "ShockUntil", 9);
            Use(s, 1, 3, 50, target: 0);
            return double.Parse(lines.First(l => l.StartsWith("lab-area")).Split(' ')[^1], System.Globalization.CultureInfo.InvariantCulture);
        }
        Assert.Equal(1, Reach(20) - Reach(0), 3);
    }

    // "{0}% increased Magnitude of Shock": 10 % at 20 %. The warp's own explosion shocks a second enemy.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_warp_shocks_more(int level)
    {
        if (!Ready) return;
        double Shock(int q)
        {
            var s = Cast("LightningWarpPlayer", level, q, Still(240, 200, 1000, level: 1), Still(250, 200, Big, level: 1));
            s.GroundEffectsEnabled = false;
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0));
            _ = s.DamageMonsterQuietly(0, 800, 0.9).Count();
            Use(s, 1, 2.5, 40, target: 0);
            Assert.False(s.MonsterAlive(0));
            return s.MonsterShockFactor(1, 2.5) - 1;
        }
        double plain = Shock(0);
        output.WriteLine($"{level}: {plain} -> {Shock(20)}");
        Assert.True(plain > 0);
        Assert.Equal(plain * 1.1, Shock(20), 6);
    }

    // "{0}% more chance to Ignite": 20 % at 20 %, on the Flammability the hit leaves.
    [Theory]
    [InlineData("LivingBombPlayer", 1)]
    [InlineData("LivingBombPlayer", 20)]
    [InlineData("FlameWallPlayer", 1)]
    [InlineData("FlameWallPlayer", 20)]
    public void It_ignites_more_often(string effect, int level)
    {
        if (!Ready) return;
        // On 1.0.1 Living Bomb's quality is active_skill_ignite_effect_+%_final: not a greater chance, a stronger ignite.
        bool stronger = effect == "LivingBombPlayer";
        double strength = 0;
        static T Field<T>(object of, string name) => (T)of.GetType().GetField(name)!.GetValue(of)!;
        double Chance(int q)
        {
            strength = 0;
            // Enemies of the gem's level: a chance that is neither nothing nor whole.
            var s = Cast(effect, level, q, Still(230, 200, Big, level: level), Still(232, 204, Big, level: level));
            if (stronger) WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0));     // it ignites
            double top = 0;
            Use(s, 1, 1.05, 30, target: 0);
            for (double t = 1.05; t < 6; t += 0.02)
            {
                if (effect == "LivingBombPlayer" && t is > 2.5 and < 2.52) _ = s.DamageMonsterQuietly(0, (int)Math.Ceiling(s.MonsterAilmentThreshold(0) * 3), t).Count();
                Run(s, t, t + 0.0001);
                top = Math.Max(top, s.MonsterFlammability(1, t));
                if (top > 0) break;
            }
            strength = ((System.Collections.IEnumerable)WornStats.Get(s, "_spellDots")!).Cast<object>()
                .Where(d => Field<int>(d, "Monster") == 1 && Field<string>(d, "Key") == "ignite").Sum(d => Field<double>(d, "PerSecond"));
            return top;
        }
        double plain = Chance(0), before = strength, more = Chance(20), after = strength;
        output.WriteLine($"{effect} {level}: {plain} -> {more}");
        Assert.InRange(plain, double.Epsilon, 80);
        Assert.Equal(stronger ? 1 : 1.2, more / plain, 0.001);
        if (stronger) Assert.Equal(1.3, after / before, 0.001);     // 1.5 % for each percent
    }

    // "{0}% more Ignite Duration": 20 % at 20 %, from the buff the client gets.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Incinerates_ignites_last_longer(int level)
    {
        if (!Ready) return;
        double Seconds(int q)
        {
            var s = Cast("IncineratePlayer", level, q, Still(212, 200, Big, level: 1));
            typeof(InstanceSessionPoe2).GetMethod("GainFuel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [1_000]);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0));
            Use(s, 1, 1.01, 12, hold: 3);
            for (double t = 1.01; t < 3; t += 0.01)
            {
                Run(s, t, t + 0.0001);
                if (s.MonsterIgnitedUntil(0) is > 0 and var until) return until - t;
            }
            return 0;
        }
        double plain = Seconds(0), more = Seconds(20);
        output.WriteLine($"{level}: {plain} -> {more}");
        Assert.True(plain > 0);
        Assert.InRange(more - plain * 1.2, -0.03, 0.03);
    }

    // Shadow Assault: "Shades have 20% increased Duration" at 20 %.
    [Fact]
    public void Shadow_Assaults_quality_keeps_its_shade_longer()
    {
        if (!Ready) return;
        double Seconds(int q)
        {
            var s = Cast("ShadowAssaultPlayer", 20, q, Still(212, 200, Big, level: 1));
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "CreateShade", Slot(), (205, 200), 1.0, null)!) { }
            return s.Shades(1)[0].Until - 1;
        }
        Assert.Equal(1.2, Seconds(20) / Seconds(0), 0.001);
    }
}

/// <summary>The shortest time of a spell's channel, with its switch on and off.</summary>
[Collection(SharedState.Name)]
public class ShortestSpellChannelPoe2Tests : SharedState
{
    // base_minimum_channel_time_ms: let go at once, Incinerate burns for 0.6 s all the same.
    // Both ways the client says it: the button's (0x1ac) and the key's (0x1ad).
    [Theory]
    [InlineData(true, false, 0.6)]
    [InlineData(true, true, 0.6)]
    [InlineData(false, false, 0.06)]
    [InlineData(false, true, 0.06)]
    public void Incinerate_let_go_at_once_burns_its_shortest_time(bool rule, bool key, double seconds)
    {
        if (!Ready) return;
        InstanceSessionPoe2.ShortestSpellChannel = rule;
        var s = CasterQualityPoe2Tests.Cast("IncineratePlayer", 20, 0, Still(212, 200, 100_000_000, level: 1));
        typeof(InstanceSessionPoe2).GetMethod("GainFuel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [1_000]);
        int fuel = s.SkillFuel(Slot());
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 12, 0), 1);
        Run(s, 1, 1.05);
        s.Handle(Convert.FromHexString(key ? "01AD00" + Slot().ToString("X8") + "00" : "01AC00"), 1.06);
        Run(s, 1.06, 4);
        Assert.Equal(seconds, (fuel - s.SkillFuel(Slot())) / 1000.0, 0.03);
    }
}
