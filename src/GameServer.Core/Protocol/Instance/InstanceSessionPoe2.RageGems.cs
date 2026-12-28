using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Berserk and Eternal Rage (1.0). Berserk: "strengthens your Rage, but causes you to lose Life while not losing Rage": 40 to 59 %
/// increased effect of Rage (rage_effect_+%), and of the maximum life, each minute, 6 % for each Rage (client 0x1427bf240:
/// life_loss_%_per_minute_per_rage_while_not_losing_rage times current_rage) while the loss of Rage is held off or there is none
/// (virtual_not_losing_rage, 0x1427d6be0). Eternal Rage: "you constantly regenerate Rage", 15 to 300 a minute.
/// Inferred: life lost is no damage (it passes the energy shield by and holds no Rage) and leaves one point.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BerserkEffect = "BerserkPlayer", EternalRageEffect = "EternalRagePlayer",
        BerserkLifeLoss = "life_loss_%_per_minute_per_rage_while_not_losing_rage";

    private double _berserkFrom = double.NaN, _berserkRest;

    private bool NotLosingRage(double now) => _rage > 0 && (now < _rageHeldUntil || RageStat("no_inherent_rage_loss") != 0);

    private IEnumerable<byte[]> RageGemsTick(double now)
    {
        double passed = double.IsNaN(_berserkFrom) ? 0 : now - _berserkFrom;
        _berserkFrom = now;
        var berserk = StatsWhileOn(BerserkEffect);
        List<byte[]> sent =
        [
            .. berserk is null ? GiveSpiritStats(BerserkEffect, now) : GiveSpiritStats(BerserkEffect, now,
                ("rage_effect_+%", Poe2Build.Stat(0x49dc), berserk.GetValueOrDefault("skill_base_rage_effect_+%_to_apply")),
                (BerserkLifeLoss, Poe2Build.Stat(0x22f2), berserk.GetValueOrDefault("skill_base_life_loss_%_per_minute_per_rage_while_not_losing_rage_to_apply"))),
            .. StatsWhileOn(EternalRageEffect) is { } eternal ? GiveSpiritStats(EternalRageEffect, now,
                ("base_rage_regeneration_per_minute", Poe2Build.Stat(0x2c54), eternal.GetValueOrDefault("ceaseless_rage_base_rage_regeneration_per_minute"))) : GiveSpiritStats(EternalRageEffect, now),
        ];
        int perRage = berserk is null ? 0 : RageStat(BerserkLifeLoss);
        if (perRage <= 0 || _playerLife <= 1 || LifeHeld || InScene(now) || !NotLosingRage(now)) return sent;
        _berserkRest += _maximumLife * (perRage * _rage / 100.0) / 60 * passed;
        int lost = Math.Min((int)_berserkRest, _playerLife - 1);
        if (lost <= 0) return sent;
        _berserkRest -= (int)_berserkRest;
        int before = _playerLife;
        _playerLife -= lost;
        LostLife(lost);
        measure?.Emit("pool", now, null, PlayerId, new { pool = "life", cause = "berserk", before, after = _playerLife, maximum = _maximumLife });
        sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
        return sent;
    }
}
