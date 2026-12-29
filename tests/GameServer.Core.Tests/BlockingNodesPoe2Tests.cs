using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The nodes about Parry and a raised shield, each stat given to the player in a fight.</summary>
[Collection(SharedState.Name)]
public class BlockingNodesPoe2Tests : SpiritKitPoe2
{
    const uint Many = 100_000_000;

    static Poe2Monster At(int x, int y) => Still(x, Many) is var m ? m with { Object = m.Object with { GridY = y } } : null!;

    // The buckler or shield worn and held to the east from the second second on.
    static InstanceSessionPoe2 Raised(ushort raises, (string, int)[] stats, params Poe2Monster[] monsters)
    {
        var s = With(Fight("RollingSlamPlayer", 1, null, 1, monsters: monsters), stats);
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1000;
        s.BonusPlayerStats["base_maximum_life"] = 100_000;
        (s.CombatRules, s.PlayerClips) = (true, PresetWorldPoe2.Clips);
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
        Assert.True(s.Arrange("wear", 1.2, $"{OneHanded.Id} + {OffHandOf(raises).Id}").Result.Ok);
        s.Arrange("heal", 1.5);
        HoldBlock(s, 10, 0, 2);
        return s;
    }

    static Poe2Items.ItemType OneHanded => PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "One Hand Mace" && Poe2Items.IsGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First();

    static readonly byte[] Release = Convert.FromHexString("01AC00");

    [Fact]
    public void Parry_strikes_all_in_its_sweep_and_farther_with_more_area()
    {
        if (!Ready) return;
        // One it parries, the rest of the way ahead, to each side and behind.
        (int X, int Y)[] places = [(206, 200), .. Enumerable.Range(0, 60).Select(k => (210 + k, 200)), (200, 225), (200, 175), (190, 200), (180, 200)];
        bool[] Struck(params (string, int)[] stats)
        {
            var s = Raised(Parries, stats, [.. places.Select(p => At(p.X, p.Y))]);
            SpiritKitPoe2.Struck(s, 0, 2.5);
            Assert.All(places.Select((_, i) => s.MonsterLife(i)), life => Assert.Equal((int)Many, life));   // the clip's contact is 145 ms off
            Run(s, 2.5, 2.6);
            Assert.All(places.Select((_, i) => s.MonsterLife(i)), life => Assert.Equal((int)Many, life));
            Run(s, 2.6, 2.7);
            var hit = places.Select((_, i) => s.MonsterLife(i) < Many).ToArray();
            Assert.Equal(hit, places.Select((_, i) => s.MonsterParried(i, 2.7)));
            return hit;
        }
        int Farthest(bool[] hit) => places.Zip(hit).Where(p => p.Second && p.First.Y == 200).Max(p => p.First.X) - 200;
        var (plain, wider) = (Struck(), Struck(("parry_area_of_effect_+%", 125)));
        Assert.True(plain[0]);
        Assert.Equal([false, false, false, false], plain[^4..]);
        // The bare hand's 8 cells and 16 of bonus, and the body reached; half as far again by 1.5 times the radius.
        int body = Farthest(plain) - 24;
        Assert.InRange(body, 0, 5);
        Assert.InRange(Farthest(wider) - body, 35, 37);
        Assert.InRange(Farthest(Struck(("base_skill_area_of_effect_+%", 125))) - body, 35, 37);
    }

