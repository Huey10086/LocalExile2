using GameServer.Core.World;
using Cell = (int X, int Y);
using Element = GameServer.Core.World.Poe2SkillKinds.Element;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private sealed record VoidCopy(uint Id, Cell Cell, double End)
    {
        public bool Destroyed;
    }
    private readonly List<VoidCopy> _voidCopies = [];
    private int _locusts, _tempered;
    private double _nextLocust, _wellTick;
    private Poe2Items.WeaponValues? TemperableWeapon() =>
        WornType(Poe2Equipment.MainRow(_weaponSet)) is { Wieldable: 1 or 3 or 4 or 5 or 8 or 9 or 10 or 14 or 16 or 17 or 20 } type
            ? type.Weapon : null;

    private void ResetCompanionState()
    {
        ResetChariot();
        if (_chariotSpeed != 0)
        {
            _chariotSpeed = 0;
            RefreshWalkSpeed(observationTime);
        }
        _chilledUntil = _sliceUntil = _waveUntil = _bubbleUntil = _wellUntil = _oasisUntil = _wellTick = _nextLocust = _nextBeetle = 0;
        _sandEcho = null;
        _locusts = _tempered = 0;
        _runes.Clear();
        _companionAttacks.Clear();
        foreach (var copy in _voidCopies) _removals.Add((observationTime, copy.Id));
        _voidCopies.Clear();
    }

    private int CompanionShield(int damage, double now, int monster = -1)
    {
        if (damage <= 0 || !AscendancySkillsOn) return damage;
        if (monster >= 0 && monster < _monsters.Count)
        {
            var attacker = MonsterCell(monster, now);
            // Local area-hit proxy for the remote image: enemies adjacent to a copy
            // when hitting its owner can also destroy it. No fabricated player target.
            foreach (var copy in _voidCopies)
                if (copy.End > now && Distance(copy.Cell, attacker) <= 8) copy.Destroyed = true;
            if (now < _bubbleUntil && Distance(_bubble, Walk.Cell(now)) <= 25 && Distance(attacker, _bubble) > 25)
            {
                int absorbed = Math.Min(_bubbleLife, damage * 70 / 100);
                _bubbleLife -= absorbed;
                damage -= absorbed;
                if (_bubbleLife == 0)
                {
                    _bubbleUntil = 0;
                    _chilledUntil = now + 6;
                }
            }
        }
        return damage;
    }

    private void CompanionHit(int i, int amount, double now, bool isAttack = true)
    {
        if (amount <= 0) return;
        if (_sliceUntil <= now && Grant(FireSpirit) is { } granted && CompanionOf(FireSpirit) is { } actor)
        {
            _sliceUntil = now + 4;
            Cell at = MonsterCell(i, now);
            Schedule(now + 1, t => StillCommands(actor, granted) ? DjinnBlast(actor, at, 20, 1.1, t) : []);
        }
        if (!isAttack) return;
        ChariotAttack(i);
        if (_tempered <= 0 || TemperableWeapon() is null ||
            CompanionGrant("TemperWeaponPlayer") is not { } temper) return;
        _tempered--;
        var cell = MonsterCell(i, now);
        Schedule(now + .01, t => _playerLife > 0 && LeavingTo is null && ReferenceEquals(CompanionGrant("TemperWeaponPlayer"), temper)
            ? CompanionWeaponBlast(cell, 30, amount, Element.Fire, t) : []);
    }

    private int CompanionWeaponDamage()
    {
        if (WornType(Poe2Equipment.MainRow(_weaponSet))?.Weapon is { } w)
            return _random.Next(w.MinimumDamage, w.MaximumDamage + 1);
        var punch = _player.Skills?.FirstOrDefault(s => s.Id == Poe2StartingSkills.PunchId);
        return punch is not null && AttackPoe2.Of(punch) is { } a ? _random.Next(a.MinimumDamage, a.MaximumDamage + 1) : 0;
    }

    private IEnumerable<byte[]> CompanionWeaponBlast(Cell cell, int radius, int damage, Element element, double now)
    {
        if (damage <= 0 || _playerLife <= 0 || LeavingTo is not null) yield break;
        for (int i = 0; i < _monsters.Count; ++i)
            if (MonsterAliveInWorld(i) && !BossUntargetable(i, now) && Distance(cell, MonsterCell(i, now)) <= radius &&
                ShotLineClear(cell, MonsterCell(i, now)))
                foreach (var msg in HitWith(element, null, () => DamageMonster(i, damage, now))) yield return msg;
    }

    // Reuse the already-supported remote player visual (Reflection), never an
    // unregistered MonsterVariety. These copies cannot become lootable corpses.
    private IEnumerable<byte[]> CompanionDodge(Cell from, double now)
    {
        if (CompanionGrant("VoidIllusionPlayer") is not null && _voidCopies.Count < 3)
        {
            var copy = new VoidCopy(_nextItemId++, from, now + 2);
            _voidCopies.Add(copy);
            var actor = _player with { GridX = from.X, GridY = from.Y, Name = "Void Illusion", Life = 1,
                Skills = [], QuestFlags = null, LeagueQuestFlags = null };
            yield return InstanceProtocolPoe2.CreateObject(copy.Id, InstanceEntities.ObjectTypeHash(_objectType), actor.Blob());
            yield return InstanceSkillsPoe2.WeaponRecords(copy.Id, HandTypes(_weaponSet), HandTypes(0), HandTypes(1));
        }
        if (CompanionGrant("QueensProcessionReservationPlayer") is { } queen)
        {
            int stacks = _locusts;
            _locusts = 0;
            int radius = queen.Stat("active_skill_base_area_of_effect_radius", 35);
            int bonus = queen.Stat("locust_dash_damage_+%_final_per_stack", 2);
            int damage = (int)Math.Round(CompanionWeaponDamage() * (1 + bonus * stacks / 100d));
            Schedule(now + DodgeRollSeconds, t => ReferenceEquals(CompanionGrant(queen.Gem.Effect.Id), queen)
                ? CompanionWeaponBlast(Walk.Cell(t), radius, damage, Element.Physical, t) : []);
        }
    }

    private IEnumerable<byte[]> CompanionPulses(double now)
    {
        if (now < _wellUntil && now >= _wellTick)
        {
            _wellTick = now + .25;
            if (_playerEnergyShield < _maximumEnergyShield)
            {
                _playerEnergyShield = Math.Min(_maximumEnergyShield, _playerEnergyShield + Math.Max(1, _maximumEnergyShield / 40));
                yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
            }
        }
        if (now < _oasisUntil && now >= _flaskAt)
        {
            _flaskAt = now + 2;
            if (Distance(Walk.Cell(now), _oasis) <= 80)
                foreach (var msg in AddFlaskCharges((kind, _) => kind == Poe2FlaskRules.Kind.Charm ? 0 : 1)) yield return msg;
        }
        if (now >= _nextLocust && CompanionGrant("QueensProcessionReservationPlayer") is { } queen)
        {
            _locusts = Math.Min(queen.Stat("maximum_locust_stacks", 50), _locusts + 1);
            _nextLocust = now + queen.Stat("base_cooldown_modifiable_repeat_interval_ms", 300) / 1000d;
        }
        foreach (var copy in _voidCopies.Where(c => c.End <= now || c.Destroyed).ToArray())
        {
            _voidCopies.Remove(copy);
            yield return RemoveWorldObject(copy.Id);
            if (!copy.Destroyed) continue;
            foreach (var msg in CompanionWeaponBlast(copy.Cell, 25, CompanionWeaponDamage(), Element.Physical, now))
                yield return msg;
        }
    }
}
