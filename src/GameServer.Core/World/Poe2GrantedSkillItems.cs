using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The skills item bases grant (ItemInherentSkills: wands, staves, sceptres and the traps) as the nested item
/// the Mods component carries (<see cref="Item.InherentSkill"/>): the granted skill's gem with its support sockets, as Echo
/// of Kalandra has its Reflection. The client's price of an item reads the skill and its level from there (1.0:
/// 0x142b93a9f), and a click on the skill panel names it for a support.
/// <para>That the real server sends it for these bases is inferred (29 of the 30 skills with a price are theirs). The
/// real client showed the tooltips on 2026-12-27, no support in one yet. <c>Game_POE2_GRANTED_SKILL_ITEMS=0</c> leaves it out.
/// The card, support sockets and price use the weapon's base skill level before the wearer's requirements and bonuses.
/// Three amulets are left out: each has a list of 7 to 42
/// skills to grant one of, and the server does not choose one.</para>
/// <para>A shield's Raise Shield and a buckler's Parry too, on 1.0.1: no row of ItemInherentSkills has a shield, their implicit names the skill
/// (<see cref="Poe2Shields"/>), and the client's skill panel makes a row, with its support sockets, of a gem nested in a worn item alone. Shattering
/// Parry supports nothing an uncut gem makes, so they do take supports (inferred). Their gem has the level the skill is used with
/// (the item level's, InstanceSessionPoe2.WeaponSkillLevel.cs) and the sockets of that level. Not yet a blade that parries, nor a spear's throw.</para>
/// </summary>
public sealed class Poe2GrantedSkillItems
{
    /// <summary>Whether the Gateway sets <see cref="Current"/> (on unless env <c>Game_POE2_GRANTED_SKILL_ITEMS=0</c>).</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("Game_POE2_GRANTED_SKILL_ITEMS") != "0";

    /// <summary>The nested items in use, or null: none is sent, none takes a support and none has a price.</summary>
    public static Poe2GrantedSkillItems? Current { get; set; }

    const string PriceTable = "GoldInherentSkillPricesPerLevel";

    readonly Dictionary<uint, (Poe2Items.ItemType Type, Item[] Levels)> _byBase = [];
    readonly Dictionary<uint, (Poe2Gems.Gem Gem, Item Nested, int DropLevel)> _shields = [];
    readonly Poe2Gems _gems;
    readonly IReadOnlyDictionary<(int SkillGemsRow, int Level), int> _prices;

    /// <param name="prices">GoldInherentSkillPricesPerLevel: the Price by Skill (a SkillGems row) and Level.</param>
    public Poe2GrantedSkillItems(IReadOnlyDictionary<string, Poe2Items.ItemType> types, Poe2Gems gems,
        IReadOnlyDictionary<(int SkillGemsRow, int Level), int>? prices = null)
    {
        (_gems, _prices) = (gems, prices ?? new Dictionary<(int, int), int>());
        var byEffect = gems.Gems.GroupBy(g => g.Effect.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var type in types.Values)
        {
            if (Poe2Shields.BlockingGemOf((type.Implicits ?? []).Select(i => i.Hash)) is uint blocks && gems.FindHash(blocks) is { } block
                && types.TryGetValue(block.Id, out var own) && own.Hash == block.Hash)
                _shields.TryAdd(type.Hash, (block, new(block.Hash, own.Components, own.VisualIdentity), type.DropLevel));
            if (type is { ClassName: not "Amulet", Grants: { Levels: [[_, ..], ..] } grants } && byEffect.TryGetValue(grants.Id, out var gem)
                && types.TryGetValue(gem.Id, out var item) && item.Hash == gem.Hash)
            {
                // Keep immutable templates. Item serialization, pricing and the off-hand aura all ask
                // for these, including while the player is in combat. Never share a player's supports.
                var levels = new Item[Poe2Gems.RegularRequiredLevel.Count];
                for (int tier = 1; tier <= levels.Length; tier++)
                {
                    int level = (grants.Levels.LastOrDefault(l => l.Length > 0 && l[0] <= tier) ?? grants.Levels[0])[0];
                    levels[tier - 1] = new(gem.Hash, item.Components, item.VisualIdentity)
                    {
                        GemExperience = gem.ItemExperience(level),
                        Sockets = Empty(level),
                    };
                }
                _byBase.TryAdd(type.Hash, (type, levels));
            }
        }
    }

    static IReadOnlyList<ItemSocket> Empty(int level) => [.. Enumerable.Repeat(new ItemSocket(Poe2Items.SupportSocketColour), SupportSockets(level))];

    /// <summary>With the prices of the client-tables stage; without that stage every price is 0.</summary>
    public static Poe2GrantedSkillItems Load(IReadOnlyDictionary<string, Poe2Items.ItemType> types, Poe2Gems gems)
    {
        var prices = new Dictionary<(int, int), int>();
        if (gems.ClientTables.Counts.ContainsKey(PriceTable))
        {
            using var rows = gems.ClientTables.Read(PriceTable);
            foreach (var r in rows.RootElement.EnumerateArray())
                prices[(r.GetProperty("Skill").GetInt32(), r.GetProperty("Level").GetInt32())] = r.GetProperty("Price").GetInt32();
        }
        return new(types, gems, prices);
    }

    /// <summary>How many bases have a nested skill, and how many prices are known.</summary>
    public (int Bases, int Prices) Counts => (_byBase.Count, _prices.Count);

    /// <summary>GrantedSkillSocketNumbers: the support sockets of a granted skill from level 1, 10, 15 and 20.</summary>
    public static int SupportSockets(int level) => level >= 20 ? 5 : level >= 15 ? 4 : level >= 10 ? 3 : 2;

    /// <summary>The skill the item's base grants, without supports; null for a base without one.</summary>
    public Item? For(Item item) => !item.Components.Contains("Mods") ? null
        : _byBase.TryGetValue(item.TypeHash, out var own) ? own.Levels[InstanceSessionPoe2.BaseSkillGemLevel(item, own.Type) - 1]
        : OfShield(item);

    // A unique can have another implicit than its base; an item saved without its implicits has the base's.
    Item? OfShield(Item item)
    {
        if (!_shields.TryGetValue(item.TypeHash, out var own)) return null;
        var implicits = item.Mods.Where(m => m.Section == ModSection.Implicit).Select(m => m.Hash).ToList();
        if (implicits.Count > 0 && Poe2Shields.BlockingGemOf(implicits) != own.Gem.Hash) return null;
        int level = InstanceSessionPoe2.GrantedGemLevel(Math.Max(item.ItemLevel, own.DropLevel));
        return own.Nested with { GemExperience = own.Gem.ItemExperience(level), Sockets = Empty(level) };
    }

    internal bool IsBaseSkill(Item item, Item nested) =>
        _byBase.TryGetValue(item.TypeHash, out var own) && own.Levels[0].TypeHash == nested.TypeHash;

    /// <summary>What the item's nested skill adds to its base price (1.0: 0x142b93a7a to 0x142b93b9a): the row of its skill and
    /// level, 0 without one. An unidentified item has it too: three of three sold on the official server (28 Dec, 1.0.1) paid for it.</summary>
    public int Price(Item item) => (item.Identified ? item.InherentSkill ?? For(item) : item.UnidentifiedSkills.FirstOrDefault()) is { } skill && _gems.FindHash(skill.TypeHash) is { } gem
        ? _prices.GetValueOrDefault((gem.SkillGemsRow, gem.ItemLevel(skill.GemExperience))) : 0;
}
