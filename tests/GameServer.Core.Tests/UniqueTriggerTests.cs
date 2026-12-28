using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public sealed class UniqueTriggerTests
{
    const uint Bar = 12;
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly byte[] Ready = Convert.FromHexString("009A003533F5D53A64F181");

    static void Set(InstanceSessionPoe2 s, string name, object value) =>
        typeof(InstanceSessionPoe2).GetField(name, Private)!.SetValue(s, value);

    static InstanceSessionPoe2 Equipped((string Id, int Value)[] mods, bool mana = true,
        int charges = 40, int lifeCharges = 10, params (string Id, int Value)[] worn)
    {
        Poe2Items.ItemType life = new(Poe2Items.LesserLifeFlask, 2623, "Life Flask", 2593649162, 1, 2, 1, 36521,
            ["Base", "Flask"], Flask: new(1, 50, 0, 30, 60, 10));
        Poe2Items.ItemType blue = new(Poe2Items.LesserManaFlask, 2632, "Mana Flask", 2132925928, 1, 2, 1, 36530,
            ["Base", "Flask"], Flask: new(2, 0, 80, 20, 60, 10));
        Poe2Items.ItemType charm = new("Metadata/Items/Flasks/FourCharm1", 2641, "Thawing Charm", 2506860582, 1, 1, 12, 54965,
            ["Base", "Flask"], Flask: new(3, 0, 0, 30, 40, 40, [new("utility_charm_freeze_immunity", [])]),
            Implicits: [new("CharmImplicitUseOnFreeze1", 26281, [new("local_flask_use_on_affected_by_freeze", 1, 1),
                .. mods.Select(m => new Poe2Items.ModRange(m.Id, m.Value, m.Value))])]);
        List<SavedItem> items = [new(Bar, 0, 0, life.Hash, 1),
            new(Bar, 2, 0, charm.Hash, 1)];
        if (mana) items.Add(new(Bar, 1, 0, blue.Hash, 1));
        var nodes = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
        {
            [101] = new(101, "test", "test", [.. worn.Select(m => (m.Id, (uint)0, m.Value))])
        });
        var session = new InstanceSessionPoe2(new(200, 200, Life: 200, Mana: 100, EnergyShield: 100),
            itemTypes: new[] { life, blue, charm }.ToDictionary(t => t.Id), items: items, random: new Random(1),
            passiveNodes: nodes, passives: [101]) { CharmTriggers = true, CombatRules = true };
        session.Handle(Ready, 0);
        // This save schema restores flasks full. Seed the exact amounts after entering the fixture.
        var bar = (Poe2Inventory)typeof(InstanceSessionPoe2).GetField("_flasks", Private)!.GetValue(session)!;
        foreach (var entry in session.Flasks)
        {
            int count = entry.X switch { 0 => lifeCharges, 1 => 0, _ => charges };
            if (entry.Item.Charges != count)
                Assert.NotNull(bar.Replace(entry.Id, entry.Item with { Charges = count }));
        }
        return session;
    }

    [Theory]
    [InlineData(true, 40, 60, 20)]
    [InlineData(false, 40, 20, 20)]
    [InlineData(true, 39, 20, 10)]
    public void Charm_reads_equipped_recovery_without_drinking_the_flasks(bool mana, int charges, int life, int blue)
    {
        var s = Equipped([("charm_recover_life_equal_to_x%_of_mana_flask_recovery_amount", 50),
            ("charm_recover_mana_equal_to_x%_of_life_flask_recovery_amount", 20)], mana, charges);
        Set(s, "_playerLife", 20);
        Set(s, "_playerMana", 10);
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1.5);
        Assert.Equal((life, blue), (s.PlayerLife, s.PlayerMana));
        Assert.Equal(10, s.Flasks.Single(f => f.X == 0).Item.Charges);
        if (mana) Assert.Equal(0, s.Flasks.Single(f => f.X == 1).Item.Charges);
    }

    [Theory]
    [InlineData(false, 0, 30)]
    [InlineData(true, 40, 10)]
    public void Charges_transfer_only_on_actual_spending(bool free, int remaining, int lifeCharges)
    {
        var s = Equipped([]);
        s.BonusPlayerStats["charm_charges_used_%_granted_to_life_flasks"] = 50;
        if (free) s.BonusPlayerStats["charms_use_no_charges"] = 1;
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        Assert.Equal(remaining, s.Flasks.Single(f => f.X == 2).Item.Charges);
        Assert.Equal(lifeCharges, s.Flasks.Single(f => f.X == 0).Item.Charges);
    }

    [Fact]
    public void Spending_life_charges_refills_charms_but_does_not_trigger_them()
    {
        var s = Equipped([], charges: 0);
        s.BonusPlayerStats["life_flask_charges_used_%_granted_to_charms"] = 50;
        s.Handle(Convert.FromHexString("008C0000000000"), 1);
        Assert.Equal(0, s.Flasks.Single(f => f.X == 0).Item.Charges);
        Assert.Equal(5, s.Flasks.Single(f => f.X == 2).Item.Charges);
        Assert.False(s.CharmActive(2, 0, 1));
    }

    [Fact]
    public void Current_mana_block_uses_whole_steps_and_rechecks_after_spending()
    {
        var s = Equipped([], worn: [("additional_block_%_per_10%_current_mana", 5),
            ("mana_%_gained_on_block", -10), ("recover_%_of_maximum_life_on_block", 4)]);
        Set(s, "_playerLife", 100);
        Set(s, "_playerMana", 59);
        Assert.Equal(25, s.PlayerBlockChance(1));
        _ = s.UniqueBlock(1).ToList();
        Assert.Equal((108, 49, 20), (s.PlayerLife, s.PlayerMana, s.PlayerBlockChance(1)));
        Set(s, "_playerMana", 4);
        _ = s.UniqueBlock(2).ToList();
        Assert.Equal((0, 0), (s.PlayerMana, s.PlayerBlockChance(2)));
    }

    [Fact]
    public void Equipment_critical_gain_respects_skill_denial_and_does_not_gain_Profusion()
    {
        var s = Equipped([], worn: [("add_power_charge_on_critical_strike_%", 100)]);
        var mods = new SkillModifiers();
        mods.Stats["skill_cannot_generate_power_charges"] = 1;
        _ = s.CriticalCharge(mods, 1).ToList();
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 1));
        mods.Stats.Clear();
        mods.Stats["chance_to_gain_1_more_charge_%"] = 100;
        _ = s.CriticalCharge(mods, 2).ToList();
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Power, 2));
    }

    [Fact]
    public void Equipped_maximum_and_flat_melee_damage_scale_with_current_rage()
    {
        var s = Equipped([("charm_grants_up_to_your_maximum_rage_when_used", 1)],
            worn: [("maximum_rage", 5), ("minimum_physical_melee_attack_damage_+_per_rage", 1),
                ("maximum_physical_melee_attack_damage_+_per_rage", 3)]);
        Assert.Equal((0, 0), s.MeleeRageDamage(0));
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        Assert.Equal((35, 105), s.MeleeRageDamage(1));
        Assert.Equal((30, 90), s.MeleeRageDamage(6));
        var pool = new RagePool();
        pool.Adjust(35, 0, 35);
        pool.Trim(30);
        Assert.False(pool.Spend(31, 0, 1, _ => false));
        Assert.Equal(30, pool.At(1));
    }

    [Theory]
    [InlineData("base_self_chill_duration_-%", 40, PlayerAilmentPoe2.Chill, .6)]
    [InlineData("base_self_freeze_duration_-%", 50, PlayerAilmentPoe2.Freeze, .5)]
    [InlineData("base_self_shock_duration_-%", 30, PlayerAilmentPoe2.Shock, .7)]
    [InlineData("base_self_ignite_duration_-%", 110, PlayerAilmentPoe2.Ignite, 0)]
    [InlineData("self_bleed_duration_+%", -50, PlayerAilmentPoe2.Bleed, .5)]
    [InlineData("self_poison_duration_+%", -60, PlayerAilmentPoe2.Poison, .4)]
    public void Worn_duration_stats_use_their_specific_sign_and_do_not_affect_other_ailments(
        string stat, int value, PlayerAilmentPoe2 ailment, double factor)
    {
        var s = Equipped([], worn: [(stat, value)]);
        Assert.Equal(factor, s.IncomingDuration(ailment, 1), 8);
        Assert.Equal(1, s.IncomingDuration(ailment == PlayerAilmentPoe2.Bleed
            ? PlayerAilmentPoe2.Shock : PlayerAilmentPoe2.Bleed, 1));
    }

    [Theory]
    [InlineData(0, true, true)]
    [InlineData(50, true, false)]
    [InlineData(100, false, false)]
    public void A_shorter_freeze_releases_the_player_earlier(int reduction, bool early, bool late)
    {
        var s = Equipped([], charges: 0, worn: [("base_self_freeze_duration_-%", reduction)]);
        s.PlayerAilments = true;
        var freeze = typeof(InstanceSessionPoe2).GetMethod("FreezePlayer", Private)!;
        _ = ((IEnumerable<byte[]>)freeze.Invoke(s, [1d])!).ToList();
        Assert.Equal(early, s.PlayerFrozen(1.5));
        Assert.Equal(late, s.PlayerFrozen(2.5));
        Assert.False(s.PlayerFrozen(3.01));
    }

    [Fact]
    public void A_recharge_trigger_does_not_grant_the_time_before_use()
    {
        var s = Equipped([("charm_energy_shield_recharge_starts_when_used", 1)]);
        Set(s, "_playerEnergyShield", 20);
        Set(s, "_lastHitAt", .9);
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        s.Tick(1);
        Assert.Equal(20, s.PlayerEnergyShield);
        s.Tick(1.5);
        Assert.InRange(s.PlayerEnergyShield, 21, 40);
    }

    [Fact]
    public void Rage_is_granted_once_and_ground_is_stationary_and_finite()
    {
        var s = Equipped([("charm_grants_up_to_your_maximum_rage_when_used", 1),
            ("charm_create_consecrated_ground_when_used", 1), ("charm_create_consecrated_ground_when_used_radius", 14),
            ("charm_create_consecrated_ground_when_used_duration_ms", 4000)]);
        Set(s, "_playerLife", 50);
        s.Tick(.5);
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        s.Tick(1);
        int before = s.PlayerLife;
        s.Tick(2);
        Assert.Equal(before + 10, s.PlayerLife);
        s.Walk.Place(220, 200, 2.1);
        s.Tick(3);
        Assert.Equal(before + 10, s.PlayerLife);
        s.Walk.Place(200, 200, 3.1);
        s.Tick(4);
        Assert.Equal(before + 20, s.PlayerLife);
        s.Tick(5);
        Assert.Equal(before + 20, s.PlayerLife);
        var rage = typeof(InstanceSessionPoe2).GetMethod("RageAt", Private)!;
        Assert.Equal(30, rage.Invoke(s, [1d]));
        Assert.Equal(25, rage.Invoke(s, [6d]));
    }
}
