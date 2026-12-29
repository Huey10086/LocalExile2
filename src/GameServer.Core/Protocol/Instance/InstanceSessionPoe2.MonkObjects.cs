using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What a hit does to the Tempest Bell and the Ice Crystal besides ringing and breaking them (client build 27491293).
/// <list type="bullet">
/// <item>The bell's shockwave (0x141c91d30) gains tempest_bell_physical_damage_%_as_elemental_per_ailment of its physical damage as
/// fire while the bell is ignited, as cold while it is frozen and as lightning while it is shocked (0x141c92350, the three asked at
/// 0x141c925c0; its type cannot be chilled), and deals tempest_bell_damage_+%_final_per_time_hit more for each hit it has taken.
/// Its thresholds are the set's spawned_object_ailment_threshold.</item>
/// <item>A hit that would knock back makes it larger by tempest_bell_area_of_effect_+%_final_per_1_unit_of_knockback for each whole
/// cell the bell would go (0x141c91b80 to 0x141c91c08), by the bell's own pushiness of 60 (tempest_bell_base.ot).</item>
/// <item>Skills that consume Freeze, and those with destroy_frost_wall_segment_on_hit, shatter a crystal at once (the keyword Ice
/// Crystals). The "more damage in a larger area" are ice_crystal_shatter_detonation_damage_+%_final and ..._area_of_effect_+%_final
/// of the crystal's own skill (0x1426b8f60, 0x1427375ba); Frozen Locus has neither.</item>
/// <item>An enemy's swing that reaches the crystal damages it, by frost_wall_damage_taken_+%_final_from_enemies. The crystal is in
/// nobody's way (OrbOfIce.ot: non_blocking_but_hittable).</item>
/// </list>
/// Inferred: the hit that rings the bell counts itself, for its ailments and for the number of hits; a swing reaches what lies in
/// front of the monster within its reach; monsters do not choose the crystal as a target.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>tempest_bell_base.ot set_pushiness_for_knockback_override.</summary>
    public const int BellPushiness = 60;

    private const string BellPerHit = "tempest_bell_damage_+%_final_per_time_hit", BellPerCell = "tempest_bell_area_of_effect_+%_final_per_1_unit_of_knockback",
        BellPerAilment = "tempest_bell_physical_damage_%_as_elemental_per_ailment", CrystalFromEnemies = "frost_wall_damage_taken_+%_final_from_enemies";

    // The ailments a bell has.
    internal sealed class BellAilments
    {
        public double IgnitedUntil = double.NegativeInfinity, FrozenUntil = double.NegativeInfinity, ShockedUntil = double.NegativeInfinity;
        public TimedModifiersPoe2 Flammability { get; } = new();
        public Bar Freeze { get; } = new();
    }

    private void AilBell(StandingObject bell, AttackUse use, int set, int minimum, int maximum, double now)
    {
        double threshold = bell.Use.Value(2, "spawned_object_ailment_threshold");
        if (threshold <= 0 || maximum <= 0) return;
        int damage = DebuffRandom.Next(minimum, Math.Max(minimum, maximum) + 1);
        var types = AttackDamageTypes(use, set, damage, RollShare(damage, minimum, maximum));
        var mods = SupportMechanicsPoe2.Ailments ? use.Modifiers : new SkillModifiers();
        int Stat(string s) => use.Value(set, s);
        bool Flag(string f) => use.Has(set, f);
        var increase = HitStatOf(Stat, mods, now);
        bool projectile = mods.SkillTypes.Contains("Projectile"), none = Flag("active_skill_never_freeze_shock_ignite");
        double Applied(AilmentPoe2 a) => Math.Max(0, 1 + Poe2HitStats.AilmentIncrease(a, increase, projectile) / 100.0);
        double Lasting(AilmentPoe2 a) => mods.AilmentDurationOf(a, Poe2HitStats.DurationIncrease(a, increase, WieldedClass() == 6));
        bool Can(AilmentPoe2 a, string never) => !none && !Flag(never) && !mods.NeverInflicts.Contains(a);
        var on = bell.Ailments;
        if (types.Fire > 0 && Can(AilmentPoe2.Ignite, "never_ignite"))
        {
            on.Flammability.Add(mods.AilmentChanceOf(AilmentPoe2.Ignite, 100 * ShareChance(types.Fire, threshold, Poe2CombatRules.IgniteChanceMultiplier) * Applied(AilmentPoe2.Ignite))
                * (1 + Stat("active_skill_ignite_chance_+%_final") / 100.0), Poe2AilmentConstants.FlammabilitySeconds, now);
            if (Flag("always_ignite") || DebuffRandom.NextDouble() * 100 < on.Flammability.Sum(now))
            {
                on.IgnitedUntil = now + IgniteSeconds * Lasting(AilmentPoe2.Ignite);
                ShowOnBell(bell, "ignited", on.IgnitedUntil - now, now, use.SkillId);
            }
        }
        if (types.Lightning > 0 && Can(AilmentPoe2.Shock, "never_shock")
            && DebuffRandom.NextDouble() * 100 < mods.AilmentChanceOf(AilmentPoe2.Shock, 100 * ShareChance(types.Lightning, threshold, Poe2CombatRules.ShockChanceMultiplier) * Applied(AilmentPoe2.Shock))
                * (1 + Stat("active_skill_shock_chance_+%_final") / 100.0))
        {
            on.ShockedUntil = now + ShockSeconds * Lasting(AilmentPoe2.Shock);
            ShowOnBell(bell, "shocked", on.ShockedUntil - now, now, use.SkillId, (int)Poe2AilmentConstants.BaseShockMagnitude);
        }
        if (types.Cold > 0 && now >= on.FrozenUntil && Can(AilmentPoe2.Freeze, "never_freeze") && !Flag("never_freeze_or_chill")
            && on.Freeze.Add(types.Cold * BarStats(Stat, Flag, mods).FreezeMore * Applied(AilmentPoe2.Freeze) * Poe2AilmentConstants.FreezeDamageScale, threshold, now))
        {
            on.FrozenUntil = now + FreezeLasts(use.SkillId, null, now);
            ShowOnBell(bell, "frozen", on.FrozenUntil - now, now, use.SkillId);
        }
    }

    /// <summary>Whether the client is given the bell's ailments: on unless <c>Game_POE2_BELL_AILMENTS=0</c>. No such object
    /// had been sent a buff before, and a wrong one can close the game.</summary>
    public static bool BellAilmentsShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BELL_AILMENTS") != "0";

    private static readonly string[] BellBuffs = ["ignited", "frozen", "shocked"];

    // The bell shows its ailments as any other body does, by the buffs: its type has Buffs and pictures of its own for these three
    // (set_ignite_on_me_art_variation_override and its like). A shock's strength is not worked out for a bell: the base.
    private void ShowOnBell(StandingObject bell, string buff, double seconds, double now, uint skillId, params int[] values)
    {
        if (BellAilmentsShown && bell.Id != 0) _stormMessages.AddRange(ApplyBuff(bell.Id, buff, seconds, now, skillId, values: values));
    }

    private void ClearBell(StandingObject o)
    {
        if (o is { Bell: true, Id: not 0 }) foreach (string buff in BellBuffs) _stormMessages.AddRange(RemoveBuff(o.Id, buff));
    }

    // The shockwave a hit rings: `hits` have rung the bell with this one, `far` is how far it would have gone, in cells.
    private (AttackUse Use, double Radius) BellWave(StandingObject bell, int hits, double far, double now)
    {
        const int Wave = 2;
        int gain = bell.Use.Value(Wave, BellPerAilment);
        var extra = new Dictionary<string, int>();
        foreach (var (type, until) in new[] { ("fire", bell.Ailments.IgnitedUntil), ("cold", bell.Ailments.FrozenUntil), ("lightning", bell.Ailments.ShockedUntil) })
            if (now < until && gain != 0) extra[$"active_skill_base_physical_damage_%_to_gain_as_{type}"] = gain;
        // Made anew only for what the ailments add: the rest stays as it was at the use.
        var use = extra.Count == 0 ? bell.Use : WithPlayerDamage(bell.Use with { Extra = extra, Typed = null }, now) is { Typed: not null } made
            ? bell.Use.More == 1 ? made : Weaker(made, bell.Use.More) : bell.Use;
        double more = 1 + hits * bell.Use.Value(Wave, BellPerHit) / 100.0, area = 1 + Math.Floor(far + 0.5) * bell.Use.Value(Wave, BellPerCell) / 100.0;
        if (more != 1) use = Weaker(use, more) with { More = use.More * more };
        return (use, SetRadius(bell.Use, Wave) * Math.Sqrt(area));
    }

    /// <summary>Whether the bell nearest to a cell is ignited, frozen and shocked.</summary>
    public (bool Ignited, bool Frozen, bool Shocked) BellAilmentsAt((int X, int Y) cell, double now)
    {
        lock (_lock)
            return _standing.Where(o => o.Bell).MinBy(o => Distance(o.Cell, cell))?.Ailments is { } a ? (now < a.IgnitedUntil, now < a.FrozenUntil, now < a.ShockedUntil) : default;
    }

    // How far a hit from `from` would knock the bell, in cells; 0 for one that does not knock back.
    private double BellKnock(StandingObject bell, AttackUse use, int set, (double X, double Y) from) =>
        KnockbackPercent(s => use.Value(set, s), use.Has(set, "global_knockback"), use.Modifiers, bell.Cell, from, use.KnockbackMore, never: use.Has(set, CannotKnockback)) is short percent
            ? Poe2Knockback.Cells(percent, BellPushiness) : 0;

    // Whether a hit shatters an Ice Crystal whatever its life.
    private static bool ShattersCrystals(AttackUse use, int set) =>
        use.Own(set, FreezeEater) is not null || Shatters(use, set) || use.Has(set, "destroy_frost_wall_segment_on_hit");

    // The i-th monster's swing from `at` towards `aim`.
    private IEnumerable<byte[]> SwingReachesCrystals(int i, World.Poe2Monsters.Attack attack, (int X, int Y) at, (int X, int Y) aim, double now)
    {
        var sent = new List<byte[]>();
        foreach (var o in _standing.Where(o => !o.Bell).ToList())
        {
            if (!_standing.Contains(o) || Distance(at, o.Cell) > MonsterReach(i) + o.Size
                || (aim.X - at.X) * (o.Cell.X - at.X) + (aim.Y - at.Y) * (o.Cell.Y - at.Y) < 0) continue;
            double damage = _random.Next(attack.MinimumDamage, Math.Max(attack.MinimumDamage, attack.MaximumDamage) + 1) * MonsterDamageMore(i, now);
            double lost = Math.Clamp(damage * (1 + o.Use.Value(0, CrystalFromEnemies) / 100.0), 0, o.Left);
            o.Left -= lost;
            sent.AddRange(SplinterIce(o, lost, now));
            if (o.Left <= 0) sent.AddRange(BreakCrystal(o, false, now, byMonster: true));
        }
        return sent;
    }
}
