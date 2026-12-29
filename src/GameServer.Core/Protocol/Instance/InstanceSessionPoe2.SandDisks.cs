using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Sand Disks (build 27491293, action type 0x137a, class 0x142025050-0x142027e00, metadata/skills/sand_disk/sand_disk.geal). The client makes them
/// itself out of the skill's stat set with is_sand_disk_stat_set.
/// <list type="bullet">
/// <item>How many: sand_disk_number_of_disks_to_create, side by side 30 degrees apart, an odd one in the middle (0x1420258d0).</item>
/// <item>They leave at 70 cells a second, slower in equal steps until they stand at the end of their duration; the speed is taken anew every
/// 0.1 s (0x142027700). The area grows by sand_disk_final_area_of_effect_+%_final over that time
/// (0x1420279d0), the radius by the root of it (0x141c12c90).</item>
/// <item>sand_disk_movement_speed_+% makes them faster (0x142027764); sand_disk_area_of_effect_+% is one more increase of their area, for the set with
/// is_sand_disk_stat_set alone (0x142736a13). Both are the player's, from the passive tree.</item>
/// <item>An enemy in a disk is hit every sand_disk_hit_frequency_ms; the disks of one use share that wait (0x1420267d5).</item>
/// <item>Sandblast's (sand_disks_attach_to_source_object_instead) stays on the player and takes the place of the one he has. Every other
/// disk made meanwhile makes it last longer, 10 % of its duration for each metre of that disk's radius, up to twice as long (0x141dd3ac0).</item>
/// <item>Who throws them: Sandblast; Sand Scour and Gladiator's Prowess with the Frenzy Charge they consumed; the sword's own attack from Sand
/// Stance.</item>
/// <item>Sand of the Dunes raises one where an enemy is heavily stunned; it stays there (sand_disks_do_not_move).</item>
/// <item>Cyclone begun from Sand Stance: one every cyclone_sand_coating_disk_frequency_ms for cyclone_empower_duration_ms (0x141d258c0, 0x141d26230),
/// each 60 degrees on from the last, or at an enemy within 45 degrees of that way (0x141d268a0, cyclone.geal).</item>
/// </list>
/// </summary>
/// <remarks>Inferred: a disk stops at a wall; the radius that lengthens Sandblast is the disk's at its start. That Sand Stance's
/// coating lasts the common duration, that the nearest enemy is the one aimed at, and that the first disk goes where the player aims. Perforate's:
/// InstanceSessionPoe2.BloodSlashes.cs. Blade Plunge's: InstanceSessionPoe2.BladePlunge.cs. Not here: disks that return.</remarks>
public sealed partial class InstanceSessionPoe2
{
    private const string BlackguardEffect = "WeaponmasterTriggeredBladePillarPlayer", SandDiskEffect = "SandDiskPlayer";
    private const string SandblastEffect = "SandblastPlayer", DiskSet = "is_sand_disk_stat_set", DiskOnPlayer = "sand_disks_attach_to_source_object_instead",
        DiskBothHands = "sand_disks_use_both_hands_while_dual_wielding", DiskGrowth = "sand_disk_final_area_of_effect_+%_final", SandVortexBuff = "sand_vortex";

    /// <summary>disk_spread_angle, base_speed and speed_update_tick_ms.</summary>
    public const double DiskSpreadDegrees = 30, DiskCellsPerSecond = 70, DiskSpeedEvery = 0.1;
    private const double DiskStep = 1 / 30.0;

    internal sealed class SandDisk(AttackUse use, int set, (double X, double Y) at, double angle, double start, double seconds, Func<double, double> radius, Dictionary<int, double> again)
    {
        public AttackUse Use => use;
        public int Set => set;
        public (double X, double Y) At = at;
        public double Angle => angle;
        public double Start = start;
        public double Seconds => seconds;           // what it moves and grows over
        public double Radius(double now) => radius(1 + (int)(use.Value(set, DiskGrowth) * Math.Clamp((now - Start) / seconds, 0, 1)) / 100.0);
        public Dictionary<int, double> Again => again;
        public bool OnPlayer => use.Has(set, DiskOnPlayer);
        public int Extended;                        // percent of its duration
        public double Until => Start + seconds * (1 + Extended / 100.0);
        public double Speed, SpeedAt = start, Moved = start;
        public bool Stopped;
    }

