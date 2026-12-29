using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the Witch's gems cost, how long they take, how far they reach and how often they hit critically, with the numbers
/// of the gem's text at the first and the last level written out: a test that reads its expectation from the gem's own row does
/// not notice when the row is wrong.</summary>
public class WitchGapsPoe2Tests
{
    const double Cells = 1;     // to a unit of radius

    static InstanceSessionPoe2 World(string effect, int level, double roll, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Witch, []);
        (s.CombatRules, s.StunBar, s.CombatRandom) = (true, true, new ItemWorldPoe2.Always(roll));
        return s;
    }

    static double Number(InstanceSessionPoe2 s, string field) => Convert.ToDouble(SkillsEastWorldPoe2.Field(s, field));
    static void Kill(InstanceSessionPoe2 s, int i, double now) => _ = s.DamageMonsterQuietly(i, s.MonsterLife(i), now).Count();
    static object Minion(InstanceSessionPoe2 s, int k = 0) => ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[k]!;

    [Theory]
    [InlineData("BoneCagePlayer", 1, 7, 1.0)]
    [InlineData("BoneCagePlayer", 20, 80, 1.0)]
    [InlineData("EssenceDrainPlayer", 1, 5, 0.8)]
    [InlineData("EssenceDrainPlayer", 20, 57, 0.8)]
    [InlineData("DetonateDeadPlayer", 1, 9, 0.8)]
    [InlineData("DetonateDeadPlayer", 20, 99, 0.8)]
    [InlineData("EnfeeblePlayer", 1, 41, 0.7)]
    [InlineData("EnfeeblePlayer", 20, 178, 0.7)]
    [InlineData("DespairPlayer", 1, 41, 0.7)]
    [InlineData("DespairPlayer", 20, 178, 0.7)]
    [InlineData("VulnerabilityPlayer", 1, 41, 0.7)]
    [InlineData("VulnerabilityPlayer", 20, 178, 0.7)]
    [InlineData("ContagionPlayer", 1, 8, 1.0)]
    [InlineData("ContagionPlayer", 20, 83, 1.0)]
    [InlineData("HexblastPlayer", 1, 12, 1.0)]
    [InlineData("HexblastPlayer", 20, 127, 1.0)]
    [InlineData("TemporalChainsPlayer", 1, 41, 0.7)]
    [InlineData("TemporalChainsPlayer", 20, 178, 0.7)]
    [InlineData("UnearthPlayer", 1, 7, 0.95)]
    [InlineData("UnearthPlayer", 20, 76, 0.95)]
    [InlineData("ProfaneRitualPlayer", 1, 6, 1.0)]
    [InlineData("ProfaneRitualPlayer", 20, 65, 1.0)]
    [InlineData("RaiseZombiePlayer", 1, 10, 0.6)]
    [InlineData("RaiseZombiePlayer", 20, 102, 0.6)]
    [InlineData("DarkEffigyPlayer", 1, 3, 0.8)]
    [InlineData("DarkEffigyPlayer", 20, 40, 0.8)]
    // Dark Effigy: the client asks 0.8 seconds for the placing of any totem (0x141c2c6f0), whatever the gem's cast time is.
    public void A_cast_costs_its_mana_and_takes_its_time(string effect, int level, int mana, double seconds)
    {
        if (!Ready) return;
        var s = World(effect, level, 0.9999, Still(230, 200, 10, level: 1), Still(230, 204, level: 1));
        if (effect is "DetonateDeadPlayer" or "ProfaneRitualPlayer" or "RaiseZombiePlayer") Kill(s, 0, 0.5);
        s.Arrange("mana", 0.6, "off");
        int before = s.PlayerMana;
        Assert.True(before >= mana);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 30, 0), 1);
        Assert.Equal(mana, before - s.PlayerMana);
        Assert.Equal(1 + seconds, Number(s, "_attackFreeAt"), 3);
    }

    // The chance itself: a roll just under it is a critical hit, one just over it is not.
    [Theory]
    [InlineData("BoneCagePlayer", 1, 15)]
    [InlineData("BoneCagePlayer", 20, 15)]
    [InlineData("EssenceDrainPlayer", 1, 7)]
    [InlineData("EssenceDrainPlayer", 20, 7)]
    [InlineData("DetonateDeadPlayer", 1, 8)]
    [InlineData("DetonateDeadPlayer", 20, 8)]
    public void A_spell_hits_critically_as_often_as_its_text_says(string effect, int level, double percent)
    {
        if (!Ready) return;
        bool Critical(double roll)
        {
            var s = World(effect, level, roll, Still(230, 200, 10, level: 1), Still(217, 200, level: 1), Still(230, 203, level: 1));
            if (effect == "DetonateDeadPlayer") Kill(s, 0, 0.5); else s.PlaceMonster(0, (300, 300), 0.5);
            Use(s, 1, 3, 30);
            Assert.True(Lost(s, 1) + Lost(s, 2) > 0);
            return s.LastSpellCritical;
        }
        Assert.True(Critical(percent / 100 - 0.001));
        Assert.False(Critical(percent / 100 + 0.001));
    }

    [Theory]
    [InlineData("BoneCagePlayer", 1, 10, 15)]
    [InlineData("BoneCagePlayer", 20, 347, 521)]
    [InlineData("EssenceDrainPlayer", 1, 5, 9)]
    [InlineData("EssenceDrainPlayer", 20, 138, 257)]
    public void A_hit_deals_what_its_text_says(string effect, int level, int least, int most)
    {
        if (!Ready) return;
        var hits = new List<double>();
        for (int seed = 0; seed < 24; seed++)
        {
            var s = World(effect, level, 0.9999, Still(217, 200, level: 1));
            typeof(InstanceSessionPoe2).GetField("_random", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s, new Random(seed));
            Use(s, 1, 1.05, 17);
            for (double t = 1.05; t < 3 && Lost(s, 0) == 0; t += 0.01) s.Tick(t);
            hits.Add(Lost(s, 0));
        }
        // A monster of level 1 has next to no armour; the narrow end tells a half more or less.
        Assert.InRange(hits.Min(), least * 0.9 - 1, least + (most - least) * 0.35 + 1);
        Assert.InRange(hits.Max(), least + (most - least) * 0.65 - 1, most + 1);
    }

    // "Explosion radius" 2.6 metres of Detonate Dead, 1.8 of the cage's ring.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Detonate_dead_reaches_2_6_metres(int level)
    {
        if (!Ready) return;
        int Furthest()
        {
            var s = World("DetonateDeadPlayer", level, 0.9999, [Still(240, 240, 10, level: 1), .. Enumerable.Range(15, 25).Select(d => Still(240, 240 + d, level: 1))]);
            Kill(s, 0, 0.5);
            Use(s, 1, 3, 40, 40);
            return Enumerable.Range(1, 25).Where(i => Lost(s, i) > 0).Max() + 14;
        }
        Assert.InRange(Furthest(), 26 * Cells - 1, 26 * Cells + 3);
    }

    // "Pins as though dealing 50% more damage": the bar takes the hit x 1.5 x 4.2 of the threshold. A monster without armour, and
    // one so strong that the bar does not fill.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_bone_cage_pins_as_for_half_as_much_damage_again(int level)
    {
        if (!Ready) return;
        var types = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
        var s = World("BoneCagePlayer", level, 0.9999, Still(217, 200, level: 90) with { LevelStats = new(90, 1000, 0, 0, 0, 0, 0) });
        s.HitTypes = types;
        double share = 0;
        Use(s, 1, 1.05, 30);
        for (double t = 1.05; t < 3 && share == 0; t += 0.01) { s.Tick(t); if (Lost(s, 0) > 0) share = s.MonsterPinShare(0); }
        Assert.InRange(share, 0.0001, 0.99);
        Assert.InRange(share / (Lost(s, 0) * 4.2 / types.PoiseThreshold(90)), 1.48, 1.52);
    }

    // The ring has a radius of 1.8 metres, each spike up to 2 cells off it, and a spike strikes within 1 metre of itself.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_bone_cages_ring_is_1_8_metres_wide(int level)
    {
        if (!Ready) return;
        var s = World("BoneCagePlayer", level, 0.9999, [.. Enumerable.Range(6, 30).Select(d => Still(200 + d, 200, level: 1))]);
        Use(s, 1, 3, 30);
        int furthest = Enumerable.Range(0, 30).Where(i => Lost(s, i) > 0).Max() + 6;
        Assert.InRange(furthest, (18 + 10) * Cells - 3, (18 + 10) * Cells + 2);
    }

    // What each minion of the gem reserves, by the level, and the minions' own level. Two Warriors are free.
    [Theory]
    [InlineData("SummonSkeletalWarriorsPlayer", 1, 60, 2, 2)]
    [InlineData("SummonSkeletalWarriorsPlayer", 20, 20, 2, 40)]
    [InlineData("SummonSkeletalSnipersPlayer", 1, 90, 0, 2)]
    [InlineData("SummonSkeletalSnipersPlayer", 20, 30, 0, 40)]
    [InlineData("SummonSkeletalReaversPlayer", 1, 90, 0, 2)]
    [InlineData("SummonSkeletalReaversPlayer", 20, 30, 0, 40)]
    [InlineData("SummonSkeletalBrutesPlayer", 1, 165, 0, 2)]
    [InlineData("SummonSkeletalBrutesPlayer", 20, 48, 0, 40)]
    [InlineData("SummonSkeletalFrostMagesPlayer", 1, 120, 0, 2)]
    [InlineData("SummonSkeletalFrostMagesPlayer", 20, 39, 0, 40)]
    [InlineData("SummonSkeletalStormMagesPlayer", 1, 120, 0, 2)]
    [InlineData("SummonSkeletalStormMagesPlayer", 20, 39, 0, 40)]
    [InlineData("SummonSkeletalArsonistsPlayer", 1, 90, 0, 2)]
    [InlineData("SummonSkeletalArsonistsPlayer", 20, 39, 0, 40)]
    [InlineData("SummonSkeletalClericsPlayer", 1, 60, 0, 2)]
    [InlineData("SummonSkeletalClericsPlayer", 20, 20, 0, 40)]
    public void Each_skeleton_reserves_its_spirit_and_has_the_gems_minion_level(string effect, int level, int spirit, int free, int minionLevel)
    {
        if (!Ready) return;
        foreach (int count in new[] { 3, 4 })
        {
            var s = World(effect, level, 0.9999, Still(400, 400));
            s.BonusSpirit = 2000;
            Run(s, 0.1, 3);
            s.Handle(Convert.FromHexString($"006700{Slot():X8}000000000000000007{count:X2}{count:X2}00" + new string('0', 96)), 3);   // the panel's plus
            Run(s, 3, 9);
            Assert.Equal(count, s.MinionIds.Count);
            Assert.Equal(spirit * (count - free), s.SpiritReserved);
            Assert.Equal(minionLevel, ((Poe2Monster)Minion(s).GetType().GetField("Monster")!.GetValue(Minion(s))!).Level);
        }
    }

    // "Grim Remnants last 8 seconds"; the gem reserves 30 Spirit (its row of level 1 names none; the gem
    // is found from a higher level on).
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 30)]
    [InlineData(20, 30)]
    public void Grim_feasts_remnant_lies_for_eight_seconds(int level, int spirit)
    {
        if (!Ready) return;
        var warrior = new SavedGem(Gem("SummonSkeletalWarriorsPlayer").Hash, 20, 0);
        InstanceSessionPoe2 With(params SavedGem[] gems)
        {
            var w = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(500, 500)]);
            w.Arrange("mana", 0.01, "on");
            Run(w, 0.1, 2);
            return w;
        }
        var s = With(warrior, new(Gem("GrimFeastPlayer").Hash, level, 1));
        Assert.Equal(spirit, s.SpiritReserved - With(warrior).SpiritReserved);
        ((MonsterWalk)Minion(s).GetType().GetField("Walk")!.GetValue(Minion(s))!).Place((215, 200), 2);
        _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "Unsummon", 0, 2.0)!).Count();
        Assert.Single(s.Remnants);
        Run(s, 2, 9.9);
        Assert.Single(s.Remnants);
        Run(s, 9.9, 10.1);
        Assert.Empty(s.Remnants);
        Assert.Equal(0, s.GrimFeastStored);
    }

    // ---- a corpse with Contagion ----

    // "Reanimating or detonating a corpse affected by Contagion will cause the Minion or explosion to spread Contagion on hit."
    static InstanceSessionPoe2 Infected(string effect, int level, bool contagion, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(Gem(effect).Hash, level, 0), new(Gem("ContagionPlayer").Hash, 1, 1)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, monsters);
        (s.PlayerClips, s.CombatRules, s.CombatRandom) = (PresetWorldPoe2.Clips, true, new ItemWorldPoe2.Always(0.9999));
        s.Arrange("mana", 0.01, "on");
        if (contagion)
        {
            Use(s, 1, 2.5, 30, slot: 1, target: 0);
            Assert.True(s.MonsterSpellDot(0) > 0);
        }
        Kill(s, 0, 2.5);
        Run(s, 2.5, 3);
        return s;
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(20, true)]
    [InlineData(1, false)]
    [InlineData(20, false)]
    public void Detonating_a_corpse_with_contagion_spreads_it(int level, bool contagion)
    {
        if (!Ready) return;
        // Beyond the 17 units Contagion itself spreads over, within the explosion's 26.
        var s = Infected("DetonateDeadPlayer", level, contagion, Still(230, 200, level: 1), Still(230, 221, level: 1), Still(230, 240, level: 1));
        Assert.Equal(0, s.MonsterSpellDot(1));
        Use(s, 3, 4.5, 30);
        Assert.True(Lost(s, 1) > 0);
        Assert.Equal(contagion, s.MonsterSpellDot(1) > 0);
        Assert.Equal(0, s.MonsterSpellDot(2));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(20, true)]
    [InlineData(1, false)]
    [InlineData(20, false)]
    public void A_zombie_from_a_corpse_with_contagion_spreads_it_with_its_hits(int level, bool contagion)
    {
        if (!Ready) return;
        var s = Infected("RaiseZombiePlayer", level, contagion, Still(215, 200, level: 1), Still(300, 300, level: 1));
        Use(s, 3, 4.5, 15);
        Assert.Single(s.MinionsOf(Slot()));
        Assert.Equal(0, s.MonsterSpellDot(1));
        _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "MinionDamagesMonster", Minion(s), 1, 100, 4.5)!).Count();
        Assert.Equal(contagion, s.MonsterSpellDot(1) > 0);
    }
}
