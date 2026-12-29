namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What is built but could end the real client when it is wrong, and has not been seen there: skills that stay refused, buffs and messages
/// that stay withheld until the lab has tried each one itself. <c>Game_POE2_UNTRIED</c> opens them without a new build: names of
/// <see cref="UntriedNames"/> with commas between, or <c>all</c>. What was read against the client's code is open without it
/// (<see cref="ReadAgainstTheClient"/>); <c>-name</c> closes one of these again and <c>-all</c> everything not named. One that did well
/// in the real client comes out of the lists here.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Skills that empower others. Without the count in their record the client ends the empowerment as it makes it; Echoing
    /// Strikes then ended the client (0x141cab309, seen). The record has the count now
    /// (<c>virtual_base_number_of_empowers_given_by_this_skill</c>); of these skills the real client has been sent it for Barrage only, which
    /// therefore left the list (2026-12-26: 7 uses, no crash, right repeats of Lightning Arrow and Lightning Rod). Echoing Strikes has no server
    /// code beyond the plain action. Emergency Reload and Mechanical Limits hand over a 1 of their own and were never refused.</summary>
    internal static readonly string[] UntriedSkills = [EchoingStrikesEffect, "UnleashPlayer", "MantraOfDestructionPlayer",
        "TriskelionCascadePlayer", "PrimalBountyPlayer"];

    /// <summary>Buffs whose trailing list (<see cref="BuffListOf"/>) is read from the client's code and was never sent to one, and
    /// corrupted_blood: with an empty list its object follows another pointer of the buff unchecked (0x14245bb82). ApplyBuff asks, so
    /// they stay on the server whoever puts them on and whatever list comes with them. <see cref="OverwhelmedEnemies"/> is no row but the
    /// enemies' side of one the player has as well. The last six have no list and are the stacks of unique items.</summary>
    internal static readonly string[] UntriedBuffs = [WardBuff, WardDepleted, "time_of_need_reservation", "spectral_bells_buff",
        "attrition_reservation", "pyromantic_pact_reservation", ArcticArmourStage, "shard_despoiler_reservation", ConfluxReservation, LinkedFateBuff, BloodStoreBuff, GuardBuff,
        IronWardBuff, PlagueBuff, OverwhelmedEnemies, CorruptedBloodBuff, FurtherUsesBuff, LunarBlessingBuff,
        RendBuff, FrenzyBuff, WardBubble,
        FearIncarnate, LeviathanScales, DaressosDance, ExecutionerBuff, MadnessBuff, DivineStrikesBuff];

    /// <summary>Messages no real client has been sent, by a name of their own: what the client draws or counts by them. The server does the
    /// same without them. Boneshatter's shockwave (0x1fb, class 0xb52), the Ancestral Warrior Totem's look (0x1fb, class 0x6feb), the
    /// Slicing Winds' wave (its triggered action's six numbers), Darkness (pool 6 of
    /// LifeUpdate), Blade Vortex' blades (0x30e),
    /// what a Concussive Trap says of its embers and gas clouds (0x30e), the strike of Duplicity's Shade (0x1c8),
    /// what the actions of Bloodstalker and the Forge of the Molten One are told (0x30e),
    /// the end of a banner that stands (0x30e, class 0xf468) and Hollow Form's images fading in and out (0x1fb and 0x30e, class 0x7238),
    /// what Sorcery Ward shows of a hit it takes (0x1fb and 0x30e, class Aegis) and Future-Past's copy of the player (the same, class Foresight),
    /// the Weaknesses on an enemy's life bar (a task of the enemy),
    /// and a catalyst's quality beside the armour's own in the item's record (Grasping Mail; by the default of all sessions, as an item has none of its own).
    /// Entangle's fissure and attached vines, Thrashing Vines' vines and the flowers of Accelerated and Malignant Growth left the lists on
    /// 2026-12-27, after 13 runs of the lab: Agents/docs/poe2-gem-mechanics.md, "What the client was seen doing with the plants".</summary>
    internal static readonly string[] UntriedMessages = [BoneshatterWaveShown, AncestralTotemShown, SwordWaveShown, DarknessPoolShown,
        VortexBladesShown, TrapEventsShown, DuplicityStrikeShown, PreyKilledShown, ForgedShown, HollowImagesShown, WardImpactShown, PastShown, WeaknessesShown, CatalystBesideShown, AscendancyShown];

    /// <summary>The ascendancy in the class byte of the player's object, of its change (0x2f9) and of the character list: the client's names and
    /// portraits by it. Without it an ascended character is called by its class. Auth writes the list and asks its own <see cref="UntriedDefault"/>.</summary>
    public const string AscendancyShown = "ascendancy_class";

    internal const string BoneshatterWaveShown = "boneshatter_shockwave", AncestralTotemShown = "ancestral_totem_look",
        SwordWaveShown = "slicing_winds_wave", DarknessPoolShown = "darkness_pool",
        VortexBladesShown = "blade_vortex_blades",
        TrapEventsShown = "concussive_trap_events", DuplicityStrikeShown = "duplicity_shade_strike",
        PreyKilledShown = "bloodstalker_prey_killed", ForgedShown = "redblade_forged_gained", HollowImagesShown = "hollow_form_images", WeaknessesShown = "weaknesses",
        CatalystBesideShown = "catalyst_quality_beside";

    /// <summary>The attacks that unique armour grants and that play from an item only (InstanceSessionPoe2.ArmourAttacks.cs).</summary>
    internal static readonly string[] ArmourAttacks = ["CrushingFearPlayer", "GuillotineDropPlayer"];

    private const string ConfluxReservation = "elemental_conflux_reservation";

    /// <summary>Attacks that only an item grants (<see cref="PlaysGranted"/>). The attacks' own ways play their hits from their gems' data; what
    /// else their texts say is its own code or not there. No client has been sent one, so their items grant nothing until then.</summary>
    internal static readonly string[] ItemAttacks = ["InfernalStepPlayer", "RighteousDescentPlayer", "SiegeOfSandsPlayer", "PerfectDrawPlayer",
        "PerfectSquallPlayer", "TearThroughRealityPlayer", "ShatteringSpitePlayer", "BlazingVortexPlayer", "StormhuntPlayer", "TasaliosChargePlayer",
        "BatwingBrumePlayer", "ArcticCyclonePlayer", "MoltenCrashPlayer", "FangsOfAgnarDividePlayer", "PhantasmalArrowPlayer",
        "WolfShredPlayer", "BearMaulPlayer", "WyvernRendPlayer", "NightfallSoaringMidnightPlayer"];

    /// <summary>Skills with code of their own that only an item grants or triggers (<see cref="ItemSkills"/>) and no client has been sent
    /// from one: the item gives none of them until it is opened. Black Powder Blitz left the list on 2026-12-27, read against the client: its
    /// buff has no implementation, neither of its two actions reads data of its own (slots +0x498 and +0x500 are 0x140132d40), and the three
    /// stats its start asks for (0x5c54, 0xed, 0x5010 at 0x141cbdf80) are sent.</summary>
    internal static readonly string[] ItemSkillsUnseen = ["BloodSacrificePlayer",
        "AnchorDropPlayer", "TriggeredMoltenShowerPlayer", "EternalScreamsPlayer", "TriggeredBloodMoonCrystalPlayer", "ChaosSpearTriggerChaosSurgePlayer",
        "GeminiSurgePlayer", "SuspendInTimePlayer", "UniqueDuskVigilTriggeredBlazingClusterPlayer", "UniqueBreachLightningBoltPlayer",
        "UniqueEarthboundTriggeredSparkPlayer", "ExplodingPoisonToadPlayer", "RaiseHuskPlayer",
        "GeyserPlayer", "TriggeredBloodNovaFromLifeFlaskPlayer", "BlazingGlarePlayer", MoonbeamEffect, BlessingBeamEffect,
        "AbyssalLivingBomb", "ArcticTombPlayer", "BastionOfLightPlayer",
        "CandlemakersIncineratePlayer", "CracklingPalmPlayer", "EnduringLegacyReservationPlayer", "FlamewalkerPlayer", "FrostflameReservationPlayer", "HeartOfIcePlayer", "IdleHandsPlayer",
        "ImpurityPlayer", "LifeRemnantsPlayer", "PurityOfFirePlayer", "PurityOfIcePlayer", "PurityOfLightningPlayer", "RadiancePlayer", "SerpentBearerPlayer",
        "SirensScalesPlayer", "StoneWardPlayer", "SummonMistRavenPlayer", Holyflame, "UniqueAtziriHeraldPlayer", "UniqueHeraldOfAshPlayer", "UniqueHeraldOfIcePlayer",
        "UniqueHeraldOfThunderPlayer", "UniqueWitheringPresencePlayer", "WerewolfPackPlayer", "WitheringPresencePlayer",
        MountainsWakeEffect, ThunderousImpactEffect, ValakosChargeEffect, DecomposeEffect,
        CurtainCallEffect, "TriggeredIceFragmentsOnHitPlayer", "TriggeredFleshChunksOnKillPlayer", "TriggeredImpalingBladeOnStunPlayer", "TriggeredElementalDischargeOnConsumeIgnitePlayer",
        "TriggeredToxicPustuleOnPoisonPlayer", "TriggeredAcceleratedGrowthOnDrenchPlayer", "EngulfedInDarknessFromHitWithChaosSkillsPlayer",
        "TriggeredMoonbeamFromPowerChargePlayer", "TriggeredCraterFromEnduranceChargePlayer", "TriggeredSkitteringStoneOnSlamPlayer"];

    /// <summary>
    /// Open by default since 2026-12-27, not yet seen in the real client. Each was read once against the code of build 27491293: the bytes a
    /// message's class reads (slots +0x498 for 0x1fb and +0x500 for 0x30e of its action, which throw when they are too few) are those the server
    /// writes, in their order; a buff has the length of list its Implementation reads (scripts/re/poe2/buff_impls.py) or none; a skill's action
    /// class was started in the real client before by another skill, or the skill sends a buff alone.
    /// Closed as before: what plays an action class no client has started, corrupted_blood (an unchecked pointer), a Shade's strike, the class
    /// byte of the ascendancy, and the skills that empower others.
    /// </summary>
    internal static readonly string[] ReadAgainstTheClient =
    [
        .. UntriedBuffs.Where(b => b != CorruptedBloodBuff),
        BoneshatterWaveShown, AncestralTotemShown, SwordWaveShown, DarknessPoolShown, VortexBladesShown, TrapEventsShown, PreyKilledShown, ForgedShown,
        HollowImagesShown, WardImpactShown, PastShown, WeaknessesShown, CatalystBesideShown,
        .. ArmourAttacks,
        "InfernalStepPlayer", "PerfectSquallPlayer", "BlazingVortexPlayer", "StormhuntPlayer", "ArcticCyclonePlayer", "MoltenCrashPlayer", "PhantasmalArrowPlayer",
        "AnchorDropPlayer", "UniqueEarthboundTriggeredSparkPlayer", "RaiseHuskPlayer", "AbyssalLivingBomb", "WerewolfPackPlayer",
        "UniqueHeraldOfAshPlayer", "UniqueHeraldOfIcePlayer", "UniqueHeraldOfThunderPlayer", "UniqueWitheringPresencePlayer", "WitheringPresencePlayer",
        // A buff alone, and Serpent Bearer's nova, whose class the client has played.
        "BastionOfLightPlayer", "CracklingPalmPlayer", "EnduringLegacyReservationPlayer", "FlamewalkerPlayer", "HeartOfIcePlayer", "IdleHandsPlayer",
        "ImpurityPlayer", "LifeRemnantsPlayer", "PurityOfFirePlayer", "PurityOfIcePlayer", "PurityOfLightningPlayer", "RadiancePlayer", "SerpentBearerPlayer",
        "SirensScalesPlayer", "UniqueAtziriHeraldPlayer",
    ];

    // Check item attacks before the generic spell/skill lookup, which can acquire new matches as more skills are implemented.
    internal static bool ItemSkillWithheld(string effect) =>
        (ItemSkillsUnseen.Contains(effect) || ArmourAttacks.Contains(effect) || ItemAttacks.Contains(effect)) && !UntriedDefault.Contains(effect);

    /// <summary>What <c>all</c> opens.</summary>
    public static IEnumerable<string> UntriedNames => [.. UntriedSkills, .. UntriedBuffs, .. UntriedMessages, .. ItemAttacks, .. ArmourAttacks, .. ItemSkillsUnseen];

    /// <summary>What opens only by its own name: the skills that hung the client (<see cref="HangRefused"/>) and the Squire's own leap, which ended it.</summary>
    public static IEnumerable<string> UntriedOnlyByName => [.. HangsTheClient, SquireLeapEffect];

    /// <summary>What <c>Game_POE2_UNTRIED</c> opens: the default of each session's <see cref="Untried"/>.</summary>
    public static IReadOnlySet<string> UntriedDefault { get; set; } = UntriedFrom(Environment.GetEnvironmentVariable("Game_POE2_UNTRIED"));

    /// <summary>What a value of the switch opens: <see cref="ReadAgainstTheClient"/> and its names, but for those with a minus before them; <c>all</c>
    /// stands for every one of <see cref="UntriedNames"/>. An unknown name opens nothing.</summary>
    public static IReadOnlySet<string> UntriedFrom(string? value)
    {
        var names = (value ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var closed = names.Where(n => n.StartsWith('-')).Select(n => n[1..]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        names.RemoveWhere(n => n.StartsWith('-'));
        if (names.Remove("all")) names.UnionWith(UntriedNames);
        if (!closed.Contains("all")) names.UnionWith(ReadAgainstTheClient);
        names.ExceptWith(closed);
        return names;
    }

    /// <summary>The first name in a value of the switch, opened or closed by it, that is none; null when all are.</summary>
    public static string? UntriedUnknown(string value) => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(n => n.TrimStart('-'))
        .FirstOrDefault(n => n != "all" && !UntriedNames.Concat(UntriedOnlyByName).Contains(n, StringComparer.OrdinalIgnoreCase));

    /// <summary>The names of <see cref="UntriedNames"/> this session plays and sends.</summary>
    public IReadOnlySet<string> Untried { get; set; } = UntriedDefault;

    // Echoing Strikes stays refused in the tests of the server's code too: there is none of its own to test.
    private bool UntriedSkillRefused(string effect) =>
        UntriedSkills.Contains(effect) && (RefusesClientEnders || effect == EchoingStrikesEffect) && !Untried.Contains(effect);

    private bool UntriedBuffWithheld(string buff) => UntriedBuffs.Contains(buff) && !Untried.Contains(buff);

    // Elemental Conflux' object reads the list of the active element's buff too (0x141b35f96): the three carry one only with the reservation.
    private bool UntriedListWithheld(string buff) => UntriedBuffWithheld(buff)
        || buff.StartsWith("elemental_conflux_active_", StringComparison.Ordinal) && !Untried.Contains(ConfluxReservation);
}
