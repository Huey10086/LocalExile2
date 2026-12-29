using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

public partial class SekhemasRelicTests
{
    private static T Observe<T>(Session s, string name, params object[] args) =>
        (T)typeof(Session).GetMethod(name, Private)!.Invoke(s, args)!;

    [Fact]
    public void Pools_do_not_offer_followups_inactive_rows_pledges_or_repeated_effects()
    {
        var s = Enter();
        int[] Pool(bool good, bool major) => Observe<int[]>(s, "SekhemasPool", good, major);
        Assert.Equal(25, Pool(true, false).Length);
        Assert.Equal(13, Pool(true, true).Length);
        Assert.Equal(35, Pool(false, false).Length);
        Assert.Equal(12, Pool(false, true).Length);
        Assert.False(s.GrantSekhemasEffect(52)); // The native minimap suppression is unimplemented.
        Assert.False(s.GrantSekhemasEffect(46)); // A follow-up, not a reward.
        Assert.False(s.GrantSekhemasEffect(116));
        Assert.True(s.GrantSekhemasEffect(36));
        Assert.DoesNotContain(36, Pool(true, true));
        Assert.False(s.GrantSekhemasEffect(36));
        Assert.True(s.GrantSekhemasEffect(48));
        Assert.False(s.GrantSekhemasEffect(0));
        Assert.Empty(Pool(false, false));
        Assert.True(s.GrantSekhemasEffect(49));
        Assert.Empty(Pool(true, false));
        Assert.Empty(Pool(true, true));
        Assert.False(s.GrantSekhemasEffect(1));
        Assert.True(s.GrantSekhemasEffect(115));
        Assert.Equal(133, Poe2Relics.Tiers.Keys.Count(Poe2Relics.CanRoll));
    }

    [Theory]
    [InlineData(10, 112)]
    [InlineData(11, 114)]
    [InlineData(12, 115)]
    public void Chat_grants_the_pledge_only_once_and_a_separate_single_major_pact(int option, int pledge)
    {
        var s = Enter(random: new AlwaysProc());
        Chat(s, "boon " + option, 0.1);
        Chat(s, "boon 1", 0.2);
        Assert.True(s.HasSekhemasEffect(pledge));
        Assert.False(s.HasSekhemasEffect(64));
        Chat(s, "pact", 0.3);
        Assert.Single(Enumerable.Range(0, 117), s.HasSekhemasEffect);
        Chat(s, "pact accept", 0.4);
        Chat(s, "pact accept", 0.5);
        Assert.True(s.HasSekhemasEffect(10));
        Assert.True(s.HasSekhemasEffect(2));
        Assert.Equal(3, Enumerable.Range(0, 117).Count(s.HasSekhemasEffect));
        Chat(s, "abandon", 1);
        Assert.False(s.HasSekhemasEffect(pledge));
        Assert.False(s.GrantSekhemasEffect(1));
    }

    [Theory]
    [InlineData(81, 63, 10)]
    [InlineData(87, 5, 1)]
    [InlineData(107, 64, 0)]
    public void Conversion_replaces_one_grant_and_is_consumed(int effect, int original, int replacement)
    {
        var s = Enter(random: new AlwaysProc());
        Assert.True(s.GrantSekhemasEffect(effect));
        Assert.True(s.GrantSekhemasEffect(original));
        Assert.True(s.HasSekhemasEffect(replacement));
        Assert.False(s.HasSekhemasEffect(effect));
        Assert.False(s.HasSekhemasEffect(original));
        Assert.True(s.GrantSekhemasEffect(original));
        Assert.True(s.HasSekhemasEffect(original));
    }

    [Fact]
    public void Extra_affliction_cannot_recursively_generate_more_afflictions()
    {
        var s = Enter(random: new AlwaysProc());
        Assert.True(s.GrantSekhemasEffect(92));
        Assert.True(s.GrantSekhemasEffect(23));
        Assert.True(s.HasSekhemasEffect(0));
        Assert.Equal(3, Enumerable.Range(0, 117).Count(s.HasSekhemasEffect));
        Hit(s, 100);
        Assert.Equal(70, s.PlayerLife);
    }

