using GameServer.Core.World;
using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private long _demonRemainder;
    private double _nextBreachHint;
    private double _shadeUntil, _stealthUntil;
    private int _shadeLife;
    private int _primalShots;
    private bool _lastRolling;
    private Cell? _previousStagPosition;
    private bool DemonActive(double now) => Existing("DemonFormPlayer") is { } s && now < s.Until;

    private int DemonLimit(AscendantGrant grant) => _ascendantModifiers.GetValueOrDefault("demon_form_has_no_max_stacks") > 0
        ? int.MaxValue : GrantValue(grant, "max_demon_form_stacks", 10);

    private void EndDemon(double now)
    {
        if (Grant("DemonFormPlayer") is not { } grant || !DemonActive(now)) return;
        var s = State(grant);
        s.Count = 0;
        s.Until = 0;
        _demonRemainder = 0;
        StartCooldown(GrantedCast(grant, Walk.Cell(now), now));
    }
    private void TickDemon(AscendantGrant grant, AscendantState s, double now, List<byte[]> sent)
    {
        int before = _playerLife;
        int limit = DemonLimit(grant);
        while (now >= s.Next && _playerLife > 1)
        {
            if (s.Count < limit) s.Count++;
            // The stat is flat life per minute. Keep sixtieths across ticks, even at the stack limit.
            _demonRemainder += (long)grant.Stat("demon_form_life_loss_per_minute_per_stack") * s.Count;
            int loss = (int)Math.Min(_playerLife - 1, _demonRemainder / 60);
            _demonRemainder %= 60;
            _playerLife -= loss;
            s.Next++;
        }
        if (_playerLife <= 1) EndDemon(now);
        if (before != _playerLife) sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
    }
    private int PactCost(uint skillId, out int fire)
    {
        fire = 0;
        if (Grant("PyromanticPactPlayer") is not { } grant || GemOf(skillId) is not { } g ||
            !g.Gem.Is("Spell") || g.Gem.Is("Channel") || g.Gem.Is("Triggered")) return 0;
        int scale = 2L * _playerMana > _maximumMana ? 2 : 1;
        fire = grant.Stat("pyromantic_pact_all_damage_%_to_gain_as_fire_to_grant_to_non_channelling_spells_per_100_current_mana")
            * (_playerMana / 100) * scale;
        return (int)Math.Min(int.MaxValue, (long)_maximumMana * scale *
            grant.Stat("pyromantic_pact_max_mana_permyriad_to_add_to_non_channelled_spell_mana_cost") / 10000);
    }
    private int Mote(int colour, string stat) =>
        Grant("VirtuousBarrierPlayer") is { } g && Existing("VirtuousBarrierPlayer") is { } s
            ? s.Stacks.GetValueOrDefault(colour) * g.Stat(stat) : 0;
    private IEnumerable<byte[]> RefreshMoteLife() => PassiveStatsMessages();
    private void OnAscendantDamage(double now, List<byte[]> sent)
    {
        if (Existing("VirtuousBarrierPlayer") is { } s)
        {
            int[] picks = [.. s.Stacks.Where(p => p.Value > 0).Select(p => p.Key)];
            if (picks.Length > 0)
            {
                int colour = picks[_random.Next(picks.Length)];
                s.Stacks[colour]--;
                if (colour == 0) sent.AddRange(RefreshMoteLife());
            }
        }
        if (Grant("IntoTheShadowsPlayer") is { } shadows && StartTriggered(shadows, now, sent))
            Shade(shadows, now, true);
        else if (Grant("ScapegoatPlayer") is { } scapegoat && now >= _shadeUntil)
            Shade(scapegoat, now, false);
    }
    // A short-lived decoy absorbs the next attacks. No unknown entity layout is sent.
    private void Shade(AscendantGrant grant, double now, bool stealth)
    {
        _shadeUntil = now + grant.Stat("base_secondary_skill_effect_duration", 4000) / 1000d;
        _shadeLife = grant.Stat("skill_shade_base_maximum_life", Part(grant, "CreateShadeScapegoatPlayer")?.Stats.GetValueOrDefault("skill_shade_base_maximum_life") ?? 0);
        if (stealth) _stealthUntil = now + grant.Stat("skill_stealth_grace_period_override_ms", 2000) / 1000d;
    }
    private void GainReservoir(double amount, bool remnant)
    {
        if (Grant("LeechBearerPlayer") is not { } g || amount <= 0) return;
        var state = State(g);
        int rate = g.Stat(remnant ? "leech_bearer_gains_%_of_base_physical_damage_to_deal_per_second_from_life_remnants_life_restored"
            : "leech_bearer_gains_%_of_base_physical_damage_to_deal_per_second_from_total_life_recovery_per_minute_from_leech");
        state.Fraction += amount * rate / 100;
        state.Count = (int)Math.Min(g.Stat("leech_bearer_maximum_stored_physical_damage"), state.Count + Math.Floor(state.Fraction));
        state.Fraction %= 1;
    }
    private int BreachFlameColour()
    {
        if (_ascendantModifiers.GetValueOrDefault("can_only_spawn_red_flame_of_chayula_remnants") > 0) return 0;
        if (_ascendantModifiers.GetValueOrDefault("can_only_spawn_blue_flame_of_chayula_remnants") > 0) return 1;
        if (_ascendantModifiers.GetValueOrDefault("can_only_spawn_purple_flame_of_chayula_remnants") > 0) return 2;
        return _random.Next(3);
    }
    private double RemnantMultiplier(AscendantGrant grant, string stat) =>
        Math.Max(0, 1 + (grant.Stat(stat) + _ascendantModifiers.GetValueOrDefault(stat)) / 100d);

    // Flames use the trial profile's server proximity pickup. Purple expires independently.
    private void TickBreach(AscendantGrant grant, AscendantState s, double now, List<byte[]> sent)
    {
        var player = Walk.Cell(now);
        if (Step(s, now, grant.Stat("breach_flame_spawn_rate_ms") / 1000d))
        {
            int radius = grant.Stat("breach_flame_spawn_radius");
            for (int j = 0; j < 8; j++)
            {
                double angle = 2 * Math.PI * _random.NextDouble();
                double dist = radius * _random.NextDouble();
                Cell pos = (player.X + (int)(Math.Cos(angle) * dist), player.Y + (int)(Math.Sin(angle) * dist));
                if (_playerWalkable?.Invoke(pos.X, pos.Y) == false) continue;
                s.Objects.Add((pos, now + grant.Stat("base_remnant_duration_ms") / 1000d, BreachFlameColour()));
                break;
            }
        }
        s.Objects.RemoveAll(o => o.Until <= now);
        double pickup = 10 * RemnantMultiplier(grant, "remnant_pickup_range_+%");
        for (int j = s.Objects.Count - 1; j >= 0; j--)
        {
            var flame = s.Objects[j];
            if (flame.Type == 3 || Distance(player, flame.At) > pickup) continue;
            s.Objects.RemoveAt(j);
            double effect = RemnantMultiplier(grant, "remnant_effect_+%");
            if (flame.Type == 0) sent.AddRange(Leech(InstanceCombatPoe2.LifePool, effect * _maximumLife * grant.Stat("breach_flame_life_leech_%") / 100d));
            else if (flame.Type == 1) sent.AddRange(Leech(InstanceCombatPoe2.ManaPool, effect * _maximumMana * grant.Stat("breach_flame_mana_leech_%") / 100d));
            else if (s.Objects.Count(o => o.Type == 3) < 10) s.Objects.Add((player, now + 8, 3));
        }
        if (now >= _nextBreachHint && s.Objects.FirstOrDefault(o => o.Type < 3) is { Until: > 0 } near)
        {
            _nextBreachHint = now + 10;
            sent.Add(InstanceShopPoe2.ChatLine($"Breach flame: {near.At.X - player.X}, {near.At.Y - player.Y} cells from here."));
        }
    }

    private void TickBoils(AscendantGrant g, AscendantState state, double now)
    {
        if (!Step(state, now, g.Stat("blood_boil_application_interval_ms") / 1000d)) return;
        foreach (int i in AscendantTargets(Walk.Cell(now), 60, now))
            state.Stacks[i] = Math.Min(10, state.Stacks.GetValueOrDefault(i) + 1);
    }

    private void ReleaseBoils(int i, double now)
    {
        if (Grant("BloodBoilPlayer") is not { } g || !State(g).Stacks.Remove(i, out int count)) return;
        var cell = MonsterCell(i, now);
        double radius = g.Stat("active_skill_base_area_of_effect_radius") *
            (1 + g.Stat("blood_boil_explosion_area_+%_final_per_boil") * count / 100d);
        double dps = _monsters[i].Object.Life * (double)g.Stat("blood_boil_%_health_as_corrupted_blood") / 100;
        Later(g, now + g.Stat("blood_boil_explosion_delay_ms") / 1000d, (time, _) =>
        {
            foreach (int other in AscendantTargets(cell, radius, time)) DamageOverTime(other, dps, 5, time);
        });
    }

    private void Sacrifice(AscendantGrant g, SkillCastPoe2 cast, AscendantState s, double now, List<byte[]> sent)
    {
        var corpse = PickCorpse(cast.Target, cast.AimCell, now);
        int[] eligible = [.. AvailableCorpses(now).Where(c => c.Index >= 0 &&
            _monsters[c.Index].Rolled?.Rarity == MonsterRarity.Rare).Select(c => c.Index)];
        if (corpse is { Index: >= 0 } && eligible.Contains(corpse.Index) && Distance(corpse.Cell, Walk.Cell(now)) <= 60)
        {
            var roll = _monsters[corpse.Index].Rolled!;
            if (!CopyRitualStats(roll.Stats, s, false)) return;
            sent.Add(UseCorpse(corpse));
        }
        else
        {
            int cost = (int)((long)_maximumLife * g.Stat("head_hunt_%_life_to_remove_on_self_stab") / 100);
            if (_playerLife <= cost || cast.Target.HasValue && cast.Target != PlayerId) return;
            // Self stab samples an actual rolled local rare, never a made-up bonus.
            var rolls = _monsters.Where(m => m.Rolled?.Rarity == MonsterRarity.Rare).Select(m => m.Rolled!).ToArray();
            if (rolls.Length == 0 || !rolls.OrderBy(_ => _random.Next()).Any(r => CopyRitualStats(r.Stats, s, true)))
            {
                sent.Add(InstanceShopPoe2.ChatLine("No compatible rare modifiers in this area."));
                return;
            }
            _playerLife -= cost;
            sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
        }
        s.Until = now + SecondsOf(g);
        sent.Add(InstanceShopPoe2.ChatLine($"Ritual sacrifice: {s.Stacks.Count} local modifiers for {SecondsOf(g)}s."));
    }
    private bool CopyRitualStats(IReadOnlyDictionary<string, int> stats, AscendantState s, bool one)
    {
        string[][] groups = [["damage_+%", "physical_damage_+%"], ["cast_speed_+%", "attack_and_cast_speed_+%"],
            ["physical_damage_reduction_rating_+%", "evasion_and_physical_damage_reduction_rating_+%"]];
        var source = groups.Select(list => list.Sum(key => stats.GetValueOrDefault(key))).ToArray();
        var available = Enumerable.Range(0, source.Length).Where(n => source[n] != 0).ToList();
        if (available.Count == 0) return false;
        if (one) available = [available[_random.Next(available.Count)]];
        s.Stacks.Clear();
        foreach (int n in available) s.Stacks[n] = source[n];
        return true;
    }
    private int RitualBonus(int index, double now) =>
        Existing("RitualSacrificePlayer") is { } s && s.Until > now ? s.Stacks.GetValueOrDefault(index) : 0;
}
