using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The hands' own attack without a gem (Mace Strike, Quarterstaff Strike, Punch ...): which skill it is by what both hands
/// hold (the client's CharacterMeleeSkills), and that it is one like any other strike: its types, its speed, its ailments.</summary>
public class DefaultAttackPoe2Tests
{
    const string Club = "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1",      // 6 to 10, 690 ms
        Greatclub = "Metadata/Items/Weapons/TwoHandWeapons/TwoHandMaces/FourTwoHandMace1",          // 11 to 15, 833 ms
        Quarterstaff = "Metadata/Items/Weapons/TwoHandWeapons/Staves/FourQuarterstaff1",            // 7 to 12, 714 ms
        Shield = "Metadata/Items/Armours/Shields/FourShieldStr1";
    const uint Own = Poe2StartingSkills.WeaponAttackId, Punch = Poe2StartingSkills.PunchId;

    static void Near(double expected, double actual, double part = 0.005) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    // No gem is worn in these fights but one that does nothing by itself.
    static InstanceSessionPoe2 Hands(double roll, int added, params string[] wear) => Hands(roll, added, false, wear);
    static InstanceSessionPoe2 Hands(double roll, int added, bool rules, string[] wear, params (string Effect, int Level)[] others) =>
        Fight("InfernalCryPlayer", 1, 0, [Still(203, 200)], wear: wear, roll: roll, added: added, rules: rules, others: others);

