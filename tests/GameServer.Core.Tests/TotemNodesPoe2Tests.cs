using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Warrior's totem notables (InstanceSessionPoe2.TotemNodes.cs).</summary>
public class TotemNodesPoe2Tests : SpiritKitPoe2
{
    const string Shockwave = "ShockwaveTotemPlayer", Ballista = "ArtilleryBallistaPlayer", SpellTotem = "SummonMetaTotemSpellTotemPlayer", Warrior = "AncestralWarriorTotemPlayer";
    const int Many = 100_000_000;

    sealed class Always : SteadyRandom { public override int Next(int maximum) => 0; }

    // The totem placed at 2.5 beside the player at 200, 200; the first monster is within its reach.
    static (InstanceSessionPoe2 S, uint Totem) Placed(string effect, string? inside, Poe2Monster[] monsters, params (string Stat, int Value)[] stats)
    {
        if (effect == Ballista)
        {
            var placed = BallistaNodesPoe2Tests.Placed(effect, stats);
            placed.CombatRules = true;
            return (placed, Assert.Single(placed.MinionIds));
        }
        var s = inside is null ? SkillsWestWorldPoe2.Fight(effect, 1, monsters, CharacterClass.Warrior) : Fight("RollingSlamPlayer", 1, effect, 1, inside, monsters: monsters);
        s.CombatRules = true;
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.Arrange("mana", 1, "off");
        WornStats.Set(s, "_playerMana", 5000);
        if (inside is null) SkillsWestWorldPoe2.Use(s, 2, 3, 5);
        else
        {
            for (double t = 1; t < 2.4; t += 0.1) s.Tick(t);
            WornStats.Call(s, "PlaceMetaTotem", Slot(1), (205, 200), 0, 0, 2.5);
        }
        return (s, Assert.Single(s.MinionIds));
    }

    static object Of(InstanceSessionPoe2 s, uint id) => WornStats.Call(s, "FindMinion", id)!;

    // When the first monster lost life, how much, and the second's hits, until `end`.
    static List<(double At, int Life, int Other)> Lost(InstanceSessionPoe2 s, double from, double end, Action<double>? each = null, bool two = false)
    {
        List<(double At, int Life, int Other)> all = [];
        for (double t = from; t < end; t += 1 / 60.0)
        {
            int was = s.MonsterLife(0), beside = two ? s.MonsterLife(1) : 0;
            each?.Invoke(t);
            s.Tick(t);
            int now = two ? s.MonsterLife(1) : 0;
            if (s.MonsterLife(0) < was || now < beside) all.Add((t, was - s.MonsterLife(0), beside - now));
        }
        return all;
    }

    [Theory]
    [InlineData(Shockwave, null)]
    [InlineData(Ballista, null)]
    [InlineData(SpellTotem, "ArcPlayer")]
    public void A_totems_hit_makes_Ravenous_and_doubles_the_life_leeched(string effect, string? inside)
    {
        if (!Ready) return;
        double Leeched(params (string, int)[] stats)
        {
            var (s, _) = Placed(effect, inside, [Still(212, Many)], [("base_life_leech_from_physical_attack_damage_permyriad", 1000), .. stats]);
            double at = Lost(s, effect == Ballista ? 2 : 3.05, 9)[0].At;
            double Now(double t) => (double)WornStats.Call(s, "LeechedFrom", 0, "life", t)!;
            Assert.Equal(1, (double)WornStats.Call(s, "LeechedFrom", 0, "mana", at)! / Now(at) * (stats.Length > 0 ? 2 : 1), 0.001);
            return Now(at);
        }
        Assert.Equal(2, Leeched(("totems_apply_ravenous_on_hit_ms", 8000)) / Leeched(), 0.001);
    }

