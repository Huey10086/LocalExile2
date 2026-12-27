using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private sealed class ReadyHit
    {
        public ReadyState? Weapon, Moon, Bolt, Arrows, Mantra, Bloom;
        public int Echoes;
        public bool Triggered;
        public HashSet<int>? Fragments;
    }

    private ReadyHit? ReadiedAttack(Poe2Gems.Gem gem, GrantedSkillPoe2? granted, SkillModifiers m, double now)
    {
        if (_readied.Count == 0 || granted is null) return null;
        int hand = AttackPoe2.WieldableOf(granted);
        var result = new ReadyHit();
        if (gem.Is("Shapeshift") || gem.Is("Wolf") || gem.Is("Bear")) _readyBear = gem.Is("Bear");
        else if (hand != 26) _readyBear = false;
        if (hand == 16)
        {
            result.Weapon = Readied(StaffBuff, now);
            if (Readied(MantraBuff, now) is { } mantra)
            {
                GainElement(m, DamageType.Chaos, mantra.Cast.Stat("mantra_of_destruction_grant_all_damage_%_to_gain_as_chaos_with_attacks"));
                result.Mantra = mantra;
                mantra.Count--;
            }
        }
        if (hand is 3 or 8)
        {
            if (Readied(SwordBuff, now) is { } sword)
            {
                result.Weapon = sword;
                m.WindStacks += sword.Cast.Stat("apply_x_wind_blade_stacks_on_hit");
            }
            if ((gem.Is("Strike") || gem.Is("MeleeSingleTarget")) && Readied(EchoBuff, now) is { } echo)
            {
                result.Echoes = echo.Count;
                echo.Count = 0;
            }
        }
        if ((hand == Poe2Items.BowWieldable || hand == 17 && gem.Is("Projectile")) && !gem.Is("Sustained") && !gem.Is("Channel")
            && !gem.Is("CannotRepeat") && Readied(ArrowsBuff, now) is { } ice)
        {
            result.Arrows = ice;
            ice.Count--;
        }
        if (Readied(RoarBuff, now) is { } roar)
        {
            m.ChargedBreak += roar.Cast.Stat("warcry_grant_break_X_armour_on_hit");
            roar.Count--;
        }
        if (Readied(MoonBuff, now) is { } moon)
        {
            GainElement(m, DamageType.Cold, moon.Cast.Stat("wolf_lunar_blessing_all_damage_%_to_gain_as_cold_damage"));
            if (gem.Is("Wolf")) result.Moon = moon;
        }
        if (Readied(FlameBuff, now) is { } flame)
            GainElement(m, DamageType.Chaos, flame.Count * flame.Cast.Stat("mantra_of_destruction_purple_flame_all_damage_%_gained_as_chaos"));
        if (_readyBear && Readied(MeteorBuff, now) is { } meteor)
            GainElement(m, DamageType.Fire, meteor.Cast.Stat("walking_calamity_non_skill_base_all_damage_%_to_gain_as_fire"));
        if (gem.Is("Projectile") && InBloom(now) is not null) result.Bloom = Readied(BloomBuff, now);
        result.Bolt = Readied(BoltBuff, now);
        return result;
    }

    private DamagePoe2 WithFlat(DamagePoe2 basis, ReadyHit ready)
    {
        double physical = basis.Physical, lightning = basis.Lightning;
        if (ready.Weapon is { } weapon)
        {
            var cast = weapon.Cast;
            if (cast.Key == StaffBuff)
                lightning += weapon.Count * Roll((cast.Stat("charged_staff_attack_minimum_added_lightning_damage_per_stack"),
                    cast.Stat("charged_staff_attack_maximum_added_lightning_damage_per_stack")));
            else
                physical += weapon.Count * Roll((cast.Stat("skill_charged_sword_buff_minimum_physical_damage"),
                    cast.Stat("skill_charged_sword_buff_maximum_physical_damage")));
        }
        if (ready.Bolt is { } bolt)
            lightning += Roll((bolt.Cast.Stat("skill_buff_minimum_added_attack_lightning_damage_to_grant"),
                bolt.Cast.Stat("skill_buff_maximum_added_attack_lightning_damage_to_grant")));
        return basis with { Physical = physical, Lightning = lightning };
    }

    private IEnumerable<byte[]> ReadiedHit(AttackUse use, ReadyHit ready, int i, bool melee, double now)
    {
        if (ready.Mantra?.Cast is { } mantra && _monsterLife[i] <= 0)
            _readied[FlameBuff] = new(mantra, now + mantra.Stat("base_secondary_skill_effect_duration") / 1000d,
                1 + ReadiedUses(FlameBuff, now));
        var at = MonsterCell(i, now);
        if (ready.Arrows?.Cast.Combat?.ActivePart?.Combat is { Hits: [var fragment, ..] } ice
            && (ready.Fragments ??= []).Add(i))
        {
            Schedule(now + ice.Stat("base_skill_detonation_time") / 1000d, t =>
                NearbyBolts(use, at, fragment, fragment.Projectiles, AreaCells(fragment.Radius), DamageType.Cold, t));
        }
        if (ready.Bloom?.Cast.Combat?.ActivePart?.Combat is { Hits: [var burst, ..] } bloom
            && Roll(ready.Bloom.Cast.Stat("toxic_domain_pustule_chance_%")))
            Schedule(now + bloom.Stat("base_skill_detonation_time") / 1000d, t => Pustule(use, at, burst, bloom, t));
        if (melee && ready.Moon?.Cast.Combat?.ActivePart?.Combat is { Hits: [var beam, ..] } moon)
        {
            double delay = moon.Stat("wolf_lunar_blessing_beam_attack_delay_ms") / 1000d;
            double interval = moon.Stat("wolf_lunar_blessing_beam_attack_delay_between_beams_ms") / 1000d;
            int extra = moon.Stat("wolf_lunar_blessing_beam_attack_extra_beams_to_trigger");
            Schedule(now + delay, t => SecondaryArea(at, beam.Radius, Roll(AttacksPoe2.Damage(use.Weapon, beam)), DamageType.Cold, t));
            HashSet<int> struck = [i];
            for (int n = 1; n <= extra; n++)
            {
                int? other = SpellNearest(at, AreaCells(moon.Stat("active_skill_base_secondary_area_of_effect_radius")), struck, now, true);
                if (other is not int j) break;
                struck.Add(j);
                var where = MonsterCell(j, now);
                Schedule(now + delay + n * interval, t => SecondaryArea(where, beam.Radius,
                    Roll(AttacksPoe2.Damage(use.Weapon, beam)), DamageType.Cold, t));
            }
        }
        if (melee && ready.Bolt?.Cast.Combat?.ActivePart?.Combat is { Hits: [var bolt, ..] })
            Schedule(now, t => NearbyBolts(use, at, bolt, 1 + bolt.Chains, AttacksPoe2.ChainCells, DamageType.Lightning, t, true));
        if (ready.Triggered) return [];
        ready.Triggered = true;
        if (ready.Weapon?.Cast.Combat?.ActivePart?.Combat is { Hits: [var wave, ..] } child)
        {
            var start = Walk.Cell(now);
            Schedule(now, t => ReadyWave(use, child, wave, start, at, t));
        }
        if (ready.Echoes > 0 && use.Combat?.Hits is [var strike, ..])
            Schedule(now, t => NearbyBolts(use, at, strike, ready.Echoes, use.Weapon.Range, DamageType.Physical, t, except: i));
        return [];
    }

    private IEnumerable<byte[]> ReadyWave(AttackUse use, Poe2Gems.Combat wave, Poe2Gems.Hit hit,
        (int X, int Y) from, (int X, int Y) target, double now)
    {
        double cosine = Math.Cos(wave.Stat("charged_staff_cone_angle") * Math.PI / 360);
        double distance = Distance(from, target), width = AreaCells(wave.Stat("charged_staff_bonus_width"));
        foreach (int i in MonstersInRadius(from, AreaCells(hit.Radius), now))
        {
            var where = MonsterCell(i, now);
            double dot = (where.X - from.X) * (target.X - from.X) + (where.Y - from.Y) * (target.Y - from.Y);
            if (dot < distance * Math.Max(0, Distance(from, where) * cosine - width) || !ShotLineClear(from, where)) continue;
            int damage = Roll(AttacksPoe2.Damage(use.Weapon, hit));
            int lightning = WholeHit(damage * wave.Stat("active_skill_base_physical_damage_%_to_convert_to_lightning") / 100d);
            foreach (var msg in Secondary(i, damage - lightning, DamageType.Physical, now)) yield return msg;
            foreach (var msg in Secondary(i, lightning, DamageType.Lightning, now)) yield return msg;
        }
    }

    private IEnumerable<byte[]> NearbyBolts(AttackUse use, (int X, int Y) at, Poe2Gems.Hit hit, int count,
        double radius, DamageType type, double now, bool chain = false, int except = -1)
    {
        HashSet<int> struck = [except];
        for (int n = 0; n < count; n++)
        {
            if (SpellNearest(at, radius, struck, now, true) is not int target) yield break;
            struck.Add(target);
            if (chain) at = MonsterCell(target, now);
            foreach (var msg in Secondary(target, Roll(AttacksPoe2.Damage(use.Weapon, hit)), type, now)) yield return msg;
        }
    }

    private IEnumerable<byte[]> Pustule(AttackUse use, (int X, int Y) at, Poe2Gems.Hit hit, Poe2Gems.Combat bloom, double now)
    {
        foreach (int i in MonstersInRadius(at, AreaCells(hit.Radius), now))
        {
            if (!MonsterAliveInWorld(i) || !ShotLineClear(at, MonsterCell(i, now))) continue;
            int damage = Roll(AttacksPoe2.Damage(use.Weapon, hit));
            foreach (var msg in Secondary(i, damage, DamageType.Physical, now)) yield return msg;
            if (MonsterAliveInWorld(i))
                foreach (var msg in ApplyPoisonAndBleeding(n => bloom.Stat(n), _ => false, new(), i, damage, 0, true, now, false))
                    yield return msg;
        }
    }

    private void DropMeteor(ReadyState state, double now, List<byte[]> sent)
    {
        var cast = state.Cast;
        if (cast.Weapon == null || cast.Combat?.ActivePart?.Combat is not { Hits: [var hit, ..] } meteor) return;
        var from = Walk.Cell(now);
        var eligible = MonstersInRadius(from, cast.RadiusCells(), now)
            .Where(i => MonsterAliveInWorld(i) && ShotLineClear(from, MonsterCell(i, now))).ToArray();
        int excess = Math.Max(0, eligible.Length - cast.Stat("walking_calamity_ignore_first_x_enemies_for_frequency_increase"));
        int speed = Math.Min(cast.Stat("walking_calamity_meteor_frequency_+%_cap"),
            excess * cast.Stat("walking_calamity_meteor_frequency_+%_per_enemy_in_walking_calamity_radius"));
        state.MeteorAt = now + cast.Stat("walking_calamity_spawn_meteor_every_ms") / (1000d + 10 * speed);
        if (eligible.Length == 0) return;
        int large = cast.Stat("walking_calamity_large_meteor_every");
        if (large > 0 && ++state.Meteors % large == 0 && meteor.Sets is [_, var big, ..])
            hit = hit with { Multiplier = big.Multiplier };
        var location = MonsterCell(eligible[_random.Next(eligible.Length)], now);
        sent.AddRange(SecondaryArea(location, hit.Radius, Roll(AttacksPoe2.Damage(cast.Weapon, hit)), DamageType.Fire, now));
    }
}
