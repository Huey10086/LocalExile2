using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's allies (its minions, companions and totems) in a fight: their own defences and critical hits, and what the player's
/// auras, banners and "Allies in your Presence" modifiers add to them.
/// <list type="bullet">
/// <item><b>What reaches an ally</b> (<see cref="AllyStat"/>): the auras of <c>SceptreAuraStats</c> and allies_in_presence_* within the
/// presence, a banner's stats within the banner's own radius. An increase adds up with the ally's own, and the client is told of the
/// ones it has a stat for.</item>
/// <item><b>A hit on one</b>: critical as on the player (InstanceSessionPoe2.MonsterCriticals.cs), and evaded by the rule the client uses for a player's minion (1 − 0.95 E / (E + 4 A)); each part of it less
/// its resistance (at most 75 and the added maximum, never above 90); a physical part less its armour's share, at most
/// 75 %; then its energy shield, of which chaos takes twice as much. Armour, evasion, energy shield and resistances are its type's
/// (<see cref="Poe2Monsters.Armour"/>, <see cref="Poe2Monsters.Evasion"/>, <see cref="Poe2Monsters.MinionEnergyShield"/>).</item>
/// <item><b>A minion's hit</b>: it always hits (PlayerMinionIntrinsicStats row 1, global_always_hit), and has its critical chance (5 %,
/// a mage's spell its own) for <see cref="Poe2CombatRules.PlayerMinionCriticalBonus"/> more. A totem uses the player's stats and has
/// no such roll yet.</item>
/// </list>
/// Inferred: a totem's defences follow a minion's rules; an ally's shield recharges as a player's does (4 seconds, then an eighth a second).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The player's "Allies in your Presence" stats behind an ally's own stat.
    private static readonly Dictionary<string, string> PresenceNames = new()
    {
        ["base_resist_all_elements_%"] = "allies_in_presence_resist_all_elements_%",
        ["base_chaos_damage_resistance_%"] = "allies_in_presence_chaos_damage_resistance_%",
        ["additional_maximum_all_elemental_resistances_%"] = "allies_in_presence_additional_maximum_all_elemental_resistances_%",
        ["base_physical_damage_reduction_rating"] = "allies_in_presence_physical_damage_reduction_rating",
        ["accuracy_rating"] = "allies_in_presence_accuracy_rating",
        ["critical_strike_chance_+%"] = "allies_in_presence_critical_strike_chance_+%",
        ["base_critical_strike_multiplier_+"] = "allies_in_presence_critical_strike_multiplier_+",
        ["base_movement_velocity_+%"] = "allies_in_presence_movement_speed_+%",
        ["damage_+%"] = "allies_in_presence_damage_+%",
        ["physical_damage_+%"] = "allies_in_presence_physical_damage_+%",
        ["elemental_damage_+%"] = "allies_in_presence_elemental_damage_+%",
        ["chaos_damage_+%"] = "allies_in_presence_chaos_damage_+%",
        ["attack_speed_+%"] = "allies_in_presence_attack_speed_+%",
        ["cast_speed_+%"] = "allies_in_presence_cast_speed_+%",
    };

    private (string Id, uint Key, int Value)[] _presenceAuras = [];   // of the skills that are on (SceptreAurasTick)

    private bool InPresence(Minion m, double now) => Distance(MinionCell(m, now), Walk.Look(now)) <= PresenceCells();

    private bool InBanner(Minion m, double now) => _banner is { } b && now < b.Until && !AurasSpareAllies && Distance(MinionCell(m, now), b.Cell) <= b.Radius;

    /// <summary>What the player's auras, banner and modifiers for allies add to a stat of this one.</summary>
    private int AllyStat(Minion m, string stat, double now)
    {
        int sum = PresenceNames.GetValueOrDefault(stat) is { } name ? PresenceStat(m, name, now) : 0;
        sum += (m.Tamed?[stat] ?? 0) + TamedAuraOn(m, stat, now);
        if (stat == "critical_strike_chance_+%") sum += HolyRareStat(m, now, stat);
        if (_presenceAuras.Length > 0 && !AurasSpareAllies && InPresence(m, now)) sum += _presenceAuras.Where(a => a.Id == stat).Sum(a => a.Value);
        if (_banner is { } banner && InBanner(m, now)) sum += banner.Stats.Where(s => s.Id == stat).Sum(s => s.Value);
        if (_carried.Count > 0) sum += CarriedOver(m, now).SelectMany(b => b.Stats).Where(s => s.Id == stat).Sum(s => s.Value);
        return sum;
    }

    // The player's stat for its minions, or for its totems, which are none (KeywordPopups Totem); a Shade is neither.
    private int OwnStat(Minion m, string minion, string? totem = null) =>
        (Poe2PassiveStats.Enabled && m.Shade is null && (m.TotemRadius > 0 ? totem : minion) is { } id ? PassiveStatBag().GetValueOrDefault(id) : 0)
        + (m.Shade is null && (m.TotemRadius > 0 ? totem : minion) is { } gems ? MinionGemStat(m.SkillId, gems) : 0)
        + (m.TotemRadius > 0 && totem is not null ? m.Supports?.Stat(totem) ?? 0 : 0);   // Reinforced Totems

    // ---- A hit on an ally ----

    internal static readonly (Poe2DamageType Type, string Stat, string Minion)[] AllyResistances =
    [
        (Poe2DamageType.Fire, "base_fire_damage_resistance_%", "minion_fire_damage_resistance_%"),
        (Poe2DamageType.Cold, "base_cold_damage_resistance_%", "minion_cold_damage_resistance_%"),
        (Poe2DamageType.Lightning, "base_lightning_damage_resistance_%", "minion_lightning_damage_resistance_%"),
    ];

    private int AllyResistance(Minion m, Poe2DamageType type, double now)
    {
        var (uncapped, maximum) = AllyResistanceSums(m, type, now);
        return Poe2CombatRules.CappedResistance(uncapped, maximum);
    }

    private (int Uncapped, int Maximum) AllyResistanceSums(Minion m, Poe2DamageType type, double now)
    {
        if (OwnStat(m, "minion_resistances_equal_yours") != 0) return ResistanceSumsLocked(type, now);   // with your own maximum (0x142724580)
        // Its type's own, as a monster's: a spectre and a minion at the normal rarity, a companion at the rare one (Path of Building's).
        int own = AllyBaseResistance(m, type, m.Companion ? MonsterRarity.Rare : MonsterRarity.Normal);
        if (type == Poe2DamageType.Chaos)
            return (own + HolyRareStat(m, now, "base_chaos_damage_resistance_%") + SquireResistance(m, type) + OwnStat(m, "minion_chaos_resistance_%", "totem_chaos_resistance_%")
                + CompanionStat(m, "companion_chaos_resistance_%") + CompanionStatInPresence(m, "companions_in_presence_base_chaos_damage_resistance_%", now) + AllyStat(m, "base_chaos_damage_resistance_%", now),
                Poe2CombatRules.BaseMaxResistance);
        if (Array.Find(AllyResistances, r => r.Type == type) is not { Stat: { } stat } of) return (0, Poe2CombatRules.BaseMaxResistance);
        int value = own + HolyRareStat(m, now, stat) + HolyRareStat(m, now, "base_resist_all_elements_%")
            + SquireResistance(m, type) + OwnStat(m, of.Minion) + OwnStat(m, "minion_elemental_resistance_%", "totem_elemental_resistance_%")
            + CompanionStat(m, "companion_elemental_resistance_%") + CompanionStatInPresence(m, "companions_in_presence_base_resist_all_elements_%", now)
            + (m.Supports?.Stat("minion_elemental_resistance_%") ?? 0) + (m.Supports?.Stat(of.Minion) ?? 0)
            + (m.Shade is { } shade ? GemModifiers(shade.SkillId).Stat("support_shade_all_elemental_resistance_%") : 0)
            + AllyStat(m, stat, now) + AllyStat(m, "base_resist_all_elements_%", now);
        int maximum = Poe2CombatRules.BaseMaxResistance + OwnStat(m, "minion_maximum_all_elemental_resistances_%", "totem_maximum_all_elemental_resistances_%")
            + OwnStat(m, of.Minion.Replace("minion_", "minion_base_maximum_")) + AllyStat(m, "additional_maximum_all_elemental_resistances_%", now) + (m.Tamed?[stat.Replace("base_", "base_maximum_")] ?? 0);
        if (_holyLinks.Count > 0) maximum += HolyRareStat(m, now, stat.Replace("base_", "base_maximum_"));
        return (value, maximum);
    }

    private static int AllyBaseResistance(Minion m, Poe2DamageType type, MonsterRarity rarity) => m.Monster.Variety is not { } v ? 0
        : v.ResistanceRows is not null ? v.BaseResistance(type, rarity, m.Monster.Level)
        : v.Resistances?[type switch { Poe2DamageType.Fire => 0, Poe2DamageType.Cold => 1, Poe2DamageType.Lightning => 2, _ => 3 }] ?? 0;

    // As for the wild monster (BaseArmour, BaseEvasion), these are additions to the type ratio,
    // before level scaling. The tamed beast has retained affixes but no wild rarity multipliers.
    private int TamedRatio(Minion m, string stat) => MonsterTypeArmour ? m.Tamed?[stat] ?? 0 : 0;

    private double AllyArmour(Minion m, double now) => m.Monster is not { Variety: { ArmourRatio: { } ratio } v, LevelStats: { } level } || v.Resistances is null && !MonsterTypeArmour ? 0
        : (Poe2Monsters.Armour(ratio + TamedRatio(m, "monster_additional_strength_ratio_%_for_armour") + HolyRareStat(m, now, "monster_additional_strength_ratio_%_for_armour"), level.Level) + SquireArmour(m) + AllyStat(m, "base_physical_damage_reduction_rating", now) + ArmourGrantedTo(m, now))
            * (1 + AllyStat(m, "armour_evasion_+%_final_from_defiance_banner", now) / 100.0) + ChampionStat(m, "base_total_armour_+", now);

    private double AllyEvasion(Minion m, double now) => m.Monster is not { Variety: { EvasionRatio: { } ratio } v, LevelStats: { } level } || v.Resistances is null && !MonsterTypeArmour ? 0
        : (Poe2Monsters.Evasion(ratio + TamedRatio(m, "monster_additional_dexterity_ratio_%_for_evasion") + HolyRareStat(m, now, "monster_additional_dexterity_ratio_%_for_evasion"), level.Level) + LineageEvasion(m, now) + SquireEvasion(m)) * Math.Max(0, 1 + OwnStat(m, "minion_evasion_rating_+%") / 100.0)
            * (1 + AllyStat(m, "armour_evasion_+%_final_from_defiance_banner", now) / 100.0) + ChampionStat(m, "base_total_evasion_+", now);

    // The life a monster's hit takes from an ally; null: it evades or blocks it. Its energy shield is already less.
    private int? AllyTakes(Minion m, int monster, Poe2Monsters.Attack attack, int damage, double now)
    {
        m.Evaded = false;
        if (!CombatRules) return damage;
        if (AllyEvasion(m, now) is > 0 and var evasion && _monsters[monster].LevelStats?.Accuracy is > 0 and var accuracy)
        {
            double chance = Poe2OffenceCalc.HitChance(accuracy, (int)Math.Round(evasion, MidpointRounding.AwayFromZero), againstPlayer: true);
            // The client counts it for a minion as for the player, by the minion's own object id (0x14232ede0; the chance of is_player_minion is the player's, 0x142bac350).
            bool landed = EvasionAsClient && attack.Sequence is { } action && action != NoActionSequence
                ? m.Evasion.Hits((int)(chance * 100), now, CombatRandom, World.EvasionEntropy.ClientStart(m.Id, action)) : CombatRandom.NextDouble() < chance;
            if (m.Evaded = !landed) return null;
        }
        if (SquireBlock(m) is > 0 and var block && CombatRandom.Next(100) < block) return null;
        if (MonsterCriticals && HitTypes.CriticalChance(_monsters[monster].VarietyId, attack.Projectile is not null, attack.Effect) is > 0 and var critical
            && CombatRandom.NextDouble() * Poe2OffenceCalc.MaxCriticalChance < Poe2OffenceCalc.CriticalChance(critical, 0, ModAndAuraStat(monster, "critical_strike_chance_+%"), 0))
        {
            // As in CriticalBonusOn, reduce the extra part only. An ordinary hit is unchanged.
            int less = InheritedHitStat(m, now, "base_self_critical_strike_multiplier_-%");
            int bonus = (int)Math.Round(Poe2CombatRules.MonsterCriticalBonus * Math.Max(0, 1 - less / 100.0), MidpointRounding.AwayFromZero);
            damage = (int)Math.Round(damage * Poe2CombatRules.CriticalMultiplier(bonus), MidpointRounding.AwayFromZero);
        }
        damage = (int)Math.Round(damage * (1 + MinionShock(m, now)), MidpointRounding.AwayFromZero);
        double other = 0, chaos = 0;
        (m.HitRaw, m.HitLanded) = (default, default);
        foreach (var part in (attack.HitProfile ?? HitTypes.HitOf(_monsters[monster].VarietyId, attack.Projectile is not null, attack.Effect)).Split(damage))
        {
            // "Minions take {0}% of Physical Damage as Lightning Damage".
            double shifted = part.Type == Poe2DamageType.Physical && m.TotemRadius <= 0 ? part.Amount * Math.Min(100, PassiveStat("minion_physical_hit_and_dot_damage_%_taken_as_lightning")) / 100.0 : 0;
            other += shifted * Poe2CombatRules.ResistFactor(shifted > 0 ? AllyResistance(m, Poe2DamageType.Lightning, now) : 0);
            double amount = part.Amount - shifted;
            double taken = part.Type == Poe2DamageType.Physical
                ? amount * (1 - Math.Min(Poe2CombatRules.MonsterMaxPhysicalReduction / 100.0,
                    OwnStat(m, "minion_additional_physical_damage_reduction_%", "totem_additional_physical_damage_reduction_%") / 100.0 + Poe2CombatRules.ArmourReduction(AllyArmour(m, now), amount, 100)))
                : part.Amount * Poe2CombatRules.ResistFactor(AllyResistance(m, part.Type, now));
            if (part.Type == Poe2DamageType.Chaos) chaos += taken; else other += taken;
            Note(part.Type, amount, taken);
            if (shifted > 0) Note(Poe2DamageType.Lightning, shifted, shifted * Poe2CombatRules.ResistFactor(AllyResistance(m, Poe2DamageType.Lightning, now)));
        }
        double undeflected = other + chaos > 0 ? MinionDeflects(m, monster, now) : 1;
        (other, chaos) = (other * undeflected, chaos * undeflected);
        if (MinionGuardTakes(m, other + chaos, now) is > 0 and var guarded)
        {
            double share = Math.Max(0, 1 - guarded / (other + chaos));
            (other, chaos) = (other * share, chaos * share);
        }
        if (m.EnergyShield > 0 && other + chaos > 0)
        {
            double absorbed = Math.Min(chaos, m.EnergyShield / 2), rest = Math.Min(other, m.EnergyShield - 2 * absorbed);
            m.EnergyShield -= 2 * absorbed + rest;
            m.RechargeFrom = now + Poe2CombatRules.EnergyShieldRechargeDelaySeconds;
            (chaos, other) = (chaos - absorbed, other - rest);
        }
        return (int)Math.Round(other + chaos, MidpointRounding.AwayFromZero);

        // What its ailments go by (InstanceSessionPoe2.MinionAilments.cs).
        void Note(Poe2DamageType type, double raw, double landed)
        {
            m.HitRaw = Plus(m.HitRaw, type, raw);
            m.HitLanded = Plus(m.HitLanded, type, landed);
        }
        static DamagePoe2 Plus(DamagePoe2 d, Poe2DamageType type, double more) => type switch
        {
            Poe2DamageType.Fire => d with { Fire = d.Fire + more }, Poe2DamageType.Cold => d with { Cold = d.Cold + more },
            Poe2DamageType.Lightning => d with { Lightning = d.Lightning + more }, Poe2DamageType.Chaos => d with { Chaos = d.Chaos + more },
            _ => d with { Physical = d.Physical + more },
        };
    }

    // ---- Its energy shield, and what the client is told ----

    private int AllyMaximumShield(Minion m, double now)
    {
        int own = m.Monster is { Variety: { } v, LevelStats: { } level } ? Poe2Monsters.MinionEnergyShield(v, level) : 0;
        double all = (own + SquireShield(m) + m.MaximumLife * (OwnStat(m, "minion_maximum_life_%_to_gain_as_maximum_energy_shield") + AllyStat(m, "base_maximum_life_%_to_gain_as_total_energy_shield", now)
            + HolyRareStat(m, now, "base_maximum_life_%_to_gain_as_total_energy_shield")) / 100.0)
            * Math.Max(0, 1 + OwnStat(m, "minion_maximum_energy_shield_+%", "totem_energy_shield_+%") / 100.0);
        return (int)Math.Round(all, MidpointRounding.AwayFromZero) + AllyStat(m, "base_total_maximum_energy_shield_+", now);
    }

    private const double AllyStepSeconds = 0.25;   // ours: how often each ally is looked at
    private double _nextAllies;

    private IEnumerable<byte[]> AlliesTick(double now)
    {
        if (!CombatRules || _minions.Count == 0 || now < _nextAllies) return [];
        double step = _nextAllies > 0 ? Math.Min(now - _nextAllies + AllyStepSeconds, 1) : 0;
        _nextAllies = now + AllyStepSeconds;
        var sent = new List<byte[]>();
        foreach (var m in _minions.Where(m => m.Life > 0))
        {
            var told = AllyStatsTold(m, now);
            if (!told.SequenceEqual(m.Told))
            {
                var gone = m.Told.Where(o => told.All(n => n.Key != o.Key)).Select(o => (o.Key, 0));
                sent.AddRange(InstanceCombatPoe2.StatsUpdate(m.Id, m.Monster.Object.WeaponSets, [.. gone, .. told]));
                m.Told = told;
            }
            sent.AddRange(AllyShieldTick(m, step, now));
            // "Totems Regenerate {0}% of maximum Life per second" (the stat is per minute).
            if (m.IsTotem && m.DiesAt is null && m.Life < m.MaximumLife && S(CombatStatsLocked(now), "totems_regenerate_%_life_per_minute") is > 0 and var perMinute)
            {
                m.LifeRest += m.MaximumLife * perMinute / 100.0 / 60 * step;
                if ((int)m.LifeRest is > 0 and var whole)
                {
                    (m.Life, m.LifeRest) = (Math.Min(m.MaximumLife, m.Life + whole), m.LifeRest - whole);
                    sent.Add(InstanceCombatPoe2.LifeUpdate(m.Id, m.Life));
                }
            }
        }
        return sent;
    }

    // The auras' and the banner's stats on this one that the client has a key for.
    private (uint Key, int Value)[] AllyStatsTold(Minion m, double now)
    {
        var all = InPresence(m, now) && !AurasSpareAllies ? _presenceAuras.AsEnumerable() : [];
        if (_banner is { } banner && InBanner(m, now)) all = all.Concat(banner.Stats);
        if (_carried.Count > 0) all = all.Concat(CarriedOver(m, now).SelectMany(b => b.Stats));
        var told = all.Select(s => (s.Key, s.Value));
        if (IsSquire(m)) told = told.Concat(SquireDefencesTold(m, now));
        return [.. told.Where(s => s.Value != 0 && s.Key != Poe2CharacterStats.MovementVelocityPermyriad && s.Key != ActionSpeedStat).GroupBy(s => s.Key).Select(g => (g.Key, g.Sum(s => s.Value))).OrderBy(s => s.Key)];
    }

    private IEnumerable<byte[]> AllyShieldTick(Minion m, double step, double now)
    {
        int maximum = AllyMaximumShield(m, now);
        if (double.IsNaN(m.RechargeFrom)) (m.EnergyShield, m.RechargeFrom) = (maximum, now);   // whole when it is summoned
        if (now >= m.RechargeFrom && m.EnergyShield < maximum)
            m.EnergyShield += maximum * Poe2CombatRules.EnergyShieldRechargePerSecond * Math.Min(step, now - m.RechargeFrom);
        m.EnergyShield = Math.Min(m.EnergyShield, maximum);
        if ((int)m.EnergyShield == m.ShieldTold) yield break;
        m.ShieldTold = (int)m.EnergyShield;
        yield return InstanceCombatPoe2.LifeUpdate(m.Id, m.ShieldTold, InstanceCombatPoe2.EnergyShieldPool);
    }

    // ---- A minion's hit ----

    // The factor of its critical hit on the i-th monster, rolled; 1: none. It is of the whole hit, what a sceptre adds too.
    // A commanded skill's own chance (1/100 %) and bonus in place of its variety's.
    private double AllyCritical(Minion m, int i, double now, int? ownChance = null, int ownBonus = 0)
    {
        if (!CombatRules || !MonsterCriticals || m.TotemRadius > 0 || m.Monster.Variety is not { } v) return 1;
        // A spell has its own chance, or none; an attack has the variety's.
        int own = ownChance ?? SquireUsing(m)?.Critical ?? (m.With is { } with && HitTypes.Knows(with.Id) ? HitTypes.CriticalChance(v.Id, false, with.Id) : v.Critical);
        if (own <= 0) return 1;
        var supports = HitSupports(m);
        if (supports?.CannotCrit == true) return 1;
        var blindside = BlindsideOn(supports, i, now);
        var (often, hard) = PerAttackCritical(m, now);
        double chance = own / 100.0 * Math.Max(0, 1 + (OwnStat(m, "minion_critical_strike_chance_+%") + AllyStat(m, "critical_strike_chance_+%", now) + SquireStat(m, "critical_strike_chance_+%") + (supports?.CriticalChanceIncrease ?? 0) + LeverageOn(supports, i, now) + often) / 100.0)
            * (supports?.CriticalChanceMore ?? 1) * blindside.Chance
            + MonsterCriticalWeakness(i, now);
        int bonus = Poe2OffenceCalc.CriticalBonus(Poe2CombatRules.PlayerMinionCriticalBonus, 0,
            OwnStat(m, "minion_critical_strike_multiplier_+") + AllyStat(m, "base_critical_strike_multiplier_+", now) + SquireStat(m, "base_critical_strike_multiplier_+") + (supports?.Stat("base_critical_strike_multiplier_+") ?? 0) + ownBonus + hard,
            supports is null ? 0 : (int)Math.Round(((1 + supports.Stat(SkillModifiers.PinpointBonus) / 100.0) * (1 + supports.Stat(SkillModifiers.OverextendBonus) / 100.0) - 1) * 100));
        bonus = CriticalBonusOn(i, (int)Math.Round(bonus * blindside.Bonus, MidpointRounding.AwayFromZero));
        bool critical = CombatRandom.NextDouble() * 100 < chance;
        measure?.Emit("monster_critical", now, m.Id, MonsterId(i), new { chance_percent = chance, bonus, critical }, m.SkillId);
        if (critical) { m.CriticalAt = now; MinionCritical(m, i, now); }
        return critical ? Poe2CombatRules.CriticalMultiplier(bonus) : 1;
    }

    // The increases of damage the allies get, and War Banner's more damage with attacks.
    private double AllyDamageIncrease(Minion m, double now) => (AllyStat(m, "damage_+%", now)
        + (m.Elements.HasFlag(Poe2SkillKinds.Element.Physical) ? AllyStat(m, "physical_damage_+%", now) : 0)
        + ((m.Elements & (Poe2SkillKinds.Element.Fire | Poe2SkillKinds.Element.Cold | Poe2SkillKinds.Element.Lightning)) != 0 ? AllyStat(m, "elemental_damage_+%", now) : 0)
        + (m.Elements.HasFlag(Poe2SkillKinds.Element.Chaos) ? AllyStat(m, "chaos_damage_+%", now) : 0)) / 100.0;

    private double AllyDamageMore(Minion m, double now) => CultivatedDamage(m, now) *
        (!CastsSpells(m) && _banner?.Rule.Reservation == WarBannerEffect && InBanner(m, now) ? WarBannerAttackMore : SigilAllyMore(m, now) * CarriedWarMore(m, now)) * AllyFontMore(m, now);

    // War Banner carried by Enduring Legacy: to the allies that attack.
    private double CarriedWarMore(Minion m, double now) => CastsSpells(m) || _carried.Count == 0 ? 1
        : CarriedOver(m, now).FirstOrDefault(b => b.Rule.Reservation == WarBannerEffect)?.AttackMore ?? 1;

    private double AllyMoveSpeed(Minion m, double now) => Math.Max(0.1, 1 + (AllyStat(m, "base_movement_velocity_+%", now) + Puppet(PuppetMoveSpeed, now) + CompanionStat(m, "companion_movement_speed_%") + UniqueTamedStat(m, "tame_beasts_unique_movement_velocity_+%")
        + (HasOnslaught(m, now) ? OnslaughtMovement : 0)
        + OwnStat(m, "minion_movement_speed_+%") + (now - m.CriticalAt < RecentlySeconds ? OwnStat(m, "minion_movement_speed_+%_if_crit_recently") : 0)) / 100.0);
}