    [Theory]
    [InlineData(Shockwave, null)]
    [InlineData(Ballista, null)]
    public void Rage_gives_a_totems_hits_more_stun_buildup(string effect, string? inside)
    {
        if (!Ready) return;
        double Built(int perRage)
        {
            var (s, _) = Placed(effect, inside, [Still(212, Many)], ("critical_strike_chance_+%", -100), ("maximum_rage", 30), ("no_inherent_rage_loss", 1), ("totem_stun_buildup_+%_per_rage", perRage));
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "GainRage", 20.0, 3.0)!).Count();
            int whole = s.MonsterLife(0);
            for (double t = 3.05; t < 9 && s.MonsterLife(0) == whole; t += 1 / 60.0) s.Tick(t);
            return s.MonsterStunShare(0) / (whole - s.MonsterLife(0));
        }
        Assert.Equal(1.4, Built(2) / Built(0), 0.03);       // 20 Rage
    }

    [Fact]
    public void A_totem_that_stood_four_seconds_gives_Onslaught_to_allies_near_it()
    {
        if (!Ready) return;
        foreach (int ms in new[] { 0, 4000 })
        {
            var (s, totem) = Placed(Shockwave, null, [Still(212, Many)], ("totems_grant_onslaught_to_allies_in_presence_after_X_ms", ms));
            double from = MinionRulesPoe2Tests.Get<double>(Of(s, totem), "SummonedAt");
            double? had = null;
            Lost(s, 3.05, from + 7, t => { if ((bool)WornStats.Call(s, "HasBuff", s.PlayerId, "onslaught", t)!) had ??= t; });
            if (ms == 0) { Assert.Null(had); continue; }
            Assert.InRange(had!.Value - from, 4, 5.1);
        }
    }

    [Fact]
    public void Chill_does_not_slow_a_totem_whose_action_speed_stays()
    {
        if (!Ready) return;
        double Between(bool chilled, int floor)
        {
            var (s, totem) = Placed(Shockwave, null, [Still(212, Many)], ("totems_action_speed_cannot_be_modified_below_base", floor));
            var m = Of(s, totem);
            var field = m.GetType().GetField("Ailments")!;
            object ailments = field.GetValue(m) ?? Activator.CreateInstance(field.FieldType, true)!;
            field.SetValue(m, ailments);
            var type = ailments.GetType();
            if (chilled) { type.GetField("Chill")!.SetValue(ailments, 0.5); type.GetField("ChillUntil")!.SetValue(ailments, 100.0); }
            var at = Lost(s, 3.05, 12).Select(h => h.At).ToList();
            return at[^1] - at[^2];
        }
        double plain = Between(false, 0);
        Assert.Equal(2, Between(true, 0) / plain, 0.05);
        Assert.Equal(1, Between(true, 1) / plain, 0.05);
    }

    // Overgrown by Navira's Oasis' like: what overgrows the plants that stand there.
    static void Overgrow(InstanceSessionPoe2 s, double now) => WornStats.Call(s, "OvergrowPlants", (Func<(int X, int Y), bool>)(_ => true), now);

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public void The_slam_of_an_Overgrown_totem_can_cause_an_Aftershock(int node, bool grown)
    {
        if (!Ready) return;
        var (s, _) = Placed(Shockwave, null, [Still(212, Many)], ("melee_totems_can_be_overgrown", node));
        s.MaimRandom = new Always();
        if (grown) Overgrow(s, 3.05);
        var hits = Lost(s, 3.05, 12);
        var after = hits.Where(h => hits.Exists(o => Math.Abs(h.At - o.At - 0.85) < 0.03)).ToList();
        if (node == 0 || !grown) { Assert.Empty(after); return; }
        Assert.True(after.Count >= 2);
        Assert.InRange(after.Average(h => h.Life) / hits.Except(after).Average(h => h.Life), 0.7, 1.4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_strikes_of_an_Overgrown_totem_splash(bool grown)
    {
        if (!Ready) return;
        var (s, _) = Placed(Warrior, "ArmourBreakerPlayer", [Still(212, Many), Still(222, Many)], ("melee_totems_can_be_overgrown", 1));
        if (grown) Overgrow(s, 2.6);
        var hits = Lost(s, 2.65, 9, two: true);
        Assert.NotEmpty(hits);
        Assert.Equal(grown, hits.Exists(h => h.Life > 0 && h.Other > 0));
    }

    [Theory]
    [InlineData(false, 2)]          // the gem's own
    [InlineData(true, 3)]
    public void The_fissures_of_an_Overgrown_totem_branch_once_more(bool grown, int branches)
    {
        if (!Ready) return;
        var (s, _) = Placed(Warrior, "VolcanicFissurePlayer", [Still(212, Many)], ("melee_totems_can_be_overgrown", 1));
        if (grown) Overgrow(s, 2.6);
        int most = -1;
        Lost(s, 2.65, 9, _ =>
        {
            foreach (var run in ((System.Collections.IEnumerable)WornStats.Get(s, "_fissureRuns")!).Cast<object>())
                most = Math.Max(most, ((System.Collections.ICollection)run.GetType().GetField("Branches")!.GetValue(run)!).Count);
        });
        Assert.Equal(branches, most);
    }
}
