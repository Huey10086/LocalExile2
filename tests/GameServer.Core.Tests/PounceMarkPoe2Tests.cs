using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Pounce's Predator's Mark, the wolves it calls and a mark in its socket (InstanceSessionPoe2.PredatorsMark.cs), from the real gem data.</summary>
public class PounceMarkPoe2Tests(ITestOutputHelper output)
{
    const string Pounce = "WolfPouncePlayer", Predator = "WolfPounceMarkPlayer", Sniper = "SnipersMarkPlayer";
    const double First = 1, Second = 8;     // its cooldown is 6 s, the mark lasts 8 s from the landing

    static bool Ready => PresetWorldPoe2.Ready;

    static int Wolves(InstanceSessionPoe2 s) => s.MinionIds.Count(id => s.MinionVariety(id)?.Contains("/Wolves/") == true);

    // The blow of one Pounce on one still monster.
    static int Blow(int level, MonsterRarity rarity = MonsterRarity.Normal)
    {
        var s = InFight(Pounce, level, MiddleDice, Still(212, 200, Many, rarity));
        return Use(s, First, First + 2, 0, monsters: 1).Sum(l => l.Life);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_highest_rarity_enemy_hit_is_marked(int level)
    {
        if (!Ready) return;
        var s = InFight(Pounce, level, MiddleDice, Still(212, 200), Still(214, 204, Many, MonsterRarity.Rare), Still(210, 204, Many, MonsterRarity.Magic), Still(300, 300, Many, MonsterRarity.Unique));
        var hit = Use(s, First, First + 2, 0, monsters: 4).Select(l => l.Monster).Distinct().Order().ToList();
        string marks = string.Join(" / ", Enumerable.Range(0, 4).Select(i => string.Join(",", s.MonsterDebuffs(i, First + 2))));
        output.WriteLine($"hit {string.Join(",", hit)}; marks {marks}");
        Assert.True(hit.SequenceEqual([0, 1, 2]), $"hit {string.Join(",", hit)}");
        Assert.True(marks == $" / {Predator} /  / ", marks);
        Assert.True(!s.MonsterDebuffs(1, First + 12).Contains(Predator), "it lasts longer than 8 s");
    }

    // "Marked target takes 3% increased damage for each of its enemies within 6 metres": the player alone stands there.
    [Theory]
    [InlineData(0, 1.03)]
    [InlineData(20, 1.04)]
    public void The_marked_takes_more_by_its_enemies_near(int quality, double more)
    {
        if (!Ready) return;
        var s = Qualified([Pounce], null, quality, 20, MiddleDice, Still(212, 200), Still(212, 206, Many, MonsterRarity.Rare));
        Use(s, First, Second, 0, monsters: 2);
        var lost = Use(s, Second, Second + 2, 0, monsters: 2);
        double plain = lost.Where(l => l.Monster == 0).Sum(l => l.Life), marked = lost.Where(l => l.Monster == 1).Sum(l => l.Life);
        Assert.True(plain > 0 && Math.Abs(marked / plain - more) < 0.002, $"{marked} against {plain}: {marked / plain:0.0000}, wanted {more}");
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 1)]
    [InlineData(MonsterRarity.Rare, 1)]
    [InlineData(MonsterRarity.Unique, 2)]
    public void Wolves_rise_when_the_marked_dies_of_her_own_blow(MonsterRarity rarity, int wolves)
    {
        if (!Ready) return;
        var s = InFight(Pounce, 20, MiddleDice, Still(212, 200, (int)(Blow(20, rarity) * 1.5), rarity));
        Use(s, First, Second, 0, monsters: 1);
        Assert.True(s.MonsterLife(0) > 0 && Wolves(s) == 0, $"life {s.MonsterLife(0)}, wolves {Wolves(s)}");
        Use(s, Second, Second + 2, 0, monsters: 1);
        Assert.True(s.MonsterLife(0) <= 0 && Wolves(s) == wolves, $"life {s.MonsterLife(0)}, wolves {Wolves(s)}, wanted {wolves}");
        for (double t = Second + 2; t < Second + 40; t += 0.05) s.Tick(t);
        Assert.True(Wolves(s) == wolves, $"wolves {Wolves(s)} half a minute later");      // no_minion_duration
    }

