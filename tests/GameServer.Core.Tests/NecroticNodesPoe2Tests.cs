using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The nodes of Necrotic Poison and the champions of the stances (InstanceSessionPoe2.NecroticNodes.cs).</summary>
[Collection(SharedState.Name)]
public class NecroticNodesPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready;

    // So many Necrotic Poisons on the first monster, every other one a gas cloud's, and one regular poison, which does not count.
    static void Poison(InstanceSessionPoe2 s, int count, double now)
    {
        void Add(string kind, int limit) => _ = ((IEnumerable<byte[]>)WornStats.Call(s, "AddPoison", 0, kind, 0.01, 30.0, limit, null, now, (0u, 0), 0u, true)!).Count();
        Add("poison", 1);
        for (int k = 0; k < count; k++) Add(k % 2 == 0 ? "plague" : "necrotic", 100);
    }

    [Fact]
    public void Impales_are_greater_for_each_Necrotic_Poison_up_to_the_cap()
    {
        if (Off) return;
        double Stored(int poisons, int each)
        {
            var s = ItemWorldPoe2.World([], monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
            s.BonusPlayerStats["necrosectomy_passive_impale_magnitude_+%_per_necrotic_poison_on_target_up_to_cap"] = each;
            s.BonusPlayerStats["necrosectomy_passive_impale_magnitude_+%_per_necrotic_poison_on_target_cap"] = 45;
            Poison(s, poisons, 0.4);
            _ = s.ImpaleMonster(0, 1000, 1, 0, 0.5).Count();
            return s.MonsterImpales(0, 1).Single();
        }
        Assert.Equal([300, 300, 345, 390, 435, 435], new[] { Stored(3, 0), Stored(0, 15), Stored(1, 15), Stored(2, 15), Stored(3, 15), Stored(5, 15) }.Select(x => Math.Round(x, 6)));
    }

    [Theory]
    [InlineData(5, 0.49, true)]
    [InlineData(5, 0.51, false)]
    [InlineData(0, 0, false)]
    public void Hits_wither_by_the_Necrotic_Poisons_on_the_target(int poisons, double roll, bool withers)
    {
        if (Off) return;
        var (s, at, _) = Swing([], [("withered_%_chance_to_inflict_per_necrotic_poison_on_targets", 10)], before: s =>
        {
            Poison(s, poisons, 0.9);
            s.MaimRandom = new ItemWorldPoe2.Always(roll);
        });
        Assert.Equal(withers ? 1 : 0, s.MonsterWithered(0, at + 0.1));
        Assert.Equal(0, s.MonsterWithered(0, at + 4.2));
    }

    [Theory]
    [InlineData(1, 50, true)]
    [InlineData(0, 50, false)]
    [InlineData(1, 0, false)]
    public void A_kill_of_one_with_Necrotic_Poison_recovers_mana(int poisons, int share, bool recovers)
    {
        if (Off) return;
        int had = 0;
        var (s, _, _) = Swing([], [("recover_%_maximum_mana_on_killing_enemy_afflicted_with_necrotic_poison", share), ("attack_minimum_added_physical_damage", 5_000_000),
            ("attack_maximum_added_physical_damage", 5_000_000), ("base_maximum_mana", 1000)], before: s =>
        {
            Poison(s, poisons, 0.9);
            WornStats.Set(s, "_playerMana", 10);
            had = s.PlayerMana;
        });
        Assert.Equal(0, s.MonsterLife(0));
        int most = (int)WornStats.Get(s, "_maximumMana")!;
        if (recovers) Assert.InRange(s.PlayerMana - had, most / 2, most / 2 + most / 10);
        else Assert.InRange(s.PlayerMana - had, 0, most / 10);
    }

    [Theory]
    [InlineData("ChannelledBloodiedBladePlayer", "blood", "bloodthirsty", "physical_damage_reduction_rating_+%", 30, "faster_bleed_%", 10)]
    [InlineData("ChannelledSandScourPlayer", "sand", "skilled", "evasion_rating_+%", 30, "skill_speed_+%", 10)]
    public void Entering_a_stance_makes_its_champion_and_both_make_the_Master(string gem, string stance, string champion, string first, int one, string second, int two)
    {
        if (Off) return;
        const string Master = "gain_gladiators_prowess_for_x_ms_when_you_have_both_bloodthirsty_gladiator_and_skilled_gladiator";
        InstanceSessionPoe2 Entered(bool node, string? other)
        {
            var s = SkillsWestWorldPoe2.Fight(gem, 1, [], Accounts.CharacterClass.Duelist);
            if (node) s.BonusPlayerStats[$"gain_{champion}_gladiator_for_x_ms_when_enterring_{stance}_stance"] = 8000;
            if (other is not null)
            {
                s.BonusPlayerStats[Master] = 20000;
                _ = ((IEnumerable<byte[]>)WornStats.Call(s, "GrantSupportBuff", 0u, other, 8.0, 0.9, Array.Empty<(string, uint, int)>())!).Count();
            }
            _ = s.GainCharges(ChargeTypePoe2.Frenzy, 2, 0.9).Count();
            SkillsWestWorldPoe2.Use(s, 1, 4, 10, hold: 9);
            Assert.Equal(stance + "_stance", s.StanceBuff(4));
            return s;
        }
        int Stat(InstanceSessionPoe2 s, string id) => ((IReadOnlyDictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", 4.0)!).GetValueOrDefault(id);
        bool Has(InstanceSessionPoe2 s, string buff, double at) => s.HasBuff(s.PlayerId, buff, at);

        var (plain, with) = (Entered(false, null), Entered(true, null));
        string own = champion + "_gladiator", others = champion == "skilled" ? "bloodthirsty_gladiator" : "skilled_gladiator";
        Assert.False(Has(plain, own, 4));
        Assert.True(Has(with, own, 4));
        Assert.False(Has(with, own, 12.5));
        Assert.Equal((one, two), (Stat(with, first) - Stat(plain, first), Stat(with, second) - Stat(plain, second)));

        var both = Entered(true, others);
        Assert.Equal((false, false, true, true), (Has(both, own, 4), Has(both, others, 4), Has(both, "gladiators_prowess", 4), Has(both, "gladiators_prowess", 20)));
        Assert.Equal(15, Stat(both, "skill_speed_+%") - Stat(plain, "skill_speed_+%"));
        Assert.Equal(15, Stat(both, "faster_bleed_%") - Stat(plain, "faster_bleed_%"));
        Assert.Equal(30, Stat(both, "evasion_and_physical_damage_reduction_rating_+%"));
    }
}
