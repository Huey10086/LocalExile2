using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using System.Reflection;

namespace GameServer.Core.Tests;

/// <summary>Ordnance and Scrap Collector (InstanceSessionPoe2.Ordnance.cs).</summary>
public class OrdnancePoe2Tests : SpiritKitPoe2
{
    static InstanceSessionPoe2 Scraps(string skill, string wear, int? level)
    {
        List<SavedGem> gems = [new(Gem(skill).Hash, 1, 0)];
        if (level is { } l) gems.Add(new(Gem("ScrapCollectorPlayer").Hash, l, 1));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, gems, [Still(215, 100_000_000)]);
        s.Arrange("wear", 0.01, wear);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        return s;
    }

    static string Crossbow => PresetWorldPoe2.Items.Values.Where(t => t.Id.Contains("/Crossbows/") && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
    const string TrapTool = "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1";

    static bool HasUse(InstanceSessionPoe2 s, double at)
    {
        var cooldown = (SkillCooldownPoe2)WornStats.Call(s, "CooldownOf", WornStats.Call(s, "AttackCast", Slot(0), at))!;
        var uses = (SkillCooldownsPoe2)typeof(InstanceSessionPoe2).GetField("_skillCooldowns", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
        return uses.Ready(Slot(0), cooldown, at);
    }

    static int Lying(InstanceSessionPoe2 s)
    {
        var list = (System.Collections.IList)typeof(InstanceSessionPoe2).GetField("_remnants", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
        int n = list.Count;
        list.Clear();
        return n;
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "ScrapCollectorPlayer")]
    [InlineData("ExplosiveGrenadePlayer", 1, 0.47)]
    [InlineData("ExplosiveGrenadePlayer", 20, 0.85)]
    [InlineData("FreezingTrapThrowPlayer", 20, 0.85)]
    public void What_goes_off_leaves_a_scrap_by_the_gems_chance(string skill, int level, double chance)
    {
        if (!Ready) return;
        // With a roll just under the chance it leaves one, with one just over it none, and without the gem none.
        foreach (var (on, roll, each) in new[] { (true, chance - 0.005, 1), (true, chance + 0.005, 0), (false, 0.0, 0) })
        {
            var s = WornStats.Roll(Scraps(skill, skill.Contains("Trap") ? TrapTool : Crossbow, on ? level : null), new ItemWorldPoe2.Always(roll));
            double at = 2;
            for (int n = 0; n < 2; n++, at += 30)       // the cooldown is over each time
            {
                s.Handle(PresetWorldPoe2.UseAt(Slot(0), 15, 0), at);
                s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
                for (double t = at + 0.05; t < at + 6; t += 0.1) s.Tick(t);
                Assert.Equal(each, Lying(s));
            }
        }
    }

    [Theory]
    [Trait("Confirms", "ScrapCollectorPlayer")]
    [InlineData(1, 3)]
    [InlineData(20, 4)]
    public void Four_scraps_are_one_ordnance_up_to_the_maximum_and_it_lasts_twenty_seconds(int level, int most)
    {
        if (!Ready) return;
        var s = Scraps("ExplosiveGrenadePlayer", Crossbow, level);
        Gain(s, 3, 2);
        Assert.Equal((3, 0), s.Ordnance(2));
        Gain(s, 1, 2);
        Assert.Equal((0, 1), s.Ordnance(2));
        Gain(s, 4 * most, 3);
        Assert.Equal((4, most), s.Ordnance(3));
        Assert.Equal(most, s.Ordnance(22.9).Ordnance);
        Assert.Equal(0, s.Ordnance(23.1).Ordnance);
    }

    [Theory]
    [Trait("Confirms", "ScrapCollectorPlayer")]
    [InlineData("ExplosiveGrenadePlayer")]
    [InlineData("FreezingTrapThrowPlayer")]
    public void An_ordnance_pays_for_a_use_only_when_none_is_free(string skill)
    {
        if (!Ready) return;
        // How many of these uses, two seconds apart, are taken: with and without an Ordnance.
        (int Taken, int Left) Uses(int ordnance, int count)
        {
            var s = Scraps(skill, skill.Contains("Trap") ? TrapTool : Crossbow, 1);
            Gain(s, 4 * ordnance, 2);
            int taken = 0;
            double at = 2;
            for (int n = 0; n < count; n++, at += 1.6)
            {
                bool free = HasUse(s, at);
                int had = s.Ordnance(at).Ordnance;
                s.Handle(PresetWorldPoe2.UseAt(Slot(0), 15, 0), at);
                s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
                for (double t = at + 0.05; t < at + 1.5; t += 1 / 30.0) s.Tick(t);
                Lying(s);
                int now = s.Ordnance(at + 0.1).Ordnance;
                if (free) { Assert.Equal(had, now); taken++; }
                else { Assert.Equal(Math.Max(0, had - 1), now); taken += had - now; }
            }
            return (taken, s.Ordnance(at).Ordnance);
        }
        const int Five = 5;
        Assert.InRange(Uses(0, Five).Taken, 1, Five - 1);
        Assert.Equal(Five, Uses(3, Five).Taken);
    }
}
