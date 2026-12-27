using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed class PlayerGroundSpellTests
{
    private static Poe2Gems.Gem Field(string skill) => SpellsPoe2Tests.SpellGem(skill,
        ["Spell", "Area", "Duration"], 100, [new(skill, [], new()
        {
            ["active_skill_base_area_of_effect_radius"] = 30,
            ["base_skill_effect_duration"] = 4000,
            ["circle_of_power_max_stages"] = 4,
            ["base_circle_of_power_mana_%_spend_per_upgrade"] = 50,
            ["circle_of_power_spell_damage_+%_final_per_stage"] = 10,
            ["sacred_ground_armour_evasion_energy_shield_+%_final_per_stage"] = 20,
            ["sacred_ground_life_regeneration_for_allies_per_minute_per_stage"] = 600
        }, new())], mana: 0);

    private static void Cast(InstanceSessionPoe2 s, int slot, double at)
    {
        uint id = InstanceGemsPoe2.FirstGemSkillId + (uint)slot;
        s.Handle(Convert.FromHexString($"01A500{id:X8}0400FF000000000500000000"), at);
        s.Handle(InstanceCombatPoe2Tests.Release, at);
        for (int i = 1; i <= 10; i++) s.Tick(at + i * .05);
    }

    [Theory]
    [InlineData(8000, false, true)]
    [InlineData(8000, true, false)]
    [InlineData(8001, false, false)]
    public void A_staff_requires_an_exact_grant_and_must_stay_equipped_until_release(int statSet, bool swap, bool applies)
    {
        var field = Field("SacredGroundPlayer");
        var table = new Poe2Gems([field], []);
        var staff = new Poe2Items.ItemType("Metadata/Items/Weapons/TwoHandWeapons/Staves/FourStaff1", 2200, "Staff", 2,
            1, 4, 1, 0, ["Base"], ItemClass: 8, Wieldable: 2, StartingClasses: [1],
            Grants: new(28, field.Effect.Id, field.Name, 100, [[1, 7000, statSet, 0, 0]]));
        var player = new PlayerObjectPoe2(200, 200, 58, Mana: 48,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch), staff));
        var session = new InstanceSessionPoe2(player, weapon: staff, gemTable: table);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        double baseEvasion = session.PlayerEvasion(0);
        Assert.Null(session.WeaponSpell);
        session.Handle(Convert.FromHexString($"01A500{Poe2StartingSkills.WeaponGrantedSkillId:X8}0400FF000000000500000000"), .1);
        session.Handle(InstanceCombatPoe2Tests.Release, .1);
        if (swap) Assert.NotEmpty(session.Handle([0x00, 0xfe, 0x00, 1], .11));
        session.Tick(.5);
        Assert.Equal(baseEvasion * (applies ? 1.2 : 1), session.PlayerEvasion(.5), 5);
    }

    [Fact]
    public void Sigil_counts_paid_mana_and_only_amplifies_spells_in_the_active_window()
    {
        var sigil = Field("SigilOfPowerPlayer");
        var nova = SpellsPoe2Tests.SpellGem("IceNovaPlayer", ["Spell", "Area", "Nova", "Cold"], 150,
            [new("IceNovaPlayer", ["is_area_damage"], new() { ["active_skill_base_area_of_effect_radius"] = 32 },
            new() { ["spell_minimum_base_cold_damage"] = 100, ["spell_maximum_base_cold_damage"] = 100 })], mana: 24)
            with { Row = 901, Hash = 0x23456789, SkillGemsRow = 501, GemEffectsRow = 601 };
        var table = new Poe2Gems([sigil, nova], []);
        int[] gems = [Poe2Gems.Encode(900, 1, 0), Poe2Gems.Encode(901, 1, 1)];
        var innate = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch));
        var player = new PlayerObjectPoe2(200, 200, 58, Mana: 48,
            Skills: [.. innate, .. InstanceGemsPoe2.Skills(table, gems, InstanceGemsPoe2.HandOf(innate))]);
        var monster = new Poe2Monster("test", 1736, 2, new MonsterObjectPoe2(205, 200, 1000, MonsterObjectPoe2.BaseComponents));
        var s = new InstanceSessionPoe2(player, monsters: [monster], random: new Random(1), gems: gems, gemTable: table);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        Cast(s, 0, .1);
        Assert.Equal(1000, s.MonsterLife(0));
        Cast(s, 1, 1);
        Assert.Equal(880, s.MonsterLife(0));
        Cast(s, 1, 6);
        Assert.Equal(780, s.MonsterLife(0));
    }

    [Fact]
    public void Restoration_moves_the_cap_without_refilling_on_entry_or_compounding_on_reentry()
    {
        var field = Field("SacredGroundPlayer");
        var table = new Poe2Gems([field], []);
        int[] gems = [Poe2Gems.Encode(field.Row, 1, 0)];
        var innate = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch));
        var player = new PlayerObjectPoe2(200, 200, 100, EnergyShield: 103, Mana: 48,
            Skills: [.. innate, .. InstanceGemsPoe2.Skills(table, gems, InstanceGemsPoe2.HandOf(innate))]);
        var nodes = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
        {
            [101] = new(101, "test", "test", [("base_maximum_energy_shield", 0, 103)])
        });
        var s = new InstanceSessionPoe2(player, passives: [101], passiveNodes: nodes, gems: gems, gemTable: table);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        Cast(s, 0, .1);
        Assert.Equal(123, s.Sheet.MaximumEnergyShield);
        s.Tick(1);
        Assert.InRange(s.PlayerEnergyShield, 103, 122);
        s.Walk.Place(400, 200, 1.1);
        s.Tick(1.1);
        Assert.Equal(103, s.Sheet.MaximumEnergyShield);
        Assert.Equal(103, s.PlayerEnergyShield);
        s.Walk.Place(200, 200, 1.2);
        s.Tick(1.2);
        Assert.Equal(123, s.Sheet.MaximumEnergyShield);
        Assert.InRange(s.PlayerEnergyShield, 103, 106);
        s.Tick(5);
        Assert.Equal(103, s.Sheet.MaximumEnergyShield);
        Assert.Equal(103, s.PlayerEnergyShield);
    }

    [Theory]
    [InlineData("StaffConsecratePlayer")]
    [InlineData("SacredGroundPlayer")]
    public void Ground_spell_restores_life_then_expires_without_hitting_an_enemy(string skill)
    {
        var s = SpellsPoe2Tests.InWorld(Field(skill), 500, (205, 200));
        typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.SetValue(s, 1);
        double evasion = s.PlayerEvasion(0);
        Cast(s, 0, .1);
        s.Tick(2);
        Assert.Equal(500, s.MonsterLife(0));
        Assert.InRange(s.PlayerLife, skill == "StaffConsecratePlayer" ? 5 : 17, skill == "StaffConsecratePlayer" ? 7 : 21);
        if (skill == "SacredGroundPlayer") Assert.Equal(evasion * 1.2, s.PlayerEvasion(2), 5);
        s.Tick(5);
        int life = s.PlayerLife;
        s.Tick(8);
        Assert.Equal(life, s.PlayerLife);
        Assert.Equal(evasion, s.PlayerEvasion(8));
    }
}
