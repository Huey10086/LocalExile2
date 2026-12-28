using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Sessions = GameServer.Core.Tests.AscendanciesPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>Ascendancy nodes about the enemies' critical hits and accuracy, Blind and Impale (InstanceSessionPoe2.MonsterCriticals.cs,
/// WeaponOnHit.cs, HitDebuffs.cs, Impale.cs), each in play with the node and without it.</summary>
public class AscendancyAgainstYouPoe2Tests
{
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";

    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    // Every roll is this share of its range.
    sealed class Rolls(double roll) : SteadyRandom(1)
    {
        public override double NextDouble() => roll;
        public override int Next(int b) => (int)(roll * b);
        public override int Next(int a, int b) => a + (int)(roll * (b - a));
    }

    static Poe2HitTypes Hits(int critical, Poe2DamageType type = Poe2DamageType.Physical) => new([.. Enumerable.Repeat((1000, 1000), 100)],
        new Dictionary<string, Poe2HitTypes.VarietyHits>
        {
            [Zombie] = new(new("Swing", new Dictionary<Poe2DamageType, int> { [type] = 100 }, new Dictionary<string, int>()) { Attack = true }, null, Critical: critical),
        });

    // What a hit of 1000 takes of the player: of a zombie whose every hit is critical, or none.
    static double Struck(InstanceSessionPoe2 s, bool critical, double at = 1)
    {
        s.HitTypes = Hits(critical ? 10_000 : 0);
        s.CombatRandom = new Rolls(0.4);
        s.BonusPlayerStats["base_maximum_life"] = 50_000;
        s.SetPools(life: 40_000);
        int taken = Sessions.Taken(s, 1000, at);
        Assert.Equal(critical, s.LastMonsterCritical);
        return taken;
    }

    // The part a critical hit adds, of the hit that is none: 0.3 by Monster.ot.
    static double Extra(Func<InstanceSessionPoe2> world) => Struck(world(), true) / Struck(world(), false) - 1;

    [Fact]
    public void Critical_Damage_Bonus_on_You_takes_an_eighth_off_what_critical_hits_add()
    {
        if (!Ready) return;
        Assert.Equal(0.3, Extra(() => Sessions.World([], body: null)), 0.002);
        // 30 % less an increase of 12 % is 26.4 %, and the calculator keeps whole percents (Poe2OffenceCalc.CriticalBonus).
        Assert.Equal(0.26, Extra(() => Sessions.World([25092], body: null)), 0.002);
    }

    [Fact]
    public void Internal_Layer_takes_it_all_in_a_normal_body_armour()
    {
        if (!Ready) return;
        // The critical hit is larger before the armour, which takes a little less of it: against the same hit in the same armour.
        Assert.InRange(Extra(() => Sessions.World([])), 0.29, 0.33);
        Assert.Equal(0, Extra(() => Sessions.World([110])), 0.0001);
        Assert.Equal(0.3, Extra(() => Sessions.World([110], body: ItemRarity.Magic)), 0.03);
    }

    [Theory]
    [InlineData(new[] { 1 }, 0)]
    [InlineData(new[] { 1, 2 }, 0)]          // as many as the green ones: both are most numerous
    [InlineData(new[] { 2 }, 0.3)]
    [InlineData(new int[0], 0.3)]
    public void Gem_Studded_leaves_critical_hits_no_bonus_while_red_supports_are_most_numerous(int[] colours, double extra)
    {
        if (!Ready) return;
        Assert.Equal(extra, Extra(() => AscendancyGemsPoe2Tests.World([30996], colours: colours)), 0.002);
        Assert.Equal(0.3, Extra(() => AscendancyGemsPoe2Tests.World([], colours: colours)), 0.002);
    }

