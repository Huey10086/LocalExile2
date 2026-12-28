using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>"+{0} to Stun Threshold" on a worn belt, against the same character and belt without the stat
/// (Poe2PassiveStats.StunThreshold, the client's 0x1427dfb10).</summary>
public class GearStunThresholdPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Items.ItemType Belt = new("Metadata/Items/Belts/FourBelt1", 0x202, "Rawhide Belt", 0x202, 2, 1, 1, 100,
        ["Base", "LocalStats", "Mods"], ItemClass: 21, ClassName: "Belt", Tags: ["belt", "default"]);
    const string None = "light_radius_+%", Percent = "stun_threshold_+%";
    static readonly string[] Stats = [None, "stun_threshold_+", "stun_and_ailment_threshold_+", Percent];
    static readonly Poe2ModTable Mods = new([.. Stats.Select((s, i) => new Poe2ModTable.Mod(s, (ushort)(901 + i), s, Poe2ModTable.Prefix, 1, 0, [s],
        [new Poe2ModTable.ModStat(s, 1, 100)], [("default", 1)]))]);

    static double Threshold(params (string Stat, int Value)[] mods)
    {
        SavedItem[] worn = [new(Poe2Equipment.BeltRow + 1u, 0, 0, Belt.Hash, 1, Rarity: (byte)ItemRarity.Rare, RequiredLevel: 1,
            Mods: [.. mods.Select(m => new SavedMod((ushort)(901 + Array.IndexOf(Stats, m.Stat)), [m.Value]))])];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100),
            random: new Random(1), itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Belt.Id] = Belt }, mods: Mods, items: worn, startingFlasks: false);
        session.Handle(AreaGenerated, 0);
        return session.PlayerStunThreshold(0);
    }

    [Theory]
    [InlineData("stun_threshold_+")]
    [InlineData("stun_and_ailment_threshold_+")]
    public void A_worn_belts_flat_threshold_is_added_before_the_increases(string stat)
    {
        double plain = Threshold((None, 40));
        Assert.True(plain > 1);
        Assert.Equal(plain + 40, Threshold((stat, 40)), 6);
        Assert.Equal((plain + 40) * 1.5, Threshold((stat, 40), (Percent, 50)), 6);
    }
}
