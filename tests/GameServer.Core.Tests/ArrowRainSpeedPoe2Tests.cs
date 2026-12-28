using System.Collections;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>When the arrows of a rain come down (<see cref="Poe2RainFall"/>), against the client's formula (0x142717000, 0x141c119a0,
/// 0x141f1f150, 0x141f0a130) worked out here for itself: without speed, with attack speed, with arrow speed and with both.</summary>
public class ArrowRainSpeedPoe2Tests
{
    const string Rain = "RainOfArrowsPlayer", Steel = "RainOfSteelPlayer", Vine = "VineArrowPlayer", Rod = "LightningRodPlayer";
    const double Step = 0.002;

    // Enemies all over the rain's area, too far apart for one arrow to strike two.
    static PlayerStatBenchPoe2.Target[] Grid() => [.. from x in Enumerable.Range(-2, 5) from y in Enumerable.Range(-2, 5) where x * x + y * y <= 5 select new PlayerStatBenchPoe2.Target(240 + 14 * x, 200 + 14 * y)];

    static (InstanceSessionPoe2 S, double At) World(string id, int attack, int arrow, params PlayerStatBenchPoe2.Target[] targets)
    {
        var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(Gem(id).Weapons![0]), Targets = targets },
            new Dictionary<string, int> { ["attack_speed_+%"] = attack, ["base_projectile_speed_+%"] = arrow }, id);
        s.StormRandom = new(1);
        return (s, t + 0.1);
    }

    static int GemSpeed(string id) => Gem(id).At(20)!.Combat!.AttackSpeed;

    // The client's sum, no other modifier being there: 100, the attack speed and half the arrow speed, times the gem's own speed.
    static double Factor(string id, int attack, int arrow) => (100 + attack + arrow / 2) * (100 + GemSpeed(id)) / 100.0 / 100;

    // The attack's time: the weapon's over the record's one whole percent.
    static double Seconds(string id, int attack) => PresetWorldPoe2.Items.Values.First(t => t.Id == PlayerStatBenchPoe2.BaseOf(Gem(id).Weapons![0])).Weapon!.AttackMs / 1000.0
        / (Math.Round((100 + attack) * (100 + GemSpeed(id)) / 100.0, MidpointRounding.AwayFromZero) / 100);

    static T Of<T>(object o, string name) => (T)(o.GetType().GetProperty(name)?.GetValue(o) ?? o.GetType().GetField(name)!.GetValue(o))!;

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 0)]
    [InlineData(0, 100)]
    [InlineData(100, 100)]
    [InlineData(-80, 0)]   // so slow that its times are at their longest: 2.4 times
    public void Rain_of_Arrows_first_and_last_arrow_come_when_the_clients_do(int attack, int arrow)
    {
        if (!Ready) return;
        var grid = Grid();
        var (s, at) = World(Rain, attack, arrow, grid);
        double f = Factor(Rain, attack, arrow), stretch = Math.Min(2.4, 1 / f), first = Math.Max(0.7 * stretch, 0.4 * Seconds(Rain, attack)), gap = 0.08 * stretch, drop = 0.22 / (1 + arrow / 100.0);
        var lives = grid.Select((_, i) => s.MonsterLife(i)).ToArray();
        s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), at);
        s.Handle(Release, at + 0.001);
        object rain = Assert.Single((IEnumerable)Field(s, "_arrowRains")!.GetType().GetMethod("ToArray")!.Invoke(Field(s, "_arrowRains"), null)! as object[] ?? []);
        double contact = Of<double>(rain, "Start"), launched = 0, last = 0;
        int arrows = Of<int>(rain, "Left");
        Assert.Equal(Data(Rain, 20, 0, "base_number_of_projectiles"), arrows);
        var struck = new List<double>();
        for (double t = at + Step; t < contact + first + arrows * gap + 1; t += Step)
        {
            s.Tick(t);
            if (launched == 0 && Of<int>(rain, "Left") < arrows) launched = t;
            if (last == 0 && Of<int>(rain, "Left") == 0) last = t;
            for (int i = 0; i < grid.Length; i++)
                if (s.MonsterLife(i) is var now && now != lives[i]) { lives[i] = now; struck.Add(t); }
        }
        double end = contact + first + (arrows - 1) * gap;
        Assert.InRange(launched, contact + first - 1e-6, contact + first + 2 * Step);
        Assert.InRange(last, end - 1e-6, end + 2 * Step);
        Assert.InRange(struck[0], contact + first + drop - 1e-6, contact + first + drop + 2 * Step);
        // With so many arrows at once the last one may find no enemy whose turn it is.
        Assert.InRange(struck[^1], end + drop - 6 * gap, end + drop + 2 * Step);
        if (attack == 0 && arrow == 0) Assert.InRange(struck[^1], end + drop - 1e-6, end + drop + 2 * Step);
    }

    // One rain at a time: with the button held each use's own rain falls until the next one's shot, not only until the next use begins.
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void A_held_button_lets_every_rain_fall_until_the_next_one_starts(int attack)
    {
        if (!Ready) return;
        var (s, at) = World(Rain, attack, 0, Grid());
        s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), at);
        var fell = new Dictionary<double, int>();   // by the rain's start, the arrows it sent down
        for (double t = at + Step; t < at + 6; t += Step)
        {
            s.Tick(t);
            foreach (object rain in (IEnumerable)Field(s, "_arrowRains")!)
                fell[Of<double>(rain, "Start")] = Data(Rain, 20, 0, "base_number_of_projectiles") - Of<int>(rain, "Left");
        }
        double stretch = Math.Min(2.4, 1 / Factor(Rain, attack, 0)), first = Math.Max(0.7 * stretch, 0.4 * Seconds(Rain, attack));
        var starts = fell.Keys.Order().ToList();
        Assert.True(starts.Count >= 4, $"{starts.Count} rains");
        foreach (var (start, next) in starts.Zip(starts.Skip(1)).Take(starts.Count - 2))
            Assert.InRange(fell[start], Math.Max(1, (next - start - first) / (0.08 * stretch) - 1), (next - start - first) / (0.08 * stretch) + 1.5);
    }

    [Fact]
    public void An_enemy_is_not_struck_twice_within_120_ms_by_one_rain()
    {
        if (!Ready) return;
        // Six enemies in one arrow's reach: an arrow at any of them strikes them all, and six come within 0.24 s.
        var (s, at) = World(Rain, 100, 100, [.. Enumerable.Range(0, 6).Select(k => new PlayerStatBenchPoe2.Target(239 + k % 3, 200 + k / 3))]);
        int life = s.MonsterLife(0);
        var struck = new List<double>();
        s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), at);
        s.Handle(Release, at + 0.001);
        for (double t = at + Step; t < at + 6; t += Step)
        {
            s.Tick(t);
            if (s.MonsterLife(0) is var now && now != life) { life = now; struck.Add(t); }
        }
        var between = struck.Zip(struck.Skip(1), (a, b) => b - a).ToList();
        Assert.All(between, d => Assert.True(d > 0.12 - 2 * Step, $"{d}"));
        Assert.Contains(between, d => d < 0.12 + 0.04 + 2 * Step);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 0)]
    [InlineData(0, 100)]
    [InlineData(100, 100)]
    public void Rain_of_Steels_swords_come_when_the_clients_do(int attack, int arrow)
    {
        if (!Ready) return;
        (double First, double Last) Fall(int more, int faster)
        {
            var (s, at) = World(Steel, more, faster);
            s.FillGlory(at);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), at);
            double first = 0, last = 0;
            for (double t = at + Step; t < at + 7; t += Step)
            {
                s.Tick(t);
                if (first == 0 && s.BuriedBlades.Count > 0) first = t;
                if (last == 0 && s.BuriedBlades.Count == 15) last = t;
            }
            return (first, last);
        }
        double T = Seconds(Steel, attack);
        double First(int faster) => Math.Max(0.2 * T, 0.3 / Factor(Steel, attack, faster));
        double Spread(int faster) => Math.Max(0.2 * T, 0.5 / Factor(Steel, attack, faster)) * 14 / 15;
        var fell = Fall(attack, arrow);
        Assert.InRange(fell.Last - fell.First, Spread(arrow) - 2 * Step, Spread(arrow) + 2 * Step);
        // The contact does not change with the arrow speed: what is left is the first sword's own time.
        Assert.InRange(Fall(attack, 0).First - fell.First, First(0) - First(arrow) - 2 * Step, First(0) - First(arrow) + 2 * Step);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 0)]
    [InlineData(0, 100)]
    [InlineData(100, 100)]
    public void Vine_Arrow_and_Lightning_Rod_land_when_the_clients_do(int attack, int arrow)
    {
        if (!Ready) return;
        foreach (string id in new[] { Vine, Rod })
        {
            var (s, at) = World(id, attack, arrow);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), at);
            var hit = ((IEnumerable)Field(s, "_skillHits")!).Cast<object>().First();
            double contact = Of<double>(hit, "Released"), landed = 0;
            for (double t = at + Step; t < at + 5 && landed == 0; t += Step)
            {
                s.Tick(t);
                if (s.VinePlants.Count + s.LightningRods.Count > 0) landed = t;
            }
            double falls = id == Rod ? 0.6 / (1 + arrow / 100.0) : Math.Max(0.7 * Math.Min(2.4, 1 / Factor(id, attack, arrow)), 0.4 * Seconds(id, attack));
            Assert.InRange(landed, contact + falls - 1e-6, contact + falls + 2 * Step);
        }
    }

    // The client works the speed out from nothing: it is in the record, the same that the server's rain goes by.
    [Theory]
    [InlineData(Rain, 0, 0)]
    [InlineData(Rain, 100, 0)]
    [InlineData(Rain, 0, 100)]
    [InlineData(Rain, 100, 100)]
    [InlineData(Steel, 0, 0)]
    [InlineData(Steel, 100, 100)]
    [InlineData(Vine, 100, 100)]
    public void The_record_has_the_rains_speed(string id, int attack, int arrow)
    {
        if (!Ready) return;
        var record = World(id, attack, arrow).S.PlayerSkills.First(k => k.Id == Skill).RecordStats!.ToList();
        int percent = (int)Math.Round(Factor(id, attack, arrow) * 100 - 100, MidpointRounding.AwayFromZero);
        Assert.Equal(percent, record.Where(r => r.Key == Poe2RainFall.SpeedStat).Select(r => r.Value).SingleOrDefault());
        if (id != Rain) return;
        Assert.Equal(1200, Assert.Single(record, r => r.Key == Poe2RainFall.TargetDelayStat).Value);
        Assert.Equal(120, Assert.Single(record, r => r.Key == Poe2RainFall.HitDelayStat).Value);
    }

    [Fact]
    public void The_speed_is_the_clients_sum()
    {
        var m = new SkillModifiers { AttackSpeedIncrease = 30, AttackSpeedMore = 1.2, ProjectileSpeedIncrease = 25, ProjectileSpeedMore = 1.15 };
        // (100 + 10 + 30 + 12) x 1.07 x 1.2 x 0.8 - 100: both halves cut.
        Assert.Equal(56, Poe2RainFall.Percent(m, -20, 10));
        Assert.Equal(-99, Poe2RainFall.Percent(new SkillModifiers { AttackSpeedIncrease = -150 }, 0, 0));
        Assert.Equal(2.4, Poe2RainFall.Stretch(-99));
        Assert.Equal(0.5, Poe2RainFall.Stretch(100), 9);
        Assert.Equal(0.8, Poe2RainFall.First(100, 2), 9);   // the attack's share is the longer
    }
}
