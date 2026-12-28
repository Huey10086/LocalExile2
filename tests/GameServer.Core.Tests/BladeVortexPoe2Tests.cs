using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Blade Vortex against its text and data (build 27491293) at its first and its last level.</summary>
public class BladeVortexPoe2Tests
{
    const string Vortex = "BladeVortexPlayer";

    static double Period => PresetWorldPoe2.Items[Base(Gem(Vortex).Weapons![0])].Weapon!.AttackMs / 1000.0 / 2;   // twice the weapon's speed

    // The storm begins at the contact of the start clip, 275.6 of its 416 ms; the start lasts 155 % of an attack.
    static double Began => 1 + Period * 1.55 * 275.5837 / 416;

    static InstanceSessionPoe2 World(int level, int impales, params Poe2Monster[] monsters)
    {
        var s = Fight(Vortex, level, monsters, CharacterClass.Shadow);
        s.Untried = InstanceSessionPoe2.UntriedFrom("blade_vortex_blades");       // the server sends it only then
        s.BonusPlayerStats["damage_+%"] = 99_900;       // a thousand times, so that whole numbers say enough
        if (impales > 0) _ = s.ImpaleMonster(0, 1, impales, Slot(), 0.5).Count();
        return s;
    }

    static List<byte[]> Blades(IEnumerable<(double At, byte[] Message)> sent) => [.. sent.Where(m => m.Message is [0x03, 0x0e, ..]).Select(m => m.Message)];

