using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Savage Fury (SavageFuryPlayer, client name wild_beast): while its reservation is on, "Gain 1 Fury on Attack Hit, no more than once per
/// Skill use", at most wild_beast_maximum_energy. Its second effect (SavageFuryActivePlayer, used from the skill bar) turns all of it into a
/// frenzy of base_skill_effect_duration (0.5 s) for each Fury: Onslaught, wild_beast_damage_+%_final and a loss of life that never kills.
/// "The frenzy ends immediately if you return to human form. You cannot gain Fury while in a frenzy."
/// <para>Open: "forcing you into animal form". The client takes the form from an entry of the weapon set in the Actor (0x141dc3270) that this
/// server does not send; without one its table lookup finds no row (0x1428f31c0 with 9) and the form stays. So it stays here too.</para>
/// <para>Ours: the Fury is lost when the reservation ends and with death.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SavageFury = "SavageFuryPlayer", SavageFrenzy = "SavageFuryActivePlayer", FuryBuff = "wild_beast_storage", FrenzyBuff = "wild_beast_frenzy";

    private int _fury;
    private (double Until, int LifePerMinute, double Onslaught)? _frenzy;
    private double _frenzyPaid, _frenzyOwed;

    /// <summary>The player's Fury.</summary>
    public int Fury { get { lock (_lock) return _fury; } }

    /// <summary>Until when the frenzy lasts; null without one.</summary>
    public double? FrenzyUntil { get { lock (_lock) return _frenzy?.Until; } }

    // An attack of the player's own hit. The Fury's buff carries a list whose content is not decoded, so ApplyBuff keeps it from the client.
    private IEnumerable<byte[]> GainFury(AttackUse use, double now)
    {
        if (_frenzy is not null || use.ByTotem || use.Actor is not null || use.Once.Fury || StatsWhileOn(SavageFury) is not { } stats) return [];
        use.Once.Fury = true;
        int next = Math.Min(stats.GetValueOrDefault("wild_beast_maximum_energy"), _fury + stats.GetValueOrDefault("wild_beast_energy_per_hit"));
        if (next == _fury) return [];
        _fury = next;
        return ApplyBuff(PlayerId, FuryBuff, double.PositiveInfinity, now, stacks: _fury, inPlace: true);
    }

    private IEnumerable<byte[]> LoseFury()
    {
        if (_fury == 0) return [];
        _fury = 0;
        return RemoveBuff(PlayerId, FuryBuff);
    }

    private IEnumerable<byte[]> BeginFrenzy(SkillCastPoe2 cast, double now)
    {
        if (cast.Gem is not { } gem || _fury <= 0 || _frenzy is not null) return [];
        var stats = SkillCooldownPoe2.SkillStats(gem, cast.Level);
        double given = _fury * stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * ModifiersOf(cast).DurationMultiplier, seconds = BuffSeconds(FrenzyBuff, given);
        int loss = stats.GetValueOrDefault("wild_beast_life_lost_%_per_minute_nonlethal");
        List<byte[]> sent = [.. LoseFury(), .. ApplyBuff(PlayerId, FrenzyBuff, seconds, now, cast.SkillId, real: true),
            .. GiveSpiritStats(FrenzyBuff, now, ("damage_+%_final_from_wild_beast", Poe2Build.Stat(0x5d7e), stats.GetValueOrDefault("wild_beast_damage_+%_final")))];
        double onslaught = 0;
        if (_supportBuffs.GetValueOrDefault(OnslaughtBuff) < now + seconds)
        {
            sent.AddRange(GrantOnslaught(given, now));
            onslaught = _supportBuffs.GetValueOrDefault(OnslaughtBuff);
        }
        (_frenzy, _frenzyPaid, _frenzyOwed) = ((now + seconds, loss, onslaught), now, 0);
        return sent;
    }

    private IEnumerable<byte[]> EndFrenzy(double now)
    {
        if (_frenzy is not { } on) return [];
        _frenzy = null;
        List<byte[]> sent = [.. RemoveBuff(PlayerId, FrenzyBuff), .. GiveSpiritStats(FrenzyBuff, now)];
        // Its own Onslaught goes with it; a longer one given since stays.
        if (on.Onslaught > now && _supportBuffs.GetValueOrDefault(OnslaughtBuff) == on.Onslaught)
        {
            _supportBuffs.Remove(OnslaughtBuff);
            sent.AddRange([.. RemoveBuff(PlayerId, OnslaughtBuff), .. GiveSpiritStats(OnslaughtBuff, now)]);
        }
        return sent;
    }

    private IEnumerable<byte[]> FrenzyTick(double now)
    {
        if (_fury > 0 && (_playerLife <= 0 || !PersistentOn(SavageFury))) return LoseFury();
        if (_frenzy is not { } on) return [];
        double passed = Math.Max(0, Math.Min(now, on.Until) - _frenzyPaid);
        _frenzyPaid = now;
        var sent = new List<byte[]>();
        if (_playerLife > 0 && !LifeHeld && !InScene(now))
        {
            _frenzyOwed += _maximumLife * (on.LifePerMinute / 100.0) / 60 * passed;
            int due = (int)(_frenzyOwed + 1e-9), lost = Math.Min(due, _playerLife - 1);
            _frenzyOwed -= due;
            if (lost > 0) sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife -= lost));
        }
        if (now >= on.Until || _playerLife <= 0) sent.AddRange(EndFrenzy(now));
        return sent;
    }
}
