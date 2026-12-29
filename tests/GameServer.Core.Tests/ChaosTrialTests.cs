using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Trial = GameServer.Core.World.Poe2ChaosTrial;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

public partial class ChaosTrialTests
{
    const string Have = "HaveAscendancy", First = "AscendancyPoints1", Second = "AscendancyPoints2";
    const uint KeyHash = 0x6900;
    static readonly byte[] Generated = Convert.FromHexString("009A000000000000000000");
    static readonly Poe2Quests Quests = new(
        [Trial.Held, Trial.Consumed, Trial.Opened, Trial.Running, Trial.Cleared, Have, First, Second,
         "AscendancyDevice2Used", "UltimatumFailedFromRuin", "UltimatumAllPlayersTakenRewardsEarly",
         "UltimatumBossSpawned", "UtlimatumMonstersSpawned", "UltimatumKeyHeldBefore",
         "UltimatumEncounterSurvive", "UltimatumEncounterCollect", Poe2ChaosRooms.Claimable,
         Poe2ChaosRooms.Taken, Poe2ChaosRooms.OrbTaken], [],
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Trial.Key] = new(Trial.Held, Trial.Consumed) });
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new()
    {
        [Trial.Key] = new(Trial.Key, 1, "Inscribed Ultimatum", KeyHash, 1, 1, 1, 1, ["Base", "Quest"])
    };
    static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>(),
        new Dictionary<ushort, IReadOnlyList<int>>(), [new(12, "A", "A", 1, 1)],
        new Dictionary<string, int> { [First] = 2, [Second] = 2 });

    static Poe2Monster Monster(string id) => new(id, 1, 38, new MonsterObjectPoe2(230, 200, 35, MonsterObjectPoe2.BaseComponents));
    static Poe2Monster[] Waves() => [.. Trial.Waves.Select((w, n) => Monster(w.Variety) with
        { Row = (ushort)(1 + n), Dormant = true, Placement = w.Placement })];

    static Session Enter(string area = Trial.Arena, bool key = true, bool enabled = true, string[]? flags = null,
        Poe2Monster[]? monsters = null, bool exit = false, bool challenges = false, bool expeditions = false,
        uint shield = 0, int bypass = 0)
    {
        var s = new Session(new PlayerObjectPoe2(200, 200, Life: 80, Mana: 70, ClassRow: 1, EnergyShield: shield),
            exits: exit ? [new AreaTransitionObjectPoe2(200, 200, 111)] : [],
            area: new Poe2Areas.Area(area, 110, 38, [], Act: 3),
            monsters: monsters ?? Waves(), quests: Quests, itemTypes: Types,
            passiveNodes: bypass == 0 ? null : new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
            {
                [60000] = new(60000, "test_bypass", "Shield split", [("base_all_damage_bypass_energy_shield_%", 0, bypass)])
            }),
            passives: bypass == 0 ? [Poe2Passives.EncodeAscendancy(1)] : [Poe2Passives.EncodeAscendancy(1), 60000],
            questFlags: flags ?? [Have, First, Trial.Held],
            items: key ? [new SavedItem(InstanceInventoriesPoe2.InventoryId(0), 0, 0, KeyHash, 1)] : [], trialMode: enabled ? TrialModePoe2.Encounter : TrialModePoe2.Off)
            { LaterActsTravel = true, TrialChallengesOn = challenges, TrialExpeditionsOn = expeditions };
        s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        s.Handle(Generated, 0);
        return s;
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, true)]
    public void Explicit_recovery_reconciles_an_unspent_key_in_the_lobby_only(bool item, bool held, bool expected)
    {
        string[] flags = held ? [Have, First, Trial.Held] : [Have, First];
        var s = Enter(Trial.Airlock, item, flags: flags, challenges: true, expeditions: true);
        Assert.Equal(held, s.QuestFlags.Contains(Trial.Held));
        var recover = new GameServer.Core.Protocol.Login.LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/trial recover").U8(0).ToArray();
        s.Handle(recover, 1);
        s.Handle(recover, 2);
        Assert.Equal(expected, s.QuestFlags.Contains(Trial.Held));
        Assert.Equal(expected, s.CanEnterChaosTrial());
        Assert.Equal(item ? 1 : 0, s.MainInventory.Count);
        Assert.DoesNotContain(Trial.Cleared, s.QuestFlags);
        foreach (string locked in new[] { Trial.Consumed, Trial.Cleared, Second, "AscendancyDevice2Used" })
        {
            var done = Enter(Trial.Airlock, true, flags: [Have, First, locked], challenges: true, expeditions: true);
            done.Handle(recover, 1);
            Assert.DoesNotContain(Trial.Held, done.QuestFlags);
            Assert.Contains(locked, done.QuestFlags);
        }
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, true, true)]
    public void Recover_can_only_restore_a_proven_device_flag_and_never_creates_points(
        bool points, bool used, bool consumed, bool expected)
    {
        var flags = new List<string> { Have, First, "AscendancyDevice1Used", Trial.Cleared };
        if (points) flags.Add(Second);
        if (used) flags.Add("AscendancyDevice2Used");
        if (consumed) flags.Add(Trial.Consumed);
        var s = Enter(Trial.Airlock, false, flags: [.. flags], challenges: true, expeditions: true);
        int prior = s.AscendancyPoints;
        s.Handle(new GameServer.Core.Protocol.Login.LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/trial recover").U8(0).ToArray(), 1);
        Assert.Equal(expected, s.QuestFlags.Contains("AscendancyDevice2Used"));
        Assert.Equal(points, s.QuestFlags.Contains(Second));
        Assert.Equal(prior, s.AscendancyPoints);
        Assert.Empty(s.MainInventory);
    }

    [Fact]
    public void A_campaign_key_only_drops_from_the_wetlands_chimera_once()
    {
        foreach (var (area, id, enabled, drops) in new[]
        {
            (Trial.Wetlands, Trial.Chimera, true, true),
            (Trial.Wetlands, Trial.Chimera, false, false),
            ("G3_6_1", Trial.Chimera, true, false),
            (Trial.Wetlands, Trial.Waves[2].Variety, true, false)
        })
        {
            var s = Enter(area, key: false, enabled: enabled, flags: [], monsters: [Monster(id), Monster(id)]);
            _ = s.DamageMonsterQuietly(0, 500, 1).ToList();
            _ = s.DamageMonsterQuietly(1, 500, 2).ToList();
            Assert.Equal(drops ? 1 : 0, s.GroundItems.Values.Count(g => g.Item.TypeHash == KeyHash));
        }
    }

    [Fact]
    public void Entry_requires_both_a_key_and_its_flag_and_all_three_dormant_spawns()
    {
        Assert.True(Enter(Trial.Airlock).CanEnterChaosTrial());
        Assert.False(Enter(Trial.Airlock, key: false).CanEnterChaosTrial());
        Assert.False(Enter(Trial.Airlock, flags: []).CanEnterChaosTrial());
        Assert.False(Enter(Trial.Airlock, enabled: false).CanEnterChaosTrial());
        Assert.True(Enter(Trial.Airlock, key: false, flags: [Trial.Cleared]).CanEnterChaosTrial());
        var waves = Waves();
        foreach (var s in new[]
        {
            Enter(key: false), Enter(enabled: false), Enter(flags: []), Enter("G3_5"),
            Enter(flags: [Trial.Held, Second]), Enter(flags: [Trial.Held, Trial.Cleared]),
            Enter(monsters: waves[..2]), Enter(monsters: [.. waves, waves[1]]),
            Enter(monsters: [waves[0], waves[1] with { Placement = null }, waves[2]])
        })
        {
            Assert.True(s.IsDormant(0));
            Assert.DoesNotContain(Trial.Running, s.QuestFlags);
        }
    }

    [Fact]
    public void Only_the_three_sequential_kills_clear_the_trial_and_hand_in_the_key()
    {
        var s = Enter();
        Assert.Contains(Trial.Running, s.QuestFlags);
        Assert.Empty(s.ChaosTrialKill(0, 0.5));
        Assert.Empty(s.ChaosTrialKill(2, 0.5));
        for (int n = 0; n < Trial.Waves.Count; n++)
        {
            Assert.True(s.MonsterLife(n) > 0);
            Assert.DoesNotContain(Trial.Cleared, s.QuestFlags);
            Assert.Single(s.MainInventory);
            if (n + 1 < Trial.Waves.Count) Assert.True(s.IsDormant(n + 1));
            Assert.NotEmpty(s.DamageMonsterQuietly(n, 500, n + 1).ToArray());
            Assert.Empty(s.ChaosTrialKill(n, n + 1.1));
        }
        Assert.Contains(Trial.Cleared, s.QuestFlags);
        Assert.Contains(Trial.Consumed, s.QuestFlags);
        Assert.DoesNotContain(Trial.Running, s.QuestFlags);
        Assert.DoesNotContain(Trial.Held, s.QuestFlags);
        Assert.Empty(s.MainInventory);
        Assert.Equal(2, s.AscendancyPoints);
        var reload = Enter(key: false, flags: [.. s.QuestFlags]);
        Assert.True(reload.IsDormant(0));
        Assert.Equal(TrialAltarStatusPoe2.Awarded, reload.UseTrialAltar(AscendancyTrialPoe2.Chaos).Status);
        Assert.Equal(4, reload.AscendancyPoints);
        Assert.Equal(TrialAltarStatusPoe2.AlreadyClaimed, reload.UseTrialAltar(AscendancyTrialPoe2.Chaos).Status);
    }

    [Fact]
    public void Failure_cancels_progress_and_reentry_restarts_at_the_first_wave_without_losing_the_key()
    {
        var s = Enter(flags: [Trial.Held, "UltimatumFailedFromRuin", "UltimatumAllPlayersTakenRewardsEarly"]);
        _ = s.DamageMonsterQuietly(0, 500, 1).ToList();
        Assert.True(s.MonsterLife(1) > 0);
        _ = s.FailChaosTrial();
        Assert.DoesNotContain(Trial.Running, s.QuestFlags);
        Assert.DoesNotContain(Trial.Cleared, s.QuestFlags);
        Assert.Empty(s.ChaosTrialKill(1, 2));
        Assert.Single(s.MainInventory);
        var retry = Enter(flags: [.. s.QuestFlags]);
        Assert.True(retry.MonsterLife(0) > 0);
        Assert.True(retry.IsDormant(1));
        Assert.DoesNotContain("UltimatumFailedFromRuin", retry.QuestFlags);
        Assert.DoesNotContain("UltimatumAllPlayersTakenRewardsEarly", retry.QuestFlags);
    }

    [Fact]
    public void A_death_never_preserves_a_partially_completed_attempt()
    {
        var s = Enter();
        s.Tick(0.1);
        _ = s.DamageMonsterQuietly(0, 500, 1).ToList();
        _ = s.BossHitPlayer(1, _ => true, (10000, 10000), 1.1).ToArray();
        Assert.Equal(0, s.PlayerLife);
        s.Tick(1.2);
        Assert.DoesNotContain(Trial.Running, s.QuestFlags);
        Assert.DoesNotContain(Trial.Cleared, s.QuestFlags);
        Assert.Single(s.MainInventory);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_exit_abandons_a_partial_attempt_or_awards_the_completed_trial(bool clear)
    {
        var s = Enter(exit: true);
        s.Tick(0.1);
        for (int i = 0; i < (clear ? 3 : 1); i++)
            _ = s.DamageMonsterQuietly(i, 500, 0.2 + i * 0.05).ToList();
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ExitId(0):X8}000000C8000000C8"), 0.5);
        for (double t = 0.55; t < 3 && s.LeavingTo is null; t += 0.033) s.Tick(t);
        Assert.Equal((ushort)111, s.LeavingTo);
        Assert.DoesNotContain(Trial.Running, s.QuestFlags);
        Assert.Equal(clear, s.QuestFlags.Contains(Trial.Cleared));
        Assert.Equal(clear, s.QuestFlags.Contains(Second));
        Assert.Equal(clear ? 4 : 2, s.AscendancyPoints);
        Assert.Equal(clear ? 0 : 1, s.MainInventory.Count);
    }
}