    internal readonly List<SandDisk> _sandDisks = [];

    /// <summary>The Sand Disks at <paramref name="now"/>: where, how large and until when.</summary>
    public IReadOnlyList<((double X, double Y) At, double Radius, double Until)> SandDisks(double now)
    {
        lock (_lock) return [.. _sandDisks.Select(d => (d.OnPlayer ? Walk.Cell(now) : d.At, d.Radius(now), d.Until))];
    }

    /// <summary>The ways of so many disks beside each other, in degrees off the aim.</summary>
    public static double[] DiskWays(int count)
    {
        var ways = new List<double>();
        if (count % 2 == 1) ways.Add(0);
        for (int k = 0; k < count / 2; k++)
        {
            double off = DiskSpreadDegrees * (count % 2 == 1 ? k + 1 : k + 0.5);
            ways.AddRange([off, -off]);
        }
        return [.. ways];
    }

    // The set's and the player's own.
    private int DiskStat(AttackUse use, int set, string id) => use.Value(set, id) + PassiveStatBag().GetValueOrDefault(id);

    private int DiskArea(AttackUse use, int set) => use.Has(set, DiskSet) ? DiskStat(use, set, "sand_disk_area_of_effect_+%") : 0;

    private static int DiskSetOf(Poe2Gems.Effect effect) => effect.Sets is { } sets ? sets.ToList().FindIndex(s => s.Flags.Contains(DiskSet)) : -1;

    // At an attack's contact, when what it needs for its disks is known.
    private void FlingSand(AttackUse use, (int X, int Y) aim, double contact)
    {
        string effect = use.Gem.Effect.Id;
        int set = DiskSetOf(use.Gem.Effect);
        bool plain = use.SkillId == Poe2StartingSkills.WeaponAttackId;
        if (set <= 0 || !(plain || effect is SandblastEffect or "ChannelledSandScourPlayer" or "GladiatorsProwessPlayer")) return;
        ScheduleAction(contact, t =>
        {
            if (effect == SandblastEffect || (plain ? _usedSand && SandNotBlood() : _stanceCharge.Skill == use.SkillId && _stanceCharge.Count > 0))
                _stormMessages.AddRange(MakeDisks(use, set, Walk.Cell(t), Math.Atan2(aim.Y, aim.X), t));
        }, cancellable: true);
    }

    // "If multiple stances could be chosen when not Dual Wielding, Weapon Set 1 will prioritise Blood, and Weapon Set 2 will prioritise Sand."
    private bool SandNotBlood() => !_usedBlood || OffHandWeapon is { Weapon: not null } || _weaponSet == 1;

    /// <summary>sand_disk_orientation_offset and sand_disk_aim_assist (cyclone.geal), degrees.</summary>
    public const double CycloneDiskTurn = 60, CycloneDiskCone = 90;

