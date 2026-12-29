using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Waves of blood (build 27491293, class 0x142004b90, metadata/skills/blood_slash/blood_slash.geal): blood_slash_number_of_waves of them side by side
/// 30 degrees apart like Sand Disks, or all round (blood_slash_nova). Each runs as far as the set's area radius in half a second, fast at first (the
/// share of the way is 1 - (1 - t)³, 0x1420055c0), and hits what comes within the secondary radius of its way. The waves of one use hit an enemy
/// once between them (0x142005e80).
/// <para>Perforate's drill, let go from Blood Stance, makes five all round each target it hits for the first time; from Sand Stance two Sand
/// Disks 35 degrees to either side of its way (0x141ef0c50). Cyclone begun from Blood Stance sends one each
/// cyclone_blood_coating_wave_frequency_ms, less with attack speed, 72 degrees on from the last (0x141d26630); its waves hit an enemy once in each
/// stroke (0x141d25e70).</para>
/// </summary>
/// <remarks>Inferred: Cyclone's coating lasts cyclone_empower_duration_ms, as its Sand; the gem's own attack speed is no part of what shortens
/// its waves' interval. Open: the second drill with two weapons, which takes the second stance's coating.</remarks>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>blood_wave_duration_ms and blood_wave_angle_per_wave.</summary>
    public const double BloodWaveSeconds = 0.5, CycloneBloodTurn = 72;
    private const double BloodWaveStep = 1 / 30.0;
    private const string PerforateNova = "PerforateFinalStrikeBloodSlashPlayer", PerforateDisks = "PerforateFinalStrikeMiniSandPlayer", CycloneBlood = "CycloneBloodPlayer", ArcticBlood = "ArcticCycloneBloodPlayer";

    /// <summary>The share of its way a wave has run after so many seconds.</summary>
    public static double BloodWaveWay(double seconds) => 1 - Math.Pow(1 - Math.Clamp(seconds / BloodWaveSeconds, 0, 1), 3);

    private double SecondaryRadius(AttackUse use, int set) =>
        AreaCells(SkillModifiers.Radius(use.Value(set, "active_skill_base_secondary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier));

    private static int SetNamed(AttackUse use, string id) => Enumerable.Range(1, Math.Max(0, use.Count - 1)).FirstOrDefault(s => use.Id(s) == id);

    // As SandNotBlood: Blood Stance's gain is taken.
    private bool BloodNotSand() => !_usedSand || OffHandWeapon is { Weapon: not null } || _weaponSet == 0;

    // The waves of one use from a place; `struck` are the enemies they have hit.
    private void SlashBlood(AttackUse use, int set, (double X, double Y) from, double angle, HashSet<int> struck, double now)
    {
        int count = use.Value(set, "blood_slash_number_of_waves");
        if (count <= 0) return;
        double[] ways = use.Has(set, "blood_slash_nova") ? [.. Enumerable.Range(0, count).Select(k => 360.0 * k / count)] : DiskWays(count);
        double far = SetRadius(use, set), wide = SecondaryRadius(use, set);
        Schedule(now, t => Run(0, t));

        IEnumerable<byte[]> Run(double done, double t)
        {
            double share = BloodWaveWay(t - now + BloodWaveStep);
            var sent = new List<byte[]>();
            var (min, max) = use.Damage(set);
            foreach (double way in ways)
            {
                double a = angle + way * Math.PI / 180, x = Math.Cos(a) * far, y = Math.Sin(a) * far;
                (double X, double Y) start = (from.X + x * done, from.Y + y * done), end = (from.X + x * share, from.Y + y * share);
                for (int i = 0; i < _monsters.Count; i++)
                {
                    if (!MonsterAlive(i) || struck.Contains(i)) continue;
                    var at = MonsterPosition(i, t);
                    double size = MonsterBody(i).TargetingSize;
                    // Only what is before the wave, not what is behind where it began.
                    if ((at.X - from.X) * Math.Cos(a) + (at.Y - from.Y) * Math.Sin(a) < -size || SpellSegmentDistance(at, start, end) > wide + size) continue;
                    struck.Add(i);
                    sent.AddRange(HitMonster(i, min, max, 0, ((int)Math.Round(start.X), (int)Math.Round(start.Y)), melee: false, t, use, set));
                }
            }
            if (share < 1 - 1e-9) Schedule(t + BloodWaveStep, u => Run(share, u));
            return sent;
        }
    }

    // What the drill makes of its first hit on a target.
    private List<byte[]> CoatedDrill(DrillFlight d, (double X, double Y) at, double now)
    {
        double angle = Math.Atan2(d.Way.Y, d.Way.X);
        if (d.Blood && SetNamed(d.Use, PerforateNova) is > 0 and var nova) SlashBlood(d.Use, nova, at, angle, [], now);
        else if (d.Sand && SetNamed(d.Use, PerforateDisks) is > 0 and var disks)
        {
            double off = d.Use.Value(d.Set, "sand_coated_perforate_creates_sand_disks_at_X_degrees_offset_on_first_hit") * Math.PI / 180;
            var from = ((int)Math.Round(at.X), (int)Math.Round(at.Y));
            var again = new Dictionary<int, double>();
            return [.. MakeDisks(d.Use, disks, from, angle + off, now, again), .. MakeDisks(d.Use, disks, from, angle - off, now, again)];
        }
        return [];
    }

    private HashSet<int> _cycloneBlood = [];     // whom the waves of this stroke hit
    private double _cycloneBloodUntil;

    private void CoatCycloneInBlood(SkillCastPoe2 cast)
    {
        if (_usedBlood && BloodNotSand()) BleedCyclone(cast, cast.Start, Math.Atan2(cast.AimCell.Y - cast.From.Y, cast.AimCell.X - cast.From.X));
    }

    // The waves from `start`, for as long as the stance or Blood Ground empowers it.
    private void BleedCyclone(SkillCastPoe2 cast, double start, double angle)
    {
        if (start < _cycloneBloodUntil || cast.Gem is not { } gem || _spin is not { } spin || TriggeredUse(cast.SkillId, gem, start) is not { } first) return;
        int set = Math.Max(SetNamed(first, CycloneBlood), SetNamed(first, ArcticBlood));
        double plain = (MainHandBase?.Weapon?.AttackMs ?? 0) / 10.0 / (100 + (cast.Combat?.AttackSpeed ?? 0)), every = first.Value(set, "cyclone_blood_coating_wave_frequency_ms") / 1000.0;
        if (set <= 0 || every <= 0) return;
        if (plain > 0 && cast.Seconds > 0) every *= cast.Seconds / plain;
        double until = _cycloneBloodUntil = start + first.Value(0, "cyclone_empower_duration_ms") / 1000.0;
        Schedule(start + every, Wave);

        IEnumerable<byte[]> Wave(double now)
        {
            if (!ReferenceEquals(_spin, spin) || now > until || TriggeredUse(cast.SkillId, gem, now) is not { } use) return [];
            use = OfGround(InHand(use, now), now);     // its sets have the main one's "both weapons hit"
            SlashBlood(use, set, Walk.Cell(now), angle, _cycloneBlood, now);
            angle += CycloneBloodTurn * Math.PI / 180;
            Schedule(now + every, Wave);
            return [];
        }
    }
}
