using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Flask effects queue and end at a full pool unless a stat says otherwise (1.0 stat_descriptions:
/// life_flask_effects_are_not_removed_at_full_life "… are not removed when Unreserved Life is Filled / Life Flask Effects
/// do not Queue", and the mana row's), a flask holds the charges of its mods, and only in a flask slot (KeywordPopups row
/// 132).</summary>
public class FlaskQueuePoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint Main = 1, FlaskBar = 12;
    const ushort KeepLife = 101, KeepMana = 102, FewerCharges = 103, MoreCharges = 104, LessLife = 105;

    // 20 life over 2 s; 100 mana over 2 s.
    static readonly Poe2Items.ItemType LifeFlask = new(Poe2Items.LesserLifeFlask, 2623, "Lesser Life Flask", 2593649162, 1, 2, 1, 36521,
        ["Base", "Mods", "Charges", "Flask"], Flask: new(1, 20, 0, 20, 60, 10));
    static readonly Poe2Items.ItemType ManaFlask = new(Poe2Items.LesserManaFlask, 2632, "Lesser Mana Flask", 2132925928, 1, 2, 1, 36530,
        ["Base", "Mods", "Charges", "Flask"], Flask: new(2, 0, 100, 20, 60, 10));

    static Poe2ModTable.Mod Mod(string id, ushort hash, string stat, int value) => new(id, hash, id, "unique", 1, hash, [], [new(stat, value, value)], []);

    static readonly Poe2ModTable Mods = new([
        Mod("KeepLife", KeepLife, "local_flask_effect_not_removed_at_full_life", 1),
        Mod("KeepMana", KeepMana, "local_flask_effect_not_removed_at_full_mana", 1),
        Mod("FewerCharges", FewerCharges, "local_max_charges_+%", -60),
        Mod("MoreCharges", MoreCharges, "local_max_charges_+%", 200),
        Mod("LessLife", LessLife, "local_flask_life_to_recover_+%_final", -90),
    ]);

    static SavedItem Saved(uint inventory, Poe2Items.ItemType type, byte x, params (ushort Mod, int Value)[] mods) =>
        new(inventory, x, 0, type.Hash, 1, Rarity: (byte)(mods.Length > 0 ? 1 : 0), Mods: [.. mods.Select(m => new SavedMod(m.Mod, [m.Value]))]);

    static InstanceSessionPoe2 Session(params SavedItem[] items)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            random: new Random(1), itemTypes: new[] { LifeFlask, ManaFlask }.ToDictionary(t => t.Id), mods: Mods,
            items: items.Length > 0 ? items : [Saved(FlaskBar, LifeFlask, 0), Saved(FlaskBar, ManaFlask, 1)]);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Tick(0);
        return session;
    }

    static void Set(InstanceSessionPoe2 session, string pool, int value) =>
        typeof(InstanceSessionPoe2).GetField(pool, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, value);

    static void Drink(InstanceSessionPoe2 session, int slot, double now) =>
        Assert.NotEmpty(session.Handle(Convert.FromHexString("008C00" + slot.ToString("X8")), now));

    static int LifeAt(InstanceSessionPoe2 session, double now)
    {
        session.Tick(now);
        return session.PlayerLife;
    }

    [Fact]
    public void Two_life_flasks_recover_one_after_the_other()
    {
        var session = Session();
        Set(session, "_playerLife", 5);
        Drink(session, 0, 0);
        Drink(session, 0, 0.5);

        Assert.Equal(15, LifeAt(session, 1));
        Assert.Equal(25, LifeAt(session, 2));
        Assert.Equal(35, LifeAt(session, 3));
        Assert.Equal(45, LifeAt(session, 4));
        Assert.Equal(45, LifeAt(session, 5));

        // A use after the queue has run out starts at once, not where the queue ended.
        Drink(session, 0, 6);
        Assert.Equal(50, LifeAt(session, 6.5));
    }

    [Fact]
    public void A_late_tick_carries_the_queue_over()
    {
        var session = Session();
        Set(session, "_playerLife", 5);
        Drink(session, 0, 0);
        Drink(session, 0, 0);
        Assert.Equal(35, LifeAt(session, 3));
    }

    [Fact]
    public void Life_and_mana_flasks_do_not_wait_for_each_other()
    {
        var session = Session();
        Set(session, "_playerLife", 5);
        Set(session, "_playerMana", 0);
        Drink(session, 1, 0);
        Drink(session, 0, 0);
        Assert.Equal(10, LifeAt(session, 0.5));
        Assert.InRange(session.PlayerMana, 25, 26);
    }

    [Theory]
    [InlineData(0, "_playerLife", "life_flask_effects_are_not_removed_at_full_life", 10)]
    [InlineData(1, "_playerMana", "mana_flask_effects_not_removed_at_full_mana", 40)]
    public void Flask_effects_that_are_kept_at_full_do_not_queue(int slot, string pool, string stat, int both)
    {
        var session = Session();
        session.BonusPlayerStats[stat] = 1;
        Drink(session, slot, 0);
        Drink(session, slot, 0);
        session.Tick(0.1);               // full: both effects go on
        Set(session, pool, 1);
        session.Tick(slot == 0 ? 0.6 : 0.5);   // 0.5 s of 20 life a second together; 0.4 s of 100 mana a second
        Assert.InRange(slot == 0 ? session.PlayerLife : session.PlayerMana, both, both + 1);
    }

    [Fact]
    public void Full_life_ends_the_whole_queue()
    {
        var session = Session();
        Set(session, "_playerLife", 50);
        Drink(session, 0, 0);
        Drink(session, 0, 0);
        Assert.Equal(58, LifeAt(session, 1));
        Set(session, "_playerLife", 5);
        Assert.Equal(5, LifeAt(session, 4));
    }

    [Fact]
    public void A_flask_whose_effect_is_not_removed_at_full_life_goes_on_and_still_queues()
    {
        var session = Session(Saved(FlaskBar, LifeFlask, 0, (KeepLife, 1)));
        Set(session, "_playerLife", 50);
        Drink(session, 0, 0);
        Drink(session, 0, 0);
        Assert.Equal(58, LifeAt(session, 1));
        Set(session, "_playerLife", 5);
        Assert.Equal(15, LifeAt(session, 2));
        Assert.Equal(25, LifeAt(session, 3));
    }

    [Fact]
    public void A_mana_flask_whose_effect_is_not_removed_at_full_mana_goes_on()
    {
        var session = Session(Saved(FlaskBar, ManaFlask, 1, (KeepMana, 1)));
        Drink(session, 1, 0);
        session.Tick(1);
        Set(session, "_playerMana", 0);
        session.Tick(1.5);
        Assert.InRange(session.PlayerMana, 25, 26);
    }

    // The Cup Runneth Over: "Mana Flask Effects are not removed when Unreserved Mana is Filled if used while on Low Mana".
    [Theory]
    [InlineData(10, 25, 26)]
    [InlineData(40, 0, 1)]
    public void A_mana_flask_used_on_low_mana_goes_on_at_full_mana(int mana, int from, int to)
    {
        var session = Session();
        session.BonusPlayerStats["mana_flask_effects_not_removed_at_full_mana_if_used_while_on_low_mana"] = 1;
        Set(session, "_playerMana", mana);
        Drink(session, 1, 0);
        session.Tick(1);
        Assert.Equal(48, session.PlayerMana);
        Set(session, "_playerMana", 0);
        session.Tick(1.5);
        Assert.InRange(session.PlayerMana, from, to);
    }

    [Theory]
    [InlineData(FewerCharges, -60, 24)]    // Uhtred's Chalice
    [InlineData(MoreCharges, 200, 180)]    // Cradle of Blood
    public void A_flask_enters_with_the_charges_its_mods_let_it_hold(ushort mod, int value, int charges)
    {
        var session = Session(Saved(FlaskBar, ManaFlask, 1, (mod, value)));
        Assert.Equal(charges, Assert.Single(session.Flasks).Item.Charges);
    }

    // Blood of the Warrior: "90% less Life Recovered".
    [Fact]
    public void Less_life_recovered_multiplies_the_flasks_recovery() =>
        Assert.Equal(5, Poe2FlaskRules.UseOf(new(1, 50, 0, 30, 60, 10), 0, new Dictionary<string, int> { ["local_flask_life_to_recover_+%_final"] = -90 }, null).Life, 6);

    // The same from the flask itself, drunk: a tenth of the twenty points.
    [Fact]
    public void A_flask_with_less_life_recovered_gives_a_tenth()
    {
        foreach (var (less, gained) in new[] { (false, 20), (true, 2) })
        {
            var session = Session(Saved(FlaskBar, LifeFlask, 0, less ? [(LessLife, -90)] : []));
            Set(session, "_playerLife", 5);
            Drink(session, 0, 0);
            Assert.Equal(5 + gained, LifeAt(session, 4));
        }
    }

    static byte[] PickUp(uint inventory, uint item) =>
        Convert.FromHexString("003900" + inventory.ToString("X8") + item.ToString("X8") + "00000000" + "FF" + "00" + "00");

    static byte[] Place(uint inventory, uint x) =>
        Convert.FromHexString("003800" + inventory.ToString("X8") + x.ToString("X8") + "00000000" + "00" + "FF" + "00" + "00");

    [Fact]
    public void A_flask_taken_off_the_flask_bar_loses_its_charges()
    {
        var session = Session();
        Assert.Equal(60, session.Flasks[0].Item.Charges);
        Assert.NotEmpty(session.Handle(PickUp(FlaskBar, session.Flasks[0].Id), 0));
        Assert.Equal(0, session.Held!.Item.Charges);
        Assert.NotEmpty(session.Handle(Place(FlaskBar, 0), 0));

        Assert.Null(session.Held);
        Assert.Equal([0, 60], session.Flasks.OrderBy(f => f.X).Select(f => f.Item.Charges));
        Assert.Empty(session.Handle(Convert.FromHexString("008C0000000000"), 0));   // nothing to drink
    }

    [Fact]
    public void A_flask_swapped_out_of_the_flask_bar_loses_its_charges()
    {
        var session = Session(Saved(FlaskBar, LifeFlask, 0), Saved(Main, LifeFlask, 3, (MoreCharges, 200)));
        session.Handle(PickUp(Main, session.MainInventory.Single().Id), 0);
        Assert.NotEmpty(session.Handle(Place(FlaskBar, 0), 0));

        Assert.Equal(0, session.Held!.Item.Charges);
        Assert.Equal(0, Assert.Single(session.Flasks).Item.Charges);
    }

    [Fact]
    public void A_flask_made_outside_a_flask_slot_has_no_charges() => Assert.Equal(0, Poe2Items.CreateFlask(LifeFlask).Charges);
}
