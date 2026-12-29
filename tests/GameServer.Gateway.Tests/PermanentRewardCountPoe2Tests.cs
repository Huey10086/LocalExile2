// Opt in with LE2_STAGE, as RealWorldPoe2Tests: reads the installed data, starts no client.
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>
/// Every permanent reward of the client (QuestStaticRewards) against what the server can set: from the areas a character enters, the
/// markers, the uses, the monsters' deaths, the talks, the offers and the quest items, until no new flag comes. It asks whether each
/// flag has a way to come at all, not whether the way can be walked (<see cref="CampaignChainPoe2Tests"/> walks the main quests).
/// </summary>
[Collection("Private campaign")]
public sealed class PermanentRewardCountPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class RealDataFactAttribute : FactAttribute { public RealDataFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    static string Stage(string path) => LocalStage.Of(path);

    // Rewards of the client's table that no character gets here, with the reason. A new one in neither list fails the test.
    static readonly Dictionary<string, string> NotGiven = new()
    {
        ["G5_6_7_FishCaught"] = "WorldAreas has no area G5_6_7, and its fish is an NPC of the old map missions",
        ["G4_1_1-DigestedSulphitePotionUsed"] = "its offer Act4KillGoblinBeast has no NPCTalk row",
        ["LogbookQuestRune1Used"] = "endgame Expedition", ["LogbookQuestRune2Used"] = "endgame Expedition",
        ["LogbookQuestRune3Used"] = "endgame Expedition", ["LogbookQuestRune4Used"] = "endgame Expedition",
        ["ManorGargoyleUsedCruel"] = "Cruel difficulty, not in 1.0", ["InterludeP2_1TitansHeadUsed"] = "the interludes, not in 1.0",
        ["MedicineWomanConsumableUsed"] = "no quest item sets it", ["ScarecrowDropUsed"] = "no source in the client's files",
        ["DominusEstateLibraryBookUsed"] = "no source in the client's files", ["BurningHeartUsed"] = "no source in the client's files",
        // Their quest items are in QuestItems, but no offer, talk or quest step gives them. The boss Quadrilla gives a book instead. Finn's
        // talk "Ominous Altars" names FinnPotionUsed, but only as the flag that ends it. Open: pob_import.py counts that flag as had.
        ["FinnPotionUsed"] = "no source in the client's files", ["QuadrillaBossDropUsed"] = "no source in the client's files",
        ["PoEM_ACT3_CutsceneComplete"] = "a penalty: -30 % to elemental resistances, which the server takes from ResistancePenaltyPerAreaLevel " +
            "instead, and -30 % to chaos resistance, which the server does not have (open)",
    };

    // What only the endgame's town gives: Doryani's last book (A6BeastQuest). Not to be had while Game_POE2_ENDGAME is off, as by default.
    const string EndgameTown = "G_Endgame_Town", LastBook = "BeastKilled-InterludeFinalSkillBookUsed";

