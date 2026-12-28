using System.Text.Json;

namespace GameServer.Core.Tests;

/// <summary>
/// A whole character as one file (Data/Presets): class, level, ascendancy, passive nodes,
/// skill gems with their supports, worn items with their mods, quest flags and the skill bar, by the Ids of the client's
/// tables. scripts/re/poe2/pob_import.py writes one from a Path of Building build; SceneSetupPoe2
/// applies it. What the importer could not map is in the file's "unmapped" list.
/// </summary>
internal sealed record Poe2BuildPreset(string Name, string Class, int Level, string? Ascendancy = null,
    IReadOnlyList<Poe2BuildPreset.PresetNode>? Nodes = null, IReadOnlyList<Poe2BuildPreset.PresetSkill>? Skills = null,
    IReadOnlyList<Poe2BuildPreset.PresetItem>? Items = null, IReadOnlyList<string>? QuestFlags = null,
    IReadOnlyDictionary<string, string>? Bar = null)
{
    /// <param name="Attribute">An attribute node's choice: str, dex or int.</param>
    /// <param name="Choice">Another node's chosen option, by its own node id.</param>
    /// <param name="WeaponSet">1 or 2: allocated with that weapon set's points and only with it in hand; 0: always.</param>
    public sealed record PresetNode(int Id, string? Name = null, string? Attribute = null, int Choice = 0, int WeaponSet = 0);

    /// <summary><see cref="PresetSkill.GrantedBy"/> of the attack the weapon has by itself, as Path of Building names it.</summary>
    public const string WeaponAttack = "Default Attack";

    /// <summary>How <see cref="PresetSkill.GrantedBy"/> begins for a skill that a passive node grants: "Tree:" and the node.</summary>
    public const string PassiveNode = "Tree:";

    /// <summary>A skill gem and what is socketed in it: the first gem is the skill.</summary>
    /// <param name="WeaponSets">The weapon sets it is used with (1, 2, 3: the client's boxes of the skill); null: any.</param>
    public sealed record PresetSkill(IReadOnlyList<PresetGem> Gems, string? GrantedBy = null, IReadOnlyList<int>? WeaponSets = null);

    /// <summary>How <see cref="PresetItem.Slot"/> begins for a jewel in the tree: "jewel:" and the socket's node.</summary>
    public const string JewelSlot = "jewel:";

    /// <param name="Gem">The gem's BaseItemTypes Id (gems.json).</param>
    public sealed record PresetGem(string Name, string? Gem = null, int Level = 1, int Quality = 0);

    /// <param name="Slot">weapon1, offhand1, weapon2, offhand2, helmet, body, gloves, boots, amulet, ring1, ring2, belt, flask1, flask2, charm1-3,
    /// jewel:&lt;node&gt;.</param>
    /// <param name="QualityType">A catalyst's quality on a ring or amulet: its hash in crafting.json; 0: the plain one.</param>
    public sealed record PresetItem(string Slot, string Base, string Rarity = "normal", string? Name = null, int ItemLevel = 1,
        int Quality = 0, bool Corrupted = false, IReadOnlyList<PresetMod>? Mods = null, IReadOnlyList<PresetSocket>? Sockets = null,
        ushort QualityType = 0);

    /// <param name="Section">implicit, explicit or enchant (a corruption's).</param>
    public sealed record PresetMod(string Section, string Id, ushort Hash, IReadOnlyList<int> Values, bool Fractured = false, string? Text = null);

    public sealed record PresetSocket(string Base, string? Name = null);

    static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The preset of a file's text; throws <see cref="JsonException"/> with what is wrong.</summary>
    public static Poe2BuildPreset Parse(string json)
    {
        var preset = JsonSerializer.Deserialize<Poe2BuildPreset>(json, Options);
        return preset is { Name: not null, Class: not null, Level: > 0 } ? preset : throw new JsonException("a preset names its name, class and level");
    }
}