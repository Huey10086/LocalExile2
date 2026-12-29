using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Duplicity (build 27491293; client class table 0x14390A028, a parry's): "Prepare yourself to bait an attack and take advantage. The next time a
/// nearby enemy would Hit you, Engulf them and all nearby enemies in Darkness, and teleport behind them in Stealth, leaving a Shade in your
/// position to take the Hit instead and retaliate. Avoiding damage in this way causes you to accumulate Heavy Stun buildup, and none of this
/// Skill's other effects will occur if the Hit Heavy Stuns you."
/// <para>From duplicity.geal: the place is behind the attacker by both bodies and one cell, the whole way at most 40; without room there four tries
/// to each side, 20 degrees apart, then the nearest free place within 10. The darkness reaches the skill's radius round where the player stood
/// (0x141e990a0), and the attacker wherever it is.</para>
/// Inferred: "behind" is the side away from the player; any direction is baited (the text names none); the Shade strikes at the contact of the
/// skill's end clip (145 of 750 ms), in that clip's quarter circle, as far as the skill's radius; one that the hit ends does not. A hit that
/// evasion would have stopped builds up no heavy stun, as with a parry.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string DuplicityEffect = "DuplicityPlayer";

    /// <summary>duplicity.geal: the longest way, the tries to each side, their angle, and the last search's radius.</summary>
    public const int DuplicityWay = 40, DuplicityTries = 4, DuplicityTryDegrees = 180 / (2 * DuplicityTries + 1), DuplicitySearch = 10;

    // Where the end clip strikes, and how wide.
    private const double DuplicityContact = 145 / 750.0, DuplicityHalfAngle = 45;

    internal SkillCastPoe2? _bait;

    /// <summary>Whether Duplicity's walk stays slow until its key is let go, as any channel's (<c>Game_POE2_BAIT_PACE=0</c>: for the time of one use).</summary>
    public static bool BaitPace { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BAIT_PACE") != "0";

    static partial void RegisterDuplicity(SkillRegistryPoe2 registry) => registry.Add(DuplicityEffect, new SkillBehaviourPoe2((s, cast) => s.Bait(cast))
    {
        Echo = false, WhileMoving = true, Release = (s, cast) => s.LowerBait(cast),
    });

    private IEnumerable<byte[]> Bait(SkillCastPoe2 cast)
    {
        if (cast.Repeat && _bait is not null) return [];
        _bait = cast;
        return [StartPlayerAction(cast.From.X, cast.From.Y, cast.AimCell.X, cast.AimCell.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target)];
    }

    private IEnumerable<byte[]> LowerBait(SkillCastPoe2 cast)
    {
        if (_bait is not { } first || first.SkillId != cast.SkillId) return [];
        _bait = null;
        if (_heavyStunWindow is { } window && window.SkillId == first.SkillId)
        {
            _heavyStunWindow = null;
            if (_decayHold is { } hold) _decayHold = (cast.Now, hold.Delay, true);
            _playerPoise.NoDecayUntil = DecayHeldUntil();
        }
        _attackFreeAt = cast.Now;
        if (_playerAction is { } action && action.SkillId == cast.SkillId)
        {
            _playerAction = action with { End = cast.Now };
            if (_paceOpen) EndPace(cast.Now);
        }
        return [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)];
    }

    // Whether the channel takes this hit: of an attacker within the skill's distance, farther for a projectile's.
    private bool TakesBait(int monster, Poe2Monsters.Attack attack, double now)
    {
        if (_bait?.Effect is not { } effect || monster < 0 || _playerLife <= 0 || PlayerStunBlocks(now)) return false;
        bool shot = attack.Projectile is not null;
        var s = CombatStatsLocked(now);
        int most = effect.Sets?[0].Stats.GetValueOrDefault(shot ? "base_maximum_active_block_distance_for_projectiles" : "base_maximum_active_block_distance_for_non_projectiles") ?? 0;
        double far = (most + S(s, "maximum_active_block_distance_+")) * (1 + S(s, "active_block_maximum_distance_+%") / 100.0);
        var (theirs, own) = (MonsterBody(monster), Poe2ClientReach.Player);
        return S(s, "infinite_active_block_distance") != 0
            || Distance(Walk.Cell(now), MonsterCell(monster, now)) <= theirs.ObjectSize + far + Math.Max(Math.Max(own.ObjectSize, own.SecondarySize), shot ? 0 : attack.Reach);
    }

    private IEnumerable<byte[]> SpringBait(int monster, Poe2Monsters.Attack attack, int rolled, double now)
    {
        var bait = _bait!;
        var sent = new List<byte[]>();
        int stopped = PlayerHitTaken(monster, attack, rolled, now);
        if (!EvadesBuildup(monster, now)) sent.AddRange(StunPlayer(monster, stopped, attack, now, light: false));
        // A heavy stun ends the channel (StunPlayer), and nothing else comes of it.
        if (_bait is null || GemOf(bait.SkillId) is not { } g) return sent;
        var from = Walk.Cell(now);
        var enemy = MonsterCell(monster, now);
        if (TriggeredUse(bait.SkillId, g.Gem, now, shade: true) is not { } use) return sent;
        double radius = SetRadius(use, 0);
        foreach (int i in Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && (i == monster || InArea(i, from, radius, now))).ToList())
            sent.AddRange(Engulf(bait.SkillId, i, now));
        var before = StandingShades().LastOrDefault();
        sent.AddRange(CreateShade(bait.SkillId, from, now));
        if (StandingShades().LastOrDefault() is { } shade && shade != before)
        {
            shade.Life -= Math.Min(shade.Life, stopped);
            if (shade.Life > 0)
            {
                sent.Add(InstanceCombatPoe2.LifeUpdate(shade.Id, shade.Life));
                sent.AddRange(Retaliate(shade, use, (enemy.X - from.X, enemy.Y - from.Y), radius, now));
            }
            else sent.AddRange(Unsummon(_minions.IndexOf(shade), now));
        }
        _held = null;
        sent.AddRange(ReleaseRegistered(now));
        var to = DuplicityPlace(from, enemy, MonsterBody(monster).ObjectSize + Poe2ClientReach.Player.ObjectSize + 1);
        if (to != from)
        {
            Walk.SetCell(to.X, to.Y, now);
            sent.Add(InstanceMovementPoe2.Teleport(PlayerId, to.X, to.Y));
        }
        sent.AddRange(EnterStealth(now, skillId: bait.SkillId));
        return sent;
    }

    private IEnumerable<byte[]> Retaliate(Minion shade, AttackUse use, (int X, int Y) aim, double radius, double now)
    {
        ushort sequence = NextActionSequence(shade.Id);
        use = use with { Sequence = sequence, Actor = shade.Id, Aim = aim };
        double seconds = PlayerAttackClock(use.SkillId, use.Weapon, use.Combat, sequence).Seconds;
        var from = MinionCell(shade, now);
        Schedule(now + seconds * DuplicityContact, t =>
        {
            if (!_minions.Contains(shade) || shade.Life <= 0) return [];
            var (min, max) = use.Damage(0);
            return MonstersInCone((from.X, from.Y), (aim.X, aim.Y), radius, DuplicityHalfAngle, t).SelectMany(i => HitMonster(i, min, max, 0, from, melee: true, t, use, 0)).ToList();
        });
        // No real client has been sent a Shade's action of this class.
        return Untried.Contains(DuplicityStrikeShown)
            ? [InstanceSkillsPoe2.ActionStarted(shade.Id, from.X, from.Y, from.X + aim.X, from.Y + aim.Y, use.SkillId, 0x400, null, sequence)] : [];
    }

    /// <summary>Where the player goes: behind the enemy, <paramref name="behind"/> cells from it.</summary>
    internal (int X, int Y) DuplicityPlace((int X, int Y) from, (int X, int Y) enemy, double behind)
    {
        double way = Distance(from, enemy), angle = way > 0 ? Math.Atan2(enemy.Y - from.Y, enemy.X - from.X) : 0;
        behind = Math.Min(behind, DuplicityWay - way);
        var open = ShotOpen();
        bool Clear((int X, int Y) a, (int X, int Y) b) => open is null || open(a.X, a.Y) && LineCells(a, b).All(c => open(c.X, c.Y));
        (int X, int Y) At(int degrees) => (enemy.X + (int)Math.Round(Math.Cos(angle + degrees * Math.PI / 180) * behind),
            enemy.Y + (int)Math.Round(Math.Sin(angle + degrees * Math.PI / 180) * behind));
        for (int k = 0; k <= 2 * DuplicityTries; k++)
        {
            var cell = At((k + 1) / 2 * (k % 2 == 0 ? -1 : 1) * DuplicityTryDegrees);
            if (_playerWalkable?.Invoke(cell.X, cell.Y) != false && Clear(enemy, cell)) return cell;
        }
        return BlinkRoom(At(0), DuplicitySearch, Clear) ?? from;
    }
}
