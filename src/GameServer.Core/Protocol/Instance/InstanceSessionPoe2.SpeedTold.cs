using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The speed the client gives its objects (PORTING-POE2.md, "Slows and the client's speed"). It walks each at base × (1 + 0xed / 10000) ×
/// (1 + 0xc1b / 100) (build 27491293, 0x1422003a0) and plays its actions by 0xc1b as well, and it works neither out from a buff: it takes the two
/// as they were sent. A slow told as its buff alone (Maim, Hinder, Chill, Temporal Chains, grounds) slowed the object on the server only: the lab's
/// maimed centaur went 37 cells a second where the server had it at 26.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>virtual_action_speed_+%: what chill, Temporal Chains and Overencumbrance come to (0x142793040); of walks and actions.</summary>
    public static uint ActionSpeedStat => Poe2Build.Stat(0xc1b);

    /// <summary>Whether the client is told the speed its monsters, minions and the player have now (env <c>Game_POE2_SPEED_TOLD</c>, on unless "0").</summary>
    public bool SpeedTold { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPEED_TOLD") != "0";

    private const double SpeedToldSeconds = 0.1;     // ours: how often the speeds are looked at
    private const int SpeedStep = 100;               // ours, permyriad: a slow that grows without a stop is told in steps of a percent
    private double _nextSpeeds;

    // What the client was told of the monsters whose speed is not that of their creation.
    private readonly Dictionary<int, (int Move, int Action)> _speedTold = [];

    // The two stats that give `factor` together, `action` of it being action speed.
    private static (int Move, int Action) SpeedStats(double factor, double action)
    {
        int percent = (int)Math.Round((action - 1) * 100, MidpointRounding.AwayFromZero);
        return ((int)Math.Round((factor / Math.Max(0.01, 1 + percent / 100.0) - 1) * 10000, MidpointRounding.AwayFromZero), percent);
    }

    // The movement speed its creation carries (permyriad), which the server's own base speed has in it.
    private static int CreatedMove(Poe2Monster m) =>
        m.Object.ExtraStats.Where(s => s.Key == Poe2CharacterStats.MovementVelocityPermyriad).Select(s => s.Value).FirstOrDefault();

    private static bool SameSpeed((int Move, int Action) a, (int Move, int Action) b, int rest) =>
        a == b || a.Action == b.Action && Math.Abs(a.Move - b.Move) < SpeedStep && b.Move != rest;

    private (int Move, int Action) MonsterSpeedNow(int i, double now) => SpeedTold
        ? SpeedStats((1 + CreatedMove(_monsters[i]) / 10000.0) * MonsterMoveSpeed(i, now), MonsterActionSpeed(i, now))
        : (CreatedMove(_monsters[i]) + AuraStat(i, "base_movement_velocity_+%") * 100, 0);

    private (int Move, int Action) MinionSpeedNow(Minion m, double now) => SpeedTold
        ? SpeedStats((1 + CreatedMove(m.Monster) / 10000.0) * MinionMoveMore(m, now), 1 - MinionChill(m, now)) : (CreatedMove(m.Monster), 0);

    // The i-th monster's speed, when it is no longer what the client was told.
    private IEnumerable<byte[]> TellMonsterSpeed(int i, double now)
    {
        if (_dormant[i] || _monsterLife[i] <= 0) { _speedTold.Remove(i); yield break; }     // made anew when it comes back
        if (_daemons.Contains(i)) yield break;
        int rest = CreatedMove(_monsters[i]);
        var (told, speed) = (_speedTold.GetValueOrDefault(i, (rest, 0)), MonsterSpeedNow(i, now));
        if (SameSpeed(told, speed, rest)) yield break;
        _speedTold[i] = speed;
        if (SpeedTold && told.Item2 != speed.Action) RepaceBoss(i, (100.0 + told.Item2) / (100 + speed.Action), now);
        yield return InstanceCombatPoe2.StatsUpdate(MonsterId(i), SpeedList(speed));
        var s = _monsterStates[i];
        if (SpeedTold && _monsters[i].Variety is { MovementSpeed: > 0 } variety)
            s.Walk.Pace(variety.MovementSpeed * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now), now);
    }

    // The player's action speed is one of its states' stats (StateStats); its movement speed is in the sheet.
    private IEnumerable<byte[]> SpeedTick(double now)
    {
        if (now < _nextSpeeds || !InWorld) yield break;
        _nextSpeeds = now + SpeedToldSeconds;
        for (int i = 0; i < _monsters.Count; i++)
            foreach (var m in TellMonsterSpeed(i, now)) yield return m;
        foreach (var m in _minions.Where(m => m.Life > 0))
        {
            int rest = CreatedMove(m.Monster);
            var (told, speed) = (m.SpeedTold ?? (rest, 0), MinionSpeedNow(m, now));
            if (SameSpeed(told, speed, rest)) continue;
            m.SpeedTold = speed;
            foreach (var update in InstanceCombatPoe2.StatsUpdate(m.Id, m.Monster.Object.WeaponSets, SpeedList(speed))) yield return update;
            if (SpeedTold) m.Walk.Pace(MinionWalkSpeed(m, now), now);
        }
    }

    // A slow that begins or ends in the middle of a boss's action: what is left of it takes that many times as long, on the client from the moment it is told.
    // (Recorded, our client: chilled during it the Executioner's combo lasted 4.04 s for 3.25, and every later action came late by it.)
    // His hits already due keep their times.
    private void RepaceBoss(int i, double longer, double now)
    {
        var s = _monsterStates[i];
        if (!_bosses.TryGetValue(i, out var b) || b.ActsUntil is not { } until || until <= now || s.FreeAt < until - 1e-6) return;
        double more = (until - now) * (longer - 1);
        if (s.NextDecision >= until - 1e-6) s.NextDecision += more;
        s.FreeAt += more;
        b.ActsUntil = until + more;
        if (b.ChangingUntil >= until - 1e-6) b.ChangingUntil += more;
        if (s.ClipMove is { Done: false } run) run.Rate /= longer;
    }

    private static (uint Key, int Value)[] SpeedList((int Move, int Action) speed) =>
        [(Poe2CharacterStats.MovementVelocityPermyriad, speed.Move), (ActionSpeedStat, speed.Action)];
}
