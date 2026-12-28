using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What a gem changed during play does to its minions, which of them go when there are too many, and a minion skill whose
/// type the data lacks.</summary>
public class MinionGemChangesPoe2Tests
{
    const string Snipers = "SummonSkeletalSnipersPlayer", Zombies = "RaiseZombiePlayer";
    const double Frame = 1 / 30.0;

    static uint Hash(string support) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == support && g.Kind == Poe2Gems.SupportKind).Hash;

    static InstanceSessionPoe2 World(IReadOnlyList<SavedGem> gems, Func<string, byte, Poe2Monster?>? minionOf = null, params SavedItem[] items)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(206, 200, 100_000_000)], items: items);
        s.PlayerClips = PresetWorldPoe2.Clips;
        if (minionOf is not null) Types(s, minionOf);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    // The world's source of minion types replaced, with none kept from entering.
    static void Types(InstanceSessionPoe2 s, Func<string, byte, Poe2Monster?> source)
    {
        typeof(InstanceSessionPoe2).GetProperty(nameof(InstanceSessionPoe2.MinionOf))!.SetValue(s, source);
        Forget(s, "_skillTypes");
    }

    static void Forget(InstanceSessionPoe2 s, string types) => ((IDictionary)typeof(InstanceSessionPoe2)
        .GetField(types, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!).Clear();

    static uint Slots => InstanceInventoriesPoe2.InventoryId(InstanceGemsPoe2.SkillSlotsRow);

    // The messages of the socket panel (GemSupportsPoe2Tests has their layout).
    static byte[] Socket(InstanceSessionPoe2 s, bool put, uint socket = 0)
    {
        var gem = s.SkillSlots.Single(e => e.X == 0);
        string at = Slots.ToString("X8") + gem.Id.ToString("X8") + socket.ToString("X8");
        return Convert.FromHexString(put ? "003900" + at + "FF0000" : "003800" + at + "00FF0000");
    }

    static byte[] Upgrade(InstanceSessionPoe2 s) => Convert.FromHexString("006000" + 1.ToString("X8") + s.MainInventory.Single().Id.ToString("X8")
        + Slots.ToString("X8") + s.SkillSlots.Single(e => e.X == 0).Id.ToString("X8") + "FF");

    static SavedItem Uncut(string effect, int level) => new(1, 0, 0, PresetWorldPoe2.Gems.UncutFor(Gem(effect).Kind, level)!.Hash, 1);

    static byte[] Want(int number) => Convert.FromHexString($"006700{Slot():X8}000000000000000007{number:X2}{number:X2}00" + new string('0', 96));

    // The entries of the client's list of what is out that these messages take away.
    static int Removed(InstanceSessionPoe2 s, IEnumerable<byte[]> sent)
    {
        byte[] none = InstanceGemsPoe2.ActorDeployed(s.PlayerId, []);
        int count = none.Length - 2;
        return sent.Where(m => m.Length > none.Length && m.AsSpan(0, 13).SequenceEqual(none.AsSpan(0, 13)) && m.AsSpan(14, count - 14).SequenceEqual(none.AsSpan(14, count - 14)))
            .Sum(m => Enumerable.Range(0, BinaryPrimitives.ReadUInt16LittleEndian(m.AsSpan(count))).Count(k => m[count + 2 + 20 * k + 19] == (byte)InstanceGemsPoe2.DeployedChange.Remove));
    }

    static List<byte[]> Messages(IEnumerable<(double At, byte[] Message)> run) => [.. run.Select(m => m.Message)];

    [Fact]
    public void A_support_taken_out_and_put_in_reaches_the_minions_that_are_out()
    {
        if (!Ready) return;
        var s = World([new(Gem(Snipers).Hash, 10, 0), new(Hash("Meat Shield I"), 1, 0, 0)]);
        Run(s, 0.1, 2);
        uint first = Assert.Single(s.MinionIds);
        double with = s.MinionFactors(first).Taken;
        Assert.Equal(0.65, with, 3);

        Assert.NotEmpty(s.Handle(Socket(s, put: false), 2));
        Run(s, 2.03, 4);
        uint second = Assert.Single(s.MinionIds);
        Assert.NotEqual(first, second);
        Assert.Equal(1, s.MinionFactors(second).Taken, 3);

        Assert.NotEmpty(s.Handle(Socket(s, put: true), 4));
        Run(s, 4.03, 6);
        uint third = Assert.Single(s.MinionIds);
        Assert.NotEqual(second, third);
        Assert.Equal(with, s.MinionFactors(third).Taken, 3);

        Run(s, 6, 16);                                                     // nothing of the old ones comes back
        Assert.Equal(third, Assert.Single(s.MinionIds));
    }

    [Fact]
    public void An_upgraded_gem_replaces_its_living_minions_and_does_not_double_a_dead_one()
    {
        if (!Ready) return;
        var s = World([new(Gem(Snipers).Hash, 5, 0)], null, Uncut(Snipers, 10));
        Run(s, 0.1, 1);
        s.Handle(Want(2), 1);
        Run(s, 1, 4);
        Assert.Equal(2, s.MinionIds.Count);
        int old = Gem(Snipers).At(5)!.Combat!.MinionLevel, better = Gem(Snipers).At(10)!.Combat!.MinionLevel;
        Assert.True(better > old);
        Assert.All(s.MinionIds, id => Assert.Equal(old, s.MinionLevel(id)));

        WornStats.Call(s, "Unsummon", 0, 4.0);
        Assert.NotEmpty(s.Handle(Upgrade(s), 4.1));
        Run(s, 4.13, 6);
        Assert.Equal(better, s.MinionLevel(Assert.Single(s.MinionIds)));    // the dead one still waits for its timer
        Run(s, 6, 16);
        Assert.Equal(2, s.MinionIds.Count);
        Assert.All(s.MinionIds, id => Assert.Equal(better, s.MinionLevel(id)));
    }

    // A Sniper gem's quality is 1 % more minion damage for each point.
    [Fact]
    public void Quality_reaches_the_minions_that_are_out()
    {
        if (!Ready) return;
        var s = World([new(Gem(Snipers).Hash, 10, 0)], null, new SavedItem(1, 0, 0, PresetWorldPoe2.Items[Poe2Crafting.GemcuttersPrism].Hash, 1));
        Run(s, 0.1, 2);
        uint first = Assert.Single(s.MinionIds);
        double without = s.MinionFactors(first).Hit;
        Assert.NotEmpty(s.Handle(Convert.FromHexString("008F00" + 1.ToString("X8") + s.MainInventory.Single().Id.ToString("X8") + Slots.ToString("X8")
            + s.SkillSlots.Single(e => e.X == 0).Id.ToString("X8")), 2));
        Assert.Equal(5, s.SkillSlots.Single(e => e.X == 0).Item.Quality);
        Run(s, 2.03, 4);
        uint second = Assert.Single(s.MinionIds);
        Assert.NotEqual(first, second);
        Assert.Equal(1.05, s.MinionFactors(second).Hit / without, 3);
    }

    // One of the two is dead: a cut to one takes that one, its entry of the client's list too.
    [Fact]
    public void A_cut_number_takes_the_dead_minion_before_the_living()
    {
        if (!Ready || GameServer.Core.Protocol.Poe2Build.Is101) return;     // 1.0.1 has another list (MinionCountPoe2Tests)
        var s = World([new(Gem(Snipers).Hash, 10, 0)]);
        Run(s, 0.1, 1);
        s.Handle(Want(2), 1);
        Run(s, 1, 4);
        Assert.Equal(2, s.MinionIds.Count);
        WornStats.Call(s, "Unsummon", 0, 4.0);
        uint living = Assert.Single(s.MinionIds);

        Assert.Equal(1, Removed(s, s.Handle(Want(1), 5)));
        Assert.Equal(living, Assert.Single(s.MinionIds));
        Assert.Equal(0, Removed(s, Messages(Run(s, 5, 16))));
        Assert.Equal(living, Assert.Single(s.MinionIds));
    }

    [Fact]
    public void A_cut_number_with_all_dead_lets_one_return()
    {
        if (!Ready || GameServer.Core.Protocol.Poe2Build.Is101) return;
        var s = World([new(Gem(Snipers).Hash, 10, 0)]);
        Run(s, 0.1, 1);
        s.Handle(Want(2), 1);
        Run(s, 1, 4);
        WornStats.Call(s, "Unsummon", 0, 4.0);
        WornStats.Call(s, "Unsummon", 0, 4.0);
        Assert.Empty(s.MinionIds);

        Assert.Equal(1, Removed(s, s.Handle(Want(1), 5)));
        Run(s, 5, 20);
        Assert.Single(s.MinionIds);
    }

    static List<uint> Lightnings(InstanceSessionPoe2 s) => [.. s.MinionIds.Where(id => s.MinionVariety(id) == InstanceSessionPoe2.LivingLightningVariety)];

    // Uses Arc from `at` on until a Living Lightning that is not in `before` is out: its id, or null.
    static uint? Summoned(InstanceSessionPoe2 s, double at, double until, ICollection<uint> before, int slot = 0)
    {
        for (double use = at; use < until; use += 1.5)
        {
            s.Handle(PresetWorldPoe2.UseOn(Slot(slot), s.MonsterId(0), 206, 200), use);
            s.Handle(Release, use + 0.05);
            for (double t = use + 0.1; t < use + 1.5; t += Frame)
            {
                s.Tick(t);
                if (Lightnings(s).FirstOrDefault(id => !before.Contains(id)) is not 0 and var made) return made;
            }
        }
        return null;
    }

    [Fact]
    public void Living_Lightning_comes_after_its_support_is_socketed_and_at_the_players_level()
    {
        if (!Ready) return;
        var s = World([new(Gem("ArcPlayer").Hash, 10, 0), new(Hash("Living Lightning I"), 1, 0, 0)]);
        // Entering made the type; without it, as for a gem that had no such support then.
        Assert.NotEmpty(s.Handle(Socket(s, put: false), 0.1));
        Forget(s, "_lightningTypes");
        Assert.Null(Summoned(s, 0.5, 4, []));
        Assert.NotEmpty(s.Handle(Socket(s, put: true), 5));
        uint first = Assert.NotNull(Summoned(s, 5.5, 12, []));
        Assert.Equal(90, s.MinionLevel(first));

        Assert.True(s.Arrange("level", 20, "91").Result.Ok);
        uint next = Assert.NotNull(Summoned(s, 20.5, 32, [first]));
        Assert.Equal(91, s.MinionLevel(next));
    }

    // The bolt in a Living Lightning's skill list is that of the support which summoned it.
    [Theory]
    [InlineData(0, "LivingLightningZapAttack")]
    [InlineData(1, "LivingLightningZapAttackTwo")]
    public void Two_gems_keep_their_own_bolts(int slot, string bolt)
    {
        if (!Ready) return;
        var s = World([new(Gem("ArcPlayer").Hash, 10, 0), new(Hash("Living Lightning I"), 1, 0, 0), new(Gem("EnervatingNovaPlayer").Hash, 10, 1), new(Hash("Living Lightning II"), 1, 1, 0)]);
        uint made = Assert.NotNull(Summoned(s, 0.5, 12, [], slot));
        object minion = WornStats.Call(s, "FindMinion", made)!;
        var monster = (Poe2Monster)minion.GetType().GetField("Monster", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(minion)!;
        Assert.Equal(PresetWorldPoe2.Gems.Triggered(bolt)!.At(10)!.EffectsPerLevelRow, monster.Object.Skills!.Single(k => k.Id == InstanceSessionPoe2.BoltSkillId).EffectsPerLevelRow);
    }

    // Without the type of its level a persistent skill stays off and holds no Spirit; its data is asked for once.
    [Fact]
    public void A_minion_skill_without_a_type_reserves_nothing()
    {
        if (!Ready) return;
        int missing = Gem(Snipers).At(10)!.Combat!.MinionLevel, asked = 0;
        Poe2Monster? Without(string variety, byte level)
        {
            if (level != missing) return PresetWorldPoe2.Minion(variety, level);
            asked++;
            return null;
        }
        var s = World([new(Gem(Snipers).Hash, 10, 0)], Without);
        Run(s, 0.1, 5);
        Assert.Empty(s.MinionIds);
        Assert.Equal(0, s.SpiritReserved);
        s.Handle(Want(1), 5);                                              // switched on by hand: refused as well
        s.Handle(Want(2), 5.1);
        Assert.Equal((0, 0), (s.MinionIds.Count, s.SpiritReserved));
        Assert.Equal(1, asked);

        var there = World([new(Gem(Snipers).Hash, 9, 0)], Without);
        Run(there, 0.1, 5);
        Assert.Single(there.MinionIds);
        Assert.True(there.SpiritReserved > 0);
    }

    // An upgrade to a level without a type leaves the minions that are out.
    [Fact]
    public void An_upgrade_to_a_level_without_a_type_keeps_the_minions()
    {
        if (!Ready) return;
        int missing = Gem(Snipers).At(10)!.Combat!.MinionLevel;
        var s = World([new(Gem(Snipers).Hash, 5, 0)], (variety, level) => level == missing ? null : PresetWorldPoe2.Minion(variety, level), Uncut(Snipers, 10));
        Run(s, 0.1, 2);
        uint first = Assert.Single(s.MinionIds);
        Assert.NotEmpty(s.Handle(Upgrade(s), 2));
        Run(s, 2.03, 6);
        Assert.Equal(first, Assert.Single(s.MinionIds));
    }

    [Theory]
    [InlineData(Zombies)]
    [InlineData("ShockwaveTotemPlayer")]
    public void A_raise_or_totem_without_a_type_costs_nothing(string effect)
    {
        if (!Ready) return;
        int Spent(bool typed)
        {
            var s = Fight(effect, 10, [Still(206, 200)], CharacterClass.Witch);
            if (!typed) Types(s, (_, _) => null);
            s.Arrange("mana", 0.01, "off");
            s.GainCharges(ChargeTypePoe2.Power, 1, 0.1);
            int before = s.PlayerMana;
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 4, 0), 0.2);
            return before - s.PlayerMana;
        }
        Assert.True(Spent(true) > 0);
        Assert.Equal(0, Spent(false));
    }
}
