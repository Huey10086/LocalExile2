using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A monster's hit knocks the player back (Game_POE2_PLAYER_KNOCKBACK, on unless "0"). Which skills do and how far
/// is the client's data (Poe2Knockback.MonsterSkills); the way is the client's own push (0x14222f400) from the action hit's flag 0x800, its
/// distance percent and its angle, with the player's base_pushiness 30 (Character.ot): about 4 cells at 0 percent, in 0.1 s. The client pushes by itself; the server
/// follows on the same way. Inferred: that the client does it to its own player as to every other target, that a blocked
/// hit pushes as far as any other (a node gives "80% less Knockback Distance for Blocked Hits"), that it goes away from the monster also for skills with determine_knockback_direction_from_melee_pattern, and that a push waits for no other
/// movement: in a roll, a leap, a fall or on the Rhoa there is none.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether monsters' hits push the player.</summary>
    public static bool PlayerKnockback { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PLAYER_KNOCKBACK") != "0";

    // The push of the hit just dealt, for its action hit (CarryPlayerStun): the distance percent and when it strikes.
    private (int Monster, short Percent, double At)? _playerHitPush;

    private void NotePush(int monster, Poe2Monsters.Attack attack, double at)
    {
        if (monster >= 0) SwingTakesAlong(monster, at);
        if (!PlayerKnockback || monster < 0 || LastDefence is not (DefenceOutcome.Hit or DefenceOutcome.Blocked) || attack.Effect is not { } skill
            || !Poe2Knockback.MonsterSkills.TryGetValue(skill, out short percent)) return;
        if (LastDefence == DefenceOutcome.Blocked && S(PassiveStatBag(), "notable_knockback_distance_+%_final_for_blocked_hits") is not 0 and var more)
            percent = (short)Math.Max(-100, Math.Round((100 + percent) * (100 + more) / 100.0) - 100);
        _playerHitPush = (monster, percent, at);
    }

    private bool MayBePushed(double now) => _playerLife > 0 && _roll is null && _slamTravel is null && _backflip is null && _ridden is null
        && !_playerPoise.HeavyStunned(now) && S(CombatStatsLocked(now), "cannot_be_knocked_back") == 0;

    // The action hit with its push, and the server's side of it at the strike.
    private byte[] WithPush(byte[] hit, double now)
    {
        if (_playerHitPush is not { } push) return hit;
        _playerHitPush = null;
        if (!MayBePushed(now)) return hit;
        byte angle = hit[HitBuildupPoe2.At(hit) - 1];
        if (push.At <= now) PushPlayer(push.Monster, angle, push.Percent, now);
        else ScheduleAction(push.At, t => { if (MayBePushed(t)) PushPlayer(push.Monster, angle, push.Percent, t); });
        return InstanceSkillsPoe2.WithKnockback(hit, push.Percent);
    }

    // A boss's skill that knocks back and deals no damage (base_deal_no_damage, never blocked or evaded: the Devourer's dive) reaches her: the action hit
    // that carries the push, and nothing that comes of a hit's damage (ours: the client's data does not say what else such a hit sets off).
    internal List<byte[]> BossPushesPlayer(int i, string skill, double now)
    {
        if (!PlayerKnockback || InScene(now) || CannotBeDamaged || !MonsterAlive(i) || !MayBePushed(now)
            || !Poe2Knockback.MonsterSkills.TryGetValue(skill, out short percent)) return [];
        var (at, from) = (Walk.Cell(now), MonsterCell(i, now));
        _playerHitPush = (i, percent, now);
        return [WithPush(InstanceSkillsPoe2.ActionHit(MonsterId(i), PlayerId, MonsterShotHitFlags, InstanceSkillsPoe2.HitAngle(at.X - from.X, at.Y - from.Y), sequence: null), now)];
    }

    // One that comes up under her puts her out to a ring round him. Recorded once on the official server, 27 Dec, 1.0.1 (the Devourer's eruption): straight away
    // from his middle, 4.7 to 12.2 cells in 0.11 s, no jump, her animation 0; his object size is 12, and the time is a knockback's. His skill's data has no
    // knockback, so what the official server sends for it is not known; here it is the push of a hit, by the percent that brings her there.
    internal List<byte[]> BossPutsPlayerOut(int i, double now)
    {
        if (!PlayerKnockback || InScene(now) || CannotBeDamaged || !MonsterAlive(i) || !MayBePushed(now)) return [];
        var (at, from) = (Walk.Cell(now), MonsterCell(i, now));
        double left = MonsterBody(i).ObjectSize - Distance(at, from);
        if (left <= 0) return [];
        // (Rounded up: the push ends on whole cells, and she may not stay inside.)
        short percent = (short)Math.Ceiling(100 * ((left + 0.7) / Poe2Knockback.Cells(0, Poe2Shove.PlayerPushiness) - 1));
        _playerHitPush = (i, percent, now);
        return [WithPush(InstanceSkillsPoe2.ActionHit(MonsterId(i), PlayerId, MonsterShotHitFlags, InstanceSkillsPoe2.HitAngle(at.X - from.X, at == from ? 1 : at.Y - from.Y), sequence: null), now)];
    }

    private void PushPlayer(int monster, byte angle, short percent, double now)
    {
        var at = Walk.Cell(now);
        var (dx, dy) = Poe2Knockback.Offset(angle, percent, Poe2Shove.PlayerPushiness);
        var to = (X: at.X + dx, Y: at.Y + dy);
        if (to == at) return;
        var end = _playerWalkable is { } open ? Poe2MoveEnd.Of(at, to, open, open) : to;
        IReadOnlyList<(int Id, (int X, int Y) Cell)> shoved = [];
        if (PlayerBodiesEnabled && end != at) (end, shoved) = PlayerPushedPast(at, end, now);
        MonsterTrace?.Invoke(FormattableString.Invariant($"lab-push {now:0.00} by 0x{MonsterId(monster):x} from {at.X},{at.Y} to {end.X},{end.Y} open {to.X},{to.Y} percent {percent}"));
        if (end == at) return;
        double there = now + Poe2Knockback.Seconds * Distance(at, end) / Distance(at, to);
        _backflip = new(at, end, now, there, OfClip: true, Knocked: true);
        // Her records from before it reached her client, and from the way itself, are of it.
        if (now >= _ownWay.Until) _ownWay = (at, end, there + DashSettles, OwnWaySlack);
        foreach (var (id, cell) in shoved) Shove(id, cell, now, there - now);
    }

    // How far she gets and who steps aside for her, as a pushed monster (PushPast); her own minions are in nobody's way here (inferred, as for her walk).
    private ((int X, int Y) End, IReadOnlyList<(int Id, (int X, int Y) Cell)> Shoved) PlayerPushedPast((int X, int Y) at, (int X, int Y) to, double now,
        int pushiness = Poe2Shove.PlayerPushiness)
    {
        int size = Poe2ClientReach.Player.Size;
        double far = size + Distance(at, to) + ShoveRoom;
        var pushed = new Poe2Shove.Body(PlayersBody, at, size, pushiness);
        var bodies = BodiesNear(at, now, pushed: true, living: false).Select(b => new Poe2Shove.Body(FixedBody, (b.X, b.Y), b.Size, 0)).ToList();
        for (int j = 0; j < _monsters.Count; j++)
            if (InTheWay(j, now)) bodies.Add(new(j, _monsterStates[j].Walk.StandsOn(now), MonsterBody(j).Size, _monsters[j].Variety?.Pushiness ?? 0, MonsterLands(j)));
        bodies.RemoveAll(b => Distance(b.Cell, at) > far + b.Size);
        ((int X, int Y) End, IReadOnlyList<(int Id, (int X, int Y) Cell)> Shoved) last = (at, []);
        if (Poe2Shove.Aside(pushed, to, bodies) is { } all) return (to, all);
        foreach (var cell in Poe2Projectiles.LineCells(at, to))
        {
            if (cell == at) continue;
            if (Poe2Shove.Aside(pushed, cell, bodies) is not { } aside) break;
            last = (cell, aside);
        }
        return last;
    }
}
