using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Deatheater's corpses and what they give (InstanceSessionPoe2.Deatheater.cs), asked for as entering Stealth does.</summary>
public class DeatheaterPoe2Tests
{
    // 1 % of life and mana for each corpse within 5 metres, at most 15; those farther away stay.
    [Theory]
    [InlineData(1, 6, true)]
    [InlineData(20, 6, true)]
    [InlineData(1, 20, true)]
    [InlineData(20, 20, true)]
    [InlineData(1, 6, false)]
    public void Each_corpse_near_gives_a_hundredth_of_life_and_mana(int level, int near, bool with)
    {
        if (!Ready) return;
        const double cells = 10 / 10.869565217391305;
        int inside = (int)(50 * cells) - 1, outside = (int)(50 * cells) + 2;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id is "ShroudPlayer" or "StealthReservationPlayer" or "ShadowstepPlayer" or "BloodstalkerPlayer");
        List<SavedGem> gems = [new(gem.Hash, level, 0)];
        if (with) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Deatheater").Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems,
            [.. Enumerable.Range(0, near).Select(k => Still(200 + inside - k, 200, 10)), Still(200 + outside, 200, 10)]);
        for (int i = 0; i <= near; i++) _ = s.DamageMonsterQuietly(i, 10, 0.5).Count();
        int life = Number("_maximumLife"), mana = Number("_maximumMana");
        Put("_playerLife", 10);
        Put("_playerMana", 10);
        int sent = s.DeatheaterOnStealth(Slot(), 1).Count;
        int eaten = with ? Math.Min(near, 15) : 0;
        Assert.Equal((10 + life * eaten / 100, 10 + mana * eaten / 100), (Number("_playerLife"), s.PlayerMana));
        Assert.Equal(with ? eaten + 2 : 0, sent);
        var used = (HashSet<int>)SkillsEastWorldPoe2.Field(s, "_usedCorpses")!;
        Assert.Equal(eaten, used.Count);
        Assert.DoesNotContain(near, used);
        // As entering Stealth asks for it: StealthSupportsPoe2Tests.Deatheater_eats_as_the_player_enters_Stealth.
        if (with && near > 15) SupportProof.Of("Deatheater", "support_deatheater_consume_up_to_X_corpses_on_entering_stealth", "support_deatheater_corpse_search_radius",
            "support_deatheater_recover_%_maximum_life_per_corpse", "support_deatheater_recover_%_maximum_mana_per_corpse");

        int Number(string field) => Convert.ToInt32(SkillsEastWorldPoe2.Field(s, field));
        void Put(string field, int value) => typeof(InstanceSessionPoe2).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s, value);
    }
}
