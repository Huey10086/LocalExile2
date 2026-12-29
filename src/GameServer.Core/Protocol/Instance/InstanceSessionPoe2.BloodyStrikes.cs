using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The sword's bloody strikes (build 27491293).
/// <para><b>Haemorrhage</b> (class BloodlossSlash 0x143889c90): a strike that hits a bleeding target sets off an explosion of the
/// last stat set round it (0x142003ec0 asks is_bleeding, 0x1420043a0), once a target and use (the list at +0x6e0); the explosion's
/// own hits set off none. It ruptures the bleeding by apply_ruptured_bleeding_as_%_of_physical_damage_dealt: KeywordPopups Rupture,
/// that much of the bleeding's damage, at most what is left, within 0.1 seconds and its time shorter by as much; a moving target or
/// an aggravated bleeding still doubles it. The explosion's set ignores that stat. Of several bleedings the one that deals its damage
/// is ruptured (ours).</para>
/// <para><b>Perforate</b> (class Perforate 0x1437888d8): the final strike's contact lets go a drill (0x141eefee0) at the clip's
/// contact position. It moves on at drill_speed, slowing down to nothing over drill_deceleration_time_ms (perforate.geal,
/// 0x141ef0680), and hits what is in the rectangle before it (0x141ef0830): as long as the set's area radius, 9 cells wide, 11 with a
/// two-handed weapon, each target every perforate_drill_hit_frequency_ms. That it is gone when it stands still is ours.</para>
/// The Blood Nova and the Sand Disks of the drill's first hits in Blood and Sand Stance: InstanceSessionPoe2.BloodSlashes.cs.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string Ruptures = "apply_ruptured_bleeding_as_%_of_physical_damage_dealt", HaemorrhageExplosion = "HaemorrhageExplodePlayer",
        FinalPerforation = "PerforateFinalStrikePlayer", Drill = "PerforateFinalStrikeDrillPlayer";
    private const double RuptureSeconds = 0.1;

    // After an attack's hit on a target that was bleeding, `physical` of whose damage was physical.
    private IEnumerable<byte[]> AfterBleedingHit(AttackUse use, int set, int i, double physical, double now)
    {
        var sent = new List<byte[]>();
        if (use.Value(set, Ruptures) is > 0 and var percent && _monsterLife[i] > 0) sent.AddRange(RuptureBleeding(use.SkillId, i, physical * percent / 100, now));
        int explosion = use.Count - 1;
        if (set < explosion && use.Id(explosion) == HaemorrhageExplosion && use.Erupted.Add(i))
            sent.AddRange(AttackArea(use, explosion, MonsterCell(i, now), SetRadius(use, explosion), now));
        return sent;
    }

    private IEnumerable<byte[]> RuptureBleeding(uint skillId, int i, double amount, double now)
    {
        var bleedings = _spellDots.Where(d => d.Monster == i && d.Key == "bleeding" && now < d.Until).ToList();
        if (bleedings.MaxBy(d => d.PerSecond * BleedingFactor(d, now)) is not { PerSecond: > 0 } dot || amount <= 0) return [];
        SettleDots(i, "bleeding", now);
        double seconds = Math.Min(dot.Until - now, amount / dot.PerSecond);
        int damage = (int)Math.Round(dot.PerSecond * seconds * BleedingFactor(dot, now) * DotTaken(dot, now));
        dot.Until -= seconds;
        if (damage > 0)
            Schedule(now + RuptureSeconds, t =>
            {
                if (!MonsterAlive(i)) return [];
                _bloodShare = 1;
                try { return DamageMonster(i, damage, t, mitigated: CombatRules, hit: false, pastShield: true).ToList(); }
                finally { _bloodShare = 0; }
            });
        double left = bleedings.Max(d => d.Until) - now;
        return left > 0 ? ApplyBuff(MonsterId(i), "bleeding", left, now, skillId) : RemoveBuff(MonsterId(i), "bleeding");
    }

    // ---- Perforate's drill ----

    /// <summary>perforate.geal: cells a second at first, how long it takes to stand still, its width in cells.</summary>
    public const double DrillSpeed = 90, DrillSeconds = 0.8, DrillWidth = 9, DrillWidthTwoHanded = 11;

    private sealed record DrillFlight(AttackUse Use, int Set, (double X, double Y) From, (double X, double Y) Way, double Far, double Start, double Length, double Width,
        bool Blood = false, bool Sand = false)
    {
        public Dictionary<int, double> Next { get; } = [];
    }

    private readonly List<DrillFlight> _drills = [];

    /// <summary>How far the drill has moved <paramref name="t"/> seconds after its start (cells).</summary>
    public static double DrillWay(double t) => (t = Math.Clamp(t, 0, DrillSeconds)) * DrillSpeed * (1 - t / (2 * DrillSeconds));

    private void ThrowDrill(AttackUse use, int struck, int? part, (int X, int Y) from, (int X, int Y) aim, double contact, double seconds)
    {
        if (use.Id(struck) != FinalPerforation) return;
        int set = Enumerable.Range(0, use.Count).FirstOrDefault(k => use.Id(k) == Drill);
        double far = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        if (set == 0 || far == 0) return;
        (double X, double Y) way = (aim.X / far, aim.Y / far);
        // The clip's contact position (model units, x across, -y ahead), turned the way it strikes.
        var at = PlayerClips.Contact(ClassRow.ObjectType, ReadiedClip(use.Gem.Effect.Id)!, MainHand?.Stance, OffHand?.Stance, seconds, partIndex: part).Timing?.ContactAt;
        var start = at is { } own && Scaled((own.X, own.Y), use.Gem.Effect.Id) is var p && Poe2Projectiles.Facing(from, (from.X + aim.X, from.Y + aim.Y)) is { } facing
            ? (X: from.X + (p.X * Math.Cos(facing) - p.Y * Math.Sin(facing)) / UnitsPerCell, Y: from.Y + (p.X * Math.Sin(facing) + p.Y * Math.Cos(facing)) / UnitsPerCell)
            : (X: (double)from.X, Y: (double)from.Y);
        bool two = Poe2PassiveStats.TwoHandedMeleeWeapon(MainHandBase?.Wieldable ?? 0);
        double length = SetRadius(use, set) * (two ? Math.Sqrt(1 + use.Value(set, "perforate_area_of_effect_+%_final_with_two_handed_weapon") / 100.0) : 1);
        // It stops at a wall.
        double open = 0;
        while (open < DrillWay(DrillSeconds) && _walkable?.Invoke((int)Math.Round(start.X + way.X * (open + 1)), (int)Math.Round(start.Y + way.Y * (open + 1))) != false) open++;
        ScheduleAction(contact, t => _drills.Add(new(use, set, start, way, open, t, length, two ? DrillWidthTwoHanded : DrillWidth,
            _usedBlood && BloodNotSand(), _usedSand && !(_usedBlood && BloodNotSand()))), cancellable: true);
    }

    private IEnumerable<byte[]> DrillTick(double now)
    {
        if (_drills.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var d in _drills.ToList())
        {
            if (now >= d.Start + DrillSeconds) { _drills.Remove(d); continue; }
            double moved = Math.Min(d.Far, DrillWay(now - d.Start));
            var (min, max) = d.Use.Damage(d.Set);
            (int X, int Y) cell = ((int)Math.Round(d.From.X + d.Way.X * moved), (int)Math.Round(d.From.Y + d.Way.Y * moved));
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || d.Next.GetValueOrDefault(i, double.NegativeInfinity) > now) continue;
                var at = MonsterCell(i, now);
                double dx = at.X - d.From.X, dy = at.Y - d.From.Y, size = MonsterBody(i).TargetingSize;
                double along = dx * d.Way.X + dy * d.Way.Y - moved, across = Math.Abs(dy * d.Way.X - dx * d.Way.Y);
                if (along < -size || along > d.Length + size || across > d.Width / 2 + size) continue;
                bool first = !d.Next.ContainsKey(i);
                d.Next[i] = now + d.Use.Value(d.Set, "perforate_drill_hit_frequency_ms") / 1000.0;
                sent.AddRange(HitMonster(i, min, max, 0, cell, melee: false, now, d.Use, d.Set));
                if (first) sent.AddRange(CoatedDrill(d, at, now));
            }
        }
        return sent;
    }
}
