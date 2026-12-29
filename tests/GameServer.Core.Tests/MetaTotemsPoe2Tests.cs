using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Spell Totem and Ancestral Warrior Totem (InstanceSessionPoe2.MetaTotems.cs).</summary>
public class MetaTotemsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    const string SpellTotem = "SummonMetaTotemSpellTotemPlayer", Warrior = "AncestralWarriorTotemPlayer";

    // Up from its placing until it is gone (and four seconds more, for what it threw): how long, its life, what it cost and dealt, when its skills came.
    (double Seconds, int Life, int Mana, List<int> Hits, List<double> At) Stands(InstanceSessionPoe2 s, double at, int target = 0, double until = 30, Action? each = null)
    {
        int life = 0, was = s.MonsterLife(target), mana = 0, held = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseAt(Slot(1), 10, 0), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
        double? from = null, to = null;
        List<int> hits = [];
        List<double> times = [];
        for (double t = at + 0.05; t < at + until && t < (to ?? t) + 4; t += 1 / 60.0)
        {
            each?.Invoke();
            s.Tick(t);
            if (s.PlayerMana < held) mana += held - s.PlayerMana;
            held = s.PlayerMana;
            if (s.MinionIds.Count > 0) { from ??= t; life = Math.Max(life, s.MinionLife(s.MinionIds[0]) ?? 0); }
            else if (from is not null) to ??= t;
            if (s.MonsterLife(target) < was) { hits.Add(was - s.MonsterLife(target)); times.Add(t); }
            was = s.MonsterLife(target);
        }
        return ((to ?? 0) - (from ?? 0), life, mana, hits, times);
    }

    InstanceSessionPoe2 Totem(string gem, int level, string? inside, string weapon, params Poe2Monster[] monsters)
    {
        var s = Fight("RollingSlamPlayer", 1, gem, level, inside, monsters: monsters.Length > 0 ? monsters : [Still(230, 100_000_000)]);
        if (weapon != Mace) s.Arrange("wear", 1, weapon);
        Even(s);
        s.Arrange("mana", 1, "off");
        WornStats.Set(s, "_playerMana", 5000);
        return s;
    }

    [Theory]
    [Trait("Confirms", SpellTotem)]
    [InlineData(1)]
    [InlineData(20)]
    public void Spell_Totem_takes_three_charges_and_casts_the_socketed_spell(int level)
    {
        if (!Ready) return;
        (double Seconds, int Life, int Mana, List<int> Hits, List<double> At)[] all = new (double, int, int, List<int>, List<double>)[4];
        for (int power = 0; power <= 3; power++)
        {
            var s = Totem(SpellTotem, level, "ArcPlayer", Mace);
            if (power > 0) _ = s.GainCharges(ChargeTypePoe2.Power, power, 1).Count();
            if (power < 2) _ = s.GainCharges(ChargeTypePoe2.Endurance, 2 - power, 1).Count();
            // Two of the three charges: refused, and none taken.
            if (power < 3)
            {
                var refused = Stands(s, 1.1, until: 2);
                Assert.Empty(refused.Hits);
                Assert.Equal(2, s.Charges(ChargeTypePoe2.Power, 3.1) + s.Charges(ChargeTypePoe2.Endurance, 3.1));
                _ = s.GainCharges(ChargeTypePoe2.Endurance, 1, 3.2).Count();
            }
            all[power] = Stands(s, 3.3);
            Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 3.4) + s.Charges(ChargeTypePoe2.Endurance, 3.4));
        }
        foreach (var (seconds, life, mana, hits, at) in all) output.WriteLine($"{seconds:0.00} s, life {life}, mana {mana}, {hits.Count} hits of {hits.FirstOrDefault()}, every {(at.Count > 1 ? at[1] - at[0] : 0):0.00} s");
        double plain = all[0].Hits[0];
        for (int power = 0; power <= 3; power++)
        {
            Assert.All(all[power].Hits, h => Assert.InRange(h / plain, 0.95 + 0.2 * power, 1.05 + 0.2 * power));
            Assert.InRange(all[power].Seconds, 8 * (1 + 0.2 * (3 - power)) - 0.1, 8 * (1 + 0.2 * (3 - power)) + 0.1);
            Assert.InRange(all[power].Life / (double)all[3].Life, 0.97 + 0.2 * (3 - power), 1.03 + 0.2 * (3 - power));
            // 1.1 s at 25 % less cast speed, and each cast at the player's cost.
            Assert.All(all[power].At.Zip(all[power].At.Skip(1)), p => Assert.InRange(p.Second - p.First, 1.1 / 0.75 - 0.04, 1.1 / 0.75 + 0.04));
            Assert.InRange(all[power].Mana, 8 * all[power].Hits.Count, 8 * (all[power].Hits.Count + 1));
        }

        // The same as the player's own spell; and nothing without a spell in it, or out of its 80 cells.
        var own = Fight("ArcPlayer", 1, null, 1, monsters: Still(230, 100_000_000));
        Even(own);
        Use(own, Slot(0), 1);
        Assert.Equal(100_000_000 - own.MonsterLife(0), plain, 1.0);
        foreach (var (inside, x) in new[] { ((string?)null, 230), ("ArcPlayer", 300), ("FrostBombPlayer", 230) })     // Frost Bomb has a cooldown
        {
            var s = Totem(SpellTotem, level, inside, Mace, Still(x, 100_000_000));
            _ = s.GainCharges(ChargeTypePoe2.Power, 3, 1).Count();
            var none = Stands(s, 1.1);
            Assert.InRange(none.Seconds, 7.9, 8.1);
            Assert.Empty(none.Hits);
        }
    }

    // "{0}% increased Mana Cost Efficiency of Skills used by Totems": Arc's 8 are 5 with 60 %, 4 with 100 %; both kinds are one sum.
    [Theory]
    [InlineData(0, 0, 8)]
    [InlineData(60, 0, 5)]
    [InlineData(0, 60, 5)]
    [InlineData(60, 40, 4)]
    public void A_spell_used_by_a_totem_costs_less_with_efficiency(int mana, int all, int each)
    {
        if (!Ready) return;
        var s = Totem(SpellTotem, 1, "ArcPlayer", Mace);
        s.BonusPlayerStats["skills_used_by_totem_mana_cost_efficiency_+%"] = mana;
        s.BonusPlayerStats["skills_used_by_totem_cost_efficiency_+%"] = all;
        _ = s.GainCharges(ChargeTypePoe2.Power, 3, 1).Count();
        var got = Stands(s, 1.1);
        Assert.True(got.Hits.Count >= 4);
        Assert.InRange(got.Mana, each * got.Hits.Count, each * (got.Hits.Count + 1));
    }

    // "+1 to maximum number of Summoned Totems".
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public void One_more_spell_totem_stands_with_the_passive(int more, int stand)
    {
        if (!Ready) return;
        var s = Totem(SpellTotem, 1, "ArcPlayer", Mace);
        s.BonusPlayerStats["number_of_additional_totems_allowed"] = more;
        foreach (var (at, x) in new[] { (1.1, 10), (4.0, -10) })
        {
            _ = s.GainCharges(ChargeTypePoe2.Power, 3, at).Count();
            s.Handle(PresetWorldPoe2.UseAt(Slot(1), x, 0), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
            for (double t = at + 0.05; t < at + 2.5; t += 1 / 60.0) s.Tick(t);
        }
        Assert.Equal(stand, s.MinionIds.Count);
    }

    [Fact]
    [Trait("Confirms", SpellTotem)]
    public void Spell_Totem_waits_when_the_player_cannot_pay_its_spell()
    {
        if (!Ready) return;
        int Hits(int mana)
        {
            var s = Totem(SpellTotem, 1, "ArcPlayer", Mace);
            _ = s.GainCharges(ChargeTypePoe2.Power, 3, 1).Count();
            return Stands(s, 1.1, each: () => WornStats.Set(s, "_playerMana", mana)).Hits.Count;
        }
        Assert.Equal(0, Hits(4));                                            // Arc costs 8, and a point may regenerate in the tick
        Assert.True(Hits(8) >= 4);
    }

    [Fact]
    [Trait("Confirms", SpellTotem)]
    public void A_second_Spell_Totem_stands_beside_the_first_from_the_level_that_allows_it()
    {
        if (!Ready) return;
        foreach (var (level, most) in new[] { (1, 1), (20, 2) })
        {
            var s = Totem(SpellTotem, level, "ArcPlayer", Mace);
            for (int n = 0; n < 3; n++)
            {
                _ = s.GainCharges(ChargeTypePoe2.Power, 3, 1 + n).Count();
                s.Handle(PresetWorldPoe2.UseAt(Slot(1), 10, n), 1.1 + n);
                s.Handle(Convert.FromHexString("01AC00"), 1.15 + n);
                Run(s, 1.15 + n, 2 + n);
            }
            Assert.Equal(most, s.MinionIds.Count);
        }
    }

    [Theory]
    [Trait("Confirms", Warrior)]
    [InlineData(1)]
    [InlineData(20)]
    public void Ancestral_Warrior_Totem_takes_three_endurance_charges_and_strikes_every_one_and_a_half_attacks(int level)
    {
        if (!Ready) return;
        var s = Totem(Warrior, level, "ArmourBreakerPlayer", Mace);
        // Power charges do not do, nor two endurance charges.
        _ = s.GainCharges(ChargeTypePoe2.Power, 3, 1).Count();
        _ = s.GainCharges(ChargeTypePoe2.Endurance, 2, 1).Count();
        Assert.Equal(0, Stands(s, 1.1, until: 2).Life);
        _ = s.GainCharges(ChargeTypePoe2.Endurance, 1, 3.2).Count();
        var (seconds, _, mana, hits, at) = Stands(s, 3.3);
        Assert.Equal((3, 0), (s.Charges(ChargeTypePoe2.Power, 3.4), s.Charges(ChargeTypePoe2.Endurance, 3.4)));

        var own = Fight("ArmourBreakerPlayer", 1, null, 1, monsters: Still(205, 100_000_000));
        Even(own);
        int blow = Use(own, Slot(0), 1);
        double attack = (double)WornStats.Call(own, "CastSeconds", Slot(0), WornStats.Call(own, "GemCombat", Slot(0)))!;
        output.WriteLine($"{seconds:0.00} s, mana {mana}, {hits.Count} hits of {hits.FirstOrDefault()} at {string.Join(" ", at.Select(t => t.ToString("0.00")))}; the player's {blow} in {attack:0.00} s");
        Assert.InRange(seconds, 7.9, 8.1);
        Assert.True(hits.Count >= 3);
        Assert.All(hits, h => Assert.InRange(h, blow - 1, blow + 1));
        Assert.All(at.Zip(at.Skip(1)), p => Assert.InRange(p.Second - p.First, 1.5 * attack - 0.04, 1.5 * attack + 0.04));
        Assert.InRange(mana, 5 * hits.Count, 5 * (hits.Count + 1));

        // Nothing without an attack in it, with a spell, or out of its 60 cells.
        foreach (var (inside, x) in new[] { ((string?)null, 230), ("ArcPlayer", 230), ("ArmourBreakerPlayer", 280) })
        {
            s = Totem(Warrior, level, inside, Mace, Still(x, 100_000_000));
            _ = s.GainCharges(ChargeTypePoe2.Endurance, 3, 1).Count();
            var none = Stands(s, 1.1);
            Assert.True(none.Life > 0);
            Assert.Empty(none.Hits);
        }
    }

    [Fact]
    [Trait("Confirms", Warrior)]
    public void Ancestral_Warrior_Earthquake_erupts_once_without_paying_for_a_second_slam()
    {
        if (!Ready) return;
        var s = Totem(Warrior, 1, "EarthquakePlayer", Mace);
        _ = s.GainCharges(ChargeTypePoe2.Endurance, 3, 1).Count();
        var (_, _, _, hits, at) = Stands(s, 1.1, each: () =>
        {
            if (s.MonsterLife(0) < 100_000_000) WornStats.Set(s, "_playerMana", 0);
        });
        Assert.Equal(2, hits.Count);
        Assert.InRange(at[1] - at[0], 3.98, 4.05);
        Assert.True(hits[1] > hits[0] * 2);
    }

    [Fact]
    [Trait("Confirms", Warrior)]
    public void No_more_than_ten_Ancestral_Warrior_Totems_stand()
    {
        if (!Ready) return;
        var s = Totem(Warrior, 1, null, Mace);
        // Placing one takes 0.8 s and it stands for 8 s, so more than ten come only with a longer duration: placed here at once.
        for (int n = 1; n <= 13; n++)
        {
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "PlaceMetaTotem", Slot(1), (205 + n, 200), 0, 3, 1.0)!).Count();
            Assert.Equal(Math.Min(n, 10), s.MinionIds.Count);
        }
    }

    // The client fades the totem's look in on the object it is told: MetaAncestralTotem 0x6feb, clone 2, then 6 bytes, the totem and the row
    // of SkillTotemVariations. The Spell Totem's class reads nothing.
    [Theory]
    [InlineData(Warrior, "ancestral_totem_look", true)]
    [InlineData(Warrior, "-all", false)]                         // withheld until the lab has tried it
    [InlineData(SpellTotem, "ancestral_totem_look", false)]
    public void The_client_is_told_which_totem_is_the_Ancestral_Warrior(string gem, string open, bool told)
    {
        if (!Ready) return;
        var s = Totem(gem, 1, null, Mace);
        s.Untried = InstanceSessionPoe2.UntriedFrom(open);
        s.GainCharges(ChargeTypePoe2.Endurance, 3, 2);
        var sent = s.Handle(PresetWorldPoe2.UseAt(Slot(1), 10, 0), 2).ToList();
        for (double t = 2; t < 4; t += 1 / 60.0) sent.AddRange(s.Tick(t));
        uint totem = Assert.Single(s.MinionIds);
        var looks = sent.Where(m => m[0] == 0x01 && m[1] == 0xfb).Select(m => Convert.ToHexString(m)).ToList();
        if (!told) { Assert.Empty(looks); return; }
        string look = Assert.Single(looks);
        Assert.Contains("6FEB" + Slot(1).ToString("X8"), look);
        Assert.EndsWith("02" + "0006" + Convert.ToHexString(BitConverter.GetBytes(totem)) + "1000", look);
        // After the totem itself, which the client looks for.
        Assert.True(sent.FindIndex(m => m[0] == 0x01 && m[1] == 0xfb) > sent.FindIndex(m => Convert.ToHexString(m).Contains(totem.ToString("X8"))));
    }

    // KeywordPopups Totem: "Totem Limit is shared between different types of Totem by default", "Totems are not Minions".
    [Fact]
    [Trait("Confirms", SpellTotem)]
    public void Spell_Totem_shares_its_limit_with_a_Shockwave_Totem_and_calls_no_Raging_Spirits()
    {
        if (!Ready) return;
        InstanceSessionPoe2 With(string second)
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(Gem(SpellTotem).Hash, 1, 1), new(Gem("FireballPlayer").Hash, 1, 1, 0),
                new(Gem(second).Hash, 1, 0)], [Still(230, 100_000_000)]);
            s.Arrange("wear", 0.01, Mace);
            s.Arrange("mana", 0.01, "on");
            Run(s, 0.1, 1);
            _ = s.GainCharges(ChargeTypePoe2.Power, 3, 1).Count();
            return s;
        }
        void Place(InstanceSessionPoe2 s, int slot, double at)
        {
            s.Handle(PresetWorldPoe2.UseAt(Slot(slot), 10, 0), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
            Run(s, at + 0.05, at + 1.2);
        }
        var both = With("ShockwaveTotemPlayer");
        Place(both, 0, 1.1);
        uint first = Assert.Single(both.MinionIds);
        Place(both, 1, 2.5);
        Assert.NotEqual(first, Assert.Single(both.MinionIds));

        var spirits = With("RagingSpiritsPlayer");
        Place(spirits, 1, 1.1);
        Run(spirits, 2.3, 7);
        Assert.True(spirits.MonsterLife(0) < 100_000_000);
        Assert.Single(spirits.MinionIds);
    }
}
