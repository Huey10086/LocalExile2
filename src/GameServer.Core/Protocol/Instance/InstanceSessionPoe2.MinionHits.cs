using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A minion's hit by its damage types: the types of its own skill (data/poe2/monster-hit-types.json: a Skeletal Arsonist's bomb is
/// 30 % physical, 70 % fire), what the player's stats let it gain, each part against the monster's armour or resistance, and the
/// ailments of the parts by the same rules and constants as the player's, with the minion's own modifiers in place of the player's.
/// And what else the player's stats give the minions: life back, revival, speed, area and the Command skills' numbers.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // A stat of the player's or the summoning gem's for this minion, with its supports'.
    private int MinionStat(Minion m, string stat) => OwnStat(m, stat) + (m.TotemRadius > 0 ? 0 : m.Supports?.Stat(stat) ?? 0);

    private static bool RevivedRecently(Minion m, double now) => now - m.RevivedAt <= RecentlySeconds;

    // ---- the parts of a hit ----

    private Poe2HitTypes.Hit? OwnHit(Minion m) => !m.OwnTypes ? null
        : HitTypes.HitOf(m.Monster.VarietyId, m.Monster.Attack?.Projectile is not null, m.HitEffect ?? m.Monster.Attack?.Effect);

    // The hit by type: the skill's own, else its elements alike; then the conversion of the physical part, then the gains (of what is
    // there after it, as the player's hits).
    private DamagePoe2 MinionParts(Minion m, double damage, double now) => MinionPartsWithAdded(m, damage, now, default);

    private DamagePoe2 MinionPartsWithAdded(Minion m, double damage, double now, DamagePoe2 added)
    {
        if (DealsNoDamage(m)) return default;
        DamagePoe2 parts;
        if (m.Casting is { Total: > 0 } spell) parts = DamagePoe2.From(t => damage * spell[t] / spell.Total);
        else if (IsSquire(m) && _squireParts is { Total: > 0 } dealt) parts = DamagePoe2.From(t => damage * dealt[t] / dealt.Total);
        else if (OwnHit(m) is { } own) parts = DamagePoe2.From(t => damage * own.Types.Where(x => TypeOf(x.Key) == t).Sum(x => x.Value) / 100.0);
        else
        {
            var types = Poe2MonsterModEffects.Types(m.Elements).Select(TypeOf).ToList();
            parts = DamagePoe2.From(t => types.Contains(t) ? damage / types.Count : 0);
        }
        // Raging Spirits: "Converts 70% of Physical Damage to Fire" for its minions' skills, before what is gained of the parts.
        if (parts.Physical > 0 && m.TotemRadius <= 0 && MinionGemStat(m.SkillId, "minion_skill_physical_damage_%_to_convert_to_fire") is > 0 and var burnt)
        {
            double turned = parts.Physical * Math.Min(burnt, 100) / 100;
            parts = parts with { Physical = parts.Physical - turned, Fire = parts.Fire + turned };
        }
        if (added.Total > 0) parts += added;
        if (_holyLinks.Count > 0) parts = HolyRareDamage(m, parts, now);
        double fire = parts.Total * AllyFireGain(m, now) / 100.0;
        double asChaos = parts.Total * (UnholyMightOf(m, now) + AllyChaosPercent(m, now)) / 100.0;
        if (m.TotemRadius > 0) return parts with { Fire = parts.Fire + fire, Chaos = parts.Chaos + asChaos };
        bool crazed = RevivedRecently(m, now) && m.Supports is not null;
        if (crazed && m.Supports!.Stat("support_crazed_minions_minion_non_skill_base_physical_damage_%_to_convert_to_cold_if_revived_recently") is > 0 and var chill)
        {
            double turned = parts.Physical * Math.Min(chill, 100) / 100;
            parts = parts with { Physical = parts.Physical - turned, Cold = parts.Cold + turned };
        }
        double cold = crazed ? parts.Total * m.Supports!.Stat("support_crazed_minions_non_skill_base_all_damage_%_to_gain_as_cold_if_revived_recently") / 100.0 : 0;
        cold += parts.Total * WolfCold(m, now) / 100.0;
        if (now < m.ColdGainUntil) cold += parts.Total * m.ColdGain / 100.0;
        double lightning = parts.Physical * MinionStat(m, "minion_physical_damage_%_to_gain_as_lightning") / 100.0;
        double chaos = asChaos + parts.Physical * MinionStat(m, "minions_deal_%_of_physical_damage_as_additional_chaos_damage") / 100.0
            + (parts.Fire + parts.Cold + parts.Lightning) * MinionStat(m, "minion_non_skill_base_elemental_damage_%_to_gain_as_chaos") / 100.0;
        if (m.Companion)
        {
            // The actual type matters to supports, mitigation and the ailments of a hit, including a tamed beast's own spells.
            var gains = CompanionGainPercents(m, now);
            fire += parts.Total * gains.Fire / 100;
            cold += parts.Total * gains.Cold / 100;
            lightning += parts.Total * gains.Lightning / 100;
            chaos += parts.Total * gains.Chaos / 100;
        }
        parts = parts with { Physical = parts.Physical + parts.Total * Inspired(m, now), Fire = parts.Fire + fire, Cold = parts.Cold + cold, Lightning = parts.Lightning + lightning, Chaos = parts.Chaos + chaos };
        // Elemental Archon: "25% more Elemental Damage with Spells, Cannot deal Non-Elemental Damage with Spells" (KeywordPopups).
        return !MinionArchon(m, now) ? parts : new(0, parts.Fire * 1.25, parts.Cold * 1.25, parts.Lightning * 1.25, 0);
    }

    // "Allies in your Presence Gain {0}% of Damage as Extra Fire Damage" (Sacred Flame), in percent; without the combat rules as much more.
    private double AllyFireGain(Minion m, double now) => PresenceStat(m, "allies_in_presence_damage_%_to_gain_as_fire", now);

    // "Minions gain Elemental Archon for {0} seconds when they Revive": it counts for those that cast spells.
    private bool MinionArchon(Minion m, double now) => PassiveStat("grant_elemental_archon_to_minions_for_x_ms_when_they_revive") is > 0 and var ms && now - m.RevivedAt < ms / 1000.0 && CastsSpells(m);

    private List<byte[]> ArchonOnRevive(uint skillId, double now) =>
        PassiveStat("grant_elemental_archon_to_minions_for_x_ms_when_they_revive") is > 0 and var ms && _minions.LastOrDefault(m => m.SkillId == skillId && m.RevivedAt == now) is { } back
            ? [.. ApplyBuff(back.Id, ElementalArchon, ms / 1000.0, now)] : [];

    // "When you gain Archon of Undeath all of your Persistent Undead Minions are revived" (KeywordPopups).
    private void ReviveUndead(double now)
    {
        bool Undead(uint skillId) => GemOf(skillId)?.Gem.Effect.Is("CreatesUndeadMinion") == true;
        for (int r = 0; r < _resummons.Count; r++) if (_resummons[r].Item3 && Undead(_resummons[r].Item1)) _resummons[r] = (_resummons[r].Item1, now, true);
        _resummons.AddRange(_reviving.Where(dead => Undead(dead.SkillId)).Select(dead => (dead.SkillId, now, true)));
        _reviving.RemoveAll(dead => Undead(dead.SkillId));
    }

    private List<byte[]> MinionHitsMonster(Minion m, int i, int damage, double now, int projectileIncrease = 0)
    {
        // Before the damage: a hit that kills spreads it too (the debuff is on the monster as it dies).
        List<byte[]> sent = m.Contagion is null ? [] : [.. CorpseContagion(m.Contagion, i, now)];
        int before = _monsterLife[i];
        _minionTook = null;
        sent.AddRange(MinionImpact(m, i, damage, now, projectileIncrease));
        if (before > 0 && _minionTook is { } took) TraceParts(i, took.Parts, took.Critical);
        TraceMinionHit(m, i, before, now);
        return sent;
    }

    // Lab only: what the last hit of a minion took of each type.
    private (DamagePoe2 Parts, bool Critical)? _minionTook;

    private List<byte[]> MinionImpact(Minion m, int i, int damage, double now, int projectileIncrease)
    {
        if (DealsNoDamage(m)) return [];
        double critical = AllyCritical(m, i, now);
        var added = PresenceAttackParts(m, now) + HolyAttack(m, now);
        double scale = MinionBeforeGains(m, i, now, projectileIncrease) * critical;
        double addedScale = scale * (IsSquire(m) ? MinionDamageIncreaseOn(m, i, now) : 1);
        int stun = m.TotemRadius > 0 ? 0 : (int)Math.Round(100 * (1 + (MinionStat(m, "minion_hit_damage_stun_multiplier_+%") + InheritedHitStat(m, now, "hit_damage_stun_multiplier_+%") + MinionStat(m, "minion_hit_damage_immobilisation_multiplier_+%")) / 100.0)
            * (1 + MinionGemStat(m.SkillId, "active_skill_minion_hit_damage_stun_multiplier_+%_final") / 100.0)
            * (1 + (m.With?.Stat("active_skill_hit_damage_stun_multiplier_+%_final") ?? 0) / 100.0) * (IsSquire(m) ? 1 + _squireStun / 100.0 : 1) - 100, MidpointRounding.AwayFromZero);
        if (!CombatRules)
        {
            double whole = (damage * scale + added.Total * addedScale) * CompanionGains(m, i, now)
                * (1 + (AllyFireGain(m, now) + AllyChaosPercent(m, now) + WolfCold(m, now)) / 100.0);
            return HitWith(m.Elements, m, () => DamageMonster(i, Math.Max(1, (int)Math.Round(whole, MidpointRounding.AwayFromZero)), now, stun));
        }
        var rolled = added.Total > 0 ? MinionPartsWithAdded(m, damage * scale, now, DamagePoe2.From(t => added[t] * addedScale))
            : MinionParts(m, damage * scale, now);
        var parts = WithHitSupports(m, i, rolled, now);
        // What it extracts (InstanceSessionPoe2.Impale.cs), before mitigation.
        var extracted = new List<byte[]>();
        bool poisoned = HasBuff(MonsterId(i), "poison", now);
        var impaled = TakesImpales(m) && HolyRareStat(m, now, "cannot_extract_impale") == 0 ? TakeImpales(i, 1, m.SkillId, now, extracted, yours: false) : default;
        if (impaled.Total > 0) parts = parts with { Physical = parts.Physical + impaled.Physical, Chaos = parts.Chaos + impaled.Chaos, Lightning = parts.Lightning + impaled.Lightning };
        var elements = DamagePoe2.Types.Where(t => parts[t] > 0).Aggregate(Poe2SkillKinds.Element.None, (all, t) => all | ElementOf(t));
        return HitWith(elements == Poe2SkillKinds.Element.None ? m.Elements : elements, m, () =>
        {
            var taken = DamagePoe2.From(t => t == DamageType.Physical ? PhysicalHitTaken(i, parts.Physical, now)
                : parts[t] <= 0 ? 0 : t == DamageType.Fire && HitSupports(m)?.IgnoreFireResistance == true ? parts.Fire
                : parts[t] * RulesTaken(i, SpellType(t), now, byPlayer: false, own: MinionPenetration(m, t)));
            if (MonsterTrace is not null) _minionTook = (taken, critical > 1);
            int before = _monsterLife[i];
            bool bled = HasBuff(MonsterId(i), "bleeding", now);
            var sent = WithChaosShare(taken.Chaos, taken.Total, () => WithParts(taken, () => DamageMonster(i, WholeHit(taken.Total), now, stun, mitigated: true)), taken.Physical, taken.Cold);
            sent.AddRange(AfterMinionHit(m, i, before, taken, now));
            // A manifested sword's clones rupture a bleeding, as the player's skills with the stat (InstanceSessionPoe2.BloodyStrikes.cs).
            if (bled && _monsterLife[i] > 0 && KitStat(m, Ruptures) is > 0 and var ruptures) sent.AddRange(RuptureBleeding(m.SkillId, i, taken.Physical * ruptures / 100, now));
            if (MonsterTargetable(i, now)) sent.AddRange(AllyAilments(m, i, parts, taken, now));
            sent.AddRange(CrushedBreaks(0, i, taken.Physical, now));
            // The player's own Impale modifiers are not the minion's.
            if ((m.With?.Stat("inflict_impale_X_times_on_hit") ?? 0) + HolyRareStat(m, now, "inflict_impale_X_times_on_hit") is > 0 and var impales) sent.AddRange(ImpaleMonster(i, parts.Physical, impales, m.SkillId, now, stats: _ => 0));
            sent.AddRange(extracted);
            sent.AddRange(AfterExtraction(i, m.SkillId, impaled, poisoned, now, yours: false));
            return sent;
        });
    }

    private static Poe2SkillKinds.Element ElementOf(DamageType t) => t switch
    {
        DamageType.Fire => Poe2SkillKinds.Element.Fire,
        DamageType.Cold => Poe2SkillKinds.Element.Cold,
        DamageType.Lightning => Poe2SkillKinds.Element.Lightning,
        DamageType.Chaos => Poe2SkillKinds.Element.Chaos,
        _ => Poe2SkillKinds.Element.Physical,
    };

    // ---- its ailments ----

    // The chill and the freeze of a minion's hit: `cold` before the monster's defences, `freezing` what of the hit builds up to a freeze.
    private List<byte[]> AllyChillsAndFreezes(Minion m, int i, double cold, double freezing, double now, int least = 0)
    {
        var sent = new List<byte[]>();
        var own = OwnHit(m);
        var mods = (IsSquire(m) ? SquireSupports(m) : m.Supports) ?? new SkillModifiers();
        int Stat(string id) => (own?.Stat(id) ?? 0) + SquireStat(m, id);
        double threshold = MonsterAilmentThreshold(i) * OverwhelmingFactor(i, "ailment", now);
        var a = SpellAilmentOf(i);
        uint id = MonsterId(i);
        if (cold > 0 && !mods.NeverInflicts.Contains(AilmentPoe2.Chill))
        {
            double slow = Math.Max(least, Poe2CombatRules.ChillEffect(cold, threshold, mods.AilmentEffectOf(AilmentPoe2.Chill))) / 100;   // `least`: a beast's own
            if (least > 0 || slow * 100 >= Poe2AilmentConstants.ChillMinimumEffect - 1e-9)
            {
                if (now >= a.ChillUntil || slow >= a.Slow) a.Slow = slow;
                a.ChillUntil = Math.Max(a.ChillUntil, now + ChillSeconds * mods.AilmentDurationOf(AilmentPoe2.Chill));
                sent.AddRange(ApplyBuff(id, "chilled", a.ChillUntil - now, now, m.SkillId, values: [-(int)Math.Round(a.Slow * 100)]));
            }
        }
        if (StunBar && freezing > 0 && !ConsumedLately(i, "frozen", now) && !mods.NeverInflicts.Contains(AilmentPoe2.Freeze))
        {
            double more = (1 + Stat("active_skill_hit_damage_freeze_multiplier_+%_final") / 100.0)
                * (1 + (MinionStat(m, "minion_hit_damage_immobilisation_multiplier_+%") + mods.Stat("hit_damage_freeze_multiplier_+%") + (now < _allyCold.Until ? _allyFreeze : 0)) / 100.0) * (1 + mods.Stat(SupportFreezeMore) / 100.0)
                * (RevivedRecently(m, now) ? 1 + mods.Stat("support_crazed_minions_minion_hit_damage_freeze_multiplier_+%_final_if_revived_recently") / 100.0 : 1);
            if (MinionArchon(m, now)) more *= 2;   // "Hits with Spells cause 100% more Freeze Buildup", and the two below
            sent.AddRange(BarColdLightning(i, Math.Round(freezing), 0, more, false, 0, 0, now));
        }
        return sent;
    }

    // Project only eligible damage into the shock calculation. Keep the original hit for
    // freeze, armour break and all other effects. Guaranteed shock consumes no random roll.
    private void AllyShock(Minion m, int i, DamagePoe2 taken, double threshold, double now,
        SkillModifiers mods, Poe2HitTypes.Hit? own, List<byte[]> sent)
    {
        int Stat(string id) => (own?.Stat(id) ?? 0) + SquireStat(m, id);
        if (InheritedHitStat(m, now, "all_damage_can_shock") > 0) taken = taken with { Lightning = taken.Total };
        if (InheritedHitStat(m, now, "always_shock") > 0)
        {
            if (taken.Lightning > 0 && !ConsumedLately(i, "shocked", now) && !mods.NeverInflicts.Contains(AilmentPoe2.Shock))
                Apply();
            return;
        }
        if (taken.Lightning > 0 && !ConsumedLately(i, "shocked", now) && !mods.NeverInflicts.Contains(AilmentPoe2.Shock)
            && (ShockDrenched(mods, i, now) || AilmentRandom.NextDouble() < mods.AilmentChanceOf(AilmentPoe2.Shock, 100 * ShareChance(taken.Lightning, threshold, Poe2CombatRules.ShockChanceMultiplier))
                * (1 + Stat("active_skill_shock_chance_+%_final") / 100.0) * (MinionArchon(m, now) ? 2 : 1) / 100))
        {
            Apply();
        }

        void Apply()
        {
            double shocks = ShockSeconds * mods.AilmentDurationOf(AilmentPoe2.Shock);
            LayShock(i, ShockMore * mods.AilmentEffectOf(AilmentPoe2.Shock), shocks, now, skillId: m.SkillId);
            sent.AddRange(ShowShock(i, now, m.SkillId));
        }
    }

    // The ailments of a minion's landed hit: `hit` is its damage before the monster's defences, of which the damaging ailments
    // and the chill are, `taken` what those left, for the freeze, the chance to shock and the armour break (as ApplyHitAilments has the player's);
    // the numbers of its own skill, its supports' and the player's stats for minions; none of what the player's own hits have.
    private List<byte[]> AllyAilments(Minion m, int i, DamagePoe2 hit, DamagePoe2 taken, double now)
    {
        var sent = new List<byte[]>();
        if (hit.Total <= 0) return sent;
        var own = OwnHit(m);
        var mods = (IsSquire(m) ? SquireSupports(m) : m.Supports) ?? new SkillModifiers();
        int Stat(string id)
        {
            int value = (own?.Stat(id) ?? 0) + SquireStat(m, id);
            // A guaranteed bleed replaces the two percentage sources before support multipliers.
            return id switch
            {
                "global_poison_on_hit" => Math.Max(value, InheritedHitStat(m, now, id)),
                "base_chance_to_inflict_bleeding_%" when InheritedHitStat(m, now, "global_bleed_on_hit") > 0 => 100,
                "bleed_on_hit_with_attacks_%" when InheritedHitStat(m, now, "global_bleed_on_hit") > 0 => 0,
                _ => value
            };
        }
        double threshold = MonsterAilmentThreshold(i) * OverwhelmingFactor(i, "ailment", now);
        double damaging = 1 + MinionStat(m, "minion_base_damaging_ailment_effect_+%") / 100.0;
        sent.AddRange(AllyChillsAndFreezes(m, i, InheritedHitStat(m, now, "all_damage_can_chill") > 0 ? hit.Total : hit.Cold,
            MinionStat(m, "minion_all_damage_can_freeze") > 0 ? taken.Total : taken.Cold, now, InheritedHitStat(m, now, "chill_minimum_slow_%")));
        AllyShock(m, i, taken, threshold, now, mods, own, sent);
        var a = SpellAilmentOf(i);
        double igniting = InheritedHitStat(m, now, "all_damage_can_ignite") > 0 ? hit.Total : hit.Fire;
        if (igniting > 0 && !ConsumedLately(i, "ignited", now) && !mods.NeverInflicts.Contains(AilmentPoe2.Ignite))
        {
            double flat = mods.AilmentChanceOf(AilmentPoe2.Ignite);
            a.Flammability.Add((mods.AilmentChanceOf(AilmentPoe2.Ignite, 100 * ShareChance(igniting, threshold, Poe2CombatRules.IgniteChanceMultiplier)) - flat) * (MinionArchon(m, now) ? 2 : 1), Poe2AilmentConstants.FlammabilitySeconds, now);
            if (InheritedHitStat(m, now, "always_ignite") > 0 || AilmentRandom.NextDouble() < (a.Flammability.Sum(now) + flat) / 100)
                sent.AddRange(SpellAddDot(i, "ignite", igniting * IgnitePerSecond * mods.AilmentEffectOf(AilmentPoe2.Ignite) * damaging,
                    now + IgniteSeconds * mods.AilmentDurationOf(AilmentPoe2.Ignite), now, "ignited"));
        }
        var admixture = AdmixtureOn(mods, i, now);
        if (hit.Physical + hit.Chaos > 0 && !mods.NeverInflicts.Contains(AilmentPoe2.Poison) && Rolled(mods.AilmentChanceOf(AilmentPoe2.Poison, _coat is not null || Stat("global_poison_on_hit") > 0 ? 100 : Stat("base_chance_to_poison_on_hit_%")) / 100))
            sent.AddRange(AddPoison(i, "poison", (hit.Physical + hit.Chaos) * Poe2AilmentConstants.PoisonPercentPerMinute / 100 / 60 * mods.AilmentEffectOf(AilmentPoe2.Poison) * damaging * admixture.Poison * (1 + (_coat ?? 0) / 100.0),
                Poe2AilmentConstants.PoisonSeconds * mods.AilmentDurationOf(AilmentPoe2.Poison), 1 + Math.Max(0, mods.AdditionalPoisonStacks), null, now));
        if (hit.Physical > 0 && !mods.NeverInflicts.Contains(AilmentPoe2.Bleed) && Rolled(mods.AilmentChanceOf(AilmentPoe2.Bleed, Stat("base_chance_to_inflict_bleeding_%") + Stat("bleed_on_hit_with_attacks_%")) / 100))
            sent.AddRange(SpellAddDot(i, "bleeding", BleedMore * hit.Physical * Poe2AilmentConstants.BleedingPercentPerMinute / 100 / 60 * mods.AilmentEffectOf(AilmentPoe2.Bleed) * damaging * admixture.Bleed,
                now + BleedSeconds * mods.AilmentDurationOf(AilmentPoe2.Bleed), now, "bleeding"));
        if (Rolled(MinionStat(m, "minions_have_%_chance_to_inflict_wither_on_hit") / 100.0)) sent.AddRange(Wither(i, MinionWitherSeconds, m.SkillId, now));
        if (Rolled((Stat("maim_on_hit_%") + (Stat("global_maim_on_hit") > 0 ? 100 : 0)) / 100.0)) sent.AddRange(MaimMonster(MaimMovePercent, m.SkillId, i, MaimSeconds, now));
        if (taken.Physical > 0 && MinionStat(m, "minion_armour_break_physical_damage_%_dealt_as_armour_break") + KitStat(m, "armour_break_damage_%_dealt_as_armour_break") is > 0 and var breaks)
            sent.AddRange(BreakArmour(m.SkillId, i, (int)(taken.Physical * breaks / 100), now));
        if (taken.Physical > 0 && InheritedHitStat(m, now, "armour_break_physical_damage_%_dealt_as_armour_break") is > 0 and var beastBreak)
            sent.AddRange(BreakArmourBy(m.SkillId, i, (int)(taken.Physical * beastBreak / 100), now, fully: false, minion: true));
        if (MonsterAlive(i) && m.SwarmBreak is > 0 and var broken) sent.AddRange(BreakArmourBy(m.SkillId, i, broken, now, fully: false, minion: true));
        return sent;
    }

    /// <summary>How long a minion's Withered lasts (seconds; inferred: Withering Touch's, as the stat's text names no time).</summary>
    public const double MinionWitherSeconds = 4;

    // The percent of its damage an ally gains as chaos by Unholy Might, one buff however many give it: Necromantic Conduit's in the
    // presence and the player's "Minions have Unholy Might" with the magnitude of those the player grants (0x1427d9be0), its own (or
    // Kurgal's Leash's) with the plain one. That the one for a revived minion counts as granted, as its stat is named, is inferred.
    private int UnholyMightOf(Minion m, double now) =>
        _unholyMight && PresenceStat(m, "allies_in_presence_have_unholy_might_while_you_not_on_low_mana", now) != 0 ? Math.Max(UnholyMightGranted, UnholyMightPercent)
        : m.TotemRadius > 0 ? 0
        : MinionStat(m, "minions_have_unholy_might") > 0 || MinionStat(m, "grant_unholy_might_to_minions_for_X_ms_when_they_revive") is > 0 and var ms && now - m.RevivedAt < ms / 1000.0
            ? Math.Max(UnholyMightGranted, UnholyMightPercent) : now < m.MightUntil ? UnholyMightPercent : 0;

    /// <summary>"The base radius of Splash damage is 1.5 metres" (KeywordPopups Splash Damage), in area units.</summary>
    public const int SplashRadius = 15;

    // A minion's strike with Splash: "an additional Hit to other enemies around the one hit".
    private IEnumerable<byte[]> MinionSplash(Minion m, Poe2Monsters.Attack attack, int struck, (int X, int Y) centre, double now)
    {
        if (m.Ranged || MinionStat(m, "minion_melee_splash") <= 0) yield break;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (i == struck || !MonsterAlive(i) || !InArea(i, centre, AreaCells(SplashRadius) * MinionReach(m), now)) continue;
            Provoke(i, m.Id);
            foreach (var msg in MinionDamagesMonster(m, i, MinionRoll(attack.MinimumDamage, attack.MaximumDamage), now)) yield return msg;
        }
    }

    // ---- a thrown bomb ----

    // The Skeletal Arsonist's bomb: it lies where its target was when it was thrown and bursts after base_skill_detonation_time, on
    // everyone in its radius (its bounces are not ported, as the player's grenades').
    private void ThrowBomb(Minion m, MinionBomb bomb, Poe2Monsters.Attack attack, int target, double now)
    {
        var cell = MonsterCell(target, now);
        Schedule(now + bomb.Seconds, at =>
        {
            var sent = new List<byte[]>();
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (!MonsterAlive(i) || !InArea(i, cell, AreaCells(bomb.Radius) * MinionReach(m), at)) continue;
                Provoke(i, m.Id);
                sent.AddRange(MinionDamagesMonster(m, i, MinionRoll(attack.MinimumDamage, attack.MaximumDamage), at));
            }
            return sent;
        });
    }

    // The factor of its areas' radius.
    private double MinionReach(Minion m) => Math.Sqrt(Math.Max(0, 1 + (MinionStat(m, "minion_skill_area_of_effect_+%") + MinionStat(m, "minion_area_of_effect_+%")
        + CompanionStat(m, "companion_area_of_effect_+%") + PerAttribute(m, "minion_1%_area_of_effect_+%_per_X_player_dexterity", sheet => sheet.Dexterity)) / 100.0)) * (HitSupports(m, area: true)?.RadiusMultiplier ?? 1)
        * (AllyAreaModifier(m, observationTime) is not 0 and var area ? 1 + Poe2SkillRecordStats.RadiusOfArea(area) / 100.0 : 1);

    // ---- Command skills ----

    private readonly Dictionary<uint, double> _commandsUsed = [];   // when each was used last

    private double CommandCooldown(Minion m, MinionCommand skill) => skill.CooldownSeconds / Math.Max(0.01, 1 + CommandRecovery(m) / 100.0);

    private int CommandRecovery(Minion m) => (IsUndead(m) ? PassiveStat("undead_minion_command_skill_cooldown_speed_+%") : 0) + MinionStat(m, "minion_command_skill_cooldown_speed_+%") + MinionStat(m, "minion_cooldown_recovery_+%");

    private bool IsUndead(Minion m) => m is { SkillId: not 0, TotemRadius: <= 0 } && GemOf(m.SkillId)?.Gem.Effect.Is("CreatesUndeadMinion") == true;

    private double CommandSpeed(Minion m, double now) => Math.Max(0.01, MinionSpeedMore(m, now) + (MinionStat(m, "minion_command_skill_skill_speed_+%") + (IsSquire(m) ? PassiveStat("squire_command_skill_skill_speed_+%") : 0)) / 100.0);

    // "{0}% Chance to revive a random Permanent Minion whenever you use a Command Skill": one of those that wait for the timer.
    private void RevivesOnCommand(uint skillId, double now)
    {
        _commandsUsed[skillId] = now;
        if (_reviving.Count > 0 && Roll(PassiveStat("revive_persistent_minion_%_chance_when_you_use_a_command_skill"))) ReviveOne(now);
    }

    // "Remove a Damaging Ailment when you use a Command Skill": Bleeding, Ignite or Poison (KeywordPopups DamagingAilments), the first of
    // them that is there (which is ours).
    private List<byte[]> CuresOnCommand(double now)
    {
        var sent = new List<byte[]>();
        if (PassiveStat("remove_damaging_ailment_on_using_command_skill") <= 0) return sent;
        foreach (var (buff, ailment) in new[] { ("bleeding", PlayerAilmentPoe2.Bleed), ("ignited", PlayerAilmentPoe2.Ignite), ("poison", PlayerAilmentPoe2.Poison) })
            if (HasBuff(PlayerId, buff, now)) { CleansePlayerAilment(ailment, now, sent); break; }
        return sent;
    }

    // ---- damage and speed by the moment ----

    // Increases of its damage (percent) that go by what happened lately and by what it does now.
    private double MinionMomentIncrease(Minion m, double now)
    {
        if (m.TotemRadius > 0) return 0;
        double sum = m.Elements.HasFlag(Poe2SkillKinds.Element.Physical) ? MinionStat(m, "minion_physical_damage_+%") : 0;
        if (now - _hitEnemyAt <= RecentlySeconds) sum += MinionStat(m, "minion_damage_+%_if_enemy_hit_recently");
        if (MinionStat(m, "minion_damage_+%_per_rage") is not 0 and var rage) sum += rage * PlayerStateLocked("effective_rage_for_per_rage_effects", now);
        if (MinionStat(m, "minion_damage_+%_while_you_have_at_least_two_different_active_offerings") is not 0 and var two
            && _offerings.Where(o => now < o.Until).DistinctBy(o => o.EffectId).Count() >= 2) sum += two;
        if (MinionStat(m, "minion_damage_+%_per_different_command_skills_used_in_last_15_seconds") is not 0 and var each) sum += each * _commandsUsed.Values.Count(at => now - at <= 15);
        if (m.Commanded)
            sum += Puppet(PuppetCommandDamage, now) + MinionStat(m, "minion_commanded_skill_damage_+%") + (MinionStat(m, "minion_commanded_skill_damage_+%_per_different_persistent_minion_in_presence") is not 0 and var kinds
                ? kinds * _minions.Where(o => o.Persistent && o.Life > 0 && InPresence(o, now)).Select(o => o.Monster.VarietyId).Distinct().Count() : 0);
        return sum;
    }

    // The supports' "more" by whether it is a Command: Bidding, Commandment.
    private static double CommandMore(Minion m) => m.Supports is not { } s ? 1
        : Math.Max(0, 1 + s.Stat(m.Commanded ? "support_command_skill_damage_+%_final" : "support_minion_damage_with_non_command_skills_+%_final") / 100.0);

    // ---- life back, and revival ----

    private double _minionLifeFrom = double.NaN;

    // "Minions Regenerate {0}% of maximum Life per second" and "Minions Recoup {0}% of Damage taken as Life", over eight seconds.
    private IEnumerable<byte[]> MinionLifeTick(double now)
    {
        double dt = double.IsNaN(_minionLifeFrom) ? 0 : Math.Max(0, now - _minionLifeFrom);
        _minionLifeFrom = now;
        if (dt <= 0) yield break;
        foreach (var totem in _minions.Where(m => m.TotemRadius > 0 && m.Life > 0).ToList())
            if (CultivatedLife(totem, now) * dt is > 0 and var grown && HealAlly(totem, grown) is { } regenerated) yield return regenerated;
        var recovering = _minions.Where(m => m.Life > 0 && m.TotemRadius <= 0).ToList();
        if (_spiritVessel?.Ally is { Life: > 0 } vessel) recovering.Add(vessel);
        foreach (var m in recovering)
        {
            double life = m.MaximumLife * (MinionStat(m, "minion_life_regeneration_rate_per_minute_%") +
                HolyRareStat(m, now, "life_regeneration_rate_per_minute_%")) / 100.0 / 60 * dt;
            life += StolenHealing(m, now) * dt;
            for (int k = 0; k < m.Recoups.Count; k++)
            {
                var (perSecond, left) = m.Recoups[k];
                life += perSecond * Math.Min(dt, left);
                m.Recoups[k] = (perSecond, left - dt);
            }
            m.Recoups.RemoveAll(r => r.Left <= 1e-9);
            life += MinionLeech(m, dt) + RevivingRecovery(m, now, dt);
            life *= Math.Max(0, 1 + MinionStat(m, "minion_life_recovery_rate_+%") / 100.0);
            if (life > 0 && HealAlly(m, life) is { } healed && m != _spiritVessel?.Ally) yield return healed;
        }
    }

    private void MinionRecoups(Minion m, int taken)
    {
        if (taken > 0 && m.TotemRadius <= 0 && MinionStat(m, "minion_damage_taken_%_recouped_as_their_life") is > 0 and var share)
            m.Recoups.Add((taken * share / 100.0 / RecoupSeconds, RecoupSeconds));
    }

    // One of the player's minions came back.
    private IEnumerable<byte[]> OnMinionRevived(double now)
    {
        foreach (var stack in PuppetsOnRevive(now)) yield return stack;
        if (!Poe2PassiveStats.Enabled || PassiveStatBag().GetValueOrDefault("you_gain_%_life_when_one_of_your_minions_is_revived") is not (> 0 and var share)
            || _playerLife <= 0 || _playerLife >= _maximumLife) yield break;
        foreach (var msg in RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * share / 100.0)) yield return msg;
    }
}