    // The far enemy alone is in reach of the extraction: it loses an Impale for each attack time, and each makes a blade.
    [Theory]
    [Trait("Confirms", Vortex)]
    [InlineData(1, 0.08)]
    [InlineData(20, 0.21)]
    public void Every_attack_time_an_Impale_becomes_a_blade(int level, double share)
    {
        if (!Ready) return;
        var s = World(level, 5, Still(245, 200), Still(290, 200));
        var sent = Use(s, 1, Began + Period * 3.5, 5, hold: 10);
        Assert.Equal(3, s.VortexBlades);
        Assert.Equal(2, s.MonsterImpales(0, Began + Period * 3.5).Count);
        Assert.InRange(Lost(s, 0) / 1000, 3 * WeaponMean(Base(Gem(Vortex).Weapons![0])) * share * 0.6, 3 * WeaponMean(Base(Gem(Vortex).Weapons![0])) * share * 1.6 + 1);
        Assert.Equal(0, Lost(s, 1));
        var blades = Blades(sent);
        Assert.Equal(3, blades.Count);
        Assert.All(blades, b =>
        {
            // Object header, action type, skill, sequence, index, length, then the blade.
            var body = b.AsSpan(2 + 4 + 4 + 1 + 2);
            Assert.Equal(Gem(Vortex).Effect.Action, BinaryPrimitives.ReadUInt16BigEndian(body));
            Assert.Equal(Slot(), BinaryPrimitives.ReadUInt32BigEndian(body[2..]));
            Assert.Equal(22, BinaryPrimitives.ReadUInt16BigEndian(body[9..]));
            var data = body[11..];
            Assert.Equal(22, data.Length);
            Assert.InRange(BinaryPrimitives.ReadUInt16LittleEndian(data), 0, 49);
            Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(data[7..]));
            Assert.Equal((245, 200), (BinaryPrimitives.ReadInt32LittleEndian(data[14..]), BinaryPrimitives.ReadInt32LittleEndian(data[18..])));
        });
    }

    [Theory]
    [Trait("Confirms", Vortex)]
    [InlineData(1)]
    [InlineData(20)]
    public void Without_an_Impale_it_strikes_only_what_its_weapon_circles_into(int level)
    {
        if (!Ready) return;
        var s = World(level, 0, Still(214, 200), Still(245, 200));
        var sent = Use(s, 1, 3, 5, hold: 10);
        Assert.Equal(0, s.VortexBlades);
        Assert.Empty(Blades(sent));
        Assert.True(Lost(s, 0) > 0);
        Assert.Equal(0, Lost(s, 1));
    }

    // One blade, the channel let go: it goes on until its hits are used up, 5 of them at the first level and 8 at the last; a hit on a
    // normal or magic monster takes 0.35 of one.
    [Theory]
    [Trait("Confirms", Vortex)]
    [InlineData(1, MonsterRarity.Unique, 5, 6)]
    [InlineData(20, MonsterRarity.Unique, 8, 9)]
    [InlineData(1, MonsterRarity.Normal, 15, 40)]
    [InlineData(20, MonsterRarity.Normal, 23, 45)]
    [InlineData(20, MonsterRarity.Magic, 23, 45)]
    [InlineData(20, MonsterRarity.Rare, 8, 9)]
    public void A_blade_lasts_for_its_hits(int level, MonsterRarity rarity, int on100, int on101)
    {
        if (!Ready) return;
        int hits = ClientNumbers.By(on100, on101);
        var s = World(level, 1, Still(245, 200), Still(214, 200, rarity: rarity));
        double until = Began + Period * 1.2;
        Use(s, 1, until, 5, hold: Began - 1 + Period * 1.1);
        Assert.Equal(1, s.VortexBlades);
        int struck = 0;
        double first = 0, last = 0;
        for (double t = until, life = s.MonsterLife(1); t < until + 60; t += 1 / 30.0)
        {
            _ = s.Tick(t).Count();
            if (s.MonsterLife(1) == life) continue;
            life = s.MonsterLife(1);
            if (struck++ == 0) first = t;
            last = t;
        }
        // The weapon's blade may have struck just before the channel ended, never after it.
        Assert.Equal(hits, struck);
        Assert.Equal(0, s.VortexBlades);
        // One enemy at most every half revolution; the blade comes by once a revolution, 0.67 s.
        Assert.True((last - first) / (hits - 1) >= 1 / 3.0 - 0.001, $"{(last - first) / (hits - 1)}");
    }

    // Two Impales in one blade are 100 % more damage.
    [Fact]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Vortex)]
    public void Each_further_Impale_doubles_the_blade()
    {
        if (!Ready) return;
        double Mean(int impales)
        {
            double sum = 0;
            for (Seed = 1; Seed <= 12; Seed++)
            {
                var s = World(20, impales, Still(245, 200), Still(214, 200, rarity: MonsterRarity.Unique));
                if (impales > 1) s.BonusPlayerStats["extract_up_to_X_additional_impale_stacks_on_hit"] = impales - 1;
                double until = Began + Period * 1.2;
                Use(s, 1, until, 5, hold: Began - 1 + Period * 1.1);
                double before = Lost(s, 1);
                Run(s, until, until + 12);
                sum += Lost(s, 1) - before;
            }
            Seed = 0;
            return sum / 12;
        }
        Assert.InRange(Mean(2) / Mean(1), 1.8, 2.2);
    }

    // What a blade is made from: a Spectral Impale gives it half its damage as chaos, an Electrified one as lightning; one from a poisoned
    // enemy poisons (a fifth of the hit a second), with 500 % more effect.
    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Vortex)]
    [InlineData(1, 5)]
    [InlineData(20, 8)]
    public void A_blade_has_the_kind_of_its_Impale(int level, int strikes)
    {
        if (!Ready) return;
        (double Hit, double Poison) Of(string? kind, bool poisoned = false, bool corpse = false)
        {
            double hits = 0, poison = 0;
            for (Seed = 1; Seed <= 12; Seed++)
            {
                var s = World(level, 0, Still(245, 200), Still(214, 200, rarity: MonsterRarity.Unique));
                _ = s.ImpaleMonster(0, 1, 1, Slot(), 0.5, stats: id => id == kind ? 1 : 0).Count();
                if (poisoned) _ = s.ApplyBuff(s.MonsterId(0), "poison", 30, 0.5).Count();
                if (corpse) _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), 0.6).Count();
                double until = Began + Period * 1.2, most = 0;
                Use(s, 1, until, 5, hold: Began - 1 + Period * 1.1);
                Assert.Equal(1, s.VortexBlades);
                double before = Lost(s, 1);
                for (double t = until; t < until + 12; t += 1 / 30.0)
                {
                    _ = s.Tick(t).Count();
                    most = Math.Max(most, s.MonsterDots(1).Where(d => d.Key.StartsWith("poison")).Select(d => d.PerSecond).DefaultIfEmpty().Max());
                }
                hits += (Lost(s, 1) - before) / strikes;
                poison += most;
            }
            Seed = 0;
            return (hits / 12, poison / 12);
        }
        var plain = Of(null);
        Assert.Equal(0, plain.Poison);
        Assert.InRange(Of("impales_are_spectral").Hit / plain.Hit, 1.4, 1.6);
        Assert.InRange(Of("impales_are_electrified").Hit / plain.Hit, 1.4, 1.6);
        Assert.InRange(Of("impales_are_spectral", corpse: true).Hit / plain.Hit, 1.4, 1.6);
        // The strongest poison is of the hardest hit.
        Assert.InRange(Of(null, poisoned: true).Poison / plain.Hit, 0.2 * 6 * 0.95, 0.2 * 6 * 1.4);
    }

    // The storm ends half a minute after its last blade.
    [Fact]
    [Trait("Confirms", Vortex)]
    public void Without_a_new_blade_the_storm_ends_after_30_seconds()
    {
        if (!Ready) return;
        var s = World(20, 1, Still(245, 200));
        double until = Began + Period * 1.2;
        Use(s, 1, until, 5, hold: Began - 1 + Period * 1.1);
        Run(s, until, Began + Period + 29.5);
        Assert.Equal(1, s.VortexBlades);
        Run(s, Began + Period + 29.5, Began + Period + 30.5);
        Assert.Equal(0, s.VortexBlades);
    }

    [Theory]
    [Trait("Confirms", Vortex)]
    [InlineData(1)]
    [InlineData(20)]
    public void The_first_blade_comes_an_attack_after_the_start_clips_contact(int level)
    {
        if (!Ready) return;
        var s = World(level, 5, Still(245, 200));
        Use(s, 1, Began + Period - 0.02, 5, hold: 10);
        Assert.Equal(0, s.VortexBlades);
        Run(s, Began + Period - 0.02, Began + Period + 0.02);
        Assert.Equal(1, s.VortexBlades);
        // Let go before the contact there is no storm at all.
        var early = World(level, 5, Still(245, 200));
        Use(early, 1, 4, 5, hold: Period * 0.5);
        Assert.Equal(5, early.MonsterImpales(0, 4).Count);
    }
}
