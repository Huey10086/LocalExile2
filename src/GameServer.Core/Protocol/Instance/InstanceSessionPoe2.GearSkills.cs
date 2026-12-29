using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The worn items' "+N to Level of all ... Skills" and "more Spell Damage" (the wands', foci's and staves' own mods). The levels and
/// the cast speed go into the skills' records elsewhere (EquippedLevel, SkillPlayerStats).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Each a "more" multiplier of its own.
    private static readonly string[] MoreSpellDamageStats =
        ["wand_mod_all_spell_damage_+%_final", "foci_mod_all_spell_damage_+%_final", "staff_mod_all_spell_damage_+%_final"];

    private const string GemLevelStat = "_skill_gem_level_+";

    /// <summary>Whether a "+N to Level of all … Skills" stat counts for a skill of these ActiveSkillTypes. False for a stat
    /// whose skills are not known by their types.</summary>
    public static bool RaisesLevelOf(string stat, Func<string, bool> isType)
    {
        if (!stat.EndsWith(GemLevelStat, StringComparison.Ordinal)) return false;
        string kind = stat[..^GemLevelStat.Length];
        if (kind.EndsWith("_spell", StringComparison.Ordinal)) return isType("Spell") && Kind(kind[..^"_spell".Length], elementOnly: true);
        return Kind(kind, elementOnly: false);

        bool Kind(string name, bool elementOnly) => name switch
        {
            "fire" => isType("Fire"), "cold" => isType("Cold"), "lightning" => isType("Lightning"), "chaos" => isType("Chaos"),
            "physical" => isType("Physical"),
            "elemental" => isType("Fire") || isType("Cold") || isType("Lightning"),
            _ when elementOnly => false,
            "curse" => isType("Curse"), "totem" => isType("Totem"), "nova" => isType("Nova"),
            "herald" => isType("Herald"), "warcry" => isType("Warcry"), "plant" => isType("Plant"),
            "all" => true, "spell" => isType("Spell"), "attack" => isType("Attack"), "melee" => isType("Melee"),
            "projectile" => isType("Projectile"), "minion" => isType("Minion"), "mark" => isType("Mark"), "trap" => isType("ThrowsTrap"),
            _ => false,
        };
    }

    private const string SwordLevelStat = "sword" + GemLevelStat;

    private static bool RaisesLevelByType(string stat, Poe2Gems.Gem gem) => RaisesLevelOf(stat, type => gem.Effect.Is(type) || gem.Is(type));

    // The worn items' "+N to Level of all … Skills" with their client keys. The client adds these to the level it shows for
    // a gem itself ("+1 Level from Global Modifiers"), from the player's Stats: the gem item keeps its own level.
    private IEnumerable<(string Id, uint Key, int Value)> WornGemLevels()
    {
        var stats = Poe2GemLevelStats.Of(_gemTable.ClientTables);
        foreach (byte row in ActiveRows)
        {
            if (Equipment[row].Items.FirstOrDefault() is not { } worn
                || _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is not { } type) continue;
            foreach (var (id, value) in Poe2ItemProperties.Stats(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash))
                if (stats.Key(id) is not 0 and var key) yield return (id, key, value);
        }
    }

    // For the sheet: the worn items' gem levels, and a 0 for each such stat in the player's Stats, so that one nothing gives
    // any more goes out as 0 (a passive's or another item's still adds to it).
    private IEnumerable<(string Id, uint Key, int Value)> GemLevelModifiers()
    {
        foreach (var worn in WornGemLevels()) yield return worn;
        var stats = Poe2GemLevelStats.Of(_gemTable.ClientTables);
        foreach (var (key, _) in _player.Stats ?? [])
            if (stats.IsKey(key)) yield return ("", key, 0);
    }
}