    [Fact]
    public void Parry_range_is_how_far_off_an_attacker_may_stand()
    {
        if (!Ready) return;
        int First(params (string, int)[] stats) => Enumerable.Range(5, 80).First(away =>
        {
            var s = Raised(Parries, stats, Still(200 + away, Many));
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(5, 5, 1500, 2, 0, 0), 2.3, 0, true);
            return 2.3 - s.LastParry > 0.01;
        });
        Assert.Equal(First() + 5, First(("active_block_maximum_distance_+%", 50)));     // of its 10 cells
    }

    [Fact]
    public void Parrying_a_projectile_gives_the_next_melee_attack_more_damage()
    {
        if (!Ready) return;
        const string Stat = "parry_successfully_parrying_projectile_gives_damage_+%_to_your_next_melee_attack";
        double[] Blows(bool shot, params (string, int)[] stats)
        {
            var s = Raised(Parries, stats, Still(206, Many));
            SpiritKitPoe2.Struck(s, 0, 2.5, shot: shot ? new Poe2Monsters.ShotProjectile("", 100, 2) : null);
            Run(s, 2.5, 2.8);
            s.Handle(Release, 2.8);
            Run(s, 2.8, 6);          // no longer Parried
            return [.. Enumerable.Range(0, 2).Select(k =>
            {
                double t = 6 + 2 * k;
                int before = s.MonsterLife(0);
                var c = s.MonsterCell(0, t);
                s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), c.X, c.Y), t);
                s.Handle(Release, t + 0.05);
                Run(s, t + 0.05, t + 1.9);
                return (double)before - s.MonsterLife(0);
            })];
        }
        var (plain, with, melee) = (Blows(true), Blows(true, (Stat, 40)), Blows(false, (Stat, 40)));
        Assert.True(plain[0] > 500);
        Assert.InRange(with[0] / plain[0], 1.395, 1.405);
        Assert.Equal(plain[1], with[1], 2.0);          // the next alone
        Assert.Equal(plain[0], melee[0], 2.0);         // and not after a melee hit
    }

    [Fact]
    public void Raise_Shields_bash_inflicts_Parried()
    {
        if (!Ready) return;
        foreach (int on in new[] { 0, 2000 })
        {
            var s = Raised(RaisesShield, [("raise_shield_skill_inflicts_parry", on)], Still(206, Many));
            SpiritKitPoe2.Struck(s, 0, 2.5);
            s.Handle(Release, 2.8);
            Run(s, 2.8, 3);
            Assert.True(s.MonsterLife(0) < Many);
            Assert.Equal(on != 0, s.MonsterParried(0, 3));
        }
    }

    [Theory]
    [InlineData(RaisesShield)]
    [InlineData(Parries)]
    public void Blocking_blinds_those_in_front(ushort raises)
    {
        if (!Ready) return;
        const string Stat = "inflict_blind_on_enemies_within_x_meters_while_shield_is_raised";
        bool[] Blinded(int metres, bool raised)
        {
            var s = Raised(raises, [(Stat, metres)], Still(215, Many), Still(185, Many), Still(260, Many));
            if (!raised) { s = With(Fight("RollingSlamPlayer", 1, null, 1, monsters: [Still(215, Many)]), (Stat, metres)); WearOffHand(s, raises); s.CombatRules = true; }
            Run(s, 2.2, 3);
            return [.. Enumerable.Range(0, raised ? 3 : 1).Select(i => s.MonsterBlinded(i, 3))];
        }
        Assert.Equal([false, false, false], Blinded(0, true));
        Assert.Equal([true, false, false], Blinded(3, true));
        Assert.Equal([false], Blinded(3, false));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-80)]
    public void A_blocked_hit_knocks_back_less_far(int more)
    {
        if (!Ready) return;
        bool before = InstanceSessionPoe2.PlayerKnockback;
        InstanceSessionPoe2.PlayerKnockback = true;
        try
        {
            var s = Raised(RaisesShield, [("notable_knockback_distance_+%_final_for_blocked_hits", more)], Still(206, Many));
            var plain = InstanceSkillsPoe2.ActionHit(s.MonsterId(0), s.PlayerId, InstanceSkillsPoe2.MeleeHitFlags, InstanceSkillsPoe2.HitAngle(-6, 0), sequence: null);
            var damage = typeof(InstanceSessionPoe2).GetMethod("DamagePlayer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(s, [new Poe2Monsters.Attack(5, 5, 2000, 7, 21391, 26777) { Effect = "GASkeletonSnakeBossHeadSlam" }, 2.5, 0, true, null])!;
            WornStats.Call(s, "HitOnPlayer", plain, damage);
            Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Blocked, s.LastDefence);
            Run(s, 2.5, 3);
            Assert.Equal(200 - (int)Math.Round(26.8 * (100 + more) / 100), s.Walk.Cell(3).X, 1.0);      // 7 times 4 cells × 22 / 23
        }
        finally { InstanceSessionPoe2.PlayerKnockback = before; }
    }
}
