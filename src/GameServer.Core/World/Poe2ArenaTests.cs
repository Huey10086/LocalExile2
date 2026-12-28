using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The Karui's tests of the Trial of the Ancestors: the three Tests of Mettle in the Eye of Hinekora (G4_4_1) and the three
/// chieftains' tests in the Halls of the Dead (G4_4_2). Their rooms place an <c>ArenaController_X</c> in the middle,
/// <c>ArenaSpawner_X_01</c>, <c>_02</c> and <c>_Rare</c> around it and an <c>ArenaTotem</c>, all server-only; the quest's flags say
/// started and passed. What the spawners bring and in which order is the real server's script. Ours:
/// <list type="bullet">
/// <item>it starts when the player comes within <see cref="Radius"/> cells of the controller;</item>
/// <item>the first kind of spawner, then the second, then the rare one, each wave when the one before it is dead; passed with the
/// last one's death;</item>
/// <item>in the Halls the three "Standalone" monsters of the chieftain the test is named after (MonsterVarieties 1489 to 1495,
/// 2729 to 2731, which no pack of the area has), <see cref="WaveSize"/> at a time and the last kind as the rare one; in the Eye
/// the area's own three packs (MonsterPacks 441 to 443), each at its largest, the Guardian Turtle as the rare one.</item>
/// </list>
/// The ambush in the church of Arastas (G4_8b) is built the same way: a controller, spawners for soldiers, casters and an officer,
/// and MonsterVarieties 906, 912 and 1613 named for it. It starts at the controller once the commotion is heard, the soldiers
/// first, then the casters, then the officer. The barrier the tracker tells the player to destroy is not served: its step comes
/// with the start.
/// The dog encounter of the Ogham Farmlands (G1_13_1 boss_01.arm) too: a controller, one RabidDogSpawner line for each dog and,
/// named only by the controller's Preload, a rare spawner that no line places. Vargir, the Feral Mutt comes once the dogs are dead
/// (web), at the dog spawner nearest to the controller (ours). No flag tells that it is over: it is there in every instance.
/// The Dryadic Ritual of the Hunting Grounds (G1_11 landmark.arm): a marker in the middle of the stones and three around it. "Several
/// tree creatures channel a ritual that summons a large Rare monster", a treant (web, Maxroll's "Campaign Secrets"). No file names
/// them. Inferred: the treants of the client's DryadFaction, one Treant Sage at each outer marker and, once they are dead, the Treant
/// Fungalreaver, the large one of them, in the middle. The room's ExtraSpawner is not used.
/// The two Troubled Camps (G3_3 and G3_2_1 landmark_01.arm): a treasure hunter whose .ot has the states aggro (1 by default), relaxed
/// (she can be spoken to) and combat_over, and PackMarkers near the camp; the monsters are those that the chest controller's Preload
/// names. Ours: as many as the area's own pack has at most, one marker after the other.
/// Omniphobia at Journey's End (G4_2_2): the spike in a totem brings it out of Freya, at the DeliriumEncounter whose Preload names
/// both. Its death is QuestStates 454's "Speak to Tujen". The shards, the fog and any other monsters of the "madness" are not served.
/// The Waterwheel of the Cisterns (G5_3_1): the room's six nests round the WaterWheelController (the two others stand far off). They
/// come when the player is near, which is also "Destroy the Roach Nests" (ours); the last one's death restarts the wheel. What the
/// nests let out (the two spawners of the room's tile) is not served.
/// </summary>
public static class Poe2ArenaTests
{
    const string Farmlands = "Metadata/Terrain/Gallows/Act1/1_13_1/Objects/", Dogs = "Metadata/Monsters/RabidFeralDogMonster/";
    const string GallowsPack = "Metadata/Terrain/Gallows/Act1/1_14/Objects/GallowsMagicPack";
    const string Church = "Metadata/Terrain/Gallows/Act4/4_8b/Objects/";
    const string Eye = "Metadata/Terrain/Gallows/Act4/4_4_1/Objects/", Halls = "Metadata/Terrain/Gallows/Act4/4_4_2/Objects/",
        Ancestral = "Metadata/Monsters/LeagueAncestral/Standalone", Coins = "Metadata/Items/QuestItems/Gallows/Act4/BlankTattoo";