    [Fact]
    public void Monster_life_changes_preserve_percentage_and_action_speed_is_reversible()
    {
        var s = Enter();
        Assert.True(s.GrantSekhemasEffect(23));
        Assert.Equal(750, s.MonsterLife(1));
        Assert.Equal(900, s.MonsterLife(0));
        _ = s.DamageMonsterQuietly(1, 150, 1).ToList();
        Assert.True(s.GrantSekhemasEffect(63));
        Assert.Equal(420, s.MonsterLife(1));
        Assert.Equal(630, s.MonsterLife(0));
        Assert.True(s.RemoveSekhemasEffect(23));
        Assert.Equal(280, s.MonsterLife(1));
        Assert.True(s.GrantSekhemasEffect(61));
        Assert.Equal(0.85, s.MonsterActionSpeed(1, 1), 5);
        Assert.True(s.GrantSekhemasEffect(99));
        Assert.Equal(1.0625, s.MonsterActionSpeed(1, 1), 5);
        Chat(s, "abandon", 2);
        Assert.Equal(1, s.MonsterActionSpeed(1, 2));
        Assert.Equal(600, s.MonsterLife(0));
    }

    [Fact]
    public void Assassin_blade_executes_the_guard_on_a_hit_but_never_on_a_dot_or_against_the_boss()
    {
        var s = Enter();
        Guardian(s);
        Assert.True(s.GrantSekhemasEffect(65));
        _ = s.DamageMonsterQuietly(1, 17, 55).ToList();
        Assert.Equal(483, s.MonsterLife(1));
        void Strike(int i) => s.HitMonster(new SkillCastPoe2(1, "test", new GrantedSkillPoe2(1, 0, 0),
            null, 1, null, null, [], null, 0, null, null, (200, 200), (3, 0), 56, 56, 0.1), i, 10, 56);
        Strike(0);
        Assert.Equal(590, s.MonsterLife(0));
        Strike(1);
        Assert.Equal(0, s.MonsterLife(1));
    }

    [Fact]
    public void A_real_hit_drains_remaining_pools_and_temporary_guard_does_not_extend_itself()
    {
        var s = Enter();
        Assert.True(s.GrantSekhemasEffect(24));
        Assert.True(s.GrantSekhemasEffect(36));
        Hit(s, 40);
        Assert.Equal((152, 95, 160), (s.PlayerLife, s.PlayerMana, s.SekhemasHonour));
        Hit(s, 40, now: 1.99);
        Assert.Equal((152, 95, 160), (s.PlayerLife, s.PlayerMana, s.SekhemasHonour));
        Hit(s, 40, now: 2);
        Assert.Equal((107, 91, 120), (s.PlayerLife, s.PlayerMana, s.SekhemasHonour));
    }

    [Fact]
    public void Defence_effects_scale_the_shield_and_do_not_recharge_it_on_failure_or_absorb_the_failing_hit_twice()
    {
        var s = Enter(shield: 100);
        Assert.Equal(300, s.SekhemasHonour);
        Assert.True(s.GrantSekhemasEffect(88));
        Assert.Equal(150, s.PlayerEnergyShield);
        Assert.True(s.GrantSekhemasEffect(110));
        Assert.Equal(75, s.PlayerEnergyShield);
        Assert.True(s.GrantSekhemasEffect(111));
        Assert.Equal(0, s.PlayerEnergyShield);
        Assert.True(s.GrantSekhemasEffect(42));
        Hit(s, 50);
        Assert.Equal((150, 0, 0), (s.PlayerLife, s.PlayerEnergyShield, s.SekhemasHonour));
        var bonus = Enter(shield: 100);
        Assert.True(bonus.GrantSekhemasEffect(88));
        Assert.True(bonus.GrantSekhemasEffect(42));
        Hit(bonus, 175);
        Assert.Equal((175, 0, 0), (bonus.PlayerLife, bonus.PlayerEnergyShield, bonus.SekhemasHonour));
    }

    [Fact]
    public void Temporary_power_charge_shield_cannot_inflate_honour_when_a_boon_changes()
    {
        var s = Enter(shield: 100);
        Assert.Equal(300, s.SekhemasMaximumHonour);
        for (int cycle = 0; cycle < 3; cycle++)
        {
            // Model the 1.0.1 temporary shield pool after consuming a Power Charge.
            Set(s, "_shieldAfterPowerCharge", true);
            Set(s, "_maximumEnergyShield", 120);
            Assert.True(s.GrantSekhemasEffect(88));
            Assert.Equal(180, (int)typeof(Session).GetField("_maximumEnergyShield", Private)!.GetValue(s)!);
            Assert.Equal(350, s.SekhemasMaximumHonour);
            Set(s, "_shieldAfterPowerCharge", false);
            Set(s, "_maximumEnergyShield", 150);
            Assert.True(s.RemoveSekhemasEffect(88));
            Assert.Equal((300, 300), (s.SekhemasMaximumHonour, s.SekhemasHonour));
        }
    }

