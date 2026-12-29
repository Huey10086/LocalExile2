using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The Surges of Spire of Ire and Double Vision, and the Bloodstone Lances (InstanceSessionPoe2.UniqueWeaponSurges).</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponSurgesPoe2Tests : SharedState
{
    // What the weapons trigger is off until a client has shown it.
    public UniqueWeaponSurgesPoe2Tests() => InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(',', InstanceSessionPoe2.ItemSkillsUnseen));

    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    const string OfCharge = "gain_X_instilling_chaos_when_any_charge_is_consumed", Lances = "spear_skills_inflict_bloodstone_lance_on_hit";

    static void Play(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 60.0) s.Tick(t); }

    static InstanceSessionPoe2 With(string unique, int level, string gem, CharacterClass @class, IReadOnlyList<Poe2Monster> monsters, params (string Stat, int Value)[] local)
    {
        string id = ItemWorldPoe2.Uniques.All.First(u => u.Name == unique).Base;
        var type = ItemWorldPoe2.Types.Values.First(t => t.Id == id);
        var s = ItemWorldPoe2.World([Low.Worn(type, local) with { ItemLevel = (byte)level, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }], @class, monsters,
            [new SavedGem(Bench.GemOf(gem).Hash, 1, 0)]);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.5);
        return s;
    }

    static InstanceSessionPoe2 Spear(int level, params (string Stat, int Value)[] local) => With("Spire of Ire", level, "SpearThrowPlayer", CharacterClass.Huntress,
        ItemWorldPoe2.Dummies(null, (215, 200), (215, 200 + (int)(InstanceSessionPoe2.AreaCells(18) * 0.7))), local);

    static void Consume(InstanceSessionPoe2 s, ChargeTypePoe2 type, int n, double now)
    {
        WornStats.Call(s, "GainChargesNow", type, n, now);
        _ = s.ConsumeCharges(type, n, now, out int taken).ToList();
        Assert.Equal(n, taken);
    }

    [Fact]
    public void A_consumed_charge_gives_two_chaos_surges()
    {
        if (Off) return;
        foreach (var type in new[] { ChargeTypePoe2.Power, ChargeTypePoe2.Frenzy, ChargeTypePoe2.Endurance })
        {
            var s = Spear(1, (OfCharge, 2));
            Consume(s, type, 1, 1);
            Assert.Equal((2, 0, 0), s.Surges(1));
            Assert.True(s.HasBuff(s.PlayerId, "instilling_chaos", 1));
        }
        var many = Spear(1, (OfCharge, 2));
        for (int k = 0; k < 4; k++) Consume(many, ChargeTypePoe2.Frenzy, 1, 1 + k);
        Assert.Equal(6, many.Surges(4).Chaos);      // the most there can be
        Assert.Equal((6, 0), (many.Surges(18.9).Chaos, many.Surges(19.1).Chaos));       // 15 seconds from the last
        var off = Spear(1, (OfCharge, 2));
        Consume(off, ChargeTypePoe2.Frenzy, 1, 1);
        ItemWorldPoe2.TakeOff(off, Poe2Equipment.Weapon1Row, 1.1);
        Play(off, 1.1, 1.3);
        Assert.Equal(0, off.Surges(1.3).Chaos);
        var none = Spear(1, (OfCharge, 0));
        Consume(none, ChargeTypePoe2.Frenzy, 1, 1);
        Assert.Equal(0, none.Surges(1).Chaos);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(45, 11)]
    public void The_blast_deals_its_share_at_the_end_of_the_flight(int required, int level)
    {
        if (Off) return;
        double share = 1 + PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "ChaosSpearTriggerChaosSurgePlayer").At(level)!.Combat!.Sets![0].Multiplier / 10_000.0;
        (int Beside, int Left) Thrown(int each)
        {
            var s = Spear(required, (OfCharge, each));
            Consume(s, ChargeTypePoe2.Frenzy, 1, 1);
            ItemWorldPoe2.Attacks(s, 1.1, 1, InstanceGemsPoe2.GemSkillId(0), 215, every: 3);
            Assert.True(s.MonsterLife(0) < 100_000_000);
            return (100_000_000 - s.MonsterLife(1), s.Surges(4).Chaos);
        }
        var plain = With("Spire of Ire", required, "SpearThrowPlayer", CharacterClass.Huntress, ItemWorldPoe2.Dummies(null, (203, 200)), (OfCharge, 2));
        double hit = ItemWorldPoe2.Attack(plain, 1, x: 203).Damage / PlainAttackPoe2.Grown;     // the weapon's
        var with = Thrown(2);
        Assert.Equal(hit * share, with.Beside, 1.51);
        Assert.Equal(1, with.Left);     // one projectile takes one
        Assert.Equal((0, 0), Thrown(0));
    }

    [Fact]
    public void A_melee_attack_takes_none()
    {
        if (Off) return;
        var s = With("Spire of Ire", 1, "SpearThrowPlayer", CharacterClass.Huntress, ItemWorldPoe2.Dummies(null, (203, 200)), (OfCharge, 2));
        Consume(s, ChargeTypePoe2.Frenzy, 1, 1);
        Assert.True(ItemWorldPoe2.Attack(s, 1.1, x: 203).Damage > 0);
        Assert.Equal(2, s.Surges(3).Chaos);
    }

    [Fact]
    public void Reloading_gives_cold_and_fire_surges_in_turn()
    {
        if (Off) return;
        const string On = "trigger_reload_infusion_on_reload", Cold = "gain_X_instilling_cold_on_reload", Fire = "gain_X_instilling_fire_on_reload";
        List<(int, int)> Gained(int on)
        {
            var s = With("Double Vision", 1, "StormblastBoltsAmmoPlayer", CharacterClass.Mercenary, ItemWorldPoe2.Dummies(null, (215, 200)), (On, on), (Cold, 3), (Fire, 5));
            var seen = new List<(int, int)>();
            var was = (0, 0);
            for (double at = 1; at < 40 && seen.Count < 2; at += 0.25)
            {
                s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(InstanceGemsPoe2.GemSkillId(0)), s.MonsterId(0), 215, 200), at);
                s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
                for (double t = at + 0.02; t < at + 0.25; t += 1 / 60.0)
                {
                    s.Tick(t);
                    var (_, cold, fire) = s.Surges(t);
                    if (cold > was.Item1 || fire > was.Item2) seen.Add((Math.Max(0, cold - was.Item1), Math.Max(0, fire - was.Item2)));
                    was = (cold, fire);
                }
            }
            return seen;
        }
        Assert.Equal([(3, 0), (0, 5)], Gained(1));
        Assert.Empty(Gained(0));
    }

    [Fact]
    public void Spear_skills_leave_bloodstone_lances_up_to_thirty()
    {
        if (Off) return;
        int After(int on, int throws)
        {
            var s = With("Atziri's Contempt", 1, "SpearThrowPlayer", CharacterClass.Huntress, ItemWorldPoe2.Dummies(null, (215, 200)), (Lances, on));
            ItemWorldPoe2.Attacks(s, 1, throws, InstanceGemsPoe2.GemSkillId(0), 215, every: 1.5);
            return s.BloodstoneLances(0);
        }
        Assert.Equal((1, 3, 30), (After(1, 1), After(1, 3), After(1, 33)));
        Assert.Equal(0, After(0, 3));
    }

    // ---- The Ordained: Fragments of Divinity ----

    const string Fragments = "manifest_a_fragment_of_divinity_in_your_presence_every_4_seconds";
    static InstanceSessionPoe2 Ordained(int on) => With("The Ordained", 79, "RighteousDescentPlayer", CharacterClass.Huntress, ItemWorldPoe2.Dummies(null, (215, 200)), (Fragments, on));

    [Fact]
    public void A_fragment_of_divinity_comes_every_four_seconds_and_lasts_ten()
    {
        if (Off) return;
        var s = Ordained(1);
        var counts = new List<int>();
        for (double t = 0.5; t < 20.5; t += 1 / 60.0)
        {
            s.Tick(t);
            int n = s.DivineFragments(t).Count;
            if (counts.Count == 0 || counts[^1] != n) counts.Add(n);
            Assert.All(s.DivineFragments(t), f => Assert.True(Math.Sqrt((f.X - 200.0) * (f.X - 200) + (f.Y - 200.0) * (f.Y - 200)) <= (double)WornStats.Call(s, "PresenceCells")! + 1.5));
        }
        // Made at 4.5, 8.5, 12.5, 16.5; gone at 14.5, 18.5.
        Assert.Equal([0, 1, 2, 3, 2, 3, 2], counts);
        s = Ordained(0);
        Play(s, 0.5, 10);
        Assert.Empty(s.DivineFragments(10));
    }

    [Fact]
    public void Righteous_descent_consumes_a_fragment()
    {
        if (Off) return;
        uint leap = InstanceGemsPoe2.GemSkillId(0);
        (int Damage, double Seconds, int Life, int Left, bool Ready) Leap(bool fragment)
        {
            var s = Ordained(fragment ? 1 : 0);
            // The world's own rolls are always the highest, which puts every fragment on the edge of the Presence: here it is near the player.
            typeof(InstanceSessionPoe2).GetField("_random", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, new ItemWorldPoe2.Always(0.01));
            double t = 0.5;
            for (; t < 30; t += 0.05)
            {
                s.Tick(t);
                if (!fragment ? t > 10 : s.DivineFragments(t).Any(f => Math.Abs(f.X - 208) < 12 && Math.Abs(f.Y - 200) < 8)) break;
            }
            Assert.True(t < 30);
            typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, 1);
            int fragments = s.DivineFragments(t).Count;
            var (damage, seconds) = ItemWorldPoe2.Attack(s, t, skill: leap, x: 215);
            int left = fragments - s.DivineFragments(t).Count;
            double after = t + seconds;
            Play(s, after, t + 3.5);
            return (damage, seconds, s.PlayerLife, left, ItemWorldPoe2.Attack(s, t + 3.6, skill: leap, x: 215).Damage > 0);
        }
        var plain = Leap(false);
        var divine = Leap(true);
        var sets = Bench.GemOf("RighteousDescentPlayer").At(1)!.Combat!.Sets!;
        Assert.Equal((1 + sets[1].Multiplier / 10_000.0) / (1 + sets[0].Multiplier / 10_000.0), (double)divine.Damage / plain.Damage, 0.01);
        Assert.Equal((0, 1), (plain.Left, divine.Left));
        Assert.Equal((1, false), (plain.Life, plain.Ready));
        Assert.True(divine.Ready);
        Assert.True(divine.Life > 1);
    }
}
