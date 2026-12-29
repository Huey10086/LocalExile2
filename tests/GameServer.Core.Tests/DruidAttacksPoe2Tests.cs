using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Furious Slam and Rampage with Rage, Rend with a Power Charge (InstanceSessionPoe2.DruidAttacks.cs), with the real game data.</summary>
public class DruidAttacksPoe2Tests
{
    const string Slam = "FuriousSlamPlayer", Rampage = "BearRampagePlayer", Rend = "WyvernRendPlayer";

    // Rage as a cost alone: it neither adds damage nor goes by itself.
    static InstanceSessionPoe2 Raging(string effect, int level, int seed, int rage, int quality, params Poe2Monster[] monsters)
    {
        var s = Weighed(Qualified([effect], null, quality, level, seed, monsters));
        s.BonusPlayerStats["rage_effect_+%"] = -100;
        s.BonusPlayerStats["no_inherent_rage_loss"] = 1;
        s.GainRageNow(rage, 0.9);
        Assert.Equal(rage, s.CurrentRage);
        return s;
    }

    static double Dealt(IEnumerable<Loss> lost, int monster = 0) => lost.Where(l => l.Monster == monster).Sum(l => (double)l.Life);

    // ---- Furious Slam ----

    // Recorded in the real client: it draws back about 5 cells and ends about 9 on from where it began.
    [Fact]
    public void Its_clip_takes_it_back_and_then_on()
    {
        if (!Ready || !Has(PresetWorldPoe2.Clips.HasMoveCourses, "player-clips.json does not say how a clip's movement goes: run scripts/re/poe2/player_clips.py")) return;
        var s = Raging(Slam, 20, 1, 0, 0, Still(220, 200));
        s.ClipMoves = true;
        var way = new List<int>();
        Use(s, 1, 5, each: t => way.Add(s.PlayerCellAt(t).X - 200));
        int back = way.IndexOf(way.Min());
        Assert.True(back > 0 && way[back] is >= -6 and <= -3 && way[^1] is >= 7 and <= 10, $"goes {string.Join(' ', way.Distinct())}, ends {way[^1]}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(40)]
    public void Ten_Rage_make_the_slam_stronger_and_nine_do_not(int level)
    {
        if (!Ready) return;
        double With(int rage) => Mean(k => Dealt(Use(Raging(Slam, level, k, rage, 0, Still(208, 200)), 1, 5, target: 0, monsters: 1)));
        double ratio = Share(Slam, level, 1) / Share(Slam, level, 0);
        Assert.InRange(With(10) / With(9), ratio * 0.95, ratio * 1.05);
    }

    [Theory]
    [InlineData(9, 9)]
    [InlineData(10, 0)]
    [InlineData(25, 15)]
    public void It_spends_the_Rage_once_for_its_two_shockwaves(int rage, int left)
    {
        if (!Ready) return;
        var s = Raging(Slam, 20, 1, rage, 0, Still(208, 200));
        double paid = 0;
        var lost = Use(s, 1, 5, target: 0, monsters: 1, each: t => { if (paid == 0 && s.CurrentRage < rage) paid = t; });
        Assert.Equal(left, s.CurrentRage);
        Assert.Equal(2, lost.Count);
        if (rage >= 10) Assert.Equal(lost[0].At, paid, 2);           // as the first one lands, not before
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Its_stronger_shockwaves_are_wider_and_leave_jagged_ground_for_four_seconds(int level)
    {
        if (!Ready) return;
        (int Farthest, List<double> Jagged) With(int rage)
        {
            var row = Enumerable.Range(0, 60).Select(k => Still(202 + k, 200)).ToArray();
            var s = Raging(Slam, level, 1, rage, 0, row);
            var jagged = new List<double>();
            var lost = Use(s, 1, 9, x: 10, monsters: row.Length, each: t => { if (s.GroundEffectsNow.Any(g => g.Type == "Jagged")) jagged.Add(t); });
            return (lost.Max(l => l.Monster), jagged);
        }
        var (weak, none) = With(0);
        var (strong, ground) = With(10);
        double wider = InstanceSessionPoe2.AreaCells(30) - InstanceSessionPoe2.AreaCells(20);
        Assert.InRange(strong - weak, wider - 1.01, wider + 1.01);
        Assert.Empty(none);
        Assert.InRange(ground[^1] - ground[0], 3.9, 4.1);
    }

    [Fact]
    public void A_slam_broken_off_before_it_lands_costs_no_Rage()
    {
        if (!Ready) return;
        var s = Raging(Slam, 20, 1, 20, 0, Still(208, 200));
        s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 208, 200), 1);
        s.Handle(Release, 1.02);
        for (double t = 1.03; t < 1.2; t += 0.01) s.Tick(t);
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 20), 1.2);
        for (double t = 1.2; t < 4; t += 0.01) s.Tick(t);
        Assert.Equal(20, s.CurrentRage);
    }

    // ---- Rampage ----

    // The Rage at each time while the skill is held from second 1, and when its channel ended.
    static (Func<double, int> Rage, double End) Channel(InstanceSessionPoe2 s, double until, Action<double>? each = null)
    {
        s.Arrange("mana", 0.01, "off");
        s.Tick(0.95);
        s.SetPools(mana: 100_000);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 12, 0), 1);
        var rage = new List<(double At, int Rage)>();
        double end = double.NaN;
        for (double t = 1.01; t < until; t += 0.01)
        {
            each?.Invoke(t);
            s.Tick(t);
            rage.Add((t, s.CurrentRage));
            if (double.IsNaN(end) && Field(s, "_runningCost") is null) end = t;
        }
        return (at => rage.Last(r => r.At <= at + 1e-6).Rage, end);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(20, 20)]      // quality: "Rage cost is ignored for an additional 1 second"
    public void Rampage_owes_no_Rage_at_first_and_then_four_a_second_until_there_is_none(int level, int quality)
    {
        if (!Ready) return;
        double free = 2.5 + quality * 0.05;
        var (rage, end) = Channel(Raging(Rampage, level, 1, 20, quality, Still(390, 390)), 14);
        Assert.Equal(20, rage(1 + free));
        Assert.InRange(rage(1 + free + 2), 11, 13);
        Assert.InRange(end, 1 + free + 5 - 0.1, 1 + free + 5 + 0.1);
    }

    [Fact]
    public void Rampage_starts_without_Rage_and_lasts_its_shortest_time()
    {
        if (!Ready) return;
        var s = Raging(Rampage, 20, 1, 0, 0, Still(390, 390));
        Assert.InRange(Channel(s, 8).End, 4.6, 4.75);                 // 3 s and the 0.65 of turning into a bear
        Assert.InRange(Channel2(s), 2.95, 3.1);                       // a bear already

        static double Channel2(InstanceSessionPoe2 s)
        {
            s.Handle(Release, 8.5);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 12, 0), 9);
            for (double t = 9.01; t < 16; t += 0.01) { s.Tick(t); if (Field(s, "_runningCost") is null) return t - 9; }
            return double.NaN;
        }
    }

    // Ten seconds of the Esc menu at second 2 use up neither the time without Rage nor the shortest time.
    [Theory]
    [InlineData(0, 4.6, 4.75)]
    [InlineData(20, 8.4, 8.6)]
    public void A_pause_uses_up_none_of_the_time_Rampage_owes_no_Rage(int rage, double least, double most)
    {
        if (!Ready) return;
        var s = Raging(Rampage, 20, 1, rage, 0, Still(390, 390));
        s.Arrange("mana", 0.01, "off");
        s.Tick(0.95);
        s.SetPools(mana: 100_000);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 12, 0), 1);
        for (double t = 1.01; t < 2; t += 0.01) s.Tick(t);
        HeldSkillsPoe2TestsLockout.Pause(s, true, 2);
        HeldSkillsPoe2TestsLockout.Pause(s, false, 12);
        double end = double.NaN;
        for (double t = 12.01; t < 24 && double.IsNaN(end); t += 0.01)
        {
            s.Tick(t);
            if (t < 13.4) Assert.Equal(rage, s.CurrentRage);
            if (Field(s, "_runningCost") is null) end = t;
        }
        Assert.InRange(end - 10, least, most);
    }

    [Fact]
    public void No_Rage_is_gained_while_it_runs()
    {
        if (!Ready) return;
        int Gained(string effect)
        {
            var s = Raging(effect, 20, 1, 5, 0, Still(390, 390));
            s.BonusPlayerStats["base_rage_regeneration_per_minute"] = 600;          // ten a second
            bool given = false;
            return Channel(s, 2.5, t => { if (!given && t > 1.5) { given = true; s.GainRageNow(7, t); } }).Rage(2.4);
        }
        Assert.Equal(5, Gained(Rampage));
        Assert.True(Gained("BearMaulPlayer") >= 5 + 7 + 10);
    }

    // ---- Rend ----

    static InstanceSessionPoe2 Wyvern(int level, int seed, int charges, params Poe2Monster[] monsters)
    {
        var s = Weighed(InFight([Rend, "WolfShredPlayer"], level, seed, monsters));
        if (charges > 0) s.GainCharges(ChargeTypePoe2.Power, charges, 0.9);
        return s;
    }

    [Fact]
    public void Rend_spends_one_Power_Charge_for_ten_seconds()
    {
        if (!Ready) return;
        var s = Wyvern(20, 1, 2, Still(208, 200));
        Use(s, 1, 4, target: 0);
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Power, 4));
        Assert.Equal(50, Given(s));
        Assert.True(s.HasBuff(s.PlayerId, "wyvern_devour_empowered", 10.9));
        for (double t = 4; t < 11.2; t += 0.01) s.Tick(t);
        Assert.False(s.HasBuff(s.PlayerId, "wyvern_devour_empowered", 11.2));
        Assert.Equal(0, Given(s));

        var none = Wyvern(20, 1, 0, Still(208, 200));
        Use(none, 1, 4, target: 0);
        Assert.False(none.HasBuff(none.PlayerId, "wyvern_devour_empowered", 4));
        Assert.Equal(0, Given(none));
    }

    static int Given(InstanceSessionPoe2 s) => ((IEnumerable<KeyValuePair<string, (string Id, uint Key, int Value)[]>>)Field(s, "_spiritStats")!)
        .Where(g => g.Key == "wyvern_devour_empowered").SelectMany(g => g.Value).Where(v => v.Key == 0x442cu).Sum(v => v.Value);

    // The use that spends the charge is a plain one; the next is the second set's, slower and with the lightning.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(40)]
    public void The_next_swing_is_the_stronger_one(int level)
    {
        if (!Ready) return;
        (double First, double Second) With(int charges)
        {
            double first = Mean(k => Dealt(Use(Wyvern(level, k, charges, Still(208, 200)), 1, 3, target: 0, monsters: 1)));
            double second = Mean(k => { var s = Wyvern(level, k, charges, Still(208, 200)); Use(s, 1, 3, target: 0); return Dealt(Use(s, 3, 5, target: 0, monsters: 1)); });
            return (first, second);
        }
        var (plain, charged) = (With(0), With(1));
        Assert.InRange(charged.First / plain.First, 0.95, 1.05);
        double ratio = 1.5 * Share(Rend, level, 1) / Share(Rend, level, 0);
        Assert.InRange(charged.Second / plain.Second, ratio * 0.94, ratio * 1.06);
    }

    [Fact]
    public void Its_stronger_swing_takes_a_quarter_longer()
    {
        if (!Ready) return;
        double Contact(int charges)
        {
            var s = Wyvern(20, 1, charges, Still(208, 200));
            Use(s, 1, 4, target: 0);
            return Use(s, 4, 7, target: 0, monsters: 1)[0].At - 4;
        }
        Assert.InRange(Contact(1) / Contact(0), 1.2, 1.3);
    }

    // The buff's row has no RemoveWhenReverting: it goes neither with the form nor with the weapon set.
    [Fact]
    public void Its_lightning_stays_in_another_form_and_with_the_other_weapons()
    {
        if (!Ready) return;
        double Shred(int charges) => Mean(k =>
        {
            var s = Wyvern(20, k, charges, Still(206, 200));
            SceneSetup.SecondTalisman(s, 1, 0.95);
            Use(s, 1, 3, target: 0);
            double hit = Dealt(Use(s, 3, 3.9, target: 0, monsters: 1, skill: InstanceGemsPoe2.GemSkillId(1)));
            Assert.Equal(Poe2ShapeShiftForm.Wolf, s.Form);
            return hit;
        }, 24);
        Assert.InRange(Shred(1) / Shred(0), 1.42, 1.58);

        var swapped = Wyvern(20, 1, 1, Still(208, 200));
        Use(swapped, 1, 3, target: 0);
        swapped.Handle(new LoginWriter().U16(InstanceEquipmentPoe2.SwapWeaponSetId).U8(0).U8(1).ToArray(), 3);
        for (double t = 3; t < 4; t += 0.01) swapped.Tick(t);
        Assert.Equal(50, Given(swapped));
    }
}