    /// <summary>Ours: the middle of an arena, with every spawner still in view (they stand within 105 cells of it).</summary>
    public const int Radius = Poe2QuestMarkers.TitleCardRadius;

    /// <summary>Ours: as many as the area's largest pack has (G4-karuihallsfodder: 3 to 5).</summary>
    public const int WaveSize = 5;

    /// <summary>The shared state of FallenKaruiBase.ot, which the chieftains' monsters inherit: 0 (its default) is not drawn and lets
    /// others through, 1 fades in, 2 is the look without the fade's effect. How long 1 lasts is ours: past the 0.35 s after which
    /// FK_fadein.epk shows the mesh.</summary>
    public const string Visible = "visible";
    public const double FadeSeconds = 1;

    /// <summary>The monsters that come at one kind of spawner.</summary>
    /// <param name="Pack">One pack round a single spawner, instead of a monster for each: the <paramref name="Nth"/> nearest.</param>
    /// <param name="Magic">Whether that pack is a magic one.</param>
    public sealed record Wave(string Spawner, string Variety, int Count, bool Rare = false, bool Pack = false, int Nth = 0, bool Magic = false);

    /// <param name="Totem">The totem's states: while the test runs, and once it is passed (with these it can be spoken to).</param>
    /// <param name="Passed">Its flag, or "" for an encounter that every instance has again.</param>
    /// <param name="Started">The flags of the tracker's steps while the test runs.</param>
    /// <param name="Requires">What the character needs before it starts.</param>
    /// <param name="Use">The object whose click starts it; null: the player's nearness to the controller.</param>
    /// <param name="Resume">A flag of a start that used something up: with it a new visit starts the test by nearness.</param>
    /// <param name="Drop">The quest item that falls at the controller when the test is passed.</param>
    public sealed record Test(string Area, string Controller, string TotemType, (string State, int Value) Active, (string State, int Value)[] Finished,
        string[] Started, string Passed, string? Drop, Wave[] Waves, string? Requires = null, string? Use = null, string? Resume = null)
    {
        public bool Starts(IReadOnlySet<string> flags) => !flags.Contains(Passed) && (Requires is null || flags.Contains(Requires));
    }

    static Test OfMettle(string name, string passed) => new("G4_4_1", Eye + "ArenaController_" + name, Eye + "ArenaTotem_" + name, ("active", 1), [("finished", 1)],
        [], passed, null,
        [new(Eye + $"ArenaSpawner_{name}_01", "Metadata/Monsters/KaruiTuatara/KaruiTuatara_", 5), new(Eye + $"ArenaSpawner_{name}_02", "Metadata/Monsters/KaruiHulk/KaruiHulk_", 2),
            new(Eye + $"ArenaSpawner_{name}_Rare", "Metadata/Monsters/KaruiSpiritTortoise/SpiritTortoise_", 1, Rare: true)]);

    static Test OfChieftain(int n, string flag, string first, string second, string rare) => new("G4_4_2", Halls + $"ArenaController_Fight_0{n}", Halls + "ArenaTotem", ("visuals", 1),
        [("visuals", 2), ("becomenpc", 1)], [$"G4_4_2_{flag}TrialStarted"], $"G4_4_2_{flag}TrialCompleted", Coins + n,
        [new(Halls + "ArenaSpawner_Type_01", Ancestral + first, WaveSize), new(Halls + "ArenaSpawner_Type_02", Ancestral + second, WaveSize),
            new(Halls + $"ArenaSpawner_Rare_0{n}", Ancestral + rare, 1, Rare: true)]);

    const string Henge = "Metadata/Terrain/Gallows/Act1/1_11/Objects/Henge/", Dryads = "Metadata/Monsters/LeagueRitual/DryadFaction/RootMonster/",
        TreantSage = Dryads + "TwigMonsterCasterRitual_", PackMarker = "Metadata/MiscellaneousObjects/GenericLandmarkObjects/PackMarker";

    /// <summary>The large treant that the Dryadic Ritual summons.</summary>
    public const string Treant = Dryads + "RootBehemoth";

