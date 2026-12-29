using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The attacks whose further stat sets need a condition, by the skill's text (ActiveSkills Description of build 27491293):
/// the forms a consumed Frenzy Charge gives a spear (Explosive Spear, Lightning Spear), and Glacial Cascade's fissure with
/// its last spike.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The skills whose use takes one Frenzy Charge, when the player has one, for another form.
    private static readonly HashSet<string> FrenzyForms = new(StringComparer.Ordinal) { "ExplosiveSpearPlayer", "LightningSpearPlayer", "WhirlwindLancePlayer", GlacialLance, "StormLancePlayer" };

    // Takes the charge of a use, and says whether there was one.
    // Charge Inhibitor: the supported skill consumes no charges.
    /// <summary>Whether Charge Inhibitor keeps the charges from every skill that would take them as it is used (<c>Game_POE2_CHARGES_KEPT=0</c>: from
    /// some only): Sand Scour, Flame Breath, Oil Barrage, Bonestorm, Ancestral Cry.</summary>
    public static bool ChargesKept { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHARGES_KEPT") != "0";

    // How many of so many charges the skill may take.
    private int MayTake(uint skillId, int most) => ChargesKept && ConsumesNoCharges(skillId) ? 0 : most;

    private bool ConsumesNoCharges(uint skillId) => GemModifiers(skillId).Stat("cannot_consume_power_frenzy_endurance_charges") != 0;

    private bool TakeFrenzy(Poe2Gems.Gem gem, uint skillId, double now)
    {
        if (!HitDebuffs || !FrenzyForms.Contains(gem.Effect.Id) || ConsumesNoCharges(skillId)) return false;
        _stormMessages.AddRange(ConsumeCharges(ChargeTypePoe2.Frenzy, 1, now, out int taken, GemModifiers(skillId).Stat(KeepsCharges)));
        return taken > 0;
    }

    // What a set does in the use's form; null: its rule as ever (AttackFollowUpsPoe2), empty: nothing.
    private IEnumerable<byte[]>? FormFollowUp(AttackUse use, int set, (int X, int Y) point, int? struck, (double X, double Y) way, double now)
    {
        if (use.Id(set) == ThunderBolts)
        {
            ThunderVolley(use, set, point, way, now);
            return [];
        }
        if (use.Id(set) is "ToxicGrowthBurstPlayer" or "VineArrowFlowerPlayer" or BloodHuntBurst) return [];   // each has its own rule
        if (use.Id(set) == ClusterMinis)
        {
            ThrowMinis(use, set, point, way, now);
            return [];
        }
        if (use.Id(set) == ShockchainBlast) return Shockchain(use, set, struck, now);
        if (use.Id(set) == StormLanceBolts) LodgeSpear(use, point, now);
        if (use.Id(set) is StormLanceBolts or StormLanceVolley or StormLanceCharged) return [];
        if (use.Electric && use.Id(set) == OilBarrageOil || use.Id(set) == OilBarrageEmpowered) return [];
        if (use.Id(set) is OilGround or OilBarrageOil) return SprayOil(use, set, point, SetRadius(use, 0), now);
        if (use.Id(set) is SnipeBlast or SnipeFrozenBlast) return SnipeExplodes(use, set, point, struck, now);
        if (use.Id(set) == "WhirlwindLanceStormPlayer")
        {
            RaiseWhirlwind(use, point, now);
            return [];
        }
        if (!use.Frenzied) return null;
        switch (use.Id(set))
        {
            case SpearBlast:
                return [];   // the charged one bursts instead
            case "ExplosiveSpearInfusedExplodePlayer":
                return CrossExplosion(use, set, point, way, now);
            case "LightningSpearSecondaryProjectilePlayer":
                SplitSpear(use, point, struck, way, now);
                return null;
            default:
                return null;
        }
    }

    // "Explode immediately, dealing more damage in a cross-shaped area and creating Ignited Ground". Which of the set's three
    // radii is which is inferred: the arms are the area radius long (it grows with the gem's level) and the secondary one wide,
    // and the ground has the tertiary one, the keyword's 2 metres. The cross lies along the spear's flight.
    private IEnumerable<byte[]> CrossExplosion(AttackUse use, int set, (int X, int Y) centre, (double X, double Y) way, double now)
    {
        double more = use.Modifiers.RadiusMultiplier, arm = AreaCells(use.Value(set, "active_skill_base_area_of_effect_radius"), more),
            half = AreaCells(use.Value(set, "active_skill_base_secondary_area_of_effect_radius"), more) / 2,
            ground = AreaCells(use.Value(set, "active_skill_base_tertiary_area_of_effect_radius"), more);
        double length = Math.Sqrt(way.X * way.X + way.Y * way.Y);
        var (ux, uy) = length > 0 ? (way.X / length, way.Y / length) : (1.0, 0.0);
        var (min, max) = use.Damage(set);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsterLife[i] <= 0) continue;
            var at = MonsterCell(i, now);
            double dx = at.X - centre.X, dy = at.Y - centre.Y, along = Math.Abs(dx * ux + dy * uy), across = Math.Abs(dx * uy - dy * ux);
            double size = MonsterBody(i).TargetingSize + AreaSlack;
            if (Math.Min(along, across) > half + size || Math.Max(along, across) > arm + size) continue;
            foreach (var m in HitMonster(i, min, max, 0, centre, melee: false, now, use, set)) yield return m;
        }
        foreach (var m in AddGround(new("IgnitedGround", 0, centre, ground, use.Value(set, "base_skill_effect_duration") / 1000.0 * GroundDuration(use.Modifiers),
            Hostile: false, Dot: [], Key: $"spear:{use.SkillId}") { Grows = GroundGrowth(use.Modifiers, 0, 0), Stand = (i, t) => StandInFire(use, set, i, t) }, now)) yield return m;
    }

    // Explosive Spear without a charge: it waits where it landed for "the end of its Detonation Time or if Detonated". One more than
    // base_number_of_remote_spear_mines_allowed: "the oldest effect will disappear" (KeywordPopups Limit).
    private const string SpearBlast = "ExplosiveSpearExplodePlayer";

    private sealed record ExplosiveLodged(AttackUse Use, int Set, (int X, int Y) Cell);

    private readonly List<ExplosiveLodged> _explosiveSpears = [];

    private void LodgeExplosive(AttackUse use, int set, (int X, int Y) cell, double at, double now)
    {
        var spear = new ExplosiveLodged(use, set, cell);
        var own = _explosiveSpears.Where(s => s.Use.SkillId == use.SkillId).ToList();
        int most = Math.Max(1, HazardsMost(use.Value(0, "base_number_of_remote_spear_mines_allowed"), use.Modifiers));
        foreach (var old in own.Take(own.Count - most + 1)) _explosiveSpears.Remove(old);
        _explosiveSpears.Add(spear);
        Schedule(at, t => _explosiveSpears.Remove(spear) ? AttackArea(use, set, cell, SetRadius(use, set), t) : []);
    }

    private IEnumerable<byte[]> DetonateExplosives((int X, int Y) centre, double radius, double now)
    {
        var hit = _explosiveSpears.Where(s => Distance(s.Cell, centre) <= radius + ObjectSlack).ToList();
        _explosiveSpears.RemoveAll(hit.Contains);
        return hit.SelectMany(s => AttackArea(ByDetonator(s.Use), s.Set, s.Cell, SetRadius(s.Use, s.Set), now)).ToList();
    }

    // "The main spear splits into multiple copies on impact, each of which then bursts": one at each of the nearest monsters, the
    // rest on along the flight (whom the client's copies go for is not traced).
    private void SplitSpear(AttackUse use, (int X, int Y) point, int? struck, (double X, double Y) way, double now)
    {
        int count = use.Value(0, "lightning_spear_additional_number_to_split_when_charged");
        double length = AreaCells(use.Value(0, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplier);
        var ways = Enumerable.Range(0, _monsters.Count).Where(i => i != struck && _monsterLife[i] > 0).Select(i => (At: MonsterCell(i, now), Far: Distance(MonsterCell(i, now), point)))
            .Where(x => x.Far > 0 && x.Far <= length).OrderBy(x => x.Far).Take(count).Select(x => ((x.At.X - point.X) / x.Far, (x.At.Y - point.Y) / x.Far)).ToList();
        while (ways.Count < count) ways.Add(way == (0, 0) ? (1, 0) : (way.X, way.Y));
        var copy = use with { Frenzied = false };
        var (min, max) = copy.Damage(0);
        var together = new VolleyHitsPoe2();   // 0x141f8e025
        foreach (var (x, y) in ways)
        {
            var spear = new SkillProjectile
            {
                X = point.X, Y = point.Y, Ux = x, Uy = y, Release = now, Length = length, FromPlayer = false, Minimum = min, Maximum = max,
                Use = copy, Set = 0, Follows = true, Hits = together.For(false), CellsPerSecond = ProjectileGeometry ? AttackProjectileSpeed(use.Gem.Effect.Id) : ProjectileCellsPerSecond,
            };
            if (struck is int s) spear.Struck.Add(s);
            _skillProjectiles.Add(spear);
        }
    }

    // ---- further fissures ----

    internal const string FurtherFissures = "base_number_of_additional_fissures";

    // Crater: "Supported Skills Trigger Crater on landing", its fissures round the place, evenly spaced from an angle of 0 to 180 degrees on and
    // each up to 20 to either side (0x141fbf98a), as long as the area radius (0x141fbfb35), the angle from the negative y axis on (0x142599530).
    // Without `land`: where the player then is.
    private void OpenCrater(AttackUse use, double at, (int X, int Y)? land)
    {
        if (use.Modifiers.Stat("support_crater_trigger_fissure_on_landing") == 0 || _gemTable.Triggered("TriggeredCraterPlayer") is not { } gem) return;
        Schedule(at, t =>
        {
            if (TriggeredUse(use.SkillId, gem, t) is not { } crater) return [];
            ushort sequence = NextActionSequence(PlayerId);
            var place = land ?? Walk.Cell(t);
            OpenFissures(crater, place, sequence, t);
            return ShowSupportAction(use.SkillId, gem, CraterSkill, sequence, place);
        });
    }

    private void OpenFissures(AttackUse crater, (int X, int Y) place, ushort sequence, double now)
    {
        int count = Math.Min(crater.Value(0, "support_fissure_on_landing_create_X_fissures_on_impact") + crater.Modifiers.Stat(FurtherFissures),
            Math.Max(1, crater.Value(0, "support_fissure_on_landing_maximum_fissure_count")));
        var roll = TriggeredRoll(sequence, PlayerId);
        double first = roll.Uniform(0, (float)Math.PI);
        for (int k = 0; k < count; k++)
        {
            double angle = first + 2 * Math.PI * k / count + roll.Uniform(-CraterJitter, CraterJitter);
            OpenFissure(crater, place, ((int)Math.Round(1000 * Math.Sin(angle)), (int)Math.Round(-1000 * Math.Cos(angle))),
                crater.Value(0, "active_skill_base_area_of_effect_radius") * crater.Modifiers.RadiusMultiplier, now);
        }
    }

    private const float CraterJitter = 0.34906584f;   // 20 degrees

    // The client's roll of a triggered action (0x141fbf8f0 and 0x141fbd2c0, the same key): the sequence is in it twice.
    private static Poe2TinyMt TriggeredRoll(ushort sequence, uint actor) => new(sequence, 0, actor, 0, 0, sequence, 0, 0);

    // Stomping Ground: "Triggers a Shockwave when you take a step while using Supported Skills", at the steps of the clip the client plays
    // (Poe2PlayerClips.StepMarks). A leap's steps before `leaves` are where it starts, those after where it ends.
    private void StompGround(AttackUse use, double swing, double seconds, double leaves, (int X, int Y) from, (int X, int Y)? land)
    {
        if (use.Modifiers.Stat("support_stomping_ground") == 0
            || PlayerClips.StepMarks(ClassRow.ObjectType, ReadiedClip(use.Gem.Effect.Id)!, MainHand?.Stance, OffHand?.Stance, seconds) is not { } steps) return;
        foreach (double step in steps) Stomp(use, swing + step, land is null || swing + step >= leaves ? land : from);
    }

    // The steps of a clip from `start` on, each where the player then is, as long as `goes` says so.
    private void StompClip(AttackUse use, string clip, double start, double seconds, Func<bool> goes)
    {
        foreach (double step in PlayerClips.StepMarks(ClassRow.ObjectType, clip, MainHand?.Stance, OffHand?.Stance, seconds) ?? []) Stomp(use, start + step, null, goes);
    }

    // Shield Charge's: its run repeats a clip, which plays faster with his movement speed as Stampede's does (inferred: the two actions have the
    // same speed stat), so the steps fall at the same places; then those of the end's clip.
    private void StompCharge(AttackUse use, double run, Func<double, (int X, int Y)> place, double now, double arrive, double gone)
    {
        if (use.Modifiers.Stat("support_stomping_ground") == 0) return;
        double[] Steps(string clip, double seconds) => PlayerClips.StepMarks(ClassRow.ObjectType, clip, MainHand?.Stance, OffHand?.Stance, seconds) ?? [];
        double pace = use.Value(0, "shield_charge_base_movement_speed");
        if (Steps(ShieldChargeEffect, RunLoop) is { Length: > 0 } steps && pace > 0 && run > gone)
            for (int k = 0; (k / steps.Length * RunLoop + steps[k % steps.Length]) * pace is var cells && cells <= run; k++)
                if (cells > gone || gone == 0) Stomp(use, now + (arrive - now) * (cells - gone) / (run - gone), place(cells));
        foreach (double step in Steps(ShieldChargeEffect + "|end", ChargeEndSeconds)) Stomp(use, arrive + step, null);
    }

    // One step's shockwave (StompingGroundShockwavePlayer at the gem's level) round the player's place.
    private void Stomp(AttackUse use, double at, (int X, int Y)? stands, Func<bool>? goes = null)
    {
        if (_gemTable.Triggered("StompingGroundShockwavePlayer") is not { } gem) return;
        Schedule(at, t => goes?.Invoke() != false && (stands ?? Walk.Cell(t)) is var place && TriggeredUse(use.SkillId, gem, t) is { } wave
            ? [.. ShowSupportAction(use.SkillId, gem, StompSkill, NextActionSequence(PlayerId), place), .. AttackArea(wave, 0, place, SetRadius(wave, 0), t)] : [], cancellable: true);
    }

    // ---- Glacial Cascade ----

    /// <summary>The time between two bursts of the fissure (0x141ff6150), less with glacial_cascade_travel_speed_+%.</summary>
    public const double CascadeStepSeconds = 0.03;

    // "An icy fissure which deals damage in a series of bursts culminating in a large spike": upheaval_number_of_spikes bursts from
    // cascade_attack_starting_distance_offset to cascade_attack_base_total_distance, both in cells whatever the area, eased by the
    // exponent; the last stands where the one before it does (0x141ff5b10, 0x141ff5800). Each is cascade_attack_radius_per_stage_+1_per_100
    // / 100 wider than the one before, whole units (0x1416c5ca0). The last is the further set's rectangle,
    // glacial_cascade_attack_final_spike_rect_length long and its area radius to either side, around that place (inferred).
    // That a monster in two bursts is hit by both is inferred.
    private bool AddCascade(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact)
    {
        if (!HitDebuffs || use.Gem.Effect.Id != "GlacialCascadePlayer" || use.Count < 2) return false;
        foreach (var way in FissureAims(use, aim)) AddCascadeWay(use, from, way, contact);
        return true;
    }

    private void AddCascadeWay(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact)
    {
        int spikes = Math.Max(2, use.Value(0, "upheaval_number_of_spikes"));
        double grows = use.Modifiers.RadiusMultiplier, first = use.Value(0, "cascade_attack_starting_distance_offset"), whole = use.Value(0, "cascade_attack_base_total_distance"),
            ease = Math.Max(1, use.Value(0, "cascade_attack_ease_in_exponent_%")) / 100.0, wide = use.Value(0, "active_skill_base_area_of_effect_radius"),
            wider = use.Value(0, "cascade_attack_radius_per_stage_+1_per_100") / 100.0,
            step = CascadeStepSeconds / Math.Max(0.01, 1 + use.Value(0, "glacial_cascade_travel_speed_+%") / 100.0);
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        var (ux, uy) = length > 0 ? (aim.X / length, aim.Y / length) : (1.0, 0.0);
        (int X, int Y) At(double cells) => ((int)Math.Round(from.X + ux * cells), (int)Math.Round(from.Y + uy * cells));
        for (int k = 0; k < spikes; k++)
        {
            bool last = k == spikes - 1;
            double far = first + (whole - first) * Math.Pow(Math.Min(1, k / Math.Max(1.0, spikes - 2)), ease), at = contact + k * step;
            var (min, max) = use.Damage(last ? 1 : 0);
            double radius = last ? AreaCells(use.Value(1, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplierWith(SetArea(use, 1))) : AreaCells(wide + Math.Floor(wider * k), grows);
            double back = last ? AreaCells(use.Value(1, "glacial_cascade_attack_final_spike_rect_length")) * grows : 0;
            _skillHits.Add(new(at, At(far), null, radius + AreaSlack, false, min, max, 0, null, 0, contact, use, last ? 1 : 0)
                { Line = last ? (At(Math.Max(0, far - back / 2)), At(far + back / 2)) : null });
        }
    }

    // Storm Wave: "a bolt of Lightning through the ground in a long fissure ahead of you". The area radius is its length and the
    // secondary one, which its quality widens, how far it goes to either side (inferred from what the two are; all of it at the contact).
    private bool AddFissure(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact)
    {
        if (!HitDebuffs || use.Gem.Effect.Id != "StormWavePlayer") return false;
        double grows = use.Modifiers.RadiusMultiplier, length = AreaCells(use.Value(0, "active_skill_base_area_of_effect_radius"), grows),
            wide = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius"), grows);
        var (min, max) = use.Damage(0);
        foreach (var to in FissureAims(use, aim))
        {
            double far = Math.Sqrt((double)to.X * to.X + (double)to.Y * to.Y);   // all its length, however near the aim is
            var end = far == 0 ? (from.X + (int)Math.Round(length), from.Y) : (from.X + (int)Math.Round(to.X / far * length), from.Y + (int)Math.Round(to.Y / far * length));
            _skillHits.Add(new(contact, end, null, wide + AreaSlack, false, min, max, 0, null, 0, null, use) { Line = (from, end) });
            // Its branches as every fissure's (InstanceSessionPoe2.WarriorFissures.cs), here over what is left of the length (ours).
            double dx = end.Item1 - from.X, dy = end.Item2 - from.Y, reach = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            foreach (var (share, angle) in BranchesOf(use))
            {
                (double X, double Y) way = (dx * Math.Cos(angle) - dy * Math.Sin(angle), dx * Math.Sin(angle) + dy * Math.Cos(angle));
                (int X, int Y) fork = ((int)Math.Round(from.X + (end.Item1 - from.X) * share), (int)Math.Round(from.Y + (end.Item2 - from.Y) * share));
                (int X, int Y) tip = ((int)Math.Round(fork.X + way.X / reach * length * (1 - share)), (int)Math.Round(fork.Y + way.Y / reach * length * (1 - share)));
                _skillHits.Add(new(contact, tip, null, wide + AreaSlack, false, min, max, 0, null, 0, null, use) { Line = (fork, tip) });
            }
        }
        return true;
    }

    // How far a cell is from a line's nearest point.
    private static double FromLine((int X, int Y) p, (int X, int Y) a, (int X, int Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy, t = length == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1);
        double ex = p.X - a.X - t * dx, ey = p.Y - a.Y - t * dy;
        return Math.Sqrt(ex * ex + ey * ey);
    }
}
