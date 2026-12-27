using GameServer.Core.World;
using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private void AddFury()
    {
        if (Grant("UnboundAvatarPlayer") is not { } g) return;
        var s = State(g);
        if (s.Until <= observationTime) s.Count = Math.Min(g.Stat("ailment_bearer_required_stacks_to_use"), s.Count + 1);
    }
    private void Valour(AscendantGrant g, int amount)
    {
        var s = State(g);
        s.Count = Math.Min(50, s.Count + amount);
        if (s.Count == 50) s.Target = 1;
    }
    private void GainSurges(ChargeTypePoe2 type, int taken, double now)
    {
        if (Grant("AmazonTriggerElementalSurgePlayer") is not { } g) return;
        var s = State(g);
        int slot = type switch { ChargeTypePoe2.Frenzy => 0, ChargeTypePoe2.Endurance => 1, _ => 2 };
        s.Objects.RemoveAll(o => o.Until <= now);
        while (taken-- > 0 && s.Objects.Count(o => o.Type == slot) < g.Stat("maximum_number_of_instilling_stacks"))
            s.Objects.Add((default, now + SecondsOf(g), slot));
    }

    private SkillCastPoe2 PrepareAscendantCast(SkillCastPoe2 cast, double now)
    {
        if (IsGrantedCast(cast.SkillId)) return cast;
        PactCost(cast.SkillId, out int fire);
        int speed = RitualBonus(1, now);
        int cold = 0;
        if (cast.Is("Spell") && DemonActive(now) && Grant("DemonFormPlayer") is { } demon)
            speed += demon.Stat("demon_form_grants_cast_speed_+%");
        if (_primalShots > 0 && cast.Is("Projectile") && Grant("PrimalBountyPlayer") is { } feather)
        {
            cold = feather.Stat("multishot_empowered_damage_%_to_gain_as_cold");
            cast = cast with { ExtraProjectiles = cast.ExtraProjectiles + 1 };
        }
        if (Grant("AlignFatePlayer") is { } fate && State(fate).Target == cast.SkillId)
            cast = cast with { DamageMore = cast.DamageMore * (1 + fate.Stat("spellflux_spell_damage_+%_final_if_matching_flux_cast") / 100d) };
        return cast with { AscendantFire = fire, AscendantCold = cold, Seconds = cast.Seconds / Math.Max(.1, 1 + speed / 100d) };
    }
    private void OnAdvancedUse(SkillCastPoe2 cast, double now, List<byte[]> sent)
    {
        if (IsGrantedCast(cast.SkillId) || cast.AscendantEcho) return;
        if (DemonActive(now) && !cast.Is("Spell")) EndDemon(now);
        if (Existing("AlignFatePlayer") is { } fate && fate.Target == cast.SkillId) fate.Target = -1;
        if (cast.Is("Projectile") && _primalShots > 0) _primalShots--;
        if (cast.Is("Attack") && cast.Is("Projectile") && !cast.Is("Melee"))
        {
            if (Grant("MetaMirageDeadeyePlayer") is { } mirage) Mirage(mirage, cast, now);
            if (Grant("AmazonTriggerElementalSurgePlayer") is { } g)
            {
                var s = State(g);
                s.Objects.RemoveAll(o => o.Until <= now);
                foreach (int slot in s.Objects.Select(o => o.Type).Distinct().ToArray())
                {
                    s.Objects.RemoveAt(s.Objects.FindIndex(o => o.Type == slot));
                    var type = slot switch { 0 => DamageType.Cold, 1 => DamageType.Fire, _ => DamageType.Lightning };
                    Later(g, now + cast.Seconds + .1, (t, list) => Pulse(g, cast.AimCell,
                        g.Stat("active_skill_base_area_of_effect_radius"), type, WeaponPulse(g, slot), t, list));
                }
            }
        }
        if ((cast.Is("Strike") || cast.Is("MeleeSingleTarget")) && Grant("HonourboundBladeEmpowermentPlayer") is { } blade)
        {
            var s = State(blade);
            int cost = blade.Stat("honourbound_blade_consumes_X_valour_per_attack");
            if (s.Target != 1 || s.Count < cost) return;
            s.Count -= cost;
            if (s.Count < cost) s.Target = -1;
            Later(blade, now + cast.Seconds, (t, list) => Pulse(blade, cast.AimCell, 22, DamageType.Physical,
                WeaponPart(blade, "HonourboundBladeShockwavePlayer"), t, list));
        }
    }

    private void ScaleAdvancedHit(SkillCastPoe2 cast, int monster, double now, ref int damage, ref DamagePoe2? typed)
    {
        if (damage <= 0) return;
        double scale = 1 + RitualBonus(0, now) / 100d;
        double elemental = 1, dark = 1, chaos = 1, added = 0;
        if (cast.Is("Spell") && DemonActive(now) && Grant("DemonFormPlayer") is { } demon)
            scale *= 1 + State(demon).Count * demon.Stat("demon_form_spell_damage_+%_final_per_stack") / 100d;
        if (Grant("UnboundAvatarPlayer") is { } avatar && State(avatar).Until > now)
            elemental += avatar.Stat("ailment_bearer_elemental_damage_+%_final") / 100d;
        if (Grant("ArchonOfChayulaPlayer") is { } archon && State(archon).Until > now)
            dark += archon.Stat("archon_of_chayula_physical_and_chaos_damage_+%_final") / 100d;
        if (Grant("BloodBoilPlayer") is { } boil && State(boil).Stacks.ContainsKey(monster))
            scale *= 1 + GrantValue(boil, "ascendancy_ritualist_damage_+%_final_vs_enemies_affected_by_blood_boil") / 100d;
        if (Grant("DominatePlayer") is { } dominate && State(dominate).Timers.GetValueOrDefault(monster) > now)
            chaos -= dominate.Stat("base_skill_buff_chaos_damage_resistance_%_to_apply") / 100d;
        if (Grant("MomentOfVulnerabilityPlayer") is { } rip && cast.Is("Area") &&
            State(rip).Objects.Any(o => o.Type == monster && o.Until > now && Distance(o.At, MonsterCell(monster, now)) <= 10))
            scale *= 1 + rip.Stat("time_rip_damage_share_%") / 100d;
        if (Grant("IntoTheBreachPlayer") is { } breach)
            added = State(breach).Objects.Count(o => o.Type == 3 && o.Until > now) *
                breach.Stat("breach_flame_chaos_addition_%") * RemnantMultiplier(breach, "remnant_effect_+%") / 100d;
        if (scale == 1 && elemental == 1 && dark == 1 && chaos == 1 && added == 0 && cast.AscendantCold == 0 && cast.AscendantFire == 0) return;
        var parts = typed is { Total: > 0 } hit ? hit : DamagePoe2.Of(MainType(cast), damage);
        double factor = scale * damage / parts.Total;
        typed = DamagePoe2.From(t => factor * (parts[t] + parts.Total * (t switch
        {
            DamageType.Fire => cast.AscendantFire / 100d, DamageType.Cold => cast.AscendantCold / 100d,
            DamageType.Chaos => added, _ => 0
        })) * (t == DamageType.Chaos ? chaos * dark : t == DamageType.Physical ? dark : elemental));
        damage = WholeHit(typed.Value.Total);
    }

    private void TickBells(AscendantGrant g, AscendantState s, double now)
    {
        var at = Walk.Cell(now);
        s.Objects.RemoveAll(o => o.Until <= now || Distance(at, o.At) > g.Stat("bell_distance_limit_for_recall"));
        if (Step(s, now, g.Stat("base_cooldown_modifiable_repeat_interval_ms") / 1000d) && s.Objects.Count < g.Stat("spectral_bells_maximum_active_bells"))
            s.Objects.Add((at, now + g.Stat("base_secondary_skill_effect_duration") / 1000d, 0));
    }
    private void TickWisp(AscendantGrant g, AscendantState s, double now)
    {
        Cell at = Walk.Cell(now);
        if (_previousStagPosition is { } old) s.Fraction += Math.Min(50, Distance(old, at));
        _previousStagPosition = at;
        int step = 10 * GrantValue(g, "vivid_stag_metres_travled_per_wisp_gain");
        if (step <= 0) return;
        s.Count = Math.Min(GrantValue(g, "vivid_stag_maximum_stag_wisps_allowed"), s.Count + (int)(s.Fraction / step));
        s.Fraction %= step;
    }
    private void OnAdvancedHit(SkillCastPoe2 cast, int i, int damage, DamagePoe2 taken, double now, bool critical, List<byte[]> sent)
    {
        Cell at = MonsterCell(i, now);
        bool attack = cast.Is("Attack") || cast.Weapon is not null;
        if (taken.Total <= 0) taken = DamagePoe2.Of(MainType(cast), damage);
        void Build(string effect, string stat)
        {
            if (Grant(effect) is not { } g || State(g).Until > now) return;
            var s = State(g);
            s.Count = Math.Min(g.Stat("active_skill_requires_X_glory"), s.Count + Poe2SkillKinds.Power(_monsters[i].Object.Rarity) * g.Stat(stat) / 100);
        }
        if (taken.Cold + taken.Fire + taken.Lightning > 0) Build("ApocalypsePlayer", "active_skill_generates_mp_%_glory_per_elemental_hit");
        if (taken.Chaos > 0) Build("ArchonOfChayulaPlayer", "active_skill_generates_mp_%_glory_per_chaos_hit");
        if (Grant("ArchonOfChayulaPlayer") is { } archon && State(archon).Until > now && Roll(archon.Stat("archon_of_chayula_withered_on_hit_for_4_seconds_%_chance")))
            ApplyWither(i, now, 4);
        if (attack && Grant("HeraldOfChayulaPlayer") is { } herald)
        {
            var h = State(herald);
            if (_monsterLife[i] > 0)
            {
                h.Stacks[i] = h.Stacks.GetValueOrDefault(i) + damage;
                h.Timers[i] = now + 4;
                DamageOverTime(i, damage * .1, 4, now);
            }
            else if (h.Timers.GetValueOrDefault(i) > now && h.Stacks.Remove(i, out int stored))
            {
                var child = GrantedCast(herald, at, now);
                Pulse(herald, at, child.Stat("active_skill_base_area_of_effect_radius", 1), DamageType.Chaos,
                    stored * child.Stat("skill_deal_X_chaos_damage_per_decay_consumed", 1), now, sent, i);
            }
        }
        if (Grant("HollowFocusPlayer") is { } focus && State(focus) is { } bells &&
            bells.Objects.FindIndex(o => o.Until > now && Distance(at, o.At) <= focus.Stat("active_skill_base_secondary_area_of_effect_radius")) is >= 0 and var index)
        {
            var bell = bells.Objects[index];
            bells.Objects.RemoveAt(index);
            Pulse(focus, bell.At, GrantedCast(focus, at, now).Stat("active_skill_base_area_of_effect_radius", 1),
                DamageType.Physical, WeaponPulse(focus, 1), now, sent);
        }
        if (critical && Grant("HollowResonancePlayer") is { } res && StartTriggered(res, now, sent))
            Pulse(res, at, res.Stat("active_skill_base_area_of_effect_radius"), DamageType.Physical, WeaponPulse(res), now, sent);
        if (attack && critical && Grant("ElementalExpressionTriggeredPlayer") is { } expr && StartTriggered(expr, now, sent))
        {
            var sheet = CurrentSheet();
            int pick = _random.Next(Math.Max(1, sheet.Strength + sheet.Dexterity + sheet.Intelligence));
            int slot = pick < sheet.Strength ? 1 : pick < sheet.Strength + sheet.Dexterity ? 2 : 3;
            var child = GrantedCast(expr, at, now);
            Pulse(expr, at, slot == 1 ? child.Stat("active_skill_base_area_of_effect_radius", 1) : 60,
                slot == 1 ? DamageType.Fire : slot == 2 ? DamageType.Cold : DamageType.Lightning,
                WeaponPulse(expr, slot), now, sent, max: slot == 1 ? int.MaxValue :
                slot == 2 ? child.Stat("base_number_of_projectiles", 2) : 1 + child.Stat("number_of_chains", 3));
        }
        if (attack && Grant("VividStampedePlayer") is { } stag && State(stag) is { Count: > 0 } wisps)
        {
            wisps.Count--;
            for (int j = 1; j <= stag.Stat("vivid_stag_cascade_number_of_damaging_areas"); j++)
            {
                int stride = j * stag.Stat("vivid_stag_spacing");
                Cell land = (cast.From.X + (int)(cast.Direction.X * stride), cast.From.Y + (int)(cast.Direction.Y * stride));
                Later(stag, now + j * .15, (t, list) => Pulse(stag, land, stag.Stat("active_skill_base_area_of_effect_radius"),
                    DamageType.Lightning, WeaponPulse(stag), t, list));
            }
        }
        if (cast.Is("Hazard") && Grant("ReleaseDartsPlayer") is { } darts && StartTriggered(darts, now, sent))
            foreach (int j in AscendantTargets(at, 50, now).Where(j => Math.Min(Math.Abs(MonsterCell(j, now).X - at.X),
                Math.Abs(MonsterCell(j, now).Y - at.Y)) <= 4).Take(darts.Stat("base_number_of_projectiles")).ToArray())
            {
                int raw = WeaponPulse(darts);
                sent.AddRange(HitMonster(GrantedCast(darts, at, now), j, raw, now));
                if (!MonsterAliveInWorld(j)) continue;
                _riftHinder[j] = now + 4;
                sent.AddRange(AddPoison(_ => 0, _ => false, GemModifiers(darts.Id), j, raw, null, now));
            }
        if (attack && (cast.Is("Melee") || cast.Weapon is { Projectile: false }) && Grant("MetaCastFireSpellOnHitPlayer") is { } meta)
            FireEnergy(meta, i, damage, now, sent);
    }
}
