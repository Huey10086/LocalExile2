using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Ordnance and Scrap Collector (build 27491293). The keyword: "Ordnance can be used to bypass the cooldown of Grenade and Trap Skills.
/// Maximum of 3"; it lasts 20 s (GameConstants BaseMaximumOrdnance, BaseOrdnanceDurationMs). The client counts it among the uses of a
/// skill with skill_is_grenade_skill or skill_throws_trap (0x14229d380 gives them bypass type 4, 0x14222e750 reads current_ordnance) and,
/// as with a warcry's charge, takes one only when no use is free, which starts the running cooldown anew (0x14222e9b0, 0x1422a504e).
/// Scrap Collector: each detonation of a grenade or trap leaves Scraps by its chance (every whole 100 % one for certain); four become one
/// Ordnance. Inferred: gaining Ordnance starts its 20 s anew for all, as with charges; at the maximum the Scraps are kept (at most 30, the
/// buff's own limit) until one is spent.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ScrapCollectorEffect = "ScrapCollectorPlayer", ScrapBuff = "scrap_part", OrdnanceBuff = "ordnance";
    public const int BaseMaximumOrdnance = 3, ScrapLimit = 30;
    public const double OrdnanceSeconds = 20;

    private int _scraps, _ordnance;
    private double _ordnanceUntil;

    /// <summary>The Scraps and the Ordnance the player has.</summary>
    public (int Scraps, int Ordnance) Ordnance(double now) { lock (_lock) return (_scraps, OrdnanceNow(now)); }

    private int OrdnanceNow(double now) => now < _ordnanceUntil ? _ordnance : 0;

    private int MaximumOrdnance() => BaseMaximumOrdnance + PassiveStatBag().GetValueOrDefault("maximum_ordnance_+")
        + (StatsWhileOn(ScrapCollectorEffect)?.GetValueOrDefault("skill_buff_grants_maximum_ordnance_+") ?? 0);

    private static bool UsesOrdnance(Poe2Gems.Gem? gem) => gem is not null && (gem.Is("Grenade") || gem.Is("ThrowsTrap"));

    // Whether an Ordnance pays for a use of the skill that has none left.
    private bool OrdnancePays(uint skillId, double now) => OrdnanceNow(now) > 0 && UsesOrdnance(GemOf(skillId)?.Gem);

    // A grenade or a trap of the player went off.
    private void LeaveScraps((int X, int Y) cell, double now)
    {
        if (StatsWhileOn(ScrapCollectorEffect) is not { } stats || SocketedSkill(ScrapCollectorEffect) is not uint skill) return;
        double seconds = stats.GetValueOrDefault("base_remnant_duration_ms") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        for (int n = Chances(stats.GetValueOrDefault("surpassing_chance_%_to_gain_x_scrap_part_remnants_on_grenade_or_trap_detonation")); n > 0; n--)
            LeaveRemnant(cell, seconds, skill, now, GainScrap, look: new(RemnantKindPoe2.Parts));
    }

    private IEnumerable<byte[]> GainScrap(double now)
    {
        _scraps = Math.Min(ScrapLimit, _scraps + 1);
        return AssembleOrdnance(now);
    }

    private List<byte[]> AssembleOrdnance(double now)
    {
        var sent = new List<byte[]>();
        int parts = StatsWhileOn(ScrapCollectorEffect)?.GetValueOrDefault("x_scrap_parts_become_1_ordnance") ?? 0, most = MaximumOrdnance();
        _ordnance = OrdnanceNow(now);
        int before = _ordnance;
        while (parts > 0 && _scraps >= parts && _ordnance < most) (_scraps, _ordnance) = (_scraps - parts, _ordnance + 1);
        if (_ordnance > before) _ordnanceUntil = now + OrdnanceSeconds;
        ShowOrdnance(sent, now);
        return sent;
    }

    private void SpendOrdnance(double now)
    {
        _ordnance = OrdnanceNow(now) - 1;
        _stormMessages.AddRange(AssembleOrdnance(now));
    }

    private void ShowOrdnance(List<byte[]> sent, double now)
    {
        sent.AddRange(_scraps > 0 ? ApplyBuff(PlayerId, ScrapBuff, double.PositiveInfinity, now, stacks: _scraps) : RemoveBuff(PlayerId, ScrapBuff));
        sent.AddRange(OrdnanceNow(now) is > 0 and var n ? ApplyBuff(PlayerId, OrdnanceBuff, _ordnanceUntil - now, now, stacks: n) : RemoveBuff(PlayerId, OrdnanceBuff));
    }

    // Both are lost on death (CancelOnDeath), what is over its time too.
    private IEnumerable<byte[]> OrdnanceTick(double now)
    {
        if (_scraps == 0 && _ordnance == 0) return [];
        if (_playerLife <= 0) (_scraps, _ordnance) = (0, 0);
        else if (_ordnance == 0 || now < _ordnanceUntil) return [];
        _ordnance = 0;
        return AssembleOrdnance(now);
    }
}