    /// <summary>All flags that can come, over every campaign area.</summary>
    static HashSet<string> Reachable(Poe2Quests quests, IReadOnlyList<Poe2Areas.Area> areas)
    {
        var types = Poe2ServerObjects.Load(Stage(Poe2ServerObjects.DefaultPath)).Values
            .Concat(Poe2ServerObjects.LoadLater(Stage(Poe2ServerObjects.LaterPath))).Concat(Poe2QuestObjects.Load(Stage(Poe2QuestObjects.DefaultPath)).Values).ToList();
        var talks = types.SelectMany(t => t.Talk ?? []).ToList();
        var bosses = Poe2Bosses.Load(Stage(Poe2Bosses.DefaultPath)).All.ToList();
        var flags = new HashSet<string>(StringComparer.Ordinal);
        var items = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var ids = areas.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var area in areas) flags.UnionWith([.. quests.EnteredFlags(area.Id), .. Poe2LaterQuests.Granted(quests, area, Poe2LaterQuests.KillFlagsOf(bosses))]);
        foreach (var boss in bosses.Where(b => b.Areas.Any(a => ids.Contains(a.Area))))
        {
            flags.UnionWith([.. Poe2LaterQuests.SeenFlags(boss.Id), .. Poe2LaterQuests.KillFlagsOf([boss])]);
            foreach (var drops in new[] { Poe2Drops.BossQuestItems, Poe2LaterQuests.BossQuestItems, Poe2LaterQuests.BossRewardItems })
                if (drops.TryGetValue(boss.Id, out var item)) items.Add(item);
        }
        flags.UnionWith(Poe2QuestTriggers.SeenFor([.. flags]));
        flags.UnionWith(Poe2NamedRares.KillFlags.Values);
        flags.UnionWith(Poe2GemRewards.All.Select(r => r.Flag));
        flags.UnionWith(Poe2GemRewards.Items.Select(r => r.Flag));
        flags.UnionWith(Poe2GemRewards.Bells.SelectMany(b => b.Flags));
        flags.UnionWith(Poe2QuestObjects.Summons.Values.Select(s => s.Flag).OfType<string>());
        flags.UnionWith(Poe2QuestTriggers.TransitionFlags.Where(t => !Poe2QuestObjects.Uses.ContainsKey(t.Key)).Select(t => t.Value));
        items.UnionWith(Poe2QuestObjects.DropMarkers.Values);
        items.UnionWith(Poe2QuestObjects.Runes);
        items.UnionWith(Enumerable.Range(1, 6).Select(n => Poe2QuestObjects.IdolOf(Poe2QuestObjects.IdolObject(n))).OfType<string>());

