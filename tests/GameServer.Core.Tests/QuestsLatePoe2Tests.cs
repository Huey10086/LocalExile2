using System.Text.Json;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The quest steps of Acts 4 to 6 that hang on their bosses: the fights of several forms (Tavakai, the Beast), the
/// flags the tracker reads, what entering an area grants, Asala at the caravan's council and the encampment's waypoint.</summary>
public class QuestsLatePoe2Tests
{
    [Fact]
    public void UtopiaRequiresMeetingTheClericAndAnOldLeverPromptDoesNotSurviveEntry()
    {
        const string prompt = "Act4SolitaryConfinmentPrisonerKneeling";
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), questFlags: [prompt, "Visited-G4_8a"]);
        Assert.DoesNotContain(prompt, s.QuestFlags);
        Assert.DoesNotContain("ArastasClericSeen", s.QuestFlags);
        _ = s.SetQuestFlags(["ClericIntroductionSeen"]).ToList();
        Assert.Contains("ArastasClericSeen", s.QuestFlags);
        Assert.DoesNotContain("Act4HoodedMentorSummonThirdPieceConvoSeen", s.QuestFlags);
    }

    const string M = "Metadata/Monsters/", Chief = M + "KaruiChieftain/KaruiCaptainBoss", Fallen = Chief + "_2", Consumed = Chief + "_3",
        Heart = InstanceSessionPoe2.HeartOfTheBlight, Revulsion = InstanceSessionPoe2.BlightedRevulsion,
        BeastTwo = M + "TheBeast/Phase2/TheBeastPhase2_", BeastThree = M + "TheBeast/Phase3/TheBeastPhase3";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Monsters.LevelStats Level = new(2, 20, 10, 10, 0, 0, 0);

    static Poe2BossesLate.Boss Late(string id, params string[] skills) => new(id, 1, "Boss", [new("G4_11_2", "Heart of the Tribe", 53, "act4")],
        AttackDistance: [0, 6], Skills: [.. skills.Select(s => new Poe2BossesLate.Skill(s, 1, s.StartsWith("Melee") ? "melee" : "empty_action_spell",
            s.StartsWith("Melee") ? "Melee" : "SpellBuffFire", "clip", 1000, null, 4000, 1, [new Poe2BossesLate.StatSet(s, 1, 0)]))]);

    static readonly Dictionary<string, BossScriptPoe2> Scripts = new()
    {
        [Chief] = InstanceSessionPoe2.LateScript(Late(Chief, "MeleeAtAnimationSpeedBoss", "KaruiCaptainBossPhase1ToPhase2"), [Level]),
        [Fallen] = InstanceSessionPoe2.LateScript(Late(Fallen, "MeleeAtAnimationSpeedBoss", "KaruiCaptainBossPhase2ToPhase3"), [Level]),
        [Consumed] = InstanceSessionPoe2.LateScript(Late(Consumed, "MeleeAtAnimationSpeedBoss"), [Level]),
        [BeastTwo] = InstanceSessionPoe2.LateScript(Late(BeastTwo, "MeleeAtAnimationSpeedBoss"), [Level]),
        [BeastThree] = InstanceSessionPoe2.LateScript(Late(BeastThree, "MeleeAtAnimationSpeedBoss"), [Level]),
        [Heart] = InstanceSessionPoe2.HeartOfTheBlightScript,
        [Revulsion] = InstanceSessionPoe2.LateScript(Late(Revulsion, "MeleeAtAnimationSpeedBoss"), [Level]),
    };

    static readonly Poe2Bosses Table = Poe2Bosses.Parse($$"""
        {"bosses": [
         {"id":"{{Chief}}","row":1,"name":"Tavakai, the Chieftain","areas":[{"area":"G4_11_2","level":53}],"bar":true,"skills":[]},
         {"id":"{{Fallen}}","row":2,"name":"Tavakai, the Fallen","areas":[{"area":"G4_11_2","level":53}],"bar":true,"skills":[]},
         {"id":"{{Consumed}}","row":3,"name":"Tavakai, the Consumed","areas":[{"area":"G4_11_2","level":53}],"bar":true,"killFlag":"G4_11_2TavakaiKilled","skills":[]},
         {"id":"{{BeastTwo}}","row":4,"name":"The Beast","areas":[{"area":"G6_6_2","level":64}],"bar":true,"skills":[]},
         {"id":"{{M}}TheBeast/Phase1/TheBeastPhase1","row":5,"name":"The Beast","areas":[{"area":"G6_6_2","level":64}],"bar":true,"skills":[]},
         {"id":"{{BeastThree}}","row":6,"name":"The Beast","areas":[{"area":"G6_6_2","level":64}],"bar":true,"killFlag":"Beast_Killed","skills":[]},
         {"id":"{{Heart}}","row":7,"name":"Heart of the Blight","areas":[{"area":"G5_8_2","level":58}],"bar":true,"skills":[]},
         {"id":"{{Revulsion}}","row":8,"name":"Blighted Revulsion","areas":[{"area":"G5_8_2","level":58}],"bar":true,"killFlag":"Act5BlightedBossKilled","skills":[]}
        ]}
        """);

    static (InstanceSessionPoe2 Session, List<string> Kills) Fight(params string[] forms)
    {
        var kills = new List<string>();
        return (World(MonstersOf(forms), kills), kills);
    }

    static List<Poe2Monster> MonstersOf(params string[] forms) =>
        forms.Select((id, n) =>
        {
            var v = new Poe2Monsters.Variety(id, (ushort)(n + 1), [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: ["boss_life_bar", "first_aggro", "dead", "collidable", "invis"], AttackSpeed: 1500, MaximumAttackDistance: 6,
                MovementSpeed: 30, MaxAgroRange: 60, AttackEffect: 100, AttackLevels: [[1, 500, 600]]);
            var made = new MonsterObjectPoe2(210, 200, 1000, v.Components, SharedStates: v.SharedStates);
            // KaruiCaptainBoss2.ot and 3.ot: "invis = 1".
            return new Poe2Monster(id, (ushort)(n + 1), 2, n == 0 ? made : made.WithState("invis", 1), v, Level, Poe2Monsters.AttackOf(v, Level)) { Dormant = n > 0 };
        }).ToList();

    static InstanceSessionPoe2 World(IReadOnlyList<Poe2Monster> monsters, List<string> kills)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: monsters, random: new Random(1))
        { BossTable = Table, OnBossKilled = kills.Add, LaterActsTravel = true };
        foreach (var (id, script) in Scripts) session.OverrideBoss(id, script);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to)
    {
        for (double t = from; t <= to + 1e-9; t += 0.05) _ = s.Tick(t).ToList();
    }

    static void Damage(InstanceSessionPoe2 s, int monster, int amount, double now) =>
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [monster, amount, now])!).ToList();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_Revulsion_joins_the_Heart_at_half_its_life_and_both_must_die(bool heartFirst)
    {
        var hound = InstanceSessionPoe2.BlightedSwarm[0].Variety;
        var (session, kills) = Fight(Heart, Revulsion, hound, hound, hound);
        Run(session, 0, 1);
        Assert.Contains("Act5BlightedCoreSeen", session.QuestFlags);
        Assert.DoesNotContain("Act5BlightedBossEngaged", session.QuestFlags);
        Assert.True(session.IsDormant(1));
        Run(session, 1, 60);
        Assert.Contains(new[] { 2, 3, 4 }, k => !session.IsDormant(k));          // the swarm

        Damage(session, 0, 100_000, 60);
        Run(session, 60, 64);
        Assert.Equal(500, session.MonsterLife(0));
        Assert.False(session.IsDormant(1));
        Assert.Contains("Act5BlightedBossEngaged", session.QuestFlags);
        Assert.DoesNotContain("Act5BlightedCoreKilled", session.QuestFlags);

        int[] order = heartFirst ? [0, 1] : [1, 0];
        Damage(session, order[0], 100_000, 64);
        Run(session, 64, 67);
        Assert.Equal([heartFirst ? Heart : Revulsion], kills);
        Assert.DoesNotContain("Act5BlightedCoreFightComplete", session.QuestFlags);
        Damage(session, order[1], 100_000, 67);
        Run(session, 67, 70);
        Assert.Equal((0, 0), (session.MonsterLife(0), session.MonsterLife(1)));
        Assert.Equal(heartFirst ? [Heart, Revulsion] : [Revulsion, Heart], kills);
        Assert.Contains("Act5BlightedCoreFightComplete", session.QuestFlags);
        Assert.Contains("Act5BlightedCoreFightCompleteJustNow", session.QuestFlags);
    }

    [Fact]
    public void Tavakai_fights_in_three_forms_and_the_last_one_s_death_is_his()
    {
        Assert.Equal((Fallen, Consumed, null), (Scripts[Chief].NextVariety, Scripts[Fallen].NextVariety, Scripts[Consumed].NextVariety));
        Assert.Equal([1.0, 0.95, 0.80, 0.50], Scripts[Chief].Phases.Select(p => p.EnterBelow));
        Assert.Equal([1.0, 0.20], Scripts[Fallen].Phases.Select(p => p.EnterBelow));
        // The change is no move he may pick in his fight.
        Assert.DoesNotContain(Scripts[Fallen].Phases.SelectMany(p => p.Moves), m => m.Effect == "KaruiCaptainBossPhase2ToPhase3");

        var (session, kills) = Fight(Chief, Fallen, Consumed);
        Run(session, 0, 1);
        Assert.Contains("Act4BossSeen", session.QuestFlags);
        Assert.True(session.IsDormant(1));
        for (double t = 1; t < 25; t += 3) { Damage(session, 0, 100_000, t); Run(session, t, t + 3); }

        Assert.True(session.IsDormant(0));                                       // he gives way at half life, and his object goes
        Assert.Equal((1, 0), (session.BossStateValue(0, "invis"), session.BossStateValue(0, "collidable")));
        Assert.False(session.IsDormant(1));
        Assert.Equal((1000, 0), (session.MonsterLife(1), session.BossStateValue(1, "invis")));
        Assert.True(session.IsDormant(2));
        Assert.Contains("Act4KaruiCaptainPhase1To2Chase", session.QuestFlags);
        Assert.Contains("Act4KaruiCaptainPhase1To2ChaseDone", session.QuestFlags);

        for (double t = 30; t < 55; t += 3) { Damage(session, 1, 100_000, t); Run(session, t, t + 3); }
        Assert.Equal((true, false), (session.IsDormant(1), session.IsDormant(2)));
        Assert.DoesNotContain("Act4BossDefeated", session.QuestFlags);
        Assert.Empty(kills);

        for (double t = 60; t < 75; t += 3) { Damage(session, 2, 100_000, t); Run(session, t, t + 3); }
        Assert.Equal(0, session.MonsterLife(2));
        Assert.Contains("G4_11_2TavakaiKilled", session.QuestFlags);
        Assert.Contains("Act4BossDefeated", session.QuestFlags);
        Assert.Contains("Act4BossDefeatedJustNow", session.QuestFlags);
        // All of him is dead: not placed again, not hurt again, and no new fight after the player's death.
        Assert.Equal([Consumed, Fallen, Chief], kills);
        Assert.Empty(Table.Place("G4_11_2", [], [(300, 300, 0f)], kills.ToHashSet(), formOf: Forms));
        Damage(session, 0, 100_000, 80);
        typeof(InstanceSessionPoe2).GetField("_playerLife", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, 0);
        session.Handle(Convert.FromHexString("006C0000"), 81);
        Run(session, 81, 85);
        Assert.All(new[] { 0, 1, 2 }, i => Assert.Equal(0, session.MonsterLife(i)));
        Assert.Equal(3, kills.Count);
    }

    // With the progression rules an instance remembers what was killed. The forms that gave way keep their life or leave.
    [Fact]
    public void Tavakai_is_gone_on_the_next_visits_once_his_last_form_is_dead_and_not_before()
    {
        var memory = new Poe2InstanceMonsters(TimeProvider.System);
        (Poe2InstanceMonsters.Visit, InstanceSessionPoe2, List<string>) Enter()
        {
            var visit = memory.Enter("9875|7", TimeSpan.FromMinutes(8), () => MonstersOf(Chief, Fallen, Consumed));
            var kills = new List<string>();
            return (visit, World(visit.Monsters, kills), kills);
        }
        static void Beat(InstanceSessionPoe2 s, int form, double from) { for (double t = from; t < from + 25; t += 3) { Damage(s, form, 100_000, t); Run(s, t, t + 3); } }

        var (visit, session, kills) = Enter();
        Run(session, 0, 1);
        Beat(session, 0, 1);
        Beat(session, 1, 30);
        Assert.False(session.IsDormant(2));                                      // the Consumed fights, and the player leaves
        memory.Leave(visit, session.MonsterBeaten);

        (visit, session, kills) = Enter();
        Assert.Equal((1000, true, true), (session.MonsterLife(0), session.IsDormant(1), session.IsDormant(2)));
        Run(session, 0, 1);
        Beat(session, 0, 1);
        Beat(session, 1, 30);
        Beat(session, 2, 60);
        Assert.Equal([Consumed, Fallen, Chief], kills);
        memory.Leave(visit, session.MonsterBeaten);

        for (int again = 0; again < 2; again++)
        {
            (visit, session, kills) = Enter();
            Run(session, 0, 5);
            Assert.All(new[] { 0, 1, 2 }, i => Assert.Equal((0, false), (session.MonsterLife(i), session.BossFighting(i))));
            Assert.Empty(kills);
            memory.Leave(visit, session.MonsterBeaten);
        }
    }

    [Fact]
    public void Tavakais_second_form_fights_again_after_a_death_to_the_third()
    {
        var (session, kills) = Fight(Chief, Fallen, Consumed);
        Run(session, 0, 1);
        for (double t = 1; t < 25; t += 3) { Damage(session, 0, 100_000, t); Run(session, t, t + 3); }
        for (double t = 30; t < 55; t += 3) { Damage(session, 1, 100_000, t); Run(session, t, t + 3); }
        Assert.False(session.IsDormant(2));                                      // the Consumed fights
        Assert.Equal((1, 0), (session.BossStateValue(1, "invis"), session.BossStateValue(1, "collidable")));

        typeof(InstanceSessionPoe2).GetField("_playerLife", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, 0);
        session.Handle(Convert.FromHexString("006C0000"), 60);                   // Resurrect at Checkpoint
        Assert.Equal((1000, true, true), (session.MonsterLife(0), session.IsDormant(1), session.IsDormant(2)));
        // Both wait as they did at the arrival, not as the last attempt left them: their creation sends invis 1 and leaves
        // every other state to the .ot (a collidable 0 sent there would keep the Fallen without collision).
        Assert.Equal((1, 1), (session.BossStateValue(1, "invis"), session.BossStateValue(2, "invis")));
        Assert.Equal(["invis"], SentStates(session, 1));
        Assert.Equal(["invis"], SentStates(session, 2));

        Run(session, 60, 65);
        for (double t = 66; t < 90; t += 3) { Damage(session, 0, 100_000, t); Run(session, t, t + 3); }
        Assert.Equal((true, false), (session.IsDormant(0), session.IsDormant(1)));
        Assert.Equal((0, 1), (session.BossStateValue(1, "invis"), session.BossStateValue(1, "boss_life_bar")));
        Assert.DoesNotContain("collidable", SentStates(session, 1));
        for (double t = 90; t < 115; t += 3) { Damage(session, 1, 100_000, t); Run(session, t, t + 3); }
        Assert.Equal((true, false), (session.IsDormant(1), session.IsDormant(2)));
        for (double t = 120; t < 135; t += 3) { Damage(session, 2, 100_000, t); Run(session, t, t + 3); }
        Assert.Contains("G4_11_2TavakaiKilled", session.QuestFlags);
        Assert.Contains("Act4BossDefeated", session.QuestFlags);
        Assert.Equal([Consumed, Fallen, Chief], kills);

        // The states the i-th monster's creation blob carries as set by the server.
        static string[] SentStates(InstanceSessionPoe2 s, int i)
        {
            var o = (MonsterObjectPoe2)typeof(InstanceSessionPoe2).GetMethod("CurrentObject", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [i])!;
            return [.. o.ServerSet.Order().Select(n => o.SharedStates![n])];
        }
    }

    [Fact]
    public void The_Beasts_last_form_comes_at_the_death_of_the_second_and_is_its_death()
    {
        var (session, _) = Fight(BeastTwo, BeastThree);
        Run(session, 0, 1);
        Assert.Contains("Act6BeastBossSeen", session.QuestFlags);
        Damage(session, 0, 100_000, 1);
        Assert.True(session.IsDormant(1));   // held at half his life, where his cocoon begins
        double end = 1;
        for (; end < 40 && session.IsDormant(1); end += 3) { Run(session, end, end + 3); Damage(session, 0, 100_000, end + 3); }
        Assert.InRange(end, 13, 31);
        Assert.False(session.IsDormant(1));
        Assert.DoesNotContain("Beast_Killed", session.QuestFlags);
        for (double t = end; t < end + 19; t += 3) { Run(session, t, t + 3); Damage(session, 1, 100_000, t + 3); }
        Assert.Contains("Beast_Killed", session.QuestFlags);
        Assert.Contains("Act6BeastKilledJustNow", session.QuestFlags);
    }

    static readonly Dictionary<string, string> Forms = new(StringComparer.OrdinalIgnoreCase) { [Fallen] = Chief, [Consumed] = Fallen, [BeastThree] = BeastTwo };

    [Fact]
    public void A_later_form_stands_only_where_the_one_before_it_died()
    {
        const string One = M + "TheBeast/Phase1/TheBeastPhase1";
        (int, int, float)[] spots = [(300, 445, 0f), (392, 384, 0f)];
        IEnumerable<(string, int)> In(params string[] killed) => Table.Place("G6_6_2", [], spots, killed.ToHashSet(), formOf: Forms).Select(o => (o.Type, o.X));

        Assert.Equal([(BeastTwo, 300), (One, 392)], In());
        Assert.Equal([(BeastTwo, 300)], In(One + "#1"));                          // not in the first form's arena
        Assert.Equal([(BeastThree, 300)], In(One + "#1", BeastTwo + "#1"));
        Assert.Empty(In(One + "#1", BeastTwo + "#1", BeastThree));
    }

    // MonsterVarieties Ids and the flags the QuestStates rows of the step read.
    [Theory]
    [InlineData("GreatWhiteOne/GreatWhiteOne", "Act4GreatWhiteOneSeen", "Act4GreatWhiteOneDefeated")]                                       // 444, 443
    [InlineData("TwilightOrderSoldiers/TwilightOrderGuardBoss", "ArastasGuardBossSeen", "ArastasGuardBossKilled")]                          // 342, 341
    [InlineData("TwilightOrder/TwilightOrderExcavationOverlord/TwilightOrderOverlord", "ExcavationFirstHeraldSeen", "ExcavationFirstHeraldDefeated")] // 338, 337
    [InlineData("CyclopsMiniBoss/CyclopsBoss_", "Act5GladiatorArenaBossSeen", "Act5GladiatorArenaBossKilledJustNow")]                       // 635, 634
    [InlineData("DwarvenPipeCaster/DwarvenPipeBoss", "Act5DenOfPleasureBossSeen", "Act5DenOfPleasureBossKilledJustNow")]                    // 644, 643
    [InlineData("GemlingPetMiniboss/GemlingBoss", "DominusEstateGemlingEngaged", "DominusEstateGemlingDefeated")]                           // 573, 572
    [InlineData("Domerius/LumeriusBoss", "LumeriusBossSeen", "Act5BossDefeatedJustNow")]                                                    // 544, 543
    [InlineData("Asala/AsalaDreamBoss", "AsalasNightmareBossSeen", "AsalasNightmareBossKilledJustNow")]                                     // 1545, 1544
    [InlineData("TwilightCountessOrder/CountessDreamBoss", "CountessArenaEntered", "OrianaDefeatedJustNow")]                                // 1584, 1583
    [InlineData("TwilightOrder/TwilightOrderTenderizer/TwilightOrderTenderizer", "NobleTerracesBossSeen", "NobleTerracesBossDefeatedJustNow")] // 549, 548
    public void The_quest_bosses_set_the_flags_the_tracker_reads(string boss, string seen, string kill)
    {
        Assert.Equal([seen], Poe2LaterQuests.SeenFlags(M + boss));
        Assert.Equal([kill], Poe2LaterQuests.KillFlags(M + boss));
    }

    [Fact]
    public void Kingsmarch_grants_no_island_s_visit_and_no_area_past_act_one_a_boss_s_death()
    {
        var quests = new Poe2Quests([], [],
            entered: new Dictionary<string, string[]> { ["G4_town"] = ["Visited-G4_Town"], ["G4_7"] = ["Visited-G4_7"], ["G4_13"] = ["Visited-G4_13"] },
            granted: new Dictionary<string, string[]>
            {
                ["G4_town"] = ["DoryaniGoToZigguratPresentSeen", "Visited-G4_7", "Visited-G4_13", "Visited-G4_12"],
                ["G4_7"] = ["MakoruSetSail"], ["G4_13"] = ["Act4TreasureMapsTurnedIn4"],
                ["G5_1"] = ["Act4BossDefeated"], ["G5_town"] = ["TwilightOrderBossBruteKilled"], ["G1_town"] = ["MillerDefeated"],
            });
        var bosses = Poe2LaterQuests.KillFlagsOf([.. Table.All,
            .. Poe2Bosses.Parse("""{"bosses":[{"id":"x","row":1,"name":"x","areas":[],"killFlag":"TwilightOrderBossBruteKilled","skills":[]},{"id":"y","row":2,"name":"y","areas":[],"killFlag":"MillerDefeated","skills":[]}]}""").All]);

        Assert.Equal(["DoryaniGoToZigguratPresentSeen"],
            Poe2LaterQuests.Granted(quests, new("G4_town", 0xd423, 53, ["G3_town", "G4_7", "G4_13"], Town: true, Act: 4), bosses));
        Assert.Empty(Poe2LaterQuests.Granted(quests, new("G5_1", 1, 54, ["G4_town"], Act: 5), bosses));
        Assert.Empty(Poe2LaterQuests.Granted(quests, new("G5_town", 2, 55, ["G5_1"], Town: true, Act: 5), bosses));
        var harbour = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100), quests: quests,
            area: new("G5_1", 1, 54, ["G4_town"], Act: 5), bossKillFlags: bosses);
        Assert.DoesNotContain("Act4BossDefeated", harbour.QuestFlags);
        // Without bosses to fight nothing else could set it; Act 1's camp, where the login puts everyone, keeps its grants.
        Assert.Equal(["Act4BossDefeated"], Poe2LaterQuests.Granted(quests, new("G5_1", 1, 54, ["G4_town"], Act: 5)));
        Assert.Equal(["MillerDefeated"], Poe2LaterQuests.Granted(quests, new("G1_town", 3, 15, [], Town: true, Act: 1), bosses));
    }

    [Fact]
    public void Asala_stands_at_the_council_once_she_has_walked_there()
    {
        const string Council = "Metadata/NPC/Four_Act2/MarakethMatriarchCouncil", Walk = "Metadata/NPC/Four_Act2/MarakethMatriarchWalk", Taken = "MatriarchGatesRewardTaken";
        string[] parts = ["Positioned", "BaseEvents", "Animated", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];
        var quests = new Poe2Quests([Taken], []);
        // Both types' StateMachines are served with "visible" 0, which is not what hides either of them.
        var visible = new[] { new[] { JsonSerializer.SerializeToElement("visible"), JsonSerializer.SerializeToElement(0) } };
        var npcs = Poe2ServerObjects.InArea([new(Council, null, null, 210, 200, 0), new(Walk, null, null, 220, 200, 0)],
            new Dictionary<string, Poe2ServerObjects.ObjectType> { [Council] = new(Council, parts, SharedStates: visible, NpcRow: 1), [Walk] = new(Walk, parts, SharedStates: visible, NpcRow: 2) }, []);
        InstanceSessionPoe2 Visit(params string[] flags) => new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100), serverObjects: npcs, quests: quests, questFlags: flags);

        Assert.Equal((byte)1, Visit().ServerObjects[0].TransitionState);
        var later = Visit(Taken);
        Assert.Equal((byte)2, later.ServerObjects[0].TransitionState);
        // The visit the reward is taken in: the client walks her there and shows her itself; nothing is sent for her.
        var now = Visit();
        var sent = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("SetQuestFlags", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(now, [new[] { Taken }])!).ToList();
        Assert.Equal((byte)2, now.ServerObjects[0].TransitionState);
        var id = BitConverter.GetBytes(now.ServerObjectId(0)).Reverse().ToArray();
        Assert.NotEmpty(sent);
        Assert.DoesNotContain(sent, m => m[0] == 0x02 && m.Skip(2).Take(4).SequenceEqual(id));
    }

    [Fact]
    public void The_encampments_waypoint_is_a_waypoint_and_arrivals_come_to_the_present_one()
    {
        const string Present = "Metadata/Terrain/Gallows/Act3/3_town/Objects/WaypointTimePresent", Past = "Metadata/Terrain/Gallows/Act3/3_town/Objects/WaypointTimePast";
        Assert.All(new[] { Present, Past }, t => Assert.True(new ServerObjectPoe2(t, 0, 0, ["Positioned"]).IsWaypoint));
        Assert.Equal((508, 500), Poe2Areas.WaypointArrival([new(Past, null, null, 100, 100, 0), new(Present, null, null, 500, 500, 0)], null));
    }
}
