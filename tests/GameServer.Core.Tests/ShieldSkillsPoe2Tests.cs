using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class ShieldSkillsPoe2Tests
{
    const uint Grant = Poe2StartingSkills.OffHandGrantedSkillId, Slot = InstanceGemsPoe2.FirstGemSkillId;
    const byte Off = Poe2Equipment.Offhand1Row;
    static readonly Poe2Classes.Row Warrior = Poe2Classes.Of(CharacterClass.Warrior);
    static readonly Poe2Items.ItemType Tower = new("Metadata/Items/Armours/Shields/Tower", 1, "Tower", 10,
        2, 3, 1, 100, ["Base", "Mods", "Armour", "Sockets"], ItemClass: 26, Stance: 9, Wieldable: 12,
        ClassName: "TowerShield", Armour: new(30, 0, 0), Implicits: [new("ShieldImplicitDisplayRaiseShield1", 50721, [])]);
    static readonly Poe2Items.ItemType Buckler = Tower with
    {
        Id = "Metadata/Items/Armours/Shields/Buckler", Hash = 11, ClassName = "Buckler", ItemClass = 94,
        Stance = 15, Wieldable = 21, Armour = new(0, 30, 0), Implicits = [new("BucklerImplicitDisplayParry1", 26869, [])],
    };
    static readonly string[] ParryTypes = ["Attack", "Channel", "ShieldSkill", "Melee", "ActiveBlock", "AppliesParried"];
    static readonly Poe2Gems.Gem Parry = new("Metadata/Items/Gem/SkillGemParry", 4868, "Parry", 2996355574, 1, 1, 4,
        Poe2Gems.SkillKind, 1, 0, 0, 0, new(474, "ParryPlayer", 20, "parry", "Parry", Types: ParryTypes,
            Sets: [new("ParryPlayer", ["base_skill_applies_parry"], new Dictionary<string, int>())]),
        [new(1, 16356, [21049, 21089], new(0, 0, [new(-3500, 0)]))], SkillTypes: ParryTypes, Weapons: [21, 28]);

    static Poe2Gems.Gem Skill(string effect, string[] types, int[] weapons, Poe2Gems.LevelSet? values = null)
    {
        var hit = types.Contains("Projectile") ? new Poe2Gems.Hit(0, 0, 1, Flags: Poe2Gems.HitFlags.Projectile)
            : new Poe2Gems.Hit(0, 24, Flags: Poe2Gems.HitFlags.Area);
        return new("Metadata/Items/Gems/Test", 41, effect, 41, 41, 41, 1, Poe2Gems.SkillKind, 1, 0, 0, 0,
            new(41, effect, 41, effect, effect, Types: types,
                Sets: [new(effect, ["replace_off_hand_unarmed_attack_stats_with_shield_wieldable_type"], new Dictionary<string, int>())]),
            [new(1, 100, [101],
                new(0, 0, [hit], Mana: 3, Sets: values is null ? null : [values]))], SkillTypes: types, Weapons: weapons);
    }

    static InstanceSessionPoe2 World(Poe2Items.ItemType? off, Poe2Gems.Gem? skill = null, int contact = 0, int zombieX = 205)
    {
        const string id = "Metadata/Monsters/Test/Zombie";
        int[] gems = skill == null ? [] : [Poe2Gems.Encode(skill.Row, 1, 0)];
        var table = new Poe2Gems(skill == null ? [Parry] : [Parry, skill], []);
        var hand = new InstanceGemsPoe2.Hand(Poe2StartingSkills.UnarmedStats(Warrior), 0);
        var sheet = Poe2CharacterStats.For(Warrior, 1);
        var player = new PlayerObjectPoe2(200, 200, (uint)sheet.MaximumLife, Mana: 40, ClassRow: Warrior.Index,
            Stats: sheet.Stats, Skills: [.. Poe2StartingSkills.For(Warrior), .. InstanceGemsPoe2.Skills(table, gems, hand)]);
        var zombie = new Poe2Monster(id, 1736, 2, new MonsterObjectPoe2(zombieX, 200, 1000, MonsterObjectPoe2.BaseComponents),
            contact == 0 ? null : new(id, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000,
                MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40),
            new(2, 1000, 10, 10, Accuracy: 0, Evasion: 0, Armour: 0), new(5, 5, 1000, 7, 21391, 26777, ContactMs: contact));
        var session = new InstanceSessionPoe2(player, monsters: [zombie], random: new Random(1), gems: gems, gemTable: table,
            itemTypes: off == null ? new Dictionary<string, Poe2Items.ItemType>() : new[] { off }.ToDictionary(t => t.Id),
            items: off == null ? [] : [new(Off + 1, 0, 0, off.Hash, 1)]) { CombatRules = contact > 0 };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        session.Tick(0);
        return session;
    }

    static byte[] Use(uint id) => Convert.FromHexString($"01A500{id:X8}0400FF000000000500000000");
    static bool Started(IEnumerable<byte[]> messages) =>
        messages.Any(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId);

    [Theory]
    [InlineData("ShieldChargePlayer")]
    [InlineData("ShieldThrowPlayer")]
    [InlineData("ResonatingShieldPlayer")]
    [InlineData("ShieldWallPlayer")]
    [InlineData("NightfallSoaringMidnightPlayer")]
    [InlineData("FortifyingCryPlayer")]
    public void The_active_off_hand_gates_the_skill_before_echo_or_payment(string effect)
    {
        var gem = effect switch
        {
            "ShieldChargePlayer" => Skill(effect, ["ShieldSkill", "Attack", "Travel", "Channel"], [12, 28, 29]),
            "ShieldThrowPlayer" => Skill(effect, ["ShieldSkill", "Attack", "Projectile"], [21, 28, 27]),
            "NightfallSoaringMidnightPlayer" => Skill(effect, ["ShieldSkill", "Attack", "Travel", "Projectile"], [12, 21, 28, 29, 27]),
            "FortifyingCryPlayer" => Skill(effect, ["ShieldSkill", "Warcry"], [12, 28, 29]),
            _ => Skill(effect, ["ShieldSkill", "Attack", "Area", "Melee"], [12, 28, 29]),
        };
        foreach (var off in new[] { Tower, Buckler, null })
        {
            var s = World(off, gem);
            bool allowed = off != null && gem.Weapons!.Contains(off.Wieldable!.Value);
            int mana = s.PlayerMana;
            Assert.Equal(allowed, Started(s.Handle(Use(Slot), .01)));
            Assert.Equal(allowed, s.PlayerMana < mana);
            Assert.Equal(Poe2StartingSkills.WeaponSetOneSource, Assert.Single(s.PlayerSkills, k => k.Id == Slot).Source);
            s.Handle([1, 0xac, 0], .02);
            for (double now = .05; now < 1.5; now += .05) s.Tick(now);
            Assert.Equal(allowed && effect != "FortifyingCryPlayer", s.MonsterLife(0) < 1000);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shield_hits_add_local_defences_in_complete_groups(bool evasion)
    {
        string suffix = evasion ? "_and_evasion_rating" : "";
        var stats = new Dictionary<string, int>
        {
            ["off_hand_minimum_added_physical_damage_per_15_shield_armour" + suffix] = 10,
            ["off_hand_maximum_added_physical_damage_per_15_shield_armour" + suffix] = 10,
        };
        var gem = Skill("ResonatingShieldPlayer", ["ShieldSkill", "Attack", "Area", "Melee"], [12],
            new(0, stats, new Dictionary<string, (int, int)>(), new Dictionary<string, int>()));
        int Damage(int armour, int dodge)
        {
            var s = World(Tower with { Armour = new(armour, dodge, 0) }, gem);
            Assert.True(Started(s.Handle(Use(Slot), .01)));
            s.Handle([1, 0xac, 0], .02);
            for (double now = .05; now < 1.5; now += .05) s.Tick(now);
            return 1000 - s.MonsterLife(0);
        }
        int baseline = Damage(14, 0);
        Assert.True(baseline > 0);
        Assert.Equal(baseline + 10, Damage(15, 0));
        Assert.Equal(baseline + (evasion ? 20 : 0), Damage(14, 16));
    }

    [Fact]
    public void Shield_throw_returns_to_the_player_and_cannot_double_hit()
    {
        var gem = Skill("ShieldThrowPlayer", ["ShieldSkill", "Attack", "Projectile"], [21]);
        gem = gem with
        {
            Effect = gem.Effect with { Sets = [new("ShieldThrowPlayer", ["projectiles_return", "always_pierce"], new Dictionary<string, int>())] },
            Levels = [new(1, 100, [101], new(0, 0, [new(0, 0, 1, Poe2Gems.PierceAll, Flags: Poe2Gems.HitFlags.Projectile)]))],
        };
        foreach (int x in new[] { 190, 212 })
        {
            var s = World(Buckler, gem, zombieX: x);
            s.ProjectileGeometry = true;
            Assert.True(Started(s.Handle(Use(Slot), .01)));
            s.Handle([1, 0xac, 0], .02);
            double time = .03;
            while (s.LastRelease == null && time < 1) { s.Tick(time); time += .01; }
            Assert.NotNull(s.LastRelease);
            s.Walk.Place(180, 200, time);
            for (; time < 2; time += .01) s.Tick(time);
            Assert.InRange(1000 - s.MonsterLife(0), Poe2StartingSkills.UnarmedMinimumDamage, Poe2StartingSkills.UnarmedMaximumDamage(Warrior));
        }
    }

    [Fact]
    public void Swapping_to_an_empty_set_removes_the_grant_and_disables_the_socketed_shield_skill()
    {
        var s = World(Buckler, Skill("ShieldThrowPlayer", ["ShieldSkill", "Attack", "Projectile"], [21]));
        Assert.Contains(s.PlayerSkills, k => k.Id == Grant);
        s.Handle(Convert.FromHexString("00FE0001"), .1);
        Assert.Equal(1, s.WeaponSet);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == Grant);
        int mana = s.PlayerMana;
        Assert.False(Started(s.Handle(Use(Slot), .2)));
        Assert.Equal(mana, s.PlayerMana);
        s.Handle(Convert.FromHexString("00FE0000"), .3);
        Assert.Equal(0, s.WeaponSet);
        Assert.Contains(s.PlayerSkills, k => k.Id == Grant);
        Assert.True(Started(s.Handle(Use(Slot), .4)));
    }

    [Fact]
    public void Parry_is_a_buckler_grant_and_stops_when_unequipped()
    {
        var s = World(Buckler, contact: 200);
        var grant = Assert.Single(s.PlayerSkills, k => k.Id == Grant);
        Assert.Equal(16356u, grant.EffectsPerLevelRow);
        Assert.Equal(Poe2StartingSkills.WeaponSetOneSource, grant.Source);
        var worn = s.Worn[Off].Single();
        if (Poe2Build.Is101)
        {
            Assert.Null(worn.Item.InherentSkill);
            string gem = Convert.ToHexString(new Item(2996355574, ["Base", "SkillGem", "Quality", "Sockets"], 44893).Payload());
            Assert.Contains("01" + gem + "00", Convert.ToHexString(worn.Item.Payload()));
            Assert.DoesNotContain(gem, Convert.ToHexString((worn.Item with { Identified = false }).Payload()));
            Assert.DoesNotContain(gem, Convert.ToHexString((worn.Item with { Mods = [new ItemMod(ModSection.Explicit, 26869, [])] }).Payload()));
        }
        Assert.True(Started(s.Handle(Use(Grant), .01)));
        s.Handle(Convert.FromHexString($"003900{Off+1:X8}{worn.Id:X8}00000000FF0000"), .05);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == Grant);
        for (double now = .06; now < .4; now += .02) s.Tick(now);
        Assert.False(s.HasBuff(s.MonsterId(0), "parried", .4));
        Assert.False(Started(s.Handle(Use(Grant), 1)));
        Assert.DoesNotContain(World(Buckler with { Implicits = null }).PlayerSkills, k => k.Id == Grant);
    }

    [Theory]
    [InlineData(200, true, true)]
    [InlineData(200, false, true)]
    [InlineData(600, false, false)]
    public void Tapping_or_holding_parry_only_catches_melee_in_the_initial_window(int contact, bool tap, bool parried)
    {
        var s = World(Buckler, contact: contact);
        int life = s.PlayerLife;
        Assert.True(Started(s.Handle(Use(Grant), .01)));
        if (tap) s.Handle([1, 0xac, 0], .015);
        for (double now = .02; now < .9; now += .02)
            Assert.False(Started(s.Tick(now).Where(m => m.Length > 6 && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId)));
        Assert.Equal(parried, s.HasBuff(s.MonsterId(0), "parried", .9));
        Assert.Equal(parried, s.PlayerLife == life);
    }
}
