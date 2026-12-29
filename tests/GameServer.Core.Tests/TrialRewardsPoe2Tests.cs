using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using static GameServer.Core.Protocol.Instance.AscendancyTrialPoe2;
using static GameServer.Core.Protocol.Instance.TrialAltarStatusPoe2;

namespace GameServer.Core.Tests;

public class TrialRewardsPoe2Tests
{
    const string FirstRun = "QuestSanctumInProgress", SecondRun = "QuestUltimatumInProgress";
    const string First = "G2_2SaltGolemBossKilled", Second = "UtlimatumTrialComplete", Have = "HaveAscendancy";
    const string One = "AscendancyPoints1", Two = "AscendancyPoints2", Three = "AscendancyPoints3", Four = "AscendancyPoints4";
    const string Device1 = "AscendancyDevice1Used", Device2 = "AscendancyDevice2Used";
    const string Sanctum = "Sanctum_1", Temple = "G3_10";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A000000000000000000");
    static readonly Poe2Quests Quests = new([FirstRun, SecondRun, First, Second, Have, One, Two, Three, Four,
        Device1, Device2, "Sanctum-KillFloorBossCompleted", "SanctumDeleteQuestKey", "UltimatumDeleteQuestKey",
        "UltimatumFailedFromRuin", "UltimatumAllPlayersTakenRewardsEarly", "UltimatumBossSpawned", "UtlimatumMonstersSpawned"], []);
    static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>(),
        new Dictionary<ushort, IReadOnlyList<int>>(),
        [new(1, "A", "Valid", 1, 1), new(2, "B", "Other", 1, 2), new(3, "C", "Foreign", 2, 1),
            new(4, "D", "[DNT-UNUSED] Placeholder", 1, 3), new(5, "E", "Alternate", 1, 4, Base: 1)],
        new Dictionary<string, int> { [One] = 2, [Two] = 2, [Three] = 2, [Four] = 2 });

    sealed record Catalog(Poe2Quests Quests, Poe2PassiveTree Tree);
    static readonly Lazy<Catalog> Staged = new(() =>
    {
        string dir = Path.Combine(Environment.GetEnvironmentVariable("LE2_STAGE")!, "data", "poe2");
        return new(Poe2Quests.Load(Path.Combine(dir, "quests.json")), Poe2PassiveTree.Load(Path.Combine(dir, "passive-tree.json")));
    });

    sealed class Character(params string[] flags)
    {
        public string[] Flags = flags;
        public int[] Passives = [];
        public int Saves;

        public InstanceSessionPoe2 Enter(string id = Sanctum, bool enabled = true, byte row = 1, Catalog? data = null, TrialModePoe2 trialMode = TrialModePoe2.Campaign)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 65, Mana: 42, ClassRow: row),
                area: new Poe2Areas.Area(id, 1234, 22, [], Act: id == Temple ? 3 : 2),
                trialMode: trialMode, passives: Passives, onPassives: list => { Passives = [.. list]; Saves++; },
                quests: data?.Quests ?? Quests, questFlags: Flags, onQuestFlags: list => { Flags = [.. list]; Saves++; });
            session.SetUpPassiveRules(data?.Tree ?? Tree, rules: true, ascendancy: enabled);
            session.Handle(AreaGenerated, 0);
            return session;
        }
    }

    static void Pick(InstanceSessionPoe2 session, int branch, bool paid = false) => session.Handle(
        new LoginWriter().U16(paid ? InstancePassivesPoe2.AscendancyChoiceId : InstancePassivesPoe2.FirstAscendancyChoiceId)
            .U8(0).U8(checked((byte)branch)).ToArray(), 1);

    static void Command(InstanceSessionPoe2 s, int branch) => s.Handle(new LoginWriter()
        .U16(InstanceShopPoe2.ChatId).U8(0).WStr($"/ascendancy {branch}").U8(0).ToArray(), 1);

    [Theory]
    [InlineData(FirstRun)]
    [InlineData("Sanctum-KillFloorBossCompleted")]
    public void With_trials_off_old_flags_do_not_disable_the_test_command_or_native_choice(string oldFlag)
    {
        var save = new Character(First, oldFlag);
        var command = save.Enter("G2_13", trialMode: TrialModePoe2.Off);
        Command(command, 1);
        Assert.Equal(1, command.AscendancyClass);
        Assert.DoesNotContain(Have, save.Flags);

        var native = new Character(First, oldFlag).Enter("G2_13", trialMode: TrialModePoe2.Off);
        Pick(native, 1);
        Assert.Equal(1, native.AscendancyClass);
        Assert.Contains(Have, native.QuestFlags);
    }

    [Theory]
    [InlineData("MapWorldsGeode", First, false)]
    [InlineData("MapWorldsGeode", First, true)]
    [InlineData("G2_town", First, false)]
    [InlineData("G2_town", First, true)]
    [InlineData("G2_town", Two, false)]
    [InlineData("G2_town", Two, true)]
    public void Campaign_trials_require_the_first_altar_even_with_a_stale_class_flag(string area, string receipt, bool orphan)
    {
        var save = new Character(orphan ? [receipt, Have] : [receipt]);
        var s = save.Enter(area, trialMode: TrialModePoe2.Campaign);
        Pick(s, 1);
        Pick(s, 1, paid: true);
        Command(s, 1);
        Assert.Equal(0, s.AscendancyClass);
        Assert.Equal(orphan, s.QuestFlags.Contains(Have));
        Assert.DoesNotContain(One, s.QuestFlags);
        Assert.Empty(save.Passives);
        Assert.Equal(0, save.Saves);
    }

    [Fact]
    public void Choice_uses_a_live_altar_then_a_separate_claim_even_on_reentry()
    {
        var save = new Character(FirstRun);
        var s = save.Enter();
        Assert.Equal(Unavailable, s.UseTrialAltar(Sekhemas).Status);
        Assert.NotEmpty(s.CompleteAscendancyTrial(Sekhemas));
        Assert.Single(save.Flags, id => id == "SanctumDeleteQuestKey");
        Assert.DoesNotContain(FirstRun, save.Flags);
        Assert.Empty(s.CompleteAscendancyTrial(Sekhemas));
        Assert.Equal(1, save.Saves);
        Pick(s, 1);
        Command(s, 1);
        Assert.Equal(0, s.AscendancyClass);
        var choice = s.UseTrialAltar(Sekhemas);
        Assert.Equal(ChooseClass, choice.Status);
        Assert.Empty(choice.Messages);
        s.CancelTrialAltar();
        Pick(s, 1);
        Assert.Equal(0, s.AscendancyClass);
        Assert.Equal(ChooseClass, s.UseTrialAltar(Sekhemas).Status);
        s = save.Enter();
        Pick(s, 1);
        Assert.Equal(0, s.AscendancyClass);
        Assert.Equal(ChooseClass, s.UseTrialAltar(Sekhemas).Status);
        Pick(s, 1, paid: true);
        foreach (var branch in new[] { 3, 4, 5, 255 }) Pick(s, branch);
        Assert.Equal(1, save.Saves);
        Pick(s, 1);
        Assert.Contains(Have, save.Flags);
        Assert.DoesNotContain(One, save.Flags);
        Assert.Equal(0, s.AscendancyPoints);
        Command(s, 2);
        Assert.Equal(1, s.AscendancyClass);
        s = save.Enter();
        var awarded = s.UseTrialAltar(Sekhemas);
        Assert.Equal(Awarded, awarded.Status);
        Assert.Single(awarded.Messages, m => m[0] == 0 && m[1] == InstancePassivesPoe2.CharacterPassivesId);
        Assert.Contains(Device1, save.Flags);
        Assert.Contains(One, save.Flags);
        int writes = save.Saves;
        Assert.Equal(AlreadyClaimed, s.UseTrialAltar(Sekhemas).Status);
        s = save.Enter();
        Assert.Equal(AlreadyClaimed, s.UseTrialAltar(Sekhemas).Status);
        Assert.Equal(writes, save.Saves);
        Assert.Equal(2, s.AscendancyPointsLeft);
        Assert.Equal(1, s.AscendancyClass);
    }

    [Theory]
    [InlineData("MapWorldsGeode", FirstRun, Sekhemas)]
    [InlineData("Sanctum_1_Foyer_1", FirstRun, Sekhemas)]
    [InlineData("Sanctum_2", FirstRun, Sekhemas)]
    [InlineData(Sanctum, SecondRun, Sekhemas)]
    [InlineData(Temple, FirstRun, Sekhemas)]
    [InlineData(Temple, FirstRun, Chaos)]
    [InlineData("G3_10_Airlock", SecondRun, Chaos)]
    public void Wrong_area_or_inactive_run_never_completes(string area, string flag, AscendancyTrialPoe2 trial)
    {
        var save = new Character(flag);
        var s = save.Enter(area);
        Assert.Empty(s.CompleteAscendancyTrial(trial));
        Assert.Equal(Unavailable, s.UseTrialAltar(trial).Status);
        Assert.Equal(0, save.Saves);
    }

    [Theory]
    [InlineData("UltimatumFailedFromRuin")]
    [InlineData("UltimatumAllPlayersTakenRewardsEarly")]
    public void Failing_or_retiring_awards_nothing_and_cannot_erase_prior_progress(string failure)
    {
        var save = new Character(First, One, Device1, Have, SecondRun, failure) { Passives = [Poe2Passives.EncodeAscendancy(1)] };
        var s = save.Enter(Temple);
        Assert.Empty(s.CompleteAscendancyTrial(Chaos));
        Assert.Equal(Unavailable, s.UseTrialAltar(Chaos).Status);
        Assert.NotEmpty(s.ClearTrialFlags(SecondRun, failure, First, One, Device1, Have));
        Assert.Empty(s.ClearTrialFlags(SecondRun, failure));
        Assert.Equal(1, save.Saves);
        Assert.Equal([First, One, Device1, Have], save.Flags);
        Assert.Empty(save.Enter(Temple).CompleteAscendancyTrial(Chaos));
    }

    [Fact]
    public void The_second_clear_is_durable_but_never_substitutes_an_unearned_first_reward()
    {
        var save = new Character(SecondRun, "UltimatumBossSpawned", "UtlimatumMonstersSpawned");
        var s = save.Enter(Temple);
        Assert.NotEmpty(s.CompleteAscendancyTrial(Chaos));
        Assert.Equal(1, save.Saves);
        Assert.Equal(["UltimatumDeleteQuestKey", Second], save.Flags.Order(StringComparer.Ordinal));
        Assert.Equal(Unavailable, s.UseTrialAltar(Chaos).Status);
        Assert.Equal(0, s.AscendancyPoints);
        save.Flags = [.. save.Flags, FirstRun];
        s = save.Enter();
        s.CompleteAscendancyTrial(Sekhemas);
        s.UseTrialAltar(Sekhemas);
        Pick(s, 1);
        Assert.Equal(Awarded, s.UseTrialAltar(Sekhemas).Status);
        Assert.Equal(Unavailable, s.UseTrialAltar(Chaos).Status);
        s = save.Enter(Temple);
        Assert.Equal(Awarded, s.UseTrialAltar(Chaos).Status);
        Assert.Contains(Device2, save.Flags);
        Assert.Contains(Two, save.Flags);
        Assert.Equal(4, s.AscendancyPoints);
        Assert.Equal(AlreadyClaimed, save.Enter(Temple).UseTrialAltar(Chaos).Status);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Native_and_fallback_choices_recheck_proximity_and_pending_state(bool chat, bool nearby)
    {
        const string altar = "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumAscendancyDeviceFloor1";
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 65, Mana: 42, ClassRow: 1),
            area: new Poe2Areas.Area(Sanctum, 1234, 22, [], Act: 2), quests: Quests,
            questFlags: [First, "Sanctum-KillFloorBossCompleted"],
            serverObjects: [new ServerObjectPoe2(altar, nearby ? 204 : 520, 206, ["Positioned", "InteractionAction"])], trialMode: TrialModePoe2.Encounter)
            { LaterActsTravel = true };
        s.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        s.Handle(AreaGenerated, 0);
        void Send(string value) => s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr(value).U8(0).ToArray(), 1);
        void Choose() { if (chat) Send("/trial 1"); else Pick(s, 1); }

        Choose();
        Assert.Equal(0, s.AscendancyClass);
        Assert.Equal(ChooseClass, s.UseTrialAltar(Sekhemas).Status);
        Send("/trial cancel");
        Choose();
        Assert.Equal(0, s.AscendancyClass);
        Assert.Equal(ChooseClass, s.UseTrialAltar(Sekhemas).Status);
        Choose();
        Assert.Equal(nearby ? 1 : 0, s.AscendancyClass);
        Assert.Equal(nearby, s.QuestFlags.Contains(Have));
        Assert.Equal(0, s.AscendancyPoints);
    }

    [Fact]
    public void A_saved_test_class_needs_a_real_clear_then_an_explicit_confirmation_of_that_class()
    {
        var save = new Character(FirstRun) { Passives = [Poe2Passives.EncodeAscendancy(1), 456] };
        var s = save.Enter();
        Command(s, 2);
        Assert.Equal(1, s.AscendancyClass);
        Assert.Equal(Unavailable, s.UseTrialAltar(Sekhemas).Status);
        Assert.NotEmpty(s.CompleteAscendancyTrial(Sekhemas));
        Pick(s, 1);
        Assert.DoesNotContain(Have, save.Flags);
        Assert.Equal(ChooseClass, s.UseTrialAltar(Sekhemas).Status);
        Pick(s, 2);
        Pick(s, 1, paid: true);
        Assert.DoesNotContain(Have, save.Flags);
        Assert.Equal(1, s.AscendancyClass);
        Assert.Equal(0, s.AscendancyPoints);
        Pick(s, 1);
        Assert.Contains(Have, save.Flags);
        Assert.DoesNotContain(One, save.Flags);
        Assert.Contains(456, save.Passives);
        s = save.Enter();
        Assert.Equal(Awarded, s.UseTrialAltar(Sekhemas).Status);
        Assert.Equal(2, s.AscendancyPoints);
        Assert.Equal(1, s.AscendancyClass);
        Assert.Contains(456, s.Passives);
    }

    [Fact]
    public void Neither_a_test_class_nor_inconsistent_flags_authorise_an_award()
    {
        var save = new Character(One, Second) { Passives = [Poe2Passives.EncodeAscendancy(1)] };
        Assert.Equal(Unavailable, save.Enter(Temple).UseTrialAltar(Chaos).Status);
        save.Flags = [First, Have];
        Assert.Equal(Unavailable, save.Enter(enabled: false).UseTrialAltar(Sekhemas).Status);
        save.Flags = [First, Have, Device1];
        Assert.Equal(AlreadyClaimed, save.Enter().UseTrialAltar(Sekhemas).Status);
        save.Flags = [First, Have, One, Two, Three, Four];
        var s = save.Enter();
        Assert.Equal(AlreadyClaimed, s.UseTrialAltar(Sekhemas).Status);
        Assert.Equal(8, s.AscendancyPoints);
        Assert.Equal(0, save.Saves);
    }

    public static IEnumerable<object[]> Branches()
    {
        yield return new object[] { false, 1 };
        yield return new object[] { false, 4 };
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LE2_STAGE"))) yield break;
        foreach (var a in Staged.Value.Tree.Ascendancies) yield return new object[] { true, a.Row };
    }

    [Theory, MemberData(nameof(Branches))]
    public void Both_campaign_claims_across_the_class_table(bool staged, int row)
    {
        var data = staged ? Staged.Value : new Catalog(Quests, Tree);
        var branch = data.Tree.AscendancyAt(row)!;
        if (branch.Character is not int character) return;
        var save = new Character(FirstRun);
        InstanceSessionPoe2 Enter(string area) => save.Enter(area, row: checked((byte)character), data: data);
        var s = Enter(Sanctum);
        Assert.NotEmpty(s.CompleteAscendancyTrial(Sekhemas));
        if (staged) Assert.Equal(215, s.QuestStage("AscentToPower")?.Row);
        var first = s.UseTrialAltar(Sekhemas);
        Pick(s, row);
        if (branch.Disabled || branch.Name.Contains("DNT") || branch.Base != null)
        {
            Command(s, branch.ClassNo);
            Assert.Equal(0, s.AscendancyClass);
            Assert.DoesNotContain(Have, save.Flags);
            Assert.Equal(0, s.AscendancyPoints);
            return;
        }
        Assert.Equal(ChooseClass, first.Status);
        Assert.Equal(branch.ClassNo, s.AscendancyClass);
        if (staged) Assert.Equal(214, s.QuestStage("AscentToPower")?.Row);
        Assert.Equal(Awarded, s.UseTrialAltar(Sekhemas).Status);
        if (staged) Assert.Equal(212, s.QuestStage("AscentToPower")?.Row);
        save.Flags = [.. save.Flags, SecondRun];
        s = Enter(Temple);
        Assert.NotEmpty(s.CompleteAscendancyTrial(Chaos));
        if (staged) Assert.Equal(681, s.QuestStage("ultimatum_encounter")?.Row);
        Assert.Equal(Awarded, Enter(Temple).UseTrialAltar(Chaos).Status);
        s = Enter(Temple);
        Assert.Equal(4, s.AscendancyPoints);
        if (staged)
        {
            Assert.Equal(694, s.QuestStage("Ultimatum")?.Row);
            Assert.Equal(213, s.QuestStage("AscentToPower")?.Row);
        }
    }
}
