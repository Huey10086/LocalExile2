using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Cyclone's hits as the attack hits they are (InstanceSessionPoe2.Cyclone.cs). What it costs: ChannelCostPoe2Tests; its copy:
/// ReflectionPoe2Tests.</summary>
[Collection(SharedState.Name)]
public class CyclonePoe2Tests : SharedState
{
    const string Cyclone = "CyclonePlayer";

    static void Near(double expected, double actual, double part = 0.01) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    // It asks for both hands (AttacksPoe2.HandsAllow): a two-handed sword, or two swords.
    // The player spins beside the monster; or his Reflection does (slot 1), which rises while he stands out of reach.
    static InstanceSessionPoe2 Spinner(int level, bool copy, bool rules = false, double roll = 0.5, int armour = 0, int evasion = 0, int swords = 1,
        int added = 10_000, string effect = Cyclone) =>
        Fight(effect, level, 0, [Still(copy ? 230 : 206, 200).With(armour, evasion)], wear: swords == 2 ? [Base(3), Base(3)] : [Blade(effect)], roll: roll,
            rules: rules, added: added, others: copy ? [("ReflectionPlayer", 1)] : []);

    // The Reflection takes 1 s to rise, 12 in client 1.0.1 (its GrantedEffects cast time).
    static List<(double At, int Monster, double Life)> Struck(InstanceSessionPoe2 s, bool copy, double seconds = 5) =>
        copy ? Hits(s, 1, 1 + seconds + ClientNumbers.By(0, 11), 1, aim: (9, 0), slot: 1) : Hits(s, 1, 1 + seconds, 1, aim: (6, 0), hold: seconds / 2);

    static double First(InstanceSessionPoe2 s, bool copy) => Struck(s, copy).First().Life;

    static InstanceSessionPoe2 Spinner(int level, Poe2Monster? monster = null) =>
        Fight(Cyclone, level, 0, [monster ?? Still(206, 200)], wear: [Blade(Cyclone)], roll: 0.5, rules: false, added: 10_000);

    static double First(InstanceSessionPoe2 s) => Hits(s, 1, 4, 1, aim: (6, 0), hold: 2).First().Life;

    [Theory]
    [InlineData(1, 0.18, 0.23, false)]
    [InlineData(20, 0.56, 0.72, false)]
    [InlineData(1, 0.18, 0.23, true)]
    [InlineData(20, 0.56, 0.72, true)]
    public void A_stroke_deals_the_gems_share_of_the_weapons_damage(int level, double on100, double on101, bool copy)
    {
        if (!Ready) return;
        double share = ClientNumbers.By(on100, on101);
        Near(share, Share(Cyclone, level, 0), 1e-6);
        Near(share * 10_000, First(Spinner(level, copy), copy), 0.02);
    }

