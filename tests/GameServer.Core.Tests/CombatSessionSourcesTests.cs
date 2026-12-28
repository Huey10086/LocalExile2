using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public partial class MonsterSkillsPoe2Tests
{
    [Fact]
    public void Unseeded_sessions_have_independent_rolls_and_seeded_replays_are_stable()
    {
        int[] Sample(Random? rng)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 500), random: rng);
            return [.. new[] { s.CombatRandom, s.AilmentRandom, s.StunRandom, s.ChargeRandom, s.SalvageRandom }
                .SelectMany(stream => Enumerable.Range(0, 12).Select(_ => stream.Next()))];
        }
        TestSupport.SeededRandom.Unseeded = true;     // as the server runs: the tests' own seed is off on this thread
        try
        {
            foreach (var pair in Sample(null).Chunk(12).Zip(Sample(null).Chunk(12)))
                Assert.NotEqual(pair.First, pair.Second);
        }
        finally { TestSupport.SeededRandom.Unseeded = false; }
        Assert.Equal(Sample(new Random(1)), Sample(new Random(1)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Area_hit_keeps_its_own_split_and_does_not_roll_melee_avoidance(bool geometry)
    {
        var shape = new GeometrySkill("Burst", new(1, 1, 4, 13, 13, 0, 7, 0, 0, false, false, false), 1, 0);
        var skill = new Poe2MonsterSkills.Skill(1, "Burst", "geometry_spell", 1000, [[1, 1, 1]],
            HitTypes: new Dictionary<string, int> { ["fire"] = 60, ["physical"] = 40 });
        var move = new MonsterMove("Burst", 0x108, MonsterMoveKind.Area, 0, 4, .5, 0, 30, 7, (100, 100), true)
            { Basic = true, Geometry = geometry ? shape : null, Hit = skill.HitProfile() };
        var kit = new MonsterKit(ZombieId, false, null, false, false, 0, [move], [], [], null, null);
        var nodes = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
        {
            [101] = new(101, "test", "test", [("base_fire_damage_resistance_%", 0, 50),
                ("base_physical_damage_reduction_rating", 0, 1200)])
        });
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 500, Skills: WarriorSkills),
            monsters: [Monster(ZombieId, 215) with { Kit = kit }], random: new Random(1),
            passives: [101], passiveNodes: nodes) { MonsterSkillsEnabled = true, CombatRules = true, HitTypes = Poe2HitTypes.Empty };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        Run(s, 2);
        // 60 fire halved by resistance, 40 physical reduced to 10 by armour.
        Assert.Equal(460, s.PlayerLife);
        Assert.Equal(100, s.MonsterLife(0));
        Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Hit, s.LastDefence);
    }

    [Fact]
    public void A_trigger_only_banner_never_turns_a_buff_slot_into_a_melee_hit()
    {
        var body = Monster(ZombieId, 203);
        var skill = new Poe2MonsterSkills.Skill(1195, "ExampleBanner", "add_buff_to_target_triggered",
            1000, [[1, 1, 2]], Role: "part");
        var kit = Poe2MonsterSkills.Build(new(ZombieId, "Banner", [skill]), body);
        Assert.True(kit!.SuppressBasicSwing);
        var s = InWorld(true, body with { Kit = kit });
        Run(s, 4);
        Assert.Equal(5000, s.PlayerLife);
    }

    [Fact]
    public void Wheel_slice_keeps_the_actual_multiplier_and_rotation_parts_are_not_attacks()
    {
        var body = Monster(ZombieId, 204);
        var skill = new Poe2MonsterSkills.Skill(1195, "GAShipWheelSlice", "geometry_attack",
            1000, [[1, 1, 2]], Role: "part", Multiplier: -2500);
        var kit = Poe2MonsterSkills.Build(new(ZombieId, "Wheel", [skill,
            skill with { Id = "Rotate", Active = "translate_rotate", Effect = 1200 }]), body)!;
        var move = Assert.Single(kit.Moves);
        Assert.True(kit.SuppressBasicSwing);
        Assert.Equal(MonsterMoveKind.Area, move.Kind);
        Assert.InRange(Math.Abs(body.Attack!.MaximumDamage * .75 - move.Damage.Max), 0, 1);
        var s = InWorld(true, body with { Kit = kit });
        Run(s, 2);
        Assert.True(s.PlayerLife < 5000);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(40)]
    public void Cold_soulrend_shots_apply_a_timed_drain_without_an_instant_hit(int level)
    {
        var body = Monster(ZombieId, 212) with { Level = (byte)level };
        var skill = new Poe2MonsterSkills.Skill(1195, "CoffinWretchBabySoulrend1", "monster_soulrend",
            2300, [[1, 1, 2]], ColdSoulrend: new(13.25, .0175, 1, 800, 2),
            Stats: new Dictionary<string, int> { ["base_skill_effect_duration"] = 500, ["skill_effect_duration_+%"] = 100 });
        var kit = Poe2MonsterSkills.Build(new(ZombieId, "Test", [skill]), body)!;
        Assert.Equal(1, Assert.Single(kit.Moves).ColdDot!.Seconds);
        var s = InWorld(true, body with { Kit = kit });
        for (int t = 0; t <= 100; t++)
        {
            double now = t * .05;
            s.Tick(now);
            if (!s.PlayerDots(now).ContainsKey("soulrend")) continue;
            Assert.Equal(5000, s.PlayerLife);
            // A level 10 drain at the default monster scale is less than one whole point.
            double rate = kit.Moves[0].ColdDot!.PerSecond;
            Assert.Equal(rate, s.PlayerDots(now)["soulrend"]);
            s.Tick(now + 1.1);
            Assert.Equal(5000 - (int)rate, s.PlayerLife);
            Assert.DoesNotContain("soulrend", s.PlayerDots(now + 1.1).Keys);
            return;
        }
        Assert.Fail("No drain was applied");
    }
}
