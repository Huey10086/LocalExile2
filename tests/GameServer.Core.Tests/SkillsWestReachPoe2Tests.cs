using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>How far, how often and how long the disks, waves, drills and blades of the Duelist's and the Shadow's attacks strike (build 27491293).
/// The numbers are the stat sets'; a radius is in tenths of a metre, a cell 1.087 of them.</summary>
public class SkillsWestReachPoe2Tests
{
    const string Perforate = "PerforatePlayer", Cyclone = "CyclonePlayer", Prowess = "GladiatorsProwessPlayer", Scour = "ChannelledSandScourPlayer",
        Blood = "ChannelledBloodiedBladePlayer", Vortex = "BladeVortexPlayer";

    static double Cells(double tenths) => tenths;     // a unit of radius is a cell, a metre 10
    static double Weapon(string effect) => WeaponMean(Blade(effect));

    // How much of an enemy counts beside its middle.
    static double Body
    {
        get
        {
            object body = WornStats.Call(Fight(Perforate, 1, [Still(230, 200)]), "MonsterBody", 0)!;
            return (int)body.GetType().GetProperty("TargetingSize")!.GetValue(body)!;
        }
    }

    static InstanceSessionPoe2 World(string effect, int level, string? stance, Poe2Monster[] monsters, IReadOnlyList<string>? wear = null)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Duelist, wear, stance is null ? [] : [stance]);
        s.BonusPlayerStats["damage_+%"] = 99_900;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
        if (stance is null) return s;
        s.AllGlides = false;     // the set-up's own clip would carry him away from the scene
        Use(s, 1, 4, 10, hold: 9, slot: 1);
        s.AllGlides = true;
        Assert.Equal(stance == Blood ? "blood_stance" : "sand_stance", s.StanceBuff(4));
        return s;
    }

    // Every loss of the monsters from 4 s on, a thousandth of it.
    static List<(int I, double At, double Loss)> Losses(InstanceSessionPoe2 s, double until, double release = 4.02, Action<double>? look = null, int count = 1)
    {
        var losses = new List<(int, double, double)>();
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 4);
        double[] life = [.. Enumerable.Range(0, count).Select(i => (double)s.MonsterLife(i))];
        bool held = true;
        for (double t = 4 + 1 / 60.0; t < until; t += 1 / 60.0)
        {
            if (held && t >= release) { held = false; _ = s.Handle(Release, t).Count(); }
            _ = s.Tick(t).Count();
            look?.Invoke(t);
            for (int i = 0; i < count; i++)
            {
                if (s.MonsterLife(i) != life[i]) losses.Add((i, t, (life[i] - s.MonsterLife(i)) / 1000));
                life[i] = s.MonsterLife(i);
            }
        }
        return losses;
    }

    static Poe2Monster Round(int x, int y, double degrees, double cells) =>
        Still(x + (int)Math.Round(Math.Cos(degrees * Math.PI / 180) * cells), y + (int)Math.Round(Math.Sin(degrees * Math.PI / 180) * cells));

    // Five waves all round, each a metre far and a metre to every side: what stands on a wave's way just within two metres is struck and
    // bleeds, what stands as far between two ways is not, nor what stands beyond two metres. (On the drill's own way the drill strikes too.)
    [Theory]
    [Trait("Confirms", Perforate)]
    [InlineData(1, 0.85)]
    [InlineData(20, 2.65)]
    public void The_Blood_Nova_has_five_waves_of_a_metre(int level, double share)
    {
        if (!Ready) return;
        double far = Cells(10) * 2 + Body - 1.5, wave = Weapon(Perforate) * share;
        double[] on = [72, 144, 216, 288], between = [36, 108, 252, 324];
        var s = World(Perforate, level, Blood, [Still(245, 200), .. on.Concat(between).Select(a => Round(245, 200, a, far)), .. on.Select(a => Round(245, 200, a, far + 4))]);
        var losses = Losses(s, 6, count: 13);
        double Most(int i) => losses.Where(l => l.I == i).Select(l => l.Loss).DefaultIfEmpty().Max();
        for (int k = 1; k <= 4; k++)
        {
            Assert.InRange(Most(k), wave * 0.6, wave * 1.5);
            Assert.True(s.HasBuff(s.MonsterId(k), "bleeding", 6));
        }
        for (int k = 5; k <= 12; k++) Assert.True(Most(k) < wave * 0.4, $"{k}: {Most(k)} of {wave}");
    }

    // One wave 2.5 metres far and 0.9 to every side; the enemy it struck bleeds, and is struck again when the waves have come round, five
    // times 620 ms later at the weapon's own speed.
    [Theory]
    [Trait("Confirms", Cyclone)]
    [InlineData(1, 0.70)]
    [InlineData(20, 2.18)]
    public void Cyclones_waves_run_two_and_a_half_metres(int level, double share)
    {
        if (!Ready) return;
        int reach = (int)(Cells(25) + Cells(9) + Body);
        var near = World(Cyclone, level, Blood, [Still(200 + reach - 1, 200)]);
        var struck = Losses(near, 9.9, 20);
        Assert.NotEmpty(struck);
        Assert.True(near.HasBuff(near.MonsterId(0), "bleeding", struck[^1].At));
        // The bleeding takes less at a time than a wave.
        var waves = struck.Where(l => l.Loss > Weapon(Cyclone) * share * 0.5).Select(l => l.At).ToList();
        Assert.True(waves.Count >= 2, $"{waves.Count}");
        Assert.Equal(5 * 0.62, waves[1] - waves[0], 0.2);
        Assert.Empty(Losses(World(Cyclone, level, Blood, [Still(200 + reach + 3, 200)]), 9.9, 20));
    }

    // Radius at the start and at the end (its area grown by 150 %, the root of it cut to whole tenths), seconds, and how many of one use.
    [Theory]
    [Trait("Confirms", Perforate)]
    [Trait("Confirms", Cyclone)]
    [Trait("Confirms", Prowess)]
    [Trait("Confirms", Scour)]
    [InlineData(Perforate, 5, 7, 0.4, 2)]
    [InlineData(Cyclone, 9, 14, 1.2, 1)]
    [InlineData(Prowess, 7, 11, 1.4, 3)]
    [InlineData(Scour, 7, 11, 1.4, 3)]
    public void Sand_Disks_grow_for_their_time(string effect, int from, int to, double seconds, int count)
    {
        if (!Ready) return;
        bool stance = effect is Perforate or Cyclone;
        foreach (int level in new[] { 1, 20 })
        {
            string sword = Base(Gem(effect).Weapons![0]);
            var s = World(effect, level, stance ? Scour : null, [Still(effect == Perforate ? 225 : 320, 200)], effect == Prowess ? [sword, sword] : null);
            var seen = new SortedDictionary<double, (double At, int Count, double First, double Last)>();
            _ = Losses(s, 8, 4.45, t =>
            {
                foreach (var use in s.SandDisks(t).GroupBy(d => Math.Round(d.Until, 4)))
                {
                    double radius = use.First().Radius;
                    seen[use.Key] = seen.TryGetValue(use.Key, out var was) ? was with { Last = radius } : (t, use.Count(), radius, radius);
                }
            });
            Assert.NotEmpty(seen);
            var (until, disk) = seen.First();
            Assert.Equal(count, disk.Count);
            Assert.InRange(until - disk.At, seconds - 0.05, seconds + 0.001);
            Assert.InRange(disk.First, Cells(from) - 0.01, Cells(from + 1) + 0.01);
            Assert.Equal(Cells(to), disk.Last, 0.5);      // the next tenth is a cell on
            Assert.True(disk.Last > disk.First);
        }
    }

    // The disks of one use strike an enemy at most every 150 ms, and as often as that while it is in one.
    [Theory]
    [Trait("Confirms", Perforate)]
    [Trait("Confirms", Cyclone)]
    [Trait("Confirms", Prowess)]
    [InlineData(Perforate, 13, 10)]
    [InlineData(Cyclone, 40, 0)]
    [InlineData(Prowess, 40, 0)]
    public void A_Sand_Disk_strikes_every_150_ms(string effect, int dx, int dy)
    {
        if (!Ready) return;
        bool drill = effect == Perforate;
        string sword = Base(Gem(effect).Weapons![0]);
        Poe2Monster[] field = drill ? [Still(245, 200), Still(245 + dx, 200 + dy)] : [Still(200 + dx, 200 + dy)];
        var s = World(effect, 20, drill || effect == Cyclone ? Scour : null, field, effect == Prowess ? [sword, sword] : null);
        // Cyclone is let go after its first disk.
        var at = Losses(s, 7, 4.45, count: field.Length).Where(l => l.I == field.Length - 1).Select(l => l.At).ToList();
        Assert.True(at.Count >= 2, $"{at.Count}");
        Assert.InRange(at.Zip(at.Skip(1), (a, b) => b - a).Min(), 0.13, 0.185);
    }

    // Who it strikes bleeds.
    [Theory]
    [Trait("Confirms", Perforate)]
    [InlineData(1, 0.16)]
    [InlineData(20, 0.5)]
    public void The_drill_strikes_every_150_ms(int level, double share)
    {
        if (!Ready) return;
        var s = World(Perforate, level, null, [Still(245, 200)]);
        double drill = Weapon(Perforate) * share;
        // The third strike throws it; the bleeding takes less at a time.
        var hits = Losses(s, 9, 7.5).Where(l => l.Loss > drill * 0.5).ToList();
        Assert.True(hits.Count >= 3, $"{hits.Count}");
        Assert.InRange(hits.Zip(hits.Skip(1), (a, b) => b.At - a.At).Min(), 0.13, 0.185);
        Assert.InRange(hits[0].Loss, drill * 0.6, drill * 1.5);
        Assert.True(s.HasBuff(s.MonsterId(0), "bleeding", hits[^1].At));
    }

    // The messages no real client has been sent stay on the server when they are closed by name; what is dealt is the same.
    [Theory]
    [InlineData(Vortex, "blade_vortex_blades", 0x030e)]
    [InlineData("WolfLunarBlessingPlayer", "wolf_lunar_blessing", 0x01eb)]
    public void What_no_client_has_seen_can_be_closed(string effect, string name, int message)
    {
        if (!Ready) return;
        (int Sent, double Lost) Played(string open)
        {
            var s = Fight(effect, 20, [Still(220, 200)], CharacterClass.Druid);
            s.Untried = InstanceSessionPoe2.UntriedFrom(open);
            if (effect == Vortex) _ = s.ImpaleMonster(0, 1, 3, Slot(), 0.5).Count();
            var sent = Use(s, 1, 6, 20, hold: 2);
            return (sent.Count(m => (m.Message[0] << 8 | m.Message[1]) == message), Lost(s, 0));
        }
        var shut = Played("-" + name);
        var open = Played(name);
        Assert.True(open.Sent > shut.Sent, $"{open.Sent} and {shut.Sent}");
        if (message != 0x01eb) Assert.Equal(0, shut.Sent);
        Assert.Equal(shut.Lost, open.Lost);
        Assert.Contains(name, InstanceSessionPoe2.UntriedNames);
    }

    // What the lab has seen in the real client is sent without a name: Entangle's fissure and vines, the vines of Thrashing Vines.
    [Theory]
    [InlineData("EntanglePlayer", "entangle_fissure", 0x01fb, null)]
    [InlineData("EntanglePlayer", "entangle_attached_vine", 0x01eb, 2774)]
    [InlineData("ThrashingVinesPlayer", "thrashing_vines", 0x01fb, null)]
    public void What_the_lab_has_seen_is_sent_without_a_name(string effect, string name, int message, int? row)
    {
        if (!Ready) return;
        var s = Fight(effect, 20, [Still(220, 200)], CharacterClass.Druid);
        s.Untried = InstanceSessionPoe2.UntriedFrom("-all");
        var sent = Use(s, 1, 6, 20, hold: 2);
        Assert.Contains(sent, m => (m.Message[0] << 8 | m.Message[1]) == message && (row is null || (m.Message[15] << 8 | m.Message[16]) == row));
        Assert.DoesNotContain(name, InstanceSessionPoe2.UntriedNames);
    }

    // The storm begins at the start clip's contact, 275.6 of 416 ms, and the start lasts 155 % of an attack.
    const double Starts = 1.55 * 275.5837 / 416;

    // It takes Impales from what is within six metres, and no farther.
    [Theory]
    [Trait("Confirms", Vortex)]
    [InlineData(1)]
    [InlineData(20)]
    public void The_storm_extracts_within_six_metres(int level)
    {
        if (!Ready) return;
        double reach = Cells(60) + Body, period = PresetWorldPoe2.Items[Base(Gem(Vortex).Weapons![0])].Weapon!.AttackMs / 1000.0 / 2;
        int Left(int x)
        {
            var s = Fight(Vortex, level, [Still(x, 200)], CharacterClass.Shadow);
            _ = s.ImpaleMonster(0, 1, 3, Slot(), 0.5).Count();
            Use(s, 1, 1 + period * (1.5 + Starts), 5, hold: 10);
            return s.MonsterImpales(0, 1 + period * (1.5 + Starts)).Count;
        }
        Assert.Equal(2, Left(200 + (int)reach - 2));
        Assert.Equal(3, Left(200 + (int)reach + 4));
    }

    // From a corpse it takes one Impale at a time.
    [Theory]
    [Trait("Confirms", Vortex)]
    [InlineData(1)]
    [InlineData(20)]
    public void The_storm_takes_one_Impale_from_a_corpse(int level)
    {
        if (!Ready) return;
        double period = PresetWorldPoe2.Items[Base(Gem(Vortex).Weapons![0])].Weapon!.AttackMs / 1000.0 / 2;
        var s = Fight(Vortex, level, [Still(230, 200, 10)], CharacterClass.Shadow);
        _ = s.ImpaleMonster(0, 1, 3, Slot(), 0.5).Count();
        _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), 0.6).Count();
        Use(s, 1, 1 + period * (1.5 + Starts), 5, hold: 10);
        Assert.Equal(1, s.VortexBlades);
        Use(s, 1 + period * (1.5 + Starts) + 0.01, 1 + period * (2.5 + Starts), 5, hold: 10);
        Assert.Equal(2, s.VortexBlades);
    }
}
