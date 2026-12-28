using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Divinity (1.0, Immaculate Adherence): a pool made of the converted energy shield that skills cost instead of mana or life. The client
/// holds it in the Life component's pool +0x380, pool 5 of S→C LifeUpdate, and builds it from maximum_divinity, divinity_recovery_per_minute
/// and no_divinity_recovery. The maximum is the sheet's (Poe2CharacterStats), the cost Poe2PassiveStats.DivinityCost.
/// Its regeneration: the client's text (KeywordPopups Divinity) says 8 % per second, its calculator (0x14264bcf0, 0x14264bdb0) takes 800 %
/// a minute from its constants, 13.3 % per second. The server does as the calculator, which the client's own pool runs on.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>GameConstants row 138, DivinityInherentRegenPercentPerMinute.</summary>
    public const int DivinityRegenerationPercentPerMinute = 800;

    internal int _playerDivinity, _maximumDivinity;
    private int _divinityOwed;      // InstanceSessionPoe2.MovedPool: a swap that lowers and raises the maximum gives nothing
    private double _divinityFrom = double.NaN, _divinityFraction;

    public int PlayerDivinity { get { lock (_lock) return _playerDivinity; } }
    public int MaximumDivinity { get { lock (_lock) return _maximumDivinity; } }

    private byte[] DivinityUpdate() => InstanceCombatPoe2.LifeUpdate(PlayerId, _playerDivinity, InstanceCombatPoe2.DivinityPool);

    // The maximum of a new sheet: what is in the pool moves with it, as the ward's.
    private IEnumerable<byte[]> MoveDivinity(Poe2CharacterStats.Sheet sheet)
    {
        int before = _playerDivinity, maximum = _maximumDivinity;
        _playerDivinity = MovedPool(_playerDivinity, _maximumDivinity, sheet.MaximumDivinity, sheet.MaximumDivinity, ref _divinityOwed);
        _maximumDivinity = sheet.MaximumDivinity;
        return _playerDivinity != before || _maximumDivinity != maximum ? [DivinityUpdate()] : [];
    }

    internal IEnumerable<byte[]> FillDivinity()
    {
        (_playerDivinity, _divinityOwed) = (_maximumDivinity, 0);
        return _maximumDivinity > 0 ? [DivinityUpdate()] : [];
    }

    private void SpendDivinity(int cost, uint skillId, List<byte[]> sent)
    {
        if (cost <= 0) return;
        _playerDivinity -= cost;
        measure?.Emit("pool", observationTime, PlayerId, PlayerId, new { pool = "divinity", cause = "cost", before = _playerDivinity + cost,
            after = _playerDivinity, maximum = _maximumDivinity, cost }, skillId);
        sent.Add(DivinityUpdate());
    }

    /// <summary>The regeneration a minute, to the nearest.</summary>
    internal int DivinityPerMinute(double now) => S(CombatStatsLocked(now), "no_divinity_recovery") != 0 ? 0
        : (int)Math.Round(_maximumDivinity * DivinityRegenerationPercentPerMinute / 100.0, MidpointRounding.AwayFromZero);

    private IEnumerable<byte[]> DivinityTick(double now)
    {
        double from = double.IsNaN(_divinityFrom) ? now : _divinityFrom;
        _divinityFrom = now;
        if (_maximumDivinity > 0 && _playerDivinity >= _maximumDivinity) _divinityOwed = 0;   // full: as ForgiveFullPools
        if (_playerDivinity >= _maximumDivinity || _playerLife <= 0) { _divinityFraction = 0; return []; }
        double all = _divinityFraction + Math.Max(0, now - from) * DivinityPerMinute(now) / 60.0;
        int give = (int)Math.Floor(all + 1e-9);
        _divinityFraction = all - give;
        if (give <= 0) return [];
        _playerDivinity = Math.Min(_maximumDivinity, _playerDivinity + give);
        return [DivinityUpdate()];
    }
}
