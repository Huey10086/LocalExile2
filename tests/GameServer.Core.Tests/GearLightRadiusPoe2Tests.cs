using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>"{0}% increased Light Radius" on a worn ring: the client draws the light from virtual_light_radius_+%
/// (Poe2CharacterStats.LightRadius, its calculator 0x142732d90), against the same character and ring without the stat.</summary>
public class GearLightRadiusPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Items.ItemType Ring = new("Metadata/Items/Rings/FourRing1", 0x201, "Iron Ring", 0x201, 1, 1, 1, 100,
        ["Base", "LocalStats", "Mods"], ItemClass: 6, ClassName: "Ring", Tags: ["ring", "default"]);
    static readonly string[] Stats = ["base_life_gained_on_enemy_death", "light_radius_+%", "light_radius_+%_per_10_tribute", "base_tribute"];
    static readonly Poe2ModTable Mods = new([.. Stats.Select((s, i) => new Poe2ModTable.Mod(s, (ushort)(901 + i), s, Poe2ModTable.Prefix, 1, 0, [s],
        [new Poe2ModTable.ModStat(s, 1, 100)], [("default", 1)]))]);

    static InstanceSessionPoe2 Wearing(params (string Stat, int Value)[] mods)
    {
        SavedItem[] worn = [new(Poe2Equipment.Ring1Row + 1u, 0, 0, Ring.Hash, 1, Rarity: (byte)ItemRarity.Rare, RequiredLevel: 1,
            Mods: [.. mods.Select(m => new SavedMod((ushort)(901 + Array.IndexOf(Stats, m.Stat)), [m.Value]))])];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100),
            random: new Random(1), itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Ring.Id] = Ring }, mods: Mods, items: worn, startingFlasks: false);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static int Light(InstanceSessionPoe2 session) => session.Sheet.Stats.Where(s => s.Key == Poe2CharacterStats.LightRadius).Sum(s => s.Value);

    [Fact]
    public void A_worn_rings_light_radius_reaches_the_client()
    {
        Assert.Equal(0, Light(Wearing((Stats[0], 15))));
        Assert.Equal(15, Light(Wearing((Stats[1], 15))));
        Assert.Equal(15 + 3 * 2, Light(Wearing((Stats[1], 15), (Stats[2], 2), (Stats[3], 39))));   // whole tens of tribute
    }

    [Fact]
    public void Taking_the_ring_off_sends_the_light_radius_as_zero()
    {
        var session = Wearing((Stats[1], 15));
        uint id = session.Worn[Poe2Equipment.Ring1Row].Single().Id;
        var sent = session.Handle(Convert.FromHexString("003900" + (Poe2Equipment.Ring1Row + 1u).ToString("X8") + id.ToString("X8") + "00000000FF0000"), 0);
        Assert.Empty(session.Worn[Poe2Equipment.Ring1Row]);
        Assert.Equal(0, Light(session));
        Assert.Contains(sent, m => m.Length > 14 && m[0] == 0x01 && m[1] == 0xd3
            && GearSpiritPoe2Tests.StatsOf(m).TryGetValue(Poe2CharacterStats.LightRadius, out int value) && value == 0);
    }
}
