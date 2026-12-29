using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>The mods of flasks and charms, each at its lowest and highest roll on a real flask that the player drinks (or a charm that
/// triggers), against the same without it; and the player's own flask and charm stats. The expected amounts are worked out here
/// from the base's values and the mods' texts; the order of the item's factors is the client's item panel's (0x142b39d00 life,
/// 0x142b39de0 mana, 0x142b39f50 time, 0x142b3e350 charges a use).</summary>
public class ItemStatFlaskPoe2Tests(ITestOutputHelper output)
{
    const uint FlaskBar = 12;
    static Poe2Items.ItemType Type(string name) => ItemWorldPoe2.Types.Values.First(t => t.Name == name && t.Flask is not null);
    static byte[] Drink(int slot) => Convert.FromHexString("008C00" + slot.ToString("X8"));
    static double Nearest(double v) => Math.Floor(v + 0.5);

    static InstanceSessionPoe2 World(Poe2Items.ItemType type, SavedMod[] mods, (string, int)[]? player = null, int quality = 0, int x = 0, int life = 700, int mana = 220,
        IReadOnlyList<Poe2Monster>? monsters = null)
    {
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type, mods, quality: quality) with { InventoryId = FlaskBar, X = (byte)x }], monsters: monsters);
        foreach (var (id, v) in player ?? []) s.BonusPlayerStats[id] = v;
        s.CharmTriggers = true;
        s.Tick(0.5);
        s.SetPools(life: life, mana: mana);
        return s;
    }

    /// <param name="Life">What the use gave in all, without what the player regenerates in that time.</param>
    /// <param name="AtOnce">The part of it that came at once.</param>
    /// <param name="Seconds">When the last of it had come.</param>
    /// <param name="Other">What the use took from the other pool.</param>
    sealed record Drunk(double All, double AtOnce, double Seconds, double Other, int Charges, int Held);

    static Drunk Use(Poe2Items.ItemType type, SavedMod[] mods, (string, int)[]? player = null, int quality = 0, bool low = false)
    {
        bool mana = type.Flask!.Type == 2;
        var (with, without) = (World(type, mods, player, quality, mana ? 1 : 0, low ? 1 : 700, low ? 1 : 175), World(type, mods, player, quality, mana ? 1 : 0, low ? 1 : 700, low ? 1 : 175));
        int Pool(InstanceSessionPoe2 s, bool m) => m ? s.PlayerMana : s.PlayerLife;
        int held = with.Flasks.Single().Item.Charges;
        with.Handle(Drink(mana ? 1 : 0), 1);
        with.Tick(1);
        without.Tick(1);
        int taken = held - with.Flasks.Single().Item.Charges;      // at once: a flask may fill itself while it works
        double Gain() => Pool(with, mana) - Pool(without, mana);
        double other = Pool(without, !mana) - Pool(with, !mana), atOnce = Gain(), seconds = 0, last = atOnce;
        for (double t = 1; t < 12; t += 1 / 60.0)
        {
            with.Tick(t);
            without.Tick(t);
            if (Gain() > last) (last, seconds) = (Gain(), t - 1);
        }
        return new(last, atOnce, seconds, other, taken, held);
    }

    // Belly of the Beast: a life flask gives all of it at once; a mana flask takes its time.
    [Fact]
    public void Life_flasks_recover_at_once_with_the_stat()
    {
        if (!ItemWorldPoe2.Ready) return;
        (string, int)[] stat = [("life_flask_recovery_is_instant", 1)];
        Poe2Items.ItemType life = Type("Lesser Life Flask"), mana = Type("Lesser Mana Flask");
        var (slow, fast) = (Use(life, []), Use(life, [], stat));
        Assert.True(slow.AtOnce < slow.All / 2);
        Assert.Equal((slow.All, slow.All), (fast.AtOnce, fast.All));
        Assert.True(Use(mana, [], stat) is var m && m.AtOnce < m.All / 2);
    }

    [Theory]
    [InParts(3)]
    [Trait("Speed", "Slow")]
    public void Every_flask_prefix_and_charge_suffix_changes_a_use_by_its_amount(int part, int parts)
    {
        if (!ItemWorldPoe2.Ready) return;
        var faults = new List<string>();
        int n = 0;
        foreach (var type in new[] { Type("Greater Life Flask"), Type("Greater Mana Flask") })
        {
            var flask = type.Flask!;
            bool mana = flask.Type == 2;
            Parallel.ForEach(InPartsAttribute.Of(ItemWorldPoe2.Mods.Mods.Where(m => m.Domain == 2 && !m.Stats.Any(s => s.Id.StartsWith("charm_") || s.Id == "local_charm_duration_+%")
                && m.SpawnWeights.First(w => w.Tag == "default" || w.Tag == (mana ? "mana_flask" : "life_flask")).Weight > 0), part, parts), new ParallelOptions { MaxDegreeOfParallelism = 8 }, mod =>
            {
                foreach (bool high in new[] { false, true })
                    foreach (bool low in new[] { false, true })
                    {
                        // A modifier without a range has one use to measure, not two.
                        if (high && mod.Stats.All(s => s.Min == s.Max)) { Interlocked.Increment(ref n); continue; }
                        var values = mod.Stats.Select(s => high ? s.Max : s.Min).ToList();
                        int Of(string id) => mod.Stats.Select((s, i) => s.Id == id ? values[i] : 0).Sum();
                        var used = Use(type, [new SavedMod(mod.Hash, values)], low: low);
                        Interlocked.Increment(ref n);
                        double all = Nearest((mana ? flask.ManaPerUse : flask.LifePerUse)
                                * (100 + Of("local_flask_amount_to_recover_+%") + Of(mana ? "local_flask_mana_to_recover_+%" : "local_flask_life_to_recover_+%")) / 100.0)
                            * (100 + (low ? Of(mana ? "local_flask_amount_to_recover_+%_when_on_low_mana" : "local_flask_amount_to_recover_+%_when_on_low_life") : 0)) / 100.0;
                        double atOnce = Of("local_flask_recovers_instantly") != 0 ? all : all * Of("local_flask_recovery_amount_%_to_recover_instantly") / 100;
                        double seconds = atOnce == all ? 0 : Nearest(flask.RecoveryTenths * 100.0 / (100 + Of("local_flask_recovery_speed_+%"))) / 10;
                        // A pool of 1 cannot pay; the cost leaves the player alive. Whole points of it.
                        double other = low ? 0 : (int)(all * Of(mana ? "local_flask_removes_%_of_mana_recovery_from_life_on_use" : "local_flask_removes_%_of_life_recovery_from_mana_on_use") / 100);
                        int perUse = (int)(flask.PerCharge * (100 + Of("local_charges_used_+%")) / 100.0 + 1e-6), held = flask.MaxCharges * (100 + Of("local_max_charges_+%")) / 100;
                        if (Math.Abs(used.All - all) > 1.01 || Math.Abs(used.AtOnce - atOnce) > 1.01 || Math.Abs(used.Seconds - seconds) > 0.1
                            || !low && Math.Abs(used.Other - other) > 1.01 || used.Charges != perUse || used.Held != held)
                            lock (faults) faults.Add($"{mod.Id} {string.Join(",", values)}{(low ? " low" : "")} on {type.Name}: {used} instead of {all}, {atOnce}, {seconds} s, {other}, {perUse}, {held}");
                    }
            });
        }
        output.WriteLine($"{n} measured");
        Assert.True(faults.Count == 0, $"{faults.Count} of {n}: {string.Join("\n", faults.Take(30))}");
        if (InPartsAttribute.Together(nameof(Every_flask_prefix_and_charge_suffix_changes_a_use_by_its_amount), part, parts, n) is { } all) Assert.True(all[0] >= 150, $"only {all[0]} measured");
    }

    [Theory]
    [InlineData(20, 0, 0, 180)]      // 150 x 1.20
    [InlineData(20, 50, 0, 270)]     // x 1.50 x 1.20: quality is a factor of its own
    [InlineData(20, 50, 10, 297)]    // the player's 10 % once more on the item's 270
    public void Quality_the_flasks_mods_and_the_players_stats_multiply(int quality, int amount, int player, double expected)
    {
        if (!ItemWorldPoe2.Ready) return;
        var used = Use(Type("Greater Life Flask"), amount == 0 ? [] : [ItemWorldPoe2.With(("local_flask_amount_to_recover_+%", amount))], [("flask_life_to_recover_+%", player)], quality);
        Assert.InRange(used.All, expected - 1.01, expected + 1.01);
    }

    [Theory]
    [InlineData("flask_life_to_recover_+%", 20, false, 1.2, 1, 10)]
    [InlineData("flask_mana_to_recover_+%", 20, true, 1.2, 1, 10)]
    [InlineData("flask_life_and_mana_to_recover_+%", 20, false, 1.2, 1, 10)]
    [InlineData("flask_life_and_mana_to_recover_+%", 20, true, 1.2, 1, 10)]
    [InlineData("flask_life_recovery_rate_+%", 25, false, 1, 1.25, 10)]
    [InlineData("flask_mana_recovery_rate_+%", 25, true, 1, 1.25, 10)]
    [InlineData("flask_charges_used_+%", -20, false, 1, 1, 8)]
    [InlineData("flask_charges_used_+%", -20, true, 1, 1, 8)]
    [InlineData("flasks_%_chance_to_not_consume_charges", 100, false, 1, 1, 0)]
    [InlineData("flasks_%_chance_to_not_consume_charges", 100, true, 1, 1, 0)]
    public void The_players_stats_change_a_use(string stat, int value, bool mana, double amount, double rate, int charges)
    {
        if (!ItemWorldPoe2.Ready) return;
        var type = Type(mana ? "Greater Mana Flask" : "Greater Life Flask");
        var used = Use(type, [], [(stat, value)]);
        double all = (mana ? 90 : 150) * amount, seconds = type.Flask!.RecoveryTenths / 10.0 / rate;
        Assert.InRange(used.All, all - 1.01, all + 1.01);
        Assert.InRange(used.Seconds, seconds - 0.1, seconds + 0.1);
        Assert.Equal(charges, used.Charges);
    }

    // The charges of a flask or charm that is empty at 1 s, a minute later.
    static int AfterAMinute(Poe2Items.ItemType type, SavedMod[] mods, params (string, int)[] player)
    {
        bool mana = type.Flask!.Type == 2, charm = type.Flask.Type == 3;
        var s = World(type, mods, player, x: charm ? 2 : mana ? 1 : 0);
        if (player.Any(p => p.Item1.Contains("any_flask"))) s.ChargeRandom = new Random(1);
        Empty(s, type, 1);
        for (double t = 1; t <= 61.01; t += 0.5) s.Tick(t);
        return s.Flasks.Single().Item.Charges;
    }

    static void Empty(InstanceSessionPoe2 s, Poe2Items.ItemType type, double at)
    {
        if (type.Flask!.Type == 3) s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, at);
        else while (s.Flasks.Single().Item.Charges >= type.Flask.PerCharge)
        {
            int before = s.Flasks.Single().Item.Charges;
            s.SetPools(life: 1, mana: 1);
            s.Handle(Drink(type.Flask.Type == 2 ? 1 : 0), at);
            if (s.Flasks.Single().Item.Charges == before) break;
        }
        Assert.InRange(s.Flasks.Single().Item.Charges, 0, type.Flask.PerCharge - 1);
    }

    // The lab's record has each change of a flask's charges, and nothing while they stay.
    [Fact]
    public void The_record_tells_the_charges()
    {
        if (!ItemWorldPoe2.Ready) return;
        var type = Type("Greater Mana Flask");
        var s = World(type, [], [("generate_x_charges_for_any_flask_per_minute", 60)], x: 1);
        var told = new List<string>();
        s.MonsterTrace = l => { if (l.StartsWith("lab-flask ")) told.Add(l); };
        s.Tick(0.5);
        int full = s.Flasks.Single().Item.Charges;
        s.Tick(0.9);
        Assert.Equal([$"lab-flask 1 {full}"], told);
        Empty(s, type, 1);
        told.Clear();
        for (double t = 1.1; t <= 11.15; t += 0.1) s.Tick(t);
        int now = s.Flasks.Single().Item.Charges;
        output.WriteLine($"{full}, then {now}: {string.Join(" ", told)}");
        Assert.InRange(told.Count, 9, 12);      // one at the emptying, then one a second
        Assert.Equal($"lab-flask 1 {now}", told[^1]);
    }

    [Theory]
    [InlineData("generate_x_charges_for_life_flasks_per_minute", true, false, false)]
    [InlineData("generate_x_charges_for_mana_flasks_per_minute", false, true, false)]
    [InlineData("generate_x_charges_for_life_and_mana_flasks_per_minute", true, true, false)]
    [InlineData("generate_x_charges_for_any_flask_per_minute", true, true, false)]
    [InlineData("generate_x_charges_for_charms_per_minute", false, false, true)]
    public void Charges_come_by_the_minute(string stat, bool life, bool mana, bool charm)
    {
        if (!ItemWorldPoe2.Ready) return;
        foreach (var (name, gains) in new[] { ("Greater Life Flask", life), ("Greater Mana Flask", mana), ("Thawing Charm", charm) })
        {
            int none = AfterAMinute(Type(name), []), some = AfterAMinute(Type(name), [], (stat, 12));
            // "Any Flask": by chance to one drawn from all, here the only one.
            if (gains && stat.Contains("any")) Assert.InRange(some - none, 3, 25);
            else Assert.True(some - none == (gains ? 12 : 0), $"{name}: {none} -> {some}");
        }
        if (stat.Contains("any"))
            Assert.InRange(AfterAMinute(Type("Greater Life Flask"), [ItemWorldPoe2.With(("local_flask_gain_X_charges_every_minute", 12))]) - AfterAMinute(Type("Greater Life Flask"), []), 12, 12);
    }

    // The charges an empty flask or charm has after one rare monster's death.
    static int AfterAKill(Poe2Items.ItemType type, SavedMod[] mods, params (string, int)[] player)
    {
        var rare = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(205, 200, 1, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare });
        var s = World(type, mods, player, x: type.Flask!.Type == 3 ? 2 : type.Flask.Type == 2 ? 1 : 0, monsters: [rare]);
        Empty(s, type, 1);
        int before = s.Flasks.Single().Item.Charges;
        s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.PunchId, s.MonsterId(0), 205, 200), 1.1);
        s.Handle(Convert.FromHexString("01AC00"), 1.12);
        for (double t = 1.12; t < 4 && s.MonsterLife(0) > 0; t += 1 / 60.0) s.Tick(t);
        Assert.Equal(0, s.MonsterLife(0));
        return s.Flasks.Single().Item.Charges - before;
    }

    // "Gains {0} Charges per Second" in hundredths of a minute's: a minute gives the stat's own number, for each kind.
    [Fact]
    public void A_flask_gains_its_charges_by_itself()
    {
        if (!ItemWorldPoe2.Ready) return;
        int n = 0;
        foreach (var mod in ItemWorldPoe2.Mods.Mods.Where(m => m.Domain == 2 && m.Stats is [{ Id: "local_flask_gain_X_charges_every_minute" }]))
            foreach (int value in new[] { mod.Stats[0].Min, mod.Stats[0].Max }.Distinct())
                foreach (var type in new[] { Type("Greater Life Flask"), Type("Greater Mana Flask"), Type("Thawing Charm") })
                {
                    int Gained(SavedMod[] mods)
                    {
                        var s = World(type, mods, x: type.Flask!.Type == 3 ? 2 : type.Flask.Type == 2 ? 1 : 0);
                        Empty(s, type, 1);
                        int before = s.Flasks.Single().Item.Charges;
                        for (int k = 1; k <= 1200; k++) s.Tick(1 + k / 20.0);
                        return s.Flasks.Single().Item.Charges - before;
                    }
                    n++;
                    int room = type.Flask!.MaxCharges;
                    Assert.Equal(Math.Min(value, room), Math.Min(Gained([new SavedMod(mod.Hash, [value])]) - Gained([]), room));
                }
        output.WriteLine($"{n} measured");
        Assert.True(n >= 6, $"only {n} measured");
    }

    [Theory]
    [InlineData("flask_charges_gained_+%", 20, 12, 12, 2)]
    [InlineData("life_flask_charges_gained_+%", 20, 12, 10, 2)]
    [InlineData("mana_flask_charges_gained_+%", 20, 10, 12, 2)]
    [InlineData("charm_charges_gained_+%", 60, 10, 10, 4)]
    public void A_kill_gives_more_charges(string stat, int value, int life, int mana, int charm)
    {
        if (!ItemWorldPoe2.Ready) return;
        Assert.Equal((10, 10, 2), (AfterAKill(Type("Greater Life Flask"), []), AfterAKill(Type("Greater Mana Flask"), []), AfterAKill(Type("Thawing Charm"), [])));
        Assert.Equal((life, mana, charm), (AfterAKill(Type("Greater Life Flask"), [], (stat, value)), AfterAKill(Type("Greater Mana Flask"), [], (stat, value)), AfterAKill(Type("Thawing Charm"), [], (stat, value))));
    }

    [Fact]
    public void The_flasks_own_charge_mods_count_on_a_kill()
    {
        if (!ItemWorldPoe2.Ready) return;
        Assert.Equal(13, AfterAKill(Type("Greater Life Flask"), [ItemWorldPoe2.With(("local_charges_added_+%", 30))]));
        // The roll is just under 1: only a sure chance gives the charge.
        Assert.Equal(10, AfterAKill(Type("Greater Life Flask"), [ItemWorldPoe2.With(("local_%_chance_to_gain_flask_charge_on_kill", 30))]));
        Assert.Equal(11, AfterAKill(Type("Greater Life Flask"), [ItemWorldPoe2.With(("local_%_chance_to_gain_flask_charge_on_kill", 100))]));
    }

    [Fact]
    public void Every_charm_mod_and_the_players_charm_stats()
    {
        if (!ItemWorldPoe2.Ready) return;
        var charm = Type("Thawing Charm");
        // The life and mana it gave, its guard, how long it ran and the charges it took.
        static (double Life, double Mana, double Guard, double Seconds, int Charges) Trigger(Poe2Items.ItemType type, SavedMod[] mods, int quality, params (string, int)[] player)
        {
            var s = World(type, mods, player, quality, x: 2, life: 100, mana: 20);
            var (life, mana, held) = (s.PlayerLife, s.PlayerMana, s.Flasks.Single().Item.Charges);
            s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 0.5);
            double end = 0.5;
            while (end < 20 && s.CharmActive(2, 0, end)) end += 0.01;
            return (s.PlayerLife - life, s.PlayerMana - mana, s.PlayerGuard(0.6), end - 0.5, held - s.Flasks.Single().Item.Charges);
        }
        var faults = new List<string>();
        int n = 0;
        void Check(string what, (double, double, double, double Seconds, int) got, (double, double, double, double Seconds, int) expected)
        {
            n++;
            if (got with { Seconds = 0 } != expected with { Seconds = 0 } || Math.Abs(got.Seconds - expected.Seconds) > 0.02) faults.Add($"{what}: {got} instead of {expected}");
        }
        Check("plain", Trigger(charm, [], 0), (0, 0, 0, 3, 40));
        foreach (var mod in ItemWorldPoe2.Mods.Mods.Where(m => m.Domain == 2 && m.Stats.Any(s => s.Id.StartsWith("charm_") || s.Id == "local_charm_duration_+%")))
            foreach (bool high in new[] { false, true })
            {
                var values = mod.Stats.Select(s => high ? s.Max : s.Min).ToList();
                int Of(string id) => mod.Stats.Select((s, i) => s.Id == id ? values[i] : 0).Sum();
                Check($"{mod.Id} {string.Join(",", values)}", Trigger(charm, [new(mod.Hash, values)], 0),
                    (Of("charm_recover_X_life_when_used"), Math.Min(Of("charm_recover_X_mana_when_used"), 100_000), Of("charm_gain_X_guard_for_duration"), Nearest(30 * (100 + Of("local_charm_duration_+%")) / 100.0) / 10, 40));
            }
        Check("quality", Trigger(charm, [], 20), (0, 0, 0, 3.6, 40));
        Check("charm_duration_+%", Trigger(charm, [], 0, ("charm_duration_+%", 20)), (0, 0, 0, 3.6, 40));
        Check("charm_charges_used_+%", Trigger(charm, [], 0, ("charm_charges_used_+%", -20)), (0, 0, 0, 3, 32));
        Check("charms_%_chance_to_not_consume_charges", Trigger(charm, [], 0, ("charms_%_chance_to_not_consume_charges", 100)), (0, 0, 0, 3, 0));
        Check("charms_use_no_charges", Trigger(charm, [], 0, ("charms_use_no_charges", 1)), (0, 0, 0, 3, 0));
        output.WriteLine($"{n} measured");
        Assert.True(faults.Count == 0, $"{faults.Count} of {n}: {string.Join("\n", faults.Take(30))}");
        Assert.True(n >= 50, $"only {n} measured");
    }

    // "{0}% of Flask Recovery applied Instantly" (a belt), beside the flask's own.
    [Theory]
    [InlineData(20, 0, false, 30)]      // of 150 life
    [InlineData(20, 50, false, 105)]
    [InlineData(20, 0, true, 18)]       // of 90 mana
    public void The_players_share_of_recovery_comes_at_once(int player, int own, bool mana, double atOnce)
    {
        if (!ItemWorldPoe2.Ready) return;
        SavedMod[] mods = own == 0 ? [] : [ItemWorldPoe2.With(("local_flask_recovery_amount_%_to_recover_instantly", own))];
        var used = Use(Type(mana ? "Greater Mana Flask" : "Greater Life Flask"), mods, [("flask_recovery_amount_%_to_recover_instantly", player)]);
        Assert.InRange(used.AtOnce, atOnce - 1.01, atOnce + 1.01);
        Assert.InRange(used.All, (mana ? 90 : 150) - 1.01, (mana ? 90 : 150) + 1.01);
    }
}