    [Theory]
    [InlineData("MeleeUnarmedPlayer")]
    [InlineData("Melee1HMacePlayer", 5)]
    [InlineData("Melee1HMacePlayer", 5, 12)]
    [InlineData("MeleeMaceMacePlayer", 5, 5)]
    [InlineData("Melee2HMacePlayer", 10)]
    [InlineData("MeleeQuarterstaffPlayer", 16)]
    [InlineData("MeleeSpearPlayer", 17)]
    [InlineData("MeleeSpearOffHandPlayer", 17, 12)]
    [InlineData("MeleeDaggerPlayer", 1)]
    [InlineData("MeleeDaggerDaggerPlayer", 1, 1)]
    [InlineData("Melee1HSwordPlayer", 3)]
    [InlineData("MeleeSwordShieldPlayer", 3, 12)]
    [InlineData("MeleeSwordSwordPlayer", 3, 3)]
    [InlineData("MeleeBowPlayer", 6)]
    [InlineData("MeleeCrossbowPlayer", 18)]
    public void The_hands_own_attack_is_the_one_the_client_has_for_both(string effect, params int[] hands)
    {
        if (!Ready) return;
        var s = Hands(0.5, 0, [.. hands.Select(h => h == 3 ? "Metadata/Items/Weapons/OneHandWeapons/OneHandSwords/FourOneHandSword1" : h == 12 ? Shield : Base(h))]);
        // The bench gives its first records without the gems; the server's are of the character's level from the start.
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "PassiveSkillRecordsChanged")!).ToList();
        var record = s.PlayerSkills.Single(k => k.Id == (hands.Length == 0 ? Punch : Own));
        var gem = Gem(effect);
        var level = gem.Levels.Single(l => l.EffectsPerLevelRow == record.EffectsPerLevelRow);
        // The level a character of 90 or more has it at, by its required levels.
        Assert.Equal(gem.RequiredLevels.Max(r => r.GemLevel), level.GemLevel);
        // The client reads one more reference for each further stat set.
        Assert.Equal(level.StatSetRows.Skip(1), record.AdditionalStatSetRows ?? []);
    }

    // The spear's 15, and 4 more for the attack of a spear alone; its records made again (a passive, a weapon put on) keep it.
    [Theory]
    [InlineData(19)]
    [InlineData(15, Shield)]
    public void A_spear_alone_reaches_farther(int reach, params string[] off)
    {
        if (!Ready) return;
        string[] wear = ["Metadata/Items/Weapons/OneHandWeapons/OneHandSpears/FourSpear1", .. off];
        var s = Hands(0.5, 0, wear);
        int Reach(uint id) => s.PlayerSkills.Single(k => k.Id == id).Stats!.Single(x => x.Key == Poe2StartingSkills.MainHandMaximumAttackDistance).Value;
        for (int k = 0; k < 2; k++)
        {
            Assert.Equal((reach, 15), (Reach(Own), Reach(Punch)));
            s.BonusPlayerStats["melee_attack_speed_+%"] = 10 + k;
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "PassiveSkillRecordsChanged")!).ToList();
        }
        Assert.Equal((reach, 15), (Reach(Own), Reach(Punch)));
    }

    // The least and the most of the weapon with 100 added, twice for "100% increased Melee Damage", half as much again as fire for a
    // Strike: (6 + 100) x 2 x 1.5 = 318, (10 + 100) x 3 = 330 and so on.
    [Theory]
    [InlineData(318, 330, Club)]
    [InlineData(318, 330, Club, Shield)]
    [InlineData(318, 330, Club, Club)]
    [InlineData(333, 345, Greatclub)]
    [InlineData(321, 336, Quarterstaff)]
    public void Melee_and_strike_modifiers_count_once(int least, int most, params string[] wear)
    {
        if (!Ready) return;
        foreach (uint skill in (uint[])[Own, Punch])
            foreach (bool aimed in (bool[])[true, false])
                foreach (var (roll, weapon) in ((double, int)[])[(0, least), (0.999, most)])
                {
                    // Times what the attack deals of the weapon and the added damage at the character's level.
                    double expected = weapon * PlainAttackPoe2.Share("Melee1HMacePlayer", 90);
                    double One(int melee, int strike)
                    {
                        var s = Hands(roll, 100, wear);
                        s.BonusPlayerStats["melee_damage_+%"] = melee;
                        s.BonusPlayerStats["non_skill_base_all_damage_%_to_gain_as_fire_with_strike_skills"] = strike;
                        var lost = Hits(s, 1, 2, 1, aim: aimed ? null : (3, 0), target: aimed ? 0 : null, skill: skill);
                        Assert.All(lost.Skip(1), burn => Assert.True(strike > 0 && burn.Life < 10 * PlainAttackPoe2.Share("Melee1HMacePlayer", 90), $"{burn}"));      // what the fire ignites
                        return lost[0].Life;
                    }
                    Near(expected, One(100, 50));
                    Near(expected / 3.0, One(0, 0));
                }
    }

    // 690, 833 and 714 ms; two maces' own attack is 30 % faster. "30% increased Melee Attack Speed" is in the same place for all.
    [Theory]
    [InlineData(690, 0, Club)]
    [InlineData(690, 30, Club, Club)]
    [InlineData(833, 0, Greatclub)]
    [InlineData(714, 0, Quarterstaff)]
    public void The_speed_is_the_weapons_and_the_attacks_own(int ms, int faster, params string[] wear)
    {
        if (!Ready) return;
        foreach (int increased in (int[])[0, 30])
        {
            var s = Hands(0.5, 0, wear);
            if (increased > 0)
            {
                s.BonusPlayerStats["melee_attack_speed_+%"] = increased;
                Assert.True(s.Arrange("wear", 0.2, string.Join(" + ", wear)).Result.Ok);     // the records are made anew
            }
            s.Handle(PresetWorldPoe2.UseAt(Own, 3, 0), 1);
            double speed = (1 + faster / 100.0) * (1 + increased / 100.0);
            Near(ms / 1000.0 / speed, s.LastPlayerAction!.Value.Seconds);
            // The client's clip takes its speed from the record.
            var record = s.PlayerSkills.Single(k => k.Id == Own);
            int told = (record.SkillStats ?? []).FirstOrDefault(x => x.Key == Poe2AttackTime.MainHandAttackSpeedStat).Value;
            Assert.Equal((int)Math.Round(speed * 100) - 100, told);
        }
    }

    // A chance of 60 % reaches a roll of 0.5 and not one of 0.7: counted twice it would.
    [Theory]
    [InlineData("base_chance_to_inflict_bleeding_%", "bleeding", Club)]
    [InlineData("base_chance_to_inflict_bleeding_%", "bleeding", Club, Club)]
    [InlineData("base_chance_to_inflict_bleeding_%", "bleeding", Greatclub)]
    [InlineData("base_chance_to_inflict_bleeding_%", "bleeding", Quarterstaff)]
    [InlineData("base_chance_to_poison_on_hit_%", "poison", Club)]
    [InlineData("base_chance_to_poison_on_hit_%", "poison", Quarterstaff)]
    public void An_ailments_chance_counts_once(string stat, string buff, params string[] wear)
    {
        if (!Ready) return;
        bool Has(double roll, int chance)
        {
            var s = Hands(roll, 100, true, wear);
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            s.BonusPlayerStats[stat] = chance;
            Hits(s, 1, 2, 1, target: 0, skill: Own);
            return s.HasBuff(s.MonsterId(0), buff, 2);
        }
        Assert.Equal((false, true, false), (Has(0.5, 0), Has(0.5, 60), Has(0.7, 60)));
    }

    // "Gain Combo from Strikes": the bell needs it, the attack itself does not.
    [Theory]
    [InlineData(Own)]
    [InlineData(Punch)]
    public void A_quarterstaffs_own_attack_builds_combo_for_another_skill(uint skill)
    {
        if (!Ready) return;
        var s = Hands(0.5, 100, false, [Quarterstaff], ("TempestBellPlayer", 1));
        Assert.Equal(0, s.Combo(Slot(1), 1));
        Hits(s, 1, 1.9, 1, target: 0, skill: skill);
        Assert.Equal(1, s.Combo(Slot(1), 1.9));
    }
}
