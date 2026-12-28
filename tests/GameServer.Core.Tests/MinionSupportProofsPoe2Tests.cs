using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The minions' supports that no other test names: Minion Splash, Minion Instability, From the Icy Brink, Puppet Master.</summary>
public class MinionSupportProofsPoe2Tests
{
    const int Big = 10_000_000;
    const string Warriors = "SummonSkeletalWarriorsPlayer";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static InstanceSessionPoe2 World(string effect, string? support, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(Gem(effect).Hash, 20, 0)];
        if (support is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Name == support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, monsters);
        (s.BonusSpirit, s.CombatRules, s.StunBar, s.CombatRandom) = (2000, true, true, new ItemWorldPoe2.Always(0.9999));
        s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
        Run(s, 0.1, 0.3);
        return s;
    }

    static object First(InstanceSessionPoe2 s) => ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!;
    static T Get<T>(object from, string field) => (T)from.GetType().GetField(field, Any)!.GetValue(from)!;
    static void Set(object of, string field, object value) => of.GetType().GetField(field, Any)!.SetValue(of, value);
    static object? Call(InstanceSessionPoe2 s, string method, params object?[] with)
    {
        object? made = SkillsEastWorldPoe2.Call(s, method, with);
        return made is IEnumerable<byte[]> sent ? sent.ToList() : made;
    }

    // "Strikes ... Splash": within 15 units; the second tier 20 % more area.
    [Theory]
    [InlineData(null, false, 1)]
    [InlineData("Minion Splash I", true, 1)]
    [InlineData("Minion Splash II", true, 1.2)]
    public void A_supported_minions_strike_splashes(string? support, bool hit, double area)
    {
        if (!Ready) return;
        var s = World(Warriors, support, Still(208, 200, Big), Still(208, 208, Big), Still(208, 240, Big));
        object m = First(s);
        Call(s, "MinionSplash", m, Get<Poe2Monster>(m, "Monster").Attack!, 0, (208, 200), 0.3);
        Assert.Equal((Big, hit, Big), (s.MonsterLife(0), s.MonsterLife(1) < Big, s.MonsterLife(2)));
        Assert.Equal(Math.Sqrt(area), (double)Call(s, "MinionReach", m)!, 6);
        if (support == "Minion Splash I") SupportProof.Of(support, "minion_melee_splash");
        if (support == "Minion Splash II") SupportProof.Of(support, "minion_melee_splash", "minion_skill_area_of_effect_+%");
    }

    [Theory]
    [InlineData(null, 0.3, 0)]
    [InlineData("Minion Instability", 0.3, 0.15)]
    [InlineData("Minion Instability", 0.5, 0)]      // still above Low Life
    [InlineData("Minion Instability", 0, 0)]        // killed outright
    public void A_minion_explodes_once_when_it_reaches_low_life(string? support, double left, double share)
    {
        if (!Ready) return;
        var s = World(Warriors, support, Still(208, 200, 100_000_000, level: 1), Still(208, 240, 100_000_000, level: 1));
        object m = First(s);
        int whole = Get<int>(m, "Life");
        Call(s, "HurtMinion", m, whole - (int)(whole * left), 0.3);
        double[] lost = [100_000_000 - (int)s.MonsterLife(0), 100_000_000 - (int)s.MonsterLife(1)];
        Assert.InRange(lost[0], whole * share * 0.98 - 1, whole * share * 1.02 + 1);
        Assert.Equal(0, lost[1]);
        if (left > 0) Call(s, "HurtMinion", m, 5, 0.4);                                     // from Low Life on: no second one
        Assert.True(share == 0 || 100_000_000 - (int)s.MonsterLife(0) < lost[0] * 1.5);
        if (share > 0) SupportProof.Of("Minion Instability", "explode_on_low_life_%_maximum_life_to_deal");
    }

    // As for the player's hits: the chill is of the damage before the monster's defences, the freeze and the chance to shock of what they left.
    [Fact]
    public void What_of_a_minions_hit_its_ailments_are_of()
    {
        if (!Ready) return;
        (bool Freeze, bool Chilled, bool Shocked) After(double left)
        {
            var s = World(Warriors, null, Still(208, 200, 1_000_000_000, level: 80));
            s.AilmentRandom = new ItemWorldPoe2.Always(1e-9);
            DamagePoe2 hit = new(0, 0, 200_000, 200_000, 0);
            Call(s, "AllyAilments", First(s), 0, hit, new DamagePoe2(0, 0, 200_000 * left, 200_000 * left, 0), 0.3);
            return (((Dictionary<int, InstanceSessionPoe2.Bar>)SkillsEastWorldPoe2.Field(s, "_freezeBars")!).TryGetValue(0, out var bar) && bar.Value > 0 || s.BuffTimes(0.31).Any(b => b.Buff == "frozen"),
                s.BuffTimes(0.31).Any(b => b.Buff == "chilled"), s.MonsterShockFactor(0, 0.31) > 1);
        }
        var (whole, none) = (After(1), After(0));
        Assert.Equal((true, false), (whole.Freeze, none.Freeze));
        Assert.Equal((true, true), (whole.Chilled, none.Chilled));
        Assert.Equal((true, false), (whole.Shocked, none.Shocked));
    }

    // For four seconds after a revival: the physical damage turned to cold, 40 % of all of it as extra cold, three times the freeze.
    [Theory]
    [InlineData(null, 0.1, 1000, 0)]
    [InlineData("From the Icy Brink", 0.1, 0, 1400)]
    [InlineData("From the Icy Brink", 10, 1000, 0)]
    public void Revived_minions_are_from_the_icy_brink(string? support, double ago, double physical, double cold)
    {
        if (!Ready) return;
        double Freeze(string? by, double since, out DamagePoe2 parts)
        {
            var s = World(Warriors, by, Still(208, 200, 1_000_000_000, level: 80));
            object m = First(s);
            Set(m, "RevivedAt", 0.3 - since);
            parts = (DamagePoe2)Call(s, "MinionParts", m, 1000.0, 0.3)!;
            Call(s, "AllyAilments", m, 0, new DamagePoe2(0, 0, 200, 0, 0), new DamagePoe2(0, 0, 200, 0, 0), 0.3);
            return ((Dictionary<int, InstanceSessionPoe2.Bar>)SkillsEastWorldPoe2.Field(s, "_freezeBars")!)[0].Value;
        }
        double share = Freeze(support, ago, out var hit), plain = Freeze(null, ago, out _);
        Assert.Equal((physical, cold), (Math.Round(hit.Physical, 6), Math.Round(hit.Cold, 6)));
        Assert.True(plain > 0);
        Assert.Equal(cold > 0 ? 3 : 1, share / plain, 2);
        if (cold > 0) SupportProof.Of(support!, "support_crazed_minions_non_skill_base_all_damage_%_to_gain_as_cold_if_revived_recently",
            "support_crazed_minions_minion_hit_damage_freeze_multiplier_+%_final_if_revived_recently", "support_crazed_minions_minion_non_skill_base_physical_damage_%_to_convert_to_cold_if_revived_recently");
    }

    // "{0}% Surpassing Chance to gain a stack of Puppet Master when one of your Minions Revives", in a persistent buff's gem.
    [Theory]
    [InlineData("Puppet Master I", 0.3)]
    [InlineData("Puppet Master II", 0.5)]
    public void A_revival_can_give_a_stack_of_puppet_master(string support, double chance)
    {
        if (!Ready) return;
        double Share(string? by)
        {
            List<SavedGem> gems = [new(Gem("DisciplinePlayer").Hash, 20, 0), new(Gem(Warriors).Hash, 1, 1)];
            if (by is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Name == by).Hash, 1, 0, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, []);
            s.BonusSpirit = 2000;
            Run(s, 0.1, 0.3);
            var stacks = (List<double>)SkillsEastWorldPoe2.Field(s, "_puppets")!;
            int gained = 0;
            for (int k = 0; k < 4000; k++) { stacks.Clear(); Call(s, "OnMinionRevived", 0.3); gained += stacks.Count; }
            return gained / 4000.0;
        }
        Assert.Equal(0, Share(null));
        Assert.InRange(Share(support), chance - 0.04, chance + 0.04);
        SupportProof.Of(support, "support_puppet_master_surpassing_chance_%_to_gain_1_puppeteer_stack_when_one_of_your_minions_is_revived");
    }

    // ---- What items and nodes give a minion's hit ----

    [Fact]
    public void Items_and_nodes_change_what_a_minions_hit_does()
    {
        if (!Ready) return;
        InstanceSessionPoe2 With(string stat, int value)
        {
            var s = World(Warriors, null, Still(208, 200, 1_000_000_000, level: 1) with { LevelStats = new(1, 1000, 0, 0, 0, 0, 1000) });
            if (value != 0) s.BonusPlayerStats[stat] = value;
            Run(s, 0.3, 0.4);
            return s;
        }
        // "Minions Gain {0}% of Elemental Damage as Extra Chaos Damage"
        var s = With("minion_non_skill_base_elemental_damage_%_to_gain_as_chaos", 20);
        object m = First(s);
        Set(m, "OwnTypes", false);
        Set(m, "Elements", Poe2SkillKinds.Element.Fire);
        var parts = (DamagePoe2)Call(s, "MinionParts", m, 1000.0, 0.4)!;
        Assert.Equal((1000, 200), (Math.Round(parts.Fire, 6), Math.Round(parts.Chaos, 6)));

        // "All Damage dealt by Minions Contributes to Freeze Buildup"
        bool Freezes(int value)
        {
            var s = With("minion_all_damage_can_freeze", value);
            Call(s, "AllyAilments", First(s), 0, new DamagePoe2(0, 1000, 0, 0, 0), new DamagePoe2(0, 1000, 0, 0, 0), 0.4);
            return ((Dictionary<int, InstanceSessionPoe2.Bar>)SkillsEastWorldPoe2.Field(s, "_freezeBars")!).TryGetValue(0, out var bar) && bar.Value > 0 || s.BuffTimes(0.41).Any(b => b.Buff == "frozen");
        }
        Assert.Equal((false, true), (Freezes(0), Freezes(1)));

        // "Minions Break Armour equal to {0}% of Physical damage dealt": 10, three times as much on a normal monster (ArmourBreakOf)
        int Broken(int value)
        {
            var s = With("minion_armour_break_physical_damage_%_dealt_as_armour_break", value);
            int before = s.MonsterArmour(0, 0.4);
            Call(s, "AllyAilments", First(s), 0, new DamagePoe2(40, 0, 0, 0, 0), new DamagePoe2(40, 0, 0, 0, 0), 0.4);
            return before - s.MonsterArmour(0, 0.4);
        }
        Assert.Equal((0, 30), (Broken(0), Broken(25)));
    }

    // "Minions have {0}% increased Magnitude of Damaging Ailments": an ignite of its hit.
    [Fact]
    public void Minions_damaging_ailments_are_stronger()
    {
        if (!Ready) return;
        double Burns(int more)
        {
            var s = World(Warriors, null, Still(260, 200, 1_000_000_000, level: 1));
            if (more != 0) s.BonusPlayerStats["minion_base_damaging_ailment_effect_+%"] = more;
            s.AilmentRandom = new ItemWorldPoe2.Always(1e-9);
            Run(s, 0.3, 0.4);
            Call(s, "AllyAilments", First(s), 0, new DamagePoe2(0, 1_000_000, 0, 0, 0), new DamagePoe2(0, 1_000_000, 0, 0, 0), 0.4);
            var dots = (IEnumerable)SkillsEastWorldPoe2.Field(s, "_spellDots")!;
            return dots.Cast<object>().Where(d => (string)d.GetType().GetField("Key", Any)!.GetValue(d)! == "ignite").Sum(d => (double)d.GetType().GetField("PerSecond", Any)!.GetValue(d)!);
        }
        double plain = Burns(0);
        Assert.True(plain > 0);
        Assert.Equal(1.3, Burns(30) / plain, 6);
    }
}
