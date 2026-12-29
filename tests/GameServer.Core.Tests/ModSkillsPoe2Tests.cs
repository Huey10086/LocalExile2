using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The skills that item modifiers grant (<see cref="Poe2ModSkills"/>, InstanceSessionPoe2.ModSkills) and Pinnacle of Power.</summary>
[Collection(SharedState.Name)]
public class ModSkillsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    const uint OnStaff = 0x80C00000;    // the client's composer: class 100, the main hand's code 3
    const string LichDamage = "unveiled_mod_effect_+%";

    static void Use() => (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);

    static SavedItem Unique(string name, int itemLevel, params SavedMod[] mods)
    {
        var unique = ItemWorldPoe2.Uniques.ByName(name)!;
        var type = ItemWorldPoe2.Types[unique.Base];
        return ItemWorldPoe2.Item(type, mods, unique: true, word: unique.Word)
            with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static SavedItem Lich(string own, int itemLevel = 65) => Unique("The Unborn Lich", itemLevel, ItemWorldPoe2.With((LichDamage, 0)), ItemWorldPoe2.Mod(own));

    static InstanceSessionPoe2 World(SavedItem item, params (int, int)[] at)
    {
        var s = ItemWorldPoe2.World([item], CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, at.Length > 0 ? at : [(215, 200)]), roll: 0.5);
        s.DebuffRandom = new ItemWorldPoe2.Always(0.5);
        return s;
    }

    static int Damage(InstanceSessionPoe2 s, uint skill, double at = 1) => ItemWorldPoe2.Attack(s, at, skill: skill, x: 215).Damage;

    /// <summary>The place of an item's skill and the row of a place come from tables made once: they say what a search through the places says, for every
    /// place, for every id of the items' form (any code, number and low bits), and for the ids of gems, weapons and none.</summary>
    [Fact]
    public void The_tables_of_the_places_say_what_the_search_says()
    {
        (byte Row, byte Place)[] far = [(Poe2Equipment.Weapon3Row, 11), (Poe2Equipment.Ring3Row, 12), (Poe2Equipment.Offhand3Row, 13)];
        for (int place = 0; place < 256; place++)
            Assert.Equal(far.FirstOrDefault(f => f.Place == (place & 0xf)) is { Row: > 0 } other ? other.Row : (byte)(place & 0xf), InstanceSessionPoe2.RowOf((byte)place));
        var ids = InstanceSessionPoe2.ModSkillPlaces.Select(InstanceSessionPoe2.ModSkillId).ToList();
        Assert.Equal(60, ids.Count);
        var asked = Enumerable.Range(0, 1024).SelectMany(high => Enumerable.Range(0, 64).SelectMany(number => new[] { 0u, 1u, 0x100u, 0x1000u }.Select(low => (uint)high << 22 | (uint)number << 16 | low)))
            .Concat(Enumerable.Range(0, 0x11000).Select(id => (uint)id)).Append(uint.MaxValue);
        int found = 0;
        foreach (uint id in asked)
        {
            int at = ids.IndexOf(id);
            if (at >= 0) found++;
            Assert.Equal(at < 0 ? (byte?)null : InstanceSessionPoe2.ModSkillPlaces[at], InstanceSessionPoe2.ModSkillRow(id));
        }
        Assert.Equal(ids.Distinct().Count(), found);
    }

    [Fact]
    public void The_table_names_the_skill_of_each_modifier_and_its_sockets()
    {
        if (Off) return;
        Assert.Equal(161, ItemWorldPoe2.ModSkills.All.Count);
        Assert.All(ItemWorldPoe2.ModSkills.All, g => Assert.Equal(g.Effect, g.Row?.Effect.Id));
        Assert.Equal([2, 2, 3, 3, 4, 4, 5], new[] { 1, 9, 10, 14, 15, 19, 20 }.Select(ItemWorldPoe2.ModSkills.SocketsAt));
    }

    [Theory]
    [InlineData(1, 1, 2)]
    [InlineData(35, 9, 2)]
    [InlineData(36, 10, 3)]
    [InlineData(63, 14, 3)]
    [InlineData(64, 15, 4)]
    [InlineData(89, 19, 4)]
    [InlineData(90, 20, 5)]
    public void The_item_level_gives_the_level_and_the_sockets(int itemLevel, int level, int sockets)
    {
        if (Off) return;
        Use();
        var s = World(Lich("UniqueKulemakHisVileIntrusion_1", itemLevel));
        var nested = s.Worn[Poe2Equipment.Weapon1Row].Single().Item.InherentSkill!;
        var gem = PresetWorldPoe2.Gems.FindHash(nested.TypeHash)!;
        Assert.Equal(("VileDisruptionPlayer", level, sockets), (gem.Effect.Id, gem.ItemLevel(nested.GemExperience), nested.Sockets.Count));
        Assert.Equal(gem.At(level)!.EffectsPerLevelRow, s.PlayerSkills.Single(k => k.Id == OnStaff).EffectsPerLevelRow);
        // The staff's own skill stays beside it.
        Assert.Contains(s.PlayerSkills, k => k.Id == Poe2StartingSkills.WeaponGrantedSkillId);
    }

    [Theory]
    [InlineData("UniqueKulemakHisVileIntrusion_1")]
    [InlineData("UniqueKulemakHisFoulEmergence_1")]
    [InlineData("UniqueKulemakHisScatteringCalamity_1")]
    public void A_rolled_modifier_grants_its_skill_while_worn(string mod)
    {
        if (Off) return;
        Use();
        var s = World(Lich(mod));
        Assert.True(Damage(s, OnStaff) > 0);
        // Its level counts: a higher item level hits harder.
        Assert.True(Damage(World(Lich(mod, 90)), OnStaff) > Damage(World(Lich(mod, 65)), OnStaff));
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.Weapon1Row, 10);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == OnStaff);
        Assert.Equal(0, Damage(s, OnStaff, 11));
        Assert.True(ItemWorldPoe2.PutOn(s, ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.ByName("The Unborn Lich")!.Base].Hash, Poe2Equipment.Weapon1Row, 20));
        Assert.True(Damage(s, OnStaff, 21) > 0);
        // Saved and loaded again.
        var saved = System.Text.Json.JsonSerializer.Deserialize<SavedItem[]>(System.Text.Json.JsonSerializer.Serialize(s.SavedItems))!;
        Assert.True(Damage(World(saved.Single(i => i.Rarity == (byte)ItemRarity.Unique)), OnStaff) > 0);
        // Without the table nothing grants it.
        Poe2ModSkills.Current = Poe2ModSkills.Empty;
        Assert.Equal(0, Damage(World(Lich(mod)), OnStaff));
    }

    [Fact]
    public void Winnowing_flame_consumes_an_ignite()
    {
        if (Off) return;
        Use();
        var s = World(Lich("UniqueKulemakHisWinnowingFlame_1"));
        Assert.Contains(s.PlayerSkills, k => k.Id == OnStaff);
        Assert.True(Damage(s, OnStaff) > 0);
    }

    [Fact]
    public void A_skill_without_server_code_is_refused_with_a_log_line_and_does_not_roll()
    {
        if (Off) return;
        Use();
        var log = new List<string>();
        var s = World(Lich("UniqueKulemakHisVileIntrusion_1"));
        s.PassiveLog = log.Add;
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.Weapon1Row, 1);
        Assert.Empty(log);
        var command = Lich("UniqueKulemakHisGraveCommand_1") with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon2Row) };
        s = World(command);
        s.PassiveLog = log.Add;
        s.Handle(Convert.FromHexString("00FE0001"), 1);
        Assert.Equal(1, s.WeaponSet);
        Assert.Null(s.Worn[Poe2Equipment.Weapon2Row].Single().Item.InherentSkill);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id >> 22 == 0x205);
        Assert.Contains(log, l => l.Contains("UniqueKulemakHisGraveCommand_1", StringComparison.Ordinal) && l.Contains("refused", StringComparison.Ordinal));

        var seen = new HashSet<string>();
        for (int seed = 0; seed < 100; seed++)
        {
            var item = ItemWorldPoe2.Uniques.Create("The Unborn Lich", ItemWorldPoe2.Types, new Random(seed), 65)!;
            Assert.NotNull(item.InherentSkill);
            seen.UnionWith(item.Mods.Select(m => ItemWorldPoe2.ModSkills.Of(m.Hash)?.Mod).OfType<string>());
        }
        Assert.Equal(["UniqueKulemakHisFoulEmergence_1", "UniqueKulemakHisScatteringCalamity_1", "UniqueKulemakHisVileIntrusion_1", "UniqueKulemakHisWinnowingFlame_1"], seen.Order());
    }

    // The ledger (scripts/re/poe2/unique_ledger.py UNPLAYED) keeps the lines of these open.
    [Fact]
    public void Every_skill_a_unique_weapon_grants_plays_or_is_named_here()
    {
        if (Off) return;
        Use();
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(",", InstanceSessionPoe2.ItemSkillsUnseen));      // what no client has seen is only closed
        var refused = ItemWorldPoe2.Uniques.All.Where(u => ItemWorldPoe2.RowOf(ItemWorldPoe2.Types[u.Base]) is Poe2Equipment.Weapon1Row or Poe2Equipment.Offhand1Row)
            .SelectMany(u => u.Mods).Select(m => ItemWorldPoe2.ModSkills.Of(m.Hash)).OfType<Poe2ModSkills.Grant>()
            .Where(g => !g.Plays && !InstanceSessionPoe2.ItemSkills.All.Any(k => k.Effect == g.Effect) && g.Effect != "ReflectionPlayer").Select(g => g.Effect);
        const string Named = "AzmerianSwarm BatwingBrume BloodHarvestReservation CrossbowRequiemAmmo FangsOfAgnarDivide "
            + "GravenStakesAmmo HarbingerOfMadness KineticOverload LightlessStalker MetaCastLightningSpellOnHit "
            + "NightfallSoaringMidnight PerfectDraw RighteousDescent SanguineRevelry ShatteringSpite SiegeOfSands StarbornOnslaught "
            + "SummonSpiritOfNgamahu TasaliosCharge TearThroughReality TheStarsAnswer";
        string found = string.Join(" ", refused.Distinct().Select(e => e[..^"Player".Length]).Order(StringComparer.Ordinal));
        Assert.True(found == Named, found);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(62)]
    public void Sylvans_effigy_brings_its_wolf(int itemLevel)
    {
        if (Off) return;
        Use();
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        MonsterObjectPoe2.AllowNoDataExtras = true;     // the wolf has a Preload, written with the bosses on, as the server is played
        try
        {
            var s = World(Unique("Sylvan's Effigy", itemLevel, new SavedMod(ItemWorldPoe2.ModSkills.All.Single(g => g.Effect == "SummonAzmerianWolfPlayer").Hash, [1])));
            s.BonusSpirit = 1000;
            for (double t = 1; t < 8; t += 1 / 60.0) s.Tick(t);
            uint wolf = Assert.Single(s.MinionsOf(OnStaff));
            Assert.EndsWith("PackleaderWolfMinion", s.MinionVariety(wolf));
            // Its level is the granted skill's.
            int level = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "SummonAzmerianWolfPlayer").At(InstanceSessionPoe2.GrantedGemLevel(itemLevel))!.Combat!.MinionLevel;
            Assert.Equal(level, s.MinionLevel(wolf));
            ItemWorldPoe2.TakeOff(s, Poe2Equipment.Weapon1Row, 8);
            for (double t = 8; t < 10; t += 1 / 60.0) s.Tick(t);
            Assert.Empty(s.MinionsOf(OnStaff));
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = extras; }
    }

    [Fact]
    public void Only_the_weapon_set_in_use_grants()
    {
        if (Off) return;
        Use();
        var s = World(Lich("UniqueKulemakHisVileIntrusion_1") with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon2Row) });
        const uint OnSecond = 0x81400000;
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == OnSecond);
        s.Handle(Convert.FromHexString("00FE0001"), 1);
        Assert.True(Damage(s, OnSecond, 2) > 0);
        s.Handle(Convert.FromHexString("00FE0000"), 10);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == OnSecond);
    }

    // Manifold Master's third set: the client's codes for its hands are 7 and 8 (0x1422b8440).
    [Fact]
    public void A_weapon_of_the_third_set_grants_its_skill_while_that_set_is_in_use()
    {
        if (Off) return;
        Use();
        const uint OnThird = 0x81c00000;
        var s = ItemWorldPoe2.World([Lich("UniqueKulemakHisVileIntrusion_1") with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon3Row) }],
            CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200)), roll: 0.5, node: 50042);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == OnThird);
        s.Handle(Convert.FromHexString("00FE0002"), 1);
        Assert.Equal(2, s.WeaponSet);
        Assert.True(Damage(s, OnThird, 2) > 0);
        s.Handle(Convert.FromHexString("00FE0000"), 10);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == OnThird);
    }

    [Fact]
    public void Each_place_of_an_items_skill_has_an_id_and_a_bar_number_of_its_own()
    {
        var places = (byte[])typeof(InstanceSessionPoe2).GetField("ModSkillPlaces", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        Assert.Equal(places.Length, places.Select(InstanceSessionPoe2.ModSkillId).Distinct().Count());
        Assert.Equal(Poe2Equipment.Rows.Length * InstanceSessionPoe2.MaximumItemSkills, places.Length);
        Assert.All(places, p => Assert.Equal(InstanceSessionPoe2.ModSkillId(p), InstanceSessionPoe2.LoadedSkillId(InstanceSessionPoe2.SavedSkillId(InstanceSessionPoe2.ModSkillId(p)))));
    }

    [Fact]
    public void Its_skill_keeps_its_place_on_the_skill_bar()
    {
        if (Off) return;
        for (byte row = 1; row <= 15; row++)
            if (Poe2Equipment.Rows.Contains(row) && InstanceSessionPoe2.ModSkillId(row) is var id && id != 0x80000000)
            {
                uint saved = InstanceSessionPoe2.SavedSkillId(id);
                Assert.InRange(saved, 1u, 0xffffffu);
                Assert.Equal(id, InstanceSessionPoe2.LoadedSkillId(saved));
            }
    }

    [Fact]
    public void Supports_go_into_the_items_own_sockets_and_are_saved()
    {
        if (Off) return;
        Use();
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Effect.Id.StartsWith("SupportMagnifiedArea", StringComparison.Ordinal));
        var staff = Lich("UniqueKulemakHisVileIntrusion_1");
        var s = ItemWorldPoe2.World([staff, new SavedItem(1, 5, 0, support.Hash, 1, GemExperience: 1)], CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200)), roll: 0.5);
        double before = s.GemModifiers(OnStaff).RadiusMultiplier;
        s.Handle(Convert.FromHexString("002A0000000001" + s.MainInventory.Single(e => e.Item.TypeHash == support.Hash).Id.ToString("X8") + "000000"), 1);
        uint host = s.Worn[Poe2Equipment.Weapon1Row].Single().Id;
        Assert.NotEmpty(s.Handle(Convert.FromHexString("003900" + ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row).ToString("X8") + host.ToString("X8") + "00000000" + "007F7F"), 1));
        Assert.Null(s.Held);
        Assert.True(s.GemModifiers(OnStaff).RadiusMultiplier > before);
        Assert.Single(s.PlayerSkills.Single(k => k.Id == OnStaff).Supports!);
        var again = World(s.SavedItems.Single(i => i.Rarity == (byte)ItemRarity.Unique));
        Assert.Equal(s.GemModifiers(OnStaff).RadiusMultiplier, again.GemModifiers(OnStaff).RadiusMultiplier);
    }

    [Fact]
    public void A_craft_on_a_worn_item_brings_the_skill_and_takes_it_away()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var spark = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "SparkPlayer");
        // Every modifier grants Spark here: which one the orb rolls does not matter.
        Poe2ModSkills.Current = new([.. ItemWorldPoe2.Mods.Mods.DistinctBy(m => m.Hash).Select(m => new Poe2ModSkills.Grant(m.Id, m.Hash, spark.Hash, spark.Effect.Id) { Row = spark })], [(1, 2)]);
        var helm = ItemWorldPoe2.Plain("Helmet");
        uint Orb(string name) => ItemWorldPoe2.Types.Values.First(t => t.Name == name).Hash;
        var s = ItemWorldPoe2.World([new SavedItem(ItemWorldPoe2.Inventory(Poe2Equipment.HelmRow), 0, 0, helm.Hash, 1, ItemLevel: 50),
            new(1, 0, 0, Orb("Orb of Transmutation"), 1), new(1, 1, 0, Orb("Orb of Annulment"), 5)], CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200)), roll: 0);
        uint onHelm = InstanceSessionPoe2.ModSkillId(Poe2Equipment.HelmRow);
        void On(string orb, double at) => s.Handle(Convert.FromHexString("008F0000000001" + s.MainInventory.Single(e => e.Item.TypeHash == Orb(orb)).Id.ToString("X8")
            + ItemWorldPoe2.Inventory(Poe2Equipment.HelmRow).ToString("X8") + s.Worn[Poe2Equipment.HelmRow].Single().Id.ToString("X8")), at);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == onHelm);
        On("Orb of Transmutation", 1);
        Assert.NotEmpty(s.Worn[Poe2Equipment.HelmRow].Single().Item.Mods);
        Assert.Contains(s.PlayerSkills, k => k.Id == onHelm);
        for (int k = 0; k < 2 && s.Worn[Poe2Equipment.HelmRow].Single().Item.Mods.Any(m => m.Section == ModSection.Explicit); k++) On("Orb of Annulment", 2 + k);
        Assert.DoesNotContain(s.Worn[Poe2Equipment.HelmRow].Single().Item.Mods, m => m.Section == ModSection.Explicit);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == onHelm);
    }

    // ---- Several skills on one item ----

    // Two of the lich's own modifiers on one staff: no item rolls both, but the client's list and ids are the same for The Thaumic Draw's two.
    static SavedItem TwoSkills => Unique("The Unborn Lich", 65, ItemWorldPoe2.With((LichDamage, 0)), ItemWorldPoe2.Mod("UniqueKulemakHisVileIntrusion_1"),
        ItemWorldPoe2.Mod("UniqueKulemakHisFoulEmergence_1"));
    const uint SecondOnStaff = OnStaff | 1 << 16;   // the number of the nested skill (client 0x1422d216b)

    static string Effect(InstanceSessionPoe2 s, int number) =>
        PresetWorldPoe2.Gems.FindHash(s.Worn[Poe2Equipment.Weapon1Row].Single().Item.InherentSkills[number].TypeHash)!.Effect.Id;

    [Fact]
    public void An_item_grants_the_skill_of_each_modifier()
    {
        if (Off) return;
        Use();
        bool several = Poe2ModSkills.Several;
        try
        {
            Poe2ModSkills.Several = true;
            var s = World(TwoSkills);
            Assert.Equal(("VileDisruptionPlayer", "HisFoulEmergencePlayer"), (Effect(s, 0), Effect(s, 1)));
            Assert.Equal(2, s.Worn[Poe2Equipment.Weapon1Row].Single().Item.InherentSkills.Count);
            Assert.Equal([OnStaff, SecondOnStaff], s.PlayerSkills.Select(k => k.Id).Where(k => k >> 22 == OnStaff >> 22).Order());
            // Each plays as it does alone.
            Assert.Equal(Damage(World(Lich("UniqueKulemakHisVileIntrusion_1")), OnStaff), Damage(s, OnStaff));
            int alone = Damage(World(Lich("UniqueKulemakHisFoulEmergence_1")), OnStaff);
            Assert.True(alone > 0);
            Assert.Equal(alone, Damage(World(TwoSkills), SecondOnStaff));
            // The saved skill bar tells them apart.
            Assert.Equal(SecondOnStaff, InstanceSessionPoe2.LoadedSkillId(InstanceSessionPoe2.SavedSkillId(SecondOnStaff)));
            Assert.NotEqual(InstanceSessionPoe2.SavedSkillId(OnStaff), InstanceSessionPoe2.SavedSkillId(SecondOnStaff));
            ItemWorldPoe2.TakeOff(s, Poe2Equipment.Weapon1Row, 10);
            Assert.DoesNotContain(s.PlayerSkills, k => k.Id >> 22 == OnStaff >> 22);

            // The Mods component counts both and carries both, one after the other.
            var item = World(TwoSkills).Worn[Poe2Equipment.Weapon1Row].Single().Item;
            string both = Convert.ToHexString([2, .. item.InherentSkills[0].Payload(), .. item.InherentSkills[1].Payload(), 0]);
            Assert.Contains(both, Convert.ToHexString(item.Payload()), StringComparison.Ordinal);
        }
        finally { Poe2ModSkills.Several = several; }
    }

    [Fact]
    public void Each_skill_of_an_item_keeps_its_level_and_supports()
    {
        if (Off) return;
        Use();
        bool several = Poe2ModSkills.Several;
        try
        {
            Poe2ModSkills.Several = true;
            var support = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Effect.Id.StartsWith("SupportMagnifiedArea", StringComparison.Ordinal));
            var second = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "HisFoulEmergencePlayer");
            var s = ItemWorldPoe2.World([TwoSkills with { Craft = new(InherentExperience: new Dictionary<int, int> { [1] = second.ItemExperience(20) }) },
                new SavedItem(1, 5, 0, support.Hash, 1, GemExperience: 1)], CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200)), roll: 0.5);
            void Check(InstanceSessionPoe2 at)
            {
                var own = at.Worn[Poe2Equipment.Weapon1Row].Single().Item.InherentSkills;
                Assert.Equal((InstanceSessionPoe2.GrantedGemLevel(65), 20), (PresetWorldPoe2.Gems.FindHash(own[0].TypeHash)!.ItemLevel(own[0].GemExperience), second.ItemLevel(own[1].GemExperience)));
                Assert.Equal(second.At(20)!.EffectsPerLevelRow, at.PlayerSkills.Single(k => k.Id == SecondOnStaff).EffectsPerLevelRow);
            }
            Check(s);
            s.Handle(Convert.FromHexString("002A0000000001" + s.MainInventory.Single(e => e.Item.TypeHash == support.Hash).Id.ToString("X8") + "000000"), 1);
            string host = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row).ToString("X8") + s.Worn[Poe2Equipment.Weapon1Row].Single().Id.ToString("X8") + "00000000";
            Assert.Empty(s.Handle(Convert.FromHexString("003900" + host + "027F7F"), 1));     // it has no third skill
            Assert.NotEmpty(s.Handle(Convert.FromHexString("003900" + host + "017F7F"), 1));
            Assert.Null(s.Held);
            var again = World(System.Text.Json.JsonSerializer.Deserialize<SavedItem[]>(System.Text.Json.JsonSerializer.Serialize(s.SavedItems))!.Single(i => i.Rarity == (byte)ItemRarity.Unique));
            foreach (var at in new[] { s, again })
            {
                Check(at);
                Assert.Null(at.PlayerSkills.Single(k => k.Id == OnStaff).Supports);
                Assert.Single(at.PlayerSkills.Single(k => k.Id == SecondOnStaff).Supports!);
            }
        }
        finally { Poe2ModSkills.Several = several; }
    }

    // GrantedSkillSocketNumbers: 2 sockets, 3 at level 10, 4 at 15, 5 at 20, of the gem's own level.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(9, 2)]
    [InlineData(10, 3)]
    [InlineData(14, 3)]
    [InlineData(15, 4)]
    [InlineData(19, 4)]
    [InlineData(20, 5)]
    public void A_granted_skill_has_the_sockets_of_its_level(int level, int sockets)
    {
        if (Off) return;
        Use();
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "VileDisruptionPlayer");
        var s = World(Lich("UniqueKulemakHisVileIntrusion_1") with { Craft = new(InherentExperience: new Dictionary<int, int> { [0] = gem.ItemExperience(level) }) });
        Assert.Equal(sockets, s.Worn[Poe2Equipment.Weapon1Row].Single().Item.InherentSkills.Single().Sockets.Count);
    }

    // A support in the fifth socket of a skill that has fewer now: saved and loaded, it stays, does nothing, and can be taken out.
    [Fact]
    public void A_support_whose_socket_is_gone_stays_without_effect_and_comes_out()
    {
        if (Off) return;
        Use();
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Effect.Id.StartsWith("SupportMagnifiedArea", StringComparison.Ordinal));
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "VileDisruptionPlayer");
        SavedItem At(int level) => Lich("UniqueKulemakHisVileIntrusion_1") with { Craft = new(InherentExperience: new Dictionary<int, int> { [0] = gem.ItemExperience(level) },
            InherentSupports: new Dictionary<int, SavedItem> { [4] = new(0, 0, 0, support.Hash, 1, GemExperience: 1) }) };
        static SavedItem Again(InstanceSessionPoe2 s) => System.Text.Json.JsonSerializer.Deserialize<SavedItem[]>(System.Text.Json.JsonSerializer.Serialize(s.SavedItems))!.Single(i => i.Rarity == (byte)ItemRarity.Unique);
        static IReadOnlyList<ItemSocket> Sockets(InstanceSessionPoe2 s) => s.Worn[Poe2Equipment.Weapon1Row].Single().Item.InherentSkills.Single().Sockets;
        string Click(InstanceSessionPoe2 s, string id, string tail) => id + ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row).ToString("X8")
            + s.Worn[Poe2Equipment.Weapon1Row].Single().Id.ToString("X8") + "00000004" + tail;
        double without = World(Lich("UniqueKulemakHisVileIntrusion_1")).GemModifiers(OnStaff).RadiusMultiplier;

        var whole = World(Again(World(At(20))));
        Assert.Equal(5, Sockets(whole).Count);
        Assert.True(whole.GemModifiers(OnStaff).RadiusMultiplier > without);

        var s = World(Again(World(At(10))));
        Assert.Equal((5, support.Hash), (Sockets(s).Count, Sockets(s)[4].Gem!.TypeHash));
        Assert.Equal(without, s.GemModifiers(OnStaff).RadiusMultiplier);
        Assert.Null(s.PlayerSkills.Single(k => k.Id == OnStaff).Supports);
        // The level comes back, and with it the support's effect.
        Assert.Equal(whole.GemModifiers(OnStaff).RadiusMultiplier, World(At(20)).GemModifiers(OnStaff).RadiusMultiplier);

        Assert.NotEmpty(s.Handle(Convert.FromHexString(Click(s, "003800", "00007F7F")), 1));
        Assert.Equal(support.Hash, s.Held!.Item.TypeHash);
        Assert.Equal(3, Sockets(s).Count);
        // It does not go back in.
        Assert.Empty(s.Handle(Convert.FromHexString(Click(s, "003900", "007F7F")), 2));
        Assert.Equal(support.Hash, s.Held!.Item.TypeHash);
    }

    [Fact]
    public void A_perfect_flux_works_unless_the_switch_says_0() =>
        Assert.Equal(Environment.GetEnvironmentVariable("Game_POE2_PERFECT_FLUX") != "0", Poe2Crafting.PerfectFluxEnabled);

    // "Upgrades the Skills on an item to Level 20" (client 0x142150a60).
    [Fact]
    public void A_perfect_flux_raises_every_skill_of_the_item_to_twenty()
    {
        if (Off) return;
        Use();
        var (several, flux) = (Poe2ModSkills.Several, Poe2Crafting.PerfectFluxEnabled);
        try
        {
            Poe2ModSkills.Several = true;
            uint orb = ItemWorldPoe2.Types[Poe2Crafting.PerfectFlux].Hash;
            var support = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Effect.Id.StartsWith("SupportMagnifiedArea", StringComparison.Ordinal));
            InstanceSessionPoe2 With(SavedItem staff) => ItemWorldPoe2.World([staff, new SavedItem(1, 0, 0, orb, 2), new SavedItem(1, 5, 0, support.Hash, 1, GemExperience: 1)],
                CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200)), roll: 0.5);
            IReadOnlyList<byte[]> Flux(InstanceSessionPoe2 s) => s.Handle(Convert.FromHexString("008F0000000001" + s.MainInventory.Single(e => e.Item.TypeHash == orb).Id.ToString("X8")
                + ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row).ToString("X8") + s.Worn[Poe2Equipment.Weapon1Row].Single().Id.ToString("X8")), 1);
            (int, int)[] Skills(InstanceSessionPoe2 s) => [.. s.Worn[Poe2Equipment.Weapon1Row].Single().Item.InherentSkills
                .Select(k => (PresetWorldPoe2.Gems.FindHash(k.TypeHash)!.ItemLevel(k.GemExperience), k.Sockets.Count))];

            Poe2Crafting.PerfectFluxEnabled = false;
            var s = With(TwoSkills);
            Assert.Empty(Flux(s));
            Assert.Equal([(15, 4), (15, 4)], Skills(s));

            Poe2Crafting.PerfectFluxEnabled = true;
            Assert.NotEmpty(Flux(s));
            Assert.Equal([(20, 5), (20, 5)], Skills(s));
            Assert.Equal(1, s.MainInventory.Single(e => e.Item.TypeHash == orb).Item.StackSize);
            var second = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "HisFoulEmergencePlayer");
            Assert.Equal(second.At(20)!.EffectsPerLevelRow, s.PlayerSkills.Single(k => k.Id == SecondOnStaff).EffectsPerLevelRow);
            // Every skill is at the level: nothing left to do, nothing spent.
            Assert.Empty(Flux(s));
            Assert.Equal(1, s.MainInventory.Single(e => e.Item.TypeHash == orb).Item.StackSize);

            // The fifth socket holds a support, and both come back from the save.
            s.Handle(Convert.FromHexString("002A0000000001" + s.MainInventory.Single(e => e.Item.TypeHash == support.Hash).Id.ToString("X8") + "000000"), 2);
            Assert.NotEmpty(s.Handle(Convert.FromHexString("003900" + ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row).ToString("X8")
                + s.Worn[Poe2Equipment.Weapon1Row].Single().Id.ToString("X8") + "00000004" + "017F7F"), 2));
            var again = World(System.Text.Json.JsonSerializer.Deserialize<SavedItem[]>(System.Text.Json.JsonSerializer.Serialize(s.SavedItems))!.Single(i => i.Rarity == (byte)ItemRarity.Unique));
            Assert.Equal([(20, 5), (20, 5)], Skills(again));
            Assert.Single(again.PlayerSkills.Single(k => k.Id == SecondOnStaff).Supports!);

            // Not an item without a skill; a corrupted one it takes, as the client does.
            Assert.Empty(Flux(With(Unique("The Unborn Lich", 65, ItemWorldPoe2.With((LichDamage, 0))))));
            var corrupted = With(TwoSkills with { Craft = new(Corrupted: true) });
            Assert.NotEmpty(Flux(corrupted));
            Assert.Equal([(20, 5), (20, 5)], Skills(corrupted));
        }
        finally { (Poe2ModSkills.Several, Poe2Crafting.PerfectFluxEnabled) = (several, flux); }
    }

    [Fact]
    public void Without_the_switch_an_item_grants_only_its_first_skill()
    {
        if (Off) return;
        Use();
        bool several = Poe2ModSkills.Several;
        try
        {
            Poe2ModSkills.Several = false;
            var log = new List<string>();
            var s = World(TwoSkills with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon2Row) });
            s.PassiveLog = log.Add;
            s.Handle(Convert.FromHexString("00FE0001"), 1);
            var item = s.Worn[Poe2Equipment.Weapon2Row].Single().Item;
            Assert.Single(item.InherentSkills);
            Assert.Contains(Convert.ToHexString([1, .. item.InherentSkills[0].Payload(), 0]), Convert.ToHexString(item.Payload()), StringComparison.Ordinal);
            Assert.Contains(log, l => l.Contains("UniqueKulemakHisFoulEmergence_1", StringComparison.Ordinal) && l.Contains("Game_POE2_SEVERAL_ITEM_SKILLS", StringComparison.Ordinal));
        }
        finally { Poe2ModSkills.Several = several; }
    }

    // What the real client has been seen with on one item goes without the switch, every other pair of the uniques stays behind it.
    [Fact]
    public void Without_the_switch_the_quiver_the_client_has_seen_carries_both_its_skills()
    {
        if (Off) return;
        Use();
        bool several = Poe2ModSkills.Several;
        try
        {
            string Carried(Poe2Uniques.Unique u, bool all)
            {
                Poe2ModSkills.Several = all;
                var item = new Item(1, ["Mods"], 1) { Mods = [.. u.Mods.Select(m => new ItemMod(ModSection.Explicit, m.Hash, [1]))] };
                return string.Join(' ', ItemWorldPoe2.ModSkills.Nest(item, ItemWorldPoe2.Types).InherentSkills.Select(k => PresetWorldPoe2.Gems.FindHash(k.TypeHash)!.Effect.Id));
            }
            foreach (string untried in new[] { "", "all" })
            {
                InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(untried);
                var two = ItemWorldPoe2.Uniques.All.Where(u => Carried(u, false).Contains(' ')).Select(u => u.Name);
                Assert.Equal("The Thaumic Draw", Assert.Single(two));
                Assert.Equal("ArchmagePlayer ManaTempestPlayer", Carried(ItemWorldPoe2.Uniques.ByName("The Thaumic Draw")!, false));
            }
            // With both switches there are more of them.
            Assert.Contains(' ', Carried(ItemWorldPoe2.Uniques.ByName("The Coming Calamity")!, true));
        }
        finally { Poe2ModSkills.Several = several; }
    }

    // ---- The generated data ----

    /// <summary>uniques.json from before the generator kept the modifiers that only grant a skill has none on this dagger (GameDataIsCurrentPoe2Tests).</summary>
    public static bool HasGrantsOfUniques => !ItemWorldPoe2.Ready || ItemWorldPoe2.Uniques.ByName("Belmund's Bane")!.Mods.Any(m => m.Id == "UniqueBatwingBrumeSkill1");

    [Theory]
    [InlineData("Guiding Palm of the Heart", "PurityOfFirePlayer")]
    [InlineData("Guiding Palm of the Eye", "PurityOfIcePlayer")]
    [InlineData("Guiding Palm of the Mind", "PurityOfLightningPlayer")]
    [InlineData("Palm of the Dreamer", "ImpurityPlayer")]
    public void Each_shrine_sceptre_grants_its_own_aura(string name, string effect)
    {
        if (Off) return;
        Assert.Equal(effect, ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.ByName(name)!.Base].Grants!.Id);
    }

    // ---- Pinnacle of Power ----

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Pinnacle_of_power_turns_power_charges_into_elemental_damage(int charges)
    {
        if (Off) return;
        Use();
        var grant = ItemWorldPoe2.Uniques.ByName("Adonia's Ego")!.Mods.First(m => m.Id == "UniqueGrantsElementalPowerSkill");
        var item = Unique("Adonia's Ego", 65, new SavedMod(grant.Hash, [.. grant.Stats.Select(x => x.Max)]));
        var gems = new[] { new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "SparkPlayer").Hash, 10, 0) };
        var s = ItemWorldPoe2.World([item], CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200)), gems, roll: 0.5);
        s.DebuffRandom = new ItemWorldPoe2.Always(0.5);
        double Elemental(double at) => s.CombatStats(at).GetValueOrDefault("elemental_power_elemental_damage_+%_final");
        int plain = Damage(s, InstanceGemsPoe2.GemSkillId(0));
        if (charges > 0) s.GainCharges(ChargeTypePoe2.Power, charges, 9);
        s.Handle(PresetWorldPoe2.UseOn(OnStaff, s.MonsterId(0), 215, 200), 10);
        s.Handle(Convert.FromHexString("01AC00"), 10.01);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 10.02));
        Assert.Equal((15 * charges, 15.0 * charges), (s.PinnacleOfPower(10.02), Elemental(10.02)));
        Assert.Equal(plain * (1 + 0.15 * charges), Damage(s, InstanceGemsPoe2.GemSkillId(0), 11), 1.01 + charges);
        s.Tick(21.9);
        Assert.Equal(15 * charges, s.PinnacleOfPower(21.9));
        s.Tick(22.1);
        Assert.Equal((0, 0.0), (s.PinnacleOfPower(22.1), Elemental(22.1)));
        Assert.Equal(plain, Damage(s, InstanceGemsPoe2.GemSkillId(0), 23));
    }

    // An amulet that got its Unleash while the switch was open, as from a save: used with the switch off it starts nothing.
    [Fact]
    public void An_untried_skill_an_item_already_carries_is_refused()
    {
        if (Off) return;
        Use();
        var before = InstanceSessionPoe2.UntriedDefault;
        try
        {
            InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("UnleashPlayer");
            var type = ItemWorldPoe2.Plain("Amulet");
            uint id = InstanceSessionPoe2.ModSkillId(Poe2Equipment.AmuletRow);
            foreach (bool open in new[] { true, false })
            {
                var s = World(ItemWorldPoe2.Item(type, [ItemWorldPoe2.Mod("ConquerorsAmuletUnleash1")]) with { ItemLevel = 65, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) });
                Assert.Contains(s.PlayerSkills, k => k.Id == id);
                (s.RefusesClientEnders, s.Untried) = (true, InstanceSessionPoe2.UntriedFrom(open ? "UnleashPlayer" : ""));
                Assert.Equal(open, s.Handle(PresetWorldPoe2.UseAt(id, 3, 0), 1).Any(m => m is [0x01, 0xc8, ..]));
            }
        }
        finally { InstanceSessionPoe2.UntriedDefault = before; }
    }
}
