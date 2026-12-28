using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The level of a skill that a weapon base grants (ItemInherentSkills has none; docs: poe2-gem-mechanics.md "Skills granted by bases").
/// The item's gem has the highest level, up to 20, whose required level the item level reaches (<see cref="GrantedGemLevel"/>). That it is the
/// item level: web (poe2wiki.net/wiki/Granted_skills). That it is the highest one reached: inferred; the client has that rule for passives'
/// skills (0x14290bbe0), and the level on the card of each of the 81 uniques with a skill of their own is that of the unique's level.
/// The wearer uses the highest level up to it whose requirements he meets (client 0x14210c880, 0x142ad6280), else the lowest.
/// The added levels of gear and passives come on top.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The level of the skill's gem on an item of the base. No item has an item level under its base's drop level: one from a
    /// source or a save without a level counts as that (ours).</summary>
    internal static int BaseSkillGemLevel(Item item, Poe2Items.ItemType type) => GrantedGemLevel(Math.Max(item.ItemLevel, type.DropLevel));

    private readonly Dictionary<(uint Gem, int Level), int> _usableLevels = [];
    private HashSet<byte>? _usableOf;

    // The level at which the wearer uses a gem that an item grants. Kept as long as the worn items' requirements are (UnmetRows).
    private int UsableLevel(Poe2Gems.Gem gem, int level)
    {
        var unmet = UnmetRows();
        if (!ReferenceEquals(_usableOf, unmet)) { _usableLevels.Clear(); _usableOf = unmet; }
        if (_usableLevels.TryGetValue((gem.Hash, level), out int known)) return known;
        _usableLevels[(gem.Hash, level)] = level;     // the stats below may ask again
        int usable = level;
        while (usable > 1 && !MeetsGemRequirements(gem, usable)) usable--;
        if (usable == level) return level;
        // What the stats took from the skill (a sceptre's aura) was that of the whole level.
        (_combatStats, _passiveStatBag, _sheet) = (null, default, null);
        return _usableLevels[(gem.Hash, level)] = usable;
    }

    private bool _levellingWeapon;

    // The main hand's type with its own skill at the level it has now: every reader takes the first of its levels.
    private Poe2Items.ItemType? WithSkillLevel(Poe2Items.ItemType? type)
    {
        if (type?.Grants is not { Levels.Length: > 1 } grants || MainHandInventory.Items.FirstOrDefault()?.Item is not { } item) return type;
        int level = BaseSkillGemLevel(item, type);
        if (BaseSkillGem(grants.Id) is { } gem)
        {
            level = UsableLevel(gem, level);
            // The stats of the added levels ask for the main hand themselves.
            if (!_levellingWeapon)
            {
                _levellingWeapon = true;
                try
                {
                    bool fresh = _gemLevelStats is null;
                    int with = EquippedLevel(gem, level);
                    if (fresh && with != level) (_combatStats, _passiveStatBag, _sheet) = (null, default, null);
                    level = with;
                }
                finally { _levellingWeapon = false; }
            }
        }
        var row = grants.Levels.LastOrDefault(l => l[0] <= level) ?? grants.Levels[0];
        return row == grants.Levels[0] ? type : type with { Grants = grants with { Levels = [row] } };
    }

    private Dictionary<string, Poe2Gems.Gem>? _gemsByEffect;

    private Poe2Gems.Gem? BaseSkillGem(string effect) =>
        (_gemsByEffect ??= _gemTable.Gems.Where(g => g.Kind != Poe2Gems.SupportKind).DistinctBy(g => g.Effect.Id).ToDictionary(g => g.Effect.Id)).GetValueOrDefault(effect);

    /// <summary>The level of the main hand's own skill now, 0 without one.</summary>
    public int WeaponSkillLevel { get { lock (_lock) return MainHand?.Grants is { Levels: [var first, ..] } ? first[0] : 0; } }

    // The record of the main hand's own skill as it is now, with the weapon's modifiers in its damage; null when another skill has its id.
    // With supports in the skill (Poe2GrantedSkillItems) the record is a gem's with them, which has the weapon's own spell values as before.
    private GrantedSkillPoe2? WeaponSkillRecord(InstanceGemsPoe2.Hand hand) =>
        PlainWeaponSkill() is not { } plain ? null
            : SupportsOf(byte.MaxValue) is { Count: > 0 } supports && GemOf(Poe2StartingSkills.WeaponGrantedSkillId) is { } g
                && InstanceGemsPoe2.Skill(g.Gem, g.Level, 0, hand, supports, playerRecoveryPercent: PlayerCooldownRecovery(), playerStats: SkillPlayerStats()) is { } made
            ? made with { Id = plain.Id, Source = plain.Source, Spell = plain.Spell } : plain;

    private GrantedSkillPoe2? PlainWeaponSkill() =>
        ReflectionGem is null && ThrowGem is null && MainHandInventory.Items.FirstOrDefault() is { } weapon
            && Poe2StartingSkills.Granted(MainHand, _gemTable, _weaponSet) is { } record
            ? record with { Spell = record.Spell is { } spell ? Poe2Currency.WithWeaponMods(spell, weapon.Item, _modTable) : null } : null;
}