    [Fact]
    public void Stay_Light_Use_Cover_makes_far_enemies_miss()
    {
        if (!Ready) return;
        // The accuracy counted against the player at a distance in cells: whole to 20, down to a tenth at 120 (0x142314f7e).
        int Accuracy(int x, params int[] nodes)
        {
            var (s, t) = Bench.Enter(new("made", Targets: [new(200 + x, 200)]), null, null, [.. nodes.Select(n => (ushort)n)]);
            WornStats.Set(s, "_monsters", (List<Poe2Monster>)[new(Zombie, 1736, 10, new MonsterObjectPoe2(200 + x, 200, 1_000_000, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(10, 0, 0, 0, 1000, 0, 0) }]);
            return (int)WornStats.Call(s, "AccuracyAgainstPlayer", 0, t)!;
        }
        Assert.Equal([1000, 1000, 1000], new[] { 15, 70, 130 }.Select(x => Accuracy(x)));
        Assert.Equal([1000, 550, 100], new[] { 15, 70, 130 }.Select(x => Accuracy(x, 32637)));
    }

    // ---- Blind ----

    static (InstanceSessionPoe2 Session, double At) Blinded(int x, params int[] nodes)
    {
        var (s, t) = Bench.Enter(new("made", Targets: [new(200 + x, 200)]), null, null, [.. nodes.Select(n => (ushort)n)]);
        _ = s.BlindMonster(0, t).Count();
        return (s, Bench.Play(s, t, t + 0.1));
    }

    [Fact]
    public void Blind_Effect_raises_what_the_players_blind_takes()
    {
        if (!Ready) return;
        double Left(params int[] nodes) => Blinded(5, nodes) is var (s, t) ? (double)WornStats.Call(s, "BlindMore", 0, t)! : 0;
        Assert.Equal(0.8, Left(), 1e-6);
        Assert.Equal(1 - 0.2 * 1.15, Left(1894), 1e-6);
    }

    [Fact]
    public void Stolen_Sight_gives_accuracy_evasion_and_critical_chance_while_a_blinded_enemy_is_in_the_presence()
    {
        if (!Ready) return;
        (double Evasion, double Accuracy, double Critical) Of(InstanceSessionPoe2 s, double t) => (s.PlayerEvasion(t), s.PlayerAccuracy(t), s.PlayerAttackCriticalChance(0, t));
        void More((double Evasion, double Accuracy, double Critical) plain, (double Evasion, double Accuracy, double Critical) with, double both, double critical)
        {
            Assert.Equal(1 + both, with.Evasion / plain.Evasion, 0.01);
            Assert.Equal(1 + both, with.Accuracy / plain.Accuracy, 0.01);
            Assert.Equal(1 + critical, with.Critical / plain.Critical, 0.01);
        }
        var (bare, at) = Blinded(5);
        var plain = Of(bare, at);
        Assert.False(bare.HasBuff(bare.PlayerId, "stolen_sight", at));
        var (s, t) = Blinded(5, 27091);
        Assert.True(s.HasBuff(s.PlayerId, "stolen_sight", t));
        More(plain, Of(s, t), 0.2, 0.3);
        // "Modifiers to Magnitude of Blind you inflict also apply to Stolen Sight."
        var (stronger, now) = Blinded(5, 27091, 1894);
        More(plain, Of(stronger, now), 0.23, 0.345);
        // The blind is over; and one out of the presence gives nothing.
        t = Bench.Play(s, t, t + InstanceSessionPoe2.BlindSeconds + 0.2);
        Assert.False(s.HasBuff(s.PlayerId, "stolen_sight", t));
        More(plain, Of(s, t), 0, 0);
        var (far, then) = Blinded((int)s.PresenceReach + 20, 27091);
        More(plain, Of(far, then), 0, 0);
    }

    [Fact]
    public void Stolen_Sight_makes_the_enemies_the_player_blinded_score_fewer_critical_hits()
    {
        if (!Ready) return;
        int Chance(bool blind, params int[] nodes)
        {
            var s = Sessions.World(nodes);
            s.HitTypes = Hits(1000);
            if (blind) _ = s.BlindMonster(0, 1).Count();
            return s.MonsterCriticalChance(0, new Poe2Monsters.Attack(1000, 1000, 1000, 7, 21391, 26777), 1.1);
        }
        Assert.Equal([1000, 1000, 1000, 700], new[] { Chance(false), Chance(true), Chance(false, 27091), Chance(true, 27091) });
    }

    // ---- Impale ----

    [Theory]
    [InlineData(4991)]
    [InlineData(37563)]
    public void Impale_Effect_makes_an_impale_store_more(int node)
    {
        if (!Ready) return;
        // The mace's hit inflicts one ("inflict_impale_X_times_on_hit"); what it stores is what the next hit adds.
        double Stored(params int[] nodes)
        {
            var scene = new Bench.Scene("made", new Dictionary<string, int> { ["inflict_impale_X_times_on_hit"] = 1, ["critical_strike_chance_+%"] = -1000,
                ["attack_minimum_added_physical_damage"] = 20_000, ["attack_maximum_added_physical_damage"] = 20_000 }, Weapon: Bench.BaseOf(5), Roll: 0.5);
            var struck = Bench.Strike(scene, null, null, nodes: [.. nodes.Select(n => (ushort)n)]);
            return struck.Session.MonsterImpales(0, struck.At).Single();
        }
        double plain = Stored();
        Assert.True(plain > 3000);
        Assert.Equal(1.15, Stored(node) / plain, 0.001);
    }
}
