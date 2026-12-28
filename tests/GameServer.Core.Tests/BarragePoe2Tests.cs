using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Barrage with the real gem and clip data (InstanceSessionPoe2.Barrage.cs).</summary>
public class BarragePoe2Tests
{
    const int Life = 100_000_000;
    const string Bow = "Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1", Spear = "Metadata/Items/Weapons/OneHandWeapons/OneHandSpears/FourSpear1";
    static readonly uint Barrage = InstanceGemsPoe2.GemSkillId(0), Attack = InstanceGemsPoe2.GemSkillId(1);

    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100
        && PresetWorldPoe2.Clips.HasRepeatZones;

    // Barrage and an attack, the weapon in hand, one monster 30 cells away.
    static InstanceSessionPoe2 World(string attack, string weapon, int frenzy = 0)
    {
        Poe2Monster[] monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(230, 200, Life, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique })];
        uint Hash(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SkillKind).Hash;
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, [new(Hash("Barrage"), 1, 0), new(Hash(attack), 1, 1)], monsters);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("wear", 0.01, weapon);
        s.Arrange("mana", 0.01, "on");
        if (frenzy > 0) s.GainCharges(ChargeTypePoe2.Frenzy, frenzy, 0.02);
        return s;
    }

    // Uses the skill at `at` on the monster and runs to `until`: what each frame took from it.
    static List<(double At, int Taken)> Use(InstanceSessionPoe2 s, uint skill, double at, double until)
    {
        var taken = new List<(double, int)>();
        int life = (int)s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseAt(skill, 30, 0), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.02);
        for (double t = at + 0.02; t < until; t += 0.005)
        {
            s.Tick(t);
            if ((int)s.MonsterLife(0) is var left && left != life) { taken.Add((t, life - left)); life = left; }
        }
        return taken;
    }

    [Theory]
    [InlineData("Bow Shot", Bow, 0, 3)]
    [InlineData("Bow Shot", Bow, 2, 5)]
    [InlineData("Lightning Spear", Spear, 0, 3)]
    [InlineData("Spear Throw", Spear, 0, 3)]
    [InlineData("Spear Throw", Spear, 3, 6)]
    public void The_readied_attack_repeats_twice_and_once_more_per_frenzy_charge(string attack, string weapon, int frenzy, int shots)
    {
        if (!Ready) return;
        var s = World(attack, weapon, frenzy);
        Use(s, Barrage, 1, 1.8);
        Assert.Equal(shots - 1, s.ReadiedAttackRepeats(1.8));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 1.8));
        Assert.Equal(shots, Use(s, Attack, 2, 6).Count);
        Assert.Equal(0, s.ReadiedAttackRepeats(6));
        Assert.Single(Use(s, Attack, 7, 10));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_repeat_deals_half()
    {
        if (!Ready) return;
        double first = 0, repeats = 0;
        for (int k = 0; k < 40; k++)
        {
            var s = World("Bow Shot", Bow);
            for (int spent = 0; spent < k; spent++) Use(s, Attack, 0.1 + spent * 0.001, 0);      // another roll
            Use(s, Barrage, 1, 1.8);
            var hits = Use(s, Attack, 2, 5);
            first += hits[0].Taken;
            repeats += hits.Skip(1).Average(h => h.Taken);
        }
        Assert.InRange(repeats / first, 0.35, 0.65);
    }

    [Fact]
    public void It_waits_five_seconds_and_its_cooldown_begins_when_it_ends()
    {
        if (!Ready) return;
        var s = World("Bow Shot", Bow);
        Use(s, Barrage, 1, 1.8);                    // 0.7 s, then 5 s
        Assert.Null(s.CooldownEnds(Barrage));
        Assert.Equal(2, s.ReadiedAttackRepeats(6.6));
        Use(s, Barrage, 3, 7);
        Assert.Equal(0, s.ReadiedAttackRepeats(7));
        Assert.Equal(8.7, s.CooldownEnds(Barrage)!.Value, 2);      // 6.7 + the base 2 s
    }

    [Fact]
    public void Its_cooldown_grows_with_the_attack_it_readied()
    {
        if (!Ready) return;
        var s = World("Bow Shot", Bow);
        Use(s, Barrage, 1, 1.8);
        Use(s, Attack, 2, 2.1);
        // 2 s + 600 % of the attack's time, from its start.
        Assert.InRange(s.CooldownEnds(Barrage)!.Value - 2, 2 + 6 * 0.5, 2 + 6 * 1.6);
        Use(s, Barrage, 4, 4.8);
        Assert.Equal(0, s.ReadiedAttackRepeats(4.8));
    }

    [Fact]
    public void It_needs_a_bow_or_a_spear()
    {
        if (!Ready) return;
        var s = World("Bow Shot", "Metadata/Items/Weapons/TwoHandWeapons/Crossbows/FourCrossbow1");
        Use(s, Barrage, 1, 1.8);
        Assert.Equal(0, s.ReadiedAttackRepeats(1.8));
    }

    const string Clips = """
        {"build":"test","animations":{"Shot":[0,false],"Throw":[1,false],"Other":[2,false]},
         "effects":{"ShotPlayer":"Shot","ThrowPlayer":"Throw","OtherPlayer":"Other"},
         "stances":[["Unarmed",false,null]],"classes":{"Ranger":"r.act"},
         "characters":{"r.act":{"Unarmed":{"Shot":0,"Throw":1,"Other":2}}},
         "chains":[[[{"clip":"a|shot"}]],[[{"clip":"a|throw"}]],[[{"clip":"a|other"}]]],
         "clips":{"a|shot":{"length":1000,"contact":[250],"repeatZone":[200,300]},
                  "a|throw":{"length":1000,"contact":[660],"slowZone":[668,682]},
                  "a|other":{"length":1000,"contact":[500]}},"gaps":[]}
        """;

    [Fact]
    public void A_bow_clip_plays_its_zone_again_and_a_spear_clip_is_slowed_in_it()
    {
        var clips = Poe2PlayerClips.Parse(Clips);
        var bow = clips.Repeats("Ranger", "ShotPlayer", null, null, 0.5, 2, slowed: false).Timing!;
        Assert.Equal([0.125, 0.175, 0.225], bow.Shots.Select(t => Math.Round(t, 6)));
        Assert.Equal(0.1, bow.Longer, 6);
        // 2 × 0.05 s are more than 2 × 5 % of 0.5 s: the zone of 7 ms lasts 107.
        var spear = clips.Repeats("Ranger", "ThrowPlayer", null, null, 0.5, 2, slowed: true).Timing!;
        Assert.Equal([0.334, 0.3875, 0.441], spear.Shots.Select(t => Math.Round(t, 6)));
        Assert.Equal(0.1, spear.Longer, 6);
        Assert.Contains("no repeat zone", clips.Repeats("Ranger", "OtherPlayer", null, null, 0.5, 2, false).Gap);
    }
}