    [Fact]
    public void Defence_relic_can_be_enhanced_weakened_and_negated_without_compounding()
    {
        var s = Enter([Magic(Small, 1, new SavedMod(19951, [20])), Magic(Small, 2, new SavedMod(13878, [10]))], shield: 100);
        Assert.Equal((120, 352), (s.PlayerEnergyShield, s.SekhemasHonour));
        Assert.True(s.GrantSekhemasEffect(75));
        Assert.Equal(126, s.PlayerEnergyShield);
        Assert.Equal(368, s.SekhemasMaximumHonour);
        Assert.True(s.GrantSekhemasEffect(89));
        Assert.Equal(116, s.PlayerEnergyShield);
        Assert.True(s.GrantSekhemasEffect(104));
        Assert.Equal(100, s.PlayerEnergyShield);
        Assert.Equal(300, s.SekhemasMaximumHonour);
        Assert.True(s.RemoveSekhemasEffect(104));
        Assert.Equal(116, s.PlayerEnergyShield);
        Assert.True(s.RemoveSekhemasEffect(75));
        Assert.Equal(110, s.PlayerEnergyShield);
        Assert.True(s.RemoveSekhemasEffect(89));
        Assert.Equal((120, 352), (s.PlayerEnergyShield, s.SekhemasHonour));
    }

    [Fact]
    public void Loss_of_evasion_is_separate_from_armour_and_shield_and_ends_with_the_trial()
    {
        var s = Enter(shield: 100);
        double normal = s.PlayerEvasion(0);
        Assert.True(normal > 0);
        Assert.True(s.GrantSekhemasEffect(88));
        Assert.Equal(normal * 1.5, s.PlayerEvasion(1));
        Assert.True(s.GrantSekhemasEffect(109));
        Assert.Equal(0, Observe<double>(s, "SekhemasDefence", true, 100d));
        Assert.Equal(normal * 1.5, s.PlayerEvasion(1));
        Assert.True(s.GrantSekhemasEffect(108));
        Assert.Equal(0, s.PlayerEvasion(1));
        Assert.Equal(150, s.PlayerEnergyShield);
        Chat(s, "abandon", 2);
        Assert.Equal(normal, s.PlayerEvasion(2));
        Assert.Equal(100, s.PlayerEnergyShield);
    }

    [Fact]
    public void Haemorrhage_blocks_room_recovery_until_the_boss_dies_and_the_boss_relic_applies()
    {
        var s = Enter([Magic(Medium, 1, new SavedMod(3545, [40]))]);
        Assert.True(s.GrantSekhemasEffect(58));
        Assert.True(s.GrantSekhemasEffect(35));
        Hit(s, 90);
        Call(s, "CompleteSekhemasRoom");
        Assert.Equal(110, s.SekhemasHonour);
        Guardian(s);
        _ = s.DamageMonsterQuietly(0, 1000, 55).ToList();
        Assert.Equal(164, s.SekhemasHonour);
    }

    [Fact]
    public void Knockback_chains_recent_hit_and_petrification_affect_real_position_and_expire()
    {
        var s = Enter([Magic(Small, 1, new SavedMod(26439, [4]), new SavedMod(39880, [3]))]);
        int Movement() => (int)typeof(Session).GetProperty("MovementPermyriad", Private)!.GetValue(s)!;
        Assert.Equal(400, Movement());
        var roll = Observe<object>(s, "RollSumsAt", 0d);
        Assert.Equal(49, roll.GetType().GetProperty("Base")!.GetValue(roll));
        Assert.Equal(49, roll.GetType().GetProperty("Distance")!.GetValue(roll));
        foreach (int row in new[] { 8, 94, 97, 103, 106 }) Assert.True(s.GrantSekhemasEffect(row));
        Assert.Equal(4400, Movement());
        Hit(s, 10);
        Assert.Equal(600, Movement());
        Assert.Equal((192, 200), s.Walk.Cell(1.1));
        Assert.True(Observe<bool>(s, "PlayerStunBlocks", 4.9));
        Call(s, "TickSekhemas", 3.1);
        Assert.Equal(1400, Movement());
        Call(s, "TickSekhemas", 5.1);
        Assert.Equal(4400, Movement());
        Assert.False(Observe<bool>(s, "PlayerStunBlocks", 5.1));
    }

