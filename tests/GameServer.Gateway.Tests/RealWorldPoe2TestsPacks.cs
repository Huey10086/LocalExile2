using System.Text.Json;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Which pack members become monsters with the scripted bosses off and on (<c>Game_POE2_BOSSES</c>, which also sets
/// <see cref="MonsterObjectPoe2.AllowNoDataExtras"/>): on made-up varieties, and with LE2_STAGE on the local Act 1 packs.
/// Named after <see cref="RealWorldPoe2Tests"/> so its filter runs both.</summary>
[Collection("Private campaign")]
public sealed class RealWorldPoe2TestsPacks(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    const string Preload = "Preload";

    sealed class LocalWorldTheoryAttribute : TheoryAttribute
    {
        public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason;
    }

    // The same members made monsters with the switch off, then on.
    static (IReadOnlyList<Poe2Monster> Off, IReadOnlyList<Poe2Monster> On, IReadOnlyList<string> OffNotes) Both(
        IReadOnlyList<Poe2Areas.PlacedObject> members, IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties, byte level,
        IReadOnlyList<Poe2Monsters.LevelStats> levels)
    {
        bool before = MonsterObjectPoe2.AllowNoDataExtras;
        try
        {
            var notes = new List<string>();
            MonsterObjectPoe2.AllowNoDataExtras = false;
            var off = Poe2Monsters.InArea(members, varieties, level, levels, notes);
            MonsterObjectPoe2.AllowNoDataExtras = true;
            return (off, Poe2Monsters.InArea(members, varieties, level, levels, []), notes);
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = before; }
    }

    static Poe2Monsters.Variety Variety(string name, params string[] added) =>
        new($"Metadata/Monsters/Test/{name}", 1, [.. MonsterObjectPoe2.BaseComponents, .. added], Name: name);

    [Fact]
    public void A_pack_member_with_a_boss_component_needs_the_boss_switch_and_an_unknown_layout_stays_out()
    {
        // A boss's components need the switch; the Preload only before 1.0 (MonsterObjectPoe2.Extras).
        Poe2Monsters.Variety[] all =
        [
            Variety("Plain"), Variety("Wolf", Preload), Variety("AxeThrower", "StateMachine", "Transitionable", Preload),
            Variety("Dagger", Preload, "Transitionable"), Variety("Boss", "NPC"), Variety("BossPreload", Preload, "NPC"),
            Variety("Unknown", "Shield"), Variety("UnknownPreload", Preload, "Shield"),
        ];
        Poe2MonsterPacks.Pack pack = new("Mixed", 1, 1, [(all[0].Id, 1)], Additional: [.. all.Skip(1).Select(v => (v.Id, 1))]);
        var rule = Poe2MonsterPacks.Additions;
        IReadOnlyList<Poe2Areas.PlacedObject> members;
        try
        {
            Poe2MonsterPacks.Additions = Poe2MonsterPacks.AdditionalRule.All;   // a member of each kind, not one drawn
            members = Poe2MonsterPacks.Place([pack], (_, _) => true, 400, 400, 1, [], new Random(1));
        }
        finally { Poe2MonsterPacks.Additions = rule; }

        var (off, on, notes) = Both(members, all.ToDictionary(v => v.Id), 2, []);

        int packs = Poe2MonsterPacks.MinimumPacks;
        Assert.Equal(all.Length * packs, members.Count);
        string[] plain = [.. all.Take(Poe2Build.Is100 ? 4 : 1).Select(v => v.Id)];
        Assert.Equal(plain.Length * packs, off.Count);
        Assert.Equal(plain.Order(), off.Select(m => m.VarietyId).Distinct().Order());
        Assert.Equal((all.Length - plain.Length) * packs, notes.Count);
        Assert.Equal(6 * packs, on.Count);
        Assert.Equal(all.Take(6).Select(v => v.Id).Order(), on.Select(m => m.VarietyId).Distinct().Order());
        Assert.DoesNotContain(on, m => m.VarietyId.Contains("Unknown", StringComparison.Ordinal));
        // No bytes for the Preload; on 1.0 it has a place in the component list, so what follows it moves by one.
        int built = Poe2Build.Is100 ? 1 : 0;
        MonsterObjectPoe2 Of(int i) => on.First(m => m.VarietyId == all[i].Id).Object;
        Assert.Equal((12, 13), (Of(2).ComponentIndex("StateMachine"), Of(2).ComponentIndex("Transitionable")));
        Assert.Equal(12 + built, Of(3).ComponentIndex("Transitionable"));
        if (Poe2Build.Is100) Assert.Equal(12, Of(1).ComponentIndex(Preload));
    }

    /// <summary>One area's packs, the same members for both runs. The output is the table of Agents/docs/poe2-1.0.md.</summary>
    [LocalWorldTheory]
    [InlineData("G1_2")]
    [InlineData("G1_6")]
    [InlineData("G1_12")]
    [InlineData("G1_13_1")]
    [InlineData("G1_13_2")]
    [InlineData("G1_14")]
    public void Members_with_a_preload_are_served_without_the_switch(string id)
    {
        var varieties = Poe2Monsters.Load(LocalStage.Of(Poe2Monsters.DefaultPath));
        var levels = Poe2Monsters.LoadLevels(LocalStage.Of(Poe2Monsters.DefaultLevelsPath));
        var packs = Poe2MonsterPacks.Load(LocalStage.Of(Poe2MonsterPacks.DefaultPath))[id];
        var level = bundles.Generate(id, 1);
        var packOf = new List<int>();
        var rows = new List<Poe2MonsterPacks.Pack>();
        var members = Poe2MonsterPacks.Place(packs, InstanceSessionPoe2.Walkable(level.Walk, level.Width, level.Height), level.Width,
            level.Height, level.Walk.Count(c => c >= 1), [], new Random(100), packOf, rows);
        var (off, on, _) = Both(members, varieties, Poe2Areas.ById(id)!.Level, levels);

        bool HasPreload(string variety) => varieties[variety].Components.Contains(Preload);
        Assert.Equal(members.Count, on.Count);
        Assert.Equal(members.Select(m => (m.Type, m.X, m.Y)), off.Select(m => (m.VarietyId, m.Object.GridX, m.Object.GridY)));
        var with = members.Select((m, i) => (m.Type, Pack: packOf[i])).Where(m => HasPreload(m.Type)).ToList();
        int packsWith = with.Select(m => m.Pack).Distinct().Count();
        Assert.NotEmpty(with);
        output.WriteLine($"{id}: {members.Count} members in {rows.Count} packs; off {off.Count}, on {on.Count}; {packsWith} packs with a Preload");
        foreach (var g in with.GroupBy(m => m.Type))
        {
            var o = on.First(m => m.VarietyId == g.Key).Object;
            output.WriteLine($"  {g.Key.Split('/')[^1]} x{g.Count()}: Preload {o.ComponentIndex(Preload)}, StateMachine {o.ComponentIndex("StateMachine")}, Transitionable {o.ComponentIndex("Transitionable")}");
        }
    }
}