        for (int before = -1; before != flags.Count + items.Count;)
        {
            before = flags.Count + items.Count;
            void Set(IEnumerable<string> more) => flags.UnionWith(Poe2LaterQuests.WithImplied(more.Where(f => f != Poe2LaterQuests.NeverSet)));

            foreach (var m in Poe2QuestMarkers.All.Where(m => m.Requires.All(flags.Contains))) Set(m.Later is { } later ? [.. m.Sets, later.Flag] : m.Sets);
            foreach (var u in Poe2QuestObjects.Uses.Values.Where(u => u.Requires.All(flags.Contains)))
            {
                Set(u.Sets);
                if (u.Drop is { } drop) items.Add(drop);
            }
            foreach (var c in Poe2QuestObjects.Chests.Values) { Set(c.Flags); if (c.Drop is { } left) items.Add(left); }
            items.Add(Poe2QuestObjects.BenchTools);   // by Renly's toolbox
            foreach (var t in Poe2ArenaTests.All.Where(t => ids.Contains(t.Area) && (t.Requires is null || flags.Contains(t.Requires))
                && (t.Use is null || Poe2QuestObjects.Uses[t.Use].Requires.All(flags.Contains))))
            {
                Set([.. t.Started, t.Passed]);
                if (t.Drop is { } drop) items.Add(drop);
            }
            foreach (var t in talks.Where(t => (t.Requires ?? []).All(flags.Contains)))
            {
                Set([.. t.StartFlags, .. t.FinishFlags, .. t.DelayedFlags.Select(f => f.Flag)]);
                if (t.Offer is { } id && quests.Offer(id) is { } offer)
                {
                    Set(new[] { offer.Taken }.OfType<string>());
                    items.UnionWith(offer.Rewards.Select(r => r.Item));
                }
            }
            foreach (var item in items) if (quests.QuestItemOf(item) is { } q) Set(new[] { q.Held, q.Used, q.Reward, Poe2QuestTriggers.DroppedFlags.GetValueOrDefault(item) }.OfType<string>());
            foreach (var relic in new[] { Poe2QuestObjects.SerpentRelic, Poe2QuestObjects.HyenaRelic }) if (flags.Contains(relic.Used)) Set([relic.Active]);
            Set([Poe2QuestObjects.LifeScale.Active, Poe2QuestObjects.ManaScale.Active]);
            Set([.. Poe2QuestTriggers.Implied(flags), .. Poe2LaterQuests.Counted(flags), .. Poe2QuestObjects.AfterUse(flags)]);
            // The campaign ends in the endgame's town, which a player can enter only where it is served.
            if (Poe2Areas.ById(EndgameTown) is { } town && flags.Contains(Poe2Endgame.UnlockFlags[0])) Set(quests.EnteredFlags(town.Id));
        }
        flags.Remove("");
        return flags;
    }

    void WithCampaign(bool endgame, Action<Poe2Quests, IReadOnlyList<Poe2Areas.Area>> test)
    {
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;
            output.WriteLine(Program.UsePoe2LaterActs(bundles.Read));
            if (endgame) output.WriteLine(Program.UsePoe2Endgame(bundles.Read));
            Assert.Equal(endgame, Poe2Areas.ById(EndgameTown) is not null);
            test(Poe2Quests.Load(Stage(Poe2Quests.DefaultPath)), [.. Poe2Areas.Act1.Concat(Poe2Areas.LaterActs).Where(a => a.Act <= 6)]);
        }
        finally
        {
            MonsterObjectPoe2.AllowNoDataExtras = extras;
            Poe2Areas.ServeLaterActs([]);
            (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false);
            Poe2Areas.ServeEndgame([]);
            Poe2Endgame.Reset();
            (Poe2Endgame.Rules, Poe2Endgame.Enabled) = (null, false);
        }
    }

    // The client's own totals, which the guides have too: 24 weapon set points (4 an act) and 100 Spirit.
    [RealDataFact]
    public void Every_permanent_reward_of_the_campaign_has_a_way_to_come() => WithCampaign(endgame: true, (quests, areas) =>
        AssertRewards(quests, areas, NotGiven.Keys, points: 24));

    [RealDataFact]
    public void Without_the_endgame_only_the_last_book_is_missing_too() => WithCampaign(endgame: false, (quests, areas) =>
        AssertRewards(quests, areas, [.. NotGiven.Keys, LastBook], points: 22));

    void AssertRewards(Poe2Quests quests, IReadOnlyList<Poe2Areas.Area> areas, IEnumerable<string> notGiven, int points)
    {
        var flags = Reachable(quests, areas);
        var rewards = quests.PassiveRewards.Where(r => !r.Key.StartsWith("QimahBoon", StringComparison.Ordinal)).ToList();
        foreach (var (flag, r) in rewards) output.WriteLine($"{(flags.Contains(flag) ? "has a way" : "MISSING  ")} {flag} {r.Points}/{r.WeaponSetPoints} {string.Join(", ", (r.Stats ?? []).Select(s => $"{s.Id} {s.Value}"))}");
        // Counted before the list, so that both the sums and the names are seen in one run.
        var missing = rewards.Select(r => r.Key).Where(f => !flags.Contains(f)).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(notGiven.Order(StringComparer.Ordinal), missing);
        var given = rewards.Where(r => flags.Contains(r.Key)).Select(r => r.Value).ToList();
        Assert.Equal((points, points), (given.Sum(r => r.WeaponSetPoints), given.Sum(r => r.Points)));
        Assert.Equal(100, given.SelectMany(r => r.Stats ?? []).Where(s => s.Id == "base_spirit").Sum(s => s.Value));
    }

    [RealDataFact]
    public void Every_flag_that_raises_an_areas_level_has_a_way_to_come() => WithCampaign(endgame: true, (quests, areas) =>
    {
        var flags = Reachable(quests, areas);
        Assert.NotEmpty(areas.SelectMany(a => a.LevelFlags ?? []));
        var missing = areas.SelectMany(a => a.LevelFlags ?? []).Distinct().Where(f => !flags.Contains(f)).ToList();
        Assert.Empty(missing);
    });
}