    // The flag has the area's old name: the Jungle Ruins are the "depths", the Infested Barrens the "outskirts".
    static Test OfCamp(string area, string name, string hunter, params Wave[] waves) => new(area, "Metadata/Monsters/TreasureHunters/TreasureHunterController_" + name, hunter,
        ("aggro", 1), [("aggro", 0), ("relaxed", 1), ("combat_over", 1)], [], (area == "G3_3" ? "JungleDepths" : "JungleOutskirts") + "LandmarkComplete", null, waves);

    /// <summary>What Freya becomes: MonsterVarieties 1366, "Omniphobia, Fear Manifest".</summary>
    public const string Omniphobia = "Metadata/Monsters/LeagueAffliction/JourneyEndAfflictionDemonBoss";

    /// <summary>MonsterVarieties 1679: the object of the room and the monster have one name.</summary>
    public const string RoachNest = "Metadata/Monsters/SewersMonsterCockroach/SewerCockroachNest";

    public static readonly IReadOnlyList<Test> All =
    [
        new("G4_2_2", Poe2QuestObjects.FreyaEncounter, "", ("", 0), [], [], "Act4DeliriumEncounterComplete", null,
            [new(Poe2QuestObjects.FreyaEncounter, Omniphobia, 1)], Use: Poe2QuestObjects.FreyaTotem, Resume: Poe2QuestObjects.FreyaFreed),
        new("G5_3_1", "Metadata/Terrain/Gallows/Act5/5_3_1/Objects/WaterWheelController", "", ("", 0), [], ["A5WaterWheelSeen"],
            Poe2QuestObjects.WaterWheelRestarted, null, [new(RoachNest, RoachNest, 6)]),
        new("G1_13_1", Farmlands + "DogEncounterController", "", ("", 0), [], [], "", null,
            [new(Farmlands + "RabidDogSpawner", Dogs + "RabidDog", 15), new(Farmlands + "RabidDogSpawner", Dogs + "RabidDogLargeFarmlands", 1, Rare: true)]),
        // The Gallows: GallowsMagicPack is all the room says of the ambush. That it comes with the fall is inferred, that it is the
        // area's own pack at its largest (MonsterPacks G1-infectedmercenarymixed: 3 to 5) is ours.
        new("G1_14", GallowsPack, "", ("", 0), [], [], "", null, [new(GallowsPack, "Metadata/Monsters/Mercenary/Infected/InfectedMercenaryAxeAxe", 5, Pack: true, Magic: true)],
            Use: Poe2QuestObjects.HangingBody),
        new("G1_11", Henge + "MiddleMarker", "", ("", 0), [], [], "", null, [new(Henge + "AroundMarker", TreantSage, 3), new(Henge + "MiddleMarker", Treant, 1, Rare: true)]),
        OfCamp("G3_3", "JungleDepths", Poe2QuestObjects.Gwendolyn, new Wave(PackMarker, "Metadata/Monsters/Quadrilla/Quadrilla", 2, Pack: true)),
        OfCamp("G3_2_1", "InfestedBarrens", Poe2QuestObjects.Sebastian, new Wave(PackMarker, "Metadata/Monsters/GoreCharger/GoreCharger", 2, Pack: true),
            new Wave(PackMarker, "Metadata/Monsters/ArmadilloDemon/ArmadilloDemon", 2, Pack: true, Nth: 1)),
        OfMettle("Kaom", "EyeOfHinekoraKaomTrialSuccess"),
        // Kiloava's totem speaks "Maata's Declaration" and its flag is MaataTotemGlyphSeen.
        OfMettle("Kiloava", "EyeOfHinekoraMaataTrialSuccess"),
        OfMettle("Rakiata", "EyeOfHinekoraRakiataTrialSuccess"),
        // The order of the fights is the coins' (BlankTattoo1 to 3: Tawhoa, Tasalio, Ngamahu).
        OfChieftain(1, "Tawhoas", "Tawhoa/Boar/TawhoaBoarStandalone", "Tawhoa/Tuatata/TawhoaTuataraStandalone", "Tawhoa/MedicineWoman/TawhoaMedicineWomanStandalone__"),
        OfChieftain(2, "Tasalios", "Tasalio/SpearfisherStandalone", "Tasalio/RiptideStandalone", "Tasalio/TrawlerStandalone_"),
        OfChieftain(3, "Ngakamus", "Ngamahu/FirebreatherStandalone", "Ngamahu/BlackbarkDemolisherStandalone", "Ngamahu/CalderaRavagerStandalone"),
        new("G4_8b", Church + "ChurchEncounterController", "", ("", 0), [], ["TwilightOrderDoorOpen", "ArastasAmbushStartedTemp"], "AratasAmbushComplete", null,
            [new(Church + "ChurchSpawnerSoldier", "Metadata/Monsters/TwilightOrderSoldiers/TwilightOrderSoldier_ChurchAmbush", WaveSize),
                new(Church + "ChurchSpawnerCaster", "Metadata/Monsters/TwilightOrderSorceror/TwilightOrderSorcererChurchAmbush", 2),
                new(Church + "ChurchSpawnerOfficer", "Metadata/Monsters/TwilightOrderSoldiers/TwilightOrderOfficer_ChurchAmbush", 1)], "TwilightOrderCommotionHeard"),
    ];