    [Fact]
    public void Glowing_orb_heals_low_life_once_but_does_not_revive_a_dead_player()
    {
        var s = Enter();
        Assert.True(s.GrantSekhemasEffect(37));
        Hit(s, 160);
        Assert.Equal(40, s.PlayerLife);
        Hit(s, 1);
        Assert.Equal((200, 139), (s.PlayerLife, s.SekhemasHonour));
        Assert.False(s.HasSekhemasEffect(37));
        var lethal = Enter();
        Assert.True(lethal.GrantSekhemasEffect(37));
        Hit(lethal, 200);
        Assert.Equal((0, 0), (lethal.PlayerLife, lethal.SekhemasHonour));
    }

    [Fact]
    public void Room_exit_resolves_protection_hazard_and_recovery_in_order()
    {
        var s = Enter();
        Assert.True(s.GrantSekhemasEffect(50));
        Assert.True(s.GrantSekhemasEffect(51));
        Assert.True(s.GrantSekhemasEffect(35));
        Hit(s, 100);
        Call(s, "CompleteSekhemasRoom");
        Assert.False(s.HasSekhemasEffect(50));
        Assert.Equal((200, 200), (s.PlayerLife, s.SekhemasHonour));
        Call(s, "CompleteSekhemasRoom");
        Assert.Equal((170, 184), (s.PlayerLife, s.SekhemasHonour));
    }

    [Fact]
    public void Eighth_room_exit_damage_can_fail_the_trial_before_spending_the_key_or_awarding_points()
    {
        var s = Enter();
        Assert.True(s.GrantSekhemasEffect(14));
        for (int i = 0; i < 7; i++) Call(s, "CompleteSekhemasRoom");
        Assert.Equal(200, s.PlayerLife);
        Guardian(s);
        _ = s.DamageMonsterQuietly(0, 1000, 55).ToList();
        Assert.Equal(0, s.PlayerLife);
        Assert.DoesNotContain(Consumed, s.QuestFlags);
        Assert.DoesNotContain(Poe2PassiveTree.FirstTrialFlag, s.QuestFlags);
        Assert.Contains(s.SavedItems, item => item.TypeHash == Barya.Hash);
    }

    [Fact]
    public void First_altar_removes_combat_bonuses_but_keeps_the_shop_and_chest_modifiers()
    {
        var s = Enter([Magic(Medium, 1, new SavedMod(23705, [-7]))], shield: 100);
        Assert.True(s.GrantSekhemasEffect(88));
        Assert.True(s.GrantSekhemasEffect(31));
        Chat(s, "boon 10", 0.1);
        Assert.Equal(150, s.PlayerEnergyShield);
        Guardian(s);
        _ = s.DamageMonsterQuietly(0, 1000, 55).ToList();
        Assert.True(s.HasSekhemasEffect(112));
        Assert.True(s.HasSekhemasEffect(31));
        Assert.False(s.HasSekhemasEffect(88));
        Assert.Equal(100, s.PlayerEnergyShield);
        Assert.Equal(-7, Observe<int>(s, "RelicStat", Poe2Relics.Effect.MerchantCost));
    }

    [Fact]
    public void Effects_and_counters_cross_floors_once_but_the_floor_bonus_expires()
    {
        var carry = new SekhemasCarryPoe2();
        var s = Enter(area: Poe2HigherTrials.Twins, carry: carry);
        foreach (int row in new[] { 55, 42, 23, 63 }) Assert.True(s.GrantSekhemasEffect(row));
        Call(s, "CompleteSekhemasRoom");
        Call(s, "CarrySekhemasToAshar");
        Assert.True(s.RemoveSekhemasEffect(23));
        var next = Enter(area: Poe2HigherTrials.Ashar, carry: carry);
        Assert.False(next.HasSekhemasEffect(55));
        Assert.Equal(525, next.MonsterLife(1));
        Call(next, "CompleteSekhemasRoom");
        Assert.True(next.HasSekhemasEffect(42));
        Call(next, "CompleteSekhemasRoom");
        Assert.False(next.HasSekhemasEffect(42));
        Assert.Equal(500, Enter(area: Poe2HigherTrials.Ashar, carry: carry).MonsterLife(1));
    }
}
