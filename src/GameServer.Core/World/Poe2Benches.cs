using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The crafting stations of the world (PORTING-POE2.md, wave 106; Agents/docs/poe2-crafting-systems.md; <c>Game_POE2_BENCHES</c>,
/// on by default on 1.0). Clearfell Encampment (G1_town) places, among its typed room lines:
/// <list type="bullet">
/// <item><see cref="SalvageBenchPath"/> (display text "CraftingBench", the Salvage Bench: Renly's forge once the
/// smithing tools are back, Finding the Forge). Its InteractionAction and client Targetable want the league quest flag
/// <see cref="ToolsUsed"/>; its Transitionable follows the same flag (the tools drawn on it);</item>
/// <item>8 <see cref="DisableRenderingPath"/> and 8 <see cref="EnableRenderingPath"/> helpers: shared state "swap" set
/// to 1 by the per-player league flag <see cref="ToolsUsed"/> (the forge's doodads swap when the tools are back);</item>
/// <item><see cref="ForgemastersBenchPath"/> (display text "CraftingBenchThreeToOne"), behind the league flag
/// <see cref="VaalHammerUsed"/> (Act 3's Hammer of Kamasa).</item>
/// </list>
/// The Act 2 and Act 3 towns have benches of their own (<see cref="Salvage2Path"/>, <see cref="Salvage3Path"/>,
/// <see cref="ForgemastersBase"/>), the Abyss hub the Well of Souls (<see cref="WellOfSoulsPath"/>), and the Conquerors
/// league puts its Reforging Bench into the camp (<see cref="LeagueBenchPath"/>).
/// The components are the .ot chains' (scripts/re/ot_components.py: the server sections, Positioned first), the same
/// reader <c>server_objects.py</c> uses; every one is written by <see cref="ServerObjectPoe2"/>.
/// </summary>
public static class Poe2Benches
{
    /// <summary>Whether the benches are served and used: on the 1.0 client unless env <c>Game_POE2_BENCHES=0</c>, on the
    /// older one only with <c>=1</c>.</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("Game_POE2_BENCHES") is { Length: > 0 } set ? set == "1" : Protocol.Poe2Build.Is100;

    const string Objects = "Metadata/Terrain/Gallows/Act1/1_town_ExileEncampment/Objects/";

    /// <summary>The Salvage Bench of the camp (CraftingBenchEzomyte.ot).</summary>
    public const string SalvageBenchPath = Objects + "CraftingBenchEzomyte";

    /// <summary>The Salvage Benches of the Act 2 and Act 3 towns (their .ot: the same display text and flag).</summary>
    public const string Salvage2Path = "Metadata/Terrain/Gallows/Act2/2_town/Objects/CraftingBenchMaraketh",
        Salvage3Path = "Metadata/Terrain/Gallows/Act3/3_town/Objects/CraftingBenchKalguuran";

    /// <summary>The Forgemaster's Bench: its type and the camp's, which extends it and blocks only once the hammer is there.</summary>
    public const string ForgemastersBase = Objects + "CraftingBenchVaalHammer", ForgemastersBenchPath = ForgemastersBase + "Act1Act2";

    /// <summary>The Well of Souls (Abyss_Hub): no flag of its own.</summary>
    public const string WellOfSoulsPath = "Metadata/MiscellaneousObjects/Abyss/AbyssWellInteractable";

    /// <summary>The quest "Use the Well of Souls." (QuestStates 888): a quest flag and a league quest flag of the same name.</summary>
    public const string WellUsed = "WellOfSoulsUsed";

    /// <summary>The league's Reforging Bench in the camp: revealed with Varek saved, usable once he has the Reforging Hammer.</summary>
    public const string LeagueBenchPath = Objects + "CraftingBenchConquerors";

    /// <summary>The Verisium Anvil of Kingsmarch beside Farrow (its .ot has no league_category, unlike the Act 1 camp's, which no room
    /// of the 1.0 camp places).</summary>
    public const string AnvilPath = "Metadata/Terrain/Gallows/Act4/4_town/Objects/CraftingBenchExpedition";

    /// <summary>The anvil's league quest flag (also what the recipes for non-unique armour want), the one of the uniques' recipes, and
    /// the quest flag that stands for it: "Farrow's Runeseeker Quest in Act 3" (ClientStrings VerisiumSmithingAct3QuestFlagRequireError).
    /// The flag's real source is the knowledge stone in the last room of the Mystic Refuge (CraftingKnowledgeUnlockAct3 hides with it); until that area is playable the link is ours.</summary>
    public const string AnvilUnlocked = "ExpeditionAct1CraftingBenchUnlocked", UniqueForging = "ExpeditionAct3CraftingKnowledgeUnlocked",
        Act3Runeseeker = "ExpeditionAct3QuestComplete";

    /// <summary>The quest step "Use the Verisium Anvil" (QuestStates 463).</summary>
    public const string AnvilUsed = "ExpeditionFarrowAct1CraftingBenchUsed";

    public const string DisableRenderingPath = Objects + "CraftingBench_DisableRendering";
    public const string EnableRenderingPath = Objects + "CraftingBench_EnableRendering";

    /// <summary>The league quest flag the tools' delivery sets (the bench's required_league_quest_flag). It is no
    /// QuestFlags row: the server keeps it with the character's quest flags (saved by Id; Poe2Quests.FlagRows leaves it
    /// out of the client's quest flag set) and sends it in the Player's league quest flag set (<see cref="LeagueBits"/>).</summary>
    public const string ToolsUsed = "CraftingBenchToolsUsed";

    /// <summary>The Reforging Bench's league quest flag (Act 3); kept for <see cref="LeagueBits"/>.</summary>
    public const string VaalHammerUsed = "CraftingBenchVaalHammerUsed";

    /// <summary>The league bench's flags: InteractionAction's required one, and the one its block follows.</summary>
    public const string LeagueBenchUnlocked = "ConquerorsCraftingBenchUnlocked", VarekSaved = "ConquerorsVarekSaved";

    /// <summary>The window (0x98 kind) a bench of the type opens, or null for any other object.</summary>
    public static byte? UiOf(string typeId) => Windows.TryGetValue(typeId, out byte ui) ? ui : null;

    static readonly Dictionary<string, byte> Windows = new(StringComparer.OrdinalIgnoreCase)
    {
        [SalvageBenchPath] = InstanceBenchesPoe2.SalvageBenchUi, [Salvage2Path] = InstanceBenchesPoe2.SalvageBenchUi, [Salvage3Path] = InstanceBenchesPoe2.SalvageBenchUi,
        [ForgemastersBase] = InstanceBenchesPoe2.ReforgingBenchUi, [ForgemastersBenchPath] = InstanceBenchesPoe2.ReforgingBenchUi,
        [AnvilPath] = InstanceBenchesPoe2.AnvilUi,
        [WellOfSoulsPath] = InstanceBenchesPoe2.WellOfSoulsUi, [LeagueBenchPath] = InstanceBenchesPoe2.LeagueBenchUi,
    };

    /// <summary>The league quest flag a bench of the type wants (InteractionAction required_league_quest_flag), or null.</summary>
    public static string? UnlockFlag(string typeId) => UiOf(typeId) switch
    {
        InstanceBenchesPoe2.SalvageBenchUi => ToolsUsed,
        InstanceBenchesPoe2.ReforgingBenchUi => VaalHammerUsed,
        InstanceBenchesPoe2.LeagueBenchUi => LeagueBenchUnlocked,
        InstanceBenchesPoe2.AnvilUi => AnvilUnlocked,
        _ => null,
    };

    /// <summary>A quest item an NPC takes for a bench: the quest flag of holding it and the league flag of the bench. Farrow takes
    /// nothing for the anvil (null).</summary>
    public sealed record HandIn(string? Item, string Held, string Unlocks);

    static readonly (string Global, HandIn HandIn)[] HandIns =
    [
        ("craftingbench.DirtyTransition", new(Poe2QuestObjects.BenchTools, "CraftingBenchToolsHeld", ToolsUsed)),
        ("craftingbenchthreetoone.DirtyTransition", new("Metadata/Items/QuestItems/Gallows/Act3/VaalForgermasterHammer", "TreasureVaultHamerHeld", VaalHammerUsed)),
        ("craftingbenchconquerors.DirtyStateMachine", new("Metadata/Items/QuestItems/Gallows/Conquerors/ReforgingHammer", "ConquerorsReforgingHammerHeld", LeagueBenchUnlocked)),
        ("craftingbenchexpedition.DirtyStateMachine", new(null, "", AnvilUnlocked)),
    ];

    /// <summary>What an NPCTalk Script that touches a bench hands in (its league flag is NPCTalk column _17), or null.</summary>
    public static HandIn? HandInOf(string? script) =>
        script is null ? null : HandIns.FirstOrDefault(h => script.Contains(h.Global, StringComparison.Ordinal)).HandIn;

    /// <summary>
    /// The client's built-in league quest flags (build 26744644: 2146 sorted {UTF-16 name, length, u32 id} entries at
    /// 0x142f5dad0, name → id lookup 0x1425ac260, an unknown name gives 0x12e7). Ids start at 1; the ids PoE1 shares
    /// (UnlockedHideouts 3, HaveHideout 200, UnlockedMapDevice 350) are the same, so the set is taken to hold bit id − 1
    /// as PoE1's (Agents/docs/protocol/21-hideouts.md §1). Not seen live on PoE2.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> LeagueFlagIds = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        [ToolsUsed] = 0xfba,
        [VaalHammerUsed] = 0xfef,
        [LeagueBenchUnlocked] = 0x12f0,   // 1.0 only (build 27491293, the same table)
        [VarekSaved] = 0xf0,
        // The anvil's recipes (1.0, the same table).
        [AnvilUnlocked] = 4419, [UniqueForging] = 4429, ["ExpeditionLogbookKalguuranWeaponCraftingUnlocked"] = 4775,
        ["ExpeditionLogbookKalguuranArmourCraftingUnlocked"] = 4776, ["ExpeditionLogbookKalguuranJewelleryCraftingUnlocked"] = 4777,
        // The Well of Souls' quest (QuestStates 888, 889, 891; 1.0, the entries at 0x143411168, 0x1434111b0, 0x143418b00).
        ["EnteredLightlessPassage"] = 4219, ["EnteredWellOfSouls"] = 4220, [WellUsed] = 4221,
    };

    /// <summary>The bits of the Player's league quest flag set for the character's flags (id − 1 each).</summary>
    public static IReadOnlyCollection<int> LeagueBits(IEnumerable<string>? flags) =>
        [.. (flags ?? []).Select(f => LeagueFlagIds.ContainsKey(f) || f != Act3Runeseeker ? f : UniqueForging).Select(f => LeagueFlagIds.GetValueOrDefault(f)).Where(id => id > 0).Select(id => id - 1).Distinct().Order()];

    /// <summary>The bench types, as server-objects.json rows would hold them.</summary>
    public static IReadOnlyList<Poe2ServerObjects.ObjectType> Types { get; } =
    [
        new(SalvageBenchPath, ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine", "Transitionable", "MinimapIcon"],
            "Metadata/Terrain/Doodads/General/CraftingBenches/CraftingBench_Ezomyte01.ao", SharedStates: []),
        Helper(DisableRenderingPath),
        Helper(EnableRenderingPath),
        new(Salvage2Path, ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine", "Transitionable", "MinimapIcon"],
            "Metadata/Terrain/Doodads/General/CraftingBenches/CraftingBench_Maraketh01.ao", SharedStates: []),
        new(Salvage3Path, ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine", "Transitionable", "MinimapIcon"],
            "Metadata/Terrain/Doodads/General/CraftingBenches/CraftingBench_Kalguuran01.ao", SharedStates: []),
        Forgemasters(ForgemastersBase),
        Forgemasters(ForgemastersBenchPath),
        new(WellOfSoulsPath, ["Positioned", "BaseEvents", "Animated", "MinimapIcon", "InteractionAction", "StateMachine", "Functions"],
            "Metadata/Effects/misc/blank.ao", SharedStates: [[Json("hidden_by_animation"), Json(0)]]),
        new(LeagueBenchPath, ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine", "Transitionable", "MinimapIcon"],
            "Metadata/Terrain/Doodads/Leagues/Conquerors/ConquerorsBench_01.ao", SharedStates: [[Json("reveal"), Json(0)], [Json("unlocked"), Json(0)]],
            QuestFlagStates: [[Json("reveal"), Json(1), Json(VarekSaved)], [Json("unlocked"), Json(1), Json(LeagueBenchUnlocked)]]),
        new(AnvilPath, ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine", "Transitionable", "MinimapIcon"],
            "Metadata/Terrain/Doodads/Leagues/Expedition/MetallurgyAnvil.ao", SharedStates: [[Json("reveal"), Json(0)]],
            QuestFlagStates: [[Json("reveal"), Json(1), Json(AnvilUnlocked)]]),
    ];

    static Poe2ServerObjects.ObjectType Forgemasters(string id) =>
        new(id, ["Positioned", "BaseEvents", "Animated", "InteractionAction", "MinimapIcon", "Transitionable"],
            "Metadata/Terrain/Doodads/General/CraftingBenches/CraftingBenchVaalHammerBaseNoRocks.ao", SharedStates: []);

    static Poe2ServerObjects.ObjectType Helper(string id) =>
        new(id, ["Positioned", "BaseEvents", "Animated", "StateMachine"], null,
            SharedStates: [[Json("swap"), Json(0)]], QuestFlagStates: [[Json("swap"), Json(1), Json(ToolsUsed)]]);

    static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);

    /// <summary>The Transitionable flag of a bench type (created transitioned with it), or null.</summary>
    public static string? TransitionFlag(string typeId) =>
        UiOf(typeId) is InstanceBenchesPoe2.SalvageBenchUi or InstanceBenchesPoe2.ReforgingBenchUi ? UnlockFlag(typeId) : null;

    /// <summary>The placed objects with the benches' transition flag set (Poe2QuestTriggers.TransitionFlags holds the
    /// NPCs'), so the session creates the Salvage Bench transitioned once the tools are back.</summary>
    public static IReadOnlyList<ServerObjectPoe2> WithTransitions(IReadOnlyList<ServerObjectPoe2> placed) =>
        [.. placed.Select(o => TransitionFlag(o.TypePath) is { } flag ? o with { TransitionFlag = flag } : o)];

    /// <summary>The object types with the bench types added (a type the file already has is kept).</summary>
    public static IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> With(IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types)
    {
        var all = new Dictionary<string, Poe2ServerObjects.ObjectType>(types, StringComparer.OrdinalIgnoreCase);
        foreach (var t in Types) all.TryAdd(t.Id, t);
        return all;
    }

    // ---- The Salvage Bench's rule -------------------------------------------------------------------------------------

    /// <summary>The Artificer's Shard (CurrencyItems: 10 to a stack, 10 make an Artificer's Orb).</summary>
    public const string ArtificersShard = "Metadata/Items/Currency/CurrencyAddEquipmentSocketShard";

    /// <summary>Quality per quality currency salvaged.</summary>
    public const int QualityPerCurrency = 5;

    /// <summary>
    /// What salvaging an item gives (poe2wiki "Salvage Bench"; the client's own check 0x141f36ca0 refuses an item outside
    /// the main inventory, of a class that cannot be salvaged, or with neither quality nor a socket): one quality currency
    /// of the item's kind per 5 % quality, and a chance of one more for the quality between steps (remainder / 5); one
    /// Artificer's Shard per augment socket (what sits in the sockets is lost). Martial weapons give Blacksmith's
    /// Whetstones, wands, staves and sceptres Arcanist's Etchers, armour Armourer's Scraps, flasks and charms
    /// Glassblower's Baubles. Gems are not salvaged. Empty when the item gives nothing (it is then not salvaged).
    /// </summary>
    public static IReadOnlyList<(string Currency, int Count)> Salvage(Item item, Poe2Items.ItemType type, Random rng)
    {
        if (item.Components.Contains("SkillGem")) return [];
        var given = new List<(string, int)>();
        if (item.Quality > 0 && QualityCurrency(item, type) is { } currency)
        {
            int count = item.Quality / QualityPerCurrency;
            if (item.Quality % QualityPerCurrency is int rest && rest > 0 && rng.Next(QualityPerCurrency) < rest) count++;
            if (count > 0) given.Add((currency, count));
        }
        if (item.Sockets.Count > 0) given.Add((ArtificersShard, item.Sockets.Count));
        return given;
    }

    /// <summary>The quality currency of an item's kind (as Poe2Crafting's quality orbs pick their targets), or null.</summary>
    public static string? QualityCurrency(Item item, Poe2Items.ItemType type) =>
        type.Tags is { } tags && (tags.Contains("wand") || tags.Contains("staff") || tags.Contains("sceptre")) ? Poe2Crafting.ArcanistsEtcher
        : item.Components.Contains("Weapon") ? Poe2Crafting.BlacksmithsWhetstone
        : item.Components.Contains("Armour") ? Poe2Crafting.ArmourersScrap
        : item.Components.Contains("Flask") || item.Components.Contains("Charm") ? Poe2Crafting.GlassblowersBauble
        : null;
}