    /// <summary>A test where the level has it: its controller's cell.</summary>
    public sealed record Placed(Test Test, int X, int Y, string? Room);

    public static IReadOnlyList<Placed> In(string area, IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        [.. from t in All where t.Area == area
            from o in objects where Is(o.Type, t.Controller)
            select new Placed(t, o.X, o.Y, o.Room)];

    /// <summary>Where a test's monsters come from: the spawners of its own room, the nearest to the controller first.</summary>
    public static IEnumerable<(Poe2Areas.PlacedObject At, Placed Test, int Wave)> Spawns(string area, IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        from t in In(area, objects)
        from w in Enumerable.Range(0, t.Test.Waves.Length)
        let wave = t.Test.Waves[w]
        from o in wave.Pack ? objects.Where(o => Is(o.Type, wave.Spawner) && o.Room == t.Room).OrderBy(o => Far(o, t)).Skip(wave.Nth).Take(1).SelectMany(o => Round(o, wave.Count))
            : objects.Where(o => Is(o.Type, wave.Spawner) && o.Room == t.Room).OrderBy(o => Far(o, t)).Take(wave.Count)
        select (new Poe2Areas.PlacedObject(wave.Variety, null, null, o.X, o.Y, o.Rotation), t, w);

    // A pack's cells: the middle and a ring of 5 cells round it (ours).
    static IEnumerable<Poe2Areas.PlacedObject> Round(Poe2Areas.PlacedObject o, int count) => Enumerable.Range(0, count).Select(n => n == 0 ? o
        : o with { X = o.X + (int)Math.Round(5 * Math.Cos(2 * Math.PI * n / (count - 1))), Y = o.Y + (int)Math.Round(5 * Math.Sin(2 * Math.PI * n / (count - 1))) });

    /// <summary>The index of a test's totem among the area's objects, the nearest of its type (the Halls have three of one), or -1.</summary>
    public static int TotemOf(IReadOnlyList<ServerObjectPoe2> objects, Placed test) =>
        Enumerable.Range(0, objects.Count).Where(i => Is(objects[i].TypePath, test.Test.TotemType))
            .DefaultIfEmpty(-1).MinBy(i => i < 0 ? 0 : Far(objects[i].GridX, objects[i].GridY, test));

    /// <summary>A totem once its test is passed.</summary>
    public static ServerObjectPoe2 Finished(ServerObjectPoe2 totem, Test test) =>
        test.Finished.Aggregate(totem, (o, s) => o.WithHeldState(s.State, s.Value));

    /// <summary>The area's objects as a player who has passed some of the tests finds them.</summary>
    public static ServerObjectPoe2[] WithPassed(ServerObjectPoe2[] objects, IEnumerable<Placed> tests, IReadOnlySet<string> flags)
    {
        foreach (var t in tests.Where(t => flags.Contains(t.Test.Passed)))
            if (TotemOf(objects, t) is >= 0 and var i) objects[i] = Finished(objects[i], t.Test);
        return objects;
    }

    static bool Is(string type, string wanted) => string.Equals(type, wanted, StringComparison.OrdinalIgnoreCase);
    static long Far(Poe2Areas.PlacedObject o, Placed t) => Far(o.X, o.Y, t);
    static long Far(int x, int y, Placed t) => (long)(x - t.X) * (x - t.X) + (long)(y - t.Y) * (y - t.Y);
}
