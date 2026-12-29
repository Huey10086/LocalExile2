using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A monster's energy shield (Agents/docs/poe2-damage-order.md, "A monster's energy shield"). The monster is a Lightning Wraith of
/// level 9: 58 x 160 % = 92.8, cut to 92; 35 % of it, 32.2, cut to 32, is its shield and 60 its life. The expected numbers are worked out
/// by hand from these.</summary>
[Collection(SharedState.Name)]
public class MonsterShieldPoe2Tests
{
    const string Id = "Metadata/Monsters/Wraith/WraithSpookyLightning";
    static readonly Poe2Monsters.LevelStats Level9 = new(9, 58, 19.02, 96, 67, 77, 26);

    internal static Poe2Monster Wraith(MonsterRarity rarity = MonsterRarity.Normal, bool shields = true, int ratio = 35)
    {
        bool was = Poe2Monsters.EnergyShields;
        Poe2Monsters.EnergyShields = shields;
        try
        {
            var variety = new Poe2Monsters.Variety(Id, 1736, [.. MonsterObjectPoe2.BaseComponents], LifeMultiplier: 160, EnergyShieldRatio: ratio);
            var levels = Enumerable.Range(1, 9).Select(l => Level9 with { Level = l }).ToList();
            var m = Assert.Single(Poe2Monsters.InArea([new(Id, null, null, 205, 200, 0)], new Dictionary<string, Poe2Monsters.Variety> { [Id] = variety }, 9, levels, []));
            // MonsterMagic2, MonsterRare2 and MonsterUnique2.
            (int life, int shield) = rarity switch { MonsterRarity.Magic => (148, 21), MonsterRarity.Rare => (700, 100), MonsterRarity.Unique => (2800, 400), _ => (0, 0) };
            return rarity == MonsterRarity.Normal ? m : Poe2MonsterRarity.With(m, new(rarity, [], [], new Dictionary<string, int>
                { ["monster_life_+%_final_from_rarity"] = life, ["monster_energy_shield_+%_final_from_rarity"] = shield }));
        }
        finally { Poe2Monsters.EnergyShields = was; }
    }

