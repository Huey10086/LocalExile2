using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Warrior's first strikes and slams (1.0, build 27491293): what follows their own hit.
/// <list type="bullet">
/// <item>Boneshatter: "Heavy Stunning enemies creates a Shockwave ... and granting an Endurance Charge, with higher Rarity
/// monsters granting additional Charges" (1, 2, 3), the shockwave 50 % more from a unique one.</item>
/// <item>Earthquake: Jagged Ground for the detonation time, then the aftershock. "Cannot create Jagged Ground if you already have
/// the maximum number of active patches": such a use has its impact alone.</item>
/// <item>Molten Forge: the anvil lands where it is aimed, <c>skill_unscalable_fall_time_ms</c> after the attack's contact (the client's
/// 0x141ee1450 starts the time at its action's event, as Hammer of the Gods' 0x141ff6660). It then stands (MiscObjects Anvil,
/// warrior_anvil/anvil.ot): each hit counts towards <c>anvil_hit_limit</c>, a Strike gives Forged in Flame and sets off the
/// shockwave, at most one per <c>anvil_shockwave_cooldown_ms</c>. "30% more Area of Effect per 0.1 metres of Knockback the triggering
/// Hit would have caused": with the pushiness its type gives it for that (60). It has an ailment threshold of its own, and while it
/// is ignited the shockwave gains half its physical damage as fire. Inferred: the damage is the player's at the shockwave (as the
/// other bells'), and only attacks ignite it here (a spell's fire does not reach it yet).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Boneshatter ----

    private const string Boneshatter = "BoneshatterPlayer";
    private const string BoneshatterWave = "BoneshatterShockwavePlayer";

    /// <summary>ActionTypes HASH16 of TraumaStrike, Boneshatter's action id in the client.</summary>
    public const ushort TraumaStrikeAction = 0xb52;

    // A strike's own hit stunned the i-th monster heavily.
    private IEnumerable<byte[]> AfterBoneshatter(AttackUse use, int set, int i, double now)
    {
        if (set != 0 || use.Count < 2 || use.Id(1) != BoneshatterWave) yield break;
        var rarity = _monsters[i].Object.Rarity;
        int charges = use.Value(0, rarity switch
        {
            MonsterRarity.Unique => "skill_grant_X_endurance_charges_against_unique_monsters",
            MonsterRarity.Rare => "skill_grant_X_endurance_charges_against_rare_monsters",
            _ => "skill_grant_X_endurance_charges_against_normal_and_magic_monsters",
        });
        if (charges > 0 && !CannotGenerate(SkillStatBag(use.SkillId), ChargeTypePoe2.Endurance))
            foreach (var m in GainChargesWithStats(ChargeTypePoe2.Endurance, charges, now, null, SkillStatBag(use.SkillId))) yield return m;
        double more = rarity == MonsterRarity.Unique ? 1 + use.Value(1, "boneshatter_damage_+%_final_if_created_from_unique") / 100.0 : 1;
        var wave = more == 1 ? use : Weaker(use, more) with { More = use.More * more };
        // The client draws the shockwave only when it is told of it (0x1417a4970).
        var at = MonsterCell(i, now);
        if (Untried.Contains(BoneshatterWaveShown)) yield return InstanceSkillsPoe2.DetachedAction(PlayerId, TraumaStrikeAction, use.SkillId, use.Sequence, InstanceSkillsPoe2.FirstDetachedClone,
            InstanceSkillsPoe2.WaveData(at.X, at.Y, MonsterId(i)));
        foreach (var m in AttackArea(wave, 1, at, SetRadius(use, 1), now)) yield return m;
    }

    // ---- Wing Blast ----

    private const string WingBlastWave = "WingBlastStunExplosionPlayer";

    // "Enemies Primed for Heavy Stun will be stunned, release a shockwave": round the stunned one, more "originating from a Unique enemy". The
    // client draws it by itself at a hit of the blast that is a heavy stun (0x141eca170).
    private IEnumerable<byte[]> AfterWingBlast(AttackUse use, int set, int i, double now)
    {
        if (set != 0 || use.Count < 2 || use.Id(1) != WingBlastWave) return [];
        double more = _monsters[i].Object.Rarity == MonsterRarity.Unique ? 1 + use.Value(1, "wing_blast_shockwave_damage_+%_final_if_created_from_unique") / 100.0 : 1;
        return AttackArea(more == 1 ? use : Weaker(use, more) with { More = use.More * more }, 1, MonsterCell(i, now), SetRadius(use, 1), now);
    }

    // ---- what a set deals more of to its target ----

    private double TargetMore(AttackUse use, int set, int i, double now)
    {
        double more = 1;
        if (use.Value(set, "active_skill_damage_+%_final_against_heavy_stunned_enemies") is var stunned and not 0 && MonsterHeavyStunned(i, now)) more *= 1 + stunned / 100.0;
        if (use.Value(set, "active_skill_damage_+%_final_vs_fully_broken_armour") is var broken and not 0 && MonsterArmourFullyBroken(i, now)) more *= 1 + broken / 100.0;
        return more;
    }

    // ---- the stun threshold of a player who is in the middle of a skill ----

    // active_skill_stun_threshold_+%_while_performing_action (Rolling Slam's quality), with the player's other increases.
    private int PerformingStunThreshold(double now)
    {
        const string While = "active_skill_stun_threshold_+%_while_performing_action";
        return InBubble ? BubbleStat(While) : now < _attackFreeAt && GemAttackOf(_attackSkillInFlight) is { } g ? g.Gem.Effect.Stat(g.Combat, 0, While) : 0;
    }

    // ---- Earthquake ----

    private const string EarthquakeAftershock = "EarthquakeAftershockPlayer";

    private readonly Dictionary<uint, List<double>> _quakePatches = [];

    /// <summary>The patches of Earthquake's Jagged Ground that have not erupted.</summary>
    public int QuakePatches(uint skillId, double now) => _quakePatches.GetValueOrDefault(skillId)?.Count(end => end > now) ?? 0;

    // Whether the ground opens: then it is laid until it erupts at `end`.
    private bool OpenQuake(AttackUse use, (int X, int Y) centre, double end, double now)
    {
        if (!_quakePatches.TryGetValue(use.SkillId, out var patches)) _quakePatches[use.SkillId] = patches = [];
        patches.RemoveAll(t => t <= now);
        if (patches.Count >= use.Value(0, "base_number_of_earthquakes_allowed") + use.Modifiers.Stat("base_number_of_earthquakes_allowed")) return false;
        patches.Add(end);
        double radius = AreaCells(use.Value(0, "active_skill_base_tertiary_area_of_effect_radius")) * use.Modifiers.RadiusMultiplier;
        _stormMessages.AddRange(LayJagged(use, centre, radius, end - now, now, scaled: false));
        return true;
    }

    // ---- what falls from the sky where it is aimed ----

    private const string SlamFallTime = "skill_unscalable_fall_time_ms";

    // How far ahead of the player a slam strikes the ground, however near it is aimed: where the clip's contact event is (the event's
    // position turned by the facing, 0x1420fe960). Read for the classes of these skills alone; any other's, or without one in the data, the
    // weapon's reach.
    private static readonly HashSet<string> StrikesAtItsClip =
        ["EarthquakePlayer", "EarthshatterPlayer", "VolcanicFissurePlayer", "SunderPlayer", "RollingSlamPlayer", SuperchargedSlam, ShieldWallEffect, StampedeEffect];

    private double SlamReach(AttackUse use, string clip, double seconds) =>
        HitDebuffs && StrikesAtItsClip.Contains(use.Gem.Effect.Id) && PlayerContactAt(clip, seconds) is { } at ? Math.Sqrt(at.X * at.X + at.Y * at.Y) / UnitsPerCell : use.Weapon.Range / UnitsPerCell;

    private static string SlamClip(string effect) => effect == SuperchargedSlam ? effect + "|end" : effect;

    private static (int X, int Y) Ahead((int X, int Y) from, (int X, int Y) aim, double cells)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        return length == 0 ? from : ((int)Math.Round(from.X + aim.X * cells / length), (int)Math.Round(from.Y + aim.Y * cells / length));
    }

    // The farthest a skill reaches that is used at a place, in cells: the hands' and its own (0x141d81361).
    private int MaximumAction(AttackUse use) => PlayerMeleeMaximum(use.SkillId, use.Weapon, null) + use.Value(0, "attack_maximum_action_distance_+");

    // Hammer of the Gods falls on the place aimed at, this near at most (its class's own +0x278, 0x1416c7830).
    private const string HammerOfTheGods = "HammerOfTheGodsPlayer";
    private const double HammerFallsWithin = 64;

    // An item's own (the Executioner's guillotine) falls on the target from afar, as far as an attack at range is aimed, where the target was
    // at the use, and nobody walks up first (ours: no stat of the skill has a range).
    private static bool FallsFromAfar(AttackUse use) => ArmourAttacks.Contains(use.Gem.Effect.Id) && use.Value(0, SlamFallTime) > 0;

    private bool AddFall(AttackUse use, IReadOnlyList<Poe2Gems.Hit> hits, (int X, int Y) from, (int X, int Y) aim, double contact)
    {
        if (use.Value(0, SlamFallTime) is not (> 0 and var fall)) return false;
        var centre = Toward(from, aim, use.Gem.Effect.Id == HammerOfTheGods ? HammerFallsWithin : FallsFromAfar(use) ? AttackPoe2.RangedAttackRange : MaximumAction(use));
        // The radius of the set itself, which has what the gem's quality adds (Hammer of the Gods); the hit's own is the level's.
        int radius = SkillModifiers.Radius(use.Value(0, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplier);
        AddAreaHits(use, [.. hits.Select((h, k) => k == 0 && radius > 0 ? h with { Radius = radius } : h)], use.Weapon, contact + fall / 1000.0, centre, null, released: contact);
        return true;
    }

    // ---- the Molten Forge's anvil ----

    private const string MoltenForge = "MoltenForgeFallPlayer", ForgeAnvil = "MoltenForgeAnvilPlayer";

    /// <summary>The anvil's type (MiscObjects 461), its object_size, its set_pushiness_for_knockback_override and how long its state
    /// "recalled" plays before it goes (its StartStateTimer).</summary>
    public const string AnvilObject = "Metadata/Effects/Spells/warrior_anvil/anvil";
    public const double AnvilSize = 6, AnvilShatterSeconds = 1;
    public const int AnvilPushiness = 60;

    /// <summary>Until when the anvil that stands is ignited.</summary>
    public double AnvilIgnitedUntil => _standing.FirstOrDefault(o => o.Anvil)?.IgnitedUntil ?? 0;

    private void PlaceAnvil(AttackUse fall, (int X, int Y) cell, double now)
    {
        if (!HitDebuffs || fall.Gem.Effect.Id != MoltenForge || _gemTable.Triggered(ForgeAnvil) is not { } gem || TriggeredUse(fall.SkillId, gem, now) is not { } use) return;
        var older = _standing.Where(o => o.Anvil).ToList();
        foreach (var o in older.Take(older.Count - Math.Max(1, use.Value(0, "base_number_of_anvils_allowed")) + 1)) RemoveStanding(o);
        double seconds = use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        _standing.Add(new(use, cell, now + seconds, false, use.Value(0, "anvil_hit_limit")) { Anvil = true, Id = PlaceSkillObject(AnvilObject, cell, now, owner: PlayerId) });
    }

    // The player went farther off than the anvil is kept.
    private void RecallAnvils(double now)
    {
        if (!_standing.Any(o => o.Anvil)) return;
        var player = Walk.Cell(now);
        foreach (var o in _standing.Where(o => o.Anvil && Distance(o.Cell, player) > AreaCells(o.Use.Value(1, "anvil_distance_limit_for_recall"))).ToList()) ShatterStanding(o, now);
    }

    private IEnumerable<byte[]> StrikeAnvil(StandingObject o, AttackUse use, int set, int minimum, int maximum, double now)
    {
        IgniteAnvil(o, use, set, minimum, maximum, now);
        if (--o.Left <= 0) ShatterStanding(o, now);
        if (!use.Gem.Effect.Is("Strike")) yield break;
        foreach (var m in SetForgedInFlame(_forgedInFlame + o.Use.Value(0, "anvil_grants_X_forged_in_flame_on_strike_hit"), now)) yield return m;
        if (now < o.Ready || _gemTable.Triggered(ForgeAnvil) is not { } gem) yield break;
        o.Ready = now + o.Use.Value(1, "anvil_shockwave_cooldown_ms") / 1000.0;
        var added = now < o.IgnitedUntil
            ? new Dictionary<string, int> { ["active_skill_base_physical_damage_%_to_gain_as_fire"] = o.Use.Value(1, "anvil_physical_damage_%_as_fire_if_ignited") } : null;
        if (TriggeredUse(o.Use.SkillId, gem, now, added: added) is not { } wave) yield break;
        var player = Walk.Cell(now);
        double knocked = KnockbackFactor(s => use.Value(set, s), use.Has(set, "global_knockback"), use.Modifiers, o.Cell, player, use.KnockbackMore) is double factor
            ? Poe2Knockback.Cells((int)Math.Round((factor - 1) * 100), AnvilPushiness) / AreaCells(1) : 0;
        double wider = Math.Sqrt(1 + o.Use.Value(1, "anvil_area_of_effect_+%_final_per_1_unit_of_knockback") / 100.0 * knocked);
        foreach (var m in ShowTriggered(o.Use.SkillId, gem, o.Cell)) yield return m;
        foreach (var m in AttackArea(wave, 1, o.Cell, SetRadius(wave, 1) * wider, now)) yield return m;
    }

    // The same roll as a monster's (ApplyHitAilments), against the anvil's own ailment threshold.
    private void IgniteAnvil(StandingObject o, AttackUse use, int set, int minimum, int maximum, double now)
    {
        if (use.Has(set, "active_skill_never_freeze_shock_ignite") || use.Has(set, "never_ignite") || use.Modifiers.NeverInflicts.Contains(AilmentPoe2.Ignite)) return;
        int roll = DebuffRandom.Next(minimum, Math.Max(minimum, maximum) + 1);
        double fire = AttackDamageTypes(use, set, roll, RollShare(roll, minimum, maximum)).Fire;
        if (fire <= 0) return;
        Func<string, int> own = s => AilmentStat(use, set, s);
        var increase = HitStatOf(own, use.Modifiers, now);
        double applied = Math.Max(0, 1 + Poe2HitStats.AilmentIncrease(AilmentPoe2.Ignite, increase, false) / 100.0), threshold = Math.Max(1, o.Use.Value(1, "spawned_object_ailment_threshold")),
            chance = use.Modifiers.AilmentChanceOf(AilmentPoe2.Ignite, 100 * ShareChance(fire, threshold, Poe2CombatRules.IgniteChanceMultiplier) * applied)
                * (1 + own("active_skill_ignite_chance_+%_final") / 100.0);
        o.Flammability.Add(chance, Poe2AilmentConstants.FlammabilitySeconds, now);
        if (!use.Has(set, "always_ignite") && DebuffRandom.NextDouble() * 100 >= o.Flammability.Sum(now)) return;
        double until = now + IgniteSeconds * (1 + own("active_skill_ignite_duration_+%_final") / 100.0)
            * use.Modifiers.AilmentDurationOf(AilmentPoe2.Ignite, Poe2HitStats.DurationIncrease(AilmentPoe2.Ignite, increase, WieldedClass() == 6));
        o.IgnitedUntil = Math.Max(o.IgnitedUntil, until);
        if (o.Id != 0) _stormMessages.AddRange(ApplyBuff(o.Id, "ignited", o.IgnitedUntil - now, now, use.SkillId));
    }
}
