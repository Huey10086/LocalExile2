using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public partial class BossesAct1Poe2Tests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_next_wolf_starts_in_its_original_state_and_can_take_damage(bool die)
    {
        var s = GeonorAndWolf();
        Run(s, 0, .3);
        Damage(s, 0, 8000, .4);
        Run(s, .45, 8);
        Assert.True(s.BossFighting(1));
        Assert.Equal(0, s.BossStateValue(1, "bb_visible"));
        // The previous attempt stopped midway through an untargetable period.
        _ = s.SetBossState(1, "bb_visible", 1).ToList();
        s.MakeUntargetable(1, 60, 8);
        Damage(s, 1, 1000, 8.1);
        Assert.Equal(12000, s.MonsterLife(1));

        double back = 9;
        if (die) DieAndResurrect(s, back);
        else
        {
            s.Walk.Place(400, 200, 8.2);
            back = 10 + Act1BossScripts.PutridWolfScript.Arena!.ResetAfterSeconds;
            Run(s, 8.25, back);
            s.Walk.Place(200, 200, back);
        }
        Assert.True(s.IsDormant(1));
        Run(s, back + .05, back + 3);
        Damage(s, 0, 8000, back + 3.1);
        Run(s, back + 3.15, back + 8);
        Assert.True(s.BossFighting(1));
        Assert.Equal(0, s.BossStateValue(1, "bb_visible"));
        Damage(s, 1, 1000, back + 8.1);
        Assert.Equal(11000, s.MonsterLife(1));
    }
}

public partial class BossResetPoe2Tests
{
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 100)]
    public void An_arena_reset_cancels_a_shot_already_in_flight(bool reset, int loss)
    {
        var s = InWorld(new BossScriptPoe2
        {
            Immobile = true, Arena = new() { RadiusCells = reset ? 30 : 120, ResetAfterSeconds = .5 }
        });
        Run(s, 0, 1);
        Assert.True(s.BossFighting(0));
        int life = s.PlayerLife;
        s.BossShoot(0, "test", (300, 200), 20, 1, 100, (100, 100), 1);
        s.Walk.Place(300, 200, 1);
        Run(s, 1.05, 6);
        Assert.Equal(!reset, s.BossFighting(0));
        Assert.Equal(loss, life - s.PlayerLife);
    }

    [Fact]
    public void A_reset_clears_freeze_and_timed_buffs_but_keeps_a_permanent_actor_buff()
    {
        var s = InWorld(new BossScriptPoe2 { Immobile = true });
        Run(s, 0, 1);
        const BindingFlags methods = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(InstanceSessionPoe2).GetMethod("SpellFreeze", methods)!.Invoke(s, [0, 20d]);
        _ = s.ApplyBuff(BossId, "frozen", 19, 1).ToList();
        _ = s.ApplyBuff(BossId, "test_permanent", double.PositiveInfinity, 1).ToList();
        Assert.True(s.IsMonsterFrozen(0, 1));
        Assert.True(s.HasBuff(BossId, "frozen", 1));
        KillPlayer(s);
        s.Handle(Resurrect, 1.1);
        Assert.False(s.IsMonsterFrozen(0, 1.1));
        Assert.False(s.HasBuff(BossId, "frozen", 1.1));
        Assert.True(s.HasBuff(BossId, "test_permanent", 1.1));
        Run(s, 1.15, 5);
        Assert.True(s.BossFighting(0));
    }

    [Fact]
    public void A_new_attempt_does_not_take_the_previous_attempts_damage_over_time()
    {
        var s = InWorld(new BossScriptPoe2 { Immobile = true });
        Run(s, 0, 1);
        var apply = typeof(InstanceSessionPoe2).GetMethod("SpellAddDot", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object[] args = [0, "ignite", Poe2DamageType.Fire, 50d, 20d, 1d, "ignited",
            .. Enumerable.Repeat(Type.Missing, apply.GetParameters().Length - 7)];
        _ = ((IEnumerable<byte[]>)apply.Invoke(s, args)!).ToList();
        Run(s, 1.05, 2);
        Assert.True(s.MonsterLife(0) < 1000);
        Assert.True(s.MonsterSpellDot(0) > 0);
        Assert.True(s.HasBuff(BossId, "ignited", 2));

        KillPlayer(s);
        s.Handle(Resurrect, 2.05);
        Assert.Equal(1000, s.MonsterLife(0));
        Assert.Equal(0, s.MonsterSpellDot(0));
        Assert.False(s.HasBuff(BossId, "ignited", 2.05));
        Run(s, 2.1, 4);
        Assert.Equal(1000, s.MonsterLife(0));
    }
}