    internal static InstanceSessionPoe2 World(Poe2Monster m, Poe2Waystones.MapRun? run = null)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 500), monsters: [m], random: new Random(1)) { CombatRules = true, MapRun = run };
        s.Handle(WornStats.AreaGenerated, 0);
        return s;
    }

    // `chaos`: the share of it that is chaos.
    internal static List<byte[]> Hit(InstanceSessionPoe2 s, int damage, double now = 1, double chaos = 0, bool past = false)
    {
        WornStats.Set(s, "_chaosShare", (double?)chaos);
        return (List<byte[]>)WornStats.Call(s, "DamageMonster", 0, damage, now, 0, true, true, false, false, past)!;
    }

    static (int Shield, int Life) Pools(InstanceSessionPoe2 s) => (s.MonsterShield(0), s.MonsterLife(0));

    // Magic: 60 x 2.48 = 148.8, 32 x 1.21 = 38.72. Rare: x 8 and x 2. Unique: x 29 and x 5. As life alone: 92, 228 (228.16), 736, 2668.
    [Theory]
    [InlineData(MonsterRarity.Normal, 32, 60, 92)]
    [InlineData(MonsterRarity.Magic, 39, 149, 228)]
    [InlineData(MonsterRarity.Rare, 64, 480, 736)]
    [InlineData(MonsterRarity.Unique, 160, 1740, 2668)]
    public void Its_type_turns_a_share_of_its_life_into_shield_and_rarity_raises_that_less(MonsterRarity rarity, int shield, int life, int without)
    {
        Assert.Equal((shield, life), Pools(World(Wraith(rarity))));
        Assert.Equal((0, without), Pools(World(Wraith(rarity, shields: false))));
        Assert.Equal((0, without), Pools(World(Wraith(rarity, ratio: 0))));
    }

    // A map's 100 % effectiveness halves the damage, once: 25 of the shield, then the 7 left of it and 18 of life.
    [Fact]
    public void A_maps_effectiveness_counts_before_the_shield()
    {
        var s = World(Wraith(), new(1, 65, MonsterPotency: 100));
        Hit(s, 50);
        Assert.Equal((7, 60), Pools(s));
        Hit(s, 50, 1.1);
        Assert.Equal((0, 42), Pools(s));
    }

    // A type of 100 % keeps one point of life (92 - 1).
    [Fact]
    public void One_point_of_its_life_is_never_shield() => Assert.Equal((91, 1), Pools(World(Wraith(ratio: 100))));

    // 50 lightning: 32 from the shield, 18 from life. 50 chaos: 16 of it cost the 32, 34 from life. Half chaos: 16 of the 25 chaos cost the
    // 32, 9 and the other 25 from life. 20 chaos on a whole shield: 16 of it, then 4. 10 chaos: 20 of the shield. Past it: all from life.
    [Theory]
    [InlineData(50, 0, false, 0, 42)]
    [InlineData(50, 1, false, 0, 26)]
    [InlineData(50, 0.5, false, 0, 26)]
    [InlineData(20, 1, false, 0, 56)]
    [InlineData(10, 1, false, 12, 60)]
    [InlineData(20, 0, false, 12, 60)]
    [InlineData(50, 0, true, 32, 10)]
    public void Damage_takes_the_shield_first_and_chaos_twice_as_much_of_it(int damage, double chaos, bool past, int shield, int life)
    {
        var s = World(Wraith());
        var sent = Hit(s, damage, chaos: chaos, past: past);
        Assert.Equal((shield, life), Pools(s));
        uint id = s.MonsterId(0);
        Assert.Equal(!past, sent.Any(m => m.SequenceEqual(InstanceCombatPoe2.LifeUpdate(id, shield, InstanceCombatPoe2.EnergyShieldPool))));
        Assert.Contains(sent, m => m.SequenceEqual(InstanceCombatPoe2.LifeUpdate(id, life)));
    }

    // 50 a second for one second, in ticks of 12, 13, 12 and 13: bleeding and poison leave the shield, another chaos damage over time costs it twice, one of
    // cold once.
    [Theory]
    [InlineData("poison:1", 32, 10)]
    [InlineData("bleeding", 32, 10)]
    [InlineData("7:Chaos", 0, 26)]
    [InlineData("7:Cold", 0, 42)]
    public void Only_bleeding_and_poison_go_past_the_shield(string key, int shield, int life)
    {
        var s = World(Wraith());
        WornStats.Call(s, "SpellAddDot", 0, key, 50.0, 2.0, 1.0);
        for (double now = 1.25; now <= 2; now += 0.25) WornStats.Call(s, "SpellDotTick", now);
        Assert.Equal((shield, life), Pools(s));
    }

    // 20 from the shield at 1 s: 12 left. It starts at 5 s with 12.5 % of 32, 4 a second: 16 at 6 s. 10 more at 6 s: 6, still at 10 s, 10 at
    // 11 s, whole (32) 6.5 s after 10. Poison at 12 s does not stop it.
    [Fact]
    public void It_recharges_four_seconds_after_its_last_loss()
    {
        var s = World(Wraith());
        void Until(double now) { WornStats.Call(s, "MonsterShieldTick", now); }
        Hit(s, 20);
        Until(4.9);
        Assert.Equal((12, 60), Pools(s));
        Until(6);
        Assert.Equal((16, 60), Pools(s));
        Hit(s, 10, 6);
        Until(10);
        Assert.Equal((6, 60), Pools(s));
        Until(11);
        Assert.Equal((10, 60), Pools(s));
        Hit(s, 5, 12, past: true);
        Until(16.4);
        Assert.Equal((31, 55), Pools(s));
        Until(16.5);
        Assert.Equal((32, 55), Pools(s));
    }

    // The same loss at 1 s, and the client paused from 2 s to 62 s: it starts at 65 s.
    [Fact]
    public void Nothing_recovers_while_the_client_is_paused()
    {
        var s = World(Wraith());
        s.BonusPlayerStats["base_life_regeneration_rate_per_minute"] = 600;   // 10 a second; the mana's own is 4 % of 500, 20 a second
        s.SetPools(life: 500, mana: 100);
        Hit(s, 20);
        s.Tick(1.9);
        s.Tick(2);
        var (life, mana) = (s.PlayerLife, s.PlayerMana);
        s.Handle(Convert.FromHexString("01FF0001"), 2);
        for (double now = 2.5; now < 62; now += 0.5) s.Tick(now);
        Assert.Equal((life, mana), (s.PlayerLife, s.PlayerMana));
        s.Handle(Convert.FromHexString("01FF0000"), 62);
        s.Tick(62.5);
        Assert.InRange(s.PlayerLife - life, 4, 6);
        Assert.InRange(s.PlayerMana - mana, 9, 11);
        WornStats.Call(s, "MonsterShieldTick", s.GameTime(64.9));
        Assert.Equal((12, 60), Pools(s));
        WornStats.Call(s, "MonsterShieldTick", s.GameTime(66));
        Assert.Equal((16, 60), Pools(s));
    }

    // Low life is 35 % of its life, 21, whatever its shield has; it is on full life while only the shield is hurt.
    [Fact]
    public void Low_life_full_life_and_culling_go_by_its_life_alone()
    {
        var s = World(Wraith());
        Hit(s, 20);
        Assert.True((bool)WornStats.Call(s, "AtFullLife", 0)!);
        Hit(s, 38, past: true);
        Assert.Equal((12, 22), Pools(s));
        Assert.False((bool)WornStats.Call(s, "MonsterOnLowLife", 0)!);
        Hit(s, 1, past: true);
        Assert.True((bool)WornStats.Call(s, "MonsterOnLowLife", 0)!);
        // Culled on a block at 6 of 60 life, though the shield still has 12.
        s.BonusPlayerStats["culling_strike_enemies_on_block"] = 1;
        WornStats.Call(s, "ForgetCombatStats");
        s.LeaveMonsterLife(0, 6);
        WornStats.Call(s, "Blocked", 0, 10, 2.0);
        Assert.Equal((0, 0), Pools(s));
    }

    // Leech is of the damage of the hit: 30 of it, though its life loses none. With chaos 16 of damage took 32 of shield: 50, not 66.
    [Fact]
    public void What_the_shield_took_is_damage_dealt()
    {
        var s = World(Wraith());
        Hit(s, 30);
        Assert.Equal(30, WornStats.Call(s, "DealtTo", 0, 60));
        s = World(Wraith());
        Hit(s, 50, chaos: 1);
        Assert.Equal(50, WornStats.Call(s, "DealtTo", 0, 60));
        // The hit that kills deals what there was: 32 and 60.
        s = World(Wraith());
        Hit(s, 500);
        Assert.Equal(92, WornStats.Call(s, "DealtTo", 0, 60));
        Assert.Equal((0, 0), Pools(s));
    }

    // "of Buffering" on the rare one: 480 life, 25 % of it, 120, on top of its 64: 184. On one whose type has none: 736 life, 184.
    [Theory]
    [InlineData(35, 184, 480)]
    [InlineData(0, 184, 736)]
    public void Of_Buffering_gives_a_quarter_of_the_life_as_shield_on_top(int ratio, int shield, int life)
    {
        var rolled = new Poe2MonsterRarity.Rolled(MonsterRarity.Rare, [], [], new Dictionary<string, int>
            { ["monster_life_+%_final_from_rarity"] = 700, ["monster_energy_shield_+%_final_from_rarity"] = 100, [InstanceSessionPoe2.LifeAsShield] = 25 });
        Assert.Equal((shield, life), Pools(World(Poe2MonsterRarity.With(Wraith(ratio: ratio), rolled))));
    }

    // The aura (30 %) on a normal one with 32 shield and 60 life: 18 more, 50. It has 32 of them; 12.5 % of 50, 6.25 a second, from the
    // moment it comes: 38 after one second, 50 after three. When the bearer dies it is back at 32.
    [Fact]
    public void The_aura_gives_its_allies_shield_that_fills_and_goes_with_its_bearer()
    {
        var aura = new Poe2MonsterRarity.Mod("MonsterEnergyShieldAura1", 22487, "TBD", true, 1, ["MonsterModSpecialAura"],
            [(InstanceSessionPoe2.LifeAsShield, 30, 30)], [("default", 1)], true) { AuraBuff = "monster_aura_energy_shield", AuraRadius = 50 };
        var bearer = Poe2MonsterRarity.With(Wraith(), new(MonsterRarity.Rare, [], [], new Dictionary<string, int> { [InstanceSessionPoe2.LifeAsShield] = 30 }) { Affixes = [aura] });
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 500), monsters: [Wraith(), bearer], random: new Random(1)) { CombatRules = true };
        s.Handle(WornStats.AreaGenerated, 0);
        s.RefreshMonsterAuras(1);
        Assert.Equal((50, 32), (s.MonsterMaximumShield(0), s.MonsterShield(0)));
        // The bearer has the 30 % itself, 18, and its aura's 18: 68 (the bearer under its own aura as its other stats: inferred).
        Assert.Equal(68, s.MonsterMaximumShield(1));
        Assert.Empty(s.RefreshMonsterAuras(1));                        // told once
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "MonsterShieldTick", 2.0)!).Count();
        Assert.Equal(38, s.MonsterShield(0));
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "MonsterShieldTick", 4.0)!).Count();
        Assert.Equal(50, s.MonsterShield(0));
        s.DamageMonsterQuietly(1, 100000, 5).ToList();
        s.RefreshMonsterAuras(5);
        Assert.Equal((32, 32), (s.MonsterMaximumShield(0), s.MonsterShield(0)));
        Assert.Equal(60, s.MonsterLife(0));
    }

    // One that takes no damage now keeps its shield too.
    [Fact]
    public void What_cannot_be_damaged_loses_no_shield()
    {
        var s = World(Wraith());
        ((HashSet<int>)typeof(InstanceSessionPoe2).GetField("_daemons", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!).Add(0);
        Hit(s, 50);
        Assert.Equal((32, 60), Pools(s));
    }

    // Its object: maximum_life 60 and maximum_energy_shield 32 (0xf0, 0xf2), its Life component's pools life 60, mana 0, shield 32.
    [Fact]
    public void The_client_is_given_both_pools()
    {
        var o = Wraith().Object;
        Assert.Equal((60u, 32u), (o.Life, o.EnergyShield));
        static void Pool(BlobWriter w, uint current) => w.U32(current).U32(0).U16(0).U32(0).U32(0);
        var pools = new BlobWriter();
        Pool(pools, 60); pools.Zeros(14); Pool(pools, 0); pools.Zeros(14); Pool(pools, 32);
        Assert.True(o.Blob().AsSpan().IndexOf(pools.ToArray()) > 0);
        Assert.True((o with { EnergyShield = 0 }).Blob().AsSpan().IndexOf(pools.ToArray()) < 0);
        Assert.True(o.Blob().Length > (o with { EnergyShield = 0 }).Blob().Length);   // the stat
    }
}
