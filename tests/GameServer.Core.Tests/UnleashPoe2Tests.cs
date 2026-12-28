using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Unleash from the Roaring Staff that grants it (InstanceSessionPoe2.Unleash.cs), with the real gem and clip data.</summary>
public class UnleashPoe2Tests
{
    const string Roaring = "Metadata/Items/Weapons/TwoHandWeapons/Staves/FourStaff10", Chiming = "Metadata/Items/Weapons/TwoHandWeapons/Staves/FourStaff6";
    const uint Granted = Poe2StartingSkills.WeaponGrantedSkillId;

    static bool Ready => SkillsWestWorldPoe2.Ready && PresetWorldPoe2.Clips.HasRepeatZones;

    static InstanceSessionPoe2 World(string spell, params string[] others)
    {
        var s = Fight(spell, 1, [Still(204, 200, 100_000_000, level: 1)], CharacterClass.Sorceress, [Roaring], others);
        s.CombatRules = true;
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.9999));
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        return s;
    }

    static bool Unleash(InstanceSessionPoe2 s, double at, double until)
    {
        bool starts = s.Handle(PresetWorldPoe2.UseAt(Granted, 3, 0), at).Any(m => m is [0x01, 0xc8, ..]);
        s.Handle(Release, at + 0.02);
        Run(s, at + 0.02, until);
        return starts;
    }

    // What each frame took from the monster.
    static List<double> Hits(InstanceSessionPoe2 s, double at, double until, int slot = 0)
    {
        var hits = new List<double>();
        double life = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseAt(Slot(slot), 4, 0), at);
        s.Handle(Release, at + 0.01);
        for (double t = at + 0.01; t < until; t += 0.005)
        {
            s.Tick(t);
            if (s.MonsterLife(0) is var left && left < life) { hits.Add(life - left); life = left; }
        }
        return hits;
    }

    [Fact]
    public void The_next_spell_is_cast_three_times_at_full_damage()
    {
        if (!Ready) return;
        var s = World("IceNovaPlayer");
        double plain = Assert.Single(Hits(s, 1, 3));
        Assert.True(Unleash(s, 3, 4));
        Assert.Equal(2, s.ReadiedSpellRepeats(4));
        var three = Hits(s, 4, 7);
        Assert.Equal(3, three.Count);
        Assert.All(three, h => Assert.InRange(h - plain, -1.01, 1.01));
        Assert.Equal(0, s.ReadiedSpellRepeats(7));
        Assert.Single(Hits(s, 7, 9));
    }

    // 4 s from the end of its 0.75 s.
    [Fact]
    public void It_waits_four_seconds_for_a_spell()
    {
        if (!Ready) return;
        foreach (var (at, count) in new[] { (5.6, 3), (5.9, 1) })
        {
            var s = World("IceNovaPlayer");
            Unleash(s, 1, at);
            Assert.Equal(count, Hits(s, at, at + 3).Count);
        }
    }

    // 1 s and the level's share of the spell's cast time, from that spell on; 1 s from the end of the wait without one.
    [Fact]
    public void Its_cooldown_begins_with_the_spell_and_is_longer_for_a_slow_one()
    {
        if (!Ready) return;
        var s = World("IceNovaPlayer");
        Unleash(s, 1, 2);
        Assert.False(Unleash(s, 2, 2.1));        // it still waits
        Assert.Null(s.CooldownEnds(Granted));
        Hits(s, 2.5, 3);
        uint row = s.PlayerSkills.Single(k => k.Id == Granted).EffectsPerLevelRow;
        int share = Gem("UnleashPlayer").Levels.Single(l => l.EffectsPerLevelRow == row).Combat!.Sets![0].Stats["staff_unleash_cooldown_%_of_cast_time"];
        Assert.InRange(share, 860, 1200);
        double cast = InstanceSessionPoe2.BaseCastMs(Gem("IceNovaPlayer").Effect, Gem("IceNovaPlayer").At(1)?.Combat) / 1000.0;
        double free = 2.5 + 1 + cast * share / 100;
        Assert.InRange(s.CooldownEnds(Granted)!.Value, free - 0.05, free + 0.05);
        Run(s, 3, free + 0.1);
        Assert.True(Unleash(s, free + 0.1, free + 1));

        var idle = World("IceNovaPlayer");
        Unleash(idle, 1, 6);
        Assert.InRange(idle.CooldownEnds(Granted)!.Value, 6.7, 6.8);
    }

    // Unleashable spells alone: not one with a cooldown (Frost Bomb), not a channel (Incinerate); they leave it waiting.
    [Theory]
    [InlineData("FrostBombPlayer")]
    [InlineData("IncineratePlayer")]
    public void A_spell_it_cannot_empower_leaves_it_waiting(string other)
    {
        if (!Ready) return;
        var s = World("IceNovaPlayer", other);
        Unleash(s, 1, 2);
        s.Handle(PresetWorldPoe2.UseAt(Slot(1), 30, 0), 2);
        s.Handle(Release, 2.05);
        Run(s, 2.05, 3.5);
        Assert.Equal(2, s.ReadiedSpellRepeats(3.5));
        Assert.Equal(3, Hits(s, 3.6, 5.5).Count);
    }

    [Fact]
    public void It_goes_with_the_staff()
    {
        if (!Ready) return;
        var s = World("IceNovaPlayer");
        Unleash(s, 1, 2);
        s.Arrange("wear", 2, Chiming);
        Assert.Single(Hits(s, 2.1, 4));
    }

    // Its record has what the client's action reads: the count of what it empowers (without it Echoing Strikes ended the client), its
    // wait, and the cooldown.
    [Fact]
    public void Its_record_has_the_count_and_the_cooldown()
    {
        if (!Ready) return;
        var s = World("IceNovaPlayer");
        var record = s.PlayerSkills.Single(k => k.Id == Granted);
        Assert.Equal(1000u, record.CooldownMs);
        Assert.Equal(1, s.RecordStat(Granted, GameServer.Core.Protocol.Poe2Build.Stat(Poe2ActionStatReads100.Keys["virtual_base_number_of_empowers_given_by_this_skill"])));
    }
}
