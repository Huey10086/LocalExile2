using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a curse cast by hand does beside its curse (InstanceSessionPoe2.SpellCopies.cs), and which casts call Raging Spirits.</summary>
public class CurseCastsPoe2Tests
{
    const double Frame = 1 / 30.0;
    static bool Ready => PresetWorldPoe2.Ready;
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
    static Dictionary<(int X, int Y), double> Cursed(params string[] supports) => CursedBy("ElementalWeaknessPlayer", 7, supports);

    static Dictionary<(int X, int Y), double> CursedBy(string curse, int level, params string[] supports)
    {
        (int X, int Y)[] cells = [.. from x in Enumerable.Range(-14, 29) from y in Enumerable.Range(-14, 29) where (x, y) != (0, 0) select (x * 5, y * 5)];
        var s = World(curse, level, false, supports, [.. cells.Select(c => Still(220 + c.X, 200 + c.Y))]);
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

    // Twice the radius x 0.67 (0x141dafcb2), for a curse of any type: Despair's 31 units at level 20 are 27 with the support, 36 cells.
    [Fact]
    public void Spell_Cascade_lays_a_chaos_curse_as_far_out_as_its_own_radius_asks()
    {
        if (!Ready) return;
        static double Farthest(IEnumerable<(int X, int Y)> cells) => cells.Max(c => Math.Sqrt(c.X * c.X + c.Y * c.Y));
        Assert.InRange(Farthest(CursedBy("DespairPlayer", 20).Keys), 25, 40);
        Assert.InRange(Farthest(CursedBy("DespairPlayer", 20, "Spell Cascade").Keys), 50, 70);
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

    [Theory]
    [InlineData(-1)] // roll before contact
    [InlineData(0)]  // no roll
    [InlineData(1)]  // roll after contact, before the cascade or echo
    public void Dodge_before_release_cancels_the_curse_and_its_copies(int roll)
    {
        if (!Ready || !Poe2AnimationClips.Enabled) return;
        const string effect = "ElementalWeaknessPlayer";
        var s = World(effect, 20, true, ["Spell Cascade"], Still(220, 200));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.BonusPlayerStats[InstanceSessionPoe2.EchoChance] = 100;
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 1);
        double seconds = (double)SkillsEastWorldPoe2.Field(s, "_attackFreeAt")! - 1;
        var (clip, gap) = s.PlayerClips.Contact(Poe2Classes.Of(CharacterClass.Witch).ObjectType, effect, null, null, seconds);
        Assert.Null(gap);
        double contact = 1 + clip!.Contacts[0];
        Assert.True(contact > 1.1);
        s.Handle(SkillsWestWorldPoe2.Release, 1.02);
        if (roll != 0)
        {
            double when = contact + roll * 0.08;
            s.Tick(when);
            Assert.Contains(s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 15), when), m => m is [0x01, 0xc8, ..]);
            s.Handle(SkillsWestWorldPoe2.Release, when + 0.01);
        }
        int most = 0;
        double first = double.PositiveInfinity;
        for (double t = contact + 0.11; t < contact + 3; t += Frame)
        {
            s.Tick(t);
            most = Math.Max(most, s.MinionIds.Count);
            int echoes = s.PlayerState("number_of_spells_echoed_recently", t);
            Assert.Equal(roll >= 0 ? 1 : 0, echoes);       // the spell counts as echoed once it has gone off
            if (s.MonsterDebuffs(0, t).Contains(effect)) first = Math.Min(first, t);
        }
        Assert.Equal(roll >= 0, most > 0);
        if (roll < 0) Assert.True(double.IsPositiveInfinity(first));
        else Assert.InRange(first - contact, 1.5 - Frame, 1.5 + 2 * Frame);
    }

    [Theory]
    [InlineData("Unleash", 0, 3)]
    [InlineData("Tul's Avalanche", 1, 3)]       // one spell echoed, however many echoes
    public void A_hand_cast_curse_spends_seals_once_and_distinguishes_echoes(string support, int echoed, int count)
    {
        if (!Ready || !PresetWorldPoe2.Clips.HasRepeatZones) return;
        var s = World("DespairPlayer", 7, false, [support], Still(220, 200));
        s.PlayerClips = PresetWorldPoe2.Clips;
        SkillsWestWorldPoe2.Run(s, 1, 6);
        if (echoed > 0) for (int k = 0; k < 4; ++k) WornStats.Call(s, "SealsOnBlock");
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        Assert.Equal(2, s.Seals(skill));
        s.Handle(PresetWorldPoe2.UseAt(skill, 20, 0), 6);
        Assert.Equal(0, s.Seals(skill));
        s.Handle(SkillsWestWorldPoe2.Release, 6.02);
        SkillsWestWorldPoe2.Run(s, 6.03, 7.55);
        Assert.Equal(count, ((System.Collections.ICollection)SkillsEastWorldPoe2.Field(s, "_pendingCurses")!).Count);
        Assert.Equal(echoed, s.PlayerState("number_of_spells_echoed_recently", 7.55));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public void A_roll_cuts_only_unreleased_hex_repeats_and_preserves_their_predecessors_echoes(bool interrupt, int released)
    {
        if (!Ready || !PresetWorldPoe2.Clips.HasRepeatZones) return;
        const string effect = "EnfeeblePlayer";
        var s = World(effect, 7, false, [], Still(220, 200));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.BonusPlayerStats[InstanceSessionPoe2.ExtraSpellRepeat] = 100;
        s.BonusPlayerStats[InstanceSessionPoe2.EchoChance] = 100;
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        double seconds = (double)WornStats.Call(s, "CastSeconds", skill, Gem(effect).At(7)!.Combat)!;
        var timing = s.PlayerClips.Repeats(Poe2Classes.Of(CharacterClass.Witch).ObjectType, effect, null, null, seconds, 1, true).Timing!;
        s.Handle(PresetWorldPoe2.UseAt(skill, 20, 0), 1);
        Assert.Equal(1 + seconds + timing.Longer, (double)SkillsEastWorldPoe2.Field(s, "_attackFreeAt")!, 6);
        s.Handle(SkillsWestWorldPoe2.Release, 1.02);
        double mid = 1 + timing.Shots.Average();
        s.Tick(mid);
        if (interrupt)
        {
            s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 15), mid);
            s.Handle(SkillsWestWorldPoe2.Release, mid + 0.01);
        }
        SkillsWestWorldPoe2.Run(s, mid + 0.02, 3.5);
        Assert.Equal(released, s.PlayerState("number_of_spells_echoed_recently", 3.5));
        Assert.Contains(effect, s.MonsterDebuffs(0, 3.5));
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
