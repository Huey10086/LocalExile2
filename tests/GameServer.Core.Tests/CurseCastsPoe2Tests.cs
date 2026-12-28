using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a curse cast by hand does beside its curse (InstanceSessionPoe2.SpellCopies.cs), and which casts call Raging Spirits.</summary>
public class CurseCastsPoe2Tests
{
    const double Frame = 1 / 30.0;
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect);
    static uint Hash(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name).Hash;

    static Poe2Monster Still(int x, int y) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 10,
        new MonsterObjectPoe2(x, y, 100_000_000, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(10, 1000, 0, 0, 0, 0, 0) };

    // The skill in slot 0 with its supports, Raging Spirits (or nothing) in slot 1.
    static InstanceSessionPoe2 World(string skill, int level, bool spirits, string[] supports, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(Gem(skill).Hash, level, 0), .. supports.Select((s, i) => new SavedGem(Hash(s), 1, 0, (byte)i))];
        if (spirits) gems.Add(new(Gem("RagingSpiritsPlayer").Hash, 1, 1));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, monsters.Length > 0 ? monsters : [Still(320, 320)]);
        s.CombatRules = true;
        s.Arrange("mana", 0.01, "on");
        for (double t = 0.1; t < 1; t += Frame) s.Tick(t);
        return s;
    }

    // The most minions there are within three seconds of one use on empty ground.
    static int Called(InstanceSessionPoe2 s)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.05);
        int most = 0;
        for (double t = 1.05; t < 4; t += Frame) { s.Tick(t); most = Math.Max(most, s.MinionIds.Count); }
        return most;
    }

    // A spirit per 15 units of radius: 15 at level 1, 20 at level 7, 31 at level 20.
    [Theory]
    [InlineData("ElementalWeaknessPlayer", 1, 1)]
    [InlineData("ElementalWeaknessPlayer", 7, 1)]
    [InlineData("ElementalWeaknessPlayer", 20, 2)]
    [InlineData("FlammabilityPlayer", 20, 2)]
    [InlineData("DespairPlayer", 20, 0)]
    public void A_fire_curse_calls_raging_spirits_and_another_does_not(string curse, int level, int spirits)
    {
        if (!Ready) return;
        Assert.Equal(spirits, Called(World(curse, level, true, [])));
        Assert.Equal(0, Called(World(curse, level, false, [])));
    }

    // The support takes a fifth of the area from the curse itself (support_spell_cascade_area_of_effect_+%_final) and another from its
    // cascades: of 15 units of radius at level 1 the curse keeps 13, of 17 at level 3 it keeps 15 and a cascade has less, of 20 at level 7
    // both have 15. A spirit needs 15.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 1)]
    [InlineData(7, 2)]
    public void Spell_Cascade_brings_a_small_fire_curse_to_two_spirits(int level, int spirits)
    {
        if (!Ready) return;
        Assert.Equal(spirits, Called(World("ElementalWeaknessPlayer", level, true, ["Spell Cascade"])));
    }

    // Who is cursed, by cell, and how long after the use it began.
    static Dictionary<(int X, int Y), double> Cursed(params string[] supports)
    {
        (int X, int Y)[] cells = [.. from x in Enumerable.Range(-14, 29) from y in Enumerable.Range(-14, 29) where (x, y) != (0, 0) select (x * 5, y * 5)];
        var s = World("ElementalWeaknessPlayer", 7, false, supports, [.. cells.Select(c => Still(220 + c.X, 200 + c.Y))]);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.05);
        var cursed = new Dictionary<(int, int), double>();
        for (double t = 1.05; t < 4; t += Frame)
        {
            s.Tick(t);
            for (int i = 0; i < cells.Length; i++)
                if (!cursed.ContainsKey(cells[i]) && s.MonsterDebuffs(i, t).Count > 0) cursed[cells[i]] = t - 1;
        }
        return cursed;
    }

    [Fact]
    public void Spell_Cascade_curses_to_both_sides_a_quarter_second_later()
    {
        if (!Ready) return;
        var plain = Cursed();
        var with = Cursed("Spell Cascade");
        Assert.All(plain, c => Assert.InRange(c.Value, 1.5 - 2 * Frame, 1.5 + 2 * Frame));
        var sides = with.Where(c => !plain.ContainsKey(c.Key)).ToList();
        Assert.True(sides.Count > 4);
        Assert.All(sides, c => Assert.InRange(c.Value, 1.75 - 2 * Frame, 1.75 + 2 * Frame));
        var far = sides.MaxBy(c => c.Key.X * c.Key.X + c.Key.Y * c.Key.Y).Key;
        Assert.Contains(sides, c => c.Key.X * far.X + c.Key.Y * far.Y > 0);
        Assert.Contains(sides, c => c.Key.X * far.X + c.Key.Y * far.Y < 0);
    }

    [Fact]
    public void Spell_Echo_curses_again_with_more_area_half_a_second_later()
    {
        if (!Ready) return;
        var plain = Cursed();
        var more = Cursed("Spell Echo").Where(c => !plain.ContainsKey(c.Key)).ToList();
        Assert.NotEmpty(more);
        Assert.All(more, c => Assert.InRange(c.Value, 2 - 2 * Frame, 2 + 2 * Frame));
    }

    // "Triggering a Skill does not count as using it" (KeywordPopups Trigger).
    [Fact]
    public void A_triggered_fire_spell_calls_no_raging_spirits()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Fight(bool meta)
        {
            List<SavedGem> gems = [new(Gem("RagingSpiritsPlayer").Hash, 1, 0)];
            if (meta) gems.AddRange([new(Gem("MetaCastOnCritPlayer").Hash, 1, 1), new(Gem("FireballPlayer").Hash, 1, 1, 0)]);
            else gems.Add(new(Gem("FireballPlayer").Hash, 1, 1));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(215, 200)]);
            s.CombatRules = true;
            s.Arrange("mana", 0.01, "on");
            for (double t = 0.1; t < 1; t += Frame) s.Tick(t);
            return s;
        }
        int Most(InstanceSessionPoe2 s)
        {
            int most = 0;
            for (double t = 1.05; t < 4; t += Frame) { s.Tick(t); most = Math.Max(most, s.MinionIds.Count); }
            return most;
        }
        var hand = Fight(false);
        hand.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), hand.MonsterId(0), 215, 200), 1);
        hand.Handle(Convert.FromHexString("01AC00"), 1.05);
        Assert.True(Most(hand) > 0);
        var trigger = Fight(true);
        int life = trigger.MonsterLife(0);
        string onCritical = (string)typeof(InstanceSessionPoe2).GetField("EnergyOnCrit", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        WornStats.Call(trigger, "GainEnergy", onCritical, 1000.0, 0u, 0, 1.0, null);
        Assert.Equal(0, Most(trigger));
        Assert.True(trigger.MonsterLife(0) < life, "the triggered spell hits");
    }
}
