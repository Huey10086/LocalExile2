using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Unleashed's Runic Bindings with the Unbound Potential they become, Solus Ipse's Lineage Supports, Reverie's constant flasks, Keeper of the Arc's Runic Influx, The Wanderer's Wayfarer, and Torchoak Step's burning totems. The amounts are KeywordPopups' and the
/// items'; the buffs' stats are those the client's BuffDefinitions name.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string RunicBinding = "runic_binding", UnboundPotential = "runic_fury";

    // ---- Runic Bindings ---------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups Runic Bindings and Unbound Potential: the most of each, how long a Binding lasts, after how long a Potential
    /// is lost; the item's text: how soon after one Binding the next can come.</summary>
    public const int MaximumBindings = 10;
    public const double BindingSeconds = 10, PotentialLostSeconds = 5, BindingEverySeconds = 0.5;

    private double _nextBinding = double.NegativeInfinity;

    // "Each Runic Binding grants 10% reduced Spell Damage and 2% reduced Skill cost Efficiency." A new one starts the time of all anew, as
    // the row's MergeMode 4 does for the other counters.
    private List<byte[]> SetBindings(int count, double now) => SetStacks(RunicBinding, count, MaximumBindings, BindingSeconds, now,
        ("base_skill_cost_efficiency_+%", Poe2Build.Stat(0x5855), -2), ("spell_damage_+%", 26, -10));

    // "Each Unbound Potential grants 20% increased Damage, 10% increased Armour, and 10% increased Energy Shield."
    private List<byte[]> SetPotential(int count, double now) => SetStacks(UnboundPotential, count, MaximumBindings, PotentialLostSeconds, now,
        ("damage_+%", 25, 20), ("physical_damage_reduction_rating_+%", 112, 10), ("maximum_energy_shield_+%", 130, 10));

    // "Gain 1 Runic Binding on Hit with Spells, no more than once every 0.5 seconds"; "cannot be gained while Shapeshifted".
    private List<byte[]> BindOnSpellHit(double now)
    {
        if (_hitBy is not null || Shapeshifted || now < _nextBinding || !WornFlag("gain_runic_binding_stack_on_damaging_spell_hit_once_per_second")) return [];
        _nextBinding = now + BindingEverySeconds;
        return SetBindings(StacksOf(RunicBinding) + 1, now);
    }

    // "Lose all Runic Bindings when you Shapeshift to gain that much Unbound Potential", which "Shapeshift into a Human" ends. From one animal
    // to another the Potential stays.
    private List<byte[]> BindingsOnForm(Poe2ShapeShiftForm to, double now)
    {
        if (to == Poe2ShapeShiftForm.Human) return SetPotential(0, now);
        return StacksOf(RunicBinding) is > 0 and var bindings ? [.. SetBindings(0, now), .. SetPotential(StacksOf(UnboundPotential) + bindings, now)] : [];
    }

    // "will lose one every 5 seconds": before the buffs whose time is over are taken off.
    private List<byte[]> PotentialTick(double now) =>
        _supportBuffs.TryGetValue(UnboundPotential, out double until) && now >= until ? SetPotential(StacksOf(UnboundPotential) - 1, now) : [];

    // ---- Solus Ipse -------------------------------------------------------------------------------------------------

    // "You may only Socket one copy of any given Lineage Support across all of your Skills at once", with "You can Socket {0} additional
    // copies": the client counts the copies in all skills and refuses from 1 + the stat on (0x140535b60). What becomes of the copies when the
    // item is taken off is not read: they stay (inferred). SupportRefused counts them.
    internal const string LineageLimit = "lineage_support_gem_limit_+";

    // ---- Keeper of the Arc ------------------------------------------------------------------------------------------

    internal const string RunicInflux = "has_alternating_damage_taken_+%_final", LessHitDamage = "keeper_of_the_arc_less_hit_damage", LessDotDamage = "keeper_of_the_arc_less_dot_damage";
    private double _influxFrom = double.NaN;
    private int _influxShown;

    // KeywordPopups Runic Influx: "40% less Damage taken from Hits, scaling down to 10% over 10 seconds, at which point it will then scale back up
    // to 40%. It also grants 10% less damage taken from damage over time, scaling up to 40% over 10 seconds, ... scale back down to 10%."
    // In whole percent, evenly over the time, from the moment the item is put on (inferred). 0 without it.
    private int InfluxLess(double now, bool hit)
    {
        if (double.IsNaN(_influxFrom)) return 0;
        double t = (now - _influxFrom) % 20, less = 40 - 3 * (t <= 10 ? t : 20 - t);
        int whole = (int)Math.Round(less, MidpointRounding.AwayFromZero);
        return hit ? whole : 50 - whole;
    }

    private double InfluxTaken(double now, bool hit) => 1 - InfluxLess(now, hit) / 100.0;

    private IEnumerable<byte[]> InfluxTick(Dictionary<string, int> s, double now)
    {
        bool on = S(s, RunicInflux) != 0;
        if (on == double.IsNaN(_influxFrom)) _influxFrom = on ? now : double.NaN;
        int hit = InfluxLess(now, true);
        if (hit == _influxShown) yield break;
        _influxShown = hit;
        foreach (var (buff, less) in new[] { (LessHitDamage, hit), (LessDotDamage, InfluxLess(now, false)) })
            foreach (var m in on ? ApplyBuff(PlayerId, buff, double.PositiveInfinity, now, values: [-less]) : RemoveBuff(PlayerId, buff)) yield return m;
    }

    // ---- The Wanderer: Wayfarer -------------------------------------------------------------------------------------

    internal const string Wayfarer = "keystone_wayfarer", WaypointsVisited = "number_of_waypoints_visited";

    // "+5 to Armour and Evasion Rating per Waypoint Discovered": the armour with the other flat armour before its increases (0x142728590), the
    // evasion after the evasion's increases (0x142728221). "+1% to Elemental Resistances per Waypoint Discovered" (0x142723c00). The keystone's
    // values are the client's own (0x14282c290, 0x14282c210), its "+50% Exploration Radius" (0x14282c190) is the client's alone: the map it uncovers.
    private static int WayfarerRating(Dictionary<string, int> s) => S(s, WaypointsVisited) * (S(s, "armour_and_evasion_rating_+_per_waypoint_discovered") + (S(s, Wayfarer) != 0 ? 5 : 0));
    private static int WayfarerResistance(Dictionary<string, int> s) => S(s, WaypointsVisited) * (S(s, "elemental_resistance_+%_per_waypoint_discovered") + (S(s, Wayfarer) != 0 ? 1 : 0));

    // A waypoint more: the stats that count them.
    private IEnumerable<byte[]> WaypointsCounted()
    {
        if (S(PassiveStatBag(), Wayfarer) == 0) return [];
        ForgetCombatStats();
        return EquipmentStatsMessages();
    }

    // ---- Reverie ----------------------------------------------------------------------------------------------------

    internal const string ConstantLifeFlasks = "non_unique_life_flasks_always_applied_with_no_instant_recovery_only_to_you", LifeFlaskBuff = "flask_effect_life";
    private double _constantFlaskAt = double.NaN;
    private int _constantFlaskShown;   // the life a minute its buff shows; 0 without one

    // "Cannot use Life Flasks. Non-Unique Life Flasks apply their Effects constantly. Recovery from Life Flasks cannot be Instant. Recovery from
    // your Life Flasks cannot be applied to anything other than you": each worn one gives its whole recovery, the instant part too, at the
    // rate of one use, without its charges; not the companions of the player, whom a use may heal.
    private IEnumerable<byte[]> ConstantFlasksTick(Dictionary<string, int> s, double now)
    {
        double from = _constantFlaskAt;
        _constantFlaskAt = now;
        double perSecond = S(s, ConstantLifeFlasks) != 0 ? ConstantFlaskLife() : 0;
        int shown = (int)Math.Round(perSecond * 60);
        if (shown != _constantFlaskShown && FlaskEffectBuff)
            foreach (var m in shown > 0 ? ApplyBuff(PlayerId, LifeFlaskBuff, double.PositiveInfinity, now, values: [shown]) : RemoveBuff(PlayerId, LifeFlaskBuff)) yield return m;
        _constantFlaskShown = shown;
        if (perSecond <= 0 || double.IsNaN(from) || now <= from) yield break;
        double life = perSecond * (now - from);
        foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, life, "flask")) yield return m;
        if (S(s, "life_recovery_from_flasks_also_recovers_ward_%") is > 0 and var ward) foreach (var m in RecoverWard(life * ward / 100.0, now, "flask")) yield return m;
    }

    private double ConstantFlaskLife()
    {
        var stats = PlayerStatBag();
        double sum = 0;
        foreach (var entry in _flasks.Items)
            if (entry.Item.Rarity != ItemRarity.Unique && _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is { Flask: { } flask } type
                && Poe2FlaskRules.KindOf(flask) == Poe2FlaskRules.Kind.Life)
            {
                var use = Poe2FlaskRules.UseOf(flask, entry.Item.Quality, LocalFlaskStats(entry.Item, type), stats, PlayerOnLowLife, PlayerOnLowMana);
                sum += use.Life / Math.Max(0.1, use.Seconds);
            }
        return sum * Poe2PassiveStats.LifeRecoveryRate(stats);
    }

    // ---- Torchoak Step ----------------------------------------------------------------------------------------------

    private const string TotemsIgnite = "unique_torchoak_step_totems_ignite_for_%_max_life", TotemThorns = "totems_gain_fire_thorns_damage_equal_to_x%_of_maximum_life";
    private const double TotemIgniteSeconds = 0.5;   // how often the text does not say (ours): an ignite lasts longer and does not stack
    private double _nextTotemIgnite;

    // "Your Totems Ignite Enemies within a radius of 2 metres as though dealing Base Fire Damage equal to {0}% of their maximum Life": the
    // ignite alone, no hit, scaled as the player's others.
    private IEnumerable<byte[]> TotemsIgniteTick(Dictionary<string, int> s, double now)
    {
        if (S(s, TotemsIgnite) is not (> 0 and var share) || now < _nextTotemIgnite) yield break;
        _nextTotemIgnite = now + TotemIgniteSeconds;
        foreach (var totem in _minions.Where(m => m.IsTotem && m.Life > 0 && now < m.Expires).ToList())
        {
            var at = MinionCell(totem, now);
            int fire = (int)Math.Round(totem.MaximumLife * share / 100.0, MidpointRounding.AwayFromZero);
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && InArea(i, at, AreaCells(20), now))
                {
                    Provoke(i);
                    foreach (var m in ApplyHitAilments(0, _ => 0, f => f is "always_ignite" or "cold_damage_cannot_chill" or "never_shock" or "never_freeze",
                        new SkillModifiers(), i, [(Poe2DamageType.Fire, fire)], now, attack: false)) yield return m;
                }
        }
    }

    // "Totems gain Fire Thorns damage equal to {0}% of their maximum Life": of the totem's, not raised by the player's thorns (inferred). After
    // a monster's melee hit on it, also on the one that destroys it.
    private IEnumerable<byte[]> TotemRetaliates(int i, Minion totem, double now) =>
        totem.IsTotem && HitStats && Poe2PassiveStats.Enabled && MonsterAlive(i) && S(PassiveStatBag(), TotemThorns) is > 0 and var share
            ? ThornsHit(i, new DamagePoe2 { Fire = Math.Round(totem.MaximumLife * share / 100.0) }, null, now) : [];
}
