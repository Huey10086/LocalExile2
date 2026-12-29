using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What a minion's hit is made of, what the player's stats add to it, its ailments, the Arsonist's bomb, the action times in
/// the minions' records, and the life the minions and the player get back.</summary>
public class MinionHitsPoe2Tests
{
    const string Arsonists = "SummonSkeletalArsonistsPlayer", Warriors = "SummonSkeletalWarriorsPlayer", FrostMages = "SummonSkeletalFrostMagesPlayer";
    const int Big = 10_000_000;
    static readonly Lazy<Poe2HitTypes> Types = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));

    static InstanceSessionPoe2 World(string effect, int level, IReadOnlyList<Poe2Monster> monsters, params (string Stat, int Value)[] stats)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Witch, []);
        (s.BonusSpirit, s.CombatRules, s.StunBar, s.HitTypes) = (2000, true, true, Types.Value);
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        return s;
    }

    static object First(InstanceSessionPoe2 s) => ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!;
    static T Get<T>(object from, string field) => (T)from.GetType().GetField(field)!.GetValue(from)!;
    static void Set(object of, string field, object value) => of.GetType().GetField(field)!.SetValue(of, value);
    static T Call<T>(InstanceSessionPoe2 s, string method, params object?[] with) => (T)SkillsEastWorldPoe2.Call(s, method, with)!;

    [Theory]
    [InlineData(Arsonists, 0.3, 0.7, 0)]
    [InlineData(Warriors, 1, 0, 0)]
    [InlineData(FrostMages, 0, 0, 1)]
    public void A_skeletons_hit_has_the_types_of_its_skill(string effect, double physical, double fire, double cold)
    {
        if (!Ready) return;
        var s = World(effect, 20, []);
        Run(s, 0.1, 1);
        var parts = Call<DamagePoe2>(s, "MinionParts", First(s), 1000.0, 1.0);
        Assert.Equal((1000 * physical, 1000 * fire, 1000 * cold), (Math.Round(parts.Physical, 6), Math.Round(parts.Fire, 6), Math.Round(parts.Cold, 6)));
        Assert.Equal(1000, parts.Total, 6);
    }

    [Theory]
    [InlineData("minion_physical_damage_%_to_gain_as_lightning", 20, DamageType.Lightning, 200)]
    [InlineData("minions_deal_%_of_physical_damage_as_additional_chaos_damage", 15, DamageType.Chaos, 150)]
    [InlineData("minions_have_unholy_might", 1, DamageType.Chaos, 300)]
    public void A_minion_gains_damage_of_another_type(string stat, int value, DamageType type, double gained)
    {
        if (!Ready) return;
        var s = World(Warriors, 1, [], (stat, value));
        Run(s, 0.1, 1);
        var parts = Call<DamagePoe2>(s, "MinionParts", First(s), 1000.0, 1.0);
        Assert.Equal(1000, parts.Physical, 6);
        Assert.Equal(gained, parts[type], 6);
        Assert.Equal(1000 + gained, parts.Total, 6);
    }

    // Unholy Might is one buff: a minion that has it of its own and by the player's presence gains its chaos damage once.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Unholy_Might_counts_once_on_a_minion(bool own, bool presence)
    {
        if (!Ready) return;
        (double Chaos, double More) Of(params (string, int)[] stats)
        {
            var s = World(Warriors, 1, [], stats);
            Run(s, 0.1, 1);
            return (Call<DamagePoe2>(s, "MinionParts", First(s), 1000.0, 1.0).Chaos, Call<double>(s, "MinionDamageMoreOn", First(s), -1, 1.0));
        }
        List<(string, int)> given = [];
        if (own) given.Add(("minions_have_unholy_might", 1));
        if (presence) given.AddRange([("grant_unholy_might_to_self_while_not_on_low_mana", 1), ("allies_in_presence_have_unholy_might_while_you_not_on_low_mana", 1)]);
        var (chaos, more) = Of([.. given]);
        Assert.Equal(300, chaos, 6);
        Assert.Equal(Of().More, more, 6);
    }

    // The bomb lies for two seconds and then hits everyone within its 16 units of where it was thrown.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_arsonists_bomb_bursts_two_seconds_later_in_an_area(int level)
    {
        if (!Ready) return;
        var s = World(Arsonists, level, [Still(225, 200, Big), Still(225, 210, Big), Still(225, 240, Big)]);
        double thrown = 0, burst = 0;
        for (double t = 0.1; t < 8 && burst == 0; t += 1 / 30.0)
        {
            s.Tick(t).ToList();
            if (thrown == 0 && ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!) is { Count: > 0 } all && Get<double?>(all[0]!, "Hit") is double hit) thrown = hit;
            if (s.MonsterLife(0) < Big) burst = t;
        }
        Assert.InRange(burst - thrown, 1.95, 2.1);
        Assert.True(s.MonsterLife(1) < Big, "the one beside it was not hit");
        Assert.Equal(Big, s.MonsterLife(2));
    }

    [Fact]
    public void A_minions_swing_on_its_way_when_a_boss_goes_away_meets_nothing()
    {
        if (!Ready) return;
        var s = World(Warriors, 20, [Still(225, 200, Big)]);
        s.OverrideBoss("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", new() { Immobile = true, Phases = [new("one") { Moves = [] }] });
        SkillsEastWorldPoe2.Call(s, "ArriveBosses");
        double t = 0.1;
        bool Swinging() => ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!).Cast<object>().Any(m => Get<double?>(m, "Hit") is not null && Get<int>(m, "HitTarget") == 0);
        for (; t < 8 && !Swinging(); t += 1 / 30.0) s.Tick(t).ToList();
        Assert.True(Swinging());

        s.MakeUntargetable(0, 3, t);
        int life = s.MonsterLife(0);
        Assert.DoesNotContain(Run(s, t, t + 2.9), m => m.Message[0] == 0x01 && m.Message[1] == 0xcd);
        Assert.Equal(life, s.MonsterLife(0));
        Run(s, t + 2.9, t + 7);
        Assert.True(s.MonsterLife(0) < life, "it was not struck after its return");
    }

    static InstanceSessionPoe2 AtABoss(string effect, int life, bool cannotDie = false)
    {
        var s = World(effect, 20, [Still(208, 200, life)]);
        s.OverrideBoss("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", new() { Immobile = true, CannotDie = cannotDie, Phases = [new("one") { Moves = [] }] });
        SkillsEastWorldPoe2.Call(s, "ArriveBosses");
        Run(s, 0.1, 1);
        return s;
    }

    [Fact]
    public void A_minions_cold_area_hit_lays_nothing_on_a_boss_that_is_away()
    {
        if (!Ready) return;
        var s = AtABoss(FrostMages, Big);
        List<byte[]> Hit(double at) => Call<List<byte[]>>(s, "CommandHits", First(s), (208, 200), 10.0, Poe2SkillKinds.Element.Cold, (Func<int>)(() => 100_000), at);
        bool Chilled(double at) => Call<bool>(s, "HasBuff", s.MonsterId(0), "chilled", at);
        s.MakeUntargetable(0, 10, 10);
        int life = s.MonsterLife(0);
        Assert.Empty(Hit(15));
        Assert.Equal((life, false, false, 0.0), (s.MonsterLife(0), Chilled(15.1), s.IsMonsterFrozen(0, 15.1), s.MonsterChillSlow(0, 15.1)));
        Assert.NotEmpty(Hit(20.5));
        Assert.True(s.MonsterLife(0) < life);
        Assert.True(Chilled(20.6), "the same hit did not chill him after his return");
    }

    // The hit that beats a boss that cannot die takes him out of the fight: nothing is laid on what still stands there.
    [Fact]
    public void The_minions_hit_that_beats_a_boss_does_not_chill_him()
    {
        if (!Ready) return;
        var s = AtABoss(FrostMages, 1_000_000, cannotDie: true);
        foreach (var _ in Call<IEnumerable<byte[]>>(s, "MinionDamagesMonster", First(s), 0, 100_000_000, 1.0)) { }
        Assert.Equal((1, false, 0.0), (s.MonsterLife(0), s.IsMonsterFrozen(0, 1.1), s.MonsterChillSlow(0, 1.1)));
    }

    // 0x141d85b23: without them the client logs "missing attack duration" at each use.
    [Theory]
    [InlineData(Arsonists)]
    [InlineData(Warriors)]
    [InlineData(FrostMages)]
    [InlineData("SummonSkeletalStormMagesPlayer")]
    [InlineData("SummonSkeletalSnipersPlayer")]
    [InlineData("SummonSkeletalBrutesPlayer")]
    [InlineData("SummonSkeletalReaversPlayer")]
    [InlineData("SummonSkeletalClericsPlayer")]
    public void Every_skill_of_a_skeleton_tells_the_client_how_long_it_takes(string effect)
    {
        if (!Ready) return;
        var s = World(effect, 20, []);
        Run(s, 0.1, 1);
        var skills = Get<Poe2Monster>(First(s), "Monster").Object.Skills!;
        Assert.NotEmpty(skills);
        foreach (var skill in skills)
        {
            var stats = skill.SkillStats!.ToDictionary(x => x.Item1, x => x.Item2);
            Assert.True(stats[Poe2StartingSkills.MainHandTotalBaseAttackDurationMs] > 0);
            Assert.True(stats[InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat] > 0);
            Assert.Equal(stats.Keys.Order(), skill.SkillStats!.Select(x => x.Item1));
        }
        if (effect == FrostMages) Assert.Equal(1250, skills[0].SkillStats!.First(x => x.Item1 == InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat).Item2);
    }

    // Percent more of its damage, with a Command and without.
    [Theory]
    [InlineData("minion_commanded_skill_damage_+%", 40, true, 1.4)]
    [InlineData("minion_commanded_skill_damage_+%", 40, false, 1)]
    [InlineData("minion_commanded_skill_damage_+%_per_different_persistent_minion_in_presence", 10, true, 1.1)]
    [InlineData("minion_physical_damage_+%", 30, false, 1.3)]
    public void The_players_stats_increase_a_minions_damage(string stat, int value, bool commanded, double more)
    {
        if (!Ready) return;
        double Factor(params (string, int)[] stats)
        {
            var s = World(Warriors, 1, [], stats);
            Run(s, 0.1, 1);
            Set(First(s), "Commanded", commanded);
            return Call<double>(s, "MinionDamageMoreOn", First(s), -1, 1.0);
        }
        Assert.Equal(more, Factor((stat, value)) / Factor(), 6);
    }

    [Theory]
    [InlineData("SupportBiddingPlayer", 1.2, 1, 1.2)]
    [InlineData("SupportBiddingPlayerTwo", 1.3, 1, 1.3)]
    [InlineData("SupportBiddingPlayerThree", 1, 1, 1.8)]
    [InlineData("SupportCommandment", 1, 0, 2)]
    public void The_command_supports_count_for_commands_only(string support, double command, double other, double cooldown)
    {
        if (!Ready) return;
        (double Command, double Other, double Cooldown) Of(string? id)
        {
            List<SavedGem> gems = [new(Gem(Arsonists).Hash, 1, 0)];
            if (id is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == id).Hash, 1, 0, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, []);
            s.BonusSpirit = 2000;
            Run(s, 0.1, 1);
            var m = First(s);
            var skill = Get<Poe2Monster>(m, "Monster").Kit!.Command!;
            double plain = Call<double>(s, "MinionDamageMoreOn", m, -1, 1.0);
            Set(m, "Commanded", true);
            return (Call<double>(s, "MinionDamageMoreOn", m, -1, 1.0), plain, Call<double>(s, "CommandCooldown", m, skill));
        }
        var (with, without) = (Of(support), Of(null));
        Assert.Equal(command, with.Command / without.Command, 6);
        Assert.Equal(other, with.Other / without.Other, 6);
        Assert.Equal(cooldown, without.Cooldown / with.Cooldown, 6);
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == support);
        SupportProof.Of(gem.Name, [.. gem.SupportData!.At(1)!.Stats.Keys]);
    }

    [Theory]
    [InlineData("minion_life_regeneration_rate_per_minute_%", 600, 0.1)]    // 10 % a second
    [InlineData("minion_life_regeneration_rate_per_minute_%", 0, 0)]
    public void Minions_regenerate_life(string stat, int value, double share)
    {
        if (!Ready) return;
        var s = World(Warriors, 20, [], (stat, value));
        Run(s, 0.1, 1);
        var m = First(s);
        int whole = (int)m.GetType().GetProperty("MaximumLife")!.GetValue(m)!;
        Set(m, "Life", whole / 4);
        Run(s, 1, 2);
        Assert.InRange((Get<int>(m, "Life") - whole / 4) / (double)whole, share * 0.93, share * 1.05);
    }

    [Fact]
    public void Recoup_finishes_before_rapid_recovery_adds_its_first_full_second()
    {
        if (!Ready) return;
        var s = World(Warriors, 20, [], ("minion_damage_taken_%_recouped_as_their_life", 20));
        s.UndamagedHealPercent = 10;
        Run(s, 0.1, 1);
        var m = First(s);
        int whole = (int)m.GetType().GetProperty("MaximumLife")!.GetValue(m)!;
        Set(m, "Life", 10);
        Set(m, "DamagedAt", 1.0);
        SkillsEastWorldPoe2.Call(s, "MinionRecoups", m, 500);
        Run(s, 1, 8.95);
        Assert.InRange(Get<int>(m, "Life"), 107, 111);
        Run(s, 8.95, 10);
        Assert.Equal(110 + whole * 0.1, Get<int>(m, "Life"), whole * 0.006 + 2);
    }

    [Fact]
    public void A_minion_recoups_what_it_lost_over_eight_seconds()
    {
        if (!Ready) return;
        var s = World(Warriors, 20, [], ("minion_damage_taken_%_recouped_as_their_life", 20));
        s.UndamagedHealPercent = 0;   // Measure recoup alone even after it has ended.
        Run(s, 0.1, 1);
        var m = First(s);
        Set(m, "Life", 10);
        SkillsEastWorldPoe2.Call(s, "MinionRecoups", m, 500);
        Run(s, 1, 5);
        Assert.InRange(Get<int>(m, "Life"), 57, 63);
        Run(s, 5, 12);
        Assert.InRange(Get<int>(m, "Life"), 108, 111);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(6, 0.06)]
    public void The_player_recovers_life_when_a_minion_comes_back(int percent, double share)
    {
        if (!Ready) return;
        var s = World(Warriors, 1, [], ("you_gain_%_life_when_one_of_your_minions_is_revived", percent));
        Run(s, 0.1, 1);
        int whole = s.PlayerLife;
        typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, whole / 2);
        foreach (var _ in Call<IEnumerable<byte[]>>(s, "OnMinionRevived", 1.0)) { }
        Assert.InRange(s.PlayerLife - whole / 2, whole * share - 1, whole * share + 1);
    }

    // Chaos or cold of a hit on a monster without defences: what stays on it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_frost_mages_hit_chills(bool frost)
    {
        if (!Ready) return;
        var s = World(frost ? FrostMages : Warriors, 20, [Still(208, 200, Big)]);
        Run(s, 0.1, 1);
        foreach (var _ in Call<IEnumerable<byte[]>>(s, "MinionDamagesMonster", First(s), 0, 100_000, 1.0)) { }
        Assert.Equal(frost, s.MonsterChillSlow(0, 1.1) > 0);
        Assert.Equal(frost, s.IsMonsterFrozen(0, 1.1));
    }

    [Theory]
    [InlineData(100, 1)]
    [InlineData(0, 0)]
    public void A_minions_hit_withers(int chance, int withered)
    {
        if (!Ready) return;
        var s = World(Warriors, 1, [Still(208, 200, Big)], ("minions_have_%_chance_to_inflict_wither_on_hit", chance));
        Run(s, 0.1, 0.3);
        foreach (var _ in Call<IEnumerable<byte[]>>(s, "MinionDamagesMonster", First(s), 0, 10, 0.3)) { }
        Assert.Equal(withered, s.MonsterWithered(0, 0.4));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void A_minions_strike_splashes(int splash, bool hit)
    {
        if (!Ready) return;
        var s = World(Warriors, 1, [Still(208, 200, Big), Still(208, 208, Big), Still(208, 240, Big)], ("minion_melee_splash", splash));
        Run(s, 0.1, 0.3);
        var m = First(s);
        foreach (var _ in Call<IEnumerable<byte[]>>(s, "MinionSplash", m, Get<Poe2Monster>(m, "Monster").Attack!, 0, (208, 200), 0.3)) { }
        Assert.Equal((Big, hit, Big), (s.MonsterLife(0), s.MonsterLife(1) < Big, s.MonsterLife(2)));
    }
}
