using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Trail of Caltrops (1.0): "scatters caltrops in your wake when you dodge or use a Travel Skill". A roll leaves three: at 5 % of
/// the dodge, then every 20 % (skill_buff_grants_caltrops_on_dodge_*). A caltrop (TriggeredTrailOfCaltropsPlayer) is a hazard
/// (KeywordPopups Hazard: it damages enemies that get too close and is destroyed by it): an attack of its own base damage in 5
/// units, that maims, for 8 s. Not done: the thorns'
/// increases for it (additive_thorns_damage_modifiers_apply_to_attack_damage), and the three of another Travel Skill, whose places are not known.
/// Inferred: the percentages are of the roll's way, the caltrop lies on it (its side step of at most 8 units is left out), and an
/// enemy is too close inside the area it damages.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string CaltropsEffect = "TrailOfCaltropsPlayer", CaltropEffect = "TriggeredTrailOfCaltropsPlayer";

    /// <summary>Whether the client is told to run the caltrops' skill, which draws them (not seen in a real client yet): env
    /// <c>Game_POE2_CALTROPS_ACTION</c>, on unless "0".</summary>
    public static bool CaltropsAction { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CALTROPS_ACTION") != "0";

    private int _caltropsLeft;                       // by the roll in progress
    private (uint Id, uint Row, int Radius)? _caltropShown;

    /// <summary>Where the caltrops lie.</summary>
    public IReadOnlyList<(int X, int Y)> Caltrops { get { lock (_lock) return [.. _hazards.Where(h => h.Skill is CaltropEffect or SupportCaltropEffect).Select(h => h.At)]; } }

    /// <summary>Where Brambleslam's brambles stand, oldest first.</summary>
    public IReadOnlyList<(int X, int Y)> Brambles { get { lock (_lock) return [.. _hazards.Where(h => h.Skill == BrambleEffect).Select(h => h.At)]; } }

    private IReadOnlyDictionary<string, int>? CaltropRule() =>
        PersistentOn(CaltropsEffect) && SocketedSkill(CaltropsEffect) is uint skill ? GemOf(skill)?.Gem.Effect.Sets?[0].Stats : null;

    // The roll has gone this part of its way, to a cell.
    private void ScatterCaltrops(double until, (int X, int Y) at, double now)
    {
        if (_caltropsLeft <= 0 || CaltropRule() is not { } rule) return;
        int first = rule.GetValueOrDefault("skill_buff_grants_caltrops_on_dodge_first_trigger_at_%_dodge"),
            each = rule.GetValueOrDefault("skill_buff_grants_caltrops_on_dodge_trigger_interval_%_dodge");
        int all = rule.GetValueOrDefault("skill_buff_grants_caltrops_on_dodge_X_triggers");
        while (_caltropsLeft > 0 && until * 100 >= first + each * (all - _caltropsLeft) - 1e-9)
        {
            _caltropsLeft--;
            DropCaltrop(at, now);
        }
    }

    private void DropCaltrop((int X, int Y) at, double now)
    {
        if (SocketedSkill(CaltropsEffect) is not uint skill || SecondEffect(skill, CaltropEffect) is not { } caltrop || TriggeredUse(skill, caltrop, now) is not { } use) return;
        _hazards.Add(new(at, now + HazardSeconds(use), use, SetRadius(use, 0)) { Rearm = RearmChance(use.Modifiers) });
        if (!CaltropsAction || FurtherRecord(skill, caltrop) is not var (record, radius)) return;
        if (_caltropShown != (record.Id, record.EffectsPerLevelRow, radius))
        {
            _caltropShown = (record.Id, record.EffectsPerLevelRow, radius);
            _hazardMessages.Add(SkillsUpdate([record]));
        }
        ushort sequence = NextActionSequence(PlayerId);
        _hazards[^1] = _hazards[^1] with { Sequence = sequence };
        _hazardMessages.Add(InstanceSkillsPoe2.TriggeredAction(PlayerId, record.Id, sequence, at.X, at.Y, TriggeredPartFlags));
    }

    // skill_effect_duration's calculator (0x14272e9a0) asks is_hazard; with the other increases of it one sum (inferred).
    private double HazardSeconds(AttackUse use)
    {
        double seconds = use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        return use.Has(0, "is_hazard") || use.Hazards ? seconds * HazardLonger() : seconds;
    }

    private double HazardLonger() => Poe2PassiveStats.Enabled && S(PassiveStatBag(), "hazard_duration_+%") is var longer and not 0
        ? Math.Max(0, 1 + longer / 100.0 / Math.Max(0.01, 1 + S(PassiveStatBag(), "skill_effect_duration_+%") / 100.0)) : 1;

    internal const string SupportCaltropEffect = "TriggeredCaltropsPlayer";

    /// <summary>"A maximum of 20 Caltrops can be active at once" (the skill's text; no stat has it).</summary>
    public const int SupportCaltropsMost = 20;

    // Caltrops (support): a projectile of the supported attack has reached the end of its flight, on a target too: the client's end
    // handler asks for the stat in both cases (0x141d04009). The oldest goes past the most: inferred.
    private void DropSupportCaltrop(AttackUse flown, (int X, int Y) at, double now)
    {
        if (flown.Modifiers.Stat("trigger_caltrops_at_end_of_projectile_flight") == 0 || _gemTable.Triggered(SupportCaltropEffect) is not { } caltrop
            || TriggeredUse(flown.SkillId, caltrop, now) is not { } use) return;
        while (_hazards.Count(h => h.Skill == SupportCaltropEffect) >= SupportCaltropsMost)
            _hazards.Remove(_hazards.First(h => h.Skill == SupportCaltropEffect));
        _hazards.Add(new(at, now + HazardSeconds(use), use, SetRadius(use, 0)) { Rearm = RearmChance(use.Modifiers) });
        if (CaltropsAction) _hazardMessages.AddRange(ShowTriggered(flown.SkillId, caltrop, at));
    }

    internal const string BrambleEffect = "TriggeredBrambleslamPlayer", BrambleWeak = "hazard_damage_+%_final_for_first_500_ms_when_not_killed_by_self";

    /// <summary>"A maximum of 20 Brambles are allowed at one time" (the effect's description).</summary>
    public const int BrambleLimit = 20;

    // Brambleslam: "Supported Slams Trigger Brambles", inside the slam's own radius, which the client's action gets as its data (0x141e74496) and
    // takes as cells: each a third of it to all of it away, 0.9 of it over the root of their number apart, by at most eight tries for each; one
    // try on ground no one walks on or out of the player's sight ends the asking for room (0x141fbd2c0). Their 0.5 s of less damage run from their making (inferred).
    private void GrowBrambles(AttackUse slam, (int X, int Y) centre, double radius, double now)
    {
        if (slam.Modifiers.Stat("support_trigger_brambleslam_on_slam") == 0 || _gemTable.Triggered(BrambleEffect) is not { } gem
            || TriggeredUse(slam.SkillId, gem, now) is not { } use) return;
        // Its own cooldown: six uses, one back each 150 ms (GrantedEffectsPerLevel); kept under the id of the record the client has of it.
        if (!_skillCooldowns.TrySpend(slam.SkillId | BrambleSkill << 12, SkillCooldownPoe2.Of(use.Combat, use.Modifiers, PlayerCooldownRecovery()), now)) return;
        ushort sequence = NextActionSequence(PlayerId);
        int wide = (int)Math.Round(radius / CellsPerAreaUnit);
        var player = Walk.Cell(now);
        double seconds = HazardSeconds(use), armed = now + use.Value(0, "briarpatches_arming_time_ms") / 1000.0;
        foreach (var at in BramblePlaces(TriggeredRoll(sequence, PlayerId), centre, wide, use.Value(0, "create_X_briar_thorns_on_slam"),
            c => _walkable?.Invoke(c.X, c.Y) != false, c => LineBlockedAt(player, c) is null))
        {
            // Plants (ActiveSkills 973 has the type Plant): overgrown ones deal more.
            bool grown = use.Overgrown || Overgrows(at, now);
            _hazards.Add(new(at, armed + seconds, use, SetRadius(use, 0)) { ArmedAt = armed, WeakUntil = now + 0.5, Weak = use.Value(0, BrambleWeak), Sequence = sequence, Rearm = RearmChance(use.Modifiers),
                WetMore = use.Value(0, "plant_skill_damage_+%_final_when_wet"), Overgrown = grown });
            if (grown) _hazardMessages.AddRange(PlantOvergrew(slam.SkillId, at, now));
        }
        _hazardMessages.AddRange(ShowSupportAction(slam.SkillId, gem, BrambleSkill, sequence, centre, [wide]));
        for (int over = _hazards.Count(h => h.Skill == BrambleEffect) - BrambleLimit; over > 0; over--)
            _hazards.RemoveAt(_hazards.FindIndex(h => h.Skill == BrambleEffect));
    }

    /// <summary>The client's places for the brambles (0x141fbd2c0), in its order of rolls.</summary>
    internal static List<(int X, int Y)> BramblePlaces(Poe2TinyMt roll, (int X, int Y) centre, int radius, int count, Func<(int X, int Y), bool> walkable, Func<(int X, int Y), bool> seen)
    {
        var grown = new List<(int X, int Y)>();
        int near = (int)(radius * 33 / 100f);
        float apart = count > 0 ? 0.9f * radius / MathF.Sqrt(count) : 0;
        bool blocked = false;
        for (int tries = 0; grown.Count < count; tries++)
        {
            float angle = roll.Uniform(0, 2 * MathF.PI);
            int far = near + roll.Range(0, radius - near);
            var at = (X: centre.X + (int)MathF.Floor(far * MathF.Sin(angle) + 0.5f), Y: centre.Y + (int)MathF.Floor(-far * MathF.Cos(angle) + 0.5f));
            bool open = walkable(at) && seen(at);
            blocked |= !open;
            if (tries < 8 * count && (!open || !blocked && grown.Any(g => Distance(g, at) < apart))) continue;
            grown.Add(at);
        }
        return grown;
    }
}
