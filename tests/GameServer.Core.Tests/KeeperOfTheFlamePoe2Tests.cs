using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.DemonMagusPoe2Tests;
using static GameServer.Core.Tests.SpiritKitPoe2;

namespace GameServer.Core.Tests;

/// <summary>Keeper of the Flame (InstanceSessionPoe2.DemonMagus.cs).</summary>
[Collection(SharedState.Name)]
public sealed class KeeperOfTheFlamePoe2Tests : SharedState
{
    // Game_POE2_BOSSES=1, as the server is played: the Keeper's type has a Preload.
    public KeeperOfTheFlamePoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;

    const string Keeper = "ChayulaClonePlayer";

    [Theory]
    [Trait("Confirms", "ChayulaClonePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_Keeper_uses_a_socketed_quarterstaff_skill_with_its_own_damage(int level)
    {
        if (!Ready) return;
        // Its variety has no attack of its own: with no quarterstaff skill it does nothing.
        Assert.Empty(HitsOf(WithMinion(Keeper, level, "ArmourBreakerPlayer"), 6));
        // Its level's base damage times its variety's DamageMultiplier, 100. (The Magus' type stands in for its own, whose Preload is refused here.)
        var stats = PresetWorldPoe2.Minion("Metadata/Monsters/Companions/DemonMagusPlayerSummoned", (byte)Gem(Keeper).At(level)!.Combat!.MinionLevel)!.LevelStats!;
        double own = stats.MinionDamage;
        var skill = HitsOf(WithMinion(Keeper, level, "GaleStrikePlayer"), 10);
        Assert.NotEmpty(skill);
        double share = (10_000 + Gem("GaleStrikePlayer").At(1)!.Combat!.Hits![0].Multiplier) / 10_000.0;
        Assert.InRange(skill[0], own * share * 1.2 * 0.95 - 1, own * share * 1.2 * 1.05 + 1);
        // 20 % for each skill socketed, one that it cannot use too.
        Assert.InRange(HitsOf(WithMinion(Keeper, level, "GaleStrikePlayer", "SparkPlayer"), 6)[0] / (double)skill[0], 1.4 / 1.2 * 0.95, 1.4 / 1.2 * 1.05);

        // The player's own attack damage is not in it, what he gives his minions is.
        Assert.Equal(skill[0], HitsOf(WithMinion(Keeper, level, "GaleStrikePlayer", stats: ("attack_damage_+%", 300)), 6)[0]);
        Assert.InRange(HitsOf(WithMinion(Keeper, level, "GaleStrikePlayer", stats: ("minion_damage_+%", 100)), 6)[0] / (double)skill[0], 1.9, 2.05);
    }

    [Theory]
    [Trait("Confirms", "ChayulaClonePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_Keeper_attacks_for_no_mana(int level)
    {
        if (!Ready) return;
        var s = WithMinion(Keeper, level, "GaleStrikePlayer", stats: ("mana_regeneration_rate_+%", -100_000));
        s.CombatRules = true;                                                // without them the regeneration goes on
        s.Arrange("mana", 6, "off");
        WornStats.Set(s, "_playerMana", 0);
        Assert.NotEmpty(HitsOf(s, 6));
        Assert.Equal(0, s.PlayerMana);
    }
}
