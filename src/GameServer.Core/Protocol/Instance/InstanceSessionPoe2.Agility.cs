namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Agility (1.0, Surefooted Sigil): "a Buff that grants you the benefits of Sprinting while active. The Buff lasts until you move 6
/// metres" (KeywordPopups Agility). BuffDefinitions row 3450 grants base_get_sprinting_benefits and base_move_speed_+%_from_agility; the
/// client walks by the higher of that and the sprint's own speed (0x14263d370), which Unwavering Stance halves.
/// Inferred: its speed is the sprint's 50 % ("the benefits of Sprinting"; the buff's value is in no table), and the skills which "leap into
/// the air" are those of the skill type Jumping. Not a sprint: no turn limit, and a hit does not fell the player. What counts "while
/// sprinting" without the client's get_sprinting_benefits (charges, Rage) stays the sprint's.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>base_get_sprinting_benefits and base_move_speed_+%_from_agility (Stats rows 28367 and 28369, from one).</summary>
    public static uint SprintBenefitsStat => Poe2Build.Stat(28368);
    public static uint MoveSpeedFromAgilityStat => Poe2Build.Stat(28370);
    private const string AgilityBuff = "agility", AgilityStat = "grant_agility_for_X_units_travelled_on_landing";

    private double _agilityLeft;   // cells still to move
    private bool _agilityShown;
    private (double X, double Y)? _agilityAt;   // null: not counted yet, the landing itself is no movement of the buff's
    private double _agilityFrom;

    /// <summary>Whether the player has Agility.</summary>
    public bool Agile { get { lock (_lock) return _agilityLeft > 0; } }

    private bool SprintBenefits => _sprinting || _agilityLeft > 0;

    private void LandsAgile(World.Poe2Gems.Gem gem, double at)
    {
        if (gem.Is("Jumping") && World.Poe2PassiveStats.Enabled && S(PassiveStatBag(), AgilityStat) > 0) Schedule(at, GainAgility);
        if (gem.Is("Jumping")) Schedule(at, ThunderousLanding);
    }

    private IEnumerable<byte[]> GainAgility(double now)
    {
        if (_playerLife <= 0 || S(PassiveStatBag(), AgilityStat) is not (> 0 and var units)) return [];
        (_agilityLeft, _agilityAt, _agilityFrom, _agilityShown) = (AreaCells(units), null, now, true);   // anew: BuffDefinitions MergeMode 2
        ForgetCombatStats();
        SyncWalkSpeed(now);
        return [.. ShowBuff(PlayerId, AgilityBuff, double.PositiveInfinity, now), .. SheetUpdate(SprintStats(_sprinting))];
    }

    private IEnumerable<byte[]> AgilityTick(double now)
    {
        if (_agilityLeft <= 0 || now <= _agilityFrom) return [];
        var at = Walk.Position(now);
        if (_agilityAt is { } last) _agilityLeft -= Math.Sqrt((at.X - last.X) * (at.X - last.X) + (at.Y - last.Y) * (at.Y - last.Y));
        _agilityAt = at;
        if (_agilityLeft > 1e-9 && _playerLife > 0) return [];
        _agilityLeft = 0;
        ForgetCombatStats();
        SyncWalkSpeed(now);
        var stats = SprintStats(_sprinting);   // with the two stats at 0, once
        _agilityShown = false;
        return [.. RemoveBuff(PlayerId, AgilityBuff), .. SheetUpdate(stats)];
    }
}
