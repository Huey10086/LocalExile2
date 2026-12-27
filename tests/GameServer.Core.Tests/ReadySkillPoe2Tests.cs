using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed class ReadySkillPoe2Tests
{
    private const uint Slot = InstanceGemsPoe2.FirstGemSkillId;

    private static Poe2Gems.Gem Gem(string id, Dictionary<string, int> stats, int cooldown = 0) =>
        SpellsPoe2Tests.SpellGem(id, ["Spell", "Buff"], 200, [new(id, [], stats, [])], mana: 5,
            cooldownMs: cooldown, uses: cooldown > 0 ? 1 : 0);

    private static int Use(InstanceSessionPoe2 s, double now, uint id = Slot)
    {
        s.Handle(Convert.FromHexString($"01A500{id:X8}0400FF000000000500000000"), now);
        int mana = s.PlayerMana;
        s.Handle(InstanceCombatPoe2Tests.Release, now);
        s.Tick(now + .4);
        return mana;
    }

    [Theory]
    [InlineData("ChargedStaffPlayer", ChargeTypePoe2.Power, "charged_staff_buff_duration_per_stack_ms")]
    [InlineData("SlicingWindsPlayer", ChargeTypePoe2.Frenzy, "charged_sword_buff_duration_per_stack_ms")]
    public void Weapon_enchantments_require_charges_and_extend_the_existing_window(string id, ChargeTypePoe2 charge, string duration)
    {
        var s = SpellsPoe2Tests.InWorld(Gem(id, new() { [duration] = 6000 }), 500, (205, 200));
        Use(s, .1);
        Assert.Equal(48, s.PlayerMana);
        Assert.Equal(0, s.ReadiedUses(id, 1));
        s.GainCharges(charge, 2, 1);
        Assert.Equal(43, Use(s, 1));
        Assert.Equal(0, s.Charges(charge, 1.5));
        Assert.Equal(2, s.ReadiedUses(id, 2));
        s.GainCharges(charge, 1, 2);
        Use(s, 2);
        Assert.Equal(3, s.ReadiedUses(id, 18));
        Assert.Equal(0, s.ReadiedUses(id, 20));
        Assert.Equal(500, s.MonsterLife(0));
    }

    [Fact]
    public void Missing_weapon_stops_the_action_before_mana_or_charges()
    {
        var gem = Gem("ChargedStaffPlayer", new() { ["charged_staff_buff_duration_per_stack_ms"] = 6000 });
        var s = SpellsPoe2Tests.InWorld(gem with { Weapons = [16] }, 500, (205, 200));
        s.GainCharges(ChargeTypePoe2.Power, 2, .1);
        Use(s, .2);
        Assert.Equal(48, s.PlayerMana);
        Assert.Equal(2, s.Charges(ChargeTypePoe2.Power, 1));
        Assert.Equal(0, s.ReadiedUses(gem.Effect.Id, 1));
    }

    [Fact]
    public void Echoes_count_frenzy_but_do_not_hit_on_activation()
    {
        var gem = Gem("EchoingStrikesPlayer", new() {
            ["skill_echoing_strikes_spawn_x_duplicants"] = 1, ["base_osm_duration"] = 10000,
            ["skill_echoing_strikes_spawn_x_duplicants_per_frenzy_charge_consumed"] = 1 });
        var s = SpellsPoe2Tests.InWorld(gem, 500, (205, 200));
        s.GainCharges(ChargeTypePoe2.Frenzy, 2, .1);
        Use(s, .2);
        Assert.Equal(3, s.ReadiedUses(gem.Effect.Id, 5));
        Assert.Equal(0, s.ReadiedUses(gem.Effect.Id, 11));
        Assert.Equal(500, s.MonsterLife(0));
    }

    [Fact]
    public void A_frenzy_charge_is_only_taken_to_bypass_the_ice_cooldown()
    {
        var gem = Gem("IceTippedArrowsPlayer", new() {
            ["shearing_bolts_number_of_empowered_attacks"] = 4, ["base_osm_duration"] = 20000 }, 12000);
        var s = SpellsPoe2Tests.InWorld(gem, 500, (205, 200));
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, .1);
        Use(s, .2);
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Frenzy, 1));
        Use(s, 1);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 2));
        Assert.Equal(4, s.ReadiedUses(gem.Effect.Id, 20.5));
        int mana = s.PlayerMana;
        Assert.Equal(mana, Use(s, 2));
        Assert.Equal(500, s.MonsterLife(0));
    }

    [Theory]
    [InlineData("ShockAndAwePlayer")]
    [InlineData("WalkingCalamityPlayer")]
    [InlineData("MantraOfDestructionPlayer")]
    public void Glory_and_combo_are_real_preconditions(string id)
    {
        var s = SpellsPoe2Tests.InWorld(Gem(id, new() { ["active_skill_requires_X_glory"] = 50,
            ["active_skill_required_number_of_combo_stacks"] = 8, ["base_skill_effect_duration"] = 10000 }), 500, (205, 200));
        Use(s, .2);
        Assert.Equal(48, s.PlayerMana);
        Assert.Equal(0, s.ReadiedUses(id, 1));
        Assert.Equal(500, s.MonsterLife(0));
    }

    [Fact]
    public void Roar_uses_nearby_monster_power_but_never_deals_a_weapon_hit()
    {
        var gem = Gem("FerociousRoarMetaPlayer", new() {
            ["bear_warcry_gain_X_centirage_per_enemy_power"] = 200, ["active_skill_base_area_of_effect_radius"] = 70,
            ["warcry_empowers_per_X_monster_power"] = 8, ["warcry_empowers_per_X_monster_power_mp_cap"] = 64 });
        var s = SpellsPoe2Tests.InWorld(gem, 500, (205, 200), (300, 300));
        Use(s, .2);
        Assert.Equal(2, s.RageAt(1));
        Assert.Equal(1, s.ReadiedUses(gem.Effect.Id, 1));
        Assert.Equal(500, s.MonsterLife(0));
    }

    [Fact]
    public void Lunar_blessing_spends_rage_to_extend_its_buff()
    {
        var gem = Gem("WolfLunarBlessingPlayer", new() { ["base_skill_effect_duration"] = 5000,
            ["skill_lunar_blessing_extend_buff_by_X_ms_per_rage"] = 200 });
        var s = SpellsPoe2Tests.InWorld(gem, 500, (205, 200));
        var rage = (RagePool)typeof(InstanceSessionPoe2).GetField("_rage",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;
        rage.Adjust(10, 0);
        Use(s, .2);
        Assert.Equal(0, s.RageAt(1));
        Assert.Equal(1, s.ReadiedUses(gem.Effect.Id, 7));
        Assert.Equal(0, s.ReadiedUses(gem.Effect.Id, 8));
    }

    [Fact]
    public void Storm_drains_mana_and_lingers_for_the_configured_time_after_exhaustion()
    {
        var gem = Gem("ManaTempestPlayer", new() { ["active_skill_base_area_of_effect_radius"] = 26,
            ["mana_tempest_effects_linger_X_ms"] = 2000 });
        var level = gem.Levels[0];
        gem = gem with { Levels = [level with { Combat = level.Combat! with { ManaPercentPerMinute = 6000 } }] };
        var s = SpellsPoe2Tests.InWorld(gem, 500, (205, 200));
        Use(s, .2);
        Assert.InRange(s.PlayerMana, 20, 30);
        s.Tick(1.3);
        Assert.InRange(s.PlayerMana, 0, 1); // ordinary regeneration follows area drain
        Assert.Equal(1, s.ReadiedUses(gem.Effect.Id, 2));
        Assert.Equal(0, s.ReadiedUses(gem.Effect.Id, 4));
    }

    private static InstanceSessionPoe2 StrikeSession(Poe2Gems.Gem enchant, int hand)
    {
        var warrior = Poe2Classes.Of(CharacterClass.Warrior);
        var weapon = new Poe2Items.ItemType("Metadata/Items/Weapons/Test", 1, "Weapon", 1, 2, 3, 1, 1,
            [], Weapon: new(10, 10, 500, 13, 500), Wieldable: hand);
        string[] types = ["Attack", "Melee", "MeleeSingleTarget", "Strike"];
        var strike = new Poe2Gems.Gem("Metadata/Items/Gems/SkillGemStrike", 700, "Strike", 700, 700, 700,
            1, Poe2Gems.SkillKind, 1, 0, 0, 0, new(700, "Strike", 700, "Strike", "Strike", Types: types),
            [new(1, 1, [1], new(0, 0, [new(0, 0)]))], SkillTypes: types, Weapons: [hand]);
        int[] saved = [Poe2Gems.Encode(enchant.Row, 1, 0), Poe2Gems.Encode(strike.Row, 1, 1)];
        var table = new Poe2Gems([enchant, strike], []);
        var innate = Poe2StartingSkills.For(warrior, weapon);
        var p = new PlayerObjectPoe2(200, 200, Life: 58, Mana: 48, ClassRow: 6, Skills:
            [.. innate, .. InstanceGemsPoe2.Skills(table, saved, InstanceGemsPoe2.HandOf(innate))]);
        var s = new InstanceSessionPoe2(p, random: new Random(1), gems: saved, gemTable: table, monsters:
            [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2, new(205, 200, 500, MonsterObjectPoe2.BaseComponents)),
             new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2, new(210, 200, 500, MonsterObjectPoe2.BaseComponents))]);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    private static void Strike(InstanceSessionPoe2 s, double now)
    {
        s.Handle(Convert.FromHexString($"01A500{Slot + 1:X8}0400FF08{s.MonsterId(0):X8}{205:X8}{200:X8}"), now);
        s.Handle(InstanceCombatPoe2Tests.Release, now);
        for (int k = 1; k <= 15; k++) s.Tick(now + .05 * k);
    }

    [Fact]
    public void Two_power_charges_add_two_flat_ranges_and_one_wave_then_expire()
    {
        var gem = Gem("ChargedStaffPlayer", new() { ["charged_staff_buff_duration_per_stack_ms"] = 6000,
            ["charged_staff_attack_minimum_added_lightning_damage_per_stack"] = 5,
            ["charged_staff_attack_maximum_added_lightning_damage_per_stack"] = 5 });
        var level = gem.Levels[0];
        var wave = new Poe2Gems.Combat(0, 0, [new(-5000, 50)]) { Stats = new Dictionary<string, int>
            { ["charged_staff_cone_angle"] = 45, ["active_skill_base_physical_damage_%_to_convert_to_lightning"] = 100 } };
        gem = gem with { Weapons = [16], Levels = [level with { Combat = level.Combat! with
            { ActivePart = new(10, "ChargedStaffShockwavePlayer", 1, [1], wave, 0, 750) } }] };
        var s = StrikeSession(gem, 16);
        s.GainCharges(ChargeTypePoe2.Power, 2, .1);
        Use(s, .2);
        Strike(s, 1);
        Assert.Equal(475, s.MonsterLife(0));
        Assert.Equal(495, s.MonsterLife(1));
        Strike(s, 14);
        Assert.Equal(465, s.MonsterLife(0));
        Assert.Equal(495, s.MonsterLife(1));
    }

    [Fact]
    public void Mantra_builds_on_other_strikes_and_only_empowers_the_next_one()
    {
        var gem = Gem("MantraOfDestructionPlayer", new() { ["active_skill_required_number_of_combo_stacks"] = 2,
            ["skill_empowers_next_x_melee_attacks"] = 1, ["base_osm_duration"] = 8000,
            ["mantra_of_destruction_grant_all_damage_%_to_gain_as_chaos_with_attacks"] = 50 });
        var s = StrikeSession(gem with { Weapons = [16] }, 16);
        Strike(s, .2);
        Use(s, 1);
        Assert.Equal(48, s.PlayerMana);
        Strike(s, 2);
        Use(s, 3);
        Assert.Equal(1, s.ReadiedUses(gem.Effect.Id, 4));
        Strike(s, 4);
        Assert.Equal(465, s.MonsterLife(0));
        Strike(s, 5);
        Assert.Equal(455, s.MonsterLife(0));
    }

    [Fact]
    public void Echo_targets_another_enemy_only_on_the_next_strike()
    {
        var gem = Gem("EchoingStrikesPlayer", new() { ["base_osm_duration"] = 10000,
            ["skill_echoing_strikes_spawn_x_duplicants_per_frenzy_charge_consumed"] = 1 });
        var s = StrikeSession(gem with { Weapons = [3, 8] }, 3);
        s.GainCharges(ChargeTypePoe2.Frenzy, 2, .1);
        Use(s, .2);
        Strike(s, 1);
        Assert.Equal(490, s.MonsterLife(1));
        Strike(s, 2);
        Assert.Equal(490, s.MonsterLife(1));
    }
}
