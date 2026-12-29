using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>One volley hits a target once (<see cref="VolleyHitsPoe2"/>). The switch is process-wide.</summary>
[Collection(SharedState.Name)]
public class VolleyHitsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    static T With<T>(bool on, Func<T> what)
    {
        bool was = VolleyHitsPoe2.Enabled;
        VolleyHitsPoe2.Enabled = on;
        try { return what(); }
        finally { VolleyHitsPoe2.Enabled = was; }
    }

    static InstanceSessionPoe2 World(string effect, string? support, int seed, Poe2Monster[] monsters) =>
        Gem(effect).Weapons is not null ? Supported([effect], support, 20, seed, monsters)
            : PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, Accounts.CharacterClass.Sorceress, [new(Gem(effect).Hash, 20, 0),
                .. support is null ? Array.Empty<Accounts.SavedGem>() : [new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == support).Hash, 1, 0, 1)]], monsters, new Random(seed));

    // What one use takes from each monster, on average.
    static double[] Taken(string effect, string? support, int seeds, params (int X, int Y)[] at)
    {
        var sum = new double[at.Length];
        for (int seed = 1; seed <= seeds; seed++)
        {
            var s = World(effect, support, seed, [.. at.Select(a => Still(a.X, a.Y))]);
            Use(s, 1, 3.5, target: 0);
            for (int i = 0; i < at.Length; i++) sum[i] += (Many - (double)s.MonsterLife(i)) / seeds;
        }
        return sum;
    }

    [Fact]
    public void The_list_is_shared_but_with_the_flag()
    {
        With(true, () =>
        {
            var volley = new VolleyHitsPoe2();
            Assert.Same(volley, volley.For(false));
            Assert.NotSame(volley, volley.For(true));
            volley.Struck.Add(3);
            Assert.Same(volley, volley.Onward(false));
            var copy = volley.Onward(true);
            Assert.NotSame(volley, copy);
            Assert.Equal([3], copy.Struck);
            Assert.Same(volley, volley.Launch("LightningArrowPlayer"));
            Assert.NotSame(volley, volley.Launch("FreezingShardsPlayer"));
            return 0;
        });
        With(false, () => { var volley = new VolleyHitsPoe2(); Assert.NotSame(volley, volley.For(false)); return 0; });
    }

    // A fork's two take the volley's list with them (0x141d02300), also a fork's of a sister.
    [Fact]
    public void A_forks_projectiles_share_the_volleys_list()
    {
        With(true, () =>
        {
            var volley = new VolleyHitsPoe2();
            var (one, sister) = (ProjectileContinuationPoe2.Fixed(forks: 1).Join(volley), ProjectileContinuationPoe2.Fixed(forks: 1).Join(volley));
            one.Struck.Add(7);
            Assert.Equal(ProjectileContinuationPoe2.Step.Fork, one.Next(false));
            var child = one.Child();
            child.Struck.Add(8);
            Assert.Equal([7, 8], sister.Child().Struck.Order());
            return 0;
        });
    }

    // Two projectiles more and no other change: close by, more than one of the three reaches the target.
    [Theory]
    [Trait("Speed", "Slow")]
    [InParts(6)]
    public void Three_projectiles_of_one_volley_hit_one_target_once(int part, int parts)
    {
        if (!Ready) return;
        string[] effects = ["SnipePlayer", "FrostboltPlayer"];      // an attack; a spell, decided ahead at the cast
        var cases = effects.SelectMany((e, i) => Enumerable.Range(2, 7).Select(far => (Effect: e, Far: far, At: i * 7 + far - 2))).ToList();
        var times = new double[cases.Count];
        foreach (var (effect, far, at) in InPartsAttribute.Of(cases, part, parts))
        {
            double Hits(int added) => Enumerable.Range(1, 20).Sum(seed =>
            {
                var s = World(effect, null, seed, [Still(200 + far, 200) with { Variety = ItemWorldPoe2.ZombieBody }]);
                if (added > 0) s.BonusPlayerStats["number_of_additional_projectiles"] = added;
                Use(s, 1, 3.5, target: 0);
                return Many - (double)s.MonsterLife(0);
            });
            double one = Hits(0);
            if (one == 0) continue;   // it starts beyond the target
            double before = With(false, () => Hits(2)) / one, after = With(true, () => Hits(2)) / one;
            output.WriteLine($"{effect} {far}: {before:0.00} -> {after:0.00}");
            times[at] = before;
            Assert.InRange(after, 0.97, 1.03);
        }
        if (InPartsAttribute.Together(nameof(Three_projectiles_of_one_volley_hit_one_target_once), part, parts, times) is { } all)
            foreach (var most in all.Chunk(7).Select(of => of.Max())) Assert.InRange(most, 2.9, 3.1);
    }

    // "Multiple Projectiles can hit the same enemy": they leave one by one.
    [Fact]
    public void Freezing_Shards_hits_the_same_target_with_several()
    {
        if (!Ready) return;
        const int seeds = 10;
        var (before, after) = (With(false, () => Taken("FreezingShardsPlayer", null, seeds, (206, 200))[0]), With(true, () => Taken("FreezingShardsPlayer", null, seeds, (206, 200))[0]));
        output.WriteLine($"{before:0} {after:0}");
        double most = Gem("FreezingShardsPlayer").At(20)!.Combat!.Sets!.First(s => s.Set == 0).Damage!["cold"].Max;
        Assert.Equal(before, after);
        Assert.True(after > most * 1.5, $"{after} against one shard's {most}");
    }

    // "a fan of daggers, multiple of which can Hit the same target": the flag, which every such stat set of the tables has.
    [Fact]
    public void Ethereal_Knives_have_a_list_each()
    {
        if (!Ready) return;
        With(true, () =>
        {
            var set = Gem("EtherealKnivesPlayer").Effect.Sets![0];
            var volley = new VolleyHitsPoe2();
            var knife = ProjectileContinuationPoe2.Of(null, _ => 0, set.Flags.Contains, () => 0).Join(volley);
            Assert.True(knife.CanShotgun);
            Assert.NotSame(volley, knife.Hits);
            return 0;
        });
    }

    [Fact]
    public void A_flying_projectile_passes_the_monster_the_volley_has_hit()
    {
        if (!Ready) return;
        // The one at 208 takes one of three; the others fly on, so that one behind it is hit too.
        var hits = With(true, () => Enumerable.Range(1, 20).Count(seed =>
        {
            var s = Supported(["ElectrocutingArrowPlayer"], "SupportMultishotPlayerTwo", 20, seed, Still(208, 200), Still(216, 200));
            Use(s, 1, 2, target: 0);
            return s.MonsterLife(0) < Many && s.MonsterLife(1) < Many;
        }));
        Assert.True(hits >= 18, $"{hits}");
    }

    // The preset of a tester's build (Lightning Arrow Deadeye, level 88), with middle dice: a target 25 cells off, one 3 cells off and a pack of nine.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Lightning Arrow")]
    [InlineData("Electrocuting Arrow")]
    [InlineData("Tornado Shot")]
    [InlineData("Bow Shot")]
    public void The_deadeye_before_and_after(string skill)
    {
        if (!Ready) return;
        (int, int)[] single = [(225, 200)], close = [(203, 200)];
        (int, int)[] pack = [.. from x in new[] { 0, 8, 16 } from y in new[] { 0, -8, 8 } select (225 + x, 200 + y)];
        double Run((int, int)[] at)
        {
            const int Uses = 5;
            var s = WornStats.Roll(PresetWorldPoe2.InWorld(Many, MonsterRarity.Normal, ItemWorldPoe2.ZombieBody, at), new ItemWorldPoe2.Always(0.5));
            s.Arrange("mana", 0.01, "on");
            for (int k = 0; k < Uses; k++) Use(s, 1 + k, 2 + k, target: 0, skill: PresetWorldPoe2.Skill(skill));
            for (double t = 1 + Uses; t < 3 + Uses; t += 0.02) s.Tick(t);
            return Enumerable.Range(0, at.Length).Sum(i => Many - (double)s.MonsterLife(i)) / Uses;
        }
        var (s0, s1) = (With(false, () => Run(single)), With(true, () => Run(single)));
        var (c0, c1) = (With(false, () => Run(close)), With(true, () => Run(close)));
        var (p0, p1) = (With(false, () => Run(pack)), With(true, () => Run(pack)));
        string line = $"{skill}: single {s0:0} -> {s1:0} ({s1 / s0:0.00}); close {c0:0} -> {c1:0} ({c1 / c0:0.00}); pack {p0:0} -> {p1:0} ({p1 / p0:0.00})";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("Game_POE2_VOLLEY_OUT") is { Length: > 0 } file) File.AppendAllText(file, line + Environment.NewLine);
        Assert.True(s1 > 0 && c1 > 0 && p1 > 0);
        Assert.True(s1 <= s0 * 1.15 && c1 <= c0 * 1.15 && p1 <= p0 * 1.15, line);
    }
}
