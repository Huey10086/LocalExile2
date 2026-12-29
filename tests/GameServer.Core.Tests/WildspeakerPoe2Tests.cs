using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Spirit Walker's stags and owl feathers (InstanceSessionPoe2.Wildspeaker.cs), each node with and without it.</summary>
public class WildspeakerPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;
    const int Stampede = 41401, Catha = 27773, Bounty = 46070, Mhacha = 4367, Sacred = 28254, Many = 100_000_000;
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    sealed class Middle() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    // Whatever has a chance happens.
    sealed class Sure() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0;
    }

    static InstanceSessionPoe2 World(string gem, int level, int[] nodes, params (int X, int Y)[] monsters)
    {
        var skill = PresetWorldPoe2.Gems.Gems.First(g => g.Name == gem);
        var s = PresetWorldPoe2.WithTree(CharacterClass.Huntress, [Poe2Passives.EncodeAscendancy(2), .. nodes], level, [new SavedGem(skill.Hash, level < 90 ? 1 : 20, 0)], [.. monsters.Select(m => new Poe2Monster(
            "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(m.X, m.Y, Many, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) })]);
        (s.CombatRules, s.GroundEffectsEnabled, s.CombatRandom) = (true, true, new Middle());
        WornStats.Set(s, "_random", new Middle());
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
        s.BonusPlayerStats["global_always_hit"] = 1;
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 5000;   // or the rounding shows
        if (skill.Weapons is { Count: > 0 } w) Assert.True(s.Arrange("wear", 0.01, PlayerStatBenchPoe2.BaseOf(w[0])).Result.Ok);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        return s;
    }

    // The player walks `metres` and is back at the start.
    static void Walk(InstanceSessionPoe2 s, double metres, double now)
    {
        int cells = (int)Math.Ceiling(InstanceSessionPoe2.AreaCells(10 * metres) / 2);
        s.Walk.Place(200 - cells, 200, now);
        s.Walk.Place(200, 200, now);
        s.Tick(now + 0.001);
    }

    static void Attack(InstanceSessionPoe2 s, double now)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 30, 0), now);
        s.Handle(Release, now + 0.001);
    }

    static void Play(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 0.01) s.Tick(t); }

    [Fact]
    public void Vivid_Stampede_gains_a_wisp_per_ten_metres_and_an_attack_spends_them_all()
    {
        if (!Ready) return;
        var without = World("Lightning Arrow", 90, []);
        Walk(without, 40, 1);
        Assert.Equal(0, without.VividWisps);
        Attack(without, 2);
        Play(without, 2.01, 5);
        Assert.Empty(without.StagLandings);

        var s = World("Lightning Arrow", 90, [Stampede]);
        Walk(s, 9, 1);
        Assert.Equal(0, s.VividWisps);
        Walk(s, 1.5, 1.1);
        Assert.Equal(1, s.VividWisps);
        Walk(s, 40, 1.2);
        Assert.Equal(3, s.VividWisps);
        Attack(s, 2);
        Assert.Equal(0, s.VividWisps);
        Play(s, 2.01, 5.5);
        Assert.Equal(12, s.StagLandings.Count);   // three stags, four landings each
        Assert.Equal(3, s.StagLandings.Select(l => l.Cell.Y).Distinct().Count());
        Assert.Equal(3, s.GroundEffectsNow.Count(g => g.Type == "ShockedGround"));
        // The first landing of the middle stag is the clip's first contact, at 60 a second.
        var first = s.StagLandings.Where(l => l.Cell.Y == 200).ToList();
        Assert.InRange(first[0].At, 2.58, 2.61);
        Assert.InRange(first[0].Cell.X, 234, 237);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Cathas_Guidance_gives_a_wisp_back_and_twenty_percent_more_damage_a_leap(int level)
    {
        if (!Ready) return;
        // Where the stag comes down each time.
        var probe = World("Lightning Arrow", level, [Stampede]);
        Walk(probe, 10.5, 1);
        Attack(probe, 2);
        Play(probe, 2.01, 5.5);
        var cells = probe.StagLandings.Select(l => l.Cell).ToArray();
        Assert.Equal(4, cells.Length);

        (List<int> Damage, List<int> Shock, int Wisps) Run(params int[] nodes)
        {
            var (damage, shock) = (new List<int>(), new List<int>());
            int wisps = 0;
            for (int k = 0; k < cells.Length; k++)
            {
                var s = World("Lightning Arrow", level, [Stampede, .. nodes], cells[k]);
                s.AilmentRandom = new Sure();
                WornStats.Set(s, "_random", new Sure());
                Walk(s, 10.5, 1);
                WornStats.Call(s, "SendStags", (30, 0), 2.0);
                double lands = 2 + InstanceSessionPoe2.LandsAt(k);
                Play(s, 2.001, lands - 0.02);
                int before = s.MonsterLife(0);
                Play(s, lands - 0.02, lands + 0.03);
                damage.Add(before - s.MonsterLife(0));
                shock.Add((int)Math.Round((s.MonsterShockFactor(0, lands + 0.03) - 1) * 1000));
                Play(s, lands + 0.03, 6);
                wisps = s.VividWisps;
            }
            return (damage, shock, wisps);
        }
        var (plain, with) = (Run(), Run(Catha));
        Assert.True(plain.Damage[0] > 0);
        Assert.Equal((0, 1), (plain.Wisps, with.Wisps));
        for (int k = 0; k < cells.Length; k++)
        {
            Assert.InRange(with.Damage[k], plain.Damage[k] * (1 + 0.2 * k) * 0.98 - 1, plain.Damage[k] * (1 + 0.2 * k) * 1.02 + 1);
            Assert.InRange(with.Shock[k], plain.Shock[k] * (1 + 0.2 * k) - 6, plain.Shock[k] * (1 + 0.2 * k) + 6);
        }
        Assert.True(plain.Shock[0] > 0);
    }

    [Fact]
    public void Sacred_Unitys_stags_turn_to_an_enemy_within_sixty_degrees_of_their_way()
    {
        if (!Ready) return;
        (int X, int Y) Last(int[] nodes, (int X, int Y) monster)
        {
            var s = World("Lightning Arrow", 90, [Stampede, .. nodes], monster);
            Walk(s, 10.5, 1);
            WornStats.Call(s, "SendStags", (30, 0), 2.0);
            Play(s, 2.001, 2.7);
            return s.StagLandings[0].Cell;
        }
        Assert.Equal(200, Last([], (230, 240)).Y);
        Assert.True(Last([Sacred], (230, 240)).Y > 210);
        Assert.Equal(200, Last([Sacred], (210, 240)).Y);   // 76 degrees off
    }

    // "Central Projectile of Owl Feather-Empowered Skills leaves a trail of Soaring Ground", for six seconds.
    [Fact]
    public void Sacred_Unitys_central_projectile_leaves_soaring_ground_after_a_feather()
    {
        if (!Ready) return;
        (int Trail, double Farthest, bool On, bool After) Trail(bool roll, params int[] nodes)
        {
            var s = World("Lightning Arrow", 90, nodes);
            Play(s, 0.11, 13);
            if (roll) Roll(s, 13);
            Play(s, 13.01, 14.5);
            s.Walk.Place(200, 200, 14.5);
            Attack(s, 14.5);
            Play(s, 14.51, 16.5);
            var ground = s.GroundEffectsNow.Where(g => g.Type == "FeatheredGround").ToList();
            Assert.All(ground, g => Assert.Equal(200, g.Centre.Y, 1.0));      // behind the middle one alone
            bool on = s.OnSoaringGround;
            Play(s, 16.51, 24);
            return (ground.Count, ground.Count == 0 ? 0 : ground.Max(g => g.Centre.X), on, s.GroundEffectsNow.Any(g => g.Type == "FeatheredGround"));
        }
        var with = Trail(true, Bounty, Sacred);
        Assert.True(with.Trail > 5 && with.Farthest > 240 && with.On && !with.After, $"{with}");
        Assert.Equal((0, 0.0, false, false), Trail(true, Bounty));
        Assert.Equal((0, 0.0, false, false), Trail(false, Bounty, Sacred));
    }

    static int Volley(InstanceSessionPoe2 s, double now)
    {
        Attack(s, now);
        int most = 0;
        for (double t = now + 0.01; t < now + 1.5; t += 0.01)
        {
            s.Tick(t);
            most = Math.Max(most, ((System.Collections.IList)WornStats.Get(s, "_skillProjectiles")!).Count);
        }
        return most;
    }

    static void Roll(InstanceSessionPoe2 s, double now) => s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 20), now);

    [Fact]
    public void Feathers_come_every_four_seconds_up_to_three_and_the_gift_makes_them_half_again_as_fast()
    {
        if (!Ready) return;
        int At(double time, params int[] nodes)
        {
            var s = World("Lightning Arrow", 90, nodes);
            Play(s, 0.11, time);
            return s.OwlFeathers;
        }
        Assert.Equal(0, At(14));
        Assert.Equal((0, 1, 3, 3), (At(3.9, Bounty), At(4.3, Bounty), At(12.3, Bounty), At(18, Bounty)));
        Assert.Equal((0, 1, 2), (At(2.6, Bounty, Mhacha), At(2.9, Bounty, Mhacha), At(5.6, Bounty, Mhacha)));
    }

    [Fact]
    public void A_roll_spends_a_feather_and_the_next_projectile_skill_has_two_more_projectiles()
    {
        if (!Ready) return;
        (int First, int Second, int Left) Shots(bool roll, params int[] nodes)
        {
            var s = World("Lightning Arrow", 90, nodes);
            Play(s, 0.11, 13);
            if (roll) Roll(s, 13);
            Play(s, 13.01, 14.5);
            return (Volley(s, 14.5), Volley(s, 16.5), s.OwlFeathers);
        }
        var plain = Shots(true);
        Assert.Equal(plain.First, plain.Second);
        Assert.Equal(plain.First, Shots(false, Bounty).First);
        var one = Shots(true, Bounty);
        Assert.Equal((plain.First + 2, plain.First), (one.First, one.Second));
        var all = Shots(true, Bounty, Mhacha);   // three feathers: 100 % more for each past the first
        Assert.Equal((plain.First + 6, plain.First), (all.First, all.Second));
    }

    [Fact]
    public void The_empowerment_waits_for_a_crossbows_shot_and_is_not_spent_on_loading()
    {
        if (!Ready) return;
        (int First, int Second) Shots(params int[] nodes)
        {
            var s = World("Fragmentation Rounds", 90, nodes);
            uint gem = InstanceGemsPoe2.GemSkillId(0);
            int Fire(double at)
            {
                s.Handle(PresetWorldPoe2.UseAt(gem, 20, 0), at);                             // loads
                s.Handle(Release, at + 0.01);
                Play(s, at + 0.02, at + 2.5);
                Assert.True(s.LoadedBolts(gem) > 0);
                s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(gem), 20, 0), at + 2.5);
                s.Handle(Release, at + 2.51);
                int most = 0;
                for (double t = at + 2.52; t < at + 4; t += 0.01)
                {
                    s.Tick(t);
                    most = Math.Max(most, ((System.Collections.IList)WornStats.Get(s, "_skillProjectiles")!).Count);
                }
                return most;
            }
            Play(s, 0.11, 13);
            Roll(s, 13);
            Play(s, 13.01, 14.5);
            return (Fire(14.5), Fire(19));
        }
        var plain = Shots();
        Assert.True(plain.First > 1);
        Assert.Equal(plain.First, plain.Second);
        Assert.Equal((plain.First + 2, plain.First), Shots(Bounty));
    }

    [Theory]
    [InlineData(1, 20, 5)]
    [InlineData(90, 25, 8)]
    public void The_empowerment_has_its_levels_speed_and_cold_and_each_feather_more_adds_as_much(int level, int speed, int cold)
    {
        if (!Ready) return;
        (int Speed, int Cold) Given(params int[] nodes)
        {
            var s = World("Lightning Arrow", level, nodes);
            Play(s, 0.11, 13);
            Roll(s, 13);
            Play(s, 13.01, 14.5);
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            var before = s.GemModifiers(skill);
            WornStats.Call(s, "NoteBountyUse", skill, 14.5);
            var with = s.GemModifiers(skill);
            int Cold(SkillModifiers m) => m.Gain.GetValueOrDefault((null, DamageType.Cold));
            return (with.ProjectileSpeedIncrease - before.ProjectileSpeedIncrease, Cold(with) - Cold(before));
        }
        Assert.Equal((0, 0), Given());
        var one = Given(Bounty);
        Assert.InRange(one.Speed, speed - 1, speed + 1);
        Assert.InRange(one.Cold, cold - 1, cold + 1);
        Assert.Equal((3 * one.Speed, 3 * one.Cold), Given(Bounty, Mhacha));
    }

    [Fact]
    public void The_central_arrow_of_an_empowered_skill_leaves_soaring_ground()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Shot(params int[] nodes)
        {
            var s = World("Lightning Arrow", 90, [Bounty, .. nodes]);
            Play(s, 0.11, 13);
            Roll(s, 13);
            Play(s, 13.01, 14.5);
            s.Walk.Place(200, 200, 14.5);
            Attack(s, 14.5);
            Play(s, 14.51, 16);
            return s;
        }
        Assert.DoesNotContain(Shot().GroundEffectsNow, g => g.Type == "FeatheredGround");
        var s = Shot(Sacred);
        var ground = s.GroundEffectsNow.Where(g => g.Type == "FeatheredGround").ToList();
        Assert.NotEmpty(ground);
        s.Walk.Place(100, 100, 16);
        Play(s, 16, 17.2);
        int Stat(string id) => ((Dictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", 17.2)!).GetValueOrDefault(id);
        Assert.False(s.OnSoaringGround);
        var off = (Stat("evasion_rating_+%"), Stat("damage_+%_when_on_full_life"), Stat("attack_speed_+%"), Stat("base_movement_velocity_+%"));
        s.Walk.Place(215, 200, 17.2);
        Play(s, 17.2, 17.3);
        Assert.True(s.OnSoaringGround);
        Assert.Equal((off.Item1 + 30, off.Item2 + 40, off.Item3 + 20, off.Item4 + 10),
            (Stat("evasion_rating_+%"), Stat("damage_+%_when_on_full_life"), Stat("attack_speed_+%"), Stat("base_movement_velocity_+%")));
        s.Walk.Place(100, 100, 17.3);
        Play(s, 17.3, 18.1);
        Assert.True(s.OnSoaringGround);   // it lingers for a second
        Play(s, 18.1, 18.6);
        Assert.False(s.OnSoaringGround);
    }
}
