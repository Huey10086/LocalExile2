using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Freezing Salvo at its first and last level (its seals with supports: SupportSealsPoe2Tests).</summary>
public class SkillsEastSalvoPoe2Tests
{
    const string Salvo = "FreezingSalvoPlayer", Escape = "EscapeShotPlayer";

    static bool Repeats => Has(PresetWorldPoe2.Clips.HasRepeatZones, "player-clips.json has no repeat zones: run scripts/re/poe2/player_clips.py");

    static void Wait(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 0.01) s.Tick(t); }

    [Fact]
    public void It_deals_its_levels_share()
    {
        if (Ready) DealsItsShare(Salvo, 0, (level, k) => Use(InFight(Salvo, level, k, Still(225, 200)), 0.1, 2, x: 25, monsters: 1)[0].Life);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_gains_a_seal_each_750_ms_up_to_ten_and_repeats_for_each(int level)
    {
        if (!Repeats) return;
        double every = Data(Salvo, level, 0, "base_skill_seal_gain_interval_ms") / 1000.0;
        int most = Data(Salvo, level, 0, "base_maximum_seals_for_skill");
        foreach (int seals in new[] { 0, 1, 4, most, most + 3 })
        {
            var s = InFight(Salvo, level, 1, Still(225, 200));
            double at = 0.02 + seals * every + every / 2;
            Wait(s, 0.02, at);
            Assert.Equal(Math.Min(seals, most), s.Seals(Skill));
            var hits = Use(s, at, at + 4, x: 25, monsters: 1);
            Assert.Equal(1 + Math.Min(seals, most), hits.Count);
        }
    }

    [Fact]
    public void Its_freeze_builds_up_faster_at_its_last_level()
    {
        if (!Ready) return;
        // The freeze bar for each point of damage.
        double PerDamage(int level) => Mean(k =>
        {
            var s = InFight(Salvo, level, k, Still(225, 200));
            s.StunBar = true;
            double bar = 0;
            int life = (int)s.MonsterLife(0), taken = 0;
            Use(s, 0.1, 2, x: 25, each: _ =>
            {
                if (taken != 0 || (int)s.MonsterLife(0) is var left && left == life) return;
                taken = life - (int)s.MonsterLife(0);
                bar = ((Dictionary<int, InstanceSessionPoe2.Bar>)Field(s, "_freezeBars")!)[0].Value;
            });
            return bar / taken;
        });
        double More(int level) => 1 + Data(Salvo, level, 0, "active_skill_hit_damage_freeze_multiplier_+%_final") / 100.0;
        double first = PerDamage(1);
        Assert.True(first > 0, $"{first}");
        Assert.InRange(PerDamage(20) / first, More(20) / More(1) * 0.97, More(20) / More(1) * 1.03);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_repeat_strikes_a_different_ice_fragment_too(int level)
    {
        if (!Repeats) return;
        // The hits of two repeats on monsters that stand on fragments, outside the salvo's own area.
        int Hits(bool fragments, params (int X, int Y)[] cells)
        {
            var s = InFight([Salvo, Escape], level, 1, [.. cells.Select(c => Still(c.X, c.Y))]);
            double at = 0.02 + 2.5 * 0.75;
            Wait(s, 0.02, at);
            Assert.Equal(2, s.Seals(Skill));
            if (fragments) Lay(s, cells, at);
            return Use(s, at, at + 3, x: 25, monsters: cells.Length).Count;
        }
        (int, int) one = (225, 220), two = (225, 180), three = (245, 200), far = (225, 260);
        Assert.Equal(0, Hits(false, one, two, three));
        Assert.Equal(1, Hits(true, one));                 // the second repeat has no other
        Assert.Equal(2, Hits(true, one, two, three));     // one for each repeat, none for the first shot
        Assert.Equal(0, Hits(true, far));
    }

    // Ice Fragments of Escape Shot that have landed at these cells and lie there for long.
    static void Lay(InstanceSessionPoe2 s, (int X, int Y)[] cells, double now)
    {
        object use = Call(s, "TriggeredUse", InstanceGemsPoe2.GemSkillId(1), PresetWorldPoe2.Gems.Triggered("EscapeShotIceFragmentPlayer")!, now)!;
        var list = (System.Collections.IList)Field(s, "_fragments")!;
        var group = list.GetType().GetGenericArguments()[0];
        var flights = (System.Collections.IList)Activator.CreateInstance(group.GetProperty("Flights")!.PropertyType)!;
        foreach (var cell in cells) flights.Add(Activator.CreateInstance(flights.GetType().GetGenericArguments()[0], cell, now));
        list.Add(Activator.CreateInstance(group, use, flights, now + 60));
    }
}
