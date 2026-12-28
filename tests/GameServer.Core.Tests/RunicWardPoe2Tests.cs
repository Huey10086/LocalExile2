using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Runic Ward: the maximum by the client's formula, what it takes and when, and how it comes back
/// (InstanceSessionPoe2.Ward.cs).</summary>
public class RunicWardPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static Dictionary<string, int> Stats(params (string Id, int Value)[] stats) => stats.ToDictionary(s => s.Id, s => s.Value);

    static int Maximum(params (string, int)[] stats) => Bench.World(Bench.Plain, Stats(stats)).MaximumWard;

    [Fact]
    public void The_maximum_follows_the_clients_calculator()
    {
        if (!Ready) return;
        Assert.Equal(0, Maximum());
        // The values the client's 0x14264c310 gave for the same inputs.
        Assert.Equal(134, Maximum(("base_maximum_ward", 101), ("maximum_ward_+%", 33)));
        int life = Bench.World(Bench.Plain).Sheet.MaximumLife;
        Assert.InRange(Maximum(("base_maximum_ward", 100), ("base_maximum_life_%_to_gain_as_maximum_ward", 10)), 100 + life / 10 - 1, 100 + life / 10 + 1);
    }

    // A foe that hits for 1000 before anything is mitigated, on a player with this much of each pool; until its first hit.
    static (InstanceSessionPoe2 Session, double At, List<byte[]> Sent) Hit(int life, int shield, int ward, params (string, int)[] more)
    {
        var stats = Stats([("base_maximum_life", 5000), ("base_maximum_energy_shield", 5000), ("base_maximum_ward", 2000), ("base_evasion_rating", -1_000_000),
            ("life_regeneration_rate_+%", -100_000), ("ward_regeneration_rate_+%", -100_000), .. more]);
        var (s, t) = Bench.Enter(new Bench.Scene("hit", Foe: new(1000)), stats);
        s.SetPools(life: life, shield: shield, ward: ward, lostAt: t + 60);
        var sent = new List<byte[]>();
        for (double end = t + 10; t < end && s.LastDefence == InstanceSessionPoe2.DefenceOutcome.None;) sent.AddRange(s.Tick(t += 1 / 30.0));
        return (s, t, sent);
    }

    [Theory]
    [InlineData(5000, 0, 2000, 4000, 0, 2000)]    // life enough: the ward is not touched
    [InlineData(1001, 0, 2000, 1, 0, 2000)]       // 1 life left: not fatal
    [InlineData(1000, 0, 2000, 1, 0, 1999)]       // fatal by one point
    [InlineData(300, 0, 2000, 1, 0, 1299)]
    [InlineData(300, 400, 2000, 1, 0, 1699)]      // the energy shield first
    [InlineData(1, 0, 2000, 1, 0, 1000)]
    [InlineData(300, 0, 701, 1, 0, 0)]            // just enough
    [InlineData(300, 0, 700, 0, 0, 0)]            // one too few: dead
    [InlineData(300, 0, 0, 0, 0, 0)]
    public void It_takes_only_what_would_kill(int life, int shield, int ward, int lifeAfter, int shieldAfter, int wardAfter)
    {
        if (!Ready) return;
        var (s, _, sent) = Hit(life, shield, ward);
        Assert.Equal((lifeAfter, shieldAfter, wardAfter), (s.PlayerLife, s.PlayerEnergyShield, s.PlayerWard));
        byte[] update = InstanceCombatPoe2.LifeUpdate(s.PlayerId, wardAfter, InstanceCombatPoe2.WardPool);
        Assert.Equal(wardAfter != ward, sent.Any(m => m.SequenceEqual(update)));
    }

    [Fact]
    public void Damage_can_be_made_to_pass_it()
    {
        if (!Ready) return;
        var (s, _, _) = Hit(300, 0, 2000, ("damage_cannot_be_taken_from_ward", 1));
        Assert.Equal((0, 2000), (s.PlayerLife, s.PlayerWard));
    }

    [Fact]
    public void Damage_over_time_is_taken_too()
    {
        if (!Ready) return;
        var (s, t) = Bench.Enter(Bench.Plain, Stats(("base_maximum_ward", 2000), ("ward_regeneration_rate_+%", -100_000), ("life_regeneration_rate_+%", -100_000)));
        s.SetPools(life: 50);
        s.LayGround(new GroundSpecPoe2("CausticCloud", 0, s.PlayerCellAt(t), 10, 2, Hostile: true, Dot: [(Poe2DamageType.Physical, 300)]), t);
        Bench.Play(s, t, t + 1);
        Assert.Equal(1, s.PlayerLife);
        Assert.InRange(s.PlayerWard, 2000 - 260, 2000 - 230);
    }

    static double PerSecond(int maximum, params (string, int)[] more)
    {
        var (s, t) = Bench.Enter(Bench.Plain, Stats([("base_maximum_ward", maximum), .. more]));
        Bench.Play(s, t, t);
        s.SetPools(ward: 100);
        Bench.Play(s, t, t + 2);
        return (s.PlayerWard - 100) / 2.0;
    }

    [Fact]
    public void It_regenerates_five_percent_a_second_and_by_its_increases()
    {
        if (!Ready) return;
        Assert.InRange(PerSecond(2000), 99, 100.5);
        Assert.InRange(PerSecond(2000, ("ward_regeneration_rate_+%", 40)), 139, 140.5);
        Assert.InRange(PerSecond(2000, ("ward_regeneration_rate_+%", 40), ("ward_regeneration_rate_is_doubled", 1)), 279, 280.5);
        Assert.Equal(0, PerSecond(2000, ("cannot_recover_ward", 1)));
    }

    [Fact]
    public void A_hit_does_not_stop_the_regeneration_and_the_maximum_does()
    {
        if (!Ready) return;
        var (s, t) = Bench.Enter(new Bench.Scene("hit", Foe: new(10)), Stats(("base_maximum_life", 5000), ("base_maximum_ward", 2000), ("base_evasion_rating", -1_000_000)));
        Bench.Play(s, t, t);
        s.SetPools(ward: 1000);
        Bench.Play(s, t, t + 5);
        Assert.NotEqual(InstanceSessionPoe2.DefenceOutcome.None, s.LastDefence);
        Assert.InRange(s.PlayerWard, 1490, 1500);
        Bench.Play(s, t + 5, t + 12);
        Assert.Equal(2000, s.PlayerWard);
    }

    [Fact]
    public void A_runeforged_armour_gives_its_ward_with_local_mods_and_quality()
    {
        if (!Ready || !ItemWorldPoe2.Ready) return;
        var body = ItemWorldPoe2.Types.Values.Where(t => t.Armour is { Ward: > 0 } && t.ClassName == "Body Armour" && Item.CanSerialize(t.Components)).MaxBy(t => t.Armour!.Ward)!;
        int Worn(int quality, params SavedMod[] mods) => ItemWorldPoe2.World([ItemWorldPoe2.Item(body, mods, quality: quality) with
            { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) }]).MaximumWard;
        int own = body.Armour!.Ward;
        Assert.Equal(550, own);
        Assert.Equal(own, Worn(0));
        Assert.Equal((int)Math.Round(own * 1.2, MidpointRounding.AwayFromZero), Worn(20));
        Assert.InRange(Worn(20, ItemWorldPoe2.With(("local_ward_+%", 30))), own * 1.2 * 1.3 - 1, own * 1.2 * 1.3 + 1);
        // A Greater Ward Rune's +25 before both, also on a base without ward of its own.
        var rune = ItemWorldPoe2.Types.Values.Single(t => t.Name == "Greater Ward Rune");
        int Runed(Poe2Items.ItemType type) => ItemWorldPoe2.World([ItemWorldPoe2.Item(type, quality: 20, sockets: [rune.Hash]) with
            { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) }]).MaximumWard;
        Assert.Equal((int)Math.Round((own + 25) * 1.2, MidpointRounding.AwayFromZero), Runed(body));
        Assert.Equal(30, Runed(ItemWorldPoe2.Plain("Body Armour")));
        var plain = ItemWorldPoe2.Plain("Body Armour");
        Assert.Equal(0, ItemWorldPoe2.World([ItemWorldPoe2.Item(plain) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) }]).MaximumWard);
    }

    [Fact]
    public void The_sheet_and_the_record_carry_it()
    {
        if (!Ready) return;
        var s = Bench.World(Bench.Plain, Stats(("base_maximum_ward", 2000)));
        Assert.Contains((Poe2CharacterStats.MaximumWard, 2000), s.Sheet.Stats);
        // In the Life component the ward is the pool after energy shield (18 bytes), rage (14) and 1.0's own (14).
        byte[] none = new PlayerObjectPoe2(1, 1, Life: 0x11111111, EnergyShield: 0x22222222, Stats: [(Poe2CharacterStats.WardRecoveryPerMinute, 0x44444444)]).Blob(), some = new PlayerObjectPoe2(1, 1, Life: 0x11111111, EnergyShield: 0x22222222, Stats: [(Poe2CharacterStats.MaximumWard, 0x33333333)]).Blob();
        Assert.Equal(none.Length, some.Length);
        int ward = none.AsSpan().IndexOf(new byte[] { 0x22, 0x22, 0x22, 0x22 }) + 18 + 14 + 14;
        Assert.Equal(0x33333333, BitConverter.ToInt32(some, ward));
        Assert.Equal(0, BitConverter.ToInt32(none, ward));
    }

    [Fact]
    public void Stats_that_ask_for_the_ward()
    {
        if (!Ready) return;
        double Of(string probe, int? ward, string stat, int value) => Bench.Probes[probe](Bench.Plain with { Before = (s, t) => { if (ward is { } w) s.SetPools(ward: w); return t; } },
            Stats(("base_maximum_ward", 1009), ("ward_regeneration_rate_+%", -100_000), (stat, value)));
        const string low = "armour_and_evasion_rating_+%_while_on_low_ward";
        Assert.Equal(Of("evasion", 353, low, 0) * 1.4, Of("evasion", 353, low, 40), 4);
        Assert.Equal(Of("evasion", 354, low, 0), Of("evasion", 354, low, 40));
        Assert.Equal(Of("stun threshold", null, "stun_threshold_+_per_10_maximum_ward", 0) + 200, Of("stun threshold", null, "stun_threshold_+_per_10_maximum_ward", 2), 4);
        const string deflection = "+_deflection_rating_per_10_maximum_ward";
        Assert.Equal(Of("deflection", null, deflection, 0) + 300, Of("deflection", null, deflection, 3), 4);
        Assert.Equal(Of("life", null, "maximum_life_+%_final_from_caster_weapon_runic_ward_socketable", 0) * 0.8,
            Of("life", null, "maximum_life_+%_final_from_caster_weapon_runic_ward_socketable", -20), 0);
    }

    [Fact]
    public void Mana_regeneration_flasks_and_the_energy_shields_recharge_with_it()
    {
        if (!Ready) return;
        // Mana's own rate, even with the mana full.
        double none = PerSecond(2000), both = PerSecond(2000, ("base_maximum_mana", 20_000), ("recover_ward_as_well_as_mana_from_mana_regeneration", 1));
        int mana = Bench.World(Bench.Plain, Stats(("base_maximum_mana", 20_000))).Sheet.MaximumMana;
        Assert.InRange(both - none, mana * InstanceSessionPoe2.ManaRegenPerSecond - 1.5, mana * InstanceSessionPoe2.ManaRegenPerSecond + 1.5);

        double Shield(params (string, int)[] more)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats([("base_maximum_energy_shield", 10_000), ("base_maximum_ward", 1009), .. more]));
            Bench.Play(s, t, t);
            s.SetPools(shield: 100, lostAt: t - 60);
            Bench.Play(s, t, t + 1);
            return s.PlayerEnergyShield - 100;
        }
        double plain = Shield();
        Assert.InRange(plain, 1, 9000);
        Assert.InRange(Shield(("energy_shield_recharge_rate_+%_per_X_maximum_ward", 20)) / plain, 1.49, 1.51);   // whole twenties: 50
    }

    // The roll's use without a target, 30 cells east, held into a sprint.
    static double IntoSprint(InstanceSessionPoe2 s, double t)
    {
        s.Handle(Convert.FromHexString("00630080B400000000"), t);
        s.Handle(Convert.FromHexString("01A500" + Poe2StartingSkills.DodgeRollId.ToString("X8") + "0400FF00" + 30.ToString("X8") + 0.ToString("X8")), t + 0.05);
        for (double end = t + 3; t < end && !s.Sprinting;) t = Bench.Play(s, t, t + 1 / 30.0);
        Assert.True(s.Sprinting);
        return t;
    }

    [Theory]
    [InlineData(true, 140)]
    [InlineData(false, 100)]
    public void It_regenerates_faster_in_a_sprint(bool sprint, double expected)
    {
        if (!Ready) return;
        var (s, t) = Bench.Enter(Bench.Plain, Stats(("base_maximum_ward", 2000), ("ward_regeneration_rate_+%_while_sprinting", 40)));
        t = sprint ? IntoSprint(s, t) : Bench.Play(s, t, t + 1);
        s.SetPools(ward: 100);
        Bench.Play(s, t, t + 1);
        Assert.Equal(sprint, s.Sprinting);
        Assert.InRange(s.PlayerWard - 100, expected - 6, expected + 6);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_block_recovers_it(bool blocks)
    {
        if (!Ready) return;
        string shield = PresetWorldPoe2.Items.Values.First(t => t.ClassName == "TowerShield" && Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components)).Id;
        var (s, t) = Bench.Enter(new Bench.Scene("block", OffHand: shield, Foe: new(1000)), Stats(("base_maximum_life", 100_000), ("base_maximum_ward", 2000), ("ward_regeneration_rate_+%", -100_000),
            ("maximum_block_chance_override", 100), ("global_no_attribute_requirements", 1), ("block_chance_+%", blocks ? 100_000 : -100_000), ("recover_X_ward_on_block", 15)));
        s.SetPools(ward: 100);
        for (double end = t + 10; t < end && s.LastDefence == InstanceSessionPoe2.DefenceOutcome.None;) t = Bench.Play(s, t, t + 1 / 30.0);
        Assert.Equal(blocks ? InstanceSessionPoe2.DefenceOutcome.Blocked : InstanceSessionPoe2.DefenceOutcome.Hit, s.LastDefence);
        Assert.Equal(blocks ? 115 : 100, s.PlayerWard);
    }

    [Fact]
    public void A_life_flask_and_a_charm_recover_it()
    {
        if (!Ready || !ItemWorldPoe2.Ready) return;
        var body = ItemWorldPoe2.Types.Values.Where(t => t.Armour is { Ward: > 0 } && t.ClassName == "Body Armour" && Item.CanSerialize(t.Components)).MaxBy(t => t.Armour!.Ward)!;
        InstanceSessionPoe2 World(string flask, byte x, params (string Id, int Value)[] stats)
        {
            var type = ItemWorldPoe2.Types.Values.First(t => t.Name == flask && t.Flask is not null);
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(body) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) }, ItemWorldPoe2.Item(type) with { InventoryId = 12, X = x }]);
            foreach (var (id, v) in stats.Append(("ward_regeneration_rate_+%", -100_000))) s.BonusPlayerStats[id] = v;
            s.CharmTriggers = true;
            s.Tick(0.5);
            s.SetPools(life: 1, ward: 10);
            return s;
        }
        int Flask(params (string, int)[] stats)
        {
            var s = World("Greater Life Flask", 0, stats);
            s.Handle(Convert.FromHexString("008C0000000000"), 1);
            for (double t = 1; t < 12; t += 1 / 30.0) s.Tick(t);
            return s.PlayerWard - 10;
        }
        int all = Flask(("life_recovery_from_flasks_also_recovers_ward_%", 100)), some = Flask(("life_recovery_from_flasks_also_recovers_ward_%", 25));
        Assert.Equal(0, Flask());
        Assert.InRange(all, 100, 539);
        Assert.InRange(some, all * 0.25 - 1, all * 0.25 + 1);

        int Charm(params (string, int)[] stats)
        {
            var s = World("Thawing Charm", 2, stats);
            s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 0.5);
            Assert.True(s.CharmActive(2, 0, 0.6));
            return s.PlayerWard - 10;
        }
        Assert.Equal((0, 40), (Charm(), Charm(("recover_X_ward_on_charm_use", 40))));
    }

    [Fact]
    public void Damage_is_gained_as_fire_while_it_is_missing()
    {
        if (!Ready) return;
        double Of(int ward, int value) => Bench.Probes["mace hit"](Bench.Plain with { Before = (s, t) => { s.SetPools(ward: ward); return t; } },
            Stats(("base_maximum_ward", 1000), ("ward_regeneration_rate_+%", -100_000), ("attack_minimum_added_physical_damage", 10_000), ("attack_maximum_added_physical_damage", 10_000), ("non_skill_base_all_damage_%_to_gain_as_fire_while_missing_ward", value)));
        double plain = Of(999, 0);
        Assert.True(plain > 5000);
        Assert.Equal(1.5, Of(999, 50) / plain, 3);
        Assert.Equal(plain, Of(1000, 50));
    }

    [Fact]
    public void The_body_armours_defences_give_it_by_whole_fives()
    {
        if (!Ready) return;
        var row = Poe2Classes.Of(CharacterClass.Warrior);
        int Of(params (string, int)[] stats) => Poe2CharacterStats.For(row, 90, stats.Select(s => (s.Item1, 0u, s.Item2))).MaximumWard;
        const string both = "ward_+_per_armour_and_evasion_rating_on_body_armour", shield = "ward_+_per_maximum_energy_shield_on_body_armour";
        Assert.Equal(2 * 40, Of((Poe2CharacterStats.BodyArmourArmour, 104), (Poe2Spirit.BodyArmourEvasion, 100), (both, 2)));
        Assert.Equal(3 * 20, Of((Poe2Spirit.BodyArmourEnergyShield, 104), (shield, 3)));
        Assert.Equal(0, Of((both, 2), (shield, 3)));
    }
}
