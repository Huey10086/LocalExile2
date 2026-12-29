using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Manifest Weapon: "Manifest a copy of your main hand Melee Martial Weapon as an immortal Companion to fight by your side."
/// <list type="bullet">
/// <item>It is a persistent companion (InstanceSessionPoe2.Companions.cs) that holds the weapon in the player's main hand, of the classes the
/// gem names; without one it is not there, and another weapon brings another copy.</item>
/// <item>1 % increased damage per X Strength and 1 % increased attack speed per X Dexterity of the player, whole points only (0x142783050,
/// 0x142783290).</item>
/// </list>
/// Its object type has monster_gets_item_stats, which the client does not read: how the weapon's damage joins the monster's own is not known,
/// so it hits with the monster's own. Its additional attack by the weapon's type is among the companions' moves
/// (<see cref="Poe2CompanionMoves"/>); a sword's is not built.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The weapon the companion that is out was made of: its type and its look.
    private (uint Type, ushort Art)? _manifested;

    private (uint Type, ushort Art)? Manifestable(Poe2Gems.Gem gem) =>
        MainHand is { ItemClass: not null, Wieldable: int wieldable } weapon && gem.Weapons?.Contains(wieldable) == true
            ? (weapon.Hash, WornVisual(Poe2Equipment.MainRow(_weaponSet), weapon)) : null;

    // The ACT stance its everyday attack's clip is looked up in, by the weapon's WieldableClasses row.
    private static string? ManifestStance(Poe2Monster monster) => monster is { VarietyId: Poe2SkillKinds.ManifestedWeapon, Object.Held.MainWieldable: Poe2Items.TwoHandMaceWieldable } ? "TwoHandMace" : null;

    private bool OtherWeaponManifested(Poe2Gems.Gem gem) => gem.Effect.Id == Poe2SkillKinds.ManifestWeapon && Manifestable(gem) != _manifested;

    // Whether the skill can be turned on; notes the weapon for it. True for every other skill.
    private bool CanManifest(Poe2Gems.Gem gem) => gem.Effect.Id != Poe2SkillKinds.ManifestWeapon || (_manifested = Manifestable(gem)) is not null;

    private MonsterHeld? ManifestedWeapon(Poe2Gems.Gem gem) => Manifestable(gem) is { } copy && MainHand is { ItemClass: int row } weapon
        ? new([new(Poe2MonsterWeapons.MainSlot, (byte)(row + 1), copy.Art, weapon.Stance ?? Poe2MonsterWeapons.NoStance, 0)], weapon.Wieldable) : null;

    // A percent increase of the gem's per so many points of the player's attribute.
    private int PerAttribute(Minion m, string stat, Func<Poe2CharacterStats.Sheet, int> attribute) =>
        GemOf(m.SkillId)?.Gem.Effect is { Id: Poe2SkillKinds.ManifestWeapon or Poe2SkillKinds.SupportingFire, Sets: [var set, ..] } && set.Stats.GetValueOrDefault(stat) is > 0 and var points
            ? attribute(CurrentSheet()) / points : 0;
}
