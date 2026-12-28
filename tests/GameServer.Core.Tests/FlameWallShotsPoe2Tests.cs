using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Flame Wall's "Any Projectiles fired through the wall by you and Allies deal added Fire damage" (at gem level 1: 2 to 3,
/// at 20: 27 to 41; with a Lightning Infusion 1 to 4 and 3 to 65 lightning). The character deals no damage of the projectile's own
/// types, so what a target loses is the wall's.</summary>
public class FlameWallShotsPoe2Tests
{
    const string Wall = "FlameWallPlayer";
    static readonly string[] All = ["physical", "fire", "cold", "lightning", "chaos"];

    static InstanceSessionPoe2 World(string projectile, int level, string left, string hand, IReadOnlyList<Poe2Monster> monsters, params (string Id, int Value)[] stats)
    {
        var s = Fight(Wall, level, monsters, CharacterClass.Sorceress, hand == "main_hand" ? [Base(projectile.Contains("Ammo") ? 18 : 6)] : [], projectile);
        s.CombatRules = true;
        foreach (string type in All) if (type != left) s.BonusPlayerStats[$"deal_no_{hand}_{type}_damage"] = 1;
        s.BonusPlayerStats[Poe2PassiveStats.ResoluteTechnique] = 1;   // always hits, never critically
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        return s;
    }

    static Poe2Monster[] Column(int x) => [.. Enumerable.Range(0, 90).Select(k => Still(x, 156 + k, level: 1))];

    // What the sparks of one cast took from the monsters they struck, the walls put down at the given places before.
    static double[] Sparks(int level, double at, int[] walls, params (string, int)[] stats)
    {
        var s = World("SparkPlayer", level, "fire", "spell", Column(255), stats);
        double t = 1;
        foreach (int x in walls) { Use(s, t, t + 1.2, x); t += 1.2; }
        Run(s, t, at);
        var before = Enumerable.Range(0, 90).Select(i => Lost(s, i)).ToArray();
        Use(s, at, at + 1.6, 40, slot: 1);
        return [.. Enumerable.Range(0, 90).Select(i => Lost(s, i) - before[i]).Where(l => l > 0)];
    }

    [Theory]
    [InlineData(1, 2, 3)]
    [InlineData(20, 27, 41)]
    public void Sparks_through_the_wall_deal_its_added_fire(int level, int min, int max)
    {
        if (!Ready) return;
        var through = Sparks(level, 2.3, [30]);
        Assert.NotEmpty(through);
        Assert.All(through, l => Assert.InRange(l, min, max));
        Assert.Empty(Sparks(level, 2.3, [-30]));      // the wall stands behind her
        Assert.Empty(Sparks(level, 10, [30]));        // 4.5 s and 6.4 s: it is out
    }

    // It is added damage of the projectile's hit: the player's increases count. A second wall adds nothing (0x141cfb500).
    [Fact]
    public void The_added_fire_grows_with_the_players_increases_and_not_with_a_second_wall()
    {
        if (!Ready) return;
        var more = Sparks(20, 2.3, [30], ("fire_damage_+%", 100));
        Assert.NotEmpty(more);
        Assert.All(more, l => Assert.InRange(l, 54, 82));
        var two = Sparks(20, 3.5, [30, 40]);
        Assert.NotEmpty(two);
        Assert.All(two, l => Assert.InRange(l, 27, 41));
    }

