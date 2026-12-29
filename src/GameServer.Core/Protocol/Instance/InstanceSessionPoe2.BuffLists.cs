using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The trailing list of the buffs whose object on the client reads one (build 27491293, scripts/re/poe2/buff_impls.py; PORTING-POE2.md
/// "A name registered twice"), for those whose elements are read out of the client's code. Without its list a buff is not sent; none of these has been sent to a real client yet, so they wait for <see cref="Untried"/>.
/// An art variation is 0, the default one. An element the client does not read is 0.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>AegisVariations' row SorceryWard: its DefinitionBuff and DefinitionDepleted are the ward's two buffs.</summary>
    private const uint SorceryWardVariation = 6;

    /// <summary>SkillArtVariations' row plague_bearer.</summary>
    private const uint PlagueBearerArt = 472;

    private uint[]? BuffListOf(string buff, double now) => UntriedListWithheld(buff) ? null : buff switch
    {
        // [0] the AegisVariations row, looked up by 0x1420bc220; the art's variant has the same number (0x14189a032).
        WardBuff or WardDepleted => [SorceryWardVariation],
        // [0] the milliseconds from one blessing to the next (/ 1000 at 0x141b10d33), [1] not read, [2] the art variation.
        "time_of_need_reservation" => StatsWhileOn("TimeOfNeedPlayer") is { } stats ? [Milliseconds(RepeatSeconds(stats)), 0, 0] : null,
        // [0] a time in milliseconds (/ 1000 at 0x1418aa2ab); that it is the one between two bells is inferred.
        "spectral_bells_buff" => HeraldUse(HollowFocusEffect, now) is { } use ? [Milliseconds(BellSeconds(use))] : null,
        // [0] the art variation, [1] not 0: no marks on the monsters (0x141b50441).
        "attrition_reservation" => [0, 0],
        // [0] the art variation (0x141abefa4).
        "pyromantic_pact_reservation" => [0],
        // [0] the art variation, [1] the most stages (0x141ae0abf), [2] another effect, -1 for none (0x141ae0d22).
        ArcticArmourStage => StatsWhileOn(ArcticArmourEffect) is { } stats
            ? [0, (uint)Math.Max(1, stats.GetValueOrDefault("maximum_number_of_arctic_armour_stationary_stacks")), uint.MaxValue] : null,
        // [0] what is stored, [1] the most: their percent is the icon's number (0x141abe710), [2] the art variation, -1 for no effect.
        // [3] the gem's skill: the nova's action looks for the buff by it and starts only with [0] above 0 (1.0.1: 0x141dd2560, 0x141dd2bec).
        IronWardBuff => IronWardMost is > 0 and var most ? [(uint)_ironWard, (uint)most, 0, SocketedSkill(IronWardEffect) ?? 0] : null,
        // [0] to [3] the same (Plague Bearer's nova: 0x141c95640, 0x141c96170), [4] 1 or 2: the further effects of Serpent Bearer and Blood Reservoir (inferred from
        // their art's effect packs and 0x143955450 "LeechBearerChargedPercent"), so 0; [5] the skill's SkillArtVariations row + 1.
        // [6] not read; [7] only with [4] 2 (0x1424754f8 on 1.0.1), so 0.
        PlagueBuff => PlagueMost is > 0 and var most ? [(uint)_plague, (uint)most, 0, SocketedSkill(PlagueBearerEffect) ?? 0, 0, PlagueBearerArt + 1, 0, 0] : null,
        // [0] the art variation; the effect on an enemy plays when [2] grows, with [1] and [3] (0x141b01c09). Never here: all 0.
        "shard_despoiler_reservation" => [0, 0, 0, 0],
        // [0] and [1] not read or not used at rest, [2] the art variation, -1 for none.
        ConfluxReservation => [0, 0, 0],
        // Its object reads [0] of these three too (0x141b35f96): which of the skill's effects, fire, lightning, cold in this order.
        "elemental_conflux_active_fire" => [0],
        "elemental_conflux_active_lightning" => [1],
        "elemental_conflux_active_cold" => [2],
        // [0] what is stored, [1] the most: no effect at 0, another state when equal (0x141abd9d0). [2] the art variation, [3] not read,
        // [4] which skill's effects, 2 the one that reads total_life_recovery_per_minute_from_leech (0x141abdb2f; Plague Bearer's is 1;
        // the gem's behaviour variation has the same number), [5] the SkillArtVariations row + 1 (leech_bearer: row 475).
        // [6] not read, [7] the percent of the leech that is stored: the client counts on by it itself, total_life_recovery_per_minute_from_leech
        // / 60 * its share / 100 a second (0x1424754bd on 1.0.1; that it is this stat of the gem is inferred from the formula).
        BloodStoreBuff => StatsWhileOn(BloodReservoirEffect) is { } stats
            ? [(uint)BloodStored, (uint)Math.Max(0, stats.GetValueOrDefault("leech_bearer_maximum_stored_physical_damage")), 0, 0, 2, 476, 0,
                (uint)Math.Max(0, stats.GetValueOrDefault("leech_bearer_gains_%_of_base_physical_damage_to_deal_per_second_from_total_life_recovery_per_minute_from_leech"))] : null,
        // [4] the art variation (0x141b01677), the others not read.
        LinkedFateBuff => [0, 0, 0, 0, 0],
        _ => null,
    };

    private static uint Milliseconds(double seconds) => (uint)Math.Max(0, Math.Round(seconds * 1000));
}
