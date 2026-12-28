using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Kalguuran skills that live on Runic Ward (build 27491293), each also as the one an Infiltrator steals (Target: Cadigan's Forge):
/// <list type="bullet">
/// <item><b>Leylines</b>: places of runic energy that show themselves near the player. "Deal {0}% more damage while on a Leyline", "Lose
/// {0} Runic Ward per second", "Cannot Recover Runic Ward"; out of ward they dissipate, and come back after
/// skill_leylines_respawn_time_ms.</item>
/// <item><b>Remnants of Kalguur</b>: a kill, or an immobilisation every few seconds, may leave a remnant whose ward can Overflow.</item>
/// <item><b>Fragments of the Past</b>: a volcano that erupts and fires Ice Fragments every ice_volcano_fires_projectiles_every_x_ms,
/// more of them with the eruption (0x141d43a4e).</item>
/// <item><b>Conductive Runes</b>: hazards in a cone: first one in front of each enemy in it, 85 % of a rune's radius towards the player
/// (0x142022727), the others anywhere in it; each arms, and bursts rune_hazard_detonate_time_ms after an enemy steps on it.</item>
/// </list>
/// Inferred: skill_leylines_density_per_myriad counts Leylines per 10,000 square metres (the client does not read it): one in every
/// square of that share of the ground, at a place drawn once; all of them dissipate together; the runes beyond the enemies are drawn evenly.
/// The volcano and the runes are objects the client makes itself (no_serialise).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string StolenKalguuran = "skill_is_infilitrator_stolen_kalguuran_skill", LeylineBuff = "leylines_buff",
        LeylineObject = "Metadata/Effects/Spells/supports/RunicSupports/Leylines/leyline_ground";
    private const string LeylineMore = "damage_+%_final_from_leylines", WardLoss = "ward_degeneration_per_minute", NoWard = "cannot_recover_ward";
    private static readonly string[] LeylineEffects = ["AscendancyLeylinesPlayer", "LeylinesPlayer"],
        KalguurEffects = ["AscendancyMetaRemnantsOfKalguurPlayer", "MetaRemnantsOfKalguurPlayer"],
        FragmentEffects = ["AscendancyFragmentsOfThePastPlayer", "FragmentsOfThePastPlayer"],
        RuneEffects = ["AscendancyConductiveRunesPlayer", "ConductiveRunesPlayer"];

    private static void RegisterRunicSkills(SkillRegistryPoe2 registry)
    {
        foreach (string effect in FragmentEffects) registry.Add(effect, AtContact((s, skill, aim, t) => s.RaiseIceVolcano(skill, aim, t)));
        foreach (string effect in RuneEffects) registry.Add(effect, AtContact((s, skill, aim, t) => s.LayRunes(skill, aim, t)));
    }

    // A skill whose whole work happens at its contact.
    private static SkillBehaviourPoe2 AtContact(Func<InstanceSessionPoe2, uint, (int X, int Y), double, IEnumerable<byte[]>> does) => new((s, cast) =>
    {
        double contact = s.PlayerContacts(cast.Key, cast.SkillId, cast.Seconds) is [var first, ..] ? first : cast.Seconds;
        s.Schedule(cast.Start + contact, t => does(s, cast.SkillId, cast.AimCell, t), cancellable: true);
        return [];
    });

    /// <summary>"Chosen Skill has {0}% increased Runic Ward Cost Efficiency and no Reservation" (0x1427699b0, 0x1427d3a83).</summary>
    internal static bool NoReservation(Poe2Gems.Effect effect, IReadOnlyDictionary<string, int>? player) =>
        IsStolenKalguuran(effect) && player?.GetValueOrDefault("infilitrator_stolen_kalguuran_skill_no_reservation") is not (null or 0);

    internal static bool IsStolenKalguuran(Poe2Gems.Effect effect) => effect.Sets is [var main, ..] && main.Flags.Contains(StolenKalguuran);

    // The first of these persistent skills that is on.
    private (uint Skill, Dictionary<string, int> Stats)? AnyOn(string[] effects)
    {
        foreach (string effect in effects)
            if (StatsWhileOn(effect) is { } stats && SocketedSkill(effect) is uint skill) return (skill, stats);
        return null;
    }

    // ---- Leylines ----

    private readonly Dictionary<(int, int), (int X, int Y)?> _leylineOf = [];                 // the one of each square of the ground
    private readonly Dictionary<(int X, int Y), uint> _leylinesShown = [];
    private double _leylinesBack = double.NegativeInfinity, _leylineTicked, _leylineLost, _leylineLooked = double.NegativeInfinity;
    private int? _leylineSeed;

    /// <summary>The Leylines that show themselves.</summary>
    public IReadOnlyList<(int X, int Y)> Leylines { get { lock (_lock) return [.. _leylinesShown.Keys]; } }

    private IEnumerable<byte[]> LeylinesTick(double now)
    {
        double passed = Math.Clamp(now - _leylineTicked, 0, 1);
        _leylineTicked = now;
        if (AnyOn(LeylineEffects) is not var (skill, stats) || _playerLife <= 0) return LeaveLeylines(now);
        if (_playerWard <= 0)
        {
            // "Running out of Runic Ward causes the energy to temporarily dissipate."
            if (_leylinesShown.Count > 0) _leylinesBack = now + stats.GetValueOrDefault("skill_leylines_respawn_time_ms") / 1000.0;
            return LeaveLeylines(now);
        }
        var sent = new List<byte[]>();
        var at = Walk.Cell(now);
        if (now >= _leylinesBack && now >= _leylineLooked + 0.25)
        {
            _leylineLooked = now;
            double reveal = AreaCells(stats.GetValueOrDefault("skill_leylines_reveal_radius"));
            var near = LeylinesNear(at, reveal, stats).ToHashSet();
            foreach (var cell in near.Where(c => !_leylinesShown.ContainsKey(c)))
                _leylinesShown[cell] = PlaceSkillObject(LeylineObject, cell, now, owner: PlayerId);
            foreach (var cell in _leylinesShown.Keys.Where(c => !near.Contains(c)).ToList()) HideLeyline(cell);
        }
        double radius = AreaCells(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius")) * GemModifiers(skill).RadiusMultiplier;
        bool on = _leylinesShown.Keys.Any(c => Distance(c, at) <= radius);
        if (!on) return [.. sent, .. OnLeyline(null, skill, now)];
        int loss = stats.GetValueOrDefault("skill_leylines_ward_degeneration_per_minute");
        sent.AddRange(OnLeyline(stats.GetValueOrDefault("skill_leylines_damage_+%_final"), skill, now, loss));
        _leylineLost += loss * passed / 60;
        if ((int)_leylineLost is > 0 and var points)
        {
            _leylineLost -= points;
            _playerWard = Math.Max(0, _playerWard - points);
            sent.Add(WardUpdate());
        }
        if (_playerWard > 0) return sent;
        _leylinesBack = now + stats.GetValueOrDefault("skill_leylines_respawn_time_ms") / 1000.0;
        return [.. sent, .. LeaveLeylines(now)];
    }

    private bool _onLeyline;

    // The player steps on a Leyline (its "more" damage) or off it (null).
    private IEnumerable<byte[]> OnLeyline(int? more, uint skill, double now, int loss = 0)
    {
        bool was = _onLeyline;
        _onLeyline = more is not null;
        if (more is not { } gives) return was ? [.. RemoveBuff(PlayerId, LeylineBuff), .. GiveSpiritStats(LeylineBuff, now)] : [];
        return [.. was ? [] : ApplyBuff(PlayerId, LeylineBuff, EndlessSeconds, now, skill),
            .. GiveSpiritStats(LeylineBuff, now, (LeylineMore, Poe2Build.Stat(25894), gives), (WardLoss, Poe2Build.Stat(25899), loss), (NoWard, Poe2Build.Stat(25000), 1))];
    }

    private IEnumerable<byte[]> LeaveLeylines(double now)
    {
        foreach (var cell in _leylinesShown.Keys.ToList()) HideLeyline(cell);
        _leylineLost = 0;
        _leylineLooked = double.NegativeInfinity;
        return OnLeyline(null, 0, now);
    }

    private void HideLeyline((int X, int Y) cell)
    {
        if (_leylinesShown.Remove(cell, out uint id) && id != 0) _stormMessages.Add(RemoveWorldObject(id));
    }

    // The Leylines of the area whose middle is within the reach.
    private IEnumerable<(int X, int Y)> LeylinesNear((int X, int Y) at, double reach, Dictionary<string, int> stats)
    {
        int density = stats.GetValueOrDefault("skill_leylines_density_per_myriad");
        if (density <= 0) yield break;
        double side = AreaCells((int)Math.Round(Math.Sqrt(10_000.0 / density) * 10)), apart = AreaCells(stats.GetValueOrDefault("skill_leylines_minimum_distance_between_leyline_ground_units"));
        for (int x = (int)Math.Floor((at.X - reach) / side); x <= (int)Math.Floor((at.X + reach) / side); x++)
            for (int y = (int)Math.Floor((at.Y - reach) / side); y <= (int)Math.Floor((at.Y + reach) / side); y++)
            {
                if (!_leylineOf.TryGetValue((x, y), out var cell)) _leylineOf[(x, y)] = cell = Draw(x, y);
                if (cell is { } found && Distance(found, at) <= reach) yield return found;
            }

        (int X, int Y)? Draw(int x, int y)
        {
            var random = new Random(ServerRandom.Seed((ulong)(_leylineSeed ??= _random.Next()), (ulong)x, (ulong)y));
            for (int k = 0; k < 20; k++)
            {
                (int X, int Y) c = ((int)((x + random.NextDouble()) * side), (int)((y + random.NextDouble()) * side));
                if (_walkable?.Invoke(c.X, c.Y) != false && !_leylineOf.Values.Any(o => o is { } other && Distance(other, c) < apart)) return c;
            }
            return null;
        }
    }

    // ---- Remnants of Kalguur ----

    private double _kalguurReady = double.NegativeInfinity;

    private void KalguurOnKill(int i, double now)
    {
        if (_hitBy is null && AnyOn(KalguurEffects) is var (skill, stats) && Roll(stats.GetValueOrDefault("ward_remnants_chance_to_spawn_orb_on_killing_enemy_%")))
            LeaveWardRemnant(i, skill, stats, now);
    }

    private void KalguurOnImmobilising(int i, double now)
    {
        if (now < _kalguurReady || AnyOn(KalguurEffects) is not var (skill, stats) || !Roll(stats.GetValueOrDefault("ward_remnants_chance_to_spawn_remnant_on_immobilise_%"))) return;
        _kalguurReady = now + stats.GetValueOrDefault("ward_remnants_spawn_remnant_on_immobilise_cooldown_ms") / 1000.0;
        LeaveWardRemnant(i, skill, stats, now);
    }

    private void LeaveWardRemnant(int i, uint skill, Dictionary<string, int> stats, double now) => LeaveRemnant(MonsterCell(i, now),
        stats.GetValueOrDefault("base_remnant_duration_ms") / 1000.0 * GemModifiers(skill).DurationMultiplier, skill, now,
        at => GainOverflowingWard(RemnantGain(stats.GetValueOrDefault("ward_remnants_gain_per_globe"), skill), at));

    private IEnumerable<byte[]> GainOverflowingWard(int gain, double now)
    {
        if (_maximumWard <= 0 || S(CombatStatsLocked(now), NoWard) != 0) return [];
        int before = _playerWard;
        _playerWard = Math.Min(Math.Max(before, (int)(_maximumWard * OverflowFactor)), before + gain);
        return _playerWard == before ? [] : [WardUpdate()];
    }

    // ---- What immobilising sets off ----

    // The player's own hit froze, electrocuted, pinned or heavy-stunned the i-th monster, or paralysed it.
    private IEnumerable<byte[]> SkillsOnImmobilising(int i, double now)
    {
        if (_hitBy is not null) return [];
        KalguurOnImmobilising(i, now);
        return ActivateAssassinsMark(i, now);
    }

    // ---- Fragments of the Past ----

    private sealed record IceVolcano((int X, int Y) Cell, double Until);

    private readonly List<IceVolcano> _iceVolcanos = [];

    /// <summary>The volcanos of Fragments of the Past.</summary>
    public IReadOnlyList<(int X, int Y)> IceVolcanos(double now) { lock (_lock) return [.. _iceVolcanos.Where(v => now < v.Until).Select(v => v.Cell)]; }

    private IEnumerable<byte[]> RaiseIceVolcano(uint skill, (int X, int Y) aim, double now)
    {
        if (GemOf(skill) is not { } g || TriggeredUse(skill, g.Gem, now) is not { } use) return [];
        if (_gemTable?.Triggered(g.Gem.Effect.Id.Replace("Player", "FragmentPlayer")) is not { } part || TriggeredUse(skill, part, now) is not { } fragment) return [];
        double seconds = use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier, every = use.Value(0, "ice_volcano_fires_projectiles_every_x_ms") / 1000.0;
        var volcano = new IceVolcano(aim, now + seconds);
        _iceVolcanos.RemoveAll(v => now >= v.Until);
        while (_iceVolcanos.Count >= Math.Max(1, use.Value(0, "base_number_of_ice_volcanos_allowed"))) _iceVolcanos.RemoveAt(0);
        _iceVolcanos.Add(volcano);
        int shots = fragment.Value(0, "base_number_of_projectiles") + fragment.Modifiers.AdditionalProjectiles;
        ScatterFragments(fragment, shots + use.Value(0, "ice_volcano_eruption_additional_ice_fragment_projectiles"), aim, now);
        if (every > 0)
            for (int k = 1; k * every < seconds + 1e-9; k++)
                ScheduleAction(now + k * every, t => { if (_iceVolcanos.Contains(volcano) && _playerLife > 0) ScatterFragments(fragment, shots, aim, t); });
        return AttackArea(use, 0, aim, SetRadius(use, 0), now);
    }

    // ---- Conductive Runes ----

    private IEnumerable<byte[]> LayRunes(uint skill, (int X, int Y) aim, double now)
    {
        if (GemOf(skill) is not { } g || TriggeredUse(skill, g.Gem, now) is not { } use || use.Count < 2) return [];
        var from = Walk.Cell(now);
        (double X, double Y) way = aim == from ? (1, 0) : (aim.X - from.X, aim.Y - from.Y);
        double length = Math.Sqrt(way.X * way.X + way.Y * way.Y), reach = SetRadius(use, 0), degrees = use.Value(0, "rune_hazard_cone_angle");
        way = (way.X / length, way.Y / length);
        double rune = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius")) * use.Modifiers.RadiusMultiplier;
        use = use with { Hazards = true };
        double fuse = use.Value(0, "rune_hazard_detonate_time_ms") / 1000.0;
        int count = use.Value(0, "rune_hazard_number_of_runes_to_create"), most = HazardsMost(use.Value(0, "rune_hazard_base_number_of_runes_allowed"), use.Modifiers), k = 0;
        var cells = MonstersInCone(from, way, reach, degrees / 2, now).OrderBy(i => Distance(MonsterCell(i, now), from)).Take(count).Select(i =>
        {
            var m = MonsterCell(i, now);
            double far = Distance(m, from), back = Math.Min(far, rune * 0.85);
            return far <= 0 ? m : (X: m.X + (int)Math.Round((from.X - m.X) / far * back), Y: m.Y + (int)Math.Round((from.Y - m.Y) / far * back));
        }).ToList();
        double middle = Math.Atan2(way.Y, way.X);
        while (cells.Count < count)
        {
            double angle = middle + (_random.NextDouble() - 0.5) * degrees * Math.PI / 180, far = Math.Sqrt(_random.NextDouble()) * reach;
            cells.Add((from.X + (int)Math.Round(Math.Cos(angle) * far), from.Y + (int)Math.Round(Math.Sin(angle) * far)));
        }
        // The client's own hazard component keeps them, as it does the other skills' (0x142023360 fills what 0x141ecfa10 takes): the duration
        // runs from the arming on, and the hazard supports act on them.
        foreach (var cell in cells)
            LayHazard(use.Gem.Effect.Id, cell, now, 0, use.Value(0, "rune_hazard_arming_time_ms") / 1000.0, HazardSeconds(use), use.Modifiers, most,
                new(cell, 0, use, SetRadius(use, 1)) { Set = 1, Reach = rune, Fuse = fuse, Sequence = _clientSequence, Index = (byte)(InstanceSkillsPoe2.FirstDetachedClone + k++) });
        return [];
    }
}
