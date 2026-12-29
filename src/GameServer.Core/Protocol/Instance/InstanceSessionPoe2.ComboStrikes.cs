using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The strikes whose next use is another one (Ice Strike, Tempest Flurry), and the attacks that consume a shock or the Power
/// Charges. The clips of such a strike are a `then` chain, whose next part is the client's (ClipPart). The part's index names the stat
/// set (0x141c18430: the last part <c>statset_index_for_final_animation_combo_index</c>, before it the second's to the
/// sixth's), whose <c>supplementary_stat_container_attack_speed_+%_final</c> slows it.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private static readonly string[] ComboSetStats = ["", "second", "third", "fourth", "fifth", "sixth"];

    // The last use of a strike with a sequence: its skill, which part it was and when it ends.
    private (uint Skill, int Part, double End)? _comboStrike;
    private bool _finalAgain;   // its last part was the second in succession

    /// <summary>The part of its sequence the last such strike was (0 the first).</summary>
    public int ComboPart => _comboStrike?.Part ?? 0;

    private (int Part, int Set, bool Again, bool Final)? NextComboStrike(AttackUse use, double swing, double now)
    {
        int? final = use.Own(0, "statset_index_for_final_animation_combo_index");
        // Shadow Assault names its last strike by its number alone.
        if (!HitDebuffs || final is null && !ComboSetStats.Skip(1).Any(n => use.Own(0, $"statset_index_for_{n}_animation_combo_index") is not null)) { _comboStrike = null; return null; }
        if (_usedReadied && ReadiedSet(use.Gem.Effect) > 0) { _comboStrike = null; return null; }   // from Ready Stance: the final strike at once
        int parts = PlayerClips.Parts(ClassRow.ObjectType, use.Gem.Effect.Id, MainHand?.Stance, OffHand?.Stance);
        if (parts < 2) { _comboStrike = null; return null; }
        var last = _comboStrike is { } had && had.Skill == use.SkillId && swing < had.End + Poe2AnimationClips.ChainSeconds ? _comboStrike : null;
        // "Final Strikes can be performed twice in succession" (0x14221260f): the last part once more, before the first follows it.
        bool again = !_finalAgain && last is { } l && l.Part == parts - 1 && use.Modifiers.Stat(Poe2PassiveStats.FinalStrikeAgain) != 0;
        // The final one with Finality, too: Strikes skip to it.
        int part = again || Finality(swing) || use.Ambushing && use.Has(0, SkipsWhenAmbushing) ? parts - 1 : ClipPart(use.Gem.Effect.Id, swing, now) ?? 0;
        int set = part == parts - 1 && final is int finale ? finale : part == 0 || part >= ComboSetStats.Length ? 0 : use.Own(0, $"statset_index_for_{ComboSetStats[part]}_animation_combo_index") ?? 0;
        return (part, set < use.Count ? set : 0, again, part == parts - 1);
    }

    internal const string RepeatsFinal = "repeat_last_step_of_combo_attack", FasterBefore = "support_crescendo_non_final_strike_attack_speed_+%",
        FinalBoosted = "final_strike_is_ancestrally_boosted";   // Ancestral Crescendo

    // The attack's values with the part's own speed. Crescendo II's, for every strike but the final one, is added to the whole percent of
    // the hand's speed, as the client does (0x141d86291).
    private Poe2Gems.Combat? AtComboSpeed(AttackUse use, int part, int set)
    {
        var c = use.Combat;
        if (c is not null && set > 0 && use.Own(set, "supplementary_stat_container_attack_speed_+%_final") is not (null or 0) and { } more)
            c = c with { ActionTimeMultiplier = c.ActionTimeMultiplier / Math.Max(0.01, 1 + more / 100.0) };
        // Shadow Assault names no final strike: it is the clip's last part.
        bool final = part > 0 && (use.Own(0, "statset_index_for_final_animation_combo_index") is int finale ? set == finale
            : part == PlayerClips.Parts(ClassRow.ObjectType, use.Gem.Effect.Id, MainHand?.Stance, OffHand?.Stance) - 1);
        if (c is not null && !final && use.Modifiers.Stat(FasterBefore) is not 0 and var faster)
            c = c with { ActionTimeMultiplier = (1 + c.AttackSpeed / 100.0) / Math.Max(0.01, 1 + (AttacksPoe2.SpeedPercent(c) + faster) / 100.0) };
        return c;
    }

    // "The third use strikes three times" (Tempest Flurry): its clip has three damage patterns; a fourth contact event after them strikes nothing.
    private static int ComboHits(AttackUse use, int set) => use.Id(set) == "TempestFlurryPlayerThirdStrike" ? 3 : 1;

    // ---- a consumed shock ----

    // "If the target is Shocked, Consume their Shock to release a Lightning shockwave around the target and grant you a Power Charge".
    private bool EatsShock(AttackUse use, int set, int i, double now) =>
        use.OwnFlag(set, "base_consume_enemy_shock_on_hit") && (set == 0 || use.Id(set) == StagFinal) && now < SpellAilmentOf(i).ShockUntil;

    // A monster's shock is consumed: gone, unless the player reapplies it.
    private List<byte[]> EndShock(int i, double now)
    {
        var (was, lasting) = (ShockOf(SpellAilmentOf(i), now), SpellAilmentOf(i).ShockFor);
        SpellAilmentOf(i).ShockUntil = now;
        List<byte[]> sent = [.. RemoveBuff(MonsterId(i), "shocked"), .. ReapplyShock(i, was, lasting, now)];
        _consumedUntil[(i, "shocked")] = now + ConsumeImmunitySeconds;
        return sent;
    }

    private IEnumerable<byte[]> ConsumeShock(AttackUse use, int i, double now)
    {
        var sent = EndShock(i, now);
        if (use.Id(0) == StagStrikes)
        {
            Stampede(use, i, now);
            return sent;
        }
        if (use.Gem.Is("GeneratesCharges")) sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Power, 1, now, null, SkillStatBag(use.SkillId)));
        if (use.Count > 1)
        {
            if (ShockWaveShown && use.Id(0) == SiphoningStrike) sent.Add(ShockWave(use, i));
            sent.AddRange(AttackArea(use, 1, MonsterCell(i, now), SetRadius(use, 1), now));
        }
        return sent;
    }

    private const string SiphoningStrike = "SiphoningStrikePlayer";

    /// <summary>Whether the client is told of Siphoning Strike's shockwave: on unless <c>Game_POE2_SIPHON_WAVE=0</c>. Seen right in the lab on 2026-12-27.</summary>
    public static bool ShockWaveShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SIPHON_WAVE") != "0";

    // The client draws the shockwave round the enemy whose id its action in progress is given, as one raw u32 (0x1417b2920, 0x1417b2d60).
    private byte[] ShockWave(AttackUse use, int i) =>
        InstanceSkillsPoe2.ActionData(PlayerId, (ushort)use.Gem.Effect.Action, use.SkillId, use.Sequence, BitConverter.GetBytes(MonsterId(i)));

    // ---- Falling Thunder ----

    private const string ThunderBolts = "FallingThunderProjectilePlayer";

    // The Power Charges a use consumes, all of them.
    private int TakePower(Poe2Gems.Gem gem, uint skillId, double now)
    {
        if (!HitDebuffs || gem.Effect.Sets?.Any(s => s.Id is ThunderBolts or FlickerStrike) != true || ConsumesNoCharges(skillId)) return 0;
        _stormMessages.AddRange(ConsumeCharges(ChargeTypePoe2.Power, int.MaxValue, now, out int taken, GemModifiers(skillId).Stat(KeepsCharges)));
        return ChargeBenefit(ChargeTypePoe2.Power, taken, skillId);
    }

    // Its projectiles: so many per charge (0x141fcdca0). What the charges add to their damage is the calculators
    // (0x1426be030; WithPlayerDamage gives them the number). They fly forwards from the impact. How they spread is ours (AttackFollowUpsPoe2.ConeDegrees).
    private void ThunderVolley(AttackUse use, int set, (int X, int Y) point, (double X, double Y) way, double now)
    {
        int count = use.PowerCharges * use.Value(set, "lightning_strike_base_number_of_projectiles_per_power_charge");
        if (count <= 0) return;
        var (min, max) = use.Damage(set);
        if (way == (0, 0)) way = use.Aim;     // his clip has carried him to the very place
        double facing = way == (0, 0) ? 0 : Math.Atan2(way.Y, way.X);
        var together = new VolleyHitsPoe2();
        for (int k = 0; k < count; k++)
        {
            double a = facing + (count == 1 ? 0 : (k / (count - 1.0) - 0.5) * AttackFollowUpsPoe2.ConeDegrees * Math.PI / 180);
            _skillProjectiles.Add(new SkillProjectile
            {
                X = point.X, Y = point.Y, Ux = Math.Cos(a), Uy = Math.Sin(a), Release = now, Length = use.Flight((0, 0)).Length, FromPlayer = false,
                Minimum = min, Maximum = max, Use = use, Set = set, PierceLeft = use.Has(set, "always_pierce") ? int.MaxValue : 0, Hits = together.For(use.Has(set, VolleyHitsPoe2.ShotgunFlag)),
                CellsPerSecond = ProjectileGeometry ? AttackProjectileSpeed(ThunderBolts) : ProjectileCellsPerSecond,
            });
        }
    }

    // ---- Ice Fragments ----

    // Each fragment has its own landing time, even when two land in the same cell.
    private readonly record struct FragmentFlight((int X, int Y) Cell, double Down);

    private sealed class FragmentGroup(AttackUse use, List<FragmentFlight> flights, double until)
    {
        public AttackUse Use { get; } = use;
        public List<FragmentFlight> Flights { get; } = flights;
        public List<(int X, int Y)> Cells => [.. Flights.Select(f => f.Cell)];
        public double Until { get; } = until;
        public double Wider { get; init; } = 1;     // the factor of the nodes on its radius
        public HashSet<int>? Struck { get; init; }  // whom one of those fired together has damaged, when they go off one by one
        public HashSet<int>? StruckAgain { get; init; }     // the same of their second detonation
    }

    private readonly List<FragmentGroup> _fragments = [];

    /// <summary>The Ice Fragments that wait to detonate.</summary>
    public int WaitingFragments => _fragments.Sum(f => f.Flights.Count);

    // "This arrow will Trigger Ice Fragments on impact": the fragments fly skill_fragment_min_ to max_firing_distance any way,
    // lie there and detonate after base_skill_detonation_time; "if multiple Fragments are fired at the same time, only one of
    // them can damage a single enemy" (KeywordPopups Fragment). The level's base_number_of_projectiles adds to the skill's (its
    // first level's is 0).
    private void TriggerFragments(AttackUse by, (int X, int Y) centre, double now)
    {
        if (!HitDebuffs || by.Gem.Effect.Id != "EscapeShotPlayer" || _gemTable.Triggered("EscapeShotIceFragmentPlayer") is not { } gem
            || GemOf(by.SkillId) is not { } own || gem.At(own.Level)?.Combat is not { } level || TriggeredUse(by.SkillId, gem, now) is not { } use) return;     // with the supports that take it
        var stats = gem.Effect.Sets![0].Stats;
        int count = stats["base_number_of_projectiles"] + (level.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats.GetValueOrDefault("base_number_of_projectiles") ?? 0);
        ScatterFragments(use, count, centre, now);
    }

    // Scattered Fragments overrides the distance on the fragment, not the arrow which created it.
    internal static (int Least, int Most) FragmentRange(SkillModifiers mods, int least, int most)
    {
        if (mods.Stat("skill_fragment_min_firing_distance_override") is > 0 and var lo) least = lo;
        if (mods.Stat("skill_fragment_max_firing_distance_override") is > 0 and var hi) most = hi;
        return (least, Math.Max(least, most));
    }

    // Where and when they come down that the client does not draw itself (InstanceSessionPoe2.FragmentPlaces.cs): how far is the client's
    // rule (FragmentFlies). Only Scattered Fragments gives a speed variation, and only its fragments take time to land: that time and the
    // variation's roll for each one are inferred. The fuse counts from the use.
    private IEnumerable<FragmentFlight> FragmentFlights(string effect, ushort sequence, int speedMore, SkillModifiers mods,
        (int X, int Y) centre, int count, int least, int most, Random random, double now, (double Facing, double Half)? cone = null)
    {
        int variation = mods.Stat("support_scattered_fragments_projectile_speed_+%_variation_final");
        if (sequence == NoActionSequence) sequence = _clientSequence;
        double speed = variation != 0 && Poe2Spells.ProjectileSpeeds.TryGetValue(effect, out var units)
            ? units / UnitsPerCell * (1 + speedMore / 100.0) * SpeedFactor(mods) : 0;
        for (int k = 0; k < count; k++)
        {
            double angle = cone is { } c ? c.Facing + (random.NextDouble() * 2 - 1) * c.Half : (k + random.NextDouble()) * Math.Tau / count;
            double far = FragmentFlies(mods, least, most, random);
            double seconds = speed > 0 ? Math.Abs(far) / (speed * SpeedVariation(variation, sequence, (byte)(k + 2), PlayerId)) : 0;
            yield return new(((int)Math.Round(centre.X + far * Math.Cos(angle)), (int)Math.Round(centre.Y + far * Math.Sin(angle))), now + seconds);
        }
    }

    private void ScatterFragments(AttackUse use, int count, (int X, int Y) centre, double now)
    {
        count = FragmentsFired(use.Gem, count, now);
        double fuse = FuseMs(use.Modifiers, use.Value(0, "base_skill_detonation_time"),
            Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "fragment_skill_detonation_time_+%") : 0) / 1000.0;   // combined_skill_detonation_time_+% of a Fragment skill
        double wider = FragmentWider(use.Gem, use.Modifiers, fuse);
        if (ShowFragments(use.SkillId, use.Gem, use.Modifiers, id => use.Value(0, id), centre, count, SetRadius(use, 0), now) is { } shown)
        {
            HashSet<int> first = [], second = [];
            foreach (var (cell, late) in shown)
            {
                var one = new FragmentGroup(use, [new(cell, now)], now + fuse + late) { Wider = wider, Struck = first, StruckAgain = second };
                _fragments.Add(one);
                Schedule(one.Until, t => DetonateFragments(one, t));
            }
            return;
        }
        var flights = FragmentFlights(use.Gem.Effect.Id, use.Sequence, use.Value(0, "active_skill_projectile_speed_+%_final"), use.Modifiers, centre, count,
            use.Value(0, "skill_fragment_min_firing_distance"), use.Value(0, "skill_fragment_max_firing_distance"), DebuffRandom, now);
        var group = new FragmentGroup(use, [.. flights], now + fuse) { Wider = wider };
        _fragments.Add(group);
        Schedule(group.Until, t => DetonateFragments(group, t));
    }

    // Freezing Salvo: "For each time it Repeats normally, it will also Repeat an additional time targeting a different Ice
    // Fragment in its area of effect if able". The area is its secondary radius, which nothing else of the skill uses
    // (inferred); no two repeats of a use take the same fragment. The additional shot lands with the repeat it goes with (ours).
    private void SeekFragment(AttackUse use, (int X, int Y) centre, double at, HashSet<(int X, int Y)> sought)
    {
        if (!HitDebuffs || use.Gem.Effect.Id != "FreezingSalvoPlayer") return;
        Schedule(at, now =>
        {
            double reach = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier);
            var near = _fragments.SelectMany(f => f.Flights).Where(f => f.Down <= now).Select(f => f.Cell)
                .Concat(_pieces.Where(p => p.Ice && p.Down <= now).Select(p => p.Cell))
                .Where(c => Distance(c, centre) <= reach && !sought.Contains(c)).ToList();
            if (near.Count == 0) return [];
            var cell = near.MinBy(c => Distance(c, centre));
            sought.Add(cell);
            return StrikeAround(use, cell, now);
        });
    }

    // One area of the attack's first set, at a cell.
    private IEnumerable<byte[]> StrikeAround(AttackUse use, (int X, int Y) cell, double now)
    {
        double radius = SetRadius(use, 0) + AreaSlack;
        var (min, max) = use.Damage(0);
        for (int i = 0; i < _monsters.Count; i++)
            if (_monsterLife[i] > 0 && InArea(i, cell, radius, now))
                foreach (var m in HitMonster(i, min, max, 0, cell, melee: false, now, use, 0)) yield return m;
    }

    private IEnumerable<byte[]> DetonateFragments(FragmentGroup group, double now, bool second = false, bool pulled = false)
    {
        if (!second)
        {
            if (!_fragments.Remove(group) && !pulled) yield break;
            if (DetonateAgain(group.Use.Gem, group.Cells) is { Count: > 0 } again)
                Schedule(now + SecondBlastSeconds, t => DetonateFragments(new(group.Use, [.. again.Select(c => new FragmentFlight(c, t))], t) { Wider = group.Wider, Struck = group.StruckAgain }, t, second: true));
        }
        double radius = SetRadius(group.Use, 0) * group.Wider + AreaSlack;
        var (min, max) = group.Use.Damage(0);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsterLife[i] <= 0) continue;
            if (group.Cells.Where(c => InArea(i, c, radius, now)).Select(c => ((int X, int Y)?)c).FirstOrDefault() is not { } from || group.Struck?.Add(i) == false) continue;
            foreach (var m in HitMonster(i, min, max, 0, from, melee: false, now, group.Use, 0)) yield return m;
        }
    }
}
