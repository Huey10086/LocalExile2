using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class CasterWeaponGrantPoe2Tests : SharedState
{
    const uint Own = Poe2StartingSkills.WeaponGrantedSkillId;
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;

    static void Use()
    {
        Poe2GrantedSkillItems.Current = Poe2GrantedSkillItems.Load(ItemWorldPoe2.Types, PresetWorldPoe2.Gems);
        Poe2ModSkills.Current = ItemWorldPoe2.ModSkills;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
    }

    static SavedItem Held(string name, byte row, int level) => ItemWorldPoe2.Item(ItemWorldPoe2.Base(name))
        with { InventoryId = ItemWorldPoe2.Inventory(row), ItemLevel = (byte)level };

    static Session World(params SavedItem[] items) =>
        ItemWorldPoe2.World(items, CharacterClass.Witch, ItemWorldPoe2.Dummies(null, (215, 200)));

    static SavedItem Unique(string name, byte row)
    {
        var unique = ItemWorldPoe2.Uniques.ByName(name)!;
        var mods = unique.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]));
        return ItemWorldPoe2.Item(ItemWorldPoe2.Types[unique.Base], mods, unique: true, word: unique.Word)
            with { ItemLevel = 90, InventoryId = ItemWorldPoe2.Inventory(row) };
    }

    [Theory]
    [InlineData("Dusk Vigil", "UniqueDuskVigilTriggeredBlazingClusterPlayer")]
    [InlineData("Shattered Moon", "TriggeredBloodMoonCrystalPlayer")]
    [InlineData("Earthbound", "UniqueBreachLightningBoltPlayer")]
    [InlineData("Choir of the Storm", "UniqueBreachLightningBoltPlayer")]
    public void Trigger_only_spells_never_publish_unverified_actions_and_stop_when_unequipped(string name, string effect)
    {
        if (Off) return;
        Use();
        byte row = name == "Choir of the Storm" ? Poe2Equipment.AmuletRow : Poe2Equipment.Weapon1Row;
        int index = Array.FindIndex(Session.ItemSkills.All, skill => skill.Effect == effect);
        uint id = Session.ItemSkillId(index);
        foreach (bool visible in new[] { false, true })
        {
            Session.UntriedDefault = Session.UntriedFrom(visible ? effect : null);
            var session = World(Unique(name, row));
            Assert.Equal(visible, session.PlayerSkills.Any(s => s.Id == id));
            var sent = new List<byte[]>();
            var cast = Assert.IsType<SkillCastPoe2>(WornStats.Call(session, "TriggerItemSkill", index, 0, 1.0, sent));
            Assert.True(cast.Triggered);
            Assert.Equal(effect, cast.Effect!.Id);
            Assert.Equal(visible ? 1 : 0, sent.Count);
            ItemWorldPoe2.TakeOff(session, row, 3);
            Assert.Null(WornStats.Call(session, "TriggerItemSkill", index, 0, 10.0, sent));
            Assert.Equal(visible ? 1 : 0, sent.Count);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Grasp_of_undeath_raises_a_husk_at_the_wands_level_even_without_a_client_skill(bool hide)
    {
        if (Off) return;
        Use();
        Session.UntriedDefault = Session.UntriedFrom(hide ? "-RaiseHuskPlayer" : null);
        var item = Unique("Grasp of Undeath", Poe2Equipment.Weapon1Row) with { ItemLevel = 82 };
        var spell = PlayerStatBenchPoe2.GemOf("FireballPlayer");
        var sniper = PlayerStatBenchPoe2.GemOf("SummonSkeletalSnipersPlayer");
        var s = ItemWorldPoe2.World([item], CharacterClass.Witch, ItemWorldPoe2.Dummies(null, (215, 200)),
            [new SavedGem(spell.Hash, 1, 0), new SavedGem(sniper.Hash, 1, 1)]);
        int index = Array.FindIndex(Session.ItemSkills.All, skill => skill.Effect == "RaiseHuskPlayer");
        Assert.Equal(!hide, s.PlayerSkills.Any(k => k.Id == Session.ItemSkillId(index)));
        s.BonusSpirit = 1000;
        for (double t = 0.55; t < 0.98; t += 1 / 30.0) s.Tick(t);
        Assert.NotEmpty(s.MinionsOf(InstanceGemsPoe2.GemSkillId(1)));
        WornStats.Call(s, "SpellDrains", InstanceGemsPoe2.GemSkillId(0), 1.0);
        var ids = ((System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_minions")!).Cast<object>()
            .Select(m => (uint)m.GetType().GetField("Id")!.GetValue(m)!);
        var husk = Assert.Single(ids, id => s.MinionVariety(id) == Session.HuskVariety);
        var granted = PlayerStatBenchPoe2.GemOf("RaiseHuskPlayer");
        Assert.Equal(granted.At(Session.GrantedGemLevel(item.ItemLevel))!.Combat!.MinionLevel, s.MinionLevel(husk));
    }

    [Fact]
    public void The_whispering_ice_keeps_its_base_aura_and_separate_icestorm_grant_across_weapon_sets()
    {
        if (Off) return;
        Use();
        Session.UntriedDefault = Session.UntriedFrom(null);
        var s = World(Unique("The Whispering Ice", Poe2Equipment.Weapon1Row));
        uint storm = Session.ModSkillId(Poe2Equipment.Weapon1Row);
        s.BonusSpirit = 1000;
        Check(true, 1);
        s.Handle([0, 0xfe, 0, 1], 3);
        Check(false, 4);
        s.Handle([0, 0xfe, 0, 0], 6);
        Check(true, 7);

        void Check(bool holding, double now)
        {
            s.Tick(now);
            Assert.Equal(holding, (bool)WornStats.Call(s, "PersistentOn", "HeartOfIcePlayer")!);
            Assert.Equal(holding, s.PlayerSkills.Any(k => k.Id == storm));
            if (holding) Assert.Equal("IcestormPlayer", s.GemOf(storm)?.Gem.Effect.Id);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_auspex_only_exposes_its_companion_when_opened(bool opened)
    {
        if (Off) return;
        Use();
        const string effect = "SummonMistRavenPlayer";
        Session.UntriedDefault = Session.UntriedFrom(opened ? effect : null);
        MonsterObjectPoe2.AllowNoDataExtras = true;
        var s = World(Unique("The Auspex", Poe2Equipment.BodyArmourRow));
        uint raven = Session.ModSkillId(Poe2Equipment.BodyArmourRow);
        s.BonusSpirit = 1000;
        for (double t = 0.1; t < 2; t += 1 / 30.0) s.Tick(t);
        Assert.Equal(opened, s.PlayerSkills.Any(k => k.Id == raven));
        Assert.Equal(opened ? 1 : 0, s.MinionsOf(raven).Count);
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.BodyArmourRow, 3);
        s.Tick(4);
        Assert.Empty(s.MinionsOf(raven));
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == raven);
    }

    [Fact]
    public void Every_caster_weapon_card_covers_the_full_level_range_and_legacy_items()
    {
        if (Off) return;
        Use();
        var bases = ItemWorldPoe2.Types.Values.Where(t => t.Grants is not null && t.ClassName is "Wand" or "Staff" or "Sceptre").ToList();
        Assert.NotEmpty(bases);
        foreach (var type in bases)
        {
            var item = Poe2Items.Create(type);
            foreach (int level in Poe2Gems.RegularRequiredLevel.Append(100))
            {
                var current = item with { ItemLevel = (byte)level };
                var nested = Assert.Single(current.SentSkills);
                var gem = PresetWorldPoe2.Gems.FindHash(nested.TypeHash)!;
                Assert.Equal(type.Grants!.Id, gem.Effect.Id);
                int expected = Session.GrantedGemLevel(Math.Max(level, type.DropLevel));
                Assert.Equal(expected, gem.ItemLevel(nested.GemExperience));
                Assert.Equal(Poe2GrantedSkillItems.SupportSockets(expected), nested.Sockets.Count);
            }
        }
    }

    [Fact]
    public void Holyflame_explicit_grant_binds_to_the_bar_and_links_only_the_clicked_ally()
    {
        if (Off) return;
        Use();
        Session.UntriedDefault = Session.UntriedFrom("HolyflameLinkPlayer");
        var s = ItemWorldPoe2.World([Unique("The Hallowed Monarch", Poe2Equipment.HelmRow),
            Held("Rattling Sceptre", Poe2Equipment.Weapon1Row, 1)], CharacterClass.Witch,
            ItemWorldPoe2.Dummies(null, (320, 200)));
        uint skill = Session.ModSkillId(Poe2Equipment.HelmRow);
        Assert.Single(s.PlayerSkills, k => k.Id == skill);
        Assert.Equal("HolyflameLinkPlayer", s.GemOf(skill)?.Gem.Effect.Id);
        s.Handle(Convert.FromHexString($"005C0003{skill:X8}"), 0.05);
        Assert.Equal(skill, s.SkillBar[3]);
        for (double t = 0.1; t < 1; t += 1 / 30.0) s.Tick(t);
        var pair = s.MinionsOf(Own).Select(id => (Session.Minion)WornStats.Call(s, "FindMinion", id)!).ToArray();
        Assert.Equal(2, pair.Length);
        bool Linked(int n, double now) => (bool)WornStats.Call(s, "HolyLinked", pair[n], now)!;
        void Click(uint id, double now) => Assert.Single(s.Handle(PresetWorldPoe2.UseOn(skill, id, 200, 200), now));
        Click(s.MonsterId(0), 1);
        Assert.Empty(s.Handle(PresetWorldPoe2.UseAt(skill, 0, 1), 1.1));
        Click(pair[1].Id, 1.2);
        Click(pair[1].Id, 1.4); // duplicate cannot postpone the cast or create a second charge
        Assert.False(Linked(1, 2.1));
        s.Tick(2.3);
        Assert.True(Linked(1, 2.3));
        Assert.False(Linked(0, 2.3));
        int mana = s.PlayerMana;
        WornStats.Call(s, "HolyTick", 3.3, new List<byte[]>());
        Assert.Equal(3, mana - s.PlayerMana);
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.HelmRow, 4);
        Assert.False(Linked(1, 4));
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == skill);
    }

    [Fact]
    public void Holyflame_passes_actual_rare_hit_traits_to_one_ally_and_expires_them()
    {
        if (Off) return;
        Use();
        Session.UntriedDefault = Session.UntriedFrom(null);
        var table = Poe2MonsterRarity.Load(PresetWorldPoe2.Table("monster-mods.json"));
        string[] names = ["MonsterFreezeDamageIncrease1", "MonsterShockChanceIncrease1", "MonsterIgniteChanceIncrease1",
            "MonsterAdditionalProjectiles1", "MonsterAdditionalChains1", "MonsterLifeRegenerationRatePercentage1",
            "MonsterImpaleChance1", "MonsterCriticalStrikeChance1", "MonsterModReducedCritMulti1", "MonsterExtraEnergyShield1",
            "MonsterExtraArmour1", "MonsterExtraEvasion1", "MonsterImmuneToSlow1", "MonsterAreaOfEffect1", "MonsterProjectilesGainDamage1"];
        var mods = names.Select(name => table.Affixes.Single(a => a.Id == name)).ToArray();
        var rare = ItemWorldPoe2.Dummies(null, (320, 200)).Single();
        rare = rare with { Object = rare.Object with { Rarity = MonsterRarity.Rare },
            Rolled = new(MonsterRarity.Rare, [], [], new Dictionary<string, int>()) { Affixes = mods } };
        var s = ItemWorldPoe2.World([Unique("The Hallowed Monarch", Poe2Equipment.HelmRow),
            Held("Rattling Sceptre", Poe2Equipment.Weapon1Row, 1)], CharacterClass.Witch, [rare]);
        for (double t = 0.1; t < 1; t += 1 / 30.0) s.Tick(t);
        var pair = s.MinionsOf(Own).Select(id => (Session.Minion)WornStats.Call(s, "FindMinion", id)!).ToArray();
        foreach (var (m, at) in pair.Select((m, k) => (m, 1.0 + k * 1.2)))
        {
            WornStats.Call(s, "HolyCommand", m.Id.ToString(), at);
            s.Tick(at + 1.1);
        }
        WornStats.Call(s, "GainModsOfRare", 0, 3.5);
        int Value(Session.Minion m, double now, string key) => (int)WornStats.Call(s, "HolyRareStat", m, now, key)!;
        var chosen = Assert.Single(pair, m => Value(m, 4, "number_of_chains") == 2);
        foreach (var mod in mods)
            foreach (var stat in mod.Stats)
            {
                Assert.Equal(stat.Min, Value(chosen, 4, stat.Stat));
                Assert.Equal(0, Value(chosen, 63.5, stat.Stat));
            }
        int Shield(double now) => (int)WornStats.Call(s, "AllyMaximumShield", chosen, now)!;
        Assert.True(Shield(4) > Shield(63.5));
        int Far(double now, double cells) => (int)WornStats.Call(s, "HolyFarShot", chosen, now, cells)!;
        Assert.Equal(0, Far(4, 1));
        Assert.Equal(60, Far(4, 300));
        int terrain = Value(chosen, 4, "projectile_chain_from_terrain_chance_%");
        var shot = ProjectileContinuationPoe2.Fixed(pierces: 1, chains: Value(chosen, 4, "number_of_chains"));
        Assert.False(shot.TryChainFromTerrain(terrain, 50));
        Assert.True(shot.TryChainFromTerrain(terrain, 49));
        Assert.True(shot.Chained);
        Assert.Equal(1, shot.ChainsLeft);
        Assert.Equal(1, shot.PiercesLeft);
        Assert.False(ProjectileContinuationPoe2.Fixed().TryChainFromTerrain(terrain, 0));
        Assert.Equal(0, Far(63.5, 300));
        Assert.Equal(0.6, (double)WornStats.Call(s, "MinionIncreaseWithShot", chosen, 0, 4.0, Far(4, 300))!
            - (double)WornStats.Call(s, "MinionDamageIncreaseOn", chosen, 0, 4.0)!, 6);
        Assert.Equal(100, (int)WornStats.Call(s, "AllyAreaModifier", chosen, 4.0)!);
        Assert.Equal(0, (int)WornStats.Call(s, "AllyAreaModifier", chosen, 63.5)!);
        chosen.Ailments = new() { Chill = 0.3, ChillUntil = 65 };
        Assert.Equal(0.15, s.MinionAilments(chosen.Id, 4).Chill, 6);
        Assert.Equal(0.30, s.MinionAilments(chosen.Id, 63.5).Chill, 6);
        var hit = new DamagePoe2(1, 0, 0, 0, 0);
        WornStats.Call(s, "AllyAilments", chosen, 0, hit, hit, 4.0);
        Assert.Contains("chilled", s.BuffsOn(s.MonsterId(0)));
        Assert.Contains("shocked", s.BuffsOn(s.MonsterId(0)));
    }

    [Fact]
    public void Holyflame_only_affects_the_selected_warrior_then_one_rare_buff_expires_and_unequipping_ends_the_link()
    {
        if (Off) return;
        Use();
        Session.UntriedDefault = Session.UntriedFrom(null);
        var rare = ItemWorldPoe2.Dummies(null, (320, 200)).Single();
        Poe2MonsterRarity.Mod gain = new("AddedCold", 1, "Cold", true, 1, [],
            [("non_skill_base_all_damage_%_to_gain_as_cold", 30, 30)], [], false);
        rare = rare with { Object = rare.Object with { Rarity = MonsterRarity.Rare },
            Rolled = new(MonsterRarity.Rare, [], [], new Dictionary<string, int>()) { Affixes = [gain] } };
        var s = ItemWorldPoe2.World([Unique("The Hallowed Monarch", Poe2Equipment.HelmRow),
            Held("Rattling Sceptre", Poe2Equipment.Weapon1Row, 1)], CharacterClass.Witch, [rare]);
        for (double t = 0.1; t < 1; t += 1 / 30.0) s.Tick(t);
        var pair = s.MinionsOf(Own).Select(id => (Session.Minion)WornStats.Call(s, "FindMinion", id)!).ToList();
        Assert.Equal(2, pair.Count);
        void Chat(string arg, double now) => Assert.NotEmpty(s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId)
            .U8(0).WStr("/holyflame " + arg).U8(0).ToArray(), now));
        double Fire(int n, double now) => ((DamagePoe2)WornStats.Call(s, "HolyAttack", pair[n], now)!).Fire;
        double Cold(int n, double now) => ((DamagePoe2)WornStats.Call(s, "HolyRareDamage", pair[n], new DamagePoe2(100, 0, 0, 0, 0), now)!).Cold;
        double Taken(int n, double now) => (double)WornStats.Call(s, "MinionTakenMore", pair[n], now)!;
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == Session.ModSkillId(Poe2Equipment.HelmRow));
        Chat(pair[0].Id.ToString(), 1);
        Assert.Equal(0, Fire(0, 1.5));
        s.Tick(2.1);
        Assert.True(Fire(0, 2.1) > 0);
        Assert.Equal(0, Fire(1, 2.1));
        Assert.Equal(0.46, Taken(0, 2.1) / Taken(1, 2.1), 5);
        var mana = s.PlayerMana;
        WornStats.Call(s, "HolyTick", 3.1, new List<byte[]>());
        Assert.Equal(3, mana - s.PlayerMana);
        WornStats.Call(s, "GainModsOfRare", 0, 3.1);
        Assert.Equal(30, Cold(0, 63.0));
        Assert.Equal(0, Cold(1, 63.0));
        Assert.Equal(0, Cold(0, 63.2));
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.HelmRow, 4);
        Assert.Equal(0, Fire(0, 4.1));
        Assert.Equal(0, Cold(0, 4.1));
    }

    [Theory]
    [InlineData(1, 1, 2)]
    [InlineData(36, 10, 3)]
    [InlineData(64, 15, 4)]
    [InlineData(90, 20, 5)]
    public void Weapon_cards_and_offhand_warriors_follow_the_same_level_breakpoints(int itemLevel, int level, int slots)
    {
        if (Off) return;
        Use();
        var session = World(Held("Withered Wand", Poe2Equipment.Weapon1Row, itemLevel),
            Held("Rattling Sceptre", Poe2Equipment.Offhand1Row, itemLevel));
        Assert.Equal(level, session.WeaponSkillLevel);
        uint grant = Session.ModSkillId(Poe2Equipment.Offhand1Row);
        var record = Assert.Single(session.PlayerSkills, k => k.Id == grant);
        Assert.Equal((uint)ItemWorldPoe2.Base("Rattling Sceptre").Grants!.Levels.First(r => r[0] == level)[1], record.EffectsPerLevelRow);
        foreach (byte row in new byte[] { Poe2Equipment.Weapon1Row, Poe2Equipment.Offhand1Row })
        {
            var item = Assert.Single(session.Worn[row]).Item;
            var nested = Assert.Single(item.SentSkills);
            var gem = PresetWorldPoe2.Gems.FindHash(nested.TypeHash)!;
            Assert.Equal(level, gem.ItemLevel(nested.GemExperience));
            Assert.Equal(slots, nested.Sockets.Count);
            var prices = new Poe2GrantedSkillItems(ItemWorldPoe2.Types, PresetWorldPoe2.Gems,
                new Dictionary<(int, int), int> { [(gem.SkillGemsRow, level)] = 321 });
            Assert.Equal(321, prices.Price(item));
            Assert.Equal(321, prices.Price(item with { Identified = false }));      // as three such sales on the official server
        }
    }

    [Theory]
    [InlineData(36, 10, 20)]
    [InlineData(90, 20, 1)]
    public void A_supported_offhand_sceptre_uses_the_item_level_even_if_the_nested_level_is_stale(int itemLevel, int level, int stale)
    {
        if (Off) return;
        Use();
        const byte row = Poe2Equipment.Offhand1Row;
        uint id = Session.ModSkillId(row);
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Meat Shield I");
        var sceptre = Held("Rattling Sceptre", row, itemLevel) with
        {
            Craft = new SavedCraft(InherentSupports: new Dictionary<int, SavedItem>
                { [Poe2GrantedSkillItems.SupportSockets(level) - 1] = new(0, 0, 0, support.Hash, 1, GemExperience: support.ItemExperience(1)) }),
        };
        var s = World(Held("Withered Wand", Poe2Equipment.Weapon1Row, 1), sceptre);
        // Keep the saved support but simulate a nested gem left at another item's level.
        var entry = Assert.Single(s.Worn[row]);
        var nested = Assert.Single(entry.Item.InherentSkills);
        var gem = PresetWorldPoe2.Gems.FindHash(nested.TypeHash)!;
        s.Equipment[row].Keep(entry.Id, entry.Item with { InherentSkill = nested with { GemExperience = gem.ItemExperience(stale) } });
        Assert.Equal(level, s.GemOf(id)?.Level);
        s.Handle([0, 0xfe, 0, 1], 3);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == id);
        s.Handle([0, 0xfe, 0, 0], 6);
        Check(s);
        Check(World(s.SavedItems.ToArray()));

        void Check(Session session)
        {
            var skill = Assert.Single(session.PlayerSkills, k => k.Id == id);
            Assert.Equal(gem.At(level)!.EffectsPerLevelRow, skill.EffectsPerLevelRow);
            Assert.Equal(support.At(1)!.EffectsPerLevelRow, Assert.Single(skill.Supports!).EffectsPerLevelRow);
        }
    }

    [Theory]
    [InlineData("Withered Wand")]
    [InlineData("Ashen Staff")]
    public void A_fifth_support_stays_on_the_one_main_hand_skill_through_a_craft_swap_and_reload(string name)
    {
        if (Off) return;
        Use();
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Rapid Casting I");
        var weapon = Held(name, Poe2Equipment.Weapon1Row, 90) with
        {
            Craft = new SavedCraft(InherentSupports: new Dictionary<int, SavedItem>
                { [4] = new(0, 0, 0, support.Hash, 1, GemExperience: support.ItemExperience(1)) }),
        };
        var session = World(weapon);
        Check(session);
        session.Handle([0, 0xfe, 0, 1], 3);
        Assert.DoesNotContain(session.PlayerSkills, k => k.Id == Own);
        session.Handle([0, 0xfe, 0, 0], 6);
        Check(session);
        Check(World(session.SavedItems.ToArray()));

        void Check(Session s)
        {
            var weaponItem = Assert.Single(s.Weapon1).Item;
            var crafted = Poe2ModSkills.Current.Nest(weaponItem with { Quality = 10 }, ItemWorldPoe2.Types);
            Assert.Equal(support.Hash, Assert.Single(crafted.InherentSkills).Sockets[4].Gem!.TypeHash);
            Assert.DoesNotContain(s.PlayerSkills, k => k.Id == Session.ModSkillId(Poe2Equipment.Weapon1Row));
            var own = Assert.Single(s.PlayerSkills, k => k.Id == Own);
            Assert.Equal(support.At(1)!.EffectsPerLevelRow, Assert.Single(own.Supports!).EffectsPerLevelRow);
            Assert.Null(Poe2GrantedSkillItems.Current!.For(weaponItem)!.Sockets[4].Gem);
        }
    }
}
