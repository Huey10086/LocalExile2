using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Mana Tempest at its gem's first and last level, each with a Fireball of level 1 beside it.</summary>
public class ManaTempestPoe2Tests
{
    const int Big = 100_000_000;

    static InstanceSessionPoe2 World(int level, params (int X, int Y)[] monsters)
    {
        var s = Fight("ManaTempestPlayer", level, [.. monsters.Select(m => Still(m.X, m.Y, Big, level: 1))], CharacterClass.Sorceress, [], "FireballPlayer");
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
        s.CombatRules = true;
        return s;
    }

    static int Stat(int level, string id) => Gem("ManaTempestPlayer").At(level)!.Combat!.Sets![0].Stats[id];
    static double MaximumMana(InstanceSessionPoe2 s) => (int)typeof(InstanceSessionPoe2).GetField("_maximumMana",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;
    static ushort Id(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);

    // "Empowered Spells gain {0}% of Damage as Extra Lightning Damage"
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_spell_cast_in_the_storm_gains_lightning_damage(int level)
    {
        if (!Ready) return;
        double Fireball(bool storm)
        {
            var s = World(level, (230, 200));
            if (storm) Use(s, 1, 3, 20);
            s.Arrange("mana", 3, "off");               // the storm empowers a spell that costs mana
            s.SetPools(mana: SceneSetupPoe2.Plenty);      // or it drains the last of it before the hit
            Assert.Equal(storm, s.ManaTempestDrain is not null);
            Use(s, 3, 6, 30, slot: 1, target: 0);
            return Lost(s, 0, Big);
        }
        double without = Fireball(false), with = Fireball(true);
        Assert.True(without > 0);
        double gain = Stat(level, "non_skill_base_all_damage_%_to_gain_as_lightning_with_spells_from_buff") / 100.0;
        // Whole points per hit: two hits of it, each off by one at most.
        Assert.InRange(with - without * (1 + gain), -3, 3);
    }

    // "Empowered Spells Split to {0} additional targets": others within 60 cells of the one struck, each out of the explosion's reach.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Its_projectile_splits_to_more_targets_near_the_one_struck(int level)
    {
        if (!Ready) return;
        foreach (bool storm in new[] { false, true })
        {
            var s = World(level, (230, 200), (230, 245), (230, 155), (265, 225), (265, 175), (300, 200));
            if (storm) Use(s, 1, 3, 20);
            s.Arrange("mana", 3, "off");               // the storm empowers a spell that costs mana
            s.SetPools(mana: SceneSetupPoe2.Plenty);      // or it drains the last of it before the hit
            Use(s, 3, 6, 30, slot: 1, target: 0);
            int hit = Enumerable.Range(1, 4).Count(i => Lost(s, i, Big) > 0);
            Assert.True(Lost(s, 0, Big) > 0);
            Assert.Equal(storm ? Stat(level, "mana_tempest_empowered_spells_split_to_X_additional_targets") : 0, hit);
            Assert.Equal(0, Lost(s, 5, Big));   // 70 cells from it
        }
    }

    // 1 % of the maximum mana a second, and 30 % of what is spent in it on top.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_drains_mana_and_faster_the_more_is_spent(int level)
    {
        if (!Ready) return;
        double Left(bool storm, bool cast)
        {
            var s = World(level, (230, 200));
            if (storm) Use(s, 1, 3, 20);
            s.Arrange("mana", 0, "off");
            s.SetPools(mana: 200);
            if (storm) Assert.Equal(MaximumMana(s) * 0.01, s.ManaTempestDrain!.Value, 6);
            double drain = s.ManaTempestDrain ?? 0;
            Use(s, 3, 3.5, 30, slot: cast ? 1 : 5, target: 0);
            if (storm && cast) Assert.Equal(drain + 0.3 * Gem("FireballPlayer").At(1)!.Combat!.Mana, s.ManaTempestDrain!.Value, 6);
            double before = s.PlayerMana;
            Run(s, 3.5, 8.5);
            Assert.Equal(storm, s.ManaTempestDrain is not null);
            return before - s.PlayerMana + 0;
        }
        double maximum = MaximumMana(World(level)), spent = Gem("FireballPlayer").At(1)!.Combat!.Mana;
        Assert.InRange(Left(true, false) - Left(false, false), maximum * 0.05 - 2, maximum * 0.05 + 2);
        Assert.InRange(Left(true, true) - Left(false, true), (maximum * 0.01 + 0.3 * spent) * 5 - 2, (maximum * 0.01 + 0.3 * spent) * 5 + 2);
    }

    // It ends 2 seconds after the player has left it, not when the player comes back before, and at once without mana; then it cools down
    // for a second. The client gets the buff before the storm, which looks for it, and hears of the way out and back.
    [Fact]
    public void It_ends_when_left_or_out_of_mana()
    {
        if (!Ready) return;
        var s = World(1, (230, 200));
        var sent = Use(s, 1, 3, 20).Select(m => m.Message).ToList();
        int storm = sent.FindIndex(m => Id(m) == InstanceSkillsPoe2.DetachedActionId), buff = sent.FindIndex(m => Id(m) == InstanceBuffsPoe2.AddBuffId);
        Assert.InRange(buff, 0, storm - 1);
        Assert.Equal(20 + 2 + 9, sent[storm].Length - 2);   // header 11, id 2, skill 4, sequence 2, clone 1, length 2, data 9
        List<byte> Events(double from, double until) => [.. Run(s, from, until).Where(m => Id(m.Message) == InstanceSkillsPoe2.ActionDataId).Select(m => m.Message[^1])];

        s.Arrange("tp", 3, "225", "200");     // 25 cells: outside 26 units, 23.9 cells
        Assert.Equal([0], Events(3, 4.5));
        s.Arrange("tp", 4.5, "221", "200");
        Assert.Equal([1], Events(4.5, 8));
        Assert.NotNull(s.ManaTempestDrain);
        Use(s, 8, 9, 20);                        // no second one while it stands
        Assert.NotNull(s.ManaTempestDrain);
        s.Arrange("tp", 9, "225", "200");
        Run(s, 9, 10.9);
        Assert.NotNull(s.ManaTempestDrain);
        Run(s, 10.9, 11.1);
        Assert.Null(s.ManaTempestDrain);
        Use(s, 11.5, 13, 20);                    // still on cooldown
        Assert.Null(s.ManaTempestDrain);
        Use(s, 13, 15, 20);
        Assert.NotNull(s.ManaTempestDrain);

        s.Arrange("mana", 0, "off");
        // Spending makes it outrun the regeneration; the player has not left it. With mana for ever it stands as long.
        double t = 15;
        for (; t < 60 && s.ManaTempestDrain is not null; t += 1.5) Use(s, t, t + 1.5, 30, slot: 1, target: 0);
        Assert.True(s.ManaTempestDrain is null, $"stands at {t} with {s.PlayerMana} mana");
        var endless = World(1, (230, 200));
        Use(endless, 1, 3, 20);
        for (double u = 3; u < 3 + t - 15; u += 1.5) Use(endless, u, u + 1.5, 30, slot: 1, target: 0);
        Assert.NotNull(endless.ManaTempestDrain);
    }
}
