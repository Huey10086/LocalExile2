using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The kills of a Vaal Siphoner (Poe2Crafting.Siphoner.cs), on what the character wears.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>S→C 0xe4 (wire 0xf1 on 1.0; class 0x143ac62c8, reader 0x142543620): u8 route, u8 count, then per entry the monsters' level
    /// (u8) and how many died (u16). The client adds them itself to each worn item with a siphoner whose level lets them count
    /// (0x1424fefa0), so an item is only sent again when it is complete.</summary>
    internal const ushort SiphonKillsId = 0xe4;

    // A monster that gives rewards died. That only worn items count is inferred: the client's loop takes the inventories with a flag
    // (+0x149) whose meaning is not read.
    private List<byte[]> SiphonsOnKill(int monster)
    {
        var sent = new List<byte[]>();
        if (_noRewards.Contains(monster) || CraftingData.Siphoner is not { } siphoner) return sent;
        int level = _monsters[monster].Level;
        bool counted = false;
        foreach (byte row in Poe2Equipment.Rows)
        {
            var worn = Equipment[row];
            if (worn.Items.FirstOrDefault() is not { Item.Siphon: { } siphon } entry || level < Poe2Crafting.SiphonMonsterLevel(siphoner, siphon.Level)) continue;
            int needed = Poe2Crafting.SiphonKills(siphoner, siphon.Level);
            counted = true;
            if (siphon.Kills + 1 < needed || _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } type)
            {
                worn.Keep(entry.Id, entry.Item with { Siphon = siphon with { Kills = (ushort)Math.Min(needed, siphon.Kills + 1) } });
                continue;
            }
            var sheet = CurrentSheet().Stats;
            var item = Poe2Crafting.CompleteSiphon(entry.Item, type, new(_modTable, _random) { Data = CraftingData });
            if (worn.Replace(entry.Id, item) is not { } change) continue;
            sent.Add(change);
            EquipmentCrafted(worn, sheet, sent);
        }
        if (!counted) return sent;
        ItemsChanged();
        return [new LoginWriter().U16(SiphonKillsId).U8(0).U8(1).U8((byte)Math.Clamp(level, 0, byte.MaxValue)).U16(1).ToArray(), .. sent];
    }
}
