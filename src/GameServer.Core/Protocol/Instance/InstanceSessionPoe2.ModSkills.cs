using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The skills that the modifiers of worn items grant (<see cref="Poe2ModSkills"/>): used as a gem's, with the supports in the
/// item's own sockets. A modifier can come or go while the item is worn (a craft), and the skill with it.</summary>
public sealed partial class InstanceSessionPoe2
{
    // The inventory codes of the client's composer (0x14229e9b0, build 27491293; 0x1422b8440, build 27643583) for the equipment rows.
    private static int ItemSkillCode(byte row) => row switch
    {
        Poe2Equipment.BodyArmourRow => 0xa, Poe2Equipment.Weapon1Row => 3, Poe2Equipment.Offhand1Row => 4, Poe2Equipment.HelmRow => 9,
        Poe2Equipment.AmuletRow => 0xd, Poe2Equipment.Ring1Row => 0xe, Poe2Equipment.Ring2Row => 0xf, Poe2Equipment.GlovesRow => 0xb,
        Poe2Equipment.BootsRow => 0xc, Poe2Equipment.BeltRow => 0x11, Poe2Equipment.Weapon2Row => 5, Poe2Equipment.Offhand2Row => 6,
        Poe2Equipment.Weapon3Row => 7, Poe2Equipment.Offhand3Row => 8, Poe2Equipment.Ring3Row => 0x10, _ => 0,
    };

    /// <summary>The Actor skill id of the skill nested in a worn item, as the client composes it from the item's place (0x1422d213b):
    /// class 100, the inventory's code &lt;&lt; 22, the number of the nested skill &lt;&lt; 16. The skill panel looks the skill up by it.
    /// <paramref name="place"/>: the equipment row, and the number above its four bits (an item's first skill has just its row).</summary>
    internal static uint ModSkillId(byte place) => 0x80000000 | (uint)ItemSkillCode(RowOf(place)) << 22 | (uint)(place >> 4) << 16;

    // The rows that do not fit in four bits, and the numbers that stand for them, which are no equipment rows.
    internal static readonly (byte Row, byte Place)[] FarRows = [(Poe2Equipment.Weapon3Row, 11), (Poe2Equipment.Ring3Row, 12), (Poe2Equipment.Offhand3Row, 13)];

    private static byte PlaceOf(byte row) => FarRows.FirstOrDefault(f => f.Row == row) is { Place: > 0 } far ? far.Place : row;

    // The row of each of the sixteen numbers. Every tick asks for it hundreds of times, so it is not searched for.
    private static readonly byte[] RowsOfPlaces = [.. Enumerable.Range(0, 16).Select(place => FarRows.FirstOrDefault(f => f.Place == place) is { Row: > 0 } far ? far.Row : (byte)place)];

    internal static byte RowOf(byte place) => RowsOfPlaces[place & 0xf];

    /// <summary>How many skills one item can carry: what fits a slot number under 128 (ours). No unique has more than three.</summary>
    internal const int MaximumItemSkills = 4;

    private static readonly byte[] ModSkillRows = [.. Poe2Equipment.Rows.Where(row => ItemSkillCode(row) != 0)];

    internal static readonly byte[] ModSkillPlaces = [.. from number in Enumerable.Range(0, MaximumItemSkills) from row in ModSkillRows select (byte)(number << 4 | PlaceOf(row))];

    // The first place of each skill id.
    private static readonly Dictionary<uint, byte> PlacesOfModSkills = ModSkillPlaces.GroupBy(ModSkillId).ToDictionary(g => g.Key, g => g.First());

    // The place of an item's skill, null for any other skill.
    internal static byte? ModSkillRow(uint skillId) => PlacesOfModSkills.TryGetValue(skillId, out byte place) ? place : null;