    private void CoatCycloneInSand(SkillCastPoe2 cast)
    {
        if (cast.Gem is not { } gem || !_usedSand || !SandNotBlood() || _spin is not { } spin || TriggeredUse(cast.SkillId, gem, cast.Start) is not { } first) return;
        int set = DiskSetOf(gem.Effect);
        double every = first.Value(0, "cyclone_sand_coating_disk_frequency_ms") / 1000.0, until = cast.Start + first.Value(0, "cyclone_empower_duration_ms") / 1000.0;
        if (set <= 0 || every <= 0) return;
        double angle = Math.Atan2(cast.AimCell.Y - cast.From.Y, cast.AimCell.X - cast.From.X);
        Schedule(cast.Start + every, Fling);

        IEnumerable<byte[]> Fling(double now)
        {
            if (!ReferenceEquals(_spin, spin) || now > until || TriggeredUse(cast.SkillId, gem, now) is not { } use) return [];
            use = OfGround(InHand(use, now), now);     // its sets have the main one's "both weapons hit"
            var from = Walk.Cell(now);
            double way = angle, nearest = double.PositiveInfinity;
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (!MonsterAlive(i)) continue;
                var at = MonsterPosition(i, now);
                double to = Math.Atan2(at.Y - from.Y, at.X - from.X), away = SpellSegmentDistance(at, from, from);
                if (away >= nearest || Math.Abs(Math.IEEERemainder(to - angle, 2 * Math.PI)) > CycloneDiskCone / 2 * Math.PI / 180) continue;
                (way, nearest) = (to, away);
            }
            angle += CycloneDiskTurn * Math.PI / 180;
            Schedule(now + every, Fling);
            return MakeDisks(use, set, from, way, now);
        }
    }

    private List<byte[]> MakeDisks(AttackUse use, int set, (int X, int Y) from, double first, double now, Dictionary<int, double>? shared = null)
    {
        var sent = new List<byte[]>();
        int count = use.Value(set, "sand_disk_base_number_of_disks_to_create")
            + (use.Has(set, "sand_disks_unaffected_by_modifiers_to_number_of_disks") ? 0 : use.Value(set, "number_of_additional_sand_disks_to_create"));
        double seconds = use.Value(set, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        if (count <= 0 || seconds <= 0) return sent;
        double radius = SetRadius(use, set);
        Func<double, double> grown = more => SetRadius(use with { AreaMore = (int)Math.Round((100 + use.AreaMore) * more) - 100 }, set);
        var again = shared ?? [];
        bool own = use.Has(set, DiskOnPlayer), idle = _sandDisks.Count == 0;
        if (own) _sandDisks.RemoveAll(d => d.OnPlayer);
        else if (_sandDisks.FirstOrDefault(d => d.OnPlayer) is { } around)
        {
            double metres = radius / AreaCells(10) * count;
            int longer = Math.Min(around.Use.Value(around.Set, "sand_vortex_maximum_duration_+%_final_per_newly_created_disk_radius"),
                around.Extended + (int)(metres * around.Use.Value(around.Set, "sand_vortex_duration_+%_final_per_newly_created_disk_radius") + 1e-6));
            if (longer > around.Extended)
            {
                around.Extended = longer;
                sent.AddRange(ApplyBuff(PlayerId, SandVortexBuff, around.Until - now, now, around.Use.SkillId));
            }
        }
        foreach (double way in own ? [0] : DiskWays(count))
            _sandDisks.Add(new(use, set, from, first + way * Math.PI / 180, now, seconds, grown, again) { Speed = own ? 0 : DiskCellsPerSecond, Stopped = use.Has(set, "sand_disks_do_not_move") });
        if (own) sent.AddRange(ApplyBuff(PlayerId, SandVortexBuff, seconds, now, use.SkillId));
        if (idle) Schedule(now, StepDisks);
        return sent;
    }

    private IEnumerable<byte[]> StepDisks(double now)
    {
        var sent = new List<byte[]>();
        foreach (var d in _sandDisks.ToList())
        {
            if (now >= d.Until || _playerLife <= 0) { _sandDisks.Remove(d); continue; }
            if (!d.OnPlayer) MoveDisk(d, now);
            (double X, double Y) at = d.OnPlayer ? Walk.Cell(now) : d.At;
            double reach = d.Radius(now), wait = d.Use.Value(d.Set, "sand_disk_hit_frequency_ms") / 1000.0;
            var (min, max) = d.Use.Damage(d.Set);
            (int X, int Y) from = ((int)Math.Round(at.X), (int)Math.Round(at.Y));
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (!MonsterAlive(i) || d.Again.GetValueOrDefault(i, double.NegativeInfinity) > now + 1e-6 || SpellSegmentDistance(MonsterPosition(i, now), at, at) > reach + MonsterBody(i).TargetingSize) continue;
                // From when it was due, so that the steps do not make the wait longer.
                d.Again[i] = d.Again.TryGetValue(i, out double due) && now - due < DiskStep ? due + wait : now + wait;
                sent.AddRange(HitMonster(i, min, max, 0, from, melee: false, now, d.Use, d.Set));
            }
        }
        // On at the next hit that is due, when that comes before the next step.
        if (_sandDisks.Count > 0) Schedule(_sandDisks.SelectMany(d => d.Again.Values).Where(due => due > now + 1e-6).Append(now + DiskStep).Min(), StepDisks);
        return sent;
    }

    // "You cannot gain Glory for a Skill while any instance of that Skill is active."
    private bool SandVortex => _sandDisks.Any(d => d.OnPlayer);

    private void MoveDisk(SandDisk d, double now)
    {
        double t = d.Moved;
        d.Moved = now;
        while (!d.Stopped && t < now - 1e-9)
        {
            if (t >= d.SpeedAt - 1e-9)
            {
                d.Speed = DiskCellsPerSecond * (1 + DiskStat(d.Use, d.Set, "sand_disk_movement_speed_+%") / 100.0) * Math.Max(0, 1 - (d.SpeedAt - d.Start) / d.Seconds);
                d.SpeedAt += DiskSpeedEvery;
            }
            double step = Math.Min(now, d.SpeedAt) - t;
            var to = (X: d.At.X + Math.Cos(d.Angle) * d.Speed * step, Y: d.At.Y + Math.Sin(d.Angle) * d.Speed * step);
            if (_walkable?.Invoke((int)Math.Round(to.X), (int)Math.Round(to.Y)) == false) d.Stopped = true;
            else d.At = to;
            t += step;
        }
    }

    // ---- Blades of the Blackguard ----

    // A slam landed: "Your Slams Trigger Blades of the Blackguard to erupt at their target location".
    private void BlackguardBlades(AttackUse slam, SkillHit hit, double now)
    {
        if (slam.Gem.Effect.Is("Triggered") || SocketedSkill(BlackguardEffect) is not uint skill || GemOf(skill) is not { } g) return;
        var bag = PassiveStatBag();
        int each = bag.GetValueOrDefault("weaponmaster_trigger_buried_blade_once_every_X_meters_squared_of_slam_area");
        int most = bag.GetValueOrDefault("weaponmaster_skills_can_only_trigger_up_to_X_buried_blades");
        if (each <= 0 || most <= 0) return;
        double radius = Math.Max(0, hit.Radius - AreaSlack), units = radius / AreaCells(1);
        int blades = Math.Clamp((int)(Math.PI * units * units / each), 1, most);
        for (int k = 0; k < blades; k++)
        {
            if (AttackCast(skill, now) is not { } cast || !CooldownReady(cast, now) || TriggeredUse(skill, g.Gem, now) is not { } use) return;
            StartCooldown(cast with { Start = now, Triggered = true });
            double angle = _random.NextDouble() * 2 * Math.PI, far = k == 0 ? 0 : Math.Sqrt(_random.NextDouble()) * radius;
            var cell = (hit.Centre.X + (int)Math.Round(Math.Cos(angle) * far), hit.Centre.Y + (int)Math.Round(Math.Sin(angle) * far));
            _stormMessages.AddRange(RaiseBladeOf(use, skill, g.Gem, cell, now));
        }
    }

    // Sand of the Dunes (Slumborn Cunning): "Trigger a Sand Disk when you Heavy Stun a target".
    private void SandOfTheDunes(int i, double now)
    {
        if (PassiveStatBag().GetValueOrDefault("weaponmaster_trigger_sand_disk_on_heavy_stunning_enemy") == 0
            || SocketedSkill(SandDiskEffect) is not uint skill || GemOf(skill) is not { } g) return;
        var at = MonsterCell(i, now);
        Schedule(now, t =>
        {
            if (_playerLife <= 0 || TriggeredUse(skill, g.Gem, t) is not { } use || !Rolled(use.Value(0, "weaponmaster_trigger_sand_disk_on_heavy_stun_%_chance") / 100.0)) return [];
            return [.. MakeDisks(use, 0, at, 0, t), .. ShowTriggered(skill, g.Gem, at)];
        });
    }

    // ---- Wind Blades ----

    /// <summary>The Wind Blades on the i-th monster.</summary>
    public int WindBladesOn(int i) => MonsterWindBlades(i).Count;

    // Eroding Sands: "Sand Disks created by Supported Skills Break {0} Armour on Hit".
    private static int SandDiskBreaks(AttackUse use, int set) => use.Has(set, "is_sand_disk_stat_set") ? use.Modifiers.Stat("support_sand_disk_break_X_armour_on_hit") : 0;

    // What a hit inflicts beside its supports: the set's own, and Maraketh Artefacts' "Hits from your Sand Disks inflict {0} Wind Blade".
    private int OwnWindBlades(AttackUse? use, int set) => use is null || use.Actor is not null ? 0 : use.Value(set, "apply_x_wind_blade_stacks_on_hit")
        + (use.Has(set, "is_sand_disk_stat_set") ? PassiveStatBag().GetValueOrDefault("sand_disk_apply_x_wind_blade_stacks_on_hit") : 0);
}
