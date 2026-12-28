using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed class InherentSpellPoe2Tests
{
    private const uint Slot = InstanceGemsPoe2.FirstGemSkillId;
    private static void Cast(InstanceSessionPoe2 s, double now, uint skill = Slot)
    {
        s.Handle(Convert.FromHexString($"01A500{skill:X8}0400FF000000000500000000"), now);
        s.Handle(InstanceCombatPoe2Tests.Release, now);
        for (int n = 1; n <= 9; n++) s.Tick(now + n * .1);
    }

    [Theory]
    [InlineData("DarkPactPlayer", 50, 478)]
    [InlineData("AbyssalPactPlayer", 58, 500)]
    public void A_pact_without_minions_uses_a_permitted_self_donor_or_fails_before_costs(string id, int life, int enemy)
    {
        string type = id == "DarkPactPlayer" ? "chaos" : "physical";
        string[] flags = id == "DarkPactPlayer" ? ["skeletal_chains_no_minions_targets_self"] : [];
        var gem = SpellsPoe2Tests.SpellGem(id, ["Spell", "Area"], 200, [new(id, flags,
            new() { [$"skeletal_chains_aoe_%_health_dealt_as_{type}_damage"] = 13,
                ["skeletal_chains_no_minions_damage_+%_final"] = 100, ["active_skill_base_area_of_effect_radius"] = 25 },
            new() { [$"spell_minimum_base_{type}_damage"] = 3, [$"spell_maximum_base_{type}_damage"] = 3 })]);
        var s = SpellsPoe2Tests.InWorld(gem, 500, (205, 200), (300, 300));
        Cast(s, .2);
        Assert.Equal(life, s.PlayerLife);
        Assert.Equal(enemy, s.MonsterLife(0));
        Assert.Equal(500, s.MonsterLife(1));
        if (flags.Length == 0) Assert.Equal(48, s.PlayerMana);
    }

    private static (InstanceSessionPoe2 Session, uint Skill) UnleashSession(int? row, int cost = 0)
    {
        var enchant = SpellsPoe2Tests.SpellGem("UnleashPlayer", ["Spell", "Buff", "Cooldown"], 100,
            [new("UnleashPlayer", [], new() { ["base_osm_duration"] = 4000, ["staff_unleash_number_of_seals_for_next_skill"] = 2,
                ["staff_unleash_cooldown_%_of_cast_time"] = 1200 }, new())], cost);
        var attack = SpellsPoe2Tests.SpellGem("IceNovaPlayer", ["Spell", "Area", "Cold", "Nova"], 200,
            [new("IceNovaPlayer", ["is_area_damage"], new() { ["active_skill_base_area_of_effect_radius"] = 30 },
                new() { ["spell_minimum_base_cold_damage"] = 10, ["spell_maximum_base_cold_damage"] = 10 })]) with { Row = 901, Hash = 901 };
        var table = new Poe2Gems([enchant, attack], []);
        var staff = row is int statSet ? new Poe2Items.ItemType("Metadata/Items/Weapons/TwoHandWeapons/Staves/FourStaff1",
            2200, "Staff", 2, 1, 4, 1, 0, ["Base"], ItemClass: 8, Wieldable: 2, StartingClasses: [1],
            Grants: new(28, enchant.Effect.Id, enchant.Name, 100, [[1, 7000, statSet, 0, 0]])) : null;
        int[] gems = staff is null ? [Poe2Gems.Encode(enchant.Row, 1, 0), Poe2Gems.Encode(attack.Row, 1, 1)]
            : [Poe2Gems.Encode(attack.Row, 1, 1)];
        var innate = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch), staff);
        var p = new PlayerObjectPoe2(200, 200, Life: 58, Mana: 48,
            Skills: [.. innate, .. InstanceGemsPoe2.Skills(table, gems, InstanceGemsPoe2.HandOf(innate))]);
        var s = new InstanceSessionPoe2(p, weapon: staff, monsters:
            [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2, new(205, 200, 500, MonsterObjectPoe2.BaseComponents))],
            random: new Random(1), gems: gems, gemTable: table);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return (s, staff is null ? Slot : Poe2StartingSkills.WeaponGrantedSkillId);
    }

    [Theory]
    [InlineData("DarkPactPlayer")]
    [InlineData("AbyssalPactPlayer")]
    [InlineData("GalvanicFieldBuffPlayer")]
    [InlineData("UnleashPlayer")]
    [InlineData("FlameEffigyPlayer")]
    public void A_weapon_utility_never_gets_an_ordinary_projectile(string id)
    {
        var weapon = new Poe2Items.ItemType("Metadata/Items/Weapons/TwoHandWeapons/Staves/FourStaff1",
            2200, "Staff", 2, 1, 4, 1, 0, ["Base"], ItemClass: 8, Wieldable: 2, StartingClasses: [1],
            Grants: new(28, id, "Staff", 100, [[1, 7000, 8000, 4, 7]]));
        var grant = Poe2StartingSkills.Granted(weapon);
        Assert.NotNull(grant);
        Assert.Null(grant.Spell);
    }

    [Theory]
    [InlineData(8000, 9, 9, 30)]  // one payment, two repeats
    [InlineData(8000, 99, 0, 10)] // insufficient mana
    [InlineData(8001, 9, 0, 10)]  // different stat-set row
    public void A_staff_spell_must_pay_the_matching_grants_cost_to_arm_its_echoes(int row, int cost, int paid, int hit)
    {
        var (session, _) = UnleashSession(row, cost);
        int before = session.PlayerMana;
        session.Handle(Convert.FromHexString($"01A500{Poe2StartingSkills.WeaponGrantedSkillId:X8}0400FF000000000500000000"), .1);
        Assert.Equal(before - paid, session.PlayerMana);
        session.Handle(InstanceCombatPoe2Tests.Release, .1);
        session.Tick(1);
        Cast(session, 1.2, Slot + 1);
        Assert.Equal(500 - hit, session.MonsterLife(0));
    }

    [Theory]
    [InlineData(null, false, 30)] // socketed
    [InlineData(8000, false, 30)] // exact staff grant
    [InlineData(8001, false, 10)] // wrong stat-set row
    [InlineData(8000, true, 10)]  // switching away and back cancels the grant
    public void Unleash_repeats_only_the_next_eligible_spell_without_extra_costs(int? row, bool swap, int firstHit)
    {
        var (s, skill) = UnleashSession(row);
        Cast(s, .1, skill);
        if (swap)
        {
            Assert.NotEmpty(s.Handle([0x00, 0xfe, 0x00, 1], 1.05));
            Assert.NotEmpty(s.Handle([0x00, 0xfe, 0x00, 0], 1.1));
        }
        Assert.Equal(500, s.MonsterLife(0));
        Cast(s, 1.2, Slot + 1);
        Assert.Equal(500 - firstHit, s.MonsterLife(0));
        Assert.True(s.PlayerMana >= 43);
        Cast(s, 2.3, Slot + 1);
        Assert.Equal(490 - firstHit, s.MonsterLife(0));
    }

    [Fact]
    public void A_galvanic_field_does_not_shoot_on_preparation_or_without_a_shock()
    {
        var gem = SpellsPoe2Tests.SpellGem("GalvanicFieldBuffPlayer", ["Spell", "Lightning", "Buff"], 100,
            [new("GalvanicFieldBuffPlayer", ["base_deal_no_damage"], new() { ["galvanic_field_shock_chance_+%_final"] = 30 }, []),
             new("GalvanicFieldOrbPlayer", ["never_shock"], new() { ["active_skill_base_area_of_effect_radius"] = 20,
                 ["base_skill_effect_duration"] = 1000, ["base_galvanic_field_beam_delay_ms"] = 100 },
                 new() { ["spell_minimum_base_lightning_damage"] = 8, ["spell_maximum_base_lightning_damage"] = 8 })]);
        var s = SpellsPoe2Tests.InWorld(gem, 500, (205, 200));
        Cast(s, .1);
        Assert.Equal(500, s.MonsterLife(0));
        typeof(InstanceSessionPoe2).GetMethod("AnchorField",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(s, [0, 1d]);
        s.Tick(1.15);
        Assert.Equal(492, s.MonsterLife(0));
        s.Tick(4);
        int after = s.MonsterLife(0);
        s.Tick(5);
        Assert.Equal(after, s.MonsterLife(0));
    }

    [Fact]
    public void Only_Chayula_strikes_are_enabled_as_meta_spirit_gems()
    {
        var gem = SpellsPoe2Tests.SpellGem("HandOfChayulaPlayer", ["Attack", "Melee", "Strike", "Meta"], 500,
            [new("HandOfChayulaPlayer", [], new(), new())]) with
                { Kind = Poe2Gems.SpiritKind, SkillTypes = ["Attack", "Melee", "Strike", "Meta"] };
        Assert.Equal(AttackShapePoe2.Strike, AttacksPoe2.ShapeOf(gem, gem.Levels[0].Combat));
        Assert.Null(AttacksPoe2.ShapeOf(gem with { Effect = gem.Effect with { Id = "Other" } }, gem.Levels[0].Combat));
    }

    [Theory]
    [InlineData("BindSpectrePlayer")]
    [InlineData("TameBeastPlayer")]
    [InlineData("DetonatePlayer")]
    [InlineData("WeaverTrapThrowPlayer")]
    [InlineData("ContingencyPlanPlayer")]
    [InlineData("EclipsePlayer")]
    [InlineData("NightmarePlayer")]
    [InlineData("SummonMetaTotemSpellTotemPlayer")]
    [InlineData("MetaMortarCannonPlayer")]
    [InlineData("AncestralWarriorTotemPlayer")]
    [InlineData("FlameEffigyPlayer")]
    public void Missing_state_is_not_paid_for_or_replaced_with_a_weapon_hit(string id)
    {
        var gem = SpellsPoe2Tests.SpellGem(id, ["Meta"], 200, [new(id, [], new(), new())]);
        var s = SpellsPoe2Tests.InWorld(gem, 500, (205, 200));
        Cast(s, .1);
        Assert.Equal(48, s.PlayerMana);
        Assert.Equal(500, s.MonsterLife(0));
        Assert.Empty(s.MinionIds);
    }
}
