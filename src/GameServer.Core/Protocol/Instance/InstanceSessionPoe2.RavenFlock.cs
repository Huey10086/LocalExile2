using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Spiralling Conspiracy (SummonSpiralingConspiracyPlayer, the Perching Staff's skill; build 27491293): "A flock of mist ravens circle you,
/// dealing damage over time in an area. … the flock as a whole is considered a single minion." The one minion is an undamageable monster
/// without an AI (MonsterVarieties row 2961).
/// <list type="bullet">
/// <item>Winged Entropy (its attackEffect 583): chaos and physical damage over time to the enemies round the player, 5 % more damage and
/// 5 % more area for each raven.</item>
/// <item>"A Raven joins the Flock every {0} seconds while a Rare or Unique enemy is in your Presence" and "for every {0} total Power of
/// enemies slain by you or your Minions", up to the 30 of BuffDefinitions row 3086 (tangmazu_raven).</item>
/// <item>Its Command, Mad Flight: 10 ravens leave, and for 5 seconds the ground between two mirrors ("Mirror width is 2.2 metres", "Length
/// between mirrors is 7 metres") is hit every 0.12 seconds.</item>
/// </list>
/// <para>The buff tangmazu_raven_flock shows on each monster in the area what it takes a minute. Ours: the mirrors stand on the line from the
/// player to the aim, half their length before and behind it; the minion walks beside the player at the player's pace (its own 8 would leave
/// it behind; the client draws the flock round the player).</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string FlockVariety = "Metadata/Monsters/Daemon/TangmazuRavensDaemon/TangmazuRavensDaemon", FlockEffect = "SummonSpiralingConspiracyPlayer",
        RavenBuff = "tangmazu_raven", FlockBuff = "tangmazu_raven_flock";

    /// <summary>The most ravens (BuffDefinitions row 3086's limit).</summary>
    public const int MostRavens = 30;

    /// <summary>How often the flock's area is looked at (seconds; ours).</summary>
    public const double FlockTickSeconds = 0.25;

    private int _ravens, _ravensTold;
    private double _ravenPower, _ravenSeconds, _flockAt;
    private readonly HashSet<int> _flocked = [];

    /// <summary>The ravens of the player's flock (tests, logs).</summary>
    public int Ravens { get { lock (_lock) return _ravens; } }

    private static bool IsFlock(Minion m) => m.Monster.VarietyId == FlockVariety;

    private Minion? Flock() => _minions.Find(m => IsFlock(m) && m.Life > 0);

    private void AddRavens(int n) => _ravens = Math.Clamp(_ravens + n, 0, MostRavens);

    private void RavensOnKill(int i)
    {
        if (Flock() is not { } flock || SkillStatBag(flock.SkillId).GetValueOrDefault("tangmazu_raven_added_to_your_flock_every_x_power_of_enemies_killed") is not (> 0 and var each)) return;
        _ravenPower += PowerOf(i);
        int come = (int)(_ravenPower / each);
        _ravenPower -= come * each;
        AddRavens(come);
    }

    private double FlockReach(Minion flock) => MinionReach(flock) * Math.Sqrt(1 + SkillStatBag(flock.SkillId).GetValueOrDefault("base_skill_area_of_effect_+%") / 100.0);

    private List<byte[]> FlockTick(double now)
    {
        var sent = new List<byte[]>();
        if (now < _flockAt) return sent;
        double passed = Math.Min(now - _flockAt + FlockTickSeconds, 2 * FlockTickSeconds);
        _flockAt = now + FlockTickSeconds;
        var flock = _playerLife > 0 ? Flock() : null;
        var player = Walk.Cell(now);
        if (flock is null) (_ravens, _ravenPower, _ravenSeconds) = (0, 0, 0);
        else if (SkillStatBag(flock.SkillId).GetValueOrDefault("tangmazu_raven_added_to_your_flock_every_x_msec_a_rare_or_unique_enemy_is_in_your_presence") is > 0 and var every
            && Enumerable.Range(0, _monsters.Count).Any(i => MonsterAlive(i) && _monsters[i].Object.Rarity >= MonsterRarity.Rare && Distance(MonsterCell(i, now), player) <= PresenceCells()))
        {
            _ravenSeconds += passed;
            int come = (int)(_ravenSeconds * 1000 / every + 1e-9);
            _ravenSeconds -= come * every / 1000.0;
            AddRavens(come);
        }
        if (_ravens != _ravensTold)
        {
            _ravensTold = _ravens;
            sent.AddRange(_ravens == 0 ? RemoveBuff(PlayerId, RavenBuff) : ApplyBuff(PlayerId, RavenBuff, double.PositiveInfinity, now, flock!.SkillId, stacks: _ravens));
        }
        var aura = flock?.Monster.Kit?.Own?.Skill;
        double radius = aura is null ? 0 : AreaCells(aura.Stat("active_skill_base_area_of_effect_radius")) * FlockReach(flock!)
            * Math.Sqrt(1 + aura.Stat("flock_area_of_effect_+%_final_per_tangmazu_raven_in_owners_flock") * _ravens / 100.0) + AreaSlack;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (aura is not { Dot: { } dot } || !MonsterAlive(i) || !InArea(i, player, radius, now))
            {
                if (_flocked.Remove(i)) sent.AddRange(HideBuff(MonsterId(i), FlockBuff, now));
                continue;
            }
            double PerSecond(string type) => dot.PerMinute.GetValueOrDefault(type) * Poe2BossesLate.SpellBase(new Poe2BossesLate.StatSet("", dot.Be, dot.Inc, Growth: dot.Growth), flock!.Monster.Level)
                / Poe2BossesLate.DotDivisor * (1 + aura.Stat("flock_damage_over_time_+%_final_per_tangmazu_raven_in_owners_flock") * _ravens / 100.0) * MinionDamageMoreOn(flock, i, now);
            var (chaos, physical) = (PerSecond("chaos"), PerSecond("physical"));
            if (_flocked.Add(i)) sent.AddRange(ShowBuff(MonsterId(i), FlockBuff, double.PositiveInfinity, now, values: [(int)Math.Round(chaos * 60), (int)Math.Round(physical * 60)]));
            Provoke(i, flock!.Id);
            sent.AddRange(SpellAddDot(i, "flock:Chaos", chaos, now + FlockTickSeconds * 1.5, now));
            sent.AddRange(SpellAddDot(i, "flock:Physical", physical, now + FlockTickSeconds * 1.5, now));
        }
        return sent;
    }

    private int RavensForFlight(HandSkill hand) => HandStats(hand).Stats.GetValueOrDefault("command_skill_consumes_x_stacks_of_tangmazu_raven_to_use");

    private bool FlightReady() => HandRules.FirstOrDefault(r => r.Reservation == FlockEffect) is { } rule && HandSkillOf(rule) is { } hand && _ravens >= RavensForFlight(hand);

    // The ground between the mirrors, hit at each tick of its time.
    private IEnumerable<byte[]> MadFlight(Minion by, MinionCommand skill, (int X, int Y) aim, HandSkill hand, double now)
    {
        if (_ravens < RavensForFlight(hand)) return [];
        AddRavens(-RavensForFlight(hand));
        double reach = FlockReach(by), half = AreaCells(skill.Stat("active_skill_base_secondary_area_of_effect_radius")) * reach / 2,
            wide = AreaCells(skill.Stat("active_skill_base_area_of_effect_radius")) * reach / 2;
        var from = Walk.Cell(now);
        double away = Distance(from, aim), dx = away > 0 ? (aim.X - from.X) / away : 1, dy = away > 0 ? (aim.Y - from.Y) / away : 0;
        double each = Math.Max(1, skill.Stat("tangmazu_mad_flight_damage_tick_delay_ms")) / 1000.0, seconds = skill.Stat("base_skill_effect_duration") / 1000.0;
        for (int k = 1; k * each <= seconds + 1e-9; k++)
            Schedule(now + k * each, t => by.Life > 0 && _minions.Contains(by) ? MoveHits(by, skill.Skill.Id, Between(t), skill.Damage, t, command: true) : []);
        return [];

        List<int> Between(double t) =>
        [
            .. Enumerable.Range(0, _monsters.Count).Where(i =>
            {
                if (!MonsterAlive(i)) return false;
                var c = MonsterCell(i, t);
                double size = MonsterBody(i).TargetingSize, along = (c.X - aim.X) * dx + (c.Y - aim.Y) * dy, across = (c.X - aim.X) * dy - (c.Y - aim.Y) * dx;
                return Math.Abs(along) <= half + size && Math.Abs(across) <= wide + size;
            }),
        ];
    }
}
