using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What a support makes the supported skill trigger when it hits, kills or inflicts an ailment (build 27491293): each is a
/// skill of its own (gems.json "triggered") at the supported gem's level, with the gem's supports as far as its own types let
/// them (<see cref="TriggeredUse"/>, <see cref="TriggeredSpell"/>).
/// <list type="bullet">
/// <item>a hit on an ignited monster: Volcanic Eruption, Fan The Flames; on one with Fully Broken Armour: Armour Implosion; on
/// a bleeding one: Haemocrystals; any hit: Impaling Blade, Blade Eruption;</item>
/// <item>a killing hit: Frozen Spite, Infernal Empowerment, Blood Reave, Sand and Death, Glorious Carnage; the death of a
/// monster with Plague: Bursting Plague;</item>
/// <item>an ailment: Static Shocks, Coursing Current (shock, electrocution), Gouge (bleeding), Frost Nexus (freeze).</item>
/// </list>
/// A triggered skill sets off another only where that one's support accepts its types: none is refused here beyond that.
/// <para>Ours, because no file names them: fragments and mortars take no time to fly; an attached Static Shock pulses first
/// after one delay and ends with its monster; Impaling Blade's area lies round the monster hit; the cone of Fan The Flames.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The rolls of what the supports trigger: their own, so that the damage rolls do not move.</summary>
    public Random TriggerRandom { get; set; } = new(1012);

    private bool TriggerRolled(int percent) => percent >= 100 || percent > 0 && TriggerRandom.NextDouble() * 100 < percent;

    /// <summary>What a monster had on it when a hit landed: the hit itself may take it away.</summary>
    private readonly record struct BeforeHit(int Life, bool Ignited, bool Frozen, bool Broken, bool Blinded, bool Bleeding, bool Aggravated, double BleedLeft, bool Pinned);

    private BeforeHit LookBefore(int i, double now)
    {
        double left = 0;
        bool ignited = false, bleeding = false, aggravated = false;
        foreach (var d in _spellDots)
        {
            if (d.Monster != i || now >= d.Until) continue;
            ignited |= d.Key is "ignite" or ChaosIgnite;
            if (d.Key != "bleeding") continue;
            bleeding = true;
            aggravated |= d.Aggravated;
            // "The expected Damage of the Bleed": what is still to come, at the rate it has now.
            left = Math.Max(left, d.PerSecond * (d.Until - now) * BleedingFactor(d, now));
        }
        return new(_monsterLife[i], ignited, IsMonsterFrozen(i, now), MonsterArmourFullyBroken(i, now), MonsterBlinded(i, now), bleeding, aggravated, left, MonsterPinned(i, now));
    }

    // ---- a triggered skill, as an attack or as a spell ----

    // KeywordPopups Matching: an attack triggers the attack version, a spell the spell version, anything else the attack version
    // with a martial weapon in hand and the spell version without.
    private Poe2Gems.Gem? Matching(SkillModifiers by, string attack, string spell) => _gemTable.Triggered(
        by.SkillTypes.Contains("Attack") || !by.SkillTypes.Contains("Spell") && MainHand?.Attack is not null && !HoldsCasterWeapon() ? attack : spell);

    private bool HoldsCasterWeapon() => MainHandBase?.ClassName is "Wand" or "Sceptre" or "Staff";

    // One triggered skill, ready to hit: the same three questions whether it is an attack or a spell.
    internal sealed class TriggeredSkill
    {
        public required Poe2Gems.Gem Gem { get; init; }
        public required uint SkillId { get; init; }
        public ushort Sequence { get; init; }
        public required double Radius { get; init; }     // its area, in cells
        public required Func<string, int> Stat { get; init; }
        public required SkillModifiers Modifiers { get; init; }
        public required Poe2Gems.Combat? Combat { get; init; }
        /// <summary>Its hit on a monster from a cell.</summary>
        public required Func<int, (int X, int Y), double, IEnumerable<byte[]>> Hit { get; init; }
        /// <summary>The attack's, for the objects an area reaches.</summary>
        public AttackUse? Use { get; init; }
    }

    // `more`: a factor on its damage; `stored`: the damage of an effect that has none of its own.
    private TriggeredSkill? Ready(uint skillId, Poe2Gems.Gem? gem, (int X, int Y) at, double now, double more = 1, int set = 0,
        params (Poe2DamageType Type, int Amount)[] stored)
    {
        if (gem is null) return null;
        double AgainstUnique(int percent, int i) => percent != 0 && _monsters[i].Object.Rarity == MonsterRarity.Unique ? 1 + percent / 100.0 : 1;
        const string Unique = "active_skill_damage_+%_final_vs_unique_enemies";
        if (gem.Is("Attack"))
        {
            if (TriggeredUse(skillId, gem, now, deals: stored is [var one, ..] ? (one.Type.ToString().ToLowerInvariant(), one.Amount) : null) is not { } use) return null;
            int stun = use.Combat?.Hits is [var hit, ..] ? hit.Stun : 0;
            return new()
            {
                Gem = gem, SkillId = skillId, Radius = SetRadius(use, set) + AreaSlack, Stat = id => use.Value(set, id), Modifiers = use.Modifiers,
                Combat = use.Combat, Use = use, Sequence = use.Sequence,
                Hit = (i, from, t) =>
                {
                    var with = more == 1 ? use : Weaker(use, more);   // against a unique one: FindOnMonster
                    var (min, max) = with.Damage(set);
                    return HitMonster(i, min, max, stun, from, melee: false, t, with, set);
                },
            };
        }
        if (TriggeredSpell(skillId, gem, at, now) is not { } spell) return null;
        var part = set < spell.Def.Parts.Count ? spell.Def.Parts[set] : spell.Def.First;
        if (stored.Length > 0) part = part with { Hit = [.. part.Hit.Concat(Dealing(part, stored).Hit).GroupBy(h => h.Type).Select(g => new SpellDamage(g.Key, g.Sum(h => h.Minimum), g.Sum(h => h.Maximum)))] };
        return new()
        {
            Gem = gem, SkillId = skillId, Radius = SpellRadius(spell.Def.First.Radius, spell), Stat = id => part.Stat(id, spell.Def.First.Stat(id)),
            Modifiers = ModifiersOf(spell.Cast), Combat = spell.Cast.Combat, Sequence = spell.Cast.Sequence,
            Hit = (i, from, t) => SpellHit(more * AgainstUnique(part.Stat(Unique), i) is var factor && factor == 1 ? spell : spell with { More = spell.More * factor },
                part, i, from, t),
        };
    }

    private bool Take(TriggeredSkill s, double now) => TakeBlast(s.SkillId, s.Gem.Effect.Id, s.Combat, now);

    // Everything in its area at a cell, except one monster.
    private IEnumerable<byte[]> TriggeredArea(TriggeredSkill s, (int X, int Y) at, double now, int but = -1, double area = 1)
    {
        double radius = area == 1 ? s.Radius : (s.Radius - AreaSlack) * Math.Sqrt(area) + AreaSlack;
        for (int k = 0; k < _monsters.Count; k++)
            if (k != but && MonsterAlive(k) && InArea(k, at, radius, now))
                foreach (var m in s.Hit(k, at, now)) yield return m;
        if (s.Use is not { } use) yield break;
        var (min, max) = use.Damage(0);
        foreach (var m in HitStanding(use, 0, min, max, at, (cell, size) => Distance(cell, at) <= radius + size, projectile: false, now)) yield return m;
    }

    // ---- fragments ----

    // A fragment on the ground until it detonates; the ice ones are what Freezing Salvo looks for.
    internal sealed record Piece(string Effect, (int X, int Y) Cell, bool Ice, TriggeredSkill Skill, bool Each, double Down, double Wider = 1);

    internal readonly List<Piece> _pieces = [];

    /// <summary>The fragments of the supports' skills that wait to detonate.</summary>
    public IReadOnlyList<(string Effect, int X, int Y)> FragmentsWaiting { get { lock (_lock) return [.. _pieces.Select(p => (p.Effect, p.Cell.X, p.Cell.Y))]; } }

    // How far a fragment flies (cells): evenly between its skill's two distances. Scattered Fragments (client 0x141ed3bdf to 0x141ed3dca, build
    // 27643583): its own two in their place where they are not 0, and with skill_fragments_use_normal_distribution the least one and a normal
    // distribution of mean sqrt(0.5 x span^2) and deviation span / 3, with no bound.
    internal static double FragmentFlies(SkillModifiers m, int least, int most, Random random)
    {
        if (m.Stat("skill_fragment_min_firing_distance_override") is not 0 and var nearest) least = nearest;
        if (m.Stat("skill_fragment_max_firing_distance_override") is not 0 and var farthest) most = farthest;
        int span = Math.Max(0, most - least);
        if (m.Stat("skill_fragments_use_normal_distribution") == 0) return least + random.NextDouble() * span;
        double normal = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(Math.Tau * random.NextDouble());
        return least + Math.Sqrt(0.5 * span * span) + normal * span / 3;
    }

    // KeywordPopups Fragment: they fly a short way, lie there and detonate; of those fired together one alone can damage an
    // enemy, unless the skill says projectiles_can_shotgun. `cone`: the direction and half angle they fly in.
    private void ScatterFragments(TriggeredSkill s, (int X, int Y) from, int count, double now, (double Facing, double Half)? cone = null)
    {
        double wait = FuseMs(s.Modifiers, s.Stat("base_skill_detonation_time"),
            Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "fragment_skill_detonation_time_+%") : 0) / 1000.0;
        count = FragmentsFired(s.Gem, count, now);
        double wider = FragmentWider(s.Gem, s.Modifiers, wait);
        var pieces = new List<Piece>();
        bool each = s.Gem.Effect.Sets?.Any(x => x.Flags.Contains("projectiles_can_shotgun")) == true;
        var shown = cone is null ? ShowFragments(s.SkillId, s.Gem, s.Modifiers, s.Stat, from, count, s.Radius - AreaSlack, now) : null;
        if (shown is not null) pieces.AddRange(shown.Select(p => new Piece(s.Gem.Effect.Id, p.Cell, s.Gem.Is("IceFragment"), s, each, now, wider)));
        else foreach (var flight in FragmentFlights(s.Gem.Effect.Id, s.Sequence, s.Stat("active_skill_projectile_speed_+%_final"), s.Modifiers, from, count,
            s.Stat("skill_fragment_min_firing_distance"), s.Stat("skill_fragment_max_firing_distance"), TriggerRandom, now, cone))
            pieces.Add(new(s.Gem.Effect.Id, flight.Cell, s.Gem.Is("IceFragment"), s, each, flight.Down, wider));
        _pieces.AddRange(pieces);
        if (s.Stat("active_skill_global_maximum_fragments_limit") is > 0 and var limit)
            while (_pieces.Count(p => p.Effect == s.Gem.Effect.Id) > limit) _pieces.Remove(_pieces.First(p => p.Effect == s.Gem.Effect.Id));
        if (shown is not null)
        {
            HashSet<int> first = [], second = [];     // whom one of those fired together has damaged
            for (int k = 0; k < pieces.Count; k++)
            {
                var piece = pieces[k];
                Schedule(now + wait + shown[k].Late, t =>
                {
                    if (!_pieces.Remove(piece)) return [];
                    if (DetonateAgain(s.Gem, [piece.Cell]) is { Count: > 0 } again) Schedule(t + SecondBlastSeconds, u => Land(s, again, each, u, wider, second));
                    return Land(s, [piece.Cell], each, t, wider, first);
                });
            }
            return;
        }
        Schedule(now + wait, t =>
        {
            List<(int X, int Y)> cells = [.. pieces.Where(_pieces.Remove).Select(p => p.Cell)];
            if (DetonateAgain(s.Gem, cells) is { Count: > 0 } again) Schedule(t + SecondBlastSeconds, u => Land(s, again, each, u, wider));
            return Land(s, cells, each, t, wider);
        });
    }

    // Projectiles that come down at once, or fragments that detonate together.
    private IEnumerable<byte[]> Land(TriggeredSkill s, IReadOnlyList<(int X, int Y)> cells, bool each, double now, double wider = 1, HashSet<int>? struck = null)
    {
        double radius = wider == 1 ? s.Radius : (s.Radius - AreaSlack) * wider + AreaSlack;
        for (int k = 0; k < _monsters.Count; k++)
            foreach (var cell in cells)
            {
                if (!MonsterAlive(k)) break;
                if (!InArea(k, cell, radius, now) || !each && struck?.Add(k) == false) continue;
                foreach (var m in s.Hit(k, cell, now)) yield return m;
                if (!each) break;
            }
    }

    // ---- after a hit ----

    private readonly Dictionary<uint, double> _bladeOnHitReady = [];
    private readonly Dictionary<int, double> _implodedAt = [];

    // `m`: the modifiers of the skill that hit, a triggered one's its own.
    private IEnumerable<byte[]> TriggersAfterHit(uint skillId, SkillModifiers m, int i, BeforeHit was, bool critical, double now)
    {
        if (_hitBy is not null || was.Life <= 0) yield break;
        var at = MonsterCell(i, now);
        bool killed = !MonsterAlive(i);
        if (killed && _empoweredUse && skillId == _empoweredSkill && m.SkillTypes.Contains("Melee")
            && GemModifiers(_empoweredBy).Stat("support_trigger_empowered_fire_explosion_on_kill") != 0)
            Combust(_empoweredBy, i, at, now);
        if (m.IsEmpty) yield break;
        if (killed)
        {
            if (was.Frozen && m.Stat("trigger_ballistic_ice_chunks_on_killing_frozen_enemy") != 0) FrozenSpite(skillId, i, at, now);
            if (was.Bleeding && m.Stat("apply_coated_in_blood_on_killing_a_bleeding_enemy") != 0)
                foreach (var msg in ApplyBuff(PlayerId, BloodSoaked, double.PositiveInfinity, now, skillId)) yield return msg;
            if (was.Blinded && m.Stat("apply_coated_in_sand_on_killing_a_blinded_enemy") != 0)
                foreach (var msg in ApplyBuff(PlayerId, SandIngrained, double.PositiveInfinity, now, skillId)) yield return msg;
        }
        // One broken armour, one implosion: another hit of the same blow (a strike's shockwave) may have used it up since.
        if (was.Broken && _implodedAt.GetValueOrDefault(i, -1) != now && m.Stat("consume_enemy_fully_broken_armour_to_trigger_armour_implosion") != 0
            && Ready(skillId, _gemTable.Triggered("TriggeredArmourImplosionPlayer"), at, now) is { } implosion)
        {
            _implodedAt[i] = now;
            if (!killed) foreach (var msg in ConsumeBrokenArmour(i, now)) yield return msg;
            foreach (var msg in ShowTriggered(skillId, implosion.Gem, at)) yield return msg;
            foreach (var msg in TriggeredArea(implosion, at, now)) yield return msg;
        }
        if (was.Broken && m.Stat("consume_armour_break_to_trigger_rune_forged_blades") != 0)
            foreach (var msg in RuneforgedBlades(skillId, i, at, now)) yield return msg;
        if (was.Ignited && TriggerRolled(m.Stat("support_volcanic_eruption_%_chance_to_trigger_vs_ignited_enemies"))
            && Ready(skillId, _gemTable.Triggered("TriggeredVolcanicEruptionPlayer"), at, now) is { } eruption && Take(eruption, now))
        {
            foreach (var msg in ShowTriggered(skillId, eruption.Gem, at)) yield return msg;
            foreach (var msg in Erupt(eruption, at, now)) yield return msg;
        }
        if (was.Ignited && m.Stat("support_fan_the_flames_trigger_explosion_on_hit_vs_ignited_enemies") != 0)
            foreach (var msg in FanFlames(skillId, m, at, now)) yield return msg;
        if (!killed && m.Stat(SporePustule) != 0 && !m.SkillTypes.Contains("SkillGrantedBySupport")) foreach (var msg in AttachSpore(skillId, i, at, now)) yield return msg;
        if (critical && m.Stat("support_trigger_mana_flare_on_crit") != 0) foreach (var msg in ManaFlare(skillId, m, at, now)) yield return msg;
        if (was.Bleeding && m.Stat("trigger_haemocrystals_on_hit_vs_bleeding_enemy") != 0) Haemocrystals(skillId, m, was, at, now);
        if (TriggerRolled(m.Stat("support_%_chance_to_trigger_forward_sword_on_attack_hit"))
            && Ready(skillId, OfSupport(skillId, m, ImpalingBlades), at, now) is { } sword && Take(sword, now))
        {
            foreach (var msg in ShowTriggered(skillId, sword.Gem, at)) yield return msg;
            foreach (var msg in TriggeredArea(sword, at, now)) yield return msg;
        }
        if (m.Stat("support_trigger_buried_blade_on_hit_%") is > 0 and var chance && now >= _bladeOnHitReady.GetValueOrDefault(skillId, double.NegativeInfinity) && TriggerRolled(chance))
        {
            _bladeOnHitReady[skillId] = now + m.Stat("support_trigger_buried_blade_on_hit_base_minimum_interval_ms") / 1000.0;
            foreach (var msg in RaiseBlade(skillId, "TriggeredBladePillarOnHitPlayer", at, now)) yield return msg;
        }
        foreach (var msg in LineageAfterHit(skillId, m, i, was, at, now)) yield return msg;
        if (_thornHits.Count > 0) foreach (var msg in ThornsAfterHit(skillId, m, i, at, now)) yield return msg;
    }

    private const string BloodSoaked = "coated_in_blood", SandIngrained = "coated_in_sand";

    internal static readonly (string Support, string Effect)[] ImpalingBlades =
    [
        ("SupportImpalingBladePlayer", "TriggeredImpalingBladePlayer"), ("SupportImpalingBladePlayerTwo", "TriggeredImpalingBladePlayerTwo"),
        ("SupportImpalingBladePlayerThree", "TriggeredImpalingBladePlayerThree"),
    ];

    // The triggered skill of whichever of the supports is on the skill (they share their stat).
    private Poe2Gems.Gem? OfSupport(uint skillId, SkillModifiers m, (string Support, string Effect)[] effects)
    {
        foreach (var (gem, _) in SupportsOf((byte)InstanceGemsPoe2.SlotOf(skillId)))
            if (m.Applied.Contains(gem.Row) && effects.FirstOrDefault(e => e.Support == gem.Effect.Id).Effect is { } id) return _gemTable.Triggered(id);
        return null;
    }

    // Volcanic Eruption's projectiles land skill_mortar_minimum_ to maximum_projectile_distance from the struck target, all round.
    private IEnumerable<byte[]> Erupt(TriggeredSkill s, (int X, int Y) from, double now)
    {
        int count = s.Stat("base_number_of_projectiles") + s.Modifiers.AdditionalProjectiles;
        double least = s.Stat("skill_mortar_minimum_projectile_distance"), most = s.Stat("skill_mortar_maximum_projectile_distance");
        var cells = Enumerable.Range(0, count).Select(k =>
        {
            double angle = (k + TriggerRandom.NextDouble()) * Math.Tau / count, far = least + TriggerRandom.NextDouble() * (most - least);
            return ((int)Math.Round(from.X + far * Math.Cos(angle)), (int)Math.Round(from.Y + far * Math.Sin(angle)));
        }).ToList();
        return Land(s, cells, each: false, now);
    }

    // "Based on the life of the slain frozen Enemy": a share of its maximum life as cold.
    private void FrozenSpite(uint skillId, int i, (int X, int Y) at, double now)
    {
        if (_gemTable.Triggered("TriggeredSupportFrozenSpiteIceFragmentPlayer") is not { Effect.Sets: [var set, ..] } gem) return;
        int cold = (int)(SpellMaximumLife(i) * (long)set.Stats.GetValueOrDefault("ice_fragments_%_enemy_maximum_life_dealt_as_secondary_cold_damage") / 100);
        if (Ready(skillId, gem, at, now, stored: (Poe2DamageType.Cold, cold)) is { } ice) ScatterFragments(ice, at, ice.Stat("base_number_of_projectiles") + ice.Modifiers.AdditionalProjectiles, now);
    }

    // A share of what the bleeding has left to deal; two more crystals where it is aggravated. That the bleeding stays: inferred, the
    // texts name no consumption (a stat's id does).
    private void Haemocrystals(uint skillId, SkillModifiers m, BeforeHit was, (int X, int Y) at, double now)
    {
        if (_gemTable.Triggered("TriggeredHaemocrystalsPlayer") is not { Effect.Sets: [var set, ..] } gem) return;
        int physical = (int)Math.Round(was.BleedLeft * set.Stats.GetValueOrDefault("support_haemocrystals_physical_damage_equal_to_%_of_remaining_bleed_damage") / 100.0);
        if (physical <= 0 || Ready(skillId, gem, at, now, stored: (Poe2DamageType.Physical, physical)) is not { } crystals || !Take(crystals, now)) return;
        ScatterFragments(crystals, at, crystals.Stat("base_number_of_projectiles") + crystals.Modifiers.AdditionalProjectiles
            + (was.Aggravated ? m.Stat("haemocrystals_X_additional_crystals_on_consuming_aggravated_bleed") : 0), now);
    }

    // Mana Flare: "Consumes 25% of current Mana to deal that much Fire damage" (poe2db.tw); the client triggers nothing from less than one
    // whole mana (0x141e2a07c: current × percent / 100).
    private IEnumerable<byte[]> ManaFlare(uint skillId, SkillModifiers m, (int X, int Y) at, double now)
    {
        if (Matching(m, "TriggeredManaFlareAttackPlayer", "TriggeredManaFlarePlayer") is not { Effect.Sets: [var set, ..] } gem) return [];
        int mana = (int)(_playerMana * (long)set.Stats.GetValueOrDefault("support_mana_flare_%_of_current_mana_consumed") / 100);
        if (mana <= 0 || Ready(skillId, gem, at, now, stored: (Poe2DamageType.Fire, mana)) is not { } flare || !Take(flare, now)) return [];
        _playerMana -= mana;
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool), .. ShowTriggered(skillId, gem, at), .. TriggeredArea(flare, at, now)];
    }

    // Battershout: "Consume Fully Broken Armour on Enemies within range to Trigger Battershout", each explosion with a share of the armour
    // broken off its target beside its own damage.
    private IEnumerable<byte[]> Battershout(uint skillId, SkillModifiers m, IReadOnlyList<int> inRange, double now)
    {
        if (m.Stat("consume_armour_break_to_trigger_battershout_explosion") == 0 || _gemTable.Triggered("TriggeredBattershoutExplosionPlayer") is not { Effect.Sets: [var set, ..] } gem) return [];
        var sent = new List<byte[]>();
        var broken = inRange.Where(i => MonsterAlive(i) && MonsterArmourFullyBroken(i, now)).Select(i => (At: MonsterCell(i, now), Armour: _armourBroken.GetValueOrDefault(i), Index: i)).ToList();
        foreach (var (_, _, i) in broken) sent.AddRange(ConsumeBrokenArmour(i, now));
        foreach (var (at, armour, _) in broken)
            if (Ready(skillId, gem, at, now, stored: (Poe2DamageType.Physical, (int)(armour * (long)set.Stats.GetValueOrDefault("support_battershout_physical_damage_equal_to_%_of_broken_armour") / 100))) is { } blast)
                sent.AddRange(ShowTriggered(skillId, gem, at).Concat(TriggeredArea(blast, at, now)));
        return sent;
    }

    // Infernal Empowerment: "Melee Attacks Empowered by Supported Skills Trigger Combust on Killing Blow", more for a corpse of more power.
    private void Combust(uint warcry, int i, (int X, int Y) at, double now)
    {
        if (_gemTable.Triggered("TriggeredInfernalEmpowermentExplosionPlayer") is not { Effect.Sets: [var set, ..] } gem) return;
        double more = 1 + set.Stats.GetValueOrDefault("infernal_cry_explosion_fire_damage_+%_final_per_corpse_power") * PowerOf(i) / 100.0;
        Schedule(now + set.Stats.GetValueOrDefault("infernal_cry_explosion_delay_ms") / 1000.0, t => Ready(warcry, gem, at, t, more) is { } blast
            ? ShowTriggered(warcry, gem, at).Concat(TriggeredArea(blast, at, t)) : []);
    }

    // ---- after an ailment ----

    // A supported hit made the i-th monster bleed.
    private void GougeAfterBleeding(uint skillId, SkillModifiers m, int i, double now)
    {
        if (_hitBy is not null || !TriggerRolled(m.Stat("support_%_chance_trigger_flesh_chunks_on_applying_bleed"))) return;
        var at = MonsterCell(i, now);
        if (Ready(skillId, _gemTable.Triggered("TriggeredSupportGougePlayer"), at, now) is { } chunks && Take(chunks, now))
            ScatterFragments(chunks, at, chunks.Stat("base_number_of_projectiles") + chunks.Modifiers.AdditionalProjectiles, now);
    }

    private IEnumerable<byte[]> TriggersAfterAilment(uint skillId, SkillModifiers m, int i, bool froze, bool shocked, bool electrocuted, double now)
    {
        if (m.IsEmpty) return [];
        List<byte[]> sent = [];
        if (froze && m.Stat("chilling_ice_create_chilled_ground_on_freeze_base_duration_ms") is > 0 and var chills)
        {
            var at = MonsterCell(i, now);
            sent.AddRange(AddGround(new("ChilledGround", 0, at, AreaCells(m.Stat("chilling_ice_freezing_area_base_radius")) * m.RadiusMultiplier,
                chills / 1000.0 * GroundDuration(m), Hostile: false, Dot: [], Key: $"frost nexus:{skillId}") { Grows = GroundGrowth(m, 0, 0) }, now));
        }
        if (electrocuted && m.Stat("support_electrocute_lineage_triggers_explosion") != 0) _voltaicDeath[i] = skillId;
        if (electrocuted && m.Stat("grounding_rod_create_rod_on_electrocuting_enemy") != 0) sent.AddRange(PutGroundingRod(skillId, i, now));
        if ((shocked || electrocuted) && TriggerRolled(m.Stat("support_%_chance_to_trigger_deadly_current_on_shock_or_electrocute"))) sent.AddRange(CoursingCurrent(skillId, m, i, now));
        if ((shocked || electrocuted) && TriggerRolled(m.Stat("grounding_shocks_chance_%_to_create_orb_on_shocking_enemy"))) sent.AddRange(AttachStaticShock(skillId, m, i, now));
        return sent;
    }

    // ---- Coursing Current ----

    // "Shocking or Electrocuting a target with Supported Skills Triggers Coursing Current, which sends Chaining Lightning Projectiles to nearby
    // Drenched targets": one from the struck enemy, that touches Drenched ones alone (projectile_only_collide_with_wet_targets) and goes back to
    // none it has struck. Inferred: "nearby" is as far as a projectile chains, and it does not strike the enemy it comes from. Ours: no time to fly.
    private IEnumerable<byte[]> CoursingCurrent(uint skillId, SkillModifiers m, int i, double now)
    {
        var from = MonsterCell(i, now);
        int Next((int X, int Y) at, HashSet<int> struck) => Enumerable.Range(0, _monsters.Count)
            .Where(k => !struck.Contains(k) && MonsterAlive(k) && DrenchedOf(k, now) != default && Distance(MonsterCell(k, now), at) <= ProjectileContinuationPoe2.BaseChainRangeCells
                && LineBlockedAt(at, MonsterCell(k, now)) is null).OrderBy(k => Distance(MonsterCell(k, now), at)).DefaultIfEmpty(-1).First();
        var struck = new HashSet<int> { i };
        if (Next(from, struck) is not (>= 0 and var target)
            || Ready(skillId, Matching(m, "TriggeredDeadlyCurrentAttackPlayer", "TriggeredDeadlyCurrentPlayer"), from, now) is not { } current || !Take(current, now)) return [];
        var sent = ShowTriggered(skillId, current.Gem, from).ToList();
        for (int left = current.Modifiers.CannotChain ? 0 : ProjectileContinuationPoe2.BeamChains(current.Modifiers, current.Stat("number_of_chains")); target >= 0; left--)
        {
            var at = MonsterCell(target, now);
            struck.Add(target);
            sent.AddRange(current.Hit(target, from, now));
            (from, target) = (at, left > 0 ? Next(at, struck) : -1);
        }
        return sent;
    }

    // ---- Static Shocks ----

    internal sealed class StaticShock(TriggeredSkill skill, int monster, double until)
    {
        public TriggeredSkill Skill => skill;
        public int Monster => monster;
        public double Until = until;
    }

    internal readonly List<StaticShock> _staticShocks = [];

    /// <summary>The monsters with a Static Shock on them.</summary>
    public IReadOnlyList<int> StaticShocksOn { get { lock (_lock) return [.. _staticShocks.Select(s => s.Monster)]; } }

    // "Targets can have a maximum of one Static Shock attached to them"; past maximum_grounding_shocks_allowed the oldest goes.
    private IEnumerable<byte[]> AttachStaticShock(uint skillId, SkillModifiers m, int i, double now)
    {
        var at = MonsterCell(i, now);
        if (!MonsterAlive(i) || _staticShocks.Any(s => s.Monster == i)
            || Ready(skillId, Matching(m, "TriggeredStaticShocksAttackPlayer", "TriggeredStaticShocksPlayer"), at, now) is not { } skill || !Take(skill, now)) return [];
        while (_staticShocks.Count > 0 && _staticShocks.Count >= Math.Max(1, skill.Stat("maximum_grounding_shocks_allowed"))) _staticShocks.RemoveAt(0);
        var shock = new StaticShock(skill, i, now + skill.Stat("base_skill_effect_duration") / 1000.0 * skill.Modifiers.DurationMultiplier);
        _staticShocks.Add(shock);
        NextPulse(shock, now);
        return ShowTriggered(skillId, skill.Gem, at);
    }

    private void NextPulse(StaticShock shock, double now)
    {
        double next = now + Math.Max(1, shock.Skill.Stat("grounding_shocks_pulse_delay_ms")) / 1000.0;
        if (next > shock.Until + 1e-9) { Schedule(shock.Until, _ => { _staticShocks.Remove(shock); return []; }); return; }
        Schedule(next, t =>
        {
            if (!_staticShocks.Contains(shock)) return [];
            if (!MonsterAlive(shock.Monster)) { _staticShocks.Remove(shock); return []; }
            var at = MonsterCell(shock.Monster, t);
            // The attached one first, then the nearest, up to grounding_shocks_maximum_targets_per_aoe (that it counts itself: inferred).
            var struck = Enumerable.Range(0, _monsters.Count).Where(k => MonsterAlive(k) && InArea(k, at, shock.Skill.Radius, t))
                .OrderBy(k => k == shock.Monster ? -1 : Distance(MonsterCell(k, t), at)).Take(Math.Max(1, shock.Skill.Stat("grounding_shocks_maximum_targets_per_aoe"))).ToList();
            var sent = struck.SelectMany(k => shock.Skill.Hit(k, at, t)).ToList();
            NextPulse(shock, t);
            return sent;
        });
    }

    // ---- Bursting Plague ----

    private readonly Dictionary<int, (double Stored, uint Skill)> _plagueOn = [];

    /// <summary>The Plague the i-th monster has gained.</summary>
    public double PlagueOn(int i) { lock (_lock) return _plagueOn.GetValueOrDefault(i).Stored; }

    // "Poison from Supported Skills also adds {0}% of Damage per Second to Enemy as Plague, up to a maximum of {1}% of Enemy's maximum
    // Life": `dealt` is the poison's rate times the time it lasted.
    private void GainPlague(int i, uint skillId, double dealt)
    {
        var m = GemModifiers(skillId);
        double most = SpellMaximumLife(i) * m.Stat("support_bursting_plague_max_value_%_of_max_life") / 100.0;
        _plagueOn[i] = (Math.Min(most, _plagueOn.GetValueOrDefault(i).Stored + dealt * m.Stat("support_bursting_plague_store_%_poison_applied_magnitude_towards_burst") / 100.0), skillId);
    }

    // "This Skill is Triggered when an Enemy Dies with Plague on it"; "up to {0}% more Area of Effect at maximum Plague".
    private void PlagueBurstOnDeath(int i, double now)
    {
        if (!_plagueOn.Remove(i, out var plague) || plague.Stored < 1 || _gemTable.Triggered("PlagueBurstPlayer") is not { Effect.Sets: [var set, ..] } gem) return;
        var at = MonsterCell(i, now);
        int amount = (int)Math.Round(plague.Stored * set.Stats.GetValueOrDefault("plague_burst_%_stored_value_to_deal_as_physical_damage") / 100.0);
        double full = plague.Stored / Math.Max(1, SpellMaximumLife(i) * GemModifiers(plague.Skill).Stat("support_bursting_plague_max_value_%_of_max_life") / 100.0);
        double area = 1 + Math.Min(1, full) * set.Stats.GetValueOrDefault("plague_burst_area_+%_final_maximum") / 100.0;
        Schedule(now, t => Ready(plague.Skill, gem, at, t, stored: (Poe2DamageType.Physical, amount)) is { } burst && Take(burst, t)
            ? ShowTriggered(plague.Skill, gem, at).Concat(TriggeredArea(burst, at, t, area: area)) : []);
    }

    // ---- Glorious Carnage ----

    private void GloryOnKill(double now)
    {
        // Asked first: each kill of a pack would build every Glory skill's modifiers.
        if (_hitBy is not null || !_supports.Values.Any(sockets => sockets.Values.Any(s =>
            s.Gem.SupportData?.At(s.Level)?.Stats.ContainsKey("gain_X_glory_when_an_enemy_is_killed") == true))) return;
        foreach (var skill in GlorySkills())
        {
            if (GemModifiers(skill.Id).Stat("gain_X_glory_when_an_enemy_is_killed") is not (> 0 and var gain)) continue;
            var held = _glory.TryGetValue(skill.Effect, out var had) ? had : _glory[skill.Effect] = new();
            (held.Amount, held.At) = (Math.Min(GloryMaximum(skill.Required), held.Amount + gain * (100 + PassiveStatBag().GetValueOrDefault("glory_generation_+%")) / 100.0), now);
        }
    }
}
