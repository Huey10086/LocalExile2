using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What items give to Ambushing hits (InstanceSessionPoe2.Stealth.cs says which are), beside the increases of damage and critical chance that
/// the client's calculators have:
/// <list type="bullet">
/// <item>of the weapon that hits: armour broken, more chance to bleed, Lucky damage, Corrupted Blood;</item>
/// <item>increased Immobilisation Buildup: in the one sum with the other increases of freeze, stun and pin, as hit_damage_immobilisation_multiplier_+%
/// is; so not of electrocution, whose calculator (0x14277db10) does not read that one (inferred: no code of the client reads the stat);</item>
/// <item>Lunaris Boosted Strikes (KeywordPopups LunarisBoost): "Convert 100% of their Physical damage to Cold damage, inflict 100% increased Freeze
/// buildup, allow Freeze they inflict to be Consumed 1 additional time before being removed". A Strike that has another boost already keeps
/// that one (inferred).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>KeywordPopups LunarisBoost.</summary>
    public const int LunarisFreezeIncrease = 100;

    private readonly Dictionary<int, int> _spareFreezes = [];    // how often more a monster's freeze can be consumed

    private static bool AmbushingHit(AttackUse? use) => Poe2PassiveStats.Enabled && use is { Ambushing: true, Actor: null };

    // A stat of the weapon that hits, for an Ambushing hit with it.
    private int AmbushingLocal(AttackUse? use, int set, string stat) => AmbushingHit(use) && WithWeapon(use, set) ? StrikingHandLocal(stat) : 0;

    private AttackUse WithLunaris(AttackUse use) => use.Boost == StrikeBoost.None && AmbushingHit(use) && use.Gem.Effect.Is("Strike")
        && BagStat("ambushing_strikes_are_lunaris_boosted") != 0 ? use with { Boost = StrikeBoost.Lunaris, AnyBoost = true, Empowered = true } : use;

    private bool LunarisHits(uint skillId) => _hitBy is null && _strikeBoost == StrikeBoost.Lunaris && Ambushes(skillId);

    // The i-th monster froze by a hit of the skill.
    private void NoteFreeze(int i, uint skillId)
    {
        int spare = (LunarisHits(skillId) ? 1 : 0) + SpareFreezes(i);
        if (spare > 0) _spareFreezes[i] = spare;
        else _spareFreezes.Remove(i);
    }

    // "Gain {0} Darkness on Hit with Chaos Skills".
    private IEnumerable<byte[]> DarknessOnHit(uint skillId, double now) =>
        BagStat("gain_X_darkness_on_hit_with_chaos_skills") is > 0 and var gained && GemOf(skillId)?.Gem.Effect.Is("Chaos") == true ? GainDarkness(gained, now) : [];

    // "{0}% chance to gain Nature's Archon when your Plants Overgrow".
    private IEnumerable<byte[]> PlantOvergrew(double now) => Roll(BagStat("chance_%_to_gain_archon_of_nature_on_overgrowing_plant")) ? GainArchon(NatureArchon, now) : [];
}
