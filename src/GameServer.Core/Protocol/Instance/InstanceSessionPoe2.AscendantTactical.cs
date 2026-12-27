using GameServer.Core.World;
using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private static Poe2Gems.LevelSet? Part(AscendantGrant g, string id, int set = 0) =>
        g.Combat.AscendantParts?.GetValueOrDefault(id)?.Sets?.FirstOrDefault(x => x.Set == set);
    private int WeaponPart(AscendantGrant g, string child) => Part(g, child) is { } set
        ? WholeHit(CompanionWeaponDamage() * (1 + set.Multiplier / 10000d)) : 0;
    private int WeaponPulse(AscendantGrant g, int set = 0) =>
        WholeHit(CompanionWeaponDamage() * (1 + (g.Combat.Sets?.FirstOrDefault(s => s.Set == set)?.Multiplier ?? 0) / 10000d));

    private void CastTactical(AscendantGrant g, AscendantState s, SkillCastPoe2 cast, double now, List<byte[]> sent)
    {
        int radius = g.Stat("active_skill_base_area_of_effect_radius");
        Cell aim = cast.AimCell;
        switch (g.Gem.Effect.Id)
        {
            case "AssassinsMarkPlayer":
                s.Target = AscendantTargets(aim, 15, now).OrderBy(i => Distance(aim, MonsterCell(i, now))).FirstOrDefault(-1);
                s.Until = now + SecondsOf(g);
                break;
            case "BloodstalkerPlayer":
                int[] nearby = [.. AscendantTargets(Walk.Cell(now), radius, now)];
                if (nearby.Length == 0) break;
                s.Target = nearby[_random.Next(nearby.Length)];
                _stealthUntil = s.Until = now + SecondsOf(g);
                Shade(g, now, false);
                foreach (int i in nearby) if (i != s.Target) s.Timers[i] = s.Until;
                sent.Add(InstanceShopPoe2.ChatLine($"Prey: {_monsters[s.Target].Variety?.Name ?? _monsters[s.Target].VarietyId}"));
                break;
            case "DominatePlayer":
                Later(g, now + g.Stat("curse_delay_duration_ms") / 1000d, (t, _) =>
                {
                    foreach (int i in AscendantTargets(aim, radius, t))
                        if (_monsters[i].Level <= g.Stat("skill_curses_cannot_apply_to_targets_above_level"))
                            s.Timers[i] = t + SecondsOf(g);
                });
                break;
            case "MomentOfVulnerabilityPlayer":
                foreach (int i in AscendantTargets(cast.From, radius, now).ToArray())
                {
                    var bars = MonsterBars(i);
                    double threshold = .4 + (int)_monsters[i].Object.Rarity * .1;
                    bool primed = MonsterPrimedForStun(i) || bars.Freeze >= threshold || bars.Electrocute >= threshold;
                    int hit = Roll(cast.SpellDamage());
                    if (hit > 0) sent.AddRange(HitMonster(cast, i, hit, now, typedHit: DamagePoe2.Of(DamageType.Physical, hit)));
                    if (primed && s.Timers.GetValueOrDefault(i) <= now)
                    {
                        // Without an independent visage actor, an overlapping area hit can reach both.
                        s.Timers[i] = now + g.Stat("rip_from_time_immunity_duration_ms") / 1000d;
                        s.Objects.Add((MonsterCell(i, now), now + 3, i));
                    }
                }
                break;
            case "SupportingFirePlayer":
                s.Next = now + 10;
                var sheet = CurrentSheet();
                int range = (int)(15 * Math.Sqrt(1 + sheet.Dexterity / (100d * Math.Max(1, g.Stat("minion_1%_area_of_effect_+%_per_X_player_dexterity")))));
                double bonus = 1 + sheet.Strength / (100d * Math.Max(1, g.Stat("minion_1%_damage_+%_per_X_player_strength")));
                for (int j = 1; j <= 3; j++)
                    Later(g, now + .25 * j, (t, list) => Pulse(g, aim, range, DamageType.Physical, WholeHit(CompanionWeaponDamage() * bonus), t, list));
                break;
        }
    }
    private void TickTactical(AscendantGrant g, AscendantState s, double now, List<byte[]> sent)
    {
        switch (g.Gem.Effect.Id)
        {
            case "PrimalBountyPlayer":
                bool rolling = Rolling(now);
                if (!_lastRolling && rolling)
                {
                    _primalShots = GrantValue(g, "owl_feather_max_bonus_to_stack");
                    s.Until = now + g.Stat("owl_feather_buff_timer_ms") / 1000d;
                }
                _lastRolling = rolling;
                if (s.Until <= now) _primalShots = 0;
                break;
            case "HonourboundBladeEmpowermentPlayer":
                if (Step(s, now, 2) && AscendantTargets(Walk.Cell(now), 60, now).Any(i => _monsters[i].Object.Rarity >= MonsterRarity.Rare))
                    Valour(g, GrantValue(g, "gain_X_valour_every_2_seconds_while_rare_unique_monster_in_presence"));
                break;
            case "AssassinsMarkPlayer":
                int i = s.Target;
                if (i >= 0 && s.Until > now && MonsterAliveInWorld(i) &&
                    (MonsterHeavyStunned(i, now) || IsMonsterFrozen(i, now) || MonsterElectrocuted(i, now)))
                {
                    int stacks = g.Stat("apply_X_critical_weakness_when_your_marks_activate");
                    _weakness[i] = (now + 8, stacks);
                    sent.AddRange(ApplyBuff(MonsterId(i), "critical_weakness", 8, now, g.Id, values: [stacks * 100]));
                    s.Target = -1;
                }
                break;
            case "MomentOfVulnerabilityPlayer":
            case "AmazonTriggerElementalSurgePlayer":
                s.Objects.RemoveAll(o => o.Until <= now);
                break;
            case "ApocalypsePlayer" when s.Until > now && s.Next <= now:
                s.Next = now + g.Stat("unleash_the_elements_base_trigger_frequency_ms") / 1000d;
                int[] targets = [.. AscendantTargets(Walk.Cell(now), g.Stat("active_skill_base_area_of_effect_radius"), now)];
                if (targets.Length != 0) Apocalypse(g, MonsterCell(targets[_random.Next(targets.Length)], now), now, sent);
                break;
            case "ArchonOfChayulaPlayer" when s.Until > now && s.Next <= now:
                s.Next = now + g.Stat("archon_of_chayula_spawn_chaos_tornado_interval_ms") / 1000d;
                Cell centre = Walk.Cell(now);
                for (int n = 0; n < 8; n++)
                    Later(g, now + n + .01, (t, list) =>
                    {
                        int target = AscendantTargets(centre, 40, t).OrderBy(i => Distance(centre, MonsterCell(i, t))).FirstOrDefault(-1);
                        if (target < 0) return;
                        centre = MonsterCell(target, t);
                        Pulse(g, centre, 28, DamageType.Chaos, WeaponPart(g, "ArchonOfChayulaTornadoPlayer"), t, list);
                    });
                break;
        }
    }
    private void Apocalypse(AscendantGrant g, Cell cell, double now, List<byte[]> sent)
    {
        switch (_random.Next(3))
        {
            case 0:
                if (Part(g, "ApocalypseColdPlayer") is { } cold)
                    Pulse(g, cell, 32, DamageType.Cold, Roll(cold.Damage.GetValueOrDefault("cold")), now, sent, max: 9);
                break;
            case 1:
                if (Part(g, "ApocalypseFirePlayer") is { } fire)
                    Later(g, now + 2, (t, list) => Pulse(g, cell, 16, DamageType.Fire, Roll(fire.Damage.GetValueOrDefault("fire")), t, list));
                break;
            case 2:
                for (int j = 0; j <= 3; j++)
                    if (Part(g, "ApocalypseLightningPlayer", j == 3 ? 1 : 0) is { } lightning)
                        Later(g, now + j + .01, (t, list) => Pulse(g, cell, 20, DamageType.Lightning, Roll(lightning.Damage.GetValueOrDefault("lightning")), t, list));
                break;
        }
    }
    private double MarkStun(int monster, double now) =>
        Existing("AssassinsMarkPlayer") is { } s && s.Target == monster && s.Until > now &&
        Grant("AssassinsMarkPlayer") is { } g ? 1 + g.Stat("skill_buff_grants_enemy_immobilisation_buildup_+%") / 100d : 1;

    private IEnumerable<byte[]> AdvancedKill(int i, double now)
    {
        ReleaseBoils(i, now);
        var sent = new List<byte[]>();
        var at = MonsterCell(i, now);
        if (Grant("BloodstalkerPlayer") is { } hunter && State(hunter) is { } h && h.Target == i && now < h.Until)
        {
            h.Target = -1;
            _stealthUntil = 0;
            sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * hunter.Stat("bloodstalker_%_maximum_life_recovered_on_marked_kill") / 100d));
            var chain = h.Timers.Where(p => p.Value > now).Select(p => p.Key).ToHashSet();
            h.Timers.Clear();
            Later(hunter, now + .05, (time, list) =>
            {
                foreach (int j in AscendantTargets(at, hunter.Stat("active_skill_unscalable_area_of_effect_radius"), time).Where(chain.Contains).ToArray())
                    list.AddRange(HitMonster(GrantedCast(hunter, at, time), j, WeaponPart(hunter, "BloodstalkerProjectilePlayer"), time));
            });
        }
        if (Grant("DominatePlayer") is { } dominate && State(dominate).Timers.Remove(i, out var expiry) && expiry > now &&
            _monsters[i] is { Object.Rarity: MonsterRarity.Normal } enemy && MonsterObjectPoe2.CanSerialize(enemy.Object.Components))
            Later(dominate, now + .05, (t, list) =>
            {
                if (!UsableMonsterCorpse(i) || AvailableCorpses(t).FirstOrDefault(c => c.Index == i) is not { } corpse) return;
                list.Add(UseCorpse(corpse));
                list.AddRange(SpawnMinion(enemy, at, dominate.Stat("base_secondary_skill_effect_duration") / 1000d, dominate.Id, 0, t,
                    m => m.DamageMore *= dominate.Stat("base_dominate_minion_damage_%_to_apply") / 100d));
            });
        return sent;
    }
}
