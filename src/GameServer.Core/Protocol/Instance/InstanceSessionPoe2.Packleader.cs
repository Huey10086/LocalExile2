using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Packleader (Alpha's Howl), by its text (KeywordPopups Packleader):
/// <list type="bullet">
/// <item>"You cannot have Non-Pack Companions", and "any number of different Packs" (can_have_unlimited_pack_companions);</item>
/// <item>"Companions do not attack Enemies unless you Command them to, or you have used a Melee Attack Recently";</item>
/// <item>"Companions gain 6% more Damage for each Melee Attack you've used in past 8 seconds, up to 30%"
/// (pack_companion_damage_+%_final_per_parent_melee_attack and its _max).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const double PackSeconds = 8;
    private readonly List<double> _meleeUses = [];

    private bool Packleader => WornFlag("you_have_packleader_buff");

    // An attack the player starts: of the last eight seconds each melee one counts. The weapon's plain attack is melee unless it shoots.
    private void NoteMeleeUse(IReadOnlyCollection<string>? types, double start)
    {
        if (!(types is null ? MainHand is not { Attack.Projectile: true } : types.Contains("Melee"))) return;
        _meleeUses.RemoveAll(at => at <= start - PackSeconds);
        if (!_meleeUses.Contains(start)) _meleeUses.Add(start);
    }

    private bool PackWaits(Minion m, double now) => m is { Companion: true, Focus: < 0 } && Packleader && !_meleeUses.Any(at => at <= now && now - at < RecentlySeconds);

    private double PackleaderMore(Minion m, double now) => CompanionStat(m, "pack_companion_damage_+%_final_per_parent_melee_attack") is not 0 and var each
        ? 1 + Math.Min(CompanionStat(m, "pack_companion_damage_+%_final_per_parent_melee_attack_max"), each * _meleeUses.Count(at => at <= now && now - at < PackSeconds)) / 100.0 : 1;
}
