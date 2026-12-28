using System.Buffers.Binary;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Blade Vortex (build 27491293, the client's class with table 0x1436b6f40, blade_vortex.geal): while it is channelled, every attack time takes
/// the Impales of one enemy (0x141cc0ad0) and makes a blade of them that circles the player until its hits are used up.
/// <list type="bullet">
/// <item>Whom: an enemy with Impale in the radius (0x141cc13d0), drawn with a weight of 50 for one not taken from yet down to 1 for the one
/// taken from most often; a corpse only when no living enemy has any. The main set's hit takes the Impales, by the common rule.</item>
/// <item>A blade circles at 540 degrees a second on an ellipse of 15 and 13 units (up to a tenth more or less) round the player, and that
/// turns by 5 degrees a second (0x141cc2190). It strikes what comes within 7 units of its way, one enemy at most every half revolution, with the
/// second set, 100 % more for each Impale beyond the first.</item>
/// <item>Each hit takes 1 of its 5 to 8, against normal and magic monsters 0.35. The storm ends 30 s after its last new blade.</item>
/// <item>A new blade flies 0.2 s from where it was made to its place.</item>
/// </list>
/// <para>The storm begins at the contact event of the start clip, which lasts channel_start_duration_as_%_of_use_time, and the first extraction comes
/// one attack time after that (0x141cc06b0, 0x141cc0ad0).</para>
/// <para>Ours: the segment and the angle of a new blade are drawn at random; the weapon's own blade, which circles while the channel lasts, strikes with the second set like one of a single Impale. Open: Electrified,
/// Spectral and poisoned blades (the server has no such Impales), what the hands' order does with two weapons, and the hits of a blade on its
/// way to its place.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BladeVortexEffect = "BladeVortexPlayer";

    // blade_vortex.geal: "extraction_weight_prev_hit", "blade_hit_delay_modifier", "storm_time_out_ms", "wave_duration_ms", "storm_rotation_speed",
    // "storm_range_max_variance_pluspercent_final", "main_hand_blade_spawn_offset".
    private const int ExtractionWeight = 50, WeaponBladeAngle = 270;
    // Where in the start clip its contact event stands, which begins the storm (blade_vortex.atl: 275.6 of 416 ms; 0x141cc06b0).
    private const double VortexContact = 0.2755836844444275 / 0.416;
    private const double BladeAgain = 0.5, StormTimeOut = 30, BladeFlies = 0.2, StormTurns = 5, BladeVariance = 0.1, StormStep = 1 / 30.0;

    private sealed class VortexBlade(double angle, double range, double turn, double left, double more, double from)
    {
        public double Angle = angle, Left = left;
        public readonly double Range = range, Turn = turn, More = more, From = from;   // From: when it is in its place
        public readonly Dictionary<int, double> Again = [];
        public bool Weapon;
        public ImpaleExtraction Of;       // what it was made from
    }

    private sealed class BladeStorm(uint skill, double now)
    {
        public readonly uint Skill = skill;
        public readonly double Began = now;
        public double LastBlade = now, Stepped = now;
        public bool Channelled = true;
        public readonly List<VortexBlade> Blades = [];
        public readonly Dictionary<int, int> Taken = [];     // extractions by enemy
    }

    private BladeStorm? _bladeStorm;
    private double _strokeUntil;     // the end of the channel's stroke in progress

    /// <summary>The blades that circle the player, the weapon's own not among them.</summary>
    public int VortexBlades { get { lock (_lock) return _bladeStorm?.Blades.Count(b => !b.Weapon) ?? 0; } }

    static partial void RegisterBladeVortex(SkillRegistryPoe2 registry) =>
        registry.Add(BladeVortexEffect, new SkillBehaviourPoe2((s, cast) => s.ChannelBlades(cast))
        {
            Echo = false, WhileMoving = true, Release = (s, cast) => s.StopBlades(cast),
        });

    private IEnumerable<byte[]> ChannelBlades(SkillCastPoe2 cast)
    {
        if (cast.Gem is not { } gem) yield break;
        if (!cast.Repeat)
        {
            _spin = cast;
            yield return StartPlayerAction(cast.From.X, cast.From.Y, cast.AimCell.X, cast.AimCell.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target);
        }
        else if (_playerAction is { } action && action.SkillId == cast.SkillId && _paceOpen)
            _playerAction = action with { End = cast.Start + cast.Seconds };
        _strokeUntil = cast.Start + cast.Seconds;
        double begins = cast.Seconds * UseShare(cast, "channel_start_duration_as_%_of_use_time") * VortexContact;
        // Neither is cancellable: the next stroke of the same channel begins before them and would take them away.
        if (!cast.Repeat)
            Schedule(cast.Start + begins, t =>
            {
                if (!ReferenceEquals(_spin, cast) || _clientActionSkill != cast.SkillId) return [];
                if (_bladeStorm is not { } storm || storm.Skill != cast.SkillId)
                {
                    _bladeStorm = storm = new(cast.SkillId, t);
                    StepStorm(storm, t + StormStep);
                }
                storm.Channelled = true;
                if (!storm.Blades.Any(b => b.Weapon))
                    storm.Blades.Add(new(WeaponBladeAngle * Math.PI / 180, 1, 0, double.PositiveInfinity, 1, t) { Weapon = true });
                return [];
            });
        Schedule(cast.Start + begins + cast.Seconds, t => _bladeStorm is { Channelled: true } storm && storm.Skill == cast.SkillId ? ExtractBlades(storm, gem, t) : []);
    }

    private IEnumerable<byte[]> StopBlades(SkillCastPoe2 cast)
    {
        if (_bladeStorm is { } storm) EndBladeChannel(storm);
        return StopSpin(cast);
    }

    private static void EndBladeChannel(BladeStorm storm)
    {
        storm.Channelled = false;
        storm.Blades.RemoveAll(b => b.Weapon);
    }

    private List<byte[]> ExtractBlades(BladeStorm storm, Poe2Gems.Gem gem, double now)
    {
        var sent = new List<byte[]>();
        if (TriggeredUse(storm.Skill, gem, now) is not { } use) return sent;
        var from = Walk.Cell(now);
        double reach = SetRadius(use, 0);
        for (int n = Math.Max(1, use.Value(0, "blade_vortex_number_of_extractions_per_use_time")); n > 0; n--)
        {
            var living = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && MonsterImpales(i, now).Count > 0 && InArea(i, from, reach, now)).ToList();
            if (living.Count > 0)
            {
                int most = Math.Max(1, living.Max(storm.Taken.GetValueOrDefault));
                int Weight(int i) => (int)Math.Round(ExtractionWeight + (1.0 - ExtractionWeight) * storm.Taken.GetValueOrDefault(i) / most);
                int draw = _random.Next(living.Sum(Weight)), struck = living[^1];
                foreach (int i in living)
                {
                    if (draw < Weight(i)) { struck = i; break; }
                    draw -= Weight(i);
                }
                storm.Taken[struck] = storm.Taken.GetValueOrDefault(struck) + 1;
                var cell = MonsterCell(struck, now);
                var (min, max) = use.Damage(0);
                _extractions.Clear();
                sent.AddRange(HitMonster(struck, min, max, use.Combat?.Hits is [var hit, ..] ? hit.Stun : 0, from, melee: false, now, use, 0));
                if (_extractions is [var of, ..]) sent.AddRange(NewBlade(storm, gem, use, of, cell, now));
                _extractions.Clear();
            }
            else if (AllCorpses(now).FirstOrDefault(c => _impales.TryGetValue(c.Index, out var on) && on.Any(x => now < x.Until)
                && Distance(from, c.Cell) <= reach + MonsterBody(c.Index).TargetingSize) is { } corpse)
            {
                int most = use.Value(0, "blade_vortex_remove_up_to_X_impale_stacks_from_corpses");
                var taken = new List<DamageType>();
                foreach (var x in _impales[corpse.Index].OrderByDescending(x => x.Stored).Take(most).ToList())
                {
                    _impales[corpse.Index].Remove(x);
                    taken.Add(x.Type);
                }
                if (taken.Count > 0)
                    sent.AddRange(NewBlade(storm, gem, use, new(taken.Count, taken.Contains(DamageType.Chaos), taken.Contains(DamageType.Lightning),
                        HasBuff(MonsterId(corpse.Index), "poison", now)), corpse.Cell, now));
            }
        }
        return sent;
    }

    private IEnumerable<byte[]> NewBlade(BladeStorm storm, Poe2Gems.Gem gem, AttackUse use, ImpaleExtraction of, (int X, int Y) made, double now)
    {
        int segments = Math.Max(1, use.Value(1, "blade_vortex_number_of_segments")), segment = _random.Next(segments);
        double angle = _random.NextDouble() * 2 * Math.PI;
        storm.Blades.Add(new(angle, 1 + BladeVariance * (2 * _random.NextDouble() - 1), segment * Math.PI / segments,
            use.Value(1, "blade_vortex_maximum_number_of_hits_per_blade"), 1 + (of.Count - 1) * use.Value(1, "blade_vortex_damage_+%_final_per_additional_impale_extracted") / 100.0, now + BladeFlies) { Of = of });
        storm.LastBlade = now;
        if (Untried.Contains(VortexBladesShown))
            yield return InstanceSkillsPoe2.DetachedActionEvent(PlayerId, (ushort)gem.Effect.Action, storm.Skill, _clientSequence, 0, BladeData(segment, (float)angle, of.Count, made));
    }

    /// <summary>What the client reads of a new blade (0x1415e97d0), all of it little-endian: u16 segment, f32 angle, u8 the off hand's, u16, u8 its
    /// look, f32 seconds until it is in its place, i32 x and y where it was made. Inferred: the u16 is the number of its Impales.</summary>
    internal static byte[] BladeData(int segment, float angle, int impales, (int X, int Y) made)
    {
        var data = new byte[22];
        BinaryPrimitives.WriteUInt16LittleEndian(data, (ushort)segment);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(2), angle);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(7), (ushort)impales);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(10), (float)BladeFlies);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(14), made.X);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(18), made.Y);
        return data;
    }

    private void StepStorm(BladeStorm storm, double at) => Schedule(at, now =>
    {
        if (_bladeStorm != storm) return [];
        // A channel that another action or a stun ended is not let go.
        if (storm.Channelled && now > _strokeUntil + 2 * StormStep) EndBladeChannel(storm);
        bool over = !storm.Channelled && (storm.Blades.Count == 0 || now - storm.LastBlade >= StormTimeOut);
        if (over || _playerLife <= 0 || GemOf(storm.Skill)?.Gem is not { } gem || TriggeredUse(storm.Skill, gem, now) is not { } use)
        {
            _bladeStorm = null;
            return [];
        }
        var sent = TurnBlades(storm, gem, use, now);
        StepStorm(storm, now + StormStep);
        return sent;
    });

    private List<byte[]> TurnBlades(BladeStorm storm, Poe2Gems.Gem gem, AttackUse use, double now)
    {
        var kinds = new Dictionary<ImpaleExtraction, AttackUse?>();
        var sent = new List<byte[]>();
        double speed = use.Value(1, "blade_vortex_blade_rotation_degrees_per_second") * Math.PI / 180, turned = speed * (now - storm.Stepped);
        if (speed <= 0) return sent;
        double wide = AreaCells(use.Value(1, "active_skill_base_secondary_area_of_effect_radius")), high = AreaCells(use.Value(1, "active_skill_base_tertiary_area_of_effect_radius"));
        double grows = use.Modifiers.RadiusMultiplier, blade = AreaCells(use.Value(1, "active_skill_base_area_of_effect_radius")) * grows;
        double storms = StormTurns * Math.PI / 180 * (now - storm.Began), often = 2 * Math.PI / speed * BladeAgain;
        double lasting = Math.Max(0, 1 + use.Value(1, "blade_vortex_blade_hits_vs_normal_and_magic_monsters_use_+%_durability") / 100.0);
        var centre = Walk.Cell(now);
        storm.Stepped = now;
        foreach (var b in storm.Blades.ToList())
        {
            (double X, double Y) Place(double angle)
            {
                double x = Math.Cos(angle) * wide * grows * b.Range, y = Math.Sin(angle) * high * grows * b.Range, turn = b.Turn + storms;
                return (centre.X + x * Math.Cos(turn) - y * Math.Sin(turn), centre.Y + x * Math.Sin(turn) + y * Math.Cos(turn));
            }
            var was = Place(b.Angle);
            var goes = Place(b.Angle += turned);
            if (now < b.From) continue;
            for (int i = 0; i < _monsters.Count && b.Left > 0; i++)
            {
                if (!MonsterAlive(i) || b.Again.GetValueOrDefault(i) > now || AsideOf(MonsterCell(i, now), was, goes) > blade + MonsterBody(i).TargetingSize) continue;
                b.Again[i] = now + often;
                var kind = b.Of with { Count = 0 };
                if (!kinds.TryGetValue(kind, out var blow)) kinds[kind] = blow = kind == default ? use : TriggeredUse(storm.Skill, gem, now, with: u => OfImpale(u, kind));
                if (blow is null) return sent;
                var (min, max) = blow.Damage(1);
                sent.AddRange(HitMonster(i, (int)Math.Round(min * b.More), (int)Math.Round(max * b.More), 0, centre, melee: false, now, blow, 1));
                b.Left -= _monsters[i].Object.Rarity is MonsterRarity.Normal or MonsterRarity.Magic ? lasting : 1;
            }
        }
        storm.Blades.RemoveAll(b => b.Left <= 0);
        return sent;
    }

    // How far a cell is from the way between two points.
    private static double AsideOf((int X, int Y) cell, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        double share = length == 0 ? 0 : Math.Clamp(((cell.X - a.X) * dx + (cell.Y - a.Y) * dy) / length, 0, 1);
        double x = cell.X - a.X - share * dx, y = cell.Y - a.Y - share * dy;
        return Math.Sqrt(x * x + y * y);
    }
}
