using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using Trial = GameServer.Core.World.Poe2ChaosTrial;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

public partial class ChaosTrialTests
{
    private static IReadOnlyList<byte[]> Choose(Session s, string choice, double now) =>
        s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/chaos " + choice).U8(0).ToArray(), now);

    private static void Kill(Session s, int wave, double now) =>
        _ = s.DamageMonsterQuietly(wave, 500, now).ToList();

    private static void CheckFailure(Session s)
    {
        Assert.DoesNotContain(Trial.Running, s.QuestFlags);
        Assert.DoesNotContain(Trial.Cleared, s.QuestFlags);
        Assert.DoesNotContain(Trial.Consumed, s.QuestFlags);
        Assert.DoesNotContain(Second, s.QuestFlags);
        Assert.Contains(Trial.Held, s.QuestFlags);
        Assert.Single(s.MainInventory);
        Assert.Equal(2, s.AscendancyPoints);
    }

    [Fact]
    public void Chaos_trial_all_27_paths_gate_each_wave_and_save_one_clear()
    {
        int paths = 0;
        for (int first = 1; first <= 3; first++)
        for (int second = 1; second <= 4; second++)
        for (int third = 1; third <= 5; third++)
        {
            int[] choices = [first, second, third];
            if (choices.Distinct().Count() != 3) continue;
            var s = Enter(challenges: true);
            for (int n = 0; n < choices.Length; n++)
            {
                Assert.True(s.IsDormant(n));
                Assert.DoesNotContain("UltimatumBossSpawned", s.QuestFlags);
                Assert.Contains(Trial.Running, s.QuestFlags);
                Assert.Empty(s.CompleteAscendancyTrial(AscendancyTrialPoe2.Chaos));
                Assert.DoesNotContain(Trial.Cleared, s.QuestFlags);
                Kill(s, n, n + 0.01);
                Assert.NotEmpty(Choose(s, "status", n + 0.02));
                Choose(s, n == 0 ? "4" : first.ToString(), n + 0.03);
                Assert.True(s.IsDormant(n));
                Assert.NotEmpty(Choose(s, choices[n].ToString(), n + 0.1));
                Assert.True(s.MonsterLife(n) > 0);
                Assert.Contains("UltimatumBossSpawned", s.QuestFlags);
                Assert.Single(s.MainInventory);
                Assert.Empty(s.CompleteAscendancyTrial(AscendancyTrialPoe2.Chaos));
                Choose(s, "5", n + 0.2);
                Kill(s, n, n + 0.3);
            }
            Assert.Contains(Trial.Cleared, s.QuestFlags);
            Assert.DoesNotContain(Trial.Running, s.QuestFlags);
            Assert.Empty(s.MainInventory);
            Assert.Equal(2, s.AscendancyPoints);
            Assert.Equal(TrialAltarStatusPoe2.Awarded, s.UseTrialAltar(AscendancyTrialPoe2.Chaos).Status);
            Assert.Equal(4, s.AscendancyPoints);
            Assert.Equal(TrialAltarStatusPoe2.AlreadyClaimed, s.UseTrialAltar(AscendancyTrialPoe2.Chaos).Status);
            paths++;
        }
        Assert.Equal(27, paths);
    }

    [Fact]
    public void Chaos_trial_damage_rules_change_real_hits_and_stack_across_waves_only()
    {
        var s = Enter(challenges: true, monsters: [.. Waves(), Monster("other")]);
        Choose(s, "1", 0.1);
        Choose(s, "2", 0.2); // not choosing during an ongoing battle
        _ = s.BossHitPlayer(0, _ => true, (8, 8), 0.3).ToList();
        Assert.Equal(70, s.PlayerLife);
        _ = s.DamageMonsterQuietly(0, 10, 0.4).ToList();
        Assert.Equal(25, s.MonsterLife(0));
        Kill(s, 0, 0.5);
        Choose(s, "2", 0.6);
        _ = s.BossHitPlayer(1, _ => true, (8, 8), 0.7).ToList();
        Assert.Equal(60, s.PlayerLife);
        _ = s.DamageMonsterQuietly(1, 10, 0.8).ToList();
        Assert.Equal(27, s.MonsterLife(1));
        _ = s.BossHitPlayer(3, _ => true, (8, 8), 0.9).ToList();
        _ = s.DamageMonsterQuietly(3, 10, 1).ToList();
        Assert.Equal(52, s.PlayerLife);
        Assert.Equal(25, s.MonsterLife(3));
    }

