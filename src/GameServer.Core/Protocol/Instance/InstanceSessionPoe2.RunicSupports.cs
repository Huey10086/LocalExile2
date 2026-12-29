using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Kalguuran supports that take Runic Ward, and the ones that steal a monster's modifiers.
/// <list type="bullet">
/// <item>Concussive Runes: "Trigger a Runic Shockwave on Heavy Stunning an enemy", under it, for the shockwave's cost in ward; without that
/// much ward it does not trigger;</item>
/// <item>Runeforged Blades: the hit consumes a Fully Broken Armour for a nova of projectiles that cannot hit the enemy it comes from, at
/// their cost in ward;</item>
/// <item>Fist Of Kalguur: a slam takes ward by its own cost to be Runically Boosted (the client's sum: 0x1427d41d0), which empowers it
/// (0x1427f1ae0), gains physical damage (0x141e73ce0) and leaves a rune at the first enemy it hits, whose Aftershock comes after its
/// duration;</item>
/// <item>Runic Extraction: a kill can leave a Verisium Infusion remnant;</item>
/// <item>Behead I and II, Einhar's Beastrite: a killing blow on a rare monster takes one or two of its modifiers.</item>
/// </list>
/// Inferred, because no file says it: with too little ward the armour stays broken and the slam goes without its boost; the rune lies where
/// the struck enemy stands; a rune over the limit takes the oldest one's place, which does not erupt; each modifier of the monster is as
/// likely as the others and none is taken twice of one kill; the same one again starts anew.
/// The modifiers that are an effect are in InstanceSessionPoe2.StolenEffects.cs. Their buff,
/// executioner_stolen_mod_buff ("You have taken a modifier from a slain Rare Monster"), names no modifier: it has no value and no data. Mods holds a player's version of each (PlayerMonster…), with the same stats.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The ward a triggered skill costs.
    private bool PayWard(TriggeredSkill s, List<byte[]> sent) => SpendWard(s.Combat?.Ward ?? 0, s.SkillId, sent);

    // ---- Concussive Runes ----

    private IEnumerable<byte[]> RunicShockwave(int i, double now)
    {
        uint skillId = _lastHitSkill.GetValueOrDefault(i);
        if (_hitBy is not null || skillId == 0 || GemModifiers(skillId).Stat("support_trigger_pummel_on_heavy_stun") == 0
            || _gemTable?.Triggered("ConcussiveRunesPlayer") is not { } gem || !AttacksPoe2.WeaponAllows(gem, WieldedClass())) return [];
        var at = MonsterCell(i, now);
        var sent = new List<byte[]>();
        if (Ready(skillId, gem, at, now) is not { } wave || !PayWard(wave, sent)) return [];
        sent.AddRange(ShowTriggered(skillId, gem, at));
        Schedule(now, t => TriggeredArea(wave, at, t));     // after the hit that stunned
        return sent;
    }

    // ---- Runeforged Blades ----

    private IEnumerable<byte[]> RuneforgedBlades(uint skillId, int i, (int X, int Y) at, double now)
    {
        var sent = new List<byte[]>();
        if (Ready(skillId, _gemTable?.Triggered("TriggeredRuneforgedBladesPlayer"), at, now) is not { Use: { } use } blades || !PayWard(blades, sent)) return [];
        if (MonsterAlive(i)) sent.AddRange(ConsumeBrokenArmour(i, now));
        sent.AddRange(ShowTriggered(skillId, blades.Gem, at));
        int count = Math.Max(1, use.Value(0, "base_number_of_projectiles") + use.Modifiers.AdditionalProjectiles);
        var (min, max) = use.Damage(0);
        var (pierce, chains) = use.Combat?.Hits is [var hit, ..] ? (hit.Pierce, hit.Chains) : (0, 0);
        double facing = Math.Atan2(at.Y - Walk.Cell(now).Y, at.X - Walk.Cell(now).X);
        var together = new VolleyHitsPoe2();
        for (int k = 0; k < count; k++)
        {
            double a = facing + 2 * Math.PI * k / count;
            var blade = new SkillProjectile
            {
                X = at.X, Y = at.Y, Ux = Math.Cos(a), Uy = Math.Sin(a), Release = now, Length = use.Flight((0, 0)).Length, FromPlayer = false,
                Minimum = min, Maximum = max, Use = use, Set = 0, Hits = together.For(use.Has(0, VolleyHitsPoe2.ShotgunFlag)),
                PierceLeft = pierce, ChainsLeft = chains,
                CellsPerSecond = (ProjectileGeometry ? AttackProjectileSpeed(use.Gem.Effect.Id) : ProjectileCellsPerSecond) * SpeedFactor(use.Modifiers),
            };
            blade.Struck.Add(i);
            _skillProjectiles.Add(blade);
        }
        return sent;
    }

    // ---- Fist Of Kalguur ----

    private const string RunicGain = "runic_boosted_attack_damage_%_gained_as_physical";

    private readonly HashSet<uint> _runicBoosted = [];
    private sealed record FistRune((int X, int Y) At);
    private readonly List<FistRune> _fistRunes = [];     // told apart by themselves: two can lie on one cell

    /// <summary>Where the runes of Fist Of Kalguur wait to erupt.</summary>
    public IReadOnlyList<(int X, int Y)> KalguurRunes { get { lock (_lock) return [.. _fistRunes.Select(r => r.At)]; } }

    // At the use, after its own cost: the ward for the boost, if the player has it.
    private void BoostWithWard(uint skillId, List<byte[]> sent)
    {
        _runicBoosted.Remove(skillId);
        if (GemOf(skillId) is not { } g || !g.Gem.Effect.Is("Slam") || GemModifiers(skillId) is not { IsEmpty: false } m) return;
        int cost = m.RunicBoostCost(g.Gem.At(g.Level)?.Combat?.Mana ?? 0);
        if (cost > 0 && (SpendWard(cost, skillId, sent))) _runicBoosted.Add(skillId);
    }

    private IEnumerable<byte[]> LeaveRune(AttackUse use, int i, double now)
    {
        if (!use.Runic || use.Once.Rune || _gemTable?.Triggered("TriggeredFistOfKalguurPlayer") is not { } gem || !AttacksPoe2.WeaponAllows(gem, WieldedClass())) return [];
        use.Once.Rune = true;
        var at = MonsterCell(i, now);
        if (Ready(use.SkillId, gem, at, now) is not { } rune || !Take(rune, now)) return [];
        var laid = new FistRune(at);
        _fistRunes.Add(laid);
        while (_fistRunes.Count > Math.Max(1, use.Modifiers.Stat("base_number_of_runic_aftershocks_allowed"))) _fistRunes.RemoveAt(0);
        double wider = AftershockRadius(rune.Modifiers, 1);
        Schedule(now + rune.Stat("base_skill_effect_duration") / 1000.0 * rune.Modifiers.DurationMultiplier,
            t => _fistRunes.RemoveAll(r => ReferenceEquals(r, laid)) > 0 && _playerLife > 0 ? TriggeredArea(rune, at, t, area: wider * wider) : []);
        return ShowTriggered(use.SkillId, gem, at);
    }

    // ---- Runic Extraction ----

    private void VerisiumOnKill(uint skillId, int i, double now)
    {
        if (_hitBy is not null || skillId == 0 || GemModifiers(skillId) is not { } m || m.Stat("create_verisium_remmant_on_kill_enemy_%") is not (> 0 and var chance) || !Roll(chance)) return;
        LeaveRemnant(MonsterCell(i, now), m.Stat("base_remnant_duration_ms") / 1000.0 * m.DurationMultiplier, skillId, now, at => GainInfusion(InfusionPoe2.Verisium, 1, at));
    }

    // ---- Behead, Einhar's Beastrite ----

    private const string StolenBuff = "executioner_stolen_mod_buff";

    // The stats of the modifiers a rare monster can have that do something for a player who has them, with the client's keys (the Stats
    // row + 1). Left out: what only an aura's enemies, a monster's pack or its corpse are meant with.
    private static readonly Dictionary<string, uint> StolenKeys = new()
    {
        ["accuracy_rating_+%"] = 85, ["all_damage_can_chill"] = 4726u, ["all_damage_can_ignite"] = 4728u, ["all_damage_can_shock"] = 4727u, ["always_ignite"] = 192, ["always_shock"] = 193,
        ["armour_break_physical_damage_%_dealt_as_armour_break"] = 19120u, ["attack_and_cast_speed_+%"] = 1873u, ["base_chaos_damage_resistance_%"] = 146, ["base_cold_damage_resistance_%"] = 142,
        ["base_fire_damage_resistance_%"] = 140, ["base_lightning_damage_resistance_%"] = 144, ["base_maximum_cold_damage_resistance_%"] = 944, ["base_maximum_fire_damage_resistance_%"] = 943,
        ["base_maximum_life_%_to_gain_as_total_energy_shield"] = 20753u, ["base_maximum_lightning_damage_resistance_%"] = 945, ["base_movement_velocity_+%"] = 173, ["base_resist_all_elements_%"] = 137,
        ["base_self_critical_strike_multiplier_-%"] = 98, ["cannot_extract_impale"] = 21273u, ["chill_minimum_slow_%"] = 6875u, ["critical_strike_chance_+%"] = 544, ["energy_shield_leeched_from_-permyriad"] = 19667u,
        ["global_bleed_on_hit"] = 19652u, ["global_poison_on_hit"] = 2239u, ["hexproof"] = 4413u, ["hit_damage_stun_multiplier_+%"] = 17240u, ["inflict_impale_X_times_on_hit"] = 28297u,
        ["life_leeched_from_-permyriad"] = 19665u, ["life_regeneration_rate_per_minute_%"] = 441, ["mana_leeched_from_-permyriad"] = 19666u, ["monster_additional_dexterity_ratio_%_for_evasion"] = 19651u,
        ["monster_additional_strength_ratio_%_for_armour"] = 19650u, ["monster_slow_potency_+%_final"] = 19653u, ["non_skill_base_all_damage_%_to_gain_as_chaos"] = 17453u,
        ["non_skill_base_all_damage_%_to_gain_as_cold"] = 17451u, ["non_skill_base_all_damage_%_to_gain_as_fire"] = 17450u, ["non_skill_base_all_damage_%_to_gain_as_lightning"] = 17452u,
        ["number_of_additional_projectiles"] = 169, ["number_of_chains"] = 168, ["physical_damage_+%"] = 27, ["projectile_chain_from_terrain_chance_%"] = 12148u,
        ["projectile_damage_+%_max_as_distance_travelled_increases"] = 4189u, ["rare_monster_mod_area_of_effect_+%_final"] = 19654u, ["stun_threshold_+%"] = 3310u,
    };

    private readonly SortedDictionary<string, (double From, double Until, Poe2MonsterRarity.Mod Mod, StolenBy By)> _stolen = new(StringComparer.Ordinal);

    /// <summary>The Mods Ids of the modifiers the player has stolen, and how long they last.</summary>
    public IReadOnlyDictionary<string, double> StolenModifiers { get { lock (_lock) return _stolen.ToDictionary(s => s.Key, s => s.Value.Until); } }

    private IEnumerable<byte[]> StealModifiers(uint skillId, int i, double now)
    {
        if (_hitBy is not null || skillId == 0 || _monsters[i].Rolled is not { Rarity: MonsterRarity.Rare, Affixes: { Count: > 0 } mods } || GemModifiers(skillId) is not { IsEmpty: false } m) return [];
        var left = mods.ToList();
        foreach (var (stat, count) in new[] { ("support_executioner_gain_one_rare_monster_mod_on_kill_ms", 1), ("support_executioner_gain_two_rare_monster_mod_on_kill_ms", 2) })
            if (m.Stat(stat) is > 0 and var ms)
                for (int k = 0; k < count && left.Count > 0; k++)
                {
                    int at = TriggerRandom.Next(left.Count);
                    TakeModifier(left[at], StolenBy.Blow, now, now + ms / 1000.0);
                    left.RemoveAt(at);
                }
        return [.. GiveStolen(now), .. StolenShown(skillId, now)];
    }

    // One buff with their number, as Ritual Sacrifice's is (inferred: the client's row has no limit and shows no count).
    private IEnumerable<byte[]> StolenShown(uint skillId, double now)
    {
        var taken = _stolen.Values.Where(s => s.By == StolenBy.Blow && s.Until > now).ToList();
        return taken.Count == 0 ? [] : ApplyBuff(PlayerId, StolenBuff, taken.Max(s => s.Until) - now, now, skillId, stacks: taken.Count);
    }

    private enum StolenBy { Blow, Corpse, Himself }

    // One he has already runs on, as long as the longer of the two.
    private void TakeModifier(Poe2MonsterRarity.Mod mod, StolenBy by, double now, double until)
    {
        if (!_stolen.TryGetValue(mod.Id, out var has)) _stolen[mod.Id] = (now, until, mod, by);
        else if (until > has.Until) _stolen[mod.Id] = has with { Until = until, By = by };
    }

    private IEnumerable<byte[]> StolenTick(double now)
    {
        if (_stolen.Count == 0) return [];
        var sent = StolenEffectsTick(now);
        var over = _stolen.Where(s => now >= s.Value.Until || _playerLife <= 0).Select(s => s.Key).ToList();
        foreach (string id in over) _stolen.Remove(id);
        if (over.Count > 0 && !_stolen.Values.Any(s => s.By == StolenBy.Blow)) sent = [.. sent, .. RemoveBuff(PlayerId, StolenBuff)];
        return [.. sent, .. GiveStolen(now), .. SacrificeShown(now)];
    }

    private IEnumerable<byte[]> GiveStolen(double now) => GiveSpiritStats(StolenBuff, now,
        [.. _stolen.Values.SelectMany(s => s.Mod.Stats).Where(s => StolenKeys.ContainsKey(s.Stat)).Select(s => (s.Stat, StolenKeys[s.Stat], s.Min)), .. StolenEnrage(now) ? Enraged : []]);
}
