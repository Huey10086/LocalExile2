using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The Riverbank's two Large Chests (1.0), at the named points of its tutorial1* and tutorial2* rooms. Their Chests rows
/// have no drops; the contents are what the client's tutorials wait for (Agents/docs/poe2-1.0.md): FirstOffhandTutorial an
/// item of the class's Characters StartingWeapon, FirstSkillGemTutorial its StartSkillGem.
/// </summary>
public static class Poe2TutorialChests
{
    public const string Offhand = "Metadata/Chests/GallowsTutorialChest1", SkillGem = "Metadata/Chests/GallowsTutorialChest2";

    /// <summary>Server-side names among the character's quest flags (as <see cref="Poe2WoundedMan.WeaponOwed"/>; no
    /// QuestFlags rows): the chest's item was picked up. Until then the chest is closed again for a player who comes back.</summary>
    public const string OffhandTaken = "TutorialChest1Taken", SkillGemTaken = "TutorialChest2Taken";

    /// <summary>Characters StartingWeapon (+0x254, build 27491293) by class row. The Sorceress (7), the Mercenary (9) and the
    /// Monk (10) have none, and the client does not run the tutorial for them.</summary>
    public static readonly IReadOnlyDictionary<int, string> OffhandItems = new Dictionary<int, string>
    {
        [0] = "Metadata/Items/Weapons/OneHandWeapons/OneHandAxes/FourOneHandAxe1",
        [1] = "Metadata/Items/Weapons/OneHandWeapons/Sceptres/FourSceptre1",
        [2] = "Metadata/Items/Quivers/FourQuiver1",
        [3] = "Metadata/Items/Weapons/OneHandWeapons/OneHandSwords/FourOneHandSword1",
        [4] = "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1",
        [5] = "Metadata/Items/Armours/Shields/FourShieldStrInt1",
        [6] = "Metadata/Items/Armours/Shields/FourShieldStr1",
        [8] = "Metadata/Items/Armours/Shields/FourShieldDex1",
        [11] = "Metadata/Items/Weapons/TwoHandWeapons/Talismans/Talisman1",
    };

    /// <summary>The chest of a named point for a class, or null when the point is none or what it holds for the class is
    /// not known. <paramref name="startingGem"/> is the item type of the class's first gem.</summary>
    public static ChestObjectPoe2? Of(Poe2Chests.Table table, string point, int x, int y, float rotation, int classRow, string? startingGem,
        IReadOnlySet<string> flags)
    {
        var (item, taken) = point switch
        {
            Offhand => (OffhandItems.GetValueOrDefault(classRow), OffhandTaken),
            SkillGem => (startingGem, SkillGemTaken),
            _ => (null, ""),
        };
        if (item is null || !table.Types.TryGetValue(point, out var type) || !Poe2Chests.Writable(type)) return null;
        var chest = Poe2Chests.Of(type, x, y, rotation) with { QuestDrop = item, NoLoot = true, TakenFlag = taken };
        return flags.Contains(taken) ? chest.Open() : chest;
    }
}
