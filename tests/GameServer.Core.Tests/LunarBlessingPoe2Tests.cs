using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Lunar Blessing (InstanceSessionPoe2.LunarBlessing.cs) at its first and last gem level.</summary>
public class LunarBlessingPoe2Tests
{
    const string Blessing = "WolfLunarBlessingPlayer", Moonbeam = "WolfLunarBlessingBeamAttackPlayer", Shred = "WolfShredPlayer", Maul = "BearMaulPlayer";

    static InstanceSessionPoe2 World(int level, params Poe2Monster[] monsters)
    {
        var s = Fight(Blessing, level, monsters, CharacterClass.Druid, null, Shred, Maul);
        s.Untried = InstanceSessionPoe2.UntriedFrom("wolf_lunar_blessing");       // the server sends it only then
        s.CombatRules = true;
        Run(s, 0.1, 0.9);
        return s;
    }

    static int Cold(InstanceSessionPoe2 s, double at) => s.CombatStats(at).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_cold");

    // Five seconds and 0.2 for each Rage spent; all of it is.
    // 0x142828ce0: the gain times the increase, to the nearest.
    [Theory]
    [InlineData(8, 43)]
    [InlineData(12, 45)]
    public void Its_gain_grows_with_the_effect_of_warcry_buffs(int effect, int cold)
    {
        if (!Ready) return;
        var s = World(1);
        s.BonusPlayerStats["warcry_buff_effect_+%"] = effect;
        Use(s, 1, 1.5, 5);
        Assert.Equal(cold, Cold(s, 1.6));
    }

    [Theory]
    [Trait("Confirms", Blessing)]
    [InlineData(1, 0, 40)]
    [InlineData(20, 0, 59)]
    [InlineData(1, 10, 40)]
    [InlineData(20, 25, 59)]
    public void It_spends_all_Rage_for_a_longer_gain_of_cold_damage(int level, int rage, int cold)
    {
        if (!Ready) return;
        var s = World(level);
        if (rage > 0) s.GainRageNow(rage, 0.95);
        Assert.Equal(0, Cold(s, 0.95));
        var sent = Use(s, 1, 1.5, 5);
        double began = Private<Dictionary<uint, double>>(s, "_warcriesAt")[Slot()];
        Assert.Equal(0, s.CurrentRage);
        Assert.Equal(5 + 0.2 * rage, s.LunarBlessingUntil - began, 6);
        Assert.Contains("wolf_lunar_blessing", s.BuffsOn(s.PlayerId));
        Assert.Equal(0, s.BuffsWithheld);
        Run(s, 1.5, s.LunarBlessingUntil - 0.05);
        Assert.Equal(cold, Cold(s, s.LunarBlessingUntil - 0.05));
        Run(s, s.LunarBlessingUntil - 0.05, s.LunarBlessingUntil + 0.1);
        Assert.Equal(0, Cold(s, s.LunarBlessingUntil + 0.1));
        Assert.Equal(0, s.EmpoweredAttacks);
    }

    // "bonus Cold damage for yourself and any Wolf Minions you have from Wolf Pack"; the same fight, in which the blessing gives 0 once.
    [Theory]
    [InlineData("WolfPackPlayer", 1, 40)]
    [InlineData("WolfPackPlayer", 20, 59)]
    [InlineData("WerewolfPackPlayer", 20, 59)]
    [InlineData("SummonAzmerianWolfPlayer", 20, 0)]
    public void The_wolves_of_the_pack_gain_as_much(string pack, int level, int cold)
    {
        if (!Ready) return;
        double Bitten(bool blessed)
        {
            var s = Fight(Blessing, level, [Still(208, 200, 1_000_000_000)], CharacterClass.Druid, null, pack);
            s.BonusSpirit = 1000;
            s.BonusPlayerStats["minion_damage_+%"] = 100_000;      // the pack is of level 1: whole points of damage would hide the share
            s.CombatRules = true;
            Run(s, 0.1, 6);
            Use(s, 6, 6.5, 5);
            int before = s.MonsterLife(0);
            var on = Private<(uint, double, int)>(s, "_blessing");
            if (!blessed) WornStats.Set(s, "_blessing", (on.Item1, on.Item2, 0));
            Run(s, 6.5, on.Item2);
            return before - s.MonsterLife(0);
        }
        double without = Bitten(false);
        Assert.True(without > 0, "no wolf bit");
        Assert.Equal(1 + cold / 100.0, Bitten(true) / without, 2);
    }

