using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's Blood Ground (KeywordPopups BloodGround: "deals Physical damage over time to enemies standing in it, and lasts 4 seconds by
/// default") and the passive nodes on it, client build 27491293:
/// <list type="bullet">
/// <item>Blade Plunge used from Blood Stance leaves a pool round each Buried Blade its fissures end in, "for as long as you hold the Skill"
/// (gems.json BladePlungeBloodGroundPlayer: radius, duration, physical damage a minute, art variation);</item>
/// <item>"Increases and reductions to Magnitude of Bleeding also apply to Blood Ground damage over time": in the one sum with the increases of
/// physical damage over time (0x1426cc2b0);</item>
/// <item>Satiated (BuffDefinitions 3593; KeywordPopups Satiated): up to 10, eight seconds, 2 % of damage gained as physical and 1 % maximum life
/// each; one more each interval on the ground, and Onslaught at ten;</item>
/// <item>Blood Fever (3598; KeywordPopups BloodFever): a share of the maximum life a second as Corrupted Blood, which damage over time then
/// does not consume;</item>
/// <item>"Enemies you kill on Blood Ground have a {0}% chance to explode, dealing a tenth of their maximum Life as Physical Damage": as the other
/// explosions on a kill (InstanceSessionPoe2.KillExplosions.cs), of which none is shown.</item>
/// </list>
/// Inferred: Blood Fever lasts while the enemy stands on the ground; the first Satiated comes after the first interval, which starts anew when
/// the player steps off. Not here: the blood pools of Sand Disks and of slams on corpses, which are other skills' (<see cref="LeaveBloodGround"/>
/// lays them), and the client's hidden buff on_blood_ground.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BloodGround = "Blood", BloodFeverBuff = "blood_fever", SatiatedBuff = "satiated", PlungePools = "blood:plunge";

    /// <summary>KeywordPopups Satiated: the most stacks, how long they last, and what each gives.</summary>
    public const int MostSatiated = 10, SatiatedPhysicalPercent = 2, SatiatedLifePercent = 1;
    public const double SatiatedSeconds = 8;

    private bool _plungeBloody;          // the plunge under way was used from Blood Stance
    private int _satiated;
    private double _satiatedUntil, _satiatedNext = double.NaN, _bloodFeverAt = double.NaN;
    private readonly HashSet<int> _bloodFevered = [];

    /// <summary>How many Satiated the player has.</summary>
    public int Satiated { get { lock (_lock) return _satiated; } }

    // A skill's stat set that leaves Blood Ground at a cell: its messages. `key`: what ends it early (EndBloodGround).
    private IEnumerable<byte[]> LeaveBloodGround(AttackUse use, int set, (int X, int Y) cell, string key, double now)
    {
        double perMinute = use.Combat?.Sets?.FirstOrDefault(s => s.Set == set)?.Dot.GetValueOrDefault("physical") ?? 0;
        if (perMinute <= 0) return [];
        double perSecond = perMinute / 60 * SkillDotFactor(AttackOffence(use.SkillId, now), Poe2DamageType.Physical, spell: false, projectile: false,
            area: use.Has(set, "is_area_damage"), more: BleedingOnBloodGround());
        return AddGround(new GroundSpecPoe2(BloodGround, use.Value(set, "ground_blood_art_variation"), (cell.X, cell.Y), SetRadius(use, set),
            use.Value(set, "base_skill_effect_duration") / 1000.0 * GroundDuration(use.Modifiers), Hostile: false, Dot: [(Poe2DamageType.Physical, perSecond)], Key: key, Limit: int.MaxValue) { Grows = GroundGrowth(use.Modifiers, 0, 0) }, now);
    }

    private int BleedingOnBloodGround()
    {
        var stats = PassiveStatBag();
        return S(stats, "bleeding_effect_+%_also_applies_to_blood_ground_physical_damage_over_time") == 0 ? 0 : Poe2HitStats.EffectIncrease(AilmentPoe2.Bleed, id => S(stats, id));
    }

    // The plunge's fissure ended in a blade.
    private IEnumerable<byte[]> PoolRoundBlade(AttackUse use, (int X, int Y) cell, double now) =>
        _plungeBloody && _plunge is not null && use.Gem.Effect.Id == BladePlungePoe2.Effect ? LeaveBloodGround(use, BladePlungePoe2.BloodPool, cell, PlungePools, now) : [];

    private List<byte[]> EndBloodGround(string key, double now) => [.. _grounds.Where(g => g.Spec.Key == key).ToList().SelectMany(g => EndGround(g, now, fade: true))];

    private bool OnBloodGround((double X, double Y) at, double now) => _grounds.Any(g => g.Spec.Type == BloodGround && !g.Spec.Hostile && now < g.Ends && Covers(g, at, now));

    internal bool MonsterOnBloodGround(int i, double now) => _grounds.Count > 0 && OnBloodGround(MonsterPosition(i, now), now);

    private IEnumerable<byte[]> BloodGroundTick(double now)
    {
        if (_satiated == 0 && _bloodFevered.Count == 0 && !_grounds.Any(g => g.Spec.Type == BloodGround && !g.Spec.Hostile)) { _satiatedNext = _bloodFeverAt = double.NaN; return []; }
        return [.. SatiatedTick(now), .. BloodFeverTick(now)];
    }

    private IEnumerable<byte[]> SatiatedTick(double now)
    {
        var sent = new List<byte[]>();
        if (_satiated > 0 && (now >= _satiatedUntil || _playerLife <= 0))
        {
            _satiated = 0;
            sent.AddRange([.. RemoveBuff(PlayerId, SatiatedBuff), .. GiveSpiritStats(SatiatedBuff, now)]);
        }
        var cell = Walk.Cell(now);
        double every = BagStat("gain_stack_of_satiated_every_X_ms_while_on_blood_ground") / 1000.0;
        if (every <= 0 || _playerLife <= 0 || !OnBloodGround((cell.X, cell.Y), now)) { _satiatedNext = double.NaN; return sent; }
        if (double.IsNaN(_satiatedNext)) _satiatedNext = now + every;
        for (; now >= _satiatedNext; _satiatedNext += every)
        {
            double seconds = BuffSeconds(SatiatedBuff, SatiatedSeconds);
            _satiated = Math.Min(MostSatiated, _satiated + 1);
            _satiatedUntil = now + seconds;
            sent.AddRange(ApplyBuff(PlayerId, SatiatedBuff, seconds, now, stacks: _satiated, real: true));
            sent.AddRange(GiveSpiritStats(SatiatedBuff, now, ("non_skill_base_all_damage_%_to_gain_as_physical", 17449u, SatiatedPhysicalPercent * _satiated), ("maximum_life_+%", 0x77, SatiatedLifePercent * _satiated)));
            // "You have Onslaught while at maximum Satiated": for as long as they last.
            if (_satiated == MostSatiated && BagStat("gain_onslaught_while_at_maximum_stacks_of_satiated") != 0) sent.AddRange(GrantOnslaught(SatiatedSeconds, now));
        }
        return sent;
    }

    private IEnumerable<byte[]> BloodFeverTick(double now)
    {
        double passed = double.IsNaN(_bloodFeverAt) ? 0 : now - _bloodFeverAt;
        _bloodFeverAt = now;
        int perMinute = BagStat("blood_ground_applies_%_target_max_life_as_corrupted_blood_per_minute");
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            bool on = perMinute > 0 && MonsterAlive(i) && MonsterOnBloodGround(i, now);
            if (on && _bloodFevered.Contains(i)) InflictCorruptedBlood(i, SpellMaximumLife(i) * perMinute / 100.0 / 60 * passed);
            if (on && _bloodFevered.Add(i)) sent.AddRange(ApplyBuff(MonsterId(i), BloodFeverBuff, double.PositiveInfinity, now, values: [perMinute]));
            else if (!on && _bloodFevered.Remove(i)) sent.AddRange(RemoveBuff(MonsterId(i), BloodFeverBuff));
        }
        return sent;
    }
}