    // The explosion of a Ball Lightning that consumed a Fire Infusion is that projectile's hit: it has what the ball flew through.
    // The same rolls with the wall before and behind her; the target stands past the ball's bolts, where only the explosion reaches.
    [Theory]
    [InlineData(1, 2, 3)]
    [InlineData(20, 27, 41)]
    public void An_infused_balls_explosion_deals_the_walls_fire(int level, int min, int max)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Thrown(int wall, params Poe2Monster[] monsters)
        {
            var s = World("BallLightningPlayer", level, "fire", "spell", monsters);
            s.GroundEffectsEnabled = true;
            s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
            Use(s, 1, 2.3, wall);
            _ = s.GainInfusion(InfusionPoe2.Fire, 1, 2.2).Count();
            Use(s, 2.3, 9, 60, slot: 1);
            Assert.Equal(0, s.Infusions(InfusionPoe2.Fire));
            return s;
        }
        int end = 0;
        var probe = World("BallLightningPlayer", level, "fire", "spell", [Still(420, 420, level: 1)]);
        probe.GroundEffectsEnabled = true;
        _ = probe.GainInfusion(InfusionPoe2.Fire, 1, 0.9).Count();
        Use(probe, 1, 4.5, 60, slot: 1);
        end = (int)probe.GroundEffectsNow.Max(g => g.Centre.X);
        double Of(int wall) => Lost(Thrown(wall, Still(end, 221, level: 1)), 0);
        double plain = Of(-30);
        Assert.True(plain > 0);
        Assert.InRange(Of(30) - plain, min, max + 0.5);
    }

    // "Consumes a Lightning Infusion if possible to also add Lightning damage to the Projectile": the bolt and its burst.
    [Theory]
    [InlineData(1, 1, 4)]
    [InlineData(20, 3, 65)]
    public void An_infused_wall_adds_lightning_too(int level, int min, int max)
    {
        if (!Ready) return;
        double Of(bool infused)
        {
            var s = World("FrostboltPlayer", level, "lightning", "spell", [Still(260, 200, level: 1)]);
            if (infused) _ = s.GainInfusion(InfusionPoe2.Lightning, 1, 0.9).Count();
            Use(s, 1, 2.3, 30);
            Assert.Equal(0, s.Infusions(InfusionPoe2.Lightning));
            Use(s, 2.3, 5, 60, slot: 1);
            return Lost(s, 0);
        }
        Assert.InRange(Of(true), 2 * min, 2 * max);
        Assert.Equal(0, Of(false));
    }

    // An arrow: the added damage of an attack takes the skill's share of the damage, as the weapon's does.
    [Theory]
    [InlineData(1, 2, 3)]
    [InlineData(20, 27, 41)]
    public void Arrows_through_the_wall_deal_it_too(int level, int min, int max)
    {
        if (!Ready) return;
        double share = 1 + Gem("LightningArrowPlayer").At(1)!.Combat!.Sets!.First(x => x.Set == 0).Multiplier / 10000.0;
        double Of(int wall)
        {
            var s = World("LightningArrowPlayer", level, "fire", "main_hand", [Still(255, 200, level: 1)]);
            Use(s, 1, 2.3, wall);
            Use(s, 2.3, 4, 55, slot: 1, target: 0);
            return Lost(s, 0);
        }
        Assert.InRange(Of(30), Math.Floor(min * share), Math.Ceiling(max * share));
        Assert.Equal(0, Of(-30));
    }

    // A crossbow's bolt: the same flight as an arrow, so the wall's damage once, at the bolt's share.
    [Theory]
    [InlineData(1, 2, 3)]
    [InlineData(20, 27, 41)]
    public void A_crossbows_bolt_through_the_wall_deals_it_once(int level, int min, int max)
    {
        if (!Ready) return;
        double share = 1 + PresetWorldPoe2.Gems.Triggered("ArmourPiercingBoltsPlayer")!.At(1)!.Combat!.Sets!.First(x => x.Set == 0).Multiplier / 10000.0;
        double Of(int wall)
        {
            var s = World("ArmourPiercingBoltsAmmoPlayer", level, "fire", "main_hand", [Still(255, 200, level: 1)]);
            Use(s, 1, 1.8, 10, slot: 1);   // it loads
            Use(s, 1.8, 3.1, wall);
            var at = s.MonsterCell(0, 3.1);
            uint shot = s.NextAmmoUse(Slot(1));
            Assert.NotEqual(Slot(1), shot);
            s.Handle(PresetWorldPoe2.UseOn(shot, s.MonsterId(0), at.X, at.Y), 3.1);
            s.Handle(Convert.FromHexString("01AC00"), 3.12);
            Run(s, 3.13, 4.5);
            return Lost(s, 0);
        }
        Assert.InRange(Of(30), Math.Max(1, Math.Floor(min * share)), Math.Ceiling(max * share));
        Assert.Equal(0, Of(-30));
    }

    // "by you and Allies": what a Skeletal Sniper's shots take, one after the other, at a target the wall stands before.
    [Fact]
    public void An_allys_shots_through_the_wall_deal_it_too()
    {
        if (!Ready) return;
        (List<double> Shots, Poe2Monsters.Attack Attack) Of(int wall)
        {
            var s = Fight(Wall, 20, [Still(225, 200, level: 1)], CharacterClass.Witch, [], "SummonSkeletalSnipersPlayer");
            (s.BonusSpirit, s.CombatRules, s.CombatRandom) = (2000, true, new ItemWorldPoe2.Always(0.9999));   // no critical hits
            Run(s, 0.1, 4);
            Use(s, 4, 5.4, wall);
            var shots = new List<double>();
            double before = Lost(s, 0);
            for (double t = 5.4; t < 11; t += 1 / 30.0)
            {
                Run(s, t, t + 0.001);
                if (Lost(s, 0) - before is > 0 and var lost) shots.Add(lost);
                before = Lost(s, 0);
            }
            var minion = ((System.Collections.IList)s.GetType().GetField("_minions", Any)!.GetValue(s)!)[0]!;
            return (shots, ((Poe2Monster)minion.GetType().GetField("Monster", Any)!.GetValue(minion)!).Attack!);
        }
        var (with, attack) = Of(15);
        var (without, _) = Of(-30);
        Assert.NotEmpty(without);
        Assert.All(without, l => Assert.InRange(l, 1, attack.MaximumDamage));
        Assert.NotEmpty(with);
        Assert.InRange(with[0], attack.MinimumDamage + 27, attack.MaximumDamage + 41);
    }

    const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    // A supported shot that flies on after its hit (InstanceSessionPoe2.MinionHitSupports.cs) keeps what the wall gave it: each monster it
    // strikes loses the wall's share more than without one, with the support's less damage after the first.
    [Theory]
    [InlineData("Pierce I", 235, 200)]
    [InlineData("Fork", 235, 210)]
    public void An_allys_shot_that_flies_on_keeps_the_walls_damage(string support, int x, int y)
    {
        if (!Ready) return;
        var (sniper, second) = (PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Skeletal Sniper"), PresetWorldPoe2.Gems.Gems.First(g => g.Name == support));
        double[] Of(int wall)
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [new(sniper.Hash, 20, 0), new(second.Hash, 1, 0, 0), new(Gem(Wall).Hash, 20, 1)],
                [Still(900, 200, level: 1), Still(900, 210, level: 1)]);
            (s.PlayerClips, s.CombatRules, s.CombatRandom) = (PresetWorldPoe2.Clips, true, new ItemWorldPoe2.Always(0.9999));   // no critical hits
            s.Arrange("mana", 0.01, "on");
            Run(s, 0.1, 1);
            Use(s, 1, 2.4, wall, slot: 1);
            s.PlaceMonster(0, (225, 200), 2.4);
            s.PlaceMonster(1, (x, y), 2.4);
            var minion = ((System.Collections.IList)s.GetType().GetField("_minions", Any)!.GetValue(s)!)[0]!;
            ((MonsterWalk)minion.GetType().GetField("Walk", Any)!.GetValue(minion)!).Place((200, 200), 2.4);
            minion.GetType().GetField("FreeAt", Any)!.SetValue(minion, 100.0);   // no shot of its own
            var attack = ((Poe2Monster)minion.GetType().GetField("Monster", Any)!.GetValue(minion)!).Attack! with { MinimumDamage = 1000, MaximumDamage = 1000 };
            var before = new[] { Lost(s, 0), Lost(s, 1) };
            Assert.True((bool)SkillsEastWorldPoe2.Call(s, "MinionVolley", minion, attack, (200, 200), (225, 200), 2.4)!);
            Run(s, 2.4, 3.4);
            return [Lost(s, 0) - before[0], Lost(s, 1) - before[1]];
        }
        var (with, without) = (Of(15), Of(-30));
        for (int i = 0; i < 2; i++)
        {
            Assert.True(without[i] > 0);
            double share = without[i] / 1000.0;
            Assert.InRange(with[i] - without[i], 27 * share - 1, 41 * share + 1);
        }
    }

    // The Sniper's commanded Gas Arrow is a projectile too.
    [Fact]
    public void A_snipers_gas_arrow_takes_the_walls_damage()
    {
        if (!Ready) return;
        var sniper = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Skeletal Sniper");
        double Of(int wall)
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [new(sniper.Hash, 20, 0), new(Gem(Wall).Hash, 20, 1)], [Still(900, 200, level: 1)]);
            (s.PlayerClips, s.CombatRules, s.CombatRandom) = (PresetWorldPoe2.Clips, true, new ItemWorldPoe2.Always(0.9999));   // no critical hits
            s.Arrange("mana", 0.01, "on");
            Run(s, 0.1, 1);
            Use(s, 1, 2.4, wall, slot: 1);
            s.PlaceMonster(0, (225, 200), 2.4);
            var minion = ((System.Collections.IList)s.GetType().GetField("_minions", Any)!.GetValue(s)!)[0]!;
            ((MonsterWalk)minion.GetType().GetField("Walk", Any)!.GetValue(minion)!).Place((200, 200), 2.4);
            minion.GetType().GetField("FreeAt", Any)!.SetValue(minion, 100.0);
            var command = ((Poe2Monster)minion.GetType().GetField("Monster", Any)!.GetValue(minion)!).Kit!.Command! with { Damage = (1000, 1000) };
            double before = Lost(s, 0);
            _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "GasShot", minion, command, (225, 200), 2.4)!).ToList();
            return Lost(s, 0) - before;
        }
        var (with, without) = (Of(15), Of(-30));
        Assert.True(without > 0);
        double share = without / 1000.0;
        Assert.InRange(with - without, 27 * share - 1, 41 * share + 1);
    }

    // A split (Mana Tempest) launches with the parent's list and what it flew through: the targets it splits to lose the wall's damage too.
    [Fact]
    public void A_splits_projectiles_keep_the_walls_damage_and_the_hit_list()
    {
        if (!Ready) return;
        var parent = ProjectileContinuationPoe2.Fixed(chains: 1);
        parent.Trail.Add((1, (230, 200)));
        var copy = parent.SplitCopy(7);
        Assert.Equal(parent.Trail, copy.Trail);
        Assert.Contains(7, copy.Struck);
        Assert.Equal(VolleyHitsPoe2.Enabled, ReferenceEquals(parent.Hits, copy.Hits));

        // Its hit deals no other fire: what the wall adds is all that they lose.
        double[] Of(int wall)
        {
            var s = Fight("ManaTempestPlayer", 20, [Still(255, 200, level: 1), Still(255, 225, level: 1), Still(255, 175, level: 1)], CharacterClass.Sorceress, [], "FrostboltPlayer", Wall);
            s.CombatRules = true;
            foreach (string type in All) if (type != "fire") s.BonusPlayerStats[$"deal_no_spell_{type}_damage"] = 1;
            s.BonusPlayerStats[Poe2PassiveStats.ResoluteTechnique] = 1;
            Use(s, 1, 2.2, wall, slot: 2);
            Use(s, 2.2, 3.4, 5);
            s.Arrange("mana", 3.4, "off");           // the storm empowers a spell that costs mana, and drains what is left
            s.SetPools(mana: SceneSetupPoe2.Plenty);
            var before = new[] { Lost(s, 0), Lost(s, 1), Lost(s, 2) };
            Use(s, 3.4, 8, 55, slot: 1, target: 0);
            return [.. before.Select((b, i) => Lost(s, i) - b)];
        }
        var (with, without) = (Of(30), Of(-30));
        Assert.All(without, l => Assert.Equal(0, l));
        Assert.True(with[0] > 0);
        Assert.True(with[1] + with[2] > 0);
    }

    // The client copies the wall's action to the projectiles of a fork (0x141cf23f0).
    [Fact]
    public void A_forks_projectiles_keep_what_the_parent_flew_through()
    {
        var parent = ProjectileContinuationPoe2.Fixed(forks: 1);
        parent.Trail.Add((1, (230, 200)));
        var child = parent.Child();
        child.Trail.Add((2, (231, 200)));
        Assert.Equal([(1.0, (230, 200)), (2.0, (231, 200))], child.Trail);
        Assert.Single(parent.Trail);
    }
}
