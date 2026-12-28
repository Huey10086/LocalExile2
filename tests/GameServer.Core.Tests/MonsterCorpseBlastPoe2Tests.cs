using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>Monsters that explode corpses (PORTING-POE2.md, "Monsters that explode corpses"): the client's sizes, count and times.</summary>
[Collection(SharedState.Name)]
public class MonsterCorpseBlastPoe2Tests
{
    const string Warrior = "Metadata/Monsters/CrazedCannibalPicts/PictMaleAxeAxe", Other = "Metadata/Monsters/Other";
    static readonly Poe2Monsters.LevelStats Level10 = new(10, 100, 10, 10, 10, 10, 10);

    // The generator's row (build 27491293), with the given count and no other move.
    static Poe2MonsterSkills Table(int count) => Poe2MonsterSkills.Parse("""
        {"monsters":[{"id":"Metadata/Monsters/CrazedCannibalPicts/PictMaleAxeAxe","name":"Cultist Warrior","skills":[
         {"effect":1,"id":"AzmeriPictMaleDetonateDead","active":"monster_detonate_dead_area","castMs":1000,"levels":[[1,1,1]],"animation":"SpellAreaOfEffectFire","cooldownMs":5000,
          "stats":{"corpse_explosion_monster_life_%":2,"upheaval_number_of_spikes":COUNT,"active_skill_area_of_effect_radius_+%_final":-28,"spell_maximum_action_distance_+%":-60},
          "flags":["is_area_damage"],"spell":{"be":5.0,"inc":0.015,"min":1,"max":1},"role":"move"}]}]}
        """.Replace("COUNT", count.ToString()));

    static Poe2Monster Monster(string id, int x, int y, uint life = 100)
    {
        var variety = new Poe2Monsters.Variety(id, 260, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: 4,
            MovementSpeed: 1, MaxAgroRange: 60);
        return new(id, 260, 10, new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents), variety, Level10);
    }

    static bool Ready(InstanceSessionPoe2 s, double t) => s.KitMoveReady(0, "AzmeriPictMaleDetonateDead", t);

    // When the player (at 200,200) loses life in one use, counted from the start of the cast, and how much.
    static List<(double At, int Lost)> Use(int count, params (int X, int Y, uint Life)[] corpses)
    {
        var warrior = Monster(Warrior, 206, 200);
        warrior = warrior with { Kit = Poe2MonsterSkills.Build(Table(count).Find(Warrior), warrior) };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [warrior, .. corpses.Select(c => Monster(Other, c.X, c.Y, c.Life))], random: new Random(1)) { MonsterSkillsEnabled = true, AnimationClips = Poe2AnimationClips.Empty };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        for (int k = 1; k <= corpses.Length; k++) _ = s.DamageMonsterQuietly(k, s.MonsterLife(k), 0).Count();
        var lost = new List<(double, int)>();
        double start = -1;
        for (double t = 0; t < 6; t += 0.02)
        {
            int was = s.PlayerLife;
            bool ready = Ready(s, t);       // (its first use comes at a random part of its cooldown)
            _ = s.Tick(t).Count();
            if (ready && !Ready(s, t)) start = t;
            if (s.PlayerLife < was) lost.Add((t - start, was - s.PlayerLife));
        }
        return lost;
    }

    [Fact]
    public void The_sizes_and_times_are_the_clients()
    {
        var blast = Table(2).Find(Warrior)!.Skills.Select(Poe2MonsterSkills.CorpseBlastOf).Single();
        Assert.Equal(new CorpseBlast(2, 21, 14, 2, 0), blast);
        Assert.Equal(1, blast.FuseSeconds(50, 100));
        Assert.Equal(1, blast.FuseSeconds(100, 100));
        Assert.Equal(2, blast.FuseSeconds(200, 100), 9);
        Assert.Equal(3, blast.FuseSeconds(5000, 100));
        Assert.Equal(1.5, (blast with { OverrideMs = 1500 }).FuseSeconds(5000, 100));
    }

    [Fact]
    public void A_corpse_explodes_after_its_own_time_with_its_share_of_life()
    {
        var weak = Assert.Single(Use(2, (200, 203, 100)));
        var strong = Assert.Single(Use(2, (200, 203, 100_000)));
        Assert.InRange(weak.At, 1.55, 1.65);                            // the contact (0.6 s without a clip), then 1 s
        Assert.InRange(strong.At - weak.At, 1.95, 2.05);                // 3 s
        Assert.True(strong.Lost > weak.Lost + 500, $"{weak.Lost} then {strong.Lost}");
    }

    [Fact]
    public void Each_use_takes_its_count_of_the_corpses_near_the_aim()
    {
        // The second lies 13 cells from the player: outside the old 7.9, within the client's 14.
        (int, int, uint)[] two = [(200, 203, 100), (200, 213, 400)];
        Assert.Single(Use(1, two));
        Assert.Equal(2, Use(2, two).Count);
        Assert.Single(Use(2, (200, 203, 100), (200, 219, 400)));       // 19 cells: taken, but too far to hurt
        // It is used as soon as one explosion would reach the player, and not for one that could not.
        // (13.5 and 14.9 cells from him; the skill reaches 12 from the monster.)
        Assert.Single(Use(2, (210, 209, 100)));
        Assert.Empty(Use(2, (211, 210, 100)));
    }
}