    // Blood's talisman suffix, "Lunar Blessing works in all Shapeshifted forms" (0x14245e1f0); without it the wolf's alone.
    [Theory]
    [InlineData(0, Poe2ShapeShiftForm.Bear, false)]
    [InlineData(0, Poe2ShapeShiftForm.Wyvern, false)]
    [InlineData(1, Poe2ShapeShiftForm.Bear, true)]
    [InlineData(1, Poe2ShapeShiftForm.Wyvern, true)]
    [InlineData(1, Poe2ShapeShiftForm.Human, false)]
    public void Its_gain_goes_on_in_the_forms_it_is_allowed_in(int allowed, Poe2ShapeShiftForm form, bool works)
    {
        if (!Ready) return;
        var s = World(1);
        s.BonusPlayerStats["lunar_blessing_is_allowed_in_wyvern_and_bear_form"] = allowed;
        Use(s, 1, 1.5, 5);
        int In(Poe2ShapeShiftForm f)
        {
            WornStats.Set(s, "_form", f);
            WornStats.Call(s, "ForgetCombatStats");
            return Cold(s, 1.6);
        }
        Assert.Equal((40, works ? 40 : 0, 40), (In(Poe2ShapeShiftForm.Wolf), In(form), In(Poe2ShapeShiftForm.Wolf)));
    }

    [Theory]
    [Trait("Confirms", Blessing)]
    [InlineData(1, 24)]
    [InlineData(20, 166)]
    public void Its_cooldown_is_twenty_two_seconds(int level, int mana)
    {
        if (!Ready) return;
        Assert.Equal(mana, Gem(Blessing).At(level)!.Combat!.Mana);
        var s = World(level);
        double Last() => Private<Dictionary<uint, double>>(s, "_warcriesAt").GetValueOrDefault(Slot());
        Use(s, 1, 2.5, 5);
        double first = Last();
        Use(s, first + 21.7, first + 21.95, 5);
        Assert.Equal(first, Last());
        Use(s, first + 22.1, first + 23.5, 5);
        Assert.InRange(Last(), first + 22, first + 23.5);
    }

    // "Knocks back enemies in a 4 metre radius".
    [Theory]
    [Trait("Confirms", Blessing)]
    [InlineData(1)]
    [InlineData(20)]
    public void It_knocks_back_what_is_near(int level)
    {
        if (!Ready) return;
        int edge = (int)InstanceSessionPoe2.AreaCells(40);
        var s = World(level, Still(200 + edge - 1, 200), Still(200 - edge - 6, 200));
        Use(s, 1, 2.5, 5);
        Assert.True(s.MonsterCell(0, 2.5).X > 200 + edge - 1);
        Assert.Equal(200 - edge - 6, s.MonsterCell(1, 2.5).X);
        Assert.Equal(0, Lost(s, 0));
    }

