using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

public partial class AscendantGrantTests
{
    static InstanceSessionPoe2 Equipped(byte player, byte asc, int[] path, int row, bool bow = false, MonsterRarity rarity = MonsterRarity.Normal)
    {
        var c = Catalog.Value;
        var actor = Poe2Classes.Rows.Single(p => p.Index == player);
        Poe2Items.ItemType weapon = bow
            ? new("Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1", 2191, "Bow", 0x5002,
                2, 4, 1, 2, ["Base", "Weapon"], ItemClass: 13, Stance: 4, Weapon: new(20, 20, 833, 120, 500), Wieldable: 6, ClassName: "Bow")
            : new("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1", 2040, "Club", 0x5001,
                2, 3, 1, 1, ["Base", "Weapon"], ItemClass: 12, Weapon: new(20, 20, 690, 13, 500), StartingClasses: [6],
                Attack: new(400, 400), Wieldable: 5, ClassName: "One Hand Mace");
        var start = Poe2StartingSkills.For(actor, weapon);
        int[] sockets = [Poe2Gems.Encode(row, 1, 0)];
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 500, EnergyShield: 200, ClassRow: player,
            Stats: Poe2StartingSkills.MainHandStats(actor, weapon), Skills: [.. start, .. InstanceGemsPoe2.Skills(c.Gems, sockets, InstanceGemsPoe2.HandOf(start))]),
            monsters: [new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(203, 200, 5000, MonsterObjectPoe2.BaseComponents) { Rarity = rarity })],
            random: new Random(5), passives: [Poe2Passives.EncodeAscendancy(asc), .. path],
            gems: sockets, itemTypes: new[] { weapon }.ToDictionary(t => t.Id), weapon: weapon,
            passiveNodes: c.Nodes, questFlags: Proof, gemTable: c.Gems, gold: 100000) { AscendancySkillsOn = true };
        s.SetUpPassiveRules(c.Tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }
    static void Link(InstanceSessionPoe2 s, int row, int slot = 1, double now = .05) =>
        s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr($"/ascskills link {row} {slot}").U8(0).ToArray(), now);

    static void Shoot(InstanceSessionPoe2 s, double now)
    {
        s.Handle(Convert.FromHexString($"01A500{InstanceGemsPoe2.FirstGemSkillId:X8}0400FF000000000300000000"), now);
        s.Handle(Convert.FromHexString("01AC00"), now + .01);
        for (int j = 1; j <= 50; j++) s.Tick(now + j * .1);
    }

    [LocalGrantFact]
    public void Called_shots_accepts_a_mark_but_rejects_a_damaging_spell_and_empty_slot()
    {
        var s = Equipped(2, 1, [49165, 59913], 508);
        Link(s, 623, 2);
        s.Tick(.1);
        s.Tick(4);
        Assert.Empty(s.MonsterDebuffs(0, 4));
        Link(s, 623, now: 4.1);
        s.Tick(5);
        Assert.Contains("SnipersMarkPlayer", s.MonsterDebuffs(0, 5));
        var bad = Equipped(2, 1, [49165, 59913], 4040);
        Link(bad, 623);
        bad.Tick(.1);
        bad.Tick(5);
        Assert.Equal(5000, bad.MonsterLife(0));
        Assert.Equal(500, bad.PlayerMana);
    }
    [LocalGrantFact]
    public void Hollow_form_needs_a_melee_link_and_clearing_the_slot_stops_use()
    {
        var s = Equipped(10, 1, [36643, 1739], 600);
        Assert.Empty(s.Handle(Use(613), .01));
        Link(s, 613);
        Assert.NotEmpty(s.Handle(Use(613), 1));
        s.Tick(3);
        Assert.True(s.MonsterLife(0) < 5000);
        Link(s, 613, 0, 4);
        Assert.Empty(s.Handle(Use(613), 5));
    }
    [LocalGrantFact]
    public void Fire_meta_only_spends_for_melee_while_linked_and_echoes_cannot_recharge()
    {
        var s = Equipped(6, 3, [5386, 22541], 4040, rarity: MonsterRarity.Rare);
        Link(s, 624);
        for (int j = 0; j < 6; j++) StrikeDamage(s, DamageType.Physical, 1 + j * .02, 100, true);
        Assert.Equal(500, s.PlayerMana);
        for (int j = 0; j < 41; j++) StrikeDamage(s, DamageType.Physical, 2 + j * .02, 100);
        Assert.Equal(490, s.PlayerMana);
        for (int i = 1; i <= 24; i++) s.Tick(3 + i * .1);
        Assert.True(s.MonsterLife(0) < 300);
    }
    [LocalGrantFact]
    public void Past_visage_casts_a_real_equipped_spell_without_a_socket_binding()
    {
        var s = Equipped(11, 1, [39659, 37782], 4040);
        s.Tick(.1);
        Assert.Equal(500, s.PlayerMana);
        for (int i = 1; i <= 95; i++) s.Tick(.1 + i * .1);
        s.Tick(9.75);
        Assert.True(s.PlayerMana < 500, $"Fate mana after cast: {s.PlayerMana}");
        for (int i = 1; i <= 30; i++) s.Tick(10 + i * .1);
        Assert.True(s.MonsterLife(0) < 5000);
    }
    [LocalGrantFact]
    public void Mirage_fires_additional_hits_via_a_real_projectile_attack()
    {
        var plain = Equipped(2, 1, [39723, 5817], 528, true);
        var linked = Equipped(2, 1, [39723, 5817], 528, true);
        Link(linked, 616);
        Shoot(plain, 1);
        Shoot(linked, 1);
        Assert.True(plain.MonsterLife(0) < 5000);
        Assert.True(linked.MonsterLife(0) < plain.MonsterLife(0));
    }
    [LocalGrantFact]
    public void Pact_charges_before_damage_and_cannot_be_bypassed_by_repeated_casts()
    {
        var plain = Equipped(1, 1, [], 4040);
        var pact = Equipped(1, 1, [24135, 34419], 4040);
        foreach (var s in new[] { plain, pact })
        {
            s.Handle(Convert.FromHexString($"01A500{InstanceGemsPoe2.FirstGemSkillId:X8}0400FF000000000300000000"), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.01);
        }
        Assert.Equal(490, plain.PlayerMana);
        Assert.Equal(410, pact.PlayerMana);
        for (int j = 1; j <= 40; j++) { plain.Tick(1 + j * .1); pact.Tick(1 + j * .1); }
        Assert.True(pact.MonsterLife(0) < plain.MonsterLife(0));
    }
    [LocalGrantFact]
    public void Local_artillery_releases_delayed_damage_after_the_command()
    {
        var s = Equipped(9, 1, [762, 1988], 4040);
        Assert.NotEmpty(s.Handle(Use(627), 1));
        Assert.Equal(5000, s.MonsterLife(0));
        for (int i = 1; i <= 35; i++) s.Tick(1 + i * .1);
        Assert.True(s.MonsterLife(0) < 5000);
    }
    [LocalGrantFact]
    public void Both_shades_start_after_the_trigger_hit_and_have_a_finite_pool()
    {
        foreach (var s in new[] { Local(4, 1, 25344, 11312), Local(4, 2, 1894, 27091, 60377, 1226) })
        {
            int Loss(double now)
            {
                int before = s.PlayerLife + s.PlayerEnergyShield;
                _ = s.BossHitPlayer(0, _ => true, (100, 100), now).ToArray();
                return before - s.PlayerLife - s.PlayerEnergyShield;
            }
            Assert.Equal(100, Loss(1));
            Assert.InRange(Loss(1.5), 75, 80);
            Assert.Equal(100, Loss(10));
        }
    }
    [LocalGrantFact]
    public void Bloodstalker_recovers_a_fraction_of_max_life_on_its_prey_kill()
    {
        var s = Local(4, 1, 10414, 19530);
        _ = s.BossHitPlayer(0, _ => true, (600, 600), .2).ToArray();
        Assert.NotEmpty(s.Handle(Use(1358), 1));
        s.Tick(2);
        int before = s.PlayerLife;
        StrikeDamage(s, DamageType.Physical, 2.2, 6000);
        Assert.Equal(150, s.PlayerLife - before);
    }
    [LocalGrantFact]
    public void Repeated_hits_fill_then_spend_a_real_remnant_reservoir()
    {
        var s = Local(1, 2, 8415, 59342, 23416, 48551, 52703);
        Assert.Empty(s.Handle(Use(163), 1));
        StrikeDamage(s, DamageType.Physical, 2, crit: true);
        s.Tick(2.2);
        Assert.NotEmpty(s.Handle(Use(163), 3));
        s.Tick(4);
        int before = s.MonsterLife(0);
        for (int i = 1; i < 6; i++) s.Tick(4 + i);
        Assert.True(s.MonsterLife(0) < before);
        Assert.Empty(s.Handle(Use(163), 11));
    }
    [LocalGrantFact]
    public void Bells_generate_on_a_timer_and_only_a_crit_triggers_resonance()
    {
        var s = Equipped(10, 1, [34081, 19370, 57449, 17356], 600);
        s.Tick(.1);
        Assert.Equal(100, StrikeDamage(s, DamageType.Physical, .2));
        s.Tick(3.5);
        Assert.True(StrikeDamage(s, DamageType.Physical, 3.6) > 100);
        Assert.Equal(100, StrikeDamage(s, DamageType.Physical, 3.7));
        Assert.True(StrikeDamage(s, DamageType.Physical, 3.8, crit: true) > 100);
    }
    [LocalGrantFact]
    public void Decay_from_non_herald_attacks_ticks_and_does_not_repeat_itself()
    {
        var s = Local(10, 3, 32771, 34817);
        StrikeDamage(s, DamageType.Physical, 1);
        for (int i = 1; i < 60; i++) s.Tick(1 + i * .1);
        Assert.InRange(s.MonsterLife(0), 4855, 4870);
        int before = s.MonsterLife(0);
        s.Tick(12);
        Assert.Equal(before, s.MonsterLife(0));
    }
    [LocalGrantFact]
    public void Barrier_life_gain_stops_at_the_gem_limit()
    {
        var s = Local(9, 3, 34882, 11641);
        int before = s.Sheet.MaximumLife;
        for (int j = 1; j < 20; j++) s.Tick(j * 2);
        Assert.Equal((int)(1.06 * before), s.Sheet.MaximumLife);
    }
    [LocalGrantFact]
    public void Wisp_needs_travel_before_a_hit_can_launch_the_cascade()
    {
        var s = Equipped(8, 2, [26294, 41401], 600);
        s.Tick(.1);
        Assert.Equal(100, StrikeDamage(s, DamageType.Physical, .2));
        s.Walk.SetCell(250, 200, 1);
        s.Tick(1);
        s.Walk.SetCell(200, 200, 2);
        s.Tick(2);
        StrikeDamage(s, DamageType.Physical, 2.1);
        for (int j = 1; j < 10; j++) s.Tick(2.1 + j * .1);
        Assert.True(s.MonsterLife(0) < 4800);
    }
}
