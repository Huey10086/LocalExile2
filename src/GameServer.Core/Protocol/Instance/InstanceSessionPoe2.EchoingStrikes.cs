using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Echoing Strikes (EchoingStrikesPlayer, vtable 0x1438c8c38): "Consume all Frenzy Charges to Empower your next Strike with unnatural
/// swiftness. The Empowered Strike creates fleeting afterimages of yourself that Echo the Strike in additional locations."
/// <list type="bullet">
/// <item>The afterimages are skill_echoing_strikes_spawn_x_duplicants and _per_frenzy_charge_consumed for each charge (0x141cbb8f0); the
/// charges its use consumes are counted as it starts (0x141cbb840).</item>
/// <item>It waits base_osm_duration from the end of its action for a Strike of the player's own that is neither a Vaal, a triggered nor an
/// ongoing skill (0x141cbba30, 0x141c3aa30).</item>
/// <item>The strike makes them together with the clone of Ready Stance: one count, one list of targets (0x141d91760, 0x142329e90), so
/// <see cref="CloneTargets"/> says whom they strike. An Echo deals half, and these
/// skill_echoing_strikes_duplicant_damage_+%_final on top (damage_+%_final_from_echoing_strikes on the copy).</item>
/// </list>
/// Not built: an afterimage strikes with the strike's own contact, as the clone of the stance does. The client gives each a spawn delay
/// (skill_echoing_strikes_duplicant_spawn_delay_per_duplicant_fixed_ms, 250 when that is 0); from when it counts was not read.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private sealed record ReadiedEchoes(SkillCastPoe2 Cast, int Echoes, double More, double Until, int Uses);

    private ReadiedEchoes? _readiedEchoes;

    /// <summary>How many afterimages the next Strike will have (0 without Echoing Strikes).</summary>
    public int ReadiedStrikeEchoes(double now) { lock (_lock) return _readiedEchoes is { } r && now <= r.Until ? r.Echoes : 0; }

    private IEnumerable<byte[]> ReadyEchoes(SkillCastPoe2 cast)
    {
        int charges = _consumedCharges[(int)ChargeTypePoe2.Frenzy];   // ConsumeSkillCharges took them
        _readiedEchoes = new(cast, SkillStat(cast, "skill_echoing_strikes_spawn_x_duplicants") + charges * SkillStat(cast, "skill_echoing_strikes_spawn_x_duplicants_per_frenzy_charge_consumed"),
            Math.Max(0, 1 + SkillStat(cast, "skill_echoing_strikes_duplicant_damage_+%_final") / 100.0),
            cast.Start + cast.Seconds + SkillStat(cast, "base_osm_duration") / 1000.0, 1 + GemModifiers(cast.SkillId).Stat(EmpowersMore));
        return [];
    }

    private static readonly string[] NotEchoed = ["Vaal", "Triggered", "OngoingSkill"];

    // The afterimages a Strike takes as it starts, and what each deals of an Echo's damage.
    private (int Echoes, double More) TakeEchoes(Poe2Gems.Gem gem, SkillModifiers modifiers, double now)
    {
        if (_readiedEchoes is not { } r || !gem.Is("Strike") || NotEchoed.Any(gem.Is) || modifiers.Stat("skill_not_used_yourself") != 0) return (0, 1);
        if (now > r.Until || !StillGranted(r.Cast)) { _readiedEchoes = null; return (0, 1); }
        _readiedEchoes = r.Uses > 1 ? r with { Uses = r.Uses - 1 } : null;
        return (r.Echoes, r.More);
    }
}
