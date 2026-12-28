using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Manifold Master (node 50042): "Gain a Third Weapon Set / 20% reduced Attribute Requirements for Weapons".</summary>
public class ThirdWeaponSetPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    const int Manifold = 50042;

    static Poe2Items.ItemType Held(InstanceSessionPoe2 s) => (Poe2Items.ItemType)typeof(InstanceSessionPoe2)
        .GetProperty("MainHand", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;

    static byte[] Swap(byte set) => [0, 0xfe, 0, set];

    static InstanceSessionPoe2 With(bool taken, int level = 90, params SavedItem[] items) => PresetWorldPoe2.WithTree(CharacterClass.Duelist,
        taken ? [Poe2Passives.EncodeAscendancy(1), Manifold] : [Poe2Passives.EncodeAscendancy(1)], level, items: items);

    static SavedItem In(byte row, string type) => new(row + 1u, 0, 0, PresetWorldPoe2.Items[type].Hash, 1);

    [Fact]
    public void A_third_set_can_be_filled_and_held()
    {
        if (!Ready) return;
        string mace = PlayerStatBenchPoe2.BaseOf(5), bow = PlayerStatBenchPoe2.BaseOf(6);
        SavedItem[] items = [In(Poe2Equipment.Weapon1Row, mace), In(Poe2Equipment.Weapon3Row, bow)];
        var without = With(false, items: items);
        without.Handle(Swap(2), 0.1);
        Assert.Equal(0, without.WeaponSet);

        var s = With(true, items: items);
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        var sent = s.Handle(Swap(2), 0.1).ToList();
        Assert.Equal(2, s.WeaponSet);
        Assert.Equal(InstanceEquipmentPoe2.ActiveWeaponSet(s.PlayerId, 2), sent[0]);
        Assert.Equal(PresetWorldPoe2.Items[bow].Hash, Held(s).Hash);
        Assert.Equal((byte)0x42, s.PlayerSkills.Single(k => k.Id == Poe2StartingSkills.WeaponAttackId).Source);
        // The hands of all three sets go to the client, and a stat list for each.
        Assert.Equal(new[] { 0, 0x40, 0x41, 0x42 }, sent.Where(m => m[0] == 0x01 && m[1] == 0xd3 && m.Length > 60).Select(m => (int)m[13]).Distinct().Order());
        s.Handle(Swap(0), 0.2);
        Assert.Equal(PresetWorldPoe2.Items[mace].Hash, Held(s).Hash);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Weapons_need_a_fifth_less_of_the_attributes(int level)
    {
        if (!Ready) return;
        // The most the character has of strength decides: a mace that asks for 100 % of 1.25 times it is worn with the passive only.
        double Share(bool taken)
        {
            var s = With(taken, level);
            var stats = (Dictionary<string, int>)WornStats.Call(s, "PlayerStatBag")!;
            return 1 + stats.GetValueOrDefault("global_weapon_attribute_requirements_+%") / 100.0;
        }
        Assert.Equal((1.0, 0.8), (Share(false), Share(true)));
        // By the check itself: some weapon is refused without the passive and allowed with it; armour is not made easier.
        HashSet<string> Worn(bool taken, bool weapons)
        {
            var s = With(taken, level);
            s.BonusPlayerStats["base_strength"] = 40;
            var stats = WornStats.Call(s, "PlayerStatBag");
            byte row = weapons ? Poe2Equipment.Weapon1Row : Poe2Equipment.BodyArmourRow;
            return [.. PresetWorldPoe2.Items.Values.Where(t => Poe2Equipment.Fits(t, row))
                .Where(t => (bool)WornStats.Call(s, "MeetsRequirements", Poe2Items.Create(t), t, stats, row)!).Select(t => t.Id)];
        }
        Assert.True(Worn(true, true).IsProperSupersetOf(Worn(false, true)));
        Assert.Equal(Worn(false, false).Count, Worn(true, false).Count);
    }
}