    [Fact]
    public void Chaos_trial_ruin_ignores_misses_reaches_seven_over_multiple_waves_and_resets_on_retry()
    {
        var s = Enter(challenges: true);
        Choose(s, "3", 0.1);
        _ = s.BossHitPlayer(0, _ => false, (1, 1), 0.2).ToList();
        _ = s.BossHitPlayer(0, _ => true, (0, 0), 0.3).ToList();
        for (int k = 0; k < 3; k++) _ = s.BossHitPlayer(0, _ => true, (1, 1), 1 + k).ToList();
        Kill(s, 0, 4);
        Choose(s, "2", 5);
        for (int k = 0; k < 3; k++) _ = s.BossHitPlayer(1, _ => true, (1, 1), 6 + k).ToList();
        Assert.Contains(Trial.Running, s.QuestFlags);
        _ = s.BossHitPlayer(1, _ => true, (1, 1), 9).ToList();
        Assert.True(s.PlayerLife > 0);
        Assert.True(s.IsDormant(1));
        Assert.Contains("UltimatumFailedFromRuin", s.QuestFlags);
        CheckFailure(s);
        var retry = Enter(challenges: true, flags: [.. s.QuestFlags]);
        Assert.DoesNotContain("UltimatumFailedFromRuin", retry.QuestFlags);
        Assert.True(retry.IsDormant(0));
        Choose(retry, "3", 10);
        _ = retry.BossHitPlayer(0, _ => true, (1, 1), 11).ToList();
        Assert.Contains(Trial.Running, retry.QuestFlags);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Chaos_trial_deadline_counts_only_fighting_time_and_rechecks_on_kill(bool tick)
    {
        var s = Enter(challenges: true);
        Choose(s, "2", 1);
        Kill(s, 0, 2);
        Choose(s, "4", 3);
        Kill(s, 1, 122.99);
        s.Tick(250);
        Assert.Contains(Trial.Running, s.QuestFlags);
        Choose(s, "1", 260);
        if (tick) s.Tick(380);
        else Kill(s, 2, 380);
        CheckFailure(s);
    }

    [Fact]
    public void Chaos_trial_boundary_has_a_grace_period_and_returning_resets_it()
    {
        var s = Enter(challenges: true);
        Choose(s, "1", 1);
        Kill(s, 0, 2);
        Choose(s, "2", 3);
        Kill(s, 1, 4);
        Choose(s, "5", 5);
        s.Walk.Place(330, 200, 6);
        s.Tick(6);
        s.Walk.Place(230, 200, 10);
        s.Tick(10);
        s.Walk.Place(330, 200, 11);
        s.Tick(11);
        s.Tick(15.99);
        Assert.Contains(Trial.Running, s.QuestFlags);
        s.Tick(16);
        CheckFailure(s);
    }

    [Theory]
    [InlineData("abandon")]
    [InlineData("death")]
    [InlineData("exit")]
    public void Chaos_trial_partial_progress_never_spends_a_key(string reason)
    {
        var s = Enter(challenges: true, exit: true);
        Choose(s, "1", 0.1);
        Kill(s, 0, 0.2);
        if (reason == "exit")
        {
            s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ExitId(0):X8}000000C8000000C8"), 0.3);
            for (double t = 0.35; t < 3 && s.LeavingTo is null; t += 0.033) s.Tick(t);
            Assert.NotNull(s.LeavingTo);
        }
        else
        {
            Choose(s, "3", 0.3);
            if (reason == "death")
            {
                _ = s.BossHitPlayer(1, _ => true, (1000, 1000), 0.4).ToList();
                CheckFailure(s); // even before the next server tick, so thorns cannot grant a clear
                s.Tick(0.5);
            }
            else Choose(s, "abandon", 0.4);
            Assert.True(s.IsDormant(1));
        }
        Choose(s, "2", 3);
        Kill(s, 2, 4);
        CheckFailure(s);
    }
}