    // The second skill of an item's persistent one, as a gem's (InstanceGemsPoe2.FurtherSkillId): bit 12 is free in the item's id too.
    private static bool IsFurtherOfItem(uint skillId) => (skillId & FurtherSkill) != 0 && ModSkillRow(skillId & ~FurtherSkill) is not null;

    // The number of its supports' slot (SupportsOf), after every gem slot. Ours.
    private const byte FirstModSkillSlot = 64;

    // The saved skill bar's number for one, clear of the gems' (SavedSkillId). Ours.
    private const uint FirstSavedModSkill = 0x200;

    /// <summary>Whether the server plays a skill that an item grants: it has a behaviour of its own, or the spells' model places its damage.
    /// Of those that stay switched on a persistent minion and a buff or an aura, of those that need a skill in their own socket <see cref="ItemMetas"/>; none that
    /// triggers itself. Of the attacks those of <see cref="ArmourAttacks"/> and <see cref="ItemAttacks"/>. What
    /// <see cref="ItemSkillWithheld"/> names plays when <c>Game_POE2_UNTRIED</c> opens it, whatever plays it.</summary>
    internal static bool PlaysGranted(Poe2Gems.Gem gem) =>
        !gem.Is("Triggered") && !ItemSkillWithheld(gem.Effect.Id) && !HangRefused(gem.Effect.Id, UntriedDefault, Poe2FurtherSetStats.Enabled) && !(UntriedSkills.Contains(gem.Effect.Id) && !UntriedDefault.Contains(gem.Effect.Id))
        && (gem.Is("Persistent") ? Poe2SkillKinds.Of(gem.Effect.Id) is { Kind: Poe2SkillKinds.Kind.PersistentMinion, Variety: not null } or { Kind: Poe2SkillKinds.Kind.Persistent } && (!gem.Is("Meta") || ItemMetas.Contains(gem.Effect.Id) || gem.Effect.Id == EnduringLegacyEffect) : Skills.Find(gem.Effect.ActiveSkill) is not null || Skills.Find(gem.Effect.Id) is not null || GemCoveragePoe2.PlaysAsSpell(gem, gem.Levels[0].GemLevel)
            || (gem.Effect.Id == Holyflame && gem.Is("Link"))
            || ItemAttacks.Contains(gem.Effect.Id) || ArmourAttacks.Contains(gem.Effect.Id));

    private Item WithInherentSkill(Item item) => Poe2ModSkills.Current.Nest(Poe2Uniques.WithReflection(item, _itemTypes, _gemTable), _itemTypes);

    // The gem nested at the place, while the item counts: worn in the set in use, identified, its requirements met.
    private (Poe2Gems.Gem Gem, int Level, Item Nested)? ModSkillOf(byte place)
    {
        byte row = RowOf(place);
        if (Poe2Equipment.SetOf(row) is byte set && set != _weaponSet || row == Poe2Equipment.Ring3Row && Equipment[row].Items.Count > 0 && !ThirdRing) return null;
        if (Equipment[row].Items.FirstOrDefault()?.Item is not { Identified: true } item || Poe2Uniques.IsReflectionWeapon(item)) return null;
        var nested = item.InherentSkills.ElementAtOrDefault(place >> 4);
        // Before the first support is inserted the Mods payload already carries
        // the sceptre's gem via SentSkills. Use its actual off-hand item slot,
        // exactly as when SocketInherentSupport materialises the same gem.
        bool fromBase = nested is null || Poe2GrantedSkillItems.Current?.IsBaseSkill(item, nested) == true;
        // Materialising supports must not also grant the main-hand weapon skill as a modifier skill.
        // Only the off-hand sceptre uses a modifier slot to host its base skill.
        if (fromBase)
        {
            if (place != row || row != Poe2Equipment.OffRow(_weaponSet) || !Poe2Equipment.IsSceptre(WornType(row))
                || Poe2GrantedSkillItems.Current?.For(item) is not { } granted) return null;
            // The item level sets both the base skill level and which saved sockets are open.
            if (nested is null) nested = granted;
            else if (nested.GemExperience != granted.GemExperience)
                nested = nested with { GemExperience = granted.GemExperience };
        }
        if (nested is null || UnmetRows().Contains(row) || _gemTable.FindHash(nested.TypeHash) is not { } gem) return null;
        if (fromBase && (!PlaysGranted(gem) || Poe2SkillKinds.Of(gem.Effect.Id)?.Kind is not
            (Poe2SkillKinds.Kind.PersistentMinion or Poe2SkillKinds.Kind.Persistent))) return null;
        return (gem, EquippedLevel(gem, UsableLevel(gem, gem.ItemLevel(nested.GemExperience))), nested);
    }

