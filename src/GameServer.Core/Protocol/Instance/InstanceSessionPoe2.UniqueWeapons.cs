using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the stats of unique weapons and off-hand items do that no other source has: at a hit with the weapon (its local stats),
/// at a hit of any kind, at a block. Each has its text and KeywordPopups' definition (OpeningBlow, Crushed, NecroticPoison,
/// ForksCrit, Split, MeleeSplash, AggravateIgnite); what those leave open is named as ours. Agents/docs/poe2-uniques-weapons.md
/// lists every line of every unique with what measures it.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Crushed ----------------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups Crushed: "lowers Physical Damage Reduction by 15%. This can result in Physical Damage Reduction being
    /// negative ... It lasts for 4 seconds by default."</summary>
    public const int CrushedPercent = 15;
    public const double CrushedSeconds = 4;
    private const string CrushedBuff = "crushed";

    private readonly Dictionary<int, double> _crushedUntil = [];

    /// <summary>Whether the i-th monster is Crushed.</summary>
    public bool MonsterCrushed(int i, double now) => _crushedUntil.TryGetValue(i, out double until) && now < until;

    private IEnumerable<byte[]> CrushMonster(int i, double seconds, double now, uint skillId = 0)
    {
        _crushedUntil[i] = Math.Max(_crushedUntil.GetValueOrDefault(i), now + seconds);
        return ApplyBuff(MonsterId(i), CrushedBuff, _crushedUntil[i] - now, now, skillId);
    }

    // ---- A hit with the weapon --------------------------------------------------------------------------------------

    // The hit being dealt is an attack's of the player with what its main hand holds.
    private bool _hitOfWeapon;

    // The hit being dealt fills the Heavy Stun bar: an opening blow of a weapon that always Heavy Stuns with one.
    private bool _hitOpens;

    // "This Weapon's ... cannot be thrown" (local_cannot_be_thrown): its projectile attacks are refused, as those of the wrong weapon.
    private bool ProjectilesBarred(Poe2Gems.Gem gem) => gem.Is("Projectile") && !gem.Is("ShieldSkill") && MainHandLocal("local_cannot_be_thrown") != 0;

    // Whether the use strikes with the main hand's weapon: not one that brings its own values (a shield skill, a concoction).
    private static bool WithWeapon(AttackUse? use, int set) => use is not null && !use.Gem.Is("ShieldSkill") && !use.Gem.Is("NonWeaponAttack")
        && use.Combat?.Sets?.FirstOrDefault(s => s.Set == set) is not { Weapon.Count: > 0 };

    // What the weapon does to a target by the life it has before the damage.
    private readonly record struct WeaponBlow(bool Freezes, bool Stuns, bool Ignites, bool Broken);

    // Whom an opening blow has frozen: "no more than once per enemy".
    private readonly HashSet<int> _openingFrozen = [];

    private WeaponBlow BlowOf(int i, double now)
    {
        if (!HitTriggers || _monsterLife[i] <= 0) return default;
        bool opening = OpeningBlow(i);
        return new(opening && StrikingHandLocal("local_always_freeze_on_opening_strike") != 0 && !_openingFrozen.Contains(i),
            opening && StrikingHandLocal("local_always_heavy_stun_on_opening_strike") != 0,
            AtFullLife(i) && StrikingHandLocal("local_always_ignite_on_full_life") != 0, MonsterArmourFullyBroken(i, now));
    }

    // "Rolls only the minimum or maximum Damage value for each Damage Type": each type of its own, as likely the one as the other
    // (ours: the client reads the stat where it rolls, 0x142ac9991, not with which odds). Null without the stat.
    private DamagePoe2? RollEnds(AttackUse use, int set, int maximum)
    {
        bool ends = StrikingHandLocal("local_damage_roll_always_min_or_max") != 0;
        if (!ends || use.TypedOf(set) is not { } range || range.Maximum.Total <= 0) return null;
        double share = maximum / Math.Max(1, (double)range.Whole.Maximum);   // the hit's own multiplier
        return DamagePoe2.From(t => range.Maximum[t] <= 0 ? 0 : (CombatRandom.NextDouble() < 0.5 ? Math.Min(range.Minimum[t], range.Maximum[t]) : range.Maximum[t]) * share);
    }

    // "Hits with this weapon Penetrate infinite Lightning Resistance of Shocked monsters / Cold Resistance of Chilled monsters".
    private int InfinitePenetration(int i, Poe2DamageType type, double now) => type switch
    {
        Poe2DamageType.Lightning when now < SpellAilmentOf(i).ShockUntil && StrikingHandLocal("local_hits_with_this_weapon_penetrate_infinite_lightning_resistance_on_shocked_monsters") != 0 => 100_000,
        Poe2DamageType.Cold when MonsterChillSlow(i, now) > 0 && StrikingHandLocal("local_hits_with_weapon_penetrate_infinite_cold_resistance_on_chilled_monsters") != 0 => 100_000,
        _ => 0,
    };

    // After a hit with the weapon that dealt `types` to the i-th monster, still alive.
    private IEnumerable<byte[]> UniqueWeaponHit(uint skillId, int i, WeaponBlow blow, DamagePoe2 types, double now)
    {
        if (!HitTriggers) yield break;
        if (StrikingHandLocal(PowerAsLightning) != 0) _powerHit[i] = (now, WholePower(i));
        // "{0}% chance to Sunder Fully Broken Armour on hit".
        if (MonsterArmourFullyBroken(i, now) && WeaponChance("local_chance_%_to_inflict_sundered_armour_on_hit")) foreach (var m in SunderArmour(i, skillId, now)) yield return m;
        foreach (var m in Madden(i, StrikingHandLocal("local_inflict_x_stacks_of_gruelling_madness_on_hit"), now, skillId)) yield return m;
        if (blow.Freezes && _openingFrozen.Add(i)) foreach (var m in FreezeNow(i, skillId, now)) yield return m;
        foreach (var m in ShowerOnHit(skillId, i, now)) yield return m;
        // "{0}% chance to Crush on Hit": the skill's.
        if (Chance(S(SkillStatBag(skillId), "chance_to_crush_on_hit_%"))) foreach (var m in CrushMonster(i, CrushedSeconds, now, skillId)) yield return m;
        if (StrikingHandLocal("local_crush_on_hit") != 0) foreach (var m in CrushMonster(i, CrushedSeconds, now, skillId)) yield return m;
        // "Breaks Armour equal to {0}% of damage from Hits with this weapon".
        if (StrikingHandLocal("local_armour_break_damage_%_dealt_as_armour_break") is > 0 and var share)
            foreach (var m in BreakArmour(skillId, i, (int)(types.Total * share / 100), now)) yield return m;
    }

    // "{0}% chance to Aggravate Bleeding on Hit"; "Aggravating any Bleeding with this Weapon also Aggravates all Ignites on the
    // target": only when one becomes aggravated by it (KeywordPopups LocalOnAggravateBleeding). The bleeding of the hit itself comes
    // after (ours, as Rupture's).
    private void WeaponAggravates(int i)
    {
        if (!WeaponChance("local_aggravate_bleeding_on_hit_chance_%") || !_spellDots.Any(d => d.Monster == i && d.Key == "bleeding" && !d.Aggravated)) return;
        AggravateBleeding(i);
        if (StrikingHandLocal("local_aggravating_bleeds_also_causes_you_to_aggravate_ignites") == 0) return;
        foreach (var d in _spellDots) if (d.Monster == i && d.Key is "ignite" or ChaosIgnite) d.Aggravated = true;
    }

    // Damage the weapon adds by something of the character's, in whole counts, and what its attacks gain: into the calculators' inputs.
    private void AddUniqueWeaponDamage(Dictionary<string, int> t, bool offHand)
    {
        int Local(string id) => offHand ? OffHandLocal(id) : MainHandLocal(id);
        void Add(string id, int v) { if (v != 0) t[id] = t.GetValueOrDefault(id) + v; }
        foreach (string end in new[] { "minimum", "maximum" })
        {
            Add($"attack_{end}_added_fire_damage", t.GetValueOrDefault($"{end}_added_fire_damage_to_attacks_per_25_strength") * (CurrentSheet().Strength / 25));
            if (!offHand && MainHand?.Weapon is null) continue;
            if (end == "maximum") Add("main_hand_weapon_maximum_lightning_damage", LightningOfPower(observationTime, Local(PowerAsLightning)));
            Add($"attack_{end}_added_physical_damage", Local($"local_hits_{end}_added_physical_damage_per_10_spirit") * (SpiritMaximumUnlocked() / 10));
            Add($"attack_{end}_added_cold_damage", Local($"local_attacks_have_added_{(end == "minimum" ? "min" : "max")}_cold_damage_equal_to_%_of_maximum_mana") * _maximumMana / 100);
        }
        // Into each element's own sum: the calculators make non_skill_physical_damage_%_to_gain_as_each_element themselves.
        foreach (string element in new[] { "fire", "cold", "lightning" })
            Add($"non_skill_base_physical_damage_%_to_gain_as_{element}", Local("local_non_skill_physical_damage_%_to_gain_as_each_element_with_attacks_while_have_this_two_handed_hand_weapon"));
    }

    // "Strikes deal Splash Damage": those within 1.5 metres of a struck monster that the strike itself does not hit (KeywordPopups
    // MeleeSplash: "an additional Hit to other enemies around the one hit"). Each once a strike, with the strike's own damage (ours:
    // the text takes nothing off it).
    private List<int> SplashOf(AttackUse use, IReadOnlyCollection<int> struck, double now)
    {
        if (!Poe2PassiveStats.Enabled || struck.Count == 0 || use.Actor is not null && !use.Overgrown || !use.Gem.Is("Strike") && !use.Gem.Is("MeleeSingleTarget") || !(use.Overgrown && use.ByTotem) && use.Reckoning == 0 && S(PassiveStatBag(), "melee_splash") == 0 && !DivineStrikesOn(now)) return [];
        double radius = AreaCells(SplashUnits) * use.Modifiers.RadiusMultiplier * Math.Sqrt(1 + use.Reckoning * ReckoningArea / 100.0);
        return [.. Enumerable.Range(0, _monsters.Count).Where(k => _monsterLife[k] > 0 && !struck.Contains(k) && struck.Any(i => InArea(k, MonsterCell(i, now), radius, now)))];
    }

    // ---- Hits of any kind -------------------------------------------------------------------------------------------

    // "Fully Armour Broken enemies you kill with Hits Shatter": KeywordPopups Shatter, "destroying their corpse".
    private bool ShattersBroken(bool broken) => broken && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "shatter_on_kill_if_fully_broken_armour") != 0;

    private IEnumerable<byte[]> ShatterCorpse(int i)
    {
        if (!UsableCorpse(i)) yield break;
        _usedCorpses.Add(i);
        yield return RemoveWorldObject(MonsterId(i));
    }

    // A Split (KeywordPopups): "all aim at different targets within 6 metres if able. If there aren't enough targets, the rest will be
    // aimed in random directions." The client ends the projectile and fires as many as the stat says (0x141cf9018 to 0x141cf9068).
    private const int SplitUnits = 60;

    private List<(double X, double Y)> SplitDirections((double X, double Y) from, ProjectileContinuationPoe2 state, double t)
    {
        var origin = ((int)Math.Round(from.X), (int)Math.Round(from.Y));
        var near = Enumerable.Range(0, _monsters.Count).Where(k => MonsterAlive(k) && !state.Struck.Contains(k) && InArea(k, origin, AreaCells(SplitUnits), t))
            .OrderBy(k => Distance(MonsterCell(k, t), origin)).Take(state.SplitsInto).Select(k => MonsterPosition(k, t)).ToList();
        var made = new List<(double, double)>();
        for (int k = 0; k < state.SplitsInto; k++)
        {
            double angle = k < near.Count ? Math.Atan2(near[k].Y - from.Y, near[k].X - from.X) : _random.NextDouble() * 2 * Math.PI;
            made.Add((Math.Cos(angle), Math.Sin(angle)));
        }
        return made;
    }

    // ---- At a block -------------------------------------------------------------------------------------------------

    private const string ShieldFromArmour = "recover_energy_shield_equal_to_%_of_armour_rating_over_4_seconds_on_block";

    // "Curse Enemies with Enfeeble on Block": the one whose hit it was, at once. Neither the line nor its Mods row names a level: the
    // curse has the one the off hand's item level gives a skill (inferred from the skills that items do grant).
    private IEnumerable<byte[]> CurseOnBlock(int monster, double now)
    {
        const string Enfeeble = "EnfeeblePlayer";
        if (Equipment[Poe2Equipment.OffRow(_weaponSet)].Items.FirstOrDefault()?.Item is not { } shield || Poe2SkillKinds.Of(Enfeeble) is not { } info
            || _gemTable.Gems.FirstOrDefault(g => g.Effect.Id == Enfeeble)?.At(GrantedGemLevel(shield.ItemLevel))?.Combat is not { } combat
            || _monsters[monster].Level > LevelLimit(combat) || MonsterCurseShare(monster) <= 0) return [];
        double seconds = Keystone("curses_never_expire") ? EndlessSeconds : combat.Stat("base_skill_effect_duration", 6000) / 1000.0;
        return SetCurse(monster, CurseDebuff(Enfeeble, info, combat, now + seconds, seconds), now);
    }

    private IEnumerable<byte[]> UniqueBlocked(int monster, Dictionary<string, int> s, double now)
    {
        if (!Poe2PassiveStats.Enabled) yield break;
        // "Recover Energy Shield equal to {0}% of Armour over 4 seconds when you Block": each block its own (ours).
        if (S(s, ShieldFromArmour) * ArmourAndEvasionLocked(now).Armour / 100.0 is > 0 and var shield)
        {
            if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
            _recoup.Add(new Recoup { Pool = InstanceCombatPoe2.EnergyShieldPool, Left = shield, PerSecond = shield / 4 });
        }
        if (monster < 0 || !MonsterAlive(monster)) yield break;
        if (Chance(S(s, "curse_on_block_enfeeble_chance_%"))) foreach (var m in CurseOnBlock(monster, now)) yield return m;
        // "Inflict Corrupted Blood equal to {0}% of your maximum Life when you Block": on the one whose hit it was.
        InflictCorruptedBlood(monster, _maximumLife * (double)S(s, "apply_%_of_maximum_life_as_corrupted_blood_on_block") / 100);
        // "Blocking Damage Poisons the Enemy as though dealing {0} Base Chaos Damage": the player's increases of chaos damage and of all
        // damage raise it, as "Base" says (inferred: the client works nothing out here).
        if (S(s, "poison_as_though_dealing_X_damage_on_block") is > 0 and var chaos)
        {
            double dealt = chaos * Math.Max(0, 1 + (S(s, "damage_+%") + S(s, "chaos_damage_+%")) / 100.0);
            foreach (var m in AddPoison(0, _ => 0, _ => false, new SkillModifiers(), monster, dealt, null, now)) yield return m;
        }
    }
}
