using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skills that lay hazards of their own (1.0): Spearfield and Bonespear Field (spears burst out of the ground
/// before the player and "explode when enemies touch them"), Fungal Terrain (mushrooms that also leave a cloud of spores) and Chayula's
/// Grasp (breach hands). Each hazard is a clone of the skill's action, which the client makes and draws itself; the server keeps the same
/// places and times by the same rolls. How many the client lays it takes from finals of the record (Poe2ActionFinals101). A hazard is armed a moment after it is there, and its duration runs from then on, anew after each time
/// it rearms. None of the four has a fuse.
/// Seen in a real client (1.0.1, 2026-12-29): the spears, 18 of 18 on these cells in the open for both skills, once the record counts them
/// (Poe2SkillRecordStats.SpearStats); its rings come up later than here. The other two are not seen. Inferred: a spore cloud over another one of the same skill deals its damage once; "increased Hazard Duration" lengthens all four.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SpearfieldEffect = "SpearfieldPlayer", BonespearEffect = "BonespearFieldPlayer",
        FungalEffect = "FungalTerrainPlayer", MushroomPart = "FungalTerrainMushroomPlayer",
        ChayulasGraspEffect = "ChayulasGraspPlayer", ChayulasHandPart = "ChayulasGraspPlacedPlayer",
        CurseChaosGain = "active_skill_gain_%_of_damage_as_extra_chaos_per_curse_on_target";

    /// <summary>The shortest arming the client knows: one of its ticks.</summary>
    public const double HazardArmingSeconds = 1 / 30.0;

    /// <summary>Spearfield: the rings of spears, the seconds between two of them, how far before the player their middle is.</summary>
    public const int SpearRings = 6, SpearsAheadCells = 5;
    public const double SpearRingSeconds = 0.1;

    /// <summary>Fungal Terrain: mushroom_cone_length (all round, with this action), the spacing, and the time all its mushrooms take to come.</summary>
    public const int MushroomReachCells = 30, MushroomSpacing = 5;
    public const double MushroomSeconds = 0.73;

    /// <summary>The client's places for the spears (0x141e7c980), ring by ring from the middle on, in its order of rolls.</summary>
    /// <param name="radius">The skill's area radius in the stat's units, which the client takes as cells.</param>
    internal static List<((int X, int Y) At, int Ring)> SpearPlaces(Poe2TinyMt roll, (int X, int Y) from, (int X, int Y) aim, int radius, int cmPerSpear, bool bone,
        Func<(int X, int Y), bool> open)
    {
        double far = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        var (ux, uy) = far > 0 ? (aim.X / far, aim.Y / far) : (1.0, 0.0);
        int each = (int)MathF.Ceiling((int)(radius * 10f / Math.Max(1, cmPerSpear)) / 7f);
        float wide = bone ? 160 : 120, part = wide / Math.Max(1, each), step = radius / (float)SpearRings;
        var middle = (X: from.X + (int)Math.Floor(ux * SpearsAheadCells + 0.5), Y: from.Y + (int)Math.Floor(uy * SpearsAheadCells + 0.5));
        var places = new List<((int X, int Y), int)>();
        for (int ring = 0; ring < SpearRings; ring++)
            for (int k = 0; k < each; k++)
                for (int tries = 0; tries < 2; tries++)
                {
                    float turned = roll.Uniform(0, 1) * part + k * part - wide / 2, away = roll.Uniform(0, 1) * step + ring * step;
                    double angle = turned * Math.PI / 180, cos = Math.Cos(angle), sin = Math.Sin(angle);
                    var at = (X: middle.X + (int)Math.Floor((ux * cos - uy * sin) * away + 0.5), Y: middle.Y + (int)Math.Floor((ux * sin + uy * cos) * away + 0.5));
                    if (!open(at)) continue;
                    places.Add((at, ring));
                    break;
                }
        return places;
    }

    /// <summary>The client's places for the mushrooms (0x141cedee0, 0x141cef980), in the order they come: points of its table turned by an
    /// angle of the sequence, of which those the ground does not take fall out and later ones replace some by chance.</summary>
    internal static List<(int X, int Y)> MushroomPlaces(Poe2TinyMt roll, ushort sequence, (int X, int Y) aim, int count, Func<(int X, int Y), bool> open, Func<(int X, int Y), bool> seen)
    {
        if (count <= 0) return [];
        int candidates = Math.Max(count, Math.Min(250, (int)(MushroomReachCells * MushroomReachCells * 0.6f / (MushroomSpacing * MushroomSpacing))));
        candidates = Math.Min(candidates, TrapsPoe2.UnitPoints.Count - 1);
        var last = TrapsPoe2.UnitPoints[candidates];
        float scale = MushroomReachCells / MathF.Sqrt(last.X * last.X + last.Y * last.Y);
        uint state = sequence;
        int turn;
        do turn = (int)((state = state * 0x41c64e6d + 0x3039) >> 16 & 0x1ff); while (turn >= 360);
        float cos = MathF.Cos(turn * 0.0174533f), sin = MathF.Sin(turn * 0.0174533f);
        var taken = new List<(float X, float Y)>();
        int refused = 0;
        for (int j = 0; j < candidates; j++)
        {
            var p = TrapsPoe2.UnitPoints[j];
            (float X, float Y) at = ((p.X * cos - p.Y * sin) * scale, (p.X * sin + p.Y * cos) * scale);
            bool takes = open((aim.X + (int)MathF.Floor(at.X + 0.5f), aim.Y + (int)MathF.Floor(at.Y + 0.5f)));
            if (taken.Count < count)
            {
                if (takes) taken.Add(at); else refused++;
            }
            else if (roll.Range(0, j - refused) < count - 1)
            {
                if (takes) taken[roll.Range(0, count - 1)] = at; else refused++;
            }
        }
        return [.. taken.Select(p => (aim.X + (int)p.X, aim.Y + (int)p.Y)).Where(c => open(c) && seen(c))];
    }

    private static readonly IReadOnlySet<string> HazardOnly = new HashSet<string> { SupportsPoe2.Conditions.Hazard };

    // Lays one hazard of a use: it is there after `waits`, and goes past the most of its skill.
    private void LayHazard(string skill, (int X, int Y) at, double now, double waits, double arming, double seconds, SkillModifiers modifiers, int most, Hazard with)
    {
        void Lay(double t)
        {
            // Controlled Hazard: "cannot be triggered for {0} seconds after being created", on top of the arming (0x141ed1980).
            double armed = Math.Max(HazardArmingSeconds, arming + modifiers.Stat("hazards_cant_trigger_x_seconds_after_creation"));
            for (int over = _hazards.Count(h => h.Skill == skill) + 1 - Math.Max(1, most); over > 0; over--)
                _hazards.RemoveAt(_hazards.FindIndex(h => h.Skill == skill));
            _hazards.Add(with with
            {
                At = at, Skill = skill, LaidAt = now, ArmedAt = t + armed, Until = t + armed + seconds, Arming = armed, Lasts = seconds, WeakUntil = t + 0.5,
                EndsSetOff = modifiers.Stat("hazards_trigger_at_end_of_duration_instead") != 0, Rearm = RearmChance(modifiers),
            });
        }
        if (waits <= 0) Lay(now);
        else ScheduleAction(now + waits, Lay, cancellable: false);
    }

    // "Up to {0}" of a skill's hazards at a time, with the supports' limit.
    private static int HazardsMost(int own, SkillModifiers m) => (own + m.LimitAdded) * (m.Stat("skill_has_double_limit") != 0 ? 2 : 1);

    // Spearfield and Bonespear Field: the places come with the action's event, the rings one after the other from the use's start on.
    private bool AddSpears(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double start, double contact)
    {
        if (use.Gem.Effect.Id is not (SpearfieldEffect or BonespearEffect)) return false;
        bool bone = use.Gem.Effect.Id == BonespearEffect;
        use = use with { Hazards = true };
        ScheduleAction(contact, t =>
        {
            const string Secondary = "active_skill_base_secondary_area_of_effect_radius";
            int radius = (int)Math.Round(SetRadius(use, 0) / CellsPerAreaUnit);
            double burst = AreaCells(SkillModifiers.Radius(use.Value(0, Secondary), use.Modifiers.RadiusMultiplier)), seconds = HazardSeconds(use);
            int most = HazardsMost(use.Value(0, bone ? "bonespear_field_maximum_active_spears" : "spear_wall_maximum_active_spears"), use.Modifiers), k = 0;
            foreach (var (at, ring) in SpearPlaces(TriggeredRoll(use.Sequence, PlayerId), from, aim, radius, use.Value(0, "spear_wall_cm_per_spear"), bone,
                c => _walkable?.Invoke(c.X, c.Y) != false && LineBlockedAt(from, c) is null))
                LayHazard(use.Gem.Effect.Id, at, t, start + ring * SpearRingSeconds - t, 0, seconds, use.Modifiers, most,
                    new(at, 0, use, burst) { Set = 1, Sequence = use.Sequence, Index = (byte)(InstanceSkillsPoe2.FirstDetachedClone + k++), Weak = use.Value(0, BrambleWeak) });
        }, cancellable: false);
        return true;
    }

    // Fungal Terrain and Chayula's Grasp, where the spell or a copy of it lands.
    private bool LaysHazards(SpellCast c, (int X, int Y) from, (int X, int Y) aim, double now)
    {
        var m = ModifiersOf(c.Cast);
        var first = c.Def.First;
        bool Open((int X, int Y) cell) => _walkable?.Invoke(cell.X, cell.Y) != false;
        if (c.Def.EffectId == FungalEffect && PartOf(c, MushroomPart) is { } mushroom)
        {
            int count = HazardsMost(first.Stat("fungal_terrain_number_of_mushrooms_per_use"), m), k = 0;   // a limit too (0x142810310)
            double burst = SpellRadius(mushroom.SecondaryRadius, c), seconds = SpellHazardSeconds(first.DurationMs, c);
            foreach (var at in MushroomPlaces(TriggeredRoll(c.Cast.Sequence, PlayerId), c.Cast.Sequence, aim, count, Open, cell => LineBlockedAt(from, cell) is null))
            {
                LayHazard(FungalEffect, at, now, k * MushroomSeconds / count, 0, seconds, m, HazardsMost(first.Stat("fungal_terrain_maximum_mushrooms"), m),
                    new(at, 0, null, burst)
                    {
                        Sequence = c.Cast.Sequence, Index = (byte)(InstanceSkillsPoe2.FirstDetachedClone + k), Weak = first.Stat(BrambleWeak),
                        Bursts = (h, share, t) => BurstMushroom(c with { More = c.More * share }, mushroom, h, t),
                    });
                k++;
            }
            return true;
        }
        if (c.Def.EffectId != ChayulasGraspEffect || PartOf(c, ChayulasHandPart) is not { } hand) return false;
        // "Modifiers to number of Additional Curses also apply to maximum number".
        int most = HazardsMost(first.Stat("base_breach_hand_mine_limit") + S(PassiveStatBag(), "number_of_additional_curses_allowed"), m);
        LayHazard(ChayulasGraspEffect, aim, now, 0, first.Stat("breach_hand_mine_arming_delay_ms") / 1000.0, SpellHazardSeconds(hand.DurationMs, c), m, most,
            new(aim, 0, null, SpellRadius(hand.Radius, c))
            {
                Reach = first.Stat("breach_hand_mine_trigger_radius") * CellsPerRadiusUnit + SpellSlack,   // of no area modifier (0x141dae690)
                Sequence = c.Cast.Sequence, Index = InstanceSkillsPoe2.FirstDetachedClone, Weak = hand.Stat(BrambleWeak),
                Bursts = (h, share, t) => SpellHitArea(c with { More = c.More * share }, hand, h.At, h.Radius, t),
            });
        return true;
    }

    // The supports' duration is in the spell's data already (SpellSeconds).
    private double SpellHazardSeconds(int ms, SpellCast c) => SpellSeconds(c, ms) * HazardLonger();

    // "leaves a spore cloud that deals Physical damage over time to enemies that enter the space".
    private IEnumerable<byte[]> BurstMushroom(SpellCast c, SpellPayload part, Hazard h, double now)
    {
        var sent = SpellHitArea(c, part, h.At, h.Radius, now).ToList();
        double seconds = SpellSeconds(c, part.Stat("base_secondary_skill_effect_duration")),
            perSecond = part.Stat("fungal_terrain_spore_cloud_physical_damage_per_minute") / 60.0;
        sent.AddRange(SpellAddGround(new(h.At, h.At, SpellRadius(part.Stat("active_skill_base_tertiary_area_of_effect_radius"), c),
            [(Poe2DamageType.Physical, perSecond * SpellDotMore(c, Poe2DamageType.Physical, (int)(seconds * 1000)))], now + seconds, $"spores:{c.SkillId}"),
            HazardsMost(c.Def.First.Stat("fungal_terrain_maximum_mushrooms"), ModifiersOf(c.Cast)), now));
        return sent;
    }

    // Chayula's Grasp: "Gains {0}% of Damage as Extra Chaos Damage per Curse affecting targets" (0x142e29e80: with the other gains).
    private SpellPayload WithCurseGain(SpellPayload part, int i, double now)
    {
        if (part.Stat(CurseChaosGain) is not (> 0 and var each) || DebuffsOn(i, now).Count(d => d.Kind == Poe2SkillKinds.Kind.Curse) is not (> 0 and var curses)) return part;
        const string Gain = "active_skill_base_all_damage_%_to_gain_as_chaos";
        return part with { Stats = new Dictionary<string, int>(part.Stats) { [Gain] = part.Stat(Gain) + each * curses } };
    }
}
