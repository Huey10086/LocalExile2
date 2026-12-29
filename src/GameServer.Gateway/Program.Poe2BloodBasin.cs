using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

partial class Program
{
    /// <summary>The Sanguar Acolyte of the Blood Basin (<see cref="Poe2BloodBasin"/>), kept back at the room's marker until it is used.</summary>
    internal static IEnumerable<Poe2Monster> Poe2BasinAcolyte(IReadOnlyList<Poe2Areas.PlacedObject> objects, byte level, Random random, List<string> notes)
    {
        if (!Poe2BloodBasin.Enabled) yield break;
        foreach (var at in objects.Where(o => string.Equals(o.Type, Poe2BloodBasin.Spawn, StringComparison.OrdinalIgnoreCase)))
            foreach (var made in Poe2Monsters.InArea([at with { Type = Poe2BloodBasin.Acolyte }], Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes))
                yield return (Poe2MonsterMods.Value.Affixes.Count == 0 ? made
                    : Poe2MonsterRarity.With(made, Poe2MonsterRarity.Roll(Poe2MonsterMods.Value, made.VarietyId, made.Level, MonsterRarity.Rare, random))) with { Dormant = true };
    }
}
