using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Supports of what stands or is held for a while (build 27491293):
/// <list type="bullet">
/// <item>Deadly Resolve: a stage for each second the supported skill is channelled, one spent for a slash at who hits the player,
/// "1% more damage per {0} of your Armour, up to 200%" (0x1426c4b30: whole parts of the armour);</item>
/// <item>Font of Blood, of Mana, of Anger: what a supported totem gives to the player and the allies within 4 metres;</item>
/// <item>Galvanising Blades: "{0}% more Melee damage with Melee Weapons per Supported Buried Blade within 2 metres, up to a maximum of 5
/// Blades"; Quench: a Frenzy Charge for cold damage and chilled ground round the blades;</item>
/// <item>Grounding Rod: on a monster the supported skill electrocuted, until that ends; a hit of a chaining lightning beam sets off
/// Lightning Burst.</item>
/// </list>
/// Ours, because no file names them: a new stage of Deadly Resolve makes all of them last anew; two fonts of a kind give the stronger one.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Deadly Resolve ----

    private const string ResolveBuff = "dangerous_resolve_tracker", ResolveEffect = "TriggeredDeadlyResolvePlayer";
    private const int ResolveMostMore = 200;

    private (uint Skill, int Stages, double Until, double Next, double Ready) _resolve;

    /// <summary>The stages of Deadly Resolve.</summary>
    public int ResolveStages(double now) { lock (_lock) return now < _resolve.Until ? _resolve.Stages : 0; }

    private void ResolveTick(double now)
    {
        if (_resolve.Stages > 0 && now >= _resolve.Until) _resolve.Stages = 0;
        if (_channel is not { Until: null } on || GemModifiers(on.Skill) is not { IsEmpty: false } m || m.Stat("gain_dangerous_resolve_stack_per_X_ms_channeling") is not (> 0 and var each))
        {
            _resolve.Next = 0;
            return;
        }
        if (_resolve.Skill != on.Skill) _resolve = (on.Skill, 0, 0, 0, _resolve.Ready);
        if (_resolve.Next == 0) _resolve.Next = on.From + each / 1000.0;
        if (now < _resolve.Next) return;
        _resolve.Next += each / 1000.0;
        double seconds = m.Stat("dangerous_resolve_stack_duration_ms") / 1000.0;
        (_resolve.Stages, _resolve.Until) = (Math.Min(m.Stat("maximum_dangerous_resolve_stacks"), _resolve.Stages + 1), now + seconds);
        _stormMessages.AddRange(ApplyBuff(PlayerId, ResolveBuff, seconds, now, on.Skill, stacks: _resolve.Stages));
    }

    // The i-th monster hit the player.
    private void DeadlyResolve(int i, double now)
    {
        if (_resolve.Stages <= 0 || now >= _resolve.Until || now < _resolve.Ready || _gemTable?.Triggered(ResolveEffect) is not { } gem) return;
        uint skill = _resolve.Skill;
        (_resolve.Stages, _resolve.Ready) = (_resolve.Stages - 1, now + GemModifiers(skill).Stat("dangerous_resolve_explosion_cooldown_ms") / 1000.0);
        int left = _resolve.Stages;
        double until = _resolve.Until;
        Schedule(now, t =>
        {
            List<byte[]> sent = left > 0 ? [.. ApplyBuff(PlayerId, ResolveBuff, Math.Max(0, until - t), t, skill, stacks: left)] : [.. RemoveBuff(PlayerId, ResolveBuff)];
            var (from, to) = (Walk.Cell(t), MonsterCell(i, t));
            int per = Ready(skill, gem, to, t)?.Stat("dangerous_resolve_attack_damage_+1%_final_per_X_armour") ?? 0;
            double more = per > 0 ? 1 + Math.Min(ResolveMostMore, (int)PlayerArmour(t) / per) / 100.0 : 1;
            if (_playerLife <= 0 || Ready(skill, gem, to, t, more) is not { } slash) return sent;
            sent.AddRange(ShowTriggered(skill, gem, to));
            foreach (int k in MonstersInCone(from, (to.X - from.X, to.Y - from.Y), slash.Radius - AreaSlack, slash.Stat("dangerous_resolve_cone_angle") / 2.0, t))
                sent.AddRange(slash.Hit(k, from, t));
            return sent;
        });
    }

    // ---- fonts ----

    private const string BloodFont = "allies_in_font_of_blood_radius_leech_%_of_my_physical_damage_as_life", ManaFont = "allies_in_font_of_mana_radius_leech_%_of_my_physical_damage_as_mana",
        AngerFont = "allies_in_font_of_anger_radius_non_skill_base_all_damage_%_to_gain_as_fire_with_attacks", AngerGain = "non_skill_base_all_damage_%_to_gain_as_fire_with_attacks";
    private static uint AngerKey => 17466u;
    private static uint BladeFontKey => 27942u;

    // A totem with a font, and who stands in it.
    private bool InFont(Minion totem, string radius, (int X, int Y) at, double now) =>
        totem.TotemRadius > 0 && totem.Supports?.Stat(radius) is > 0 and var units && Distance(MinionCell(totem, now), at) <= AreaCells(units);

    // A supported totem dealt physical damage: the allies in its font leech a share of it.
    private IEnumerable<byte[]> FontLeech(Minion totem, int i, int dealt, double now)
    {
        if (dealt <= 0 || totem.Supports is not { } m || (totem.Elements & Poe2SkillKinds.Element.Physical) == 0) yield break;
        double leeched = Poe2CombatRules.LeechDamage(dealt) * Poe2CombatRules.LeechFactor(MonsterLeechResistance(i));
        var player = Walk.Cell(now);
        if (_playerLife > 0 && m.Stat(BloodFont) is > 0 and var life && InFont(totem, "font_of_blood_radius", player, now))
            foreach (var msg in Leech(InstanceCombatPoe2.LifePool, leeched * RavenousLeech(i, now) * life / 100)) yield return msg;
        if (_playerLife > 0 && m.Stat(ManaFont) is > 0 and var mana && InFont(totem, "font_of_mana_radius", player, now))
            foreach (var msg in Leech(InstanceCombatPoe2.ManaPool, leeched * mana / 100)) yield return msg;
        if (m.Stat(BloodFont) is not (> 0 and var share)) yield break;
        foreach (var ally in _minions.Where(a => a.TotemRadius <= 0 && a.Life > 0 && a.Life < a.MaximumLife && InFont(totem, "font_of_blood_radius", MinionCell(a, now), now)).ToList())
            if (HealAlly(ally, leeched * RavenousLeech(i, now) * share / 100) is { } healed) yield return healed;
    }

    private int AngerFontAt((int X, int Y) at, double now) => _minions.Where(t => InFont(t, "font_of_anger_radius", at, now)).Select(t => t.Supports!.Stat(AngerFont)).DefaultIfEmpty(0).Max();

    // The more damage of a melee attack within reach of supported blades.
    private int BladeFontAt((int X, int Y) at)
    {
        if (_blades.Count == 0) return 0;
        var near = _blades.Select(b => b.Use.Modifiers).Zip(_blades, (m, b) => (More: m.Stat("support_buried_blade_fountain_melee_weapon_damage_+%_final"), Radius: m.Stat("buried_blade_damage_font_radius"), b.Cell))
            .Where(b => b.More > 0 && Distance(b.Cell, at) <= AreaCells(b.Radius)).Select(b => b.More).OrderByDescending(more => more).Take(5);
        return near.Sum();
    }

    private IEnumerable<byte[]> FontTick(double now)
    {
        var at = Walk.Cell(now);
        int anger = _minions.Count == 0 || _playerLife <= 0 ? 0 : AngerFontAt(at, now), blades = _playerLife <= 0 ? 0 : BladeFontAt(at);
        return [.. FontStat("totem_aura_font_of_anger", AngerGain, AngerKey, anger, now),
            .. FontStat("support_buried_blade_damage_fountain_aura", "melee_weapon_damage_+%_final_from_buried_blades_damage_font", BladeFontKey, blades, now)];
    }

    private IEnumerable<byte[]> FontStat(string buff, string stat, uint key, int value, double now)
    {
        bool had = _spiritStats.TryGetValue(buff, out var held);
        if (value == 0 ? !had : had && held![0].Value == value) return [];
        return [.. value == 0 ? RemoveBuff(PlayerId, buff) : ApplyBuff(PlayerId, buff, double.PositiveInfinity, now),
            .. value == 0 ? GiveSpiritStats(buff, now) : GiveSpiritStats(buff, now, (stat, key, value))];
    }

    // What the fonts add to an ally's hits: the anger font's fire as more damage (its type is not told apart: a minion's hit has one set of types).
    private double AllyFontMore(Minion m, double now)
    {
        if (CastsSpells(m)) return 1;
        var at = MinionCell(m, now);
        return (1 + (m.TotemRadius > 0 ? 0 : AngerFontAt(at, now)) / 100.0) * (m.Monster.Attack?.Projectile is null ? 1 + BladeFontAt(at) / 100.0 : 1);
    }

    // ---- Quench ----

    private const string QuenchStat = "support_consume_X_frenzy_charge_to_create_chilled_ground_around_buried_blades",
        QuenchGain = "support_buried_blade_%_damage_to_gain_as_cold_when_consuming_frenzy_charges_for_chilled_ground";

    /// <summary>"causing the Triggering Skill to consume a Frenzy Charge if possible to Gain Cold damage" (GemEffects QuenchSupport), of a skill
    /// that is channelled too: Blade Plunge's strike and blast. On unless <c>Game_POE2_QUENCH_TRIGGERING=0</c>.</summary>
    public static bool QuenchTriggering { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_QUENCH_TRIGGERING") != "0";

    // The use of the supported skill, and its blades', gain cold when the use took a Frenzy Charge.
    private int QuenchCold(uint skillId) => WithCharge(skillId, ChargeTypePoe2.Frenzy, QuenchStat) > 0 ? GemModifiers(skillId).Stat(QuenchGain) : 0;

    private int _quenched;

    private IEnumerable<byte[]> QuenchGround(uint skillId, SkillModifiers blade, (int X, int Y) cell, double now)
    {
        if (QuenchCold(skillId) <= 0) return [];
        var m = GemModifiers(skillId);
        return AddGround(new("ChilledGround", 0, cell, AreaCells(m.Stat("support_chilly_blades_chilled_ground_radius")) * blade.RadiusMultiplier,
            m.Stat("support_chilly_blades_chilled_ground_duration_ms") / 1000.0 * GroundDuration(blade), Hostile: false, Dot: [], Key: $"quench:{_quenched++}")
        {
            Grows = GroundGrowth(blade, m.Stat("support_chilly_blade_ground_effect_radius_+%_per_second"), m.Stat("support_chilly_blade_ground_effect_radius_+%_max")),
        }, now);
    }

    // ---- Ancestral Advantage ----

    private (int Attacks, double Until, double Ready) _advantage = (0, 0, double.NegativeInfinity);

    // The supported skill consumed Parried: "causing your next Strike or Slam after doing so to be Ancestrally Boosted".
    private void GainAdvantage(uint skillId, SkillModifiers m, double now)
    {
        if (m.Stat("ancestral_advantage_ancestrally_boost_next_X_attacks_on_consuming_parried") is not (> 0 and var attacks) || now < _advantage.Ready) return;
        double seconds = m.Stat("ancestral_advantage_duration_ms") / 1000.0;
        _advantage = (attacks, now + seconds, now + m.Stat("ancestral_advantage_cooldown_ms") / 1000.0);
    }

    private bool HasAdvantage(double now) => _advantage.Attacks > 0 && now < _advantage.Until;

    private bool TakeAdvantage(Poe2Gems.Gem gem, double now)
    {
        if (!HasAdvantage(now) || !gem.Effect.Is("Strike") && !gem.Effect.Is("Slam")) return false;
        _advantage.Attacks--;
        return true;
    }

    // ---- Catalysing Elements ----

    // An elemental ground has boosted what the supported skill made (the whirlwinds of the spear skills, Twister's twisters and Tornado's storm): the discharge of its element.
    private IEnumerable<byte[]> CatalysingDischarge(uint skillId, (int X, int Y) at, DamageType element, double now)
    {
        if (GemModifiers(skillId).Stat("support_catalysing_elements_triggers_elemental_discharge") == 0 || GemOf(skillId) is not { } g) return [];
        int set = element switch { DamageType.Fire => 1, DamageType.Lightning => 2, _ => 3 };
        var gem = _gemTable?.Triggered(g.Gem.Effect.Is("Attack") ? "TriggeredCatalysingDischargeAttackPlayer" : "TriggeredCatalysingDischargePlayer");
        if (Ready(skillId, gem, at, now, set: set) is not { } discharge || !Take(discharge, now)) return [];
        return ShowTriggered(skillId, discharge.Gem, at).Concat(TriggeredArea(discharge, at, now));
    }

    // ---- Grounding Rod ----

    private const string RodBuff = "grounding_rod", BurstEffect = "TriggeredLightningBurstPlayer";

    // By monster: the skill whose support put the rod on it.
    private readonly Dictionary<int, uint> _groundingRods = [];

    /// <summary>The monsters with a Grounding Rod.</summary>
    public IReadOnlyCollection<int> GroundingRods(double now) { lock (_lock) return [.. _groundingRods.Keys.Where(i => MonsterAlive(i) && MonsterElectrocuted(i, now))]; }

    private IEnumerable<byte[]> PutGroundingRod(uint skillId, int i, double now)
    {
        _groundingRods[i] = skillId;
        return ApplyBuff(MonsterId(i), RodBuff, double.PositiveInfinity, now, skillId);
    }

    private IEnumerable<byte[]> RodTick(double now)
    {
        foreach (int i in _groundingRods.Keys.Where(i => !MonsterAlive(i) || !MonsterElectrocuted(i, now)).ToList())
        {
            _groundingRods.Remove(i);
            foreach (var m in RemoveBuff(MonsterId(i), RodBuff)) yield return m;
        }
    }

    // A hit of a chaining lightning beam on the i-th monster (where it was, it may have died of it).
    private IEnumerable<byte[]> RodStruck(int i, (int X, int Y) at, double now)
    {
        if (!_groundingRods.TryGetValue(i, out uint skill) || Ready(skill, _gemTable?.Triggered(BurstEffect), at, now) is not { } burst || !Take(burst, now)) return [];
        return ShowTriggered(skill, burst.Gem, at).Concat(TriggeredArea(burst, at, now));
    }
}
