using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>"Converts X% of Physical Damage to ..." of the bow and spear attacks with one or more stat sets, blow by blow: the same fight with the
/// same rolls is fought twice, the second time against 50 points less resistance to that type. A blow then grows by half of what its set converts,
/// so every blow has to be one of the gem's sets, and every set that hits has to be seen. Spear of Solaris' ground (its set 2) burns and does
/// not hit: not proven here.</summary>
public class SkillsEastConversionPoe2Tests
{
    const string Physical = "active_skill_base_physical_damage_%_to_convert_to_";
    const string Chain = "ShockchainArrowPlayer", Salvo = "MagneticSalvoPlayer", Lance = "GlacialLancePlayer", Solaris = "SpearOfSolarisPlayer", Primal = "PrimalStrikesPlayer";
    static readonly (int X, int Y)[] Crowd = [(215, 200), (219, 203), (219, 197), (224, 200)];

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("LightningArrowPlayer", Poe2DamageType.Lightning)]
    [InlineData("LightningRodPlayer", Poe2DamageType.Lightning)]
    [InlineData("StormcallerArrowPlayer", Poe2DamageType.Lightning)]
    [InlineData("ShockchainArrowPlayer", Poe2DamageType.Lightning)]
    [InlineData("MagneticSalvoPlayer", Poe2DamageType.Lightning)]
    [InlineData("IceShotPlayer", Poe2DamageType.Cold)]
    [InlineData("FreezingSalvoPlayer", Poe2DamageType.Cold)]
    [InlineData("GlacialLancePlayer", Poe2DamageType.Cold)]
    [InlineData("ExplosiveSpearPlayer", Poe2DamageType.Fire)]
    [InlineData("SpearOfSolarisPlayer", Poe2DamageType.Fire)]
    [InlineData("PrimalStrikesPlayer", Poe2DamageType.Lightning)]
    [InlineData("StormLancePlayer", Poe2DamageType.Lightning)]
    public void Every_blow_has_the_share_its_set_converts(string id, Poe2DamageType type)
    {
        if (!Ready) return;
        string stat = Physical + type.ToString().ToLowerInvariant();
        var gem = Gem(id);
        foreach (int level in new[] { 1, 20 })
        {
            // The sets that deal damage and what each converts, a further set the main one's with its own.
            var shares = Enumerable.Range(0, gem.Effect.Sets!.Count).Where(k => !gem.Effect.Flag(k, "base_deal_no_damage") && (id, k) != (Solaris, 2))
                .ToDictionary(k => k, k => gem.Effect.Stat(gem.At(level)!.Combat, k, stat) / 100.0);
            Assert.Contains(shares.Values, v => v > 0);
            var seen = new HashSet<double>();
            for (int seed = MiddleDice; seed <= 4 && !shares.Values.All(seen.Contains); seed++)   // further rolls only for a set not seen yet
            {
                var plain = Fight(id, level, seed, null);
                var lowered = Fight(id, level, seed, type);
                Assert.Equal(plain.Select(l => (l.At, l.Monster)), lowered.Select(l => (l.At, l.Monster)));
                foreach (var (a, b) in plain.Zip(lowered))
                {
                    if (a.Life < 200) continue;   // too small for its whole numbers to tell the share
                    double part = ((double)b.Life / a.Life - 1) / 0.5;
                    // Two blows in one frame lie between their shares.
                    Assert.True(part > shares.Values.Min() - 0.03 && part < shares.Values.Max() + 0.03, $"{id} {level}: a blow of {a.Life} at {a.At:0.00} is {part:P0} {type}; sets {string.Join(", ", shares)}");
                    foreach (double share in shares.Values.Where(v => Math.Abs(v - part) < 0.03)) seen.Add(share);
                }
            }
            Assert.True(shares.Values.All(seen.Contains), $"{id} {level}: only {string.Join(", ", seen)} seen of {string.Join(", ", shares)}");
        }
    }

    static List<Loss> Fight(string id, int level, int seed, Poe2DamageType? lowered)
    {
        InstanceSessionPoe2 Scene(string? second = null, params (int X, int Y)[] at)
        {
            var s = Weighed(InFight(second is null ? [id] : [id, second], level, seed, [.. at.Select(c => Still(c.X, c.Y))]));
            // No ailment of its own: an ignite or a shock would follow from the damage by type as well.
            AilmentThreshold(s, int.MaxValue);
            s.BonusPlayerStats["damage_+%"] = level == 1 ? 5000 : 1000;   // of every type alike: whole numbers large enough to tell a share
            s.FillGlory(0.9);
            if (lowered is { } type) for (int i = 0; i < at.Length; i++) Lower(s, i, type);
            return s;
        }
        // What brings out the further sets of these.
        switch (id)
        {
            case Primal:
            {
                // The first strike of a shocked enemy sends a stag. Of the third only its own blows: its Exposure then takes the place of the test's.
                var (third, hit) = SkillsEastStagStrikesPoe2Tests.Part(Scene(null, Crowd), 2, false, Crowd.Length);
                return [.. SkillsEastStagStrikesPoe2Tests.Part(Scene(null, Crowd), 0, true, Crowd.Length).Lost, .. third.Where(l => l.At == hit)];
            }
            case Chain:    // from a shocked enemy, where arrow and shockwave come at once; and one arrow by itself
            {
                var s = Scene(null, Crowd);
                Shock(s);
                return [.. Use(Scene(null, Crowd), 1, 6, target: 0, monsters: Crowd.Length), .. Use(s, 1, 6, target: 0, monsters: Crowd.Length)];
            }
            case Salvo:    // a missile explodes at a rod, which Shockchain Arrow leaves
            {
                var s = Scene(Chain, (230, 200));
                Shock(s);
                Use(s, 1, 2.9, target: 0, skill: InstanceGemsPoe2.GemSkillId(1));
                return [.. Use(Scene(null, (230, 200)), 1, 5, x: 30, monsters: 1), .. Use(s, 3, 6, x: 70, monsters: 1)];
            }
            default:
            {
                var s = Scene(null, Crowd);
                if (id == Lance) s.GainCharges(ChargeTypePoe2.Frenzy, 2, 0.9);
                return Use(s, 1, 6, target: 0, monsters: Crowd.Length);
            }
        }
    }

    // Shocked by nothing but the test, so that no damage changes.
    static void Shock(InstanceSessionPoe2 s)
    {
        var a = WornStats.Call(s, "SpellAilmentOf", 0)!;
        a.GetType().GetField("ShockUntil")!.SetValue(a, 30.0);
    }
}
