using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Each node of the Deadeye in play: with it and without it, the difference its text says (passives.json, build 27491293).</summary>
public class DeadeyeAscendancyPoe2Tests(ITestOutputHelper output)
{
    const int Life = 1_000_000_000;
    const string Bow = "Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1";
    static readonly uint BowShot = InstanceGemsPoe2.GemSkillId(0), Second = InstanceGemsPoe2.GemSkillId(1);
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static bool Ready => PresetWorldPoe2.Ready && GameServer.Core.Protocol.Poe2Build.Is100;

    // A Deadeye with these nodes, a bow and Bow Shot, one still monster so many cells away. Every hit is 10000 added physical
    // damage and little else, and none is critical, so two worlds differ by the nodes alone.
    static InstanceSessionPoe2 World(int[] nodes, int away, string? second = null, bool crits = false, int life = Life, int seed = 1, string? support = null)
    {
        uint Hash(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SkillKind).Hash;
        Poe2Monster[] monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(200 + away, 200, (uint)life, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal })];
        List<SavedGem> gems = [new(Hash("Bow Shot"), 1, 0)];
        if (second is not null) gems.Add(new(Hash(second), 1, 1));
        // In the last gem's first socket.
        if (support is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == support && g.Kind == Poe2Gems.SupportKind).Hash, 1, second is null ? 0 : 1, 0));
        var s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, [.. nodes, Poe2Passives.EncodeAscendancy(1)], 90, gems, monsters);
        s.CombatRules = true;
        s.PlayerClips = PresetWorldPoe2.Clips;
        (s.CombatRandom, s.ChargeRandom) = (new Random(seed), new Random(seed));
        s.Arrange("wear", 0.01, Bow);
        s.Arrange("mana", 0.01, "on");
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = 10_000;
        s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 10_000;
        s.BonusPlayerStats["critical_strike_chance_+%"] = crits ? 0 : -100;
        return s;
    }

    static void Use(InstanceSessionPoe2 s, uint skill, int away, double at)
    {
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 200 + away, 200), at);
        s.Handle(Release, at + 0.01);
    }

    // The first hit of a Bow Shot: when it lands and what it takes.
    static (double At, int Damage) Hit(InstanceSessionPoe2 s, int away, double at = 1, uint? skill = null)
    {
        int before = (int)s.MonsterLife(0);
        Use(s, skill ?? BowShot, away, at);
        for (double t = at; t < at + 4; t += 0.002)
        {
            s.Tick(t);
            if ((int)s.MonsterLife(0) is var left && left != before) return (t, before - left);
        }
        return (0, 0);
    }

    static double Ratio(int[] nodes, int away) => (double)Hit(World(nodes, away), away).Damage / Hit(World([], away), away).Damage;

    [Fact]
    public void Projectile_damage_is_increased_by_12_percent()
    {
        if (!Ready) return;
        Assert.Equal(1.12, Ratio([39723], 30), 0.002);
    }

    [Theory]
    [InlineData(59542, 10, 1.0)]     // Far Shot: nothing in the first 3.5 metres, 20 % after 7
    [InlineData(59542, 100, 1.2)]
    [InlineData(41875, 10, 1.2)]     // Point Blank: the reverse
    [InlineData(41875, 100, 1.0)]
    public void The_projectile_specialisations_follow_the_distance_flown(ushort choice, int away, double ratio)
    {
        if (!Ready) return;
        Assert.Equal(ratio, Ratio([Poe2Passives.Encode(42416, choice)], away), 0.002);
    }

    [Fact]
    public void Projectile_speed_shortens_the_flight()
    {
        if (!Ready) return;
        double Flight(params int[] nodes) => Hit(World(nodes, 90), 90).At - Hit(World(nodes, 30), 30).At;
        double plain = Flight();
        output.WriteLine($"plain {plain}, one {Flight(46854)}, two {Flight(46854, 61461)}");
        Assert.Equal(1.1, plain / Flight(46854), 0.02);
        Assert.Equal(1.1, plain / Flight(61461), 0.02);
        Assert.Equal(1.2, plain / Flight(46854, 61461), 0.02);
        // The client's arrow flies by the record: the gem's and the bow's own attack.
        foreach (uint skill in new[] { BowShot, Poe2StartingSkills.WeaponAttackId })
        {
            Assert.Equal(0, World([], 30).RecordStat(skill, InstanceSessionPoe2.ProjectileSpeedStat));
            Assert.Equal(20, World([46854, 61461], 30).RecordStat(skill, InstanceSessionPoe2.ProjectileSpeedStat));
        }
    }

    // The node (10 %) and the support (40 %) add up, each once: in the flight and in the client's record.
    [Theory]
    [InlineData(null)]
    [InlineData("Fireball")]
    public void Projectile_speed_of_the_tree_and_of_a_support_count_once_each(string? spell)
    {
        if (!Ready) return;
        uint skill = spell is null ? BowShot : Second;
        InstanceSessionPoe2 Of(int away, bool node, bool support) => World(node ? [46854] : [], away, spell, support: support ? "Projectile Acceleration" : null);
        double Flight(bool node, bool support) => Hit(Of(80, node, support), 80, skill: skill).At - Hit(Of(30, node, support), 30, skill: skill).At;
        double plain = Flight(false, false);
        Assert.True(plain > 0.1, $"{plain}");
        foreach (var (node, support, percent) in new[] { (true, false, 10), (false, true, 40), (true, true, 50) })
        {
            output.WriteLine($"node {node}, support {support}: {plain / Flight(node, support):0.000}");
            Assert.Equal(1 + percent / 100.0, plain / Flight(node, support), 0.025);
            var s = Of(30, node, support);
            foreach (uint key in new[] { InstanceSessionPoe2.ProjectileSpeedStat, InstanceSessionPoe2.ArrowSpeedStat })
                Assert.Equal(percent, Assert.Single(s.PlayerSkills.First(k => k.Id == skill).RecordStats!, x => x.Key == key).Value);
        }
    }

    // Running Assault, "40% less Movement Speed Penalty from using Skills while moving": what an attack takes of the walk.
    [Fact]
    public void Running_Assault_takes_40_percent_of_the_penalty_away()
    {
        if (!Ready) return;
        double Penalty(params int[] nodes)
        {
            var s = World(nodes, 60);
            s.Handle(Convert.FromHexString("00630080B400000000"), 1);
            Use(s, BowShot, 60, 1.1);
            double slowest = 1;
            for (double t = 1.1; t < 2.5; t += 0.01) { s.Tick(t); slowest = Math.Min(slowest, s.Walk.Pace?.At(t) ?? 1); }
            return 1 - slowest;
        }
        double plain = Penalty();
        output.WriteLine($"plain {plain}, with {Penalty(61991)}");
        Assert.True(plain > 0.2, $"{plain}");
        Assert.Equal(0.6, Penalty(61991) / plain, 0.02);
    }

    [Fact]
    public void Skill_speed_and_the_added_projectile_are_in_the_attack()
    {
        if (!Ready) return;
        (double Uses, int Shots) Sheet(params int[] nodes)
        {
            var skill = BuildPresetPoe2Tests.Sheet(World(nodes, 30)).GetProperty("skills").EnumerateArray().First(k => k.GetProperty("name").GetString() == "Bow Shot");
            // The bow's own attack and the gem alike.
            foreach (var other in BuildPresetPoe2Tests.Sheet(World(nodes, 30)).GetProperty("skills").EnumerateArray())
                Assert.Equal(skill.GetProperty("projectiles").GetInt32(), other.GetProperty("projectiles").GetInt32());
            return (skill.GetProperty("usesPerSecond").GetDouble(), skill.GetProperty("projectiles").GetInt32());
        }
        var plain = Sheet();
        Assert.Equal(1.04, Sheet(3987).Uses / plain.Uses, 0.005);
        Assert.Equal(plain.Shots + 1, Sheet(12033).Shots);
    }

    [Fact]
    public void Frenzy_charges_last_25_percent_longer_for_each_node()
    {
        if (!Ready) return;
        double Lasts(params int[] nodes)
        {
            var s = World(nodes, 30);
            s.GainCharges(ChargeTypePoe2.Frenzy, 1, 1);
            double t = 1;
            while (s.Charges(ChargeTypePoe2.Frenzy, t) > 0 && t < 60) t += 0.01;
            return t - 1;
        }
        double plain = Lasts();
        Assert.Equal(1.25, Lasts(24295) / plain, 0.005);
        Assert.Equal(1.25, Lasts(35801) / plain, 0.005);
        Assert.Equal(1.5, Lasts(24295, 35801) / plain, 0.005);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Avidity_gives_another_frenzy_charge_half_the_time()
    {
        if (!Ready) return;
        double Mean(params int[] nodes) => Enumerable.Range(0, 400).Average(seed =>
        {
            var s = World(nodes, 30, seed: seed);
            s.GainCharges(ChargeTypePoe2.Frenzy, 1, 1);
            return s.Charges(ChargeTypePoe2.Frenzy, 1.01);
        });
        Assert.Equal(1, Mean());
        Assert.InRange(Mean(37336), 1.4, 1.6);
    }

    [Fact]
    public void Gathering_Winds_gives_tailwind_on_a_skill_use()
    {
        if (!Ready) return;
        int Stacks(params int[] nodes)
        {
            var s = World(nodes, 30);
            Hit(s, 30);
            return s.Tailwind;
        }
        Assert.Equal(0, Stacks());
        Assert.Equal(1, Stacks(30));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Thrilling_Chase_doubles_what_frenzy_charges_give_half_the_time()
    {
        if (!Ready || !PresetWorldPoe2.Clips.HasRepeatZones) return;
        List<int> Repeats(int runs, params int[] nodes) => [.. Enumerable.Range(0, runs).Select(seed =>
        {
            var s = World(nodes, 30, "Barrage", seed: seed);
            s.GainCharges(ChargeTypePoe2.Frenzy, 2, 0.02);
            Use(s, Second, 30, 1);
            for (double t = 1; t < 1.8; t += 0.02) s.Tick(t);
            Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 1.8));
            return s.ReadiedAttackRepeats(1.8);
        })];
        Assert.All(Repeats(5), r => Assert.Equal(4, r));               // two, and one for each charge
        var with = Repeats(200, 23508);
        Assert.All(with, r => Assert.True(r is 4 or 6, $"{r}"));
        Assert.InRange(with.Count(r => r == 6), 75, 125);
    }

    // Marked with Voltaic Mark and electrocuted, which activates and consumes the mark.
    static (InstanceSessionPoe2 Session, double At) Electrocuted(params int[] nodes)
    {
        var s = World(nodes, 30, "Voltaic Mark");
        Use(s, Second, 30, 1);
        for (double t = 1; t < 2.5; t += 0.02) s.Tick(t);
        return (s, 2.5);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Bullseye_leaves_ten_critical_weakness_where_a_mark_is_consumed()
    {
        if (!Ready) return;
        (InstanceSessionPoe2 Session, double At) Consumed(params int[] nodes)
        {
            var (s, at) = Electrocuted(nodes);
            Assert.Contains("VoltaicMarkPlayer", s.MonsterDebuffs(0, at));
            s.ElectrocuteForTest(0, at);
            Assert.DoesNotContain("VoltaicMarkPlayer", s.MonsterDebuffs(0, at));
            return (s, at);
        }
        var (plain, when) = Consumed();
        Assert.Equal(0, plain.MonsterCriticalWeakness(0, when));
        var (with, from) = Consumed(24226);
        Assert.Equal(10, with.MonsterCriticalWeakness(0, from + 7.9));
        Assert.Equal(0, with.MonsterCriticalWeakness(0, from + 8.1));
        Assert.Contains("critical_weakness", with.BuffsOn(with.MonsterId(0)));

        // No critical hits of its own: one hit in ten is one on this monster.
        int Critical(bool bullseye)
        {
            int n = 0;
            Parallel.For(0, 300, new ParallelOptions { MaxDegreeOfParallelism = 8 }, seed =>
            {
                var (s, at) = Consumed(bullseye ? [24226] : []);
                s.CombatRandom = new Random(seed);
                if (Hit(s, 30, at + 0.1).Damage > 0 && s.LastAttackCritical) Interlocked.Increment(ref n);
            });
            return n;
        }
        Assert.Equal(0, Critical(false));
        Assert.InRange(Critical(true), 15, 48);
    }

    [Fact]
    public void Mark_effect_raises_the_electrocution_a_mark_adds()
    {
        if (!Ready) return;
        double Factor(params int[] nodes)
        {
            var (s, at) = Electrocuted(nodes);
            return s.ElectrocuteBuildupForTest(0, at) - 1;
        }
        double plain = Factor();
        Assert.True(plain > 0);
        Assert.Equal(1.12, Factor(29871) / plain, 0.0001);
        Assert.Equal(1.12, Factor(49165) / plain, 0.0001);
        Assert.Equal(1.12, Factor(33215) / plain, 0.0001);
        Assert.Equal(1.24, Factor(29871, 49165) / plain, 0.0001);
    }

    const ushort CalledShots = 59913;

    // A Deadeye with Called Shots, these marks in its sockets, and monsters so many cells away.
    static InstanceSessionPoe2 Calling(int[] nodes, string[] marks, params int[] away)
    {
        var gems = PresetWorldPoe2.Gems.Gems;
        List<SavedGem> saved = [];
        if (nodes.Contains(CalledShots))
        {
            saved.Add(new(gems.First(g => g.Effect.Id == "MetaDeadeyeMarksPlayer").Hash, 20, InstanceGemsPoe2.FirstAscendancySlot));
            saved.AddRange(marks.Select((m, k) => new SavedGem(gems.First(g => g.Effect.Id == m).Hash, 20, InstanceGemsPoe2.FirstAscendancySlot, k)));
        }
        var s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, [.. nodes, Poe2Passives.EncodeAscendancy(1)], 90, saved,
            [.. away.Select(x => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(200 + x, 200, Life, MonsterObjectPoe2.BaseComponents)))]);
        s.CombatRules = true;
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static int[] Marked(InstanceSessionPoe2 s, string mark, double at) => [.. Enumerable.Range(0, 5).Where(i => s.MonsterDebuffs(i, at).Contains(mark))];

    [Fact]
    public void Called_Shots_marks_an_unmarked_enemy_every_five_seconds()
    {
        if (!Ready) return;
        const string Mark = "VoltaicMarkPlayer";
        // Whom each change of the mark takes, and when.
        static List<(double At, int Monster)> Changes(InstanceSessionPoe2 s, double until)
        {
            var seen = new List<(double, int)>();
            int last = -1;
            for (double t = 0.05; t < until; t += 0.05)
            {
                s.Tick(t);
                if (Marked(s, Mark, t) is [var i] && i != last) seen.Add((t, last = i));
            }
            return seen;
        }
        Assert.Empty(Changes(Calling([], [Mark], 10, 20), 12));
        Assert.Empty(Changes(Calling([CalledShots], [], 10, 20), 12));
        var marks = Changes(Calling([CalledShots], [Mark], 10, 20, 400), 13);
        Assert.Equal([0, 1, 0], marks.Select(m => m.Monster));     // the nearest, then the one without the mark
        Assert.Equal(5, marks[1].At - marks[0].At, 0.11);
        Assert.Equal(5, marks[2].At - marks[1].At, 0.11);
        Assert.Empty(Changes(Calling([CalledShots], [Mark], 400), 12));      // nobody within 10 metres
        Assert.Single(Changes(Calling([CalledShots], [Mark], 10), 7));      // one enemy keeps its mark
    }

    [Fact]
    public void Called_Shots_gives_a_consumed_mark_to_another_enemy()
    {
        if (!Ready) return;
        const string Mark = "VoltaicMarkPlayer";
        var s = Calling([CalledShots], [Mark], 10, 20, 30);
        double t = 0;
        while (Marked(s, Mark, t).Length == 0 && t < 5) s.Tick(t += 0.05);
        Assert.Equal([0], Marked(s, Mark, t));
        s.ElectrocuteForTest(0, t);
        Assert.Equal([1], Marked(s, Mark, t));                     // at once
        s.ElectrocuteForTest(1, t + 0.5);
        Assert.Empty(Marked(s, Mark, t + 0.5));                    // not again so soon
        for (double at = t; at < t + 5.2; at += 0.05) s.Tick(at);
        Assert.Single(Marked(s, Mark, t + 5.2));                   // the next of every five seconds
    }

    [Fact]
    public void Called_Shots_takes_its_sockets_in_turn_and_pays_their_cost()
    {
        if (!Ready) return;
        var s = Calling([CalledShots], ["VoltaicMarkPlayer", "FreezingMarkPlayer"], 10, 20);
        s.Arrange("mana", 0.01, "off");
        int full = s.PlayerMana, least = full;
        for (double t = 0.05; t < 6; t += 0.05)
        {
            s.Tick(t);
            least = Math.Min(least, s.PlayerMana);
        }
        Assert.Single(Marked(s, "VoltaicMarkPlayer", 6));
        Assert.Single(Marked(s, "FreezingMarkPlayer", 6));
        Assert.NotEqual(Marked(s, "VoltaicMarkPlayer", 6), Marked(s, "FreezingMarkPlayer", 6));
        Assert.True(least < full);
    }
}
