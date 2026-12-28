using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The companions with a monster of their own, from their real gems: how many come, that they fight, the limit, and the
/// player's stats for them.</summary>
[Collection(SharedState.Name)]
public sealed class CompanionsPoe2Tests : IDisposable
{
    // The Azmerian Wolf has a Preload, which is written with the bosses on, as the server is played.
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public CompanionsPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const string Wolf = "SummonAzmerianWolfPlayer", Raven = "SummonMistRavenPlayer", Pack = "WolfPackPlayer", Hyenas = "HyenaCacklePlayer",
        Werewolves = "WerewolfPackPlayer", Bear = Poe2SkillKinds.WildProtector, Rhoa = "RhoaMountPlayer";

    static bool Ready => SkillsWestWorldPoe2.Ready;

    static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);

    // A level 90 character with these gems at level 20, and a monster eight cells away that does nothing.
    static InstanceSessionPoe2 With(string[] effects, IReadOnlyDictionary<string, int>? stats = null, int life = 10_000_000)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, [.. effects.Select((e, i) => new SavedGem(Gem(e).Hash, 20, i))],
            [SkillsWestWorldPoe2.Still(208, 200, life)]);
        foreach (var (stat, value) in stats ?? new Dictionary<string, int>()) s.BonusPlayerStats[stat] = value;
        return s;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 0.05) s.Tick(t); }

    static int Out(InstanceSessionPoe2 s, int slot) => s.MinionsOf(InstanceGemsPoe2.GemSkillId((byte)slot)).Count;

    // Level 20: skill_wolf_pack_size 6, skill_hyena_cackle_size 9, skill_werewolf_pack_size 4.
    [Theory]
    [InlineData(Wolf, 1)]
    [InlineData(Raven, 1)]
    [InlineData(Bear, 1)]
    [InlineData(Rhoa, 1)]
    [InlineData(Pack, 6)]
    [InlineData(Hyenas, 9)]
    [InlineData(Werewolves, 4)]
    public void A_companion_comes_with_its_gem_and_fights(string effect, int count)
    {
        if (!Ready) return;
        var s = With([effect]);
        Run(s, 1, 12);
        Assert.Equal(count, Out(s, 0));
        Assert.All(s.MinionIds, id => Assert.Equal(Poe2SkillKinds.Of(effect)!.Variety, s.MinionVariety(id)));
        Assert.True(s.MonsterLife(0) < 10_000_000, "it did not hit the monster");
        // A pack reserves once: six wolves take what one skill says.
        Assert.Equal(Gem(effect).At(20)!.Combat!.Reservation, s.SpiritReserved);
    }

    // virtual_gameplay_max_companions_allowed (0x1427b2d80), and "of different types".
    [Theory]
    [InlineData(null, 1, 0, 0)]
    [InlineData("can_have_2_companions", 1, 1, 0)]
    [InlineData("keystone_2_companions", 1, 1, 0)]
    [InlineData("can_have_unlimited_companions", 1, 1, 9)]
    public void The_limit_is_the_clients(string? stat, int wolf, int raven, int hyenas)
    {
        if (!Ready) return;
        var s = With([Wolf, Raven, Hyenas], stat is null ? null : new Dictionary<string, int> { [stat] = 1 });
        Run(s, 1, 4);
        Assert.Equal((wolf, raven, hyenas), (Out(s, 0), Out(s, 1), Out(s, 2)));
        if (stat is null) return;
        // The stat gone: only the first stays.
        s.BonusPlayerStats.Remove(stat);
        SkillsEastWorldPoe2.Call(s, "ForgetCombatStats");
        Run(s, 4, 6);
        Assert.Equal((1, 0, 0), (Out(s, 0), Out(s, 1), Out(s, 2)));
    }

    static readonly Dictionary<string, int> Leader = new()
    {
        ["you_have_packleader_buff"] = 1, ["can_have_unlimited_pack_companions"] = 1,
        ["pack_companion_damage_+%_final_per_parent_melee_attack"] = 6, ["pack_companion_damage_+%_final_per_parent_melee_attack_max"] = 30,
    };

    // Packleader (Alpha's Howl): packs of every type and nothing else, which wait for a melee attack.
    [Fact]
    public void A_packleader_has_packs_alone()
    {
        if (!Ready) return;
        int[] Of(Dictionary<string, int>? stats, params string[] effects)
        {
            var s = With(effects, stats);
            s.BonusSpirit = 1000;
            Run(s, 1, 4);
            return [.. effects.Select((_, i) => Out(s, i))];
        }
        Assert.Equal([1, 0, 0], Of(null, Wolf, Pack, Hyenas));
        Assert.Equal([0, 6, 9], Of(Leader, Wolf, Pack, Hyenas));
        // Client 1.0.1 has no stat for the number of packs any more: the buff alone says it.
        Assert.Equal([0, 6, 9], Of(Leader.Where(x => x.Key != "can_have_unlimited_pack_companions").ToDictionary(), Wolf, Pack, Hyenas));
        Assert.Equal([6, 0], Of(Leader, Pack, Bear));
    }

    [Fact]
    public void A_packleaders_companions_wait_for_melee_attacks_and_gain_damage_by_them()
    {
        if (!Ready) return;
        var s = With([Pack], Leader);
        int life = s.MonsterLife(0);
        Run(s, 1, 10);
        Assert.Equal((6, life), (Out(s, 0), s.MonsterLife(0)));
        double More(double at) => (double)SkillsEastWorldPoe2.Call(s, "MinionDamageMoreOn", ((System.Collections.IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!, 0, at)!;
        double plain = More(10);
        // The seventh and eighth add nothing; each counts for eight seconds. A spell or a shot is none.
        SkillsEastWorldPoe2.Call(s, "NoteMeleeUse", new[] { "Attack", "Projectile" }, 10.0);
        Assert.Equal(plain, More(10));
        for (int n = 1; n <= 7; n++)
        {
            SkillsEastWorldPoe2.Call(s, "NoteMeleeUse", new[] { "Attack", "Melee" }, 10 + n * 0.1);
            Assert.Equal(1 + Math.Min(30, 6 * n) / 100.0, More(10 + n * 0.1) / plain, 6);
        }
        Assert.Equal(1 + 6 * 2 / 100.0, More(18.55) / plain, 6);
        Run(s, 10.8, 14);
        Assert.True(s.MonsterLife(0) < life, "they did not attack after a melee attack");
        Run(s, 14, 17);      // what has begun ends
        life = s.MonsterLife(0);
        Run(s, 17, 25);
        Assert.Equal(life, s.MonsterLife(0));
    }

    [Fact]
    public void Two_of_one_type_are_not_two_types_and_the_bear_does_not_count()
    {
        if (!Ready) return;
        var twice = With([Wolf, Wolf], new Dictionary<string, int> { ["can_have_2_companions"] = 1 });
        Run(twice, 1, 4);
        Assert.Equal((1, 0), (Out(twice, 0), Out(twice, 1)));
        var bear = With([Bear, Wolf]);
        Run(bear, 1, 4);
        Assert.Equal((1, 1), (Out(bear, 0), Out(bear, 1)));
    }

    [Fact]
    public void The_life_stat_raises_a_companion_and_no_other_minion()
    {
        if (!Ready) return;
        int Life(string effect, int value)
        {
            var s = With([effect], new Dictionary<string, int> { ["companion_maximum_life_+%"] = value });
            Run(s, 1, 3);
            return s.MinionLife(s.MinionIds[0])!.Value;
        }
        Assert.Equal(1.5, Life(Wolf, 50) / (double)Life(Wolf, 0), 2);
        Assert.Equal(Life("SummonSkeletalWarriorsPlayer", 0), Life("SummonSkeletalWarriorsPlayer", 50));
    }

    // Loyalty: 30 % less maximum life, and a tenth of the player's hits is taken from it.
    [Fact]
    public void Loyalty_costs_the_companion_life_and_lets_it_take_a_tenth_of_the_hits()
    {
        if (!Ready) return;
        var loyalty = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Name == "Loyalty");
        (int Life, int Player, int Companion) Of(bool supported)
        {
            List<SavedGem> gems = [new(Gem(Wolf).Hash, 20, 0)];
            if (supported) gems.Add(new(loyalty.Hash, 1, 0, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, gems, []);
            Run(s, 1, 2);
            int life = s.MinionLife(s.MinionIds[0])!.Value, player = s.PlayerLife;
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(400, 400, 1000, 7, 21391, 26777), 2.0, 0, false);
            return (life, player - s.PlayerLife, life - s.MinionLife(s.MinionIds[0])!.Value);
        }
        var (plain, loyal) = (Of(false), Of(true));
        Assert.True(plain.Player > 100);
        Assert.Equal(0, plain.Companion);
        Assert.Equal(plain.Life * 0.7, loyal.Life, 1.0);
        Assert.Equal(plain.Player * 0.1, loyal.Companion, 1.0);
        Assert.Equal(plain.Player * 0.9, loyal.Player, 1.0);
        SupportProof.Of("Loyalty", "support_trusty_companion_minion_life_+%_final", "support_loyalty_parent_damage_takes_%_from_companion_life");
    }

    // The factors its hits and its attack time are made with, by the stat alone and with the minions' own in one sum.
    [Theory]
    [InlineData("companion_damage_+%", "minion_damage_+%", "MinionDamageMore")]
    [InlineData("companion_attack_speed_+%", "minion_attack_speed_+%", "MinionSpeedMore")]
    public void Damage_and_attack_speed_are_one_sum_with_the_minions_own(string stat, string minions, string factor)
    {
        if (!Ready) return;
        double Of(string effect, int companion, int minion)
        {
            var s = With([effect], new Dictionary<string, int> { [stat] = companion, [minions] = minion });
            Run(s, 1, 3);
            var one = ((System.Collections.IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!;
            return (double)SkillsEastWorldPoe2.Call(s, factor, one, 3.0)!;
        }
        double plain = Of(Wolf, 0, 0);
        Assert.Equal(1.4, Of(Wolf, 40, 0) / plain, 6);
        Assert.Equal(1.6, Of(Wolf, 40, 20) / plain, 6);
        Assert.Equal(1, Of("SummonSkeletalWarriorsPlayer", 40, 0) / Of("SummonSkeletalWarriorsPlayer", 0, 0), 6);
    }

    // The attack speed on the player's side of the fight: more hits land in the same time.
    [Fact]
    public void A_faster_companion_deals_more_in_the_same_time()
    {
        if (!Ready) return;
        int Dealt(int value)
        {
            var s = With([Wolf], new Dictionary<string, int> { ["companion_attack_speed_+%"] = value });
            Run(s, 1, 40);
            return 10_000_000 - s.MonsterLife(0);
        }
        Assert.InRange(Dealt(100) / (double)Dealt(0), 1.6, 2.4);
    }

    // combined_reservation_efficiency_+%_final (0x1427697b0) under the emulator: 30, -20, and with Lord of the Wilds -60.
    [Theory]
    [InlineData(true, false, 1.3)]
    [InlineData(false, false, 0.8)]
    [InlineData(false, true, 0.4)]
    public void Trusted_Kinship_favours_companion_skills(bool companion, bool wilds, double factor)
    {
        var stats = new Dictionary<string, int> { [Poe2PassiveStats.TrustedKinship] = 1 };
        if (wilds) stats["keystone_lord_of_the_wilds"] = 1;
        Assert.Equal(factor, Poe2PassiveStats.ReservationEfficiency(stats, companion ? ["CreatesMinion", "CreatesCompanion"] : ["Buff"]), 6);
        Assert.Equal(1.25, Poe2PassiveStats.ReservationEfficiency(new Dictionary<string, int> { ["reservation_efficiency_+%_of_companion_skills"] = 25 }, ["CreatesMinion", "CreatesCompanion"]), 6);
        Assert.Equal(1, Poe2PassiveStats.ReservationEfficiency(new Dictionary<string, int> { ["reservation_efficiency_+%_of_companion_skills"] = 25 }, ["CreatesMinion"]), 6);
    }

    [Fact]
    public void Companions_in_the_presence_are_counted_by_number_and_by_type()
    {
        if (!Ready) return;
        var s = With([Pack, Raven], new Dictionary<string, int> { ["can_have_2_companions"] = 1 });
        Run(s, 1, 4);
        int State(string name, double now) => (int)SkillsEastWorldPoe2.Call(s, "PlayerStateLocked", name, now)!;
        Assert.Equal((7, 2), (State("number_of_own_companions_in_presence", 4), State("number_of_own_companion_types_in_presence", 4)));
        var none = With(["SummonSkeletalWarriorsPlayer"]);
        Run(none, 1, 4);
        Assert.Equal(0, (int)SkillsEastWorldPoe2.Call(none, "PlayerStateLocked", "number_of_own_companions_in_presence", 4.0)!);
    }

    // A companion's own resistances join the minions'; its walk takes the movement speed.
    [Theory]
    [InlineData("companion_elemental_resistance_%", Poe2DamageType.Fire, 70)]
    [InlineData("companion_elemental_resistance_%", Poe2DamageType.Lightning, 70)]
    [InlineData("companion_elemental_resistance_%", Poe2DamageType.Chaos, 100)]
    [InlineData("companion_chaos_resistance_%", Poe2DamageType.Chaos, 70)]
    [InlineData("companion_chaos_resistance_%", Poe2DamageType.Cold, 100)]
    [InlineData("companions_in_presence_base_resist_all_elements_%", Poe2DamageType.Cold, 70)]
    [InlineData("companions_in_presence_base_chaos_damage_resistance_%", Poe2DamageType.Chaos, 70)]
    public void A_companion_resists_by_the_players_stat_and_another_minion_does_not(string stat, Poe2DamageType type, int taken)
    {
        if (!Ready) return;
        int Of(string effect)
        {
            var s = With([effect], new Dictionary<string, int> { [stat] = 30 });
            s.CombatRules = true;
            Run(s, 1, 3);
            return MinionCostSupportsPoe2Tests.Takes(s, s.MinionIds[0], type, 100, 3);
        }
        Assert.Equal(taken, Of(Wolf));
        Assert.Equal(100, Of("SummonSkeletalWarriorsPlayer"));
    }

    [Fact]
    public void A_companion_walks_faster_by_the_players_stat()
    {
        if (!Ready) return;
        double Speed(int value)
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, [new SavedGem(Gem(Wolf).Hash, 20, 0)], [SkillsWestWorldPoe2.Still(230, 200)]);
            s.BonusPlayerStats["companion_movement_speed_%"] = value;
            Run(s, 1, 1.2);
            CompanionMovesPoe2Tests.EverydayOnly(s);     // its dash would reach the monster from here
            Run(s, 1.2, 2);
            object one = ((System.Collections.IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!, walk = one.GetType().GetField("Walk")!.GetValue(one)!;
            return (double)walk.GetType().GetProperty("Speed")!.GetValue(walk)!;
        }
        Assert.Equal(1.3, Speed(30) / Speed(0), 3);
    }
}