    private (Poe2Gems.Gem Gem, int Level, byte Slot)? ModSkillGem(uint skillId) =>
        ModSkillRow(skillId) is byte row && ModSkillOf(row) is { } own ? (own.Gem, own.Level, (byte)(FirstModSkillSlot + row)) : null;

    // Their slots among the persistent skills'.
    private static readonly byte[] ModSkillSlots = [.. ModSkillPlaces.Select(place => (byte)(FirstModSkillSlot + place))];

    private (Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat, Poe2SkillKinds.Info Info)? ModSkillKind(uint skillId) =>
        ModSkillGem(skillId) is { } own && Poe2SkillKinds.Of(own.Gem.Effect.Id) is { Kind: Poe2SkillKinds.Kind.PersistentMinion or Poe2SkillKinds.Kind.Persistent } info
        && InstanceGemsPoe2.SupportedCombat(own.Gem, own.Level, SupportsOf(own.Slot), SkillPlayerStats()) is { } combat ? (own.Gem, own.Level, combat, info) : null;

    private GrantedSkillPoe2? ModSkillRecord(uint skillId, InstanceGemsPoe2.Hand hand) =>
        ModSkillGem(skillId) is { } own && InstanceGemsPoe2.Skill(own.Gem, own.Level, 0, hand, SupportsOf(own.Slot), playerRecoveryPercent: PlayerCooldownRecovery(),
            playerStats: SkillPlayerStats()) is { } skill ? skill with { Id = skillId } : null;

    private IEnumerable<GrantedSkillPoe2> ModSkillGrants(InstanceGemsPoe2.Hand hand)
    {
        foreach (byte place in ModSkillPlaces)
            if (ModSkillRecord(ModSkillId(place), hand) is { } skill) yield return skill;
        if (PassiveLog is null) yield break;
        foreach (byte row in ModSkillRows)
            if (Equipment[row].Items.FirstOrDefault()?.Item is { Identified: true } item && !Poe2Uniques.IsReflectionWeapon(item))
                foreach (var grant in item.Mods.Select(m => Poe2ModSkills.Current.Of(m.Hash)).OfType<Poe2ModSkills.Grant>())
                    if (!ItemSkills.All.Any(k => k.Effect == grant.Effect) && !item.InherentSkills.Any(s => s.TypeHash == grant.Gem))
                        PassiveLog($"{grant.Mod} grants {grant.Row?.Name ?? grant.Effect}, "
                            + (grant.Plays ? "a further skill of its item (Game_POE2_SEVERAL_ITEM_SKILLS=0): refused" : "which the server has no code for: refused"));
    }

    // What the worn items grant (EquippedHands: a change of it alone is a change of the hands).
    private int ModSkillsHeld()
    {
        var held = new List<ulong>();
        foreach (byte place in ModSkillPlaces)
            if (ModSkillOf(place) is { } own)
            {
                held.AddRange([place, (ulong)own.Gem.Row, (ulong)own.Level]);
                foreach (var socket in own.Nested.Sockets) held.AddRange([socket.Gem?.TypeHash ?? 0, (ulong)(socket.Gem?.GemExperience ?? 0), socket.Gem?.Quality ?? 0]);
            }
        return ServerRandom.Seed([.. held]);
    }
}