    // One beam on the enemy hit and one on each of four or five others within six metres, once a second.
    [Theory]
    [Trait("Confirms", Blessing)]
    [Trait("Confirms", Moonbeam)]
    [InlineData(1, 4)]
    [InlineData(20, 5)]
    public void A_werewolfs_hit_calls_down_Moonbeams(int level, int others)
    {
        if (!Ready) return;
        double reach = InstanceSessionPoe2.AreaCells(60), radius = InstanceSessionPoe2.AreaCells(16);
        // The one it strikes, and a row of others along the arc behind it, too far apart for one beam to reach two of them.
        var s = World(level, [Still(205, 200), .. Enumerable.Range(0, 7).Select(k => Still(205 + (int)(0.9 * reach * Math.Cos(-1.5 + 0.5 * k)), 200 + (int)(0.9 * reach * Math.Sin(-1.5 + 0.5 * k))))]);
        Assert.True(0.9 * reach * 0.49 > radius + 3);
        Use(s, 1, 2.6, 5);
        // The first hit alone calls them: its beams land 0.95 s later, 0.2 s apart.
        double struck = double.NaN;
        var landed = new Dictionary<int, double>();
        s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 205, 200), 2.6);
        s.Handle(Release, 2.62);
        for (double t = 2.65; t < 6; t += 1 / 60.0)
        {
            s.Tick(t);
            if (double.IsNaN(struck) && Lost(s, 0) > 0) struck = t;
            for (int i = 1; i <= 7; i++) if (Lost(s, i) > 0 && !landed.ContainsKey(i)) landed[i] = t;
        }
        Assert.False(double.IsNaN(struck));
        Assert.Equal(others, landed.Count);
        var times = landed.Values.Order().ToList();
        for (int n = 0; n < others; n++) Assert.InRange(times[n] - struck, 0.95 + 0.2 * (n + 1) - 0.05, 0.95 + 0.2 * (n + 1) + 0.05);
    }

    [Theory]
    [Trait("Confirms", Moonbeam)]
    [InlineData(1, 0.65)]
    [InlineData(20, 2.35)]
    public void A_Moonbeam_deals_its_share_as_cold_once_a_second(int level, double share)
    {
        if (!Ready) return;
        var s = World(level, Still(205, 200));
        s.BonusPlayerStats["damage_+%"] = 99_900;
        double weapon = WeaponMean(Base(Gem(Blessing).Weapons![0]));
        double Mean()
        {
            object use = WornStats.Call(s, "TriggeredUse", Slot(), PresetWorldPoe2.Gems.Triggered(Moonbeam)!, 0.95)!;
            var (min, max) = ((int, int))use.GetType().GetMethod("Damage", [typeof(int)])!.Invoke(use, [0])!;
            Assert.Equal(InstanceSessionPoe2.AreaCells(16), (double)WornStats.Call(s, "SetRadius", use, 0)!, 3);
            return (min + max) / 2.0;
        }
        Assert.Equal(weapon * share, Mean() / 1000, weapon * 0.01);
        // All of it is cold: increased cold damage counts in full.
        s.BonusPlayerStats["damage_+%"] = 0;
        s.BonusPlayerStats["cold_damage_+%"] = 99_900;
        WornStats.Call(s, "ForgetCombatStats");
        Assert.Equal(weapon * share, Mean() / 1000, weapon * 0.01);
        s.BonusPlayerStats.Clear();
        s.BonusPlayerStats["global_skill_gems_no_attribute_requirements"] = 1;      // the wolf's world has not the attributes of a level 20 gem
        WornStats.Call(s, "ForgetCombatStats");
        Use(s, 1, 2.6, 5);
        Use(s, 2.6, 3.4, 5, slot: 1, target: 0);
        double ready = Private<double>(s, "_moonbeamReady");
        Assert.InRange(ready, 3.6, 4.4);
        // A hit before that calls none.
        WornStats.Set(s, "_moonbeamReady", 100.0);
        Use(s, 4, 5.2, 5, slot: 1, target: 0);
        Assert.Equal(100.0, Private<double>(s, "_moonbeamReady"));
    }

    // A bear's melee hits call none.
    [Fact]
    [Trait("Confirms", Blessing)]
    public void Another_forms_hits_call_no_Moonbeam()
    {
        if (!Ready) return;
        var s = World(20, Still(205, 200));
        SceneSetup.SecondTalisman(s, 0, 0.92);
        s.GainRageNow(25, 0.95);
        Use(s, 1, 2.6, 5);
        Use(s, 2.6, 5, 5, slot: 2, target: 0);
        Assert.True(Lost(s, 0) > 0);
        Assert.Equal(0, Private<double>(s, "_moonbeamReady"));
    }

    static T Private<T>(InstanceSessionPoe2 s, string field) => (T)typeof(InstanceSessionPoe2).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;
}