    [Fact]
    public void No_wolf_rises_for_a_monster_without_the_mark()
    {
        if (!Ready) return;
        // The rare one has the mark; the other dies of the second blow.
        var s = InFight(Pounce, 20, MiddleDice, Still(212, 200, (int)(Blow(20) * 1.5)), Still(212, 206, Many, MonsterRarity.Rare));
        Use(s, First, Second, 0, monsters: 2);
        Assert.True(s.MonsterDebuffs(1, Second).Contains(Predator), "no mark on the rare one");
        Use(s, Second, Second + 2, 1, monsters: 2);
        Assert.True(s.MonsterLife(0) <= 0 && Wolves(s) == 0, $"life {s.MonsterLife(0)}, wolves {Wolves(s)}");
    }

    [Fact]
    public void A_socketed_mark_is_laid_instead()
    {
        if (!Ready) return;
        var s = Supported([Pounce], Sniper, 20, MiddleDice, Still(212, 200, (int)(Blow(20) * 1.5)));
        Use(s, First, Second, 0, monsters: 1);
        string marks = string.Join(",", s.MonsterDebuffs(0, First + 2));
        Assert.True(marks == Sniper, $"marks {marks}");
        Use(s, Second, Second + 2, 0, monsters: 1);
        Assert.True(s.MonsterLife(0) <= 0 && Wolves(s) == 0, $"life {s.MonsterLife(0)}, wolves {Wolves(s)}");
    }

    // "Limit 4 Summoned Wolves" at level 1: four unique ones would call eight.
    [Fact]
    public void No_more_wolves_than_the_limit()
    {
        if (!Ready) return;
        const int Marked = 4;
        int most = 0, dead = 0;
        // 40 cells apart: one blow never reaches two.
        var s = InFight(Pounce, 1, MiddleDice, [.. Enumerable.Range(0, Marked).Select(i => Still(212 + 40 * i, 200, Many, MonsterRarity.Unique))]);
        int limit = Gem1("WolfPounceSummonWolfPlayer").At(1)!.Combat!.Sets![0].Stats["number_of_wolves_allowed"];
        Assert.Equal(4, limit);
        var life = (System.Collections.IList)Field(s, "_monsterLife")!;
        for (int i = 0; i < Marked; i++)
        {
            double at = First + 14 * i;
            Use(s, at, at + 2, i, monsters: Marked);
            Assert.True(s.MonsterDebuffs(i, at + 2).Contains(Predator), $"{i} is not marked");
            life[i] = 1;
            Use(s, at + 7, at + 14, i, monsters: Marked, each: _ => most = Math.Max(most, Wolves(s)));
            if (s.MonsterLife(i) <= 0) dead++;
        }
        Assert.True(dead == Marked, $"{dead} dead");
        Assert.True(most == limit, $"{most} wolves at most, {dead} dead");
    }

    // "Using this Skill allows any Wolf Minions you have to leap immediately."
    [Fact]
    public void Pounce_makes_the_wolves_leap_ready()
    {
        if (!Ready) return;
        var s = InFight(Pounce, 20, MiddleDice, Still(212, 200, (int)(Blow(20) * 1.5)));
        Use(s, First, Second, 0, monsters: 1);
        Use(s, Second, Second + 7, 0, monsters: 1);
        var wolf = ((System.Collections.IEnumerable)Field(s, "_minions")!).Cast<object>().Single();
        var ready = (Dictionary<uint, double>)wolf.GetType().GetField("MovesReady")!.GetValue(wolf)!;
        var leap = ((Poe2Monster)wolf.GetType().GetField("Monster")!.GetValue(wolf)!).Kit!.CompanionMoves!.Single(m => m.Kind == CompanionMoveKind.Leap);
        Assert.True(leap.CooldownSeconds == 7, $"{leap.CooldownSeconds}");
        ready[leap.SkillId] = 1e9;
        Use(s, Second + 7, Second + 7.5, x: 20);
        Assert.True(!ready.ContainsKey(leap.SkillId), "the leap still cools down");
    }

    static Poe2Gems.Gem Gem1(string id) => PresetWorldPoe2.Gems.Triggered(id)!;
}
