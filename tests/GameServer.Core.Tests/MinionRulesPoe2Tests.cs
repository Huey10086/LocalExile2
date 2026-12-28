using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What holds whatever takes a minion's or totem's life, how many minions a skill keeps out when they cost no Spirit, and how fast
/// they rise again.</summary>
public class MinionRulesPoe2Tests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const string CannotDie = "totems_cannot_die_if_summoned_recently", WoodenWall = "damage_removed_from_your_nearest_totem_before_life_or_es_%",
        Snipers = "SummonSkeletalSnipersPlayer", SpellTotem = "SummonMetaTotemSpellTotemPlayer";
    const int Big = 10_000_000;

    internal static T Get<T>(object of, string field) => (T)of.GetType().GetField(field, Any)!.GetValue(of)!;
    static List<object> Minions(InstanceSessionPoe2 s) => [.. ((IList)WornStats.Get(s, "_minions")!).Cast<object>()];

    static (InstanceSessionPoe2 S, uint Totem) Placed(string effect, params (string Stat, int Value)[] stats)
    {
        var s = Fight(effect, 20, [Still(212, 200, Big)], effect is "DarkEffigyPlayer" or SpellTotem ? CharacterClass.Witch : CharacterClass.Warrior);
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        if (effect == SpellTotem) WornStats.Call(s, "PlaceMetaTotem", Slot(), (205, 200), 0, 0, 2.5);
        else Use(s, 2, 3, 5);
        return (s, Assert.Single(s.MinionIds));
    }

    // Deadly to it, by a monster's hit and by a loss that is no hit, soon after it was summoned and after four seconds.
    [Theory]
    [InlineData("ShockwaveTotemPlayer")]
    [InlineData("DarkEffigyPlayer")]
    [InlineData("ArtilleryBallistaPlayer")]
    [InlineData(SpellTotem)]
    public void A_totem_summoned_recently_survives_whatever_takes_its_life(string effect)
    {
        if (!Ready) return;
        int Left(bool hit, double at, params (string, int)[] stats)
        {
            var (s, totem) = Placed(effect, stats);
            if (hit) SpiritKitPoe2.HitIllusion(s, totem, Big, at);
            else WornStats.Call(s, "HurtMinion", WornStats.Call(s, "FindMinion", totem), Big, at);
            return s.MinionIds.Count == 0 ? 0 : s.MinionLife(totem)!.Value;
        }
        foreach (bool hit in new[] { false, true })
        {
            Assert.Equal(0, Left(hit, 3));
            Assert.Equal(1, Left(hit, 3, (CannotDie, 1)));
            Assert.Equal(0, Left(hit, 7.5, (CannotDie, 1)));
        }
    }

    // Wooden Wall: what the totem takes for the player.
    [Fact]
    public void A_totem_summoned_recently_survives_what_it_takes_for_the_player()
    {
        if (!Ready) return;
        int Left(params (string, int)[] stats)
        {
            var (s, totem) = Placed("ShockwaveTotemPlayer", [(WoodenWall, 100), .. stats]);
            object hurt = Activator.CreateInstance(typeof(InstanceSessionPoe2).GetNestedType("Hurt", Any)!, true)!;
            hurt.GetType().GetField("Damage", Any)!.SetValue(hurt, Big);
            WornStats.Call(s, "TotemTakes", hurt, 3.0);
            return s.MinionIds.Count == 0 ? 0 : s.MinionLife(totem)!.Value;
        }
        Assert.Equal(0, Left());
        Assert.Equal(1, Left((CannotDie, 1)));
    }

    // ---- How many ----

    static byte[] Want(byte number) => Convert.FromHexString($"006700{Slot():X8}000000000000000007{number:X2}{number:X2}{number:X2}" + new string('0', 96));

    // A Sniper gem changed: no gem of the data brings a persistent minion skill without Spirit yet.
    static InstanceSessionPoe2 Changed(Func<Poe2Gems.Gem, Poe2Gems.Gem> change, string? support = null, params (string Stat, int Value)[] stats)
    {
        var table = PresetWorldPoe2.Gems;
        var gems = table.Gems.Select(g => g.Effect.Id == Snipers ? change(g) : g).ToList();
        List<SavedGem> socketed = [new(Gem(Snipers).Hash, 1, 0)];
        if (support is not null) socketed.Add(new(table.Gems.First(g => g.Name == support && g.Kind == Poe2Gems.SupportKind).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(new Poe2Gems(gems, []), CharacterClass.Witch, socketed, [Still(400, 400)]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.BonusSpirit += 100 - s.SpiritMaximum;
        Run(s, 0.1, 2);
        return s;
    }

    static Poe2Gems.Gem Costing(Poe2Gems.Gem gem, int spirit) => gem with { Levels = [.. gem.Levels.Select(l => l.Combat is { } c ? l with { Combat = c with { Spirit = spirit } } : l)] };

    static Poe2Gems.Gem Stolen(Poe2Gems.Gem gem) => gem with
    {
        Effect = gem.Effect with { Sets = [gem.Effect.Sets![0] with { Flags = [.. gem.Effect.Sets[0].Flags, InstanceSessionPoe2.StolenKalguuran] }, .. gem.Effect.Sets.Skip(1)] },
    };

    static object On(InstanceSessionPoe2 s) => ((IDictionary)WornStats.Get(s, "_activePersistent")!).Values.Cast<object>().Single();
    static int Life(InstanceSessionPoe2 s) => (int)On(s).GetType().GetProperty("LifePermyriad")!.GetValue(On(s))!;

    [Fact]
    public void Minions_that_cost_nothing_are_no_more_than_the_skill_starts_with()
    {
        if (!Ready) return;
        var free = Changed(Stolen, null, ("infilitrator_stolen_kalguuran_skill_no_reservation", 1));
        Assert.Equal((1, 0), (free.MinionIds.Count, free.SpiritReserved));
        free.Handle(Want(200), 2);
        Run(free, 2, 8);
        Assert.Equal((1, 0), (free.MinionIds.Count, free.SpiritReserved));

        // With its Spirit the same gem keeps its counts: as many as asked for, and as fit.
        var paid = Changed(g => Costing(Stolen(g), 20));
        paid.Handle(Want(3), 2);
        Run(paid, 2, 8);
        Assert.Equal((3, 60), (paid.MinionIds.Count, paid.SpiritReserved));
        paid.Handle(Want(200), 8);
        Run(paid, 8, 14);
        Assert.Equal((5, 100), (paid.MinionIds.Count, paid.SpiritReserved));
    }

    // Atziri's Communion takes no minion skill; one that it did take would reserve life for each minion (0x1427d5550 is of one).
    [Fact]
    public void Minions_that_reserve_life_reserve_it_each_and_leave_some()
    {
        if (!Ready) return;
        const int Each = 20 * 66;
        var s = Changed(g => Costing(g, 20) with { SkillData = g.SkillData! with { Types = [.. g.SkillData.Types.Where(t => t != "CreatesMinion")] } }, "Atziri's Communion");
        Assert.Equal((1, 0, Each), (s.MinionIds.Count, s.SpiritReserved, Life(s)));
        int one = s.PlayerLife;
        s.Handle(Want(3), 2);
        Assert.Equal((0, 3 * Each), (s.SpiritReserved, Life(s)));
        Assert.True(s.PlayerLife < one);
        Assert.Equal((int)WornStats.Call(s, "LifeKept")!, s.PlayerLife);
        Run(s, 2, 6);
        Assert.Equal(3, s.MinionIds.Count);
        s.Handle(Want(200), 6);
        Run(s, 6, 12);
        Assert.Equal((7, 7 * Each), (s.MinionIds.Count, Life(s)));      // the eighth would take all of it
        Assert.True(s.PlayerLife > 0);
    }

    // life_reservation_permyriad is of total_base_spirit_reservation, which has the supports' multipliers (0x1427d5550, 0x1427d1280).
    [Fact]
    public void Life_for_Spirit_counts_the_supports_multiplier()
    {
        if (!Ready) return;
        var herald = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "HeraldOfAshPlayer");
        uint Support(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SupportKind).Hash;
        var desire = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Dialla's Desire" && g.Kind == Poe2Gems.SupportKind);
        int multiplier = desire.SupportData!.At(1)!.ReservationMultiplier;
        Assert.NotEqual(100, multiplier);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch,
            [new(herald.Hash, 1, 0), new(Support("Atziri's Communion"), 1, 0, 0), new(desire.Hash, 1, 0, 1)], [Still(400, 400)]);
        Run(s, 0.1, 1);
        Assert.Equal(herald.At(1)!.Combat!.Reservation * multiplier / 100 * 66, Life(s));
    }

    // ---- How fast ----

    // A pack's gem has 100 ms between two of it (skill_minion_summon_delay_interval_ms); any other skill's rise 0.3 seconds apart (ours).
    [Theory]
    [InlineData("WolfPackPlayer", 0.1)]
    [InlineData("SummonSkeletalWarriorsPlayer", 0.3)]
    public void Minions_brought_back_rise_at_the_skills_own_interval(string effect, double interval)
    {
        if (!Ready) return;
        var s = Fight(effect, 20, [Still(400, 400)], CharacterClass.Witch, [], []);
        s.BonusSpirit += 1000;
        Run(s, 0.1, 4);
        int count = s.MinionIds.Count;
        Assert.True(count >= 2, $"{count}");
        var due = (IList)WornStats.Get(s, "_resummons")!;
        void Rise(Action comes)
        {
            ((IList)WornStats.Get(s, "_minions")!).Clear();
            due.Clear();
            comes();
            var times = due.Cast<(uint Skill, double At, bool Revived)>().Select(r => r.At).ToList();
            Assert.Equal(count, times.Count);
            for (int n = 0; n < count; n++) Assert.Equal(5 + n * interval, times[n], 6);
        }
        Rise(() => WornStats.Call(s, "KeepMinions", (byte)0, 5.0));     // the gem or its supports changed
        ((IDictionary)WornStats.Get(s, "_activePersistent")!).Clear();
        Rise(() => Assert.NotNull(WornStats.Call(s, "Activate", (byte)0, 5.0)));     // switched on
    }
}
