using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>Whispers of the Damned: linked monsters lose life with the one that takes chaos damage, and the melee attacks the
/// warcry empowers gain chaos damage.</summary>
public class LinkedFatesPoe2Tests
{
    const int Life = 1_000_000;

    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100
        && PresetWorldPoe2.Gems.Gems.Any(g => g.Name == "Whispers of the Damned" && g.Kind == Poe2Gems.SkillKind);

    static InstanceSessionPoe2 World(string skill, int wieldable, params (int X, int Y)[] at)
    {
        SavedGem Gem(string name, int slot) => new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SkillKind).Hash, slot == 0 ? 1 : 20, slot);
        List<Poe2Monster> monsters = [.. at.Select(c => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(c.X, c.Y, Life, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique }))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [Gem("Whispers of the Damned", 0), Gem(skill, 1)], monsters);
        s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == wieldable && Poe2Items.IsGearBase(t) && Item.CanSerialize(t.Components))
            .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static void Use(InstanceSessionPoe2 s, byte slot, double at, double until, uint? target = null)
    {
        uint skill = InstanceGemsPoe2.GemSkillId(slot);
        s.Handle(target is uint id ? PresetWorldPoe2.UseOn(skill, id, 205, 200) : PresetWorldPoe2.UseAt(skill, 5, 0), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
        for (double t = at + 0.05; t < until; t += 1 / 30.0) s.Tick(t);
    }

    [Fact]
    public void The_monsters_within_the_warcrys_radius_are_linked_for_its_duration()
    {
        if (!Ready) return;
        var s = World("Armour Breaker", 5, (205, 200), (205, 220), (290, 200));
        Use(s, 0, 1, 3);
        Assert.True(s.MonsterLinked(0, 3));
        Assert.True(s.MonsterLinked(1, 3));
        Assert.False(s.MonsterLinked(2, 3));
        Assert.Single(s.BuffsOn(s.MonsterId(1)));
        Assert.Empty(s.BuffsOn(s.MonsterId(2)));
        double end = 3;
        while (s.MonsterLinked(0, end) && end < 60) end += 0.01;
        Assert.InRange(end, 7.1, 8.1);      // 6.1 s from the shout, which is within the second of its action
    }

    [Theory]
    [InlineData(2, 0.8)]        // 10 % less per linked target
    [InlineData(4, 0.6)]
    [InlineData(7, 0.5)]        // at most 50 % less
    public void An_empowered_attacks_chaos_takes_a_quarter_of_it_from_each_linked_monster(int linked, double less)
    {
        if (!Ready) return;
        (int X, int Y)[] at = [(205, 200), .. Enumerable.Range(1, linked - 1).Select(k => (190 + 3 * k, 225))];
        double Struck(bool shout, out double[] others)
        {
            var s = World("Armour Breaker", 5, at);
            if (shout) Use(s, 0, 1, 3);
            Use(s, 1, 3, 5, s.MonsterId(0));
            others = [.. Enumerable.Range(1, linked - 1).Select(k => Life - (double)s.MonsterLife(k))];
            return Life - (double)s.MonsterLife(0);
        }
        Assert.True(Struck(false, out var none) > 0);
        Assert.All(none, lost => Assert.Equal(0, lost));
        double struck = Struck(true, out var lost);
        // The hit is physical and 30 % of it more as chaos; what the zombie's armour takes of the first is a few percent.
        double most = struck * 0.25 * less, chaos = struck * 0.3 / 1.3;
        Assert.All(lost, l => Assert.InRange(l, Math.Floor(chaos * 0.25 * less) - 1, Math.Ceiling(chaos * 0.25 * less * 1.25) + 1));
        Assert.All(lost, l => Assert.True(l > 0 && l < most, $"{l} of {struck}"));
    }

    [Fact]
    public void It_empowers_an_attack_with_a_bow_too()
    {
        if (!Ready) return;
        var s = World("Lightning Arrow", PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Lightning Arrow").Weapons![0], (205, 200), (190, 235));
        Use(s, 0, 1, 3);
        int before = s.EmpoweredAttacks;
        Use(s, 1, 3, 5, s.MonsterId(0));
        Assert.Equal(before - 1, s.EmpoweredAttacks);
        Assert.True(s.MonsterLife(1) < Life);
    }

    [Fact]
    public void Chaos_damage_over_time_is_shared_and_fire_is_not()
    {
        if (!Ready) return;
        double Shared(string skill, out double struck)
        {
            var s = World(skill, 5, (205, 200), (190, 235));
            Use(s, 0, 1, 2);
            Use(s, 1, 2, 6, s.MonsterId(0));
            struck = Life - (double)s.MonsterLife(0);
            return Life - (double)s.MonsterLife(1);
        }
        double lost = Shared("Essence Drain", out double chaos);
        Assert.True(chaos > 0);
        Assert.InRange(lost, chaos * 0.2 - 2, chaos * 0.2 + 2);
        Assert.Equal(0, Shared("Flame Wall", out _));
    }

    // The first and the last level: 6.1 and 8 seconds, 30 and 49 % of the damage more as chaos.
    [Theory]
    [Trait("Confirms", "WhispersOfTheDamnedPlayer")]
    [InlineData(1, 6.1, 0.30)]
    [InlineData(20, 8.0, 0.49)]
    public void Its_duration_and_its_chaos_grow_with_the_level(int level, double seconds, double chaos)
    {
        if (!Ready) return;
        (InstanceSessionPoe2 S, double Shouted) Shout(bool shout)
        {
            var s = SkillsWestWorldPoe2.Fight("WhispersOfTheDamnedPlayer", level, [SkillsWestWorldPoe2.Still(205, 200), SkillsWestWorldPoe2.Still(205, 215)],
                CharacterClass.Warrior, [SkillsWestWorldPoe2.Base(5)], "ArmourBreakerPlayer");
            Use(s, 0, 1, 1.05);
            double at = 1.05;
            if (shout) for (; !s.MonsterLinked(1, at) && at < 10; at += 0.01) s.Tick(at);
            return (s, at);
        }
        var (one, from) = Shout(true);
        double end = from;
        while (one.MonsterLinked(1, end) && end < 60) end += 0.01;
        Assert.InRange(end - from, seconds - 0.05, seconds + 0.05);
        Use(one, 1, 3, 5, one.MonsterId(0));
        double struck = SkillsWestWorldPoe2.Lost(one, 0), shared = SkillsWestWorldPoe2.Lost(one, 1);
        // Two are linked: a quarter of the chaos damage, 20 % less.
        double expected = struck * chaos / (1 + chaos) * 0.25 * 0.8;
        Assert.InRange(shared, expected - 1.5, expected + 1.5);
    }
}
