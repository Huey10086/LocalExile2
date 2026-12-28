using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class JewelStatsPoe2Tests : SharedState
{
    static readonly Poe2Items.ItemType Blade = new("Metadata/Items/Weapons/TwoHandWeapons/TwoHandSwords/FourTwoHandSwordUnique3",
        2019, "Primordial Blade", 168880640, 2, 4, 90, 4959, ["Base", "LocalStats", "Mods", "Wieldable", "Weapon", "Sockets"],
        ItemClass: 15, Stance: 6, Weapon: new(64, 119, 800, 16, 700), Attack: new(280, 240), Wieldable: 8, ClassName: "Two Hand Sword",
        Implicits: [new("SwordImplicitBejewelledDummyStat1", 28411, [new("dummy_display_stat_bejewelled_base", 1, 1)])], RuneSockets: 2);

    static Poe2Items.ItemType Jewel(string suffix, uint hash) => new("Metadata/Items/Jewels/Jewel" + suffix, 1, suffix,
        hash, 1, 1, 20, 1, ["Base", "LocalStats", "Mods"], ItemClass: 42, ClassName: "Jewel");

    static readonly Poe2Items.ItemType Ruby = Jewel("Str", 11), Emerald = Jewel("Dex", 12), Sapphire = Jewel("Int", 13),
        Diamond = Jewel("Diamond", 14) with { Tags = ["strjewel", "dexjewel", "intjewel"] };

    static readonly Poe2Items.ItemType Rune = new("Metadata/Items/SoulCores/RuneFire", 1, "Desert Rune", 15, 1, 1, 10, 1,
        ["Base", "Stack", "SoulCore"], Socketable: new(15, "Rune", true, [
            new("Martial Weapon", [], [new("local_minimum_added_fire_damage", 7), new("local_maximum_added_fire_damage", 11)]),
            new("Armour", [], [new("base_fire_damage_resistance_%", 14)])]));

    static readonly Dictionary<uint, Poe2Items.ItemType> Types = new[] { Blade, Ruby, Emerald, Sapphire, Diamond, Rune }.ToDictionary(t => t.Hash);
    static readonly Poe2Uniques.Unique Echo = new("Echo of Kalandra", 2584912558, Blade.Id, 54589, "Sword", 90, null, "weapon", null, false,
    [
        new("Physical", 8337, [new("local_physical_damage_+%", 150, 150)]),
        new("Fire", 23962, [new("local_physical_damage_%_to_gain_as_fire_per_ruby_jewel", 10, 10)]),
        new("Cold", 23006, [new("local_physical_damage_%_to_gain_as_cold_per_sapphire_jewel", 10, 10)]),
        new("Lightning", 12774, [new("local_physical_damage_%_to_gain_as_lightning_per_emerald_jewel", 10, 10)]),
        new("Diamond", 19116, [new("local_physical_damage_%_to_gain_as_each_type_per_diamond_jewel", 10, 10)]),
        new("SwordSkill", 50460, [new("sword_skill_gem_level_+", 5, 10)]),
    ]);
    static readonly Poe2Uniques Uniques = new([Echo]);

    static Poe2ItemProperties.WeaponStats Damage(params Poe2Items.ItemType[] jewels)
    {
        var sword = Uniques.Create(Echo, Types.Values.ToDictionary(t => t.Id), new Random(1))!;
        sword = sword with { Sockets = [.. jewels.Select(t => new ItemSocket(SocketColour.White, Poe2Items.Create(t)))] };
        return Poe2ItemProperties.Weapon(sword, Blade, null, Uniques, Types)!;
    }

    [Fact]
    public void Extra_damage_tracks_the_socket_contents_and_the_weapon_roll()
    {
        var empty = Damage();
        Assert.Equal((160, 298), (empty.TotalMinimum, empty.TotalMaximum));
        var pair = Damage(Ruby, Emerald);
        Assert.Equal((16, 30, 16, 30), (pair.FireMinimum, pair.FireMaximum, pair.LightningMinimum, pair.LightningMaximum));
        Assert.Equal((192, 358), (pair.TotalMinimum, pair.TotalMaximum));
        var doubleCold = Damage(Sapphire, Sapphire);
        Assert.Equal((32, 60, 0, 0), (doubleCold.ColdMinimum, doubleCold.ColdMaximum, doubleCold.FireMaximum, doubleCold.LightningMaximum));
        Assert.Equal(empty, Damage(Rune));
        Assert.Equal(0, Poe2ItemProperties.MaxRuneSockets(Blade));
    }

    [Fact]
    public void Diamond_gains_each_type_once_from_the_original_physical_damage()
    {
        var pair = Damage(Diamond, Ruby);
        Assert.Equal((176, 32, 16, 16, 16), (pair.PhysicalMinimum, pair.FireMinimum, pair.ColdMinimum, pair.LightningMinimum, pair.ChaosMinimum));
    }

    [Fact]
    public void Ordinary_socketed_runes_get_the_effect_for_the_host_class()
    {
        var normal = Blade with { Implicits = null };
        var weapon = Poe2Items.Create(normal) with { Sockets = [new(SocketColour.White, Poe2Items.Create(Rune))] };
        var damage = Poe2ItemProperties.Weapon(weapon, normal, socketTypes: Types)!;
        Assert.Equal((7, 11), (damage.FireMinimum, damage.FireMaximum));
        var mixed = Rune with { Socketable = new(50, "SoulCore", true,
            [new("Martial Or Caster Weapon", [8, 14, 32], [new("curse_skill_gem_level_+", 1)])]) };
        Assert.Equal("curse_skill_gem_level_+", Assert.Single(Poe2ItemProperties.SocketedStats(mixed, normal)).Id);
        var helmet = new Poe2Items.ItemType("Helmet", 1, "Helmet", 3, 2, 2, 1, 1, ["Base", "Mods", "Armour", "Sockets"], ClassName: "Helmet");
        var armour = Poe2Items.Create(helmet) with { Sockets = weapon.Sockets };
        Assert.Equal(("base_fire_damage_resistance_%", 14), Assert.Single(Poe2ItemProperties.Stats(armour, helmet, null, null, Types)));
    }

    [Fact]
    public void Sword_levels_apply_to_supported_Perforate_only_while_worn_and_never_change_the_grant_or_save()
    {
        var before = Poe2Uniques.Current;
        try
        {
            Poe2Uniques.Current = Uniques;
            var sword = new SavedItem(3, 0, 0, Blade.Hash, 1, Rarity: (byte)ItemRarity.Unique, Name: [Echo.Word!.Value],
                Mods: [new(50460, [5])]);
            var perforate = new Poe2Gems.Gem("Perforate", 5359, "Perforate", 101, 1, 1, 1, Poe2Gems.SkillKind, 1, 0, 0, 0,
                new(1, "PerforatePlayer", 1, "perforate", "Perforate", Types: ["Attack", "Melee"]),
                [new(14, 20734, [26469, 26509], new(0, 0, [new(500, 0)], Mana: 18)),
                 new(19, 20739, [26474, 26514], new(0, 0, [new(3400, 0)], Mana: 27))], Weapons: [3, 8]);
            var general = perforate with { Id = "General", Name = "General", Hash = 102, Row = 6001, Weapons = [3, 5, 8] };
            var reflection = new Poe2Gems.Gem("Reflection", 5916, "Reflection", 1251456464, 1488, 2, 1, Poe2Gems.SkillKind, 1, 0, 0, 0,
                new(9957, "ReflectionPlayer", 3, "reflection", "Reflection", Minion: true, Types: ["Spell"]),
                [new(20, 29661, [60203]), new(25, 29666, [60208])], Weapons: [3, 8]);
            var support = new Poe2Gems.Gem("Support", 4100, "Support", 103, 4, 4, 1, Poe2Gems.SupportKind, 1, 0, 0, 0,
                new(4, "Support", 4, null, null), [new(1, 19917, [25133], new(0, 0, [], Support: new(CostMultiplier: 120)))]);
            var table = new Poe2Gems([perforate, general, reflection, support], []);
            int[] gems = [Poe2Gems.Encode(5359, 14, 0), Poe2Gems.Encode(6001, 14, 1), Poe2Gems.EncodeSupport(4100, 1, 0, 0)];
            var player = new PlayerObjectPoe2(200, 200, 58, Skills: InstanceGemsPoe2.Skills(table, gems));
            var session = new InstanceSessionPoe2(player, itemTypes: Types.Values.ToDictionary(t => t.Id), items: [sword],
                gemTable: table, gems: gems);
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            GrantedSkillPoe2 Gem(int slot) => session.PlayerSkills.Single(s => s.Id == InstanceGemsPoe2.GemSkillId(slot));
            int Cost() => Gem(0).Stats!.Single(s => s.Key == InstanceGemsPoe2.ManaCostStat).Value;
            Assert.Equal((20739u, 32), (Gem(0).EffectsPerLevelRow, Cost()));
            Assert.Equal(26514u, Assert.Single(Gem(0).AdditionalStatSetRows!));
            Assert.Equal(20734u, Gem(1).EffectsPerLevelRow);
            Assert.Equal(29661u, session.PlayerSkills.Single(s => s.Id == Poe2StartingSkills.WeaponGrantedSkillId).EffectsPerLevelRow);
            session.Handle([0, 0xfe, 0, 1], 1);
            Assert.Equal((20734u, 21), (Gem(0).EffectsPerLevelRow, Cost()));     // 18 × 1.2 = 21.6, cut
            session.Handle([0, 0xfe, 0, 0], 2);
            Assert.Equal((20739u, 32), (Gem(0).EffectsPerLevelRow, Cost()));
            Assert.Equal(gems, session.Gems);
        }
        finally { Poe2Uniques.Current = before; }
    }

    [Fact]
    public void Restored_jewels_reach_combat_and_attack_supports_preserve_the_damage_split()
    {
        var before = Poe2Uniques.Current;
        try
        {
            Poe2Uniques.Current = Uniques;
            var mods = new Poe2ModTable([new("Life", 41, "Life", "prefix", 1, 1, [], [new("base_maximum_life", 1, 30)], [])]);
            var jewel = new SavedItem(0, 0, 0, Ruby.Hash, 1, Rarity: (byte)ItemRarity.Magic, Mods: [new(41, [17])]);
            var sword = new SavedItem(3, 0, 0, Blade.Hash, 1, Rarity: (byte)ItemRarity.Unique, Name: [Echo.Word!.Value],
                Mods: [.. Echo.Mods.Select(m => new SavedMod(m.Hash, [m.Stats[0].Min]))],
                Craft: new(Sockets: [Ruby.Hash, Sapphire.Hash], Jewels: new Dictionary<int, SavedItem> { [0] = jewel }));
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58), mods: mods,
                itemTypes: Types.Values.ToDictionary(t => t.Id), items: [sword]);
            var skill = session.PlayerSkills.Single(s => s.Id == Poe2StartingSkills.WeaponAttackId);
            var stats = skill.Stats!.ToDictionary(s => s.Key, s => s.Value);
            var attack = AttackPoe2.Of(skill)!;
            Assert.Equal((192, 358), (attack.MinimumDamage, attack.MaximumDamage));
            Assert.Equal(160, stats[Poe2StartingSkills.MainHandMinimumPhysicalDamage]);
            Assert.Equal(16, stats[Poe2Build.Is100 ? 0x104u : 0x103u]);
            Assert.Equal(30, stats[Poe2Build.Is100 ? 0x101u : 0x100u]);
            Assert.Equal(17, session.CombatStats(0)["base_maximum_life"]);

            var support = new SkillModifiers { NoDamage = DamageTypeSet.Fire };
            support.Applied.Add(1);
            var supported = InstanceGemsPoe2.SupportedStats(skill.Stats, support)!.ToDictionary(s => s.Key, s => s.Value);
            Assert.Equal(0, supported[InstanceGemsPoe2.DamageKeys[DamageType.Fire].Min]);
            Assert.Equal(16, supported[InstanceGemsPoe2.DamageKeys[DamageType.Cold].Min]);
            Assert.Equal(176, supported[Poe2StartingSkills.MainHandMinimumTotalDamage]);
        }
        finally { Poe2Uniques.Current = before; }
    }

    [Fact]
    public void The_inactive_copy_of_a_sword_counts_only_after_the_swap()
    {
        var before = Poe2Uniques.Current;
        try
        {
            Poe2Uniques.Current = Uniques;
            SavedItem Sword(uint inventory, int physical, params Poe2Items.ItemType[] jewels) => new(inventory, 0, 0, Blade.Hash, 1, Rarity: (byte)ItemRarity.Unique, Name: [Echo.Word!.Value],
                Mods: [new(8337, [physical]), new(23962, [10]), new(23006, [10]), new(12774, [10]), new(19116, [10]), new(50460, [5])],
                Craft: jewels.Length == 0 ? null : new SavedCraft(Sockets: [.. jewels.Select(j => j.Hash)], Jewels: jewels.Select((j, i) => (i, new SavedItem(0, 0, 0, j.Hash, 1))).ToDictionary(x => x.i, x => x.Item2)));
            InstanceSessionPoe2 With(params SavedItem[] items)
            {
                var warrior = Poe2Classes.Of(CharacterClass.Warrior);
                var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, ClassRow: 6, Skills: Poe2StartingSkills.For(warrior, Blade)), itemTypes: Types.Values.ToDictionary(t => t.Id), items: items);
                s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
                return s;
            }
            string Attack(InstanceSessionPoe2 s) => string.Join('|', s.PlayerSkills.Where(k => k.Id == Poe2StartingSkills.WeaponAttackId || k.Id == Poe2StartingSkills.PunchId)
                .Select(k => string.Join(',', (k.Stats ?? []).Select(x => $"{x.Key:X}={x.Value}")))) + " # " + string.Join(',', s.Sheet.Stats.Order());
            var plain = Sword(3, 150);
            string alone = Attack(With(plain));
            foreach (var other in new[] { Sword(15, 100), Sword(15, 150, Ruby, Emerald) })
            {
                var session = With(plain, other);
                Assert.Equal(alone, Attack(session));
                session.Handle([0, 0xfe, 0, 1], 1);
                string second = Attack(With(other with { InventoryId = 3 }));
                Assert.NotEqual(alone, second);
                Assert.Equal(second, Attack(session));
                var again = With([.. session.SavedItems]);
                Assert.Equal(alone, Attack(again));
                again.Handle([0, 0xfe, 0, 1], 1);
                Assert.Equal(second, Attack(again));
            }
        }
        finally { Poe2Uniques.Current = before; }
    }

    [Theory]
    [InlineData(3, 14, 20734u, 18)]
    [InlineData(4, 18, 20738u, 25)]
    [InlineData(5, 18, 20738u, 25)]      // 19 has no row: the next lower one
    [InlineData(6, 20, 20740u, 29)]
    [InlineData(7, 20, 20740u, 29)]      // past the last row
    public void A_level_missing_from_the_table_takes_the_next_lower_row(int bonus, int level, uint row, int cost)
    {
        var before = Poe2Uniques.Current;
        try
        {
            Poe2Uniques.Current = Uniques;
            var sword = new SavedItem(3, 0, 0, Blade.Hash, 1, Rarity: (byte)ItemRarity.Unique, Name: [Echo.Word!.Value], Mods: [new(50460, [bonus])]);
            var perforate = new Poe2Gems.Gem("Perforate", 5359, "Perforate", 101, 1, 1, 1, Poe2Gems.SkillKind, 1, 0, 0, 0, new(1, "PerforatePlayer", 1, "perforate", "Perforate", Types: ["Attack", "Melee"]),
                [new(14, 20734, [26469], new(0, 0, [new(500, 0)], Mana: 18)), new(18, 20738, [26473], new(0, 0, [new(3000, 0)], Mana: 25)), new(20, 20740, [26475], new(0, 0, [new(3600, 0)], Mana: 29))], Weapons: [3, 8]);
            var support = new Poe2Gems.Gem("Support", 4100, "Support", 103, 4, 4, 1, Poe2Gems.SupportKind, 1, 0, 0, 0, new(4, "Support", 4, null, null), [new(1, 19917, [25133], new(0, 0, [], Support: new()))]);
            var table = new Poe2Gems([perforate, support], []);
            int[] gems = [Poe2Gems.Encode(5359, 14, 0), Poe2Gems.EncodeSupport(4100, 1, 0, 0)];
            Assert.Contains(perforate.Levels, l => l.GemLevel == level && l.EffectsPerLevelRow == row);
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Skills: InstanceGemsPoe2.Skills(table, gems)), itemTypes: Types.Values.ToDictionary(t => t.Id), items: [sword], gemTable: table, gems: gems);
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            void Shown(uint r, int mana)
            {
                var g = session.PlayerSkills.Single(k => k.Id == InstanceGemsPoe2.GemSkillId(0));
                Assert.Equal((r, 1), (g.EffectsPerLevelRow, g.Supports!.Count));
                Assert.InRange(g.Stats!.Single(x => x.Key == InstanceGemsPoe2.ManaCostStat).Value, mana, mana);
                Assert.Equal(gems, session.Gems);
            }
            Shown(row, cost);
            session.Handle([0, 0xfe, 0, 1], 1);
            Shown(20734, 18);
            session.Handle([0, 0xfe, 0, 0], 2);
            Shown(row, cost);
        }
        finally { Poe2Uniques.Current = before; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_uses_of_a_weapons_skill_come_back_while_the_weapon_is_away(bool away)
    {
        var before = Poe2Uniques.Current;
        try
        {
            Poe2Uniques.Current = Uniques;
            var reflection = new Poe2Gems.Gem("Reflection", 5916, "Reflection", 1251456464, 1488, 2, 1, Poe2Gems.SkillKind, 1, 0, 0, 0, new(9957, "ReflectionPlayer", 3, "reflection", "Reflection", CastMs: 500, Types: ["Spell"]),
                [new(20, 29661, [60203], new(0, 0, [new(0, 0)], 5, CooldownMs: 4000, Uses: 2))], Weapons: [3, 8]);
            uint id = Poe2StartingSkills.WeaponGrantedSkillId;
            var sword = new SavedItem(3, 0, 0, Blade.Hash, 1, Rarity: (byte)ItemRarity.Unique, Name: [Echo.Word!.Value], Mods: [new(50460, [5])]);
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 500), itemTypes: Types.Values.ToDictionary(t => t.Id), items: [sword], gemTable: new Poe2Gems([reflection], []), gems: []);
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            session.OverrideSkill("reflection", new SkillBehaviourPoe2((_, _) => []));
            bool Use(double t)
            {
                bool started = session.Handle(Convert.FromHexString("01A500" + id.ToString("X8") + "0400FF000000000A00000000"), t).Count > 0;
                session.Handle(InstanceCombatPoe2Tests.Release, t + 0.01);
                return started;
            }
            Assert.True(Use(0));
            if (away)
            {
                session.Handle([0, 0xfe, 0, 1], 1);
                Assert.DoesNotContain(session.PlayerSkills, k => k.Id == id);
                Assert.False(Use(1.5));
                session.Handle([0, 0xfe, 0, 0], 2);
            }
            Assert.Equal(4, session.CooldownEnds(id));
            Assert.Equal([true, false, true, false, false, true], new[] { 2.5, 3.5, 4.05, 5, 7.9, 8.05 }.Select(Use));
        }
        finally { Poe2Uniques.Current = before; }
    }
}
