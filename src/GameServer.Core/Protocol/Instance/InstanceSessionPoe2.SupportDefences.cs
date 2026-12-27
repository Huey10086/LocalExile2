using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class SkillModifiers
{
    internal bool NatureExchange;
    internal int GuardOnStun, GuardOnHeavy, GuardDurationMs;
    internal int FieryDurationMs;
    internal Poe2Gems.Gem? FieryGem;

    internal bool ApplyDefensiveSupport(string stat, int value)
    {
        switch (stat)
        {
            case "consume_enemy_freeze_to_trigger_morrigan_ward":
                NatureExchange |= value > 0;
                ConsumesFreeze |= value > 0;
                return true;
            case "gain_X_guard_on_stun": GuardOnStun += value; return true;
            case "gain_X_guard_on_heavy_stun": GuardOnHeavy += value; return true;
            case "guard_on_stun_guard_duration_ms": GuardDurationMs = Math.Max(GuardDurationMs, value); return true;
            case "support_fiery_demise_base_buff_duration": FieryDurationMs = Math.Max(FieryDurationMs, value); return true;
            default: return false;
        }
    }
}

public sealed partial class InstanceSessionPoe2
{
    private int _supportGuard;
    private double _supportGuardUntil, _supportGuardDuration, _natureReady;
    private (int Min, int Max, double Until) _natureThorns, _fieryDemise;

    internal int SupportGuard(double now) => _supportGuardUntil > now ? _supportGuard : 0;
    internal (int Min, int Max) FieryBonus(double now) =>
        _fieryDemise.Until > now ? (_fieryDemise.Min, _fieryDemise.Max) : default;

    // Guard absorbs hits before the ordinary pools. Keep one instance, refreshing
    // the larger one proportionally to the discarded amount, capped at its duration.
    private void GainSupportGuard(int points, double seconds, double now)
    {
        if (points <= 0 || seconds <= 0 || _playerLife <= 0) return;
        points = (int)Math.Min(2L * _maximumLife, points);
        int current = SupportGuard(now);
        if (current > points)
        {
            _supportGuardUntil = Math.Min(now + _supportGuardDuration,
                _supportGuardUntil + _supportGuardDuration * points / current);
            return;
        }
        (_supportGuard, _supportGuardUntil, _supportGuardDuration) = (points, now + seconds, seconds);
    }

    private int SpendSupportGuard(int hit, double now)
    {
        int used = Math.Min(Math.Max(hit, 0), SupportGuard(now));
        _supportGuard -= used;
        return hit - used;
    }

    private IEnumerable<byte[]> ExchangeFreeze(SkillModifiers mods, uint skill, double now)
    {
        if (!mods.NatureExchange || now < _natureReady || !_gemTable.Triggers.TryGetValue(
                ("TriggeredMorrigansInsightPlayer", Math.Max(1, mods.SecondaryLevel)), out var effect) || effect.Guard <= 0)
            return [];
        // The triggered spell's own recovery and buff duration are both 8000 ms.
        _natureReady = now + 8;
        GainSupportGuard(effect.Guard, 8, now);
        _natureThorns = (effect.Min, effect.Max, now + 8);
        return ApplyBuff(PlayerId, "morrigan_ward_cold_thorns", 8, now, skill);
    }

    private sealed record FieryGrant(int Low, int High, double Seconds);
    private static FieryGrant? FireOnKill(SkillModifiers mods)
    {
        if (mods.FieryDurationMs <= 0 || mods.FieryGem is not { } gem) return null;
        var damage = gem.At(Math.Max(1, mods.SecondaryLevel))?.Combat?.Sets?.FirstOrDefault()?.Damage.GetValueOrDefault("fire");
        return damage is { Min: > 0 } d && d.Max >= d.Min ? new(d.Min, d.Max, mods.FieryDurationMs / 1000d) : null;
    }

    private FieryGrant? _finishingReward;
    private void FieryDeathReward(int target, double now)
    {
        var r = _spellDots.FirstOrDefault(d => d.Monster == target && d.Key == "ignite" && d.Until > now)?.Reward;
        if (r is null && _finishingIgnite.Item1 == target) r = _finishingReward;
        if (r is null) return;
        _fieryDemise = (r.Low, r.High, now + r.Seconds);
        Schedule(now, t => ApplyBuff(PlayerId, "fiery_demise", Math.Max(0, _fieryDemise.Until - t), t));
    }
}
