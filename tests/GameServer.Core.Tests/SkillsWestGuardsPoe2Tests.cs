using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The radii, times and amounts of the Druid's, the Duelist's and the Shadow's skills that the tests of their mechanics leave open (build
/// 27491293). The numbers are the stat sets'; a radius is in tenths of a metre, a cell 1.087 of them.</summary>
public class SkillsWestGuardsPoe2Tests
{
    const string Howl = "WolfArcticHowlPlayer", Storm = "ThunderstormPlayer", Entangle = "EntanglePlayer", Vines = "ThrashingVinesPlayer", Sandblast = "SandblastPlayer",
        Scour = "ChannelledSandScourPlayer", Awe = "ShockAndAwePlayer", Calamity = "WalkingCalamityPlayer", Tornado = "TornadoPlayer", Roar = "FerociousRoarMetaPlayer",
        Seismic = "SeismicCryPlayer", Prowess = "GladiatorsProwessPlayer", Perforate = "PerforatePlayer", Cyclone = "CyclonePlayer", Vortex = "BladeVortexPlayer";
    const int Much = 1_000_000_000;

    static double Cells(double tenths) => tenths;     // a unit of radius is a cell, a metre 10

    // How much of an enemy counts beside its middle.
    static double Body
    {
        get
        {
            object body = WornStats.Call(Fight("PerforatePlayer", 1, [Still(230, 200)]), "MonsterBody", 0)!;
            return (int)body.GetType().GetProperty("TargetingSize")!.GetValue(body)!;
        }
    }

