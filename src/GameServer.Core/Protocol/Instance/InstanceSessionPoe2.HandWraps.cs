using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Gloves worn as Fists of Stone (<see cref="Poe2HandWraps"/>) while Way of the Stonefist is allocated. The equipment row
/// holds the transformed item; the cursor, a stash and the save get the gloves (<see cref="Item.Original"/>).</summary>
public sealed partial class InstanceSessionPoe2
{
    // Brings the worn gloves in line with the passive and the level; the inventory's change for the client, or null.
    private byte[]? WrapGloves()
    {
        var row = Equipment[Poe2Equipment.GlovesRow];
        if (row.Items.FirstOrDefault() is not { } worn || _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is not { } type) return null;
        bool wraps = PassiveModifiers().Any(m => m.Id == Poe2HandWraps.PassiveStat && m.Value != 0);
        var item = !wraps ? worn.Item.Original ?? worn.Item
            : worn.Item.Original is not null ? Poe2HandWraps.AtLevel(worn.Item, type, _level)
            : Poe2HandWraps.Transform(worn.Item, type, id => _itemTypesByHash.Values.FirstOrDefault(t => t.Id == id), _modTable, Poe2Uniques.Current, _level) ?? worn.Item;
        if (ReferenceEquals(item, worn.Item) || row.Replace(worn.Id, item) is not { } change) return null;
        ForgetCombatStats();
        return change;
    }
}
