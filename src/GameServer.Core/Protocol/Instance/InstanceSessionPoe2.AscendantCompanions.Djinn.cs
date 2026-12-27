using GameServer.Core.World;
using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // 1.0.1 monster-skills.json: command_minion_skill_index_offset selects an
    // actual GrantedEffectsPerLevel record on the actor, including every extra set.
    private sealed record DjinnOrder(string Owner, int Offset, uint Level, uint Set, uint[] Extra, double Cast, int Cooldown);
    private static readonly Dictionary<string, DjinnOrder> DjinnCommands = new()
    {
        ["CommandWaterDjinnGroundBurstPlayer"] = new(WaterSpirit, 1, 41467, 49341, [], 1.2, 5),
        ["CommandWaterDjinnESRechargePlayer"] = new(WaterSpirit, 2, 41473, 49349, [], 2.1, 12),
        ["CommandWaterDjinnOasisPlayer"] = new(WaterSpirit, 3, 41469, 49343, [], 1.8, 8),
        ["CommandSandDjinnExplosiveTeleportPlayer"] = new(SandSpirit, 1, 41475, 49352, [49353], .8, 5),
        ["CommandSandDjinnHandSlamPlayer"] = new(SandSpirit, 2, 41476, 49354, [], .5, 12),
        ["CommandFireDjinnFireRunesPlayer"] = new(FireSpirit, 1, 41520, 49397, [49398, 49400], 1, 8),
        ["CommandFireDjinnMeteorPlayer"] = new(FireSpirit, 2, 41521, 49401, [49402], 2.3, 12),
        ["CommandFireDjinnMassFusillade"] = new(FireSpirit, 3, 41522, 49403, [49404], 2.3, 7)
    };

    private static Poe2Monster WithCommands(Poe2Monster t, string effect)
    {
        if (effect is not (WaterSpirit or FireSpirit or SandSpirit) || t.Object.Skills is not [var primary, ..]) return t;
        var skills = new List<GrantedSkillPoe2> { primary };
        foreach (var order in DjinnCommands.Values.Where(c => c.Owner == effect).OrderBy(c => c.Offset))
            skills.Add(new(ActorSkillsPoe2.FirstSkillId + (uint)order.Offset, order.Level, order.Set,
                AdditionalStatSetRows: order.Extra));
        return t with { Object = t.Object with { Skills = skills } };
    }

    private Cell _bubble, _oasis;
    private double _waveUntil;
    private int DjinnManaBonus(double now) => now < _waveUntil ? Grant(WaterSpirit)?.Stat("water_djinn_mana_wave_mana_regeneration_rate_+%") ?? 0 : 0;
    private double _bubbleUntil, _oasisUntil, _wellUntil, _flaskAt;
    private (Cell Position, double Until)? _sandEcho;
    private readonly List<(Cell Position, double Until)> _runes = [];

    private bool StillCommands(Minion actor, AscendantGrant grant) => _playerLife > 0 && LeavingTo is null &&
        _ascendantGrants.TryGetValue(grant.Id, out var active) && ReferenceEquals(active, grant) &&
        actor.Life > 0 && FindMinion(actor.Id) == actor;

    private int ClosestCompanionTarget(Cell at, double range, double now) =>
        Enumerable.Range(0, _monsters.Count).Where(i => MonsterAliveInWorld(i) && !BossUntargetable(i, now) &&
            Distance(at, MonsterCell(i, now)) <= range && ShotLineClear(at, MonsterCell(i, now)))
            .OrderBy(i => Distance(at, MonsterCell(i, now))).FirstOrDefault(-1);

    // Local damage approximation uses the minion's actual level roll with the base
    // spell effectiveness in monster-skills.json, never the player's weapon or supports.
    private IEnumerable<byte[]> DjinnBlast(Minion actor, Cell cell, double radius, double scale, double now, bool freeze = false)
    {
        if (actor.Monster.Attack is not { } attack) yield break;
        for (int i = 0; i < _monsters.Count; ++i)
        {
            if (!MonsterAliveInWorld(i) || BossUntargetable(i, now) || Distance(cell, MonsterCell(i, now)) > radius ||
                !ShotLineClear(cell, MonsterCell(i, now))) continue;
            int damage = (int)Math.Round(_random.Next(attack.MinimumDamage, attack.MaximumDamage + 1) * scale);
            foreach (var msg in MinionDamagesMonster(actor, i, damage, now)) yield return msg;
            if (freeze && MonsterAlive(i) && !_bosses.ContainsKey(i))
                _timeStops[i] = Math.Max(_timeStops.GetValueOrDefault(i), now + 1);
        }
    }

    private IEnumerable<byte[]> CastCompanion(AscendantGrant grant, SkillCastPoe2 cast, double now)
    {
        if (!CanUseCompanion(grant, now)) yield break;
        if (grant.Gem.Effect.Id == SwapKeeper)
        {
            foreach (var msg in SwapWithKeeper(grant, cast, now)) yield return msg;
            yield break;
        }
        if (grant.Gem.Effect.Id == Chariot)
        {
            foreach (var msg in StartChariot(grant, cast, now)) yield return msg;
            yield break;
        }
        if (grant.Gem.Effect.Id == "TemperWeaponPlayer")
        {
            if (!SpendMana(grant.Id, ChannelCost(grant, 1.125), out var paid)) yield break;
            foreach (var msg in paid) yield return msg;
            _tempered = Math.Min(grant.Stat("imbue_weapon_max_exerts", 12),
                _tempered + grant.Stat("temper_weapon_empowers_per_strike", 3));
            _companionReady[grant.Id] = now + 1;
            yield return InstanceShopPoe2.ChatLine($"Tempered attacks: {_tempered}.");
            yield break;
        }
        var order = DjinnCommands[grant.Gem.Effect.Id];
        if (CompanionOf(order.Owner) is not { } actor) yield break;
        var at = MinionCell(actor, now);
        var target = cast.AimCell;
        if (Distance(at, target) > 80 || _walkable?.Invoke(target.X, target.Y) == false)
            target = cast.Monster is int i && MonsterAliveInWorld(i) ? MonsterCell(i, now) : cast.From;
        int stages = 1;
        if (grant.Gem.SkillGemsRow == 592)
        {
            // Local one-to-four stage release, based on available channel time.
            stages = Math.Clamp((int)Math.Ceiling(cast.Seconds / .5), 1, 4);
            if (!SpendMana(grant.Id, ChannelCost(grant, .5 * stages), out var paid)) yield break;
            foreach (var msg in paid) yield return msg;
        }
        _companionReady[grant.Id] = now + (grant.Gem.SkillGemsRow == 591 && _sandEcho is null ? order.Cast : order.Cooldown);
        actor.FreeAt = now + order.Cast;
        yield return InstanceSkillsPoe2.ActionStarted(actor.Id, at.X, at.Y, target.X, target.Y,
            ActorSkillsPoe2.FirstSkillId + (uint)order.Offset, MonsterActionFlags, null, NextActionSequence(actor.Id));
        Schedule(actor.FreeAt, t => StillCommands(actor, grant) ? ResolveOrder(grant, actor, target, stages, t) : []);
    }

    private IEnumerable<byte[]> ResolveOrder(AscendantGrant grant, Minion actor, Cell target, int stages, double now)
    {
        if (DjinnCommands[grant.Gem.Effect.Id].Owner == WaterSpirit) _waveUntil = now + 4;
        switch (grant.Gem.SkillGemsRow)
        {
            case 584:
                if (!OnIce(now)) break;
                _chilledUntil = 0;
                foreach (var msg in DjinnBlast(actor, _bubble, 20, 14.25, now, freeze: true)) yield return msg;
                break;
            case 585:
                _lastHitAt = now - EnergyShieldRechargeDelay;
                _rechargeFrom = now;
                _wellUntil = now + 6;
                break;
            case 1111:
                if (!OnIce(now)) break;
                _chilledUntil = 0;
                _oasis = _bubble;
                _oasisUntil = now + 15;
                _flaskAt = now + 2;
                break;
            case 591:
                if (_sandEcho is { } echo && echo.Until >= now)
                {
                    foreach (var msg in DjinnBlast(actor, echo.Position, 25, 5.01 * 1.5, now)) yield return msg;
                    _sandEcho = null;
                    break;
                }
                foreach (var msg in DjinnBlast(actor, target, 25, 5.01, now)) yield return msg;
                _sandEcho = (target, now + 4);
                break;
            case 592:
                foreach (var msg in DjinnBlast(actor, target, 35 * (.8 + .25 * (stages - 1)), 1 + 1.25 * (stages - 1), now))
                    yield return msg;
                break;
            case 587:
                for (int k = 0; k < 8; k++)
                {
                    double a = Math.PI * k / 4;
                    var p = k == 0 ? target : (target.X + (int)Math.Round(20 * Math.Cos(a)), target.Y + (int)Math.Round(20 * Math.Sin(a)));
                    if (_walkable?.Invoke(p.Item1, p.Item2) == false) continue;
                    if (_runes.Count >= 21) _runes.RemoveAt(0);
                    _runes.Add((p, now + 12));
                }
                break;
            case 588:
                foreach (var msg in DjinnBlast(actor, target, 15, 2.72, now)) yield return msg;
                break;
            case 589:
                for (int k = 0; k < 20; k++)
                {
                    var cell = (target.X + k % 5 * 6 - 12, target.Y + (k / 5 % 2 == 0 ? -6 : 6));
                    Schedule(now + .01 + k * .06, t => StillCommands(actor, grant)
                        ? DjinnBlast(actor, cell, 9, .92, t) : []);
                }
                break;
        }
        if (grant.Gem.SkillGemsRow is 591 or 592)
            foreach (var beetle in _minions.Where(m => m.SkillId == AscendantSkillBase + 593).ToArray())
            {
                if (CompanionGrant(Beetles) is not { } swarm) break;
                var at = MinionCell(beetle, now);
                beetle.FreeAt = now + 1;
                foreach (var msg in WalkMinion(beetle, at, target, 1, now)) yield return msg;
                Schedule(now + 1, t => StillCommands(beetle, swarm) ? ExplodeBeetle(beetle, t) : []);
            }
    }

    private IEnumerable<byte[]> ExplodeBeetle(Minion beetle, double now)
    {
        foreach (var msg in DjinnBlast(beetle, MinionCell(beetle, now), 15, 3, now)) yield return msg;
        foreach (var msg in RetireCompanion(beetle, now)) yield return msg;
    }

    private IEnumerable<byte[]> DjinnPulse(Minion actor, AscendantGrant grant, double now)
    {
        string effect = grant.Gem.Effect.Id;
        if (effect == FireSpirit)
        {
            foreach (var rune in _runes.Where(r => r.Until > now && ClosestCompanionTarget(r.Position, 12, now) >= 0).ToArray())
            {
                _runes.Remove(rune);
                foreach (var msg in DjinnBlast(actor, rune.Position, 50, 1.22, now)) yield return msg;
            }
            _runes.RemoveAll(r => r.Until <= now);
        }
        yield break;
    }
}
