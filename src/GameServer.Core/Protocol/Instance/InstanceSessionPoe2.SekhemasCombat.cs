using Effect = GameServer.Core.World.Poe2Relics.Effect;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Only replace this session's monster records. Preserve the current percentage,
    // including dormant guardians which initialise their life from the record later.
    private void UpdateTrialMonsterLife(SekhemasRun run)
    {
        if (run.OriginalLife.Count == 0 && !HasSekhemasEffect(23) && !HasSekhemasEffect(63)) return;
        var monsters = _monsters.ToArray();
        for (int i = 0; i < monsters.Length; i++)
        {
            if (!IsRoomEnemy(i) && !SekhemasBossIndex(i) && !run.OriginalLife.ContainsKey(i)) continue;
            int before = (int)monsters[i].Object.Life;
            if (before <= 0) continue;
            run.OriginalLife.TryAdd(i, before);
            int next = Math.Max(1, TrialHit(run.OriginalLife[i], HasSekhemasEffect(23) ? 50 : 0, HasSekhemasEffect(63) ? -30 : 0));
            if (before == next) continue;
            monsters[i] = monsters[i] with { Object = monsters[i].Object with { Life = (uint)next } };
            if (_monsterLife[i] <= 0) continue;
            _monsterLife[i] = (int)Math.Clamp((long)_monsterLife[i] * next / before, 1, next);
            if (_dormant[i]) continue;
            run.Changes.Add(InstanceCombatPoe2.StatsUpdate(MonsterId(i), [(Poe2CharacterStats.MaximumLife, next)]));
            run.Changes.Add(InstanceCombatPoe2.LifeUpdate(MonsterId(i), _monsterLife[i]));
        }
        _monsters = monsters;
    }

    private double SekhemasActionSpeed(double original)
    {
        if (_sekhemas?.Relics is null) return original;
        bool wings = HasSekhemasEffect(99);
        double rate = original * (100 + RelicStat(Effect.MonsterSpeed) + (wings ? 25 : 0)) / 100;
        if (HasSekhemasEffect(61)) rate *= 0.85;
        return Math.Max(wings ? 1 : 0.1, rate);
    }

    private void RefreshTrialMovement(SekhemasRun run, double now)
    {
        run.Chains.RemoveAll(t => t <= now);
        int speed = RelicStat(Effect.Movement) + (HasSekhemasEffect(8) ? 40 : 0);
        if (HasSekhemasEffect(103) && now - run.LastHit < RecentSeconds) speed -= 30;
        if (run.Chains.Count != 0 && HasSekhemasEffect(94))
            speed += -8 * run.Chains.Count;
        speed = Math.Max(-90, speed);
        if (speed == run.LastSpeed) return;
        run.LastSpeed = speed;
        SyncWalkSpeed(now);
        run.Changes.AddRange(InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, SprintStats(_sprinting)));
    }

    // The 5% drain is applied to the remaining pools after an actual enemy hit. It is not a
    // second hit or an additional honour debit. Percentage losses use the current pool locally.
    private IReadOnlyList<byte[]> AfterSekhemasHit(int monster, int damage, double now)
    {
        if (damage <= 0 || monster < 0 || _playerLife <= 0 || _sekhemas is not { Relics: not null } run ||
            run.Stage == SekhemasStage.Won) return [];
        run.LastHit = now;
        if (HasSekhemasEffect(36)) run.ImmuneUntil = now + 1;
        SekhemasWaterHit(damage);
        if (HasSekhemasEffect(24))
        {
            _playerLife -= _playerLife / 20;
            _playerMana -= _playerMana / 20;
            _playerEnergyShield -= _playerEnergyShield / 20;
            run.Changes.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
            run.Changes.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool));
            run.Changes.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool));
        }
        GlowingOrb(run);
        if (HasSekhemasEffect(94)) run.Chains.Add(now + 2);
        if (HasSekhemasEffect(97))
        {
            // Use a short, collision-tested local push. Never teleport through a wall.
            var from = MonsterCell(monster, now);
            var at = Walk.Cell(now);
            double distance = Distance(from, at);
            if (distance > 0)
            {
                var target = at;
                for (int step = 1; step <= 8; step++)
                {
                    int x = at.X + (int)Math.Round((at.X - from.X) * step / distance);
                    int y = at.Y + (int)Math.Round((at.Y - from.Y) * step / distance);
                    if (x < 0 || y < 0 || _playerWalkable?.Invoke(x, y) == false ||
                        _playerWalkable?.Invoke(target.X, y) == false || _playerWalkable?.Invoke(x, target.Y) == false) break;
                    target = (x, y);
                }
                if (target != at)
                {
                    run.Changes.AddRange(EndActionsForTeleport(now));
                    Walk.Place(target.X, target.Y, now);
                    run.Changes.Add(InstanceMovementPoe2.Teleport(PlayerId, target.X, target.Y));
                }
            }
        }
        if (HasSekhemasEffect(106))
        {
            run.PetrifiedUntil = now + 4;
            InterruptAttack(now);
            HoldWalk(run.PetrifiedUntil, now);
        }
        RefreshTrialMovement(run, now);
        return TrialEffectMessages(run);
    }

    private void GlowingOrb(SekhemasRun run)
    {
        if (_playerLife <= 0 || _playerLife * 5L >= _maximumLife || !RemoveSekhemasEffect(37)) return;
        _playerLife = _maximumLife;
        _playerEnergyShield = _maximumEnergyShield;
        RestoreHonour(run, run.Maximum / 2);
        run.Changes.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
        run.Changes.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool));
        run.Changes.Add(HonourLine(run, "Glowing Orb consumed."));
    }
}