    // display_skill_hits_with_both_weapons_when_dual_wielding
    [Theory]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    public void With_two_swords_both_hit(int level, bool copy)
    {
        if (!Ready) return;
        Near(2 * First(Spinner(level, copy), copy), First(Spinner(level, copy, swords: 2), copy));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    public void Armour_takes_of_it_and_a_critical_hit_adds_to_it(int level, bool copy)
    {
        if (!Ready) return;
        double plain = First(Spinner(level, copy, rules: true), copy);
        Assert.True(First(Spinner(level, copy, rules: true, armour: 20_000), copy) < 0.9 * plain);
        var lucky = Spinner(level, copy, rules: true);
        lucky.CombatRandom = new ItemWorldPoe2.Always(0);
        Assert.True(First(lucky, copy) > 1.5 * plain);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    public void It_can_miss(int level, bool copy)
    {
        if (!Ready) return;
        // How many of the strokes land: the rolls add up, so some do whatever the chance.
        int Lands(int evasion)
        {
            var s = Spinner(level, copy, rules: true, evasion: evasion);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            return Struck(s, copy).Count;
        }
        int all = Lands(0);
        Assert.True(all > 3);
        Assert.True(Lands(1_000_000) < all / 2);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    public void Its_fire_meets_the_fire_resistance_and_ignites(int level, bool copy)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Burning(double roll)
        {
            var s = Spinner(level, copy, rules: true, roll: roll, added: 0);
            s.BonusPlayerStats["attack_minimum_added_fire_damage"] = s.BonusPlayerStats["attack_maximum_added_fire_damage"] = 1_000_000;
            return s;
        }
        var exposed = Burning(0.5);
        _ = exposed.ExposeMonster(0, 30, 0.9).ToList();
        Near(1.30, First(exposed, copy) / First(Burning(0.5), copy));
        var lit = Burning(0);
        First(lit, copy);
        Assert.True(lit.MonsterIgnitedUntil(0) > 4);
    }

    // A strike of the Reflection's too: as much as the owner's own.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_copys_Perforate_hits_as_the_owners_does(int level)
    {
        if (!Ready) return;
        const string Perforate = "PerforatePlayer";
        double own = First(Spinner(level, false, rules: true, armour: 200_000, effect: Perforate), false);
        Near(own, First(Spinner(level, true, rules: true, armour: 200_000, effect: Perforate), true));
        Assert.True(own < 0.95 * First(Spinner(level, false, rules: true, effect: Perforate), false));
    }

    // Its area is 25 units (23 cells) round him and must overlap the ground by five cells (cyclone.geal min_ground_overlap): with a ground of
    // eight cells it is 26 to its middle. The enemy stands outside of it.
    static void Lay(InstanceSessionPoe2 s, string type, double seconds = 60, int away = 25) =>
        s.LayGround(new GroundSpecPoe2(type, 0, (200 - away, 200), 8, seconds, Hostile: false, Dot: [], Key: type), 0.5);

    // twister_gain_%_elemental_damage_of_corresponding_type 50, of each element it took on; and the grounds' debuffs on whom it hits.
    [Trait("Confirms", Cyclone)]
    [Theory]
    [InlineData(1, "IgnitedGround", null)]
    [InlineData(20, "IgnitedGround", null)]
    [InlineData(1, "ChilledGround", "chilled")]
    [InlineData(20, "ChilledGround", "chilled")]
    [InlineData(1, "ShockedGround", "shocked")]
    [InlineData(20, "ShockedGround", "shocked")]
    public void It_takes_on_the_element_of_the_ground_it_overlaps(int level, string ground, string? debuff)
    {
        if (!Ready) return;
        double plain = First(Spinner(level));
        var s = Spinner(level);
        Lay(s, ground);
        Near(1.5, First(s) / plain);
        if (debuff is not null) Assert.True(StruckWith(debuff, 25));
        var beyond = Spinner(level);
        Lay(beyond, ground, away: 27);
        Near(1, First(beyond) / plain);
        if (debuff is not null) Assert.False(StruckWith(debuff, 27));

        // Whether the enemy has it at the first stroke that hits: it lasts little longer than on the ground itself, and is gone soon after the spin.
        bool StruckWith(string buff, int away)
        {
            var spun = Spinner(level);
            Lay(spun, ground, away: away);
            spun.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 1);
            for (double t = 1 + 1 / 60.0; t < 4; t += 1 / 60.0)
            {
                spun.Tick(t);
                if (spun.MonsterLife(0) < Life) return spun.HasBuff(spun.MonsterId(0), buff, t);
            }
            Assert.Fail("no stroke hit");
            return false;
        }
    }

    [Trait("Confirms", Cyclone)]
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_can_have_several_elements_at_once(int level)
    {
        if (!Ready) return;
        var s = Spinner(level);
        foreach (string g in new[] { "IgnitedGround", "ChilledGround", "ShockedGround" }) Lay(s, g);
        Near(2.5, First(s) / First(Spinner(level)));
    }

    // cyclone_empower_duration_ms 6000, from when it took it on.
    [Trait("Confirms", Cyclone)]
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_keeps_the_element_for_six_seconds(int level)
    {
        if (!Ready) return;
        double plain = First(Spinner(level));
        var s = Spinner(level);
        Lay(s, "ChilledGround", seconds: 0.6);
        var hits = Hits(s, 1, 10, 1, aim: (6, 0), hold: 9);
        Assert.Contains(hits, h => h.At is > 6 and < 7);
        Assert.Contains(hits, h => h.At > 7.1);
        Assert.All(hits.Where(h => h.At < 6.95), h => Near(1.5, h.Life / plain));
        Assert.All(hits.Where(h => h.At > 7.05), h => Near(1, h.Life / plain));
    }

    // Blood Ground: "Cyclone: Becomes Blood-Enhanced", the waves of blood that Blood Stance gives it. They reach further than the sword.
    [Trait("Confirms", Cyclone)]
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Over_Blood_Ground_it_sends_waves_of_blood(int level)
    {
        if (!Ready) return;
        bool Reaches(bool blood)
        {
            var s = Spinner(level, monster: Still(231, 200));
            if (blood) Lay(s, "Blood");
            return Hits(s, 1, 8, 1, aim: (6, 0), hold: 7).Count > 0;
        }
        Assert.False(Reaches(false));
        Assert.True(Reaches(true));
    }

    [Fact]
    public void The_hit_names_the_spinning_action_unless_the_switch_says_0() =>
        Assert.Equal(Environment.GetEnvironmentVariable("Game_POE2_CYCLONE_HIT_ACTION") != "0", InstanceSessionPoe2.CycloneHitAction);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_hit_names_the_spinning_action_only_when_switched_on(bool named)
    {
        if (!Ready) return;
        bool before = InstanceSessionPoe2.CycloneHitAction;
        InstanceSessionPoe2.CycloneHitAction = named;
        try
        {
            var s = Spinner(1, copy: false);
            var sent = s.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 1).ToList();
            ushort action = Assert.IsType<ushort>(s.HeldSequence);
            for (double t = 1.01; t < 1.5; t += 0.01) sent.AddRange(s.Tick(t));
            byte[] Hit(ushort? sequence) => InstanceSkillsPoe2.ActionHit(s.PlayerId, s.MonsterId(0), InstanceSkillsPoe2.MeleeHitFlags, InstanceSkillsPoe2.HitAngle(6, 0), sequence);
            var hits = sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionHitId).ToList();
            Assert.NotEmpty(hits);
            Assert.All(hits, m => Assert.Equal(Convert.ToHexString(Hit(named ? action : null)), Convert.ToHexString(m)));
        }
        finally { InstanceSessionPoe2.CycloneHitAction = before; }
    }

    // The client's channel is cancelled by a freeze, so the hold spins on in a new action.
    [Fact]
    public void After_a_freeze_it_spins_in_a_new_action()
    {
        if (!Ready) return;
        var s = Spinner(1, copy: false);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 1);
        for (double t = 1.01; t < 2; t += 0.01) s.Tick(t);
        ushort first = Assert.IsType<ushort>(s.HeldSequence);
        WornStats.Call(s, "FreezePlayer", 2.0);
        double thaws = (double)WornStats.Get(s, "_playerFrozenUntil")!;
        var starts = new List<double>();
        int life = s.MonsterLife(0), thawed = life;
        for (double t = 2.01; t < thaws + 2; t += 0.01)
        {
            foreach (var m in s.Tick(t)) if (BinaryPrimitives.ReadUInt16BigEndian(m) == 0x1c8) starts.Add(t);
            if (t < thaws) thawed = s.MonsterLife(0);
        }
        Assert.Equal(life, thawed);
        Assert.InRange(Assert.Single(starts), thaws - 0.011, thaws + 0.05);
        Assert.NotEqual(first, s.HeldSequence);
        Assert.True(s.MonsterLife(0) < life);
    }
}