    static InstanceSessionPoe2 World(string effect, int level, Poe2Monster[] monsters, params string[] others)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Druid, others: others);
        s.BonusPlayerStats["damage_+%"] = 99_900;                      // a thousand times, so that whole numbers say enough
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    static object Field(object of, string name) =>
        of.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)!.GetValue(of)!;

    // Every loss of the monsters, a thousandth of it.
    static List<(int I, double At, double Loss)> Losses(InstanceSessionPoe2 s, double from, double until, int count)
    {
        var losses = new List<(int, double, double)>();
        double[] life = [.. Enumerable.Range(0, count).Select(i => (double)s.MonsterLife(i))];
        for (double t = from; t < until; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            for (int i = 0; i < count; i++)
            {
                if (s.MonsterLife(i) != life[i]) losses.Add((i, t, (life[i] - s.MonsterLife(i)) / 1000));
                life[i] = s.MonsterLife(i);
            }
        }
        return losses;
    }

    // ---- Arctic Howl ----

    // 5 to 8 cold damage at the first level, 186 to 279 at the last, within 5.5 metres; who it hits is knocked back.
    [Theory]
    [Trait("Confirms", Howl)]
    [InlineData(1, 5, 8)]
    [InlineData(20, 186, 279)]
    public void The_howl_hurts_and_pushes_within_five_and_a_half_metres(int level, int least, int most)
    {
        if (!Ready) return;
        int reach = (int)(Cells(55) + InstanceSessionPoe2.AreaSlack + Body);
        var hits = new List<double>();
        for (Seed = 1; Seed <= 24; Seed++)
        {
            var s = World(Howl, level, [Still(200 + reach - 1, 200, Much), Still(200, 200 + reach + 3, Much)]);
            Use(s, 1, 3, 5);
            hits.Add(Lost(s, 0, Much) / 1000);
            Assert.Equal(0, Lost(s, 1, Much));
            Assert.True(s.MonsterCell(0, 3).X > 200 + reach, $"{s.MonsterCell(0, 3)}");
            Assert.Equal((200, 200 + reach + 3), s.MonsterCell(1, 3));
        }
        Seed = 0;
        Assert.All(hits, h => Assert.InRange(h, least * 0.99, most * 1.01));
        Assert.InRange(hits.Average(), (least + most) / 2.0 * 0.88, (least + most) / 2.0 * 1.12);
    }

    // One attack for each 5 Power, for 50 Power at most, when one of them is frozen; a normal enemy has 1.
    [Theory]
    [Trait("Confirms", Howl)]
    [InlineData(1, 5, 1)]
    [InlineData(20, 12, 2)]
    [InlineData(1, 50, 10)]
    [InlineData(20, 65, 10)]
    public void The_howl_empowers_an_attack_for_each_five_Power_up_to_fifty(int level, int enemies, int attacks)
    {
        if (!Ready) return;
        var s = World(Howl, level, [.. Enumerable.Range(0, enemies).Select(i => Still(206 + 3 * (i % 10), 188 + 3 * (i / 10), Much))]);
        WornStats.Call(s, "SpellFreeze", 0, 100.0);
        Assert.True(s.IsMonsterFrozen(0, 1));
        Use(s, 1, 2.5, 5);
        Assert.Equal(attacks, s.EmpoweredAttacks);
    }

    // It freezes only what is primed: its own cold builds nothing up, where a cold spell's does.
    [Theory]
    [Trait("Confirms", Howl)]
    [InlineData(1)]
    [InlineData(20)]
    public void The_howl_builds_no_freeze_up(int level)
    {
        if (!Ready) return;
        double Built(int slot)
        {
            var s = Fight(Howl, level, [Still(208, 200, 400_000)], CharacterClass.Druid, others: "IceNovaPlayer");
            s.StunBar = true;
            s.BonusPlayerStats["damage_+%"] = 9_900;
            double most = 0;
            s.Handle(PresetWorldPoe2.UseAt(Slot(slot), 8, 0), 1);
            s.Handle(Release, 1.02);
            for (double t = 1.03; t < 3; t += 1 / 30.0)
            {
                _ = s.Tick(t).Count();
                if (((Dictionary<int, InstanceSessionPoe2.Bar>)Field(s, "_freezeBars")).GetValueOrDefault(0) is { } bar) most = Math.Max(most, bar.Value);
            }
            Assert.True(Lost(s, 0, 400_000) > 0);
            return most;
        }
        Assert.True(Built(1) > 0);
        Assert.Equal(0, Built(0));
    }

    // Allies' attacks add cold for eight seconds, the empowered attacks theirs, and an empowered slam's ground stays chilled for four.
    [Theory]
    [Trait("Confirms", Howl)]
    [InlineData(1, 1, 2, 4, 5)]
    [InlineData(20, 37, 56, 121, 186)]
    public void The_howl_gives_allies_and_empowered_attacks_cold(int level, int allyLeast, int allyMost, int least, int most)
    {
        if (!Ready) return;
        var s = Fight(Howl, level, [Still(208, 200, Much)], CharacterClass.Druid, others: ["SummonSkeletalWarriorsPlayer", "FuriousSlamPlayer"]);
        SceneSetup.SecondTalisman(s, 0, 0.05);     // the howl is the wolf's, Furious Slam the bear's
        s.GroundEffectsEnabled = true;
        s.BonusSpirit = 1000;
        Use(s, 0.1, 2, 5, slot: 1);
        Assert.NotEmpty(s.MinionIds);
        object one = ((System.Collections.IList)Field(s, "_minions"))[0]!;
        double Added(double at)
        {
            double before = s.MonsterLife(0);
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "AllyCold", one, 0, at)!).Count();
            return before - s.MonsterLife(0);
        }
        Assert.Equal(0, Added(2));
        WornStats.Call(s, "SpellFreeze", 0, 100.0);
        double howled = 0;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 2);
        s.Handle(Release, 2.02);
        for (double t = 2.03; t < 4 && howled == 0; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            if (s.EmpoweredAttacks > 0) howled = t;
        }
        Assert.True(howled > 0);
        double more = (double)WornStats.Call(s, "MinionDamageMore", one, howled)!;
        double[] added = [.. Enumerable.Range(0, 300).Select(_ => Added(howled + 7.9))];
        Assert.Equal(allyLeast * more, added.Min(), 1.0 + allyLeast * 0.05);
        Assert.Equal(allyMost * more, added.Max(), 1.0 + allyMost * 0.05);
        Assert.InRange(added.Average(), (allyLeast + allyMost) / 2.0 * more * 0.93, (allyLeast + allyMost) / 2.0 * more * 1.07);
        Assert.Equal(0, Added(howled + 8.05));
        Assert.Equal((least, most), ((int, int))Field(s, "_empowerCold"));
        // The slam, and when its ground came and went.
        s.Handle(PresetWorldPoe2.UseAt(Slot(2), 8, 0), howled + 0.5);
        s.Handle(Release, howled + 0.55);
        double from = 0, until = 0;
        for (double t = howled + 0.56; t < howled + 10; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            if (!s.GroundEffectsNow.Any(g => g.Type == "ChilledGround")) continue;
            if (from == 0) from = t;
            until = t;
        }
        Assert.InRange(until - from, 3.8, 4.3);
    }

    // ---- Thunderstorm ----

    // A strike falls on an enemy within 2.3 metres of the middle, and strikes who stands within 0.8 metres of that one, in the storm or not.
    [Theory]
    [Trait("Confirms", Storm)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_strike_reaches_eight_tenths_of_a_metre_round_an_enemy_in_the_storm(int level)
    {
        if (!Ready) return;
        double body = Body, slack = InstanceSessionPoe2.SpellSlack;
        int inside = (int)(Cells(23) + slack + body) - 1, bolt = (int)(Cells(8) + slack + body) - 1;
        var s = World(Storm, level, [Still(220 + inside, 200, Much), Still(220 + inside + bolt, 200, Much), Still(220 + inside, 200 + bolt + 4, Much), Still(220 - inside - 4, 200, Much)]);
        s.BonusPlayerStats["lightning_damage_cannot_shock"] = 1;
        Use(s, 1, 14, 20);
        Assert.True(Lost(s, 0, Much) > 0);
        Assert.True(Lost(s, 1, Much) > 0);
        Assert.Equal(0, Lost(s, 2, Much));
        Assert.Equal(0, Lost(s, 3, Much));
    }

    // One each 350 ms on the whole; the same enemy may be struck again after half a second.
    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Storm)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_strike_falls_every_350_ms_and_on_the_same_enemy_after_half_a_second(int level)
    {
        if (!Ready) return;
        double strikes = 0, least = 99;
        for (Seed = 1; Seed <= 6; Seed++)
        {
            // Too far from each other for one strike to reach two.
            var s = World(Storm, level, [.. Enumerable.Range(0, 5).Select(k => Still(220 + (int)Math.Round(20 * Math.Cos(k * Math.Tau / 5)), 200 + (int)Math.Round(20 * Math.Sin(k * Math.Tau / 5)), Much))]);
            s.BonusPlayerStats["lightning_damage_cannot_shock"] = 1;
            Use(s, 1, 1.1, 20);
            strikes += Losses(s, 1.1, 16, 5).Count / 6.0;
            var alone = World(Storm, level, [Still(220, 200, Much)]);
            alone.BonusPlayerStats["lightning_damage_cannot_shock"] = 1;
            Use(alone, 1, 1.1, 20);
            var at = Losses(alone, 1.1, 16, 1).Select(l => l.At).ToList();
            least = Math.Min(least, at.Zip(at.Skip(1), (a, b) => b - a).Min());
        }
        Seed = 0;
        Assert.InRange(strikes, 12 / 0.35 - 3, 12 / 0.35 + 3);
        Assert.InRange(least, 0.48, 0.65);
    }

    // ---- Entangle ----

    // "Vines can stretch to a 2 metre length before breaking"; one that is not stretched so far holds for a second.
    [Theory]
    [Trait("Confirms", Entangle)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_vine_holds_for_a_second_and_two_metres(int level)
    {
        if (!Ready) return;
        (bool Holds, double Last) Pulled(double cells)
        {
            var s = World(Entangle, level, [Still(230, 206, Much)]);
            double full = 0, last = 0;
            Use(s, 1, 1.1, 20);
            for (double t = 1.1; t < 7; t += 1 / 60.0)
            {
                _ = s.Tick(t).Count();
                if (full == 0 && s.VinesOn(0) == 3)
                {
                    full = t;
                    s.PlaceMonster(0, (230, 200 + (int)cells), t);
                }
                if (full > 0 && t > full + 0.1 && s.VinesOn(0) > 0) last = t - full;
            }
            Assert.True(full > 0);
            return (last > 0, last);
        }
        // Farther than a new vine reaches (1.5 metres), nearer than an old one breaks.
        double body = Body;
        Assert.True(Cells(20) + body - 1 > Cells(15) + body + 1.5);
        Assert.InRange(Pulled(Cells(20) + body - 1).Last, 0.85, 1.1);
        Assert.False(Pulled(Cells(20) + body + 2).Holds);
    }

    // ---- Thrashing Vines ----

    // A vine strikes a metre to each side of the line it lies along, and no more.
    [Theory]
    [Trait("Confirms", Vines)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_vine_strikes_a_metre_to_each_side(int level)
    {
        if (!Ready) return;
        double half = Cells(10) + Body;
        int over = 0, beside = 0;
        for (Seed = 1; Seed <= 12; Seed++)
        {
            // The vines turn to the nearest: the second is often near one and not aimed at.
            var s = World(Vines, level, [Still(220, 200, Much), Still(220, 216, Much), Still(208, 192, Much)]);
            var sent = Use(s, 1, 1.1, 20);
            var struck = new List<(int I, double At)>();
            double[] life = [Much, Much, Much];
            for (double t = 1.1; t < 11; t += 1 / 60.0)
            {
                sent.AddRange(s.Tick(t).Select(m => (t, m)));
                for (int i = 0; i < 3; i++)
                {
                    if (s.MonsterLife(i) != life[i]) struck.Add((i, t));
                    life[i] = s.MonsterLife(i);
                }
            }
            foreach (var (at, m) in sent.Where(m => m.Message is [0x01, 0xfb, ..]))
            {
                int Of(int k) => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(m.AsSpan(m.Length - 16 + 4 * k));
                for (int i = 0; i < 3; i++)
                {
                    var cell = s.MonsterCell(i, 11);
                    double dx = Of(2) - Of(0), dy = Of(3) - Of(1), k = Math.Clamp(((cell.X - Of(0)) * dx + (cell.Y - Of(1)) * dy) / (dx * dx + dy * dy), 0, 1);
                    double off = Math.Sqrt(Math.Pow(Of(0) + dx * k - cell.X, 2) + Math.Pow(Of(1) + dy * k - cell.Y, 2));
                    bool hit = struck.Any(x => x.I == i && Math.Abs(x.At - at - InstanceSessionPoe2.VineContact) < 0.05);
                    if (off <= half - 0.5) { Assert.True(hit, $"{off} of {half}"); over++; }
                    if (off >= half + 0.5) Assert.False(hit, $"{off} of {half}");
                    if (off >= half + 0.5 && off <= half + Cells(4)) beside++;
                }
            }
        }
        Seed = 0;
        Assert.True(over > 50 && beside > 5, $"{over} {beside}");
    }

    // ---- Glory ----

    // Each hit of an attack gives a Glory for each Power of the enemy, half as much from a unique one; it takes a hundred.
    [Theory]
    [Trait("Confirms", Sandblast)]
    [InlineData(1)]
    [InlineData(20)]
    public void Sandblast_takes_a_hundred_Glory_from_the_Power_of_who_is_hit(int level)
    {
        if (!Ready) return;
        double After(MonsterRarity rarity)
        {
            var s = Fight(Sandblast, level, [Still(208, 200, Much, rarity)], CharacterClass.Duelist, others: Scour);
            Use(s, 1, 1.4, 8, slot: 1);
            for (double t = 1.4; t < 4 && Lost(s, 0, Much) == 0; t += 1 / 60.0) _ = s.Tick(t).Count();
            Assert.True(Lost(s, 0, Much) > 0);
            return s.GloryOf(Sandblast);
        }
        Assert.Equal(1, After(MonsterRarity.Normal), 6);
        Assert.Equal(Poe2SkillKinds.Power(MonsterRarity.Rare), After(MonsterRarity.Rare), 6);
        Assert.Equal(Poe2SkillKinds.Power(MonsterRarity.Unique) / 2.0, After(MonsterRarity.Unique), 6);
        Assert.Equal((99.0, false), Spent(Sandblast, level, 99, "active_skill_generates_mp_%_glory_per_attack_hit", 1));
        Assert.Equal((0.0, true), Spent(Sandblast, level, 100, "active_skill_generates_mp_%_glory_per_attack_hit", 1));
    }

    // Five for each shock, whoever is shocked; it takes fifty.
    [Theory]
    [Trait("Confirms", Awe)]
    [InlineData(1)]
    [InlineData(20)]
    public void Shock_and_Awe_takes_fifty_Glory_five_for_each_shock(int level)
    {
        if (!Ready) return;
        Assert.Equal((45.0, false), Spent(Awe, level, 9, "active_skill_hundred_times_generates_glory_per_shock", 5));
        Assert.Equal((0.0, true), Spent(Awe, level, 10, "active_skill_hundred_times_generates_glory_per_shock", 5));
    }

    // The Glory left and whether the skill worked, after so many times of what gives it, each on a normal enemy.
    static (double Left, bool Used) Spent(string effect, int level, int times, string source, double each)
    {
        var s = Fight(effect, level, [Still(208, 200, Much)], CharacterClass.Duelist);
        for (int k = 0; k < times; k++) WornStats.Call(s, "GainGemGlory", source, 0, 0.02 + 0.6 * k);
        double at = 1 + 0.6 * times;
        Assert.Equal(times * each, s.GloryOf(effect), 6);
        Use(s, at, at + 2, 5);
        return (s.GloryOf(effect), effect == Sandblast ? s.SandDisks(at + 2).Count == 1 : s.ShockAndAweUntil > at);
    }

    // Other disks make Sandblast's last twice as long at the most.
    [Theory]
    [Trait("Confirms", Sandblast)]
    [InlineData(1)]
    [InlineData(20)]
    public void Other_disks_lengthen_it_to_twenty_seconds_at_the_most(int level)
    {
        if (!Ready) return;
        var s = Fight(Sandblast, level, [Still(225, 200, Much)], CharacterClass.Duelist, others: Scour);
        s.FillGlory(0.9);
        Use(s, 1, 3, 5);
        double until = s.SandDisks(3).MaxBy(d => d.Until).Until;
        for (int k = 0; k < 7; k++)
        {
            s.GainCharges(ChargeTypePoe2.Frenzy, 3, 3 + 1.8 * k);
            Use(s, 3.01 + 1.8 * k, 4.8 + 1.8 * k, 10, slot: 1);
        }
        Assert.Equal(until + 10, s.SandDisks(15.6).MaxBy(d => d.Until).Until, 3);
    }

    // ---- Gladiator's Prowess ----

    // A Parried enemy it hits bursts: 60 % of the weapon's damage at the first level and 188 % at the last within 1.5 metres of it, and who is hit by
    // that bleeds.
    [Theory]
    [Trait("Confirms", Prowess)]
    [InlineData(1)]
    [InlineData(20)]
    public void Prowess_bursts_a_metre_and_a_half_round_a_Parried_enemy(int level)
    {
        if (!Ready) return;
        double share = 1 + Gem(Prowess).At(level)!.Combat!.Sets!.First(x => x.Set == 1).Multiplier / 10_000.0;
        string sword = Base(Gem(Prowess).Weapons![0]);
        int reach = (int)(Cells(15) + Body);
        // She glides up to the enemy; the circle of 200 units (18 cells) her swords swing in may hold the neighbour too: the burst is what it
        // loses more when the enemy was Parried.
        double unparried = 0;
        foreach (bool parried in new[] { false, true })
        {
            var s = Fight(Prowess, level, [Still(216, 200, Much), Still(216 + reach - 1, 200, Much), Still(216 + reach + 4, 200, Much)], CharacterClass.Duelist, [sword, sword]);
            s.BonusPlayerStats["damage_+%"] = 99_900;
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            if (parried) WornStats.Call(s, "ParryMonster", 0, 0.9, 0u, 30.0);
            s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 216, 200), 1);
            s.Handle(Release, 1.02);
            var losses = Losses(s, 1.03, 4, 3);
            Assert.Contains(losses, l => l.I == 0);
            Assert.DoesNotContain(losses, l => l.I == 2);
            var beside = losses.Where(l => l.I == 1).ToList();
            if (!parried)
            {
                Assert.True(beside.Count <= 1);
                unparried = beside.Sum(l => l.Loss);
                Assert.False(s.HasBuff(s.MonsterId(1), "bleeding", losses.First(l => l.I == 0).At + 0.1));
                continue;
            }
            Assert.InRange(beside[0].Loss - unparried, WeaponMean(sword) * share * 0.6, WeaponMean(sword) * share * 1.4);
            Assert.True(s.HasBuff(s.MonsterId(1), "bleeding", beside[0].At + 0.1));
        }
    }

    // ---- two weapons, reach, the drill ----

    // The skill's use as the session has it.
    static object UseOf(InstanceSessionPoe2 s) => WornStats.Call(s, "TriggeredUse", Slot(), ((ValueTuple<Poe2Gems.Gem, int, byte>)WornStats.Call(s, "GemOf", Slot())!).Item1, 0.5)!;

    static object Of(object use, string name) => use.GetType().GetProperty(name)!.GetValue(use)!;

    static InstanceSessionPoe2 Held(string effect, int level, params string[] wear)
    {
        var s = Fight(effect, level, [Still(206, 200)], CharacterClass.Duelist, wear);
        s.BonusPlayerStats["damage_+%"] = 99_900;
        Run(s, 0.1, 0.5);
        return s;
    }

    // Each of two weapons deals so much less with these.
    [Theory]
    [Trait("Confirms", Scour)]
    [Trait("Confirms", Perforate)]
    [InlineData(Scour, 1, -35)]
    [InlineData(Scour, 20, -35)]
    [InlineData(Perforate, 1, -20)]
    [InlineData(Perforate, 20, -20)]
    public void Two_weapons_deal_less_each(string effect, int level, int percent)
    {
        if (!Ready) return;
        string sword = Base(Gem(effect).Weapons![0]);
        double Mean(params string[] wear)
        {
            object use = UseOf(Held(effect, level, wear));
            var (min, max) = ((int, int))use.GetType().GetMethod("Damage", [typeof(int)])!.Invoke(use, [0])!;
            return (min + max) / 2.0;
        }
        Assert.Equal(1 + percent / 100.0, Mean(sword, sword) / Mean(sword), 2);
    }

    // And these are so much slower or faster with two.
    [Theory]
    [Trait("Confirms", Cyclone)]
    [Trait("Confirms", Vortex)]
    [InlineData(Cyclone, 1, -35)]
    [InlineData(Cyclone, 20, -35)]
    [InlineData(Vortex, 1, 30)]
    [InlineData(Vortex, 20, 30)]
    public void Two_weapons_change_its_pace(string effect, int level, int percent)
    {
        if (!Ready) return;
        string blade = Base(Gem(effect).Weapons![0]);
        double Seconds(params string[] wear)
        {
            var s = Held(effect, level, wear);
            object use = UseOf(s);
            return (double)Of(WornStats.Call(s, "PlayerAttackClock", Slot(), Of(use, "Weapon"), Of(use, "Combat"))!, "Seconds");
        }
        Assert.InRange(Seconds(blade) / Seconds(blade, blade), (1 + percent / 100.0) * 0.98, (1 + percent / 100.0) * 1.02);
    }

    // So many units farther than the weapon reaches.
    [Theory]
    [Trait("Confirms", Perforate)]
    [Trait("Confirms", Prowess)]
    [Trait("Confirms", Scour)]
    [InlineData(Perforate, 1, 5)]
    [InlineData(Perforate, 20, 5)]
    [InlineData(Prowess, 1, 5)]
    [InlineData(Prowess, 20, 5)]
    [InlineData(Scour, 1, 19)]
    [InlineData(Scour, 20, 19)]
    public void It_reaches_farther_than_the_weapon(string effect, int level, int units)
    {
        if (!Ready) return;
        string sword = Base(Gem(effect).Weapons![0]);
        object weapon = Of(UseOf(Held(effect, level, effect == Prowess ? [sword, sword] : [sword])), "Weapon");
        Assert.Equal(PresetWorldPoe2.Items[sword].Weapon!.Range + units, Convert.ToDouble(Of(weapon, "Range")), 3);
    }

    // The strikes between the first and the last take the weapon's time at 150 % more speed, the last at 15 % less.
    [Theory]
    [Trait("Confirms", Perforate)]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_strike_of_Perforate_has_its_own_pace(int level)
    {
        if (!Ready) return;
        var s = Held(Perforate, level, Base(3));
        double weapon = PresetWorldPoe2.Items[Base(3)].Weapon!.AttackMs / 1000.0 / 1.3;       // the gem attacks 30 % faster
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 1);
        // Each strike begins as the one before it ends: from end to end is how long it takes.
        var ends = new List<double>();
        for (double t = 1.01; t < 9; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            double end = (double)Field(s, "_attackFreeAt");
            if (end > t && (ends.Count == 0 || end > ends[^1] + 0.01)) ends.Add(end);
        }
        var times = ends.Zip(ends.Skip(1), (a, b) => b - a).ToList();
        Assert.True(times.Count >= 4, string.Join(' ', times));
        double[] kinds = [weapon / 2.5, weapon, weapon / 0.85];
        var of = times.Select(t => Array.FindIndex(kinds, k => Math.Abs(t - k) < weapon * 0.06)).ToList();
        Assert.True(of.All(k => k >= 0) && of.Distinct().Count() == 3, $"{weapon}: {string.Join(' ', times)}");
        Assert.All(of.Zip(of.Skip(1)), p => Assert.True(p.First == 2 ? p.Second == 0 || p.Second == 1 : p.Second != p.First || p.First == 0, string.Join(' ', of)));
    }

    // The drill is 3.2 metres long. Thrown with a two-handed weapon it has twice the area: it is so much longer.
    [Theory]
    [Trait("Confirms", Perforate)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_two_handed_weapon_throws_a_larger_drill(int level)
    {
        if (!Ready) return;
        double Length(int wield)
        {
            var s = Fight(Perforate, level, [Still(245, 200, Much)], CharacterClass.Duelist, [Base(wield)]);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1);
            var drills = (System.Collections.IList)Field(s, "_drills");
            for (double t = 1.02; t < 9; t += 1 / 60.0)
            {
                _ = s.Tick(t).Count();
                if (drills.Count > 0) return (double)Of(drills[0]!, "Length");
            }
            return 0;
        }
        double one = Length(3);
        Assert.Equal(Cells(32), one, 0.1);
        Assert.Equal(Math.Sqrt(2), Length(8) / one, 2);
    }

    // ---- Blade Vortex ----

    static InstanceSessionPoe2 Bladed(int level, params Poe2Monster[] around)
    {
        double period = PresetWorldPoe2.Items[Base(Gem(Vortex).Weapons![0])].Weapon!.AttackMs / 1000.0 / 2;
        var s = Fight(Vortex, level, [Still(249, 200, Much), .. around], CharacterClass.Shadow);
        s.BonusPlayerStats["damage_+%"] = 99_900;
        _ = s.ImpaleMonster(0, 1, 1, Slot(), 0.5).Count();
        double starts = period * 1.55 * 275.5837 / 416;     // the start clip's contact
        Use(s, 1, 1 + starts + period * 1.2, 5, hold: starts + period * 1.1);
        Assert.Equal(1, s.VortexBlades);
        return s;
    }

    // 540 degrees a second: a blade comes by every two thirds of a second.
    [Theory]
    [Trait("Confirms", Vortex)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_blade_goes_round_in_two_thirds_of_a_second(int level)
    {
        if (!Ready) return;
        var hits = Losses(Bladed(level, Still(214, 200, Much, MonsterRarity.Unique)), 2, 14, 2).Where(l => l.I == 1).Select(l => l.At).ToList();
        Assert.True(hits.Count >= 5, $"{hits.Count}");
        Assert.InRange((hits[^1] - hits[0]) / (hits.Count - 1), 0.64, 0.70);
    }

    // On an ellipse of 1.5 and 1.3 metres, up to a tenth more or less, 0.7 metres to each side: who stands farther out is never struck, and who
    // stands on its way is.
    [Theory]
    [Trait("Confirms", Vortex)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_blade_strikes_seven_tenths_of_a_metre_beside_its_way(int level)
    {
        if (!Ready) return;
        double far = Cells(15) * 1.1 + Cells(7) + Body + 1;
        for (Seed = 1; Seed <= 10; Seed++)
        {
            Poe2Monster At(double degrees, double cells) => Still(200 + (int)Math.Round(Math.Cos(degrees * Math.PI / 180) * cells), 200 + (int)Math.Round(Math.Sin(degrees * Math.PI / 180) * cells), Much, MonsterRarity.Unique);
            var s = Bladed(level, [.. Enumerable.Range(0, 8).Select(k => At(22 + 45 * k, far)), At(0, Cells(13))]);
            var struck = Losses(s, 2, 6, 10).Select(l => l.I).ToHashSet();
            Assert.Equal([9], struck);
        }
        Seed = 0;
    }

    // What it strikes with takes no Impale from anybody but the one the channel chose, and gives none.
    [Theory]
    [Trait("Confirms", Vortex)]
    [InlineData(1)]
    [InlineData(20)]
    public void Its_blades_extract_nothing_and_its_strokes_impale_nobody(int level)
    {
        if (!Ready) return;
        var s = Bladed(level, Still(214, 200, Much, MonsterRarity.Unique));
        _ = s.ImpaleMonster(1, 1, 4, Slot(), 2).Count();
        Assert.Equal(4, s.MonsterImpales(1, 2).Count);
        Assert.True(Losses(s, 2, 5, 2).Count(l => l.I == 1) >= 2);
        Assert.Equal(4, s.MonsterImpales(1, 5).Count);
        // With what makes other attacks impale.
        var gives = Fight(Vortex, level, [Still(214, 200, Much)], CharacterClass.Shadow);
        gives.BonusPlayerStats["inflict_impale_X_times_on_hit"] = 1;
        gives.BonusPlayerStats["damage_+%"] = 99_900;
        Use(gives, 1, 4, 5, hold: 2.5);
        Assert.True(Lost(gives, 0, Much) > 0);
        Assert.Empty(gives.MonsterImpales(0, 4));
    }

    // ---- Walking Calamity, Tornado, Ferocious Roar ----

    // Two seconds after a large meteor the same enemy may be the next one's.
    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Calamity)]
    [InlineData(1)]
    [InlineData(20)]
    public void After_two_seconds_a_large_meteor_may_come_again(int level)
    {
        if (!Ready) return;
        double least = 99;
        for (Seed = 1; Seed <= 4; Seed++)
        {
            var s = Fight(Calamity, level, [.. Enumerable.Range(0, 5).Select(k => Still(210 + 5 * k, 200, Much))], CharacterClass.Druid);     // a large one each 0.75 s
            s.FillGlory(0.9);
            Use(s, 1, 2.5, 5);
            var aimed = (Dictionary<int, double>)Field(Field(s, "_calamity"), "AimedAt");
            var last = new Dictionary<int, double>();
            for (double t = 2.5; t < 12; t += 1 / 30.0)
            {
                _ = s.Tick(t).Count();
                foreach (var (i, until) in aimed)
                {
                    if (last.TryGetValue(i, out double was) && was != until) least = Math.Min(least, until - was);
                    last[i] = until;
                }
            }
        }
        Seed = 0;
        Assert.InRange(least, 2 - 1e-6, 2.8);
    }

    // Who stands in its middle is left alone for a second; then it draws again.
    [Theory]
    [Trait("Confirms", Tornado)]
    [InlineData(1)]
    [InlineData(20)]
    public void Who_stood_in_the_middle_is_drawn_again_after_a_second(int level)
    {
        if (!Ready) return;
        var s = World(Tornado, level, [Still(280, 200, Much)]);
        Use(s, 1, 3, 20);
        s.PlaceMonster(0, (220, 200), 3);
        Run(s, 3, 3.07);                        // one pull, of none
        s.PlaceMonster(0, (242, 200), 3.07);
        double moved = 0;
        for (double t = 3.08; t < 6 && moved == 0; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            if (s.MonsterCell(0, t).X < 242) moved = t;
        }
        Assert.InRange(moved, 3.95, 4.2);
    }

    // "spell_damage_modifiers_apply_to_skill_dot".
    [Fact]
    [Trait("Confirms", Tornado)]
    public void Spell_damage_makes_the_Tornado_hurt_more()
    {
        if (!Ready) return;
        double Hurt(int spell)
        {
            var s = Fight(Tornado, 20, [Still(220, 200, Much)], CharacterClass.Druid);
            s.BonusPlayerStats["spell_damage_+%"] = spell;
            Use(s, 1, 3, 20);
            double before = s.MonsterLife(0);
            Run(s, 3, 6);
            return before - s.MonsterLife(0);
        }
        double plain = Hurt(0);
        Assert.True(plain > 100);
        Assert.InRange(Hurt(900) / plain, 5, 10.1);         // the character's own increases count beside
    }

    // The warcry in its socket gets 50 % more area, not more.
    [Theory]
    [Trait("Confirms", Roar)]
    [InlineData(1)]
    [InlineData(20)]
    public void The_warcry_in_its_socket_reaches_half_as_much_area_more(int level)
    {
        if (!Ready) return;
        double radius = Cells((int)(40 * Math.Sqrt(1.5))) + InstanceSessionPoe2.AreaSlack + Body;
        List<SavedGem> gems = [new(Gem(Roar).Hash, level, 0), new(Gem(Seismic).Hash, 1, 0, 0)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Druid, gems, [Still(200 + (int)radius - 1, 200, Much), Still(200, 200 + (int)radius + 2, Much)], random: new Random(1));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("wear", 0.01, Base(Gem(Roar).Weapons![0]));
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 0.9);
        Use(s, 1, 2.5, 5);
        Assert.True(Lost(s, 0, Much) > 0);
        Assert.Equal(0, Lost(s, 1, Much));
    }

    // What a channel takes while it is held, beside the same player who stands still. Its attack speed is the gem's own, which the cost does not follow.
    static double ManaOfThreeSeconds(string effect, int level)
    {
        InstanceSessionPoe2 One()
        {
            var s = Fight(effect, level, [Still(200, 230)], effect == "BearFuryOfTheMountainPlayer" ? CharacterClass.Druid : CharacterClass.Warrior);
            s.Arrange("mana", 0.02, "off");
            WornStats.Set(s, "_maximumMana", 5000);
            s.SetPools(mana: 1000);
            return s;
        }
        var (held, idle) = (One(), One());
        held.Handle(PresetWorldPoe2.UseAt(Slot(), 12, 0), 1);
        // The change into the bear counts the maximum anew.
        WornStats.Set(held, "_maximumMana", 5000);
        held.SetPools(mana: 1000);
        for (double t = 1.01; t < 3.995; t += 0.01)
        {
            held.Tick(t).ToList();
            idle.Tick(t).ToList();
        }
        Assert.Equal(Slot(), held.HeldSkillId);
        return idle.PlayerMana - held.PlayerMana;
    }

    [Theory]
    [InlineData("BearFuryOfTheMountainPlayer", 1, 444)]
    [InlineData("BearFuryOfTheMountainPlayer", 20, 2997)]
    [InlineData(Vortex, 1, 242)]
    [InlineData(Vortex, 20, 1634)]
    [InlineData(Cyclone, 1, 438)]
    [InlineData(Cyclone, 20, 2957)]
    public void A_held_channel_takes_its_mana_a_minute(string effect, int level, int perMinute)
    {
        if (!Ready) return;
        Assert.InRange(ManaOfThreeSeconds(effect, level), perMinute / 60.0 * 2.98 - 2, perMinute / 60.0 * 3 + 2);
    }

    // The end of a channel holds the player up for its share of the use time: with two swords Cyclone's is as long as with a two-handed one, though it turns slower.
    [Theory]
    [Trait("Confirms", Cyclone)]
    [Trait("Confirms", Vortex)]
    [InlineData(Cyclone, 1, 3.3, 1.8, false)]
    [InlineData(Cyclone, 20, 3.3, 1.8, false)]
    [InlineData(Cyclone, 1, 3.3, 1.8, true)]
    [InlineData(Vortex, 1, 2.0, 0.95, false)]
    [InlineData(Vortex, 20, 2.0, 0.95, false)]
    public void After_the_channel_its_end_holds_the_player_up(string effect, int level, double speed, double share, bool two)
    {
        if (!Ready) return;
        if (effect == Cyclone) share = 0;      // client 1.0.1 took the end off Cyclone's channel
        string weapon = two ? Base(Gem(effect).Weapons![0]) : Blade(effect);
        var s = Held(effect, level, two ? [weapon, weapon] : [weapon]);
        double stroke = PresetWorldPoe2.Items[weapon].Weapon!.AttackMs / 1000.0 / speed;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 12, 0), 1);
        for (double t = 1.01; t < 3; t += 0.01) _ = s.Tick(t).Count();
        s.Handle(Release, 3);
        for (double t = 3; t < 3.02; t += 0.01) _ = s.Tick(t).Count();
        Assert.InRange((double)Field(s, "_attackFreeAt"), 3 + stroke * share - 0.02, 3 + stroke * share + 0.03);
    }

    // The mana a channel takes follows faster attacks.
    [Theory]
    [Trait("Confirms", Cyclone)]
    [Trait("Confirms", Vortex)]
    [Trait("Confirms", "BearFuryOfTheMountainPlayer")]
    [InlineData(Cyclone, 20)]
    [InlineData(Vortex, 20)]
    [InlineData("BearFuryOfTheMountainPlayer", 20)]
    public void Faster_attacks_take_its_mana_faster(string effect, int level)
    {
        if (!Ready) return;
        int Rate(int faster)
        {
            var s = Fight(effect, level, [Still(200, 230)], effect == "BearFuryOfTheMountainPlayer" ? CharacterClass.Druid : CharacterClass.Warrior);
            s.Arrange("mana", 0.02, "off");
            if (faster > 0) s.BonusPlayerStats["attack_speed_+%"] = faster;
            return s.SkillCostPerMinute(Slot()).Mana;
        }
        Assert.Equal(1.5, Rate(50) / (double)Rate(0), 0.01);
    }

    // What both hands must hold (the client's 0x14229c250), as WieldableClasses rows: 0 nothing, 3 and 8 a sword, 12 a shield, 1 a dagger, 21 a buckler.
    [Theory]
    [Trait("Confirms", Cyclone)]
    [Trait("Confirms", Prowess)]
    [Trait("Confirms", "DuplicityPlayer")]
    [InlineData(Cyclone, 8, 0, true)]
    [InlineData(Cyclone, 3, 3, true)]
    [InlineData(Cyclone, 3, 0, false)]
    [InlineData(Cyclone, 3, 12, false)]
    [InlineData(Cyclone, 8, 12, false)]        // Giant's Blood
    [InlineData(Prowess, 3, 3, true)]
    [InlineData(Prowess, 8, 0, false)]
    [InlineData(Prowess, 3, 12, false)]
    [InlineData("DuplicityPlayer", 1, 21, true)]
    [InlineData("DuplicityPlayer", 1, 12, false)]
    [InlineData("DuplicityPlayer", 1, 0, false)]
    [InlineData("ChargedSlashPlayer", 3, 12, true)]
    public void A_skill_asks_for_both_hands(string effect, int main, int off, bool works)
    {
        if (!Ready) return;
        Assert.Equal(works, AttacksPoe2.HandsAllow(Gem(effect), main, off));
        if (main == 8 && off == 12) return;    // not held together without the keystone
        var s = Fight(effect, 1, [Still(206, 200)], CharacterClass.Duelist, off == 0 ? [Base(main)] : [Base(main), Base(off)]);
        s.GainCharges(ChargeTypePoe2.Frenzy, 3, 0.5);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1);
        Assert.Equal(works, s.LastPlayerAction is not null);
    }
}
