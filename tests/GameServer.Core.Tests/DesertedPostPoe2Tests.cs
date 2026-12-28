using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The monsters of the Deserted Post (<see cref="Poe2DesertedPost"/>) on the real tables: its packs, that each of its five
/// kinds attacks, hits and dies, and where the packs stand.</summary>
[Collection(SharedState.Name)]
public class DesertedPostPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public DesertedPostPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;   // the Unearthed Soldier's type has a Preload
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string New = "Metadata/Monsters/LeagueExpeditionNew/", Urchin = New + "Urchin/ExpeditionUrchin", Knight = New + "DeathKnight/ExpeditionDeathKnight",
        Runecaster = New + "MercurialArmour/MercurialArmourCaster", Soldier = New + "MercurialArmour/MercurialArmourAxeShield", Ostiary = New + "SwordSkeleton/ExpeditionMegaSkeleton";
    const byte Level = 53;

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() =>
        Poe2MonsterWeapons.Load(PresetWorldPoe2.Table("monster-weapons.json")).Attach(Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties-later.json"))));
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static bool Ready => PresetWorldPoe2.Ready && File.Exists(PresetWorldPoe2.Table("monster-varieties-later.json"));

    static Poe2Monster Monster(string id, int x)
    {
        var notes = new List<string>();
        var made = Assert.Single(Poe2Monsters.InArea([new(id, null, null, x, 200, 0)], Varieties.Value, Level, Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json")), notes));
        Assert.Empty(notes);
        return Kits.Value.Equip(made)!;
    }

    static InstanceSessionPoe2 Against(Poe2Monster monster, int seed)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [monster], random: new Random(seed)) { MonsterSkillsEnabled = true, AnimationClips = Clips.Value };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    [Theory]
    [InlineData(Urchin)]
    [InlineData(Knight)]
    [InlineData(Runecaster)]
    [InlineData(Soldier)]
    [InlineData(Ostiary)]
    public void Each_of_its_monsters_attacks_hits_and_dies(string id)
    {
        if (!Ready) return;
        var monster = Monster(id, 212);
        var session = Against(monster, 1);
        var used = new HashSet<uint>();
        int life = session.PlayerLife;
        double at = 0;
        for (; at < 30; at += 0.05)
            foreach (var m in session.Tick(at))
                if (BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId) used.Add(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)));
        Assert.True(session.PlayerLife < life, "it never hit");
        // Every move the monster starts, but the dash: it is used from afar only. A slam starts from where its shape takes someone (the
        // Knight's from 15 cells, the Urchin's from 3 to 5), and a monster with a swing does not step to it: so also from there.
        foreach (int x in new[] { 215, 204 })
        {
            var there = Against(Monster(id, x), 1);
            for (double t = 0; t < 10; t += 0.05)
                foreach (var m in there.Tick(t))
                    if (BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId) used.Add(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)));
        }
        Assert.Empty(monster.Kit!.Moves.Where(m => m.Kind != MonsterMoveKind.Dash && !used.Contains(m.SkillId)).Select(m => m.Effect));

        Assert.NotEmpty(session.DamageMonsterQuietly(0, (int)monster.Object.Life - 1, at));
        Assert.True(session.MonsterLife(0) > 0);
        session.DamageMonsterQuietly(0, 1_000_000, at).ToList();
        Assert.True(session.MonsterLife(0) <= 0);
        foreach (var _ in Enumerable.Range(0, 100)) session.Tick(at += 0.05);   // what was under way ends
        life = session.PlayerLife;
        foreach (var _ in Enumerable.Range(0, 200)) session.Tick(at += 0.05);
        Assert.True(session.PlayerLife >= life, "it hits after its death");
    }

    // Its bolt has no Animation key of its own: the action class plays SpellProjectileFire, whose clips are views of the plain ones and
    // keep their contact (535 and 582 ms). Without it the Runecaster would only blast, every six seconds.
    [Fact]
    public void The_Runecaster_throws_bolts_between_its_blasts()
    {
        if (!Ready) return;
        var kit = Monster(Runecaster, 212).Kit!;
        var bolt = Assert.Single(kit.Moves, m => m.Effect == "MPSMercurialCasterEnrage");
        Assert.Equal((MonsterMoveKind.Projectile, true, "SpellProjectileFire"), (bolt.Kind, bolt.Basic, bolt.Animation));
        var blast = Assert.Single(kit.Moves, m => m.Effect == "GSMercurialCasterBlast");
        Assert.Equal((MonsterMoveKind.Area, 6.0), (blast.Kind, blast.CooldownSeconds));
        Assert.True(kit.KeepsDistance);

        var session = Against(Monster(Runecaster, 212), 2);
        var skills = new List<uint>();
        for (double t = 0; t < 20; t += 0.05)
            foreach (var m in session.Tick(t))
                if (BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId) skills.Add(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)));
        Assert.True(skills.Count(s => s == bolt.SkillId) > 2 * skills.Count(s => s == blast.SkillId), string.Join(" ", skills));
    }

    [Fact]
    public void Its_two_packs_are_of_these_monsters()
    {
        if (!Ready) return;
        var packs = Poe2MonsterPacks.Load(PresetWorldPoe2.Table("monster-packs-later.json"));
        Assert.DoesNotContain(Poe2DesertedPost.Area, packs.Keys);
        var rows = packs[Poe2DesertedPost.SubArea];
        Assert.Equal([(3, 6), (2, 4)], rows.Select(r => (r.Min, r.Max)));
        Assert.Equal([Knight, Ostiary], rows.Select(r => Assert.Single(r.Leader!.Varieties)));
        Assert.Equal([Urchin, Runecaster, Soldier], rows.SelectMany(r => r.Entries).Select(e => e.Variety));
    }

    [Fact]
    public void Its_ground_is_what_the_opening_leads_to()
    {
        const string Tower = "Metadata/Terrain/Gallows/Act4/4_13/Rooms/entrance_01_league.arm", Way = "Metadata/MiscellaneousObjects/AreaTransition_Animate";
        // Two islands of 20 x 40 cells, the sea between them.
        static bool Walkable(int x, int y) => y is >= 0 and < 40 && x is (>= 0 and < 20) or (>= 40 and < 60);
        Poe2Areas.PlacedObject[] objects = [new(Way, null, Tower, 5, 5, 0, Way: "link", Target: (45, 41)), new(Way, null, "a.arm", 45, 5, 0, Way: "link", Target: (5, 7))];

        var ground = Poe2DesertedPost.Ground("G4_13", objects, Walkable, 60, 40)!.Value;
        Assert.Equal(20 * 40, ground.Cells);
        Assert.True(ground.Walkable(59, 39));
        Assert.False(ground.Walkable(5, 5));
        Assert.False(ground.Walkable(30, 5));
        Assert.False(ground.Walkable(60, 5));
        Assert.Null(Poe2DesertedPost.Ground("G4_12", objects, Walkable, 60, 40));
        Assert.Null(Poe2DesertedPost.Ground("G4_13", [objects[1]], Walkable, 60, 40));
    }

    static byte[] Click(uint id, int x, int y) => Convert.FromHexString($"01A5002000C2660400FF08{id:X8}{x:X8}{y:X8}");

    // The last room's objects as end_act4.arm places them round its point, from the real tables.
    static InstanceSessionPoe2 LastRoom(params string[] flags)
    {
        Poe2Areas.PlacedObject At(string type, int x, int y) => new(type, null, null, x, y, 0);
        Poe2Areas.PlacedObject[] placed = [At(Poe2DesertedPost.Summon, 223, 230), At(Poe2DesertedPost.Verisium, 264, 203), At(Poe2DesertedPost.Well, 264, 203),
            At(Poe2DesertedPost.FirstPlace, 224, 214), At(Poe2DesertedPost.SecondPlace, 231, 196)];
        placed = [.. placed, .. Poe2QuestObjects.SummonedAllies(placed)];
        var types = Poe2QuestObjects.Merge(Poe2ServerObjects.Load(PresetWorldPoe2.Table("server-objects-later.json")), Poe2QuestObjects.Load(PresetWorldPoe2.Table("quest-objects.json")), desertedPost: true);
        var held = flags.ToHashSet();
        var quests = Poe2Quests.Load(PresetWorldPoe2.Table("quests.json"));
        var objects = Poe2QuestObjects.Prepare([.. Poe2ServerObjects.InArea(placed, types, [], 53, Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json"))).Select(o => o.ForFlags(held))], held, quests);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 215, GridY: 230, Life: 100), walkSpeed: 30, serverObjects: objects, questFlags: flags, quests: quests,
            area: Poe2Areas.ById(Poe2DesertedPost.Area)) { FarrowPlaces = Poe2DesertedPost.FarrowPlaces(placed), QuestObjectsOn = true };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static ServerObjectPoe2 Object(InstanceSessionPoe2 s, string type) => Assert.Single(s.ServerObjects, o => o.TypePath == type);

    [Fact]
    public void Farrow_comes_and_the_Verisium_falls_into_its_well()
    {
        if (!Ready) return;
        var session = LastRoom();
        for (double t = 0; t < 5; t += 0.1) session.Tick(t);
        Assert.True(Object(session, Poe2DesertedPost.Farrow).AwaitsSummon);              // nothing happens before the click
        Assert.Equal(0, Object(session, Poe2DesertedPost.Verisium).State("activated"));

        session.Handle(Click(0x1001, 223, 230), 5);
        List<string> seen = [];
        List<byte[]> sent = [];
        double done = 0;
        for (double t = 5; t < 40; t += 0.1)
        {
            sent.AddRange(session.Tick(t));
            var farrow = Object(session, Poe2DesertedPost.Farrow);
            string now = $"wild {farrow.State("wild")} verisium {Object(session, Poe2DesertedPost.Verisium).State("activated")} well {Object(session, Poe2DesertedPost.Well).State("activated")}";
            if (seen.Count == 0 || seen[^1] != now) (seen, done) = ([.. seen, now], t);
        }
        Assert.Equal(["wild 0 verisium 0 well 0", "wild 2 verisium 0 well 0", "wild 2 verisium 2 well 0", "wild 2 verisium 3 well 0", "wild 3 verisium 3 well 1", "wild 4 verisium 3 well 1"], seen);
        Assert.InRange(done, 5, 30);
        Assert.Equal(1, Object(session, Poe2DesertedPost.Summon).State("activated"));
        Assert.Equal((231, 196), (Object(session, Poe2DesertedPost.Farrow).GridX, Object(session, Poe2DesertedPost.Farrow).GridY));
        Assert.Superset(new HashSet<string> { Poe2DesertedPost.FarrowSummoned, Poe2DesertedPost.VerisiumComplete }, session.QuestFlags.ToHashSet());
        Assert.False(Object(session, Poe2DesertedPost.Verisium).Present(session.QuestFlags.ToHashSet()));
        // The client is told both: the Verisium goes once, and the well's state comes in place, so that it splashes.
        uint Id(string type) => (uint)(0x1001 + session.ServerObjects.ToList().FindIndex(o => o.TypePath == type));
        var well = Object(session, Poe2DesertedPost.Well);
        Assert.Single(sent, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(Id(Poe2DesertedPost.Verisium))));
        Assert.DoesNotContain(sent, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(Id(Poe2DesertedPost.Well))));
        Assert.Single(sent, m => m.SequenceEqual(InstanceProgressionPoe2.ComponentUpdate(Id(Poe2DesertedPost.Well), (byte)well.ComponentIndex("StateMachine"), well.StateMachineData())));
    }

    // Left in the middle, the scene goes on by itself at the next visit; once over, it does not play again.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_later_visit_ends_the_scene_or_leaves_it(bool over)
    {
        if (!Ready) return;
        var session = LastRoom(over ? [Poe2DesertedPost.FarrowSummoned, Poe2DesertedPost.VerisiumComplete] : [Poe2DesertedPost.FarrowSummoned]);
        Assert.False(Object(session, Poe2DesertedPost.Farrow).AwaitsSummon);
        for (double t = 0; t < 30; t += 0.1) session.Tick(t);
        Assert.Equal(over ? 0 : 4, Object(session, Poe2DesertedPost.Farrow).State("wild"));
        Assert.Contains(Poe2DesertedPost.VerisiumComplete, session.QuestFlags);
        Assert.Equal(1, Object(session, Poe2DesertedPost.Well).State("activated"));
    }
}
