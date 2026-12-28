using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Riding the Rhoa (Rhoa Mount), read in the 1.0 client (PORTING-POE2.md, "riding a mount"). Seen live: arriving on its back, riding, shooting
/// from it and being thrown off; not yet a click on it. The client lets only its owner point at it (its .ot's targetable_by_minion_owner,
/// 0x1401ef5a5), so its creation data names him (<see cref="MonsterObjectPoe2.Owner"/>). A click on it or the mount
/// key asks for the player's basic action MountMinion with the Rhoa as its target. The Rhoa stands still from then on (0x141c61e40), the
/// player walks to the cell <see cref="MountCells"/> from it on the line between the two, plays "Mount" at the clip's own speed
/// (0x141c61c70), which carries him onto it, and rides when the clip has ended (0x141c61db0). DismountMinion ends the ride as it starts (0x141c7fd0b) and then plays
/// "Dismount". The client ends the ride by itself when the main hand is neither a bow nor a spear any more (0x1422256b4), when the rider
/// is immobilised or when the Rhoa's life is gone (0x142213390).
/// While ridden the Rhoa is where the rider is, out of the body grid, cannot be damaged and does nothing.
/// Ours: a move on the way or during the clip gives the mounting up; monsters do not aim at a ridden Rhoa; the ride ends with the area.
/// He walks at his own speed, and a skill he uses slows him no more (on_rhoa_mount).
/// On its back he can be heavily stunned (0x141e575c0). A heavy stun or a freeze ends the ride (0x142214643: the rider is immobilised; that a light
/// stun does not is inferred); the stun leaves him on his cell (InstanceSessionPoe2.StunFalls.cs). Not done: the skills refused on its back (the client refuses them itself), ToggleMountMinion.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Env <c>Game_POE2_RHOA_RIDE</c>: "1" lets the player ride; "arrive" also puts him on the Rhoa when it first comes in an
    /// area, by the Rhoa's creation data (<see cref="MonsterObjectPoe2.Rider"/>). Off without it, until the client has been seen to
    /// take it.</summary>
    public static string? RhoaRideDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RHOA_RIDE");

    /// <summary>This session's <see cref="RhoaRideDefault"/>, and whether the player arrives riding.</summary>
    public bool RhoaRide { get; set; } = RhoaRideDefault is "1" or "arrive";
    public bool ArrivesRiding { get; set; } = RhoaRideDefault == "arrive";

    /// <summary>The basic actions MountMinion and DismountMinion (ActionTypes HASH16), which Character.ot gives every player.</summary>
    public const uint MountSkillId = ActorSkillsPoe2.BasicActionFlag | 0x4e2d, DismountSkillId = ActorSkillsPoe2.BasicActionFlag | 0x2400;

    /// <summary>How far from the Rhoa the player stands to mount: 9 units of 1 / 0.092 (0x141c61f43-0x141c61f90).</summary>
    public const int MountCells = 9;

    /// <summary>The MinionType of the Rhoa in the client's list of deployed objects, the only one it mounts (0x141c619c6).</summary>
    public const int RhoaMinionType = 73;

    // on_rhoa_mount's second stat on the rider: one more factor of the walk's penalty while he uses a skill (0x1426427e2). Its value
    // is taken from the gem's stat of nearly the same name, -100 in 1.0 (inferred: no code of the client copies it). The buff's first stat,
    // base_movement_velocity_+%, stays out: the data has no value for it, and rhoa_movement_speed_+% comes from nothing.
    private const string RhoaPenaltyStat = "movement_speed_penalty_+%_final_from_rhoa";

    // Not SkillKind or GemOf: the gem's level there asks the player's stats, which this is part of.
    private int RhoaPenaltyFinal => _ridden is { } rhoa && GemOfSkill(rhoa.SkillId)?.Effect.Sets is [var set, ..]
        ? set.Stats?.GetValueOrDefault("rhoa_movement_speed_penalty_+%_final_while_performing_action") ?? 0 : 0;

    private const string RiderBuff = "on_rhoa_mount", MountBuff = "minion_mounted", MountingBuff = "minion_pre_mounted";

    // The Rhoa the player is about to mount: the way to it and when the clip has ended. And the one he rides.
    // Aim: from where he stands beside it to it. There: he has come to that place and the clip plays.
    private sealed record Mounting(Minion Rhoa, GroundWay Way, double Rides, (int X, int Y) Aim, bool There = false);

    private Mounting? _mounting;
    private Minion? _ridden;
    private bool _arrivedRiding;

    /// <summary>The object id of the Rhoa the player rides, or null.</summary>
    public uint? RiddenRhoa { get { lock (_lock) return _ridden?.Id; } }

    private bool IsRhoa(Minion m) => _deployed.Values.Any(d => d.ObjectId == m.Id && !d.Waiting && d.Type == RhoaMinionType);

    // The weapon set he rides with: the one in hand, else the other, if its main hand is a bow or a spear (0x141c61b20).
    private byte? RidingSet()
    {
        bool Fits(byte set) => WornType(Poe2Equipment.MainRow(set))?.ClassName is "Bow" or "Spear";
        if (Fits(_weaponSet)) return _weaponSet;
        for (byte set = 0; set < Poe2Equipment.WeaponSets; set++) if (Fits(set)) return set;
        return null;
    }

    private IReadOnlyList<byte[]>? HandleRide(UseSkillPoe2 use, double now) => !RhoaRide ? null : use.SkillId switch
    {
        MountSkillId => BeginMount(use, now),
        DismountSkillId => Dismount(use, now),
        _ => null,
    };

    private IReadOnlyList<byte[]> BeginMount(UseSkillPoe2 use, double now)
    {
        if (_playerLife <= 0 || _ridden is not null || RidingSet() is null
            || _minions.Find(m => m.Life > 0 && (use.TargetId is not { } id || m.Id == id) && IsRhoa(m)) is not { } rhoa
            || RideClipSeconds("MountMinion") is not { } seconds) return [];
        CancelAttack(now);
        EndObjectWalks(now);
        List<byte[]> sent = [];
        if (rhoa.Walk.Stop(now) is { } stop) sent.Add(SendWalk(rhoa.Id, rhoa.Walk, stop, now));
        var from = Walk.Cell(now);
        var at = MinionCell(rhoa, now);
        double angle = Math.Atan2(from.Y - at.Y, from.X - at.X);
        (int X, int Y) beside = (at.X + (int)(Math.Cos(angle) * MountCells), at.Y + (int)(Math.Sin(angle) * MountCells));
        var way = WayInto(from, beside, cell => cell == beside, now);
        HoldRhoa(rhoa);
        _mounting = new(rhoa, way, way.Arrive + seconds, (at.X - beside.X, at.Y - beside.Y));
        sent.Add(StartPlayerAction(from.X, from.Y, at.X, at.Y, use.SkillId, use.Flags, rhoa.Id));
        if (way.Reaches) NoteActionTiming(use.SkillId, way.Arrive, seconds);
        sent.AddRange(ShowBuff(rhoa.Id, MountingBuff, double.PositiveInfinity, now));
        return sent;
    }

    // It stops what it is doing: no hit in progress lands, it has no target.
    private static void HoldRhoa(Minion rhoa)
    {
        (rhoa.Held, rhoa.Hit, rhoa.HitTarget, rhoa.Target, rhoa.MovesIn) = (true, null, -1, -1, 0);
        rhoa.HitFrom = null;
    }

    private void LetGo(Minion rhoa, double now) =>
        (rhoa.Held, rhoa.Ridden, rhoa.FreeAt, rhoa.NextDecision) = (false, false, now, now);

    // How long the client's Mount or Dismount takes: the clip's length, as it asks for the clip's own speed. Null without the clip.
    private double? RideClipSeconds(string action)
    {
        if (PlayerClips.OwnLength(ClassRow.ObjectType, action) is { } ms) return ms / 1000.0;
        Poe2AnimationClips.NoteGap($"player {ClassRow.ObjectType} {action}", "no clip of one length (player-clips.json written before it)");
        return null;
    }

    // Another action or a move of the player's.
    private void CancelMounting(double now)
    {
        if (_mounting is not { } m) return;
        if (now < m.Way.Arrive) PlaceOn(m.Way, now);
        _mountingGone = m.Rhoa;
        _mounting = null;
        LetGo(m.Rhoa, now);
    }

    // The one whose mounting was given up, until the next tick has taken its buff away.
    private Minion? _mountingGone;

    private IEnumerable<byte[]> RideTick(double now)
    {
        if (_mountingGone is { } gone)
        {
            _mountingGone = null;
            if (_mounting?.Rhoa != gone) foreach (var m in HideBuff(gone.Id, MountingBuff, now)) yield return m;
        }
        if (_mounting is { } mounting)
        {
            if (!mounting.There) PlaceOn(mounting.Way, Math.Min(now, mounting.Way.Arrive));
            if (_playerLife <= 0 || PlayerFrozen(now) || mounting.Rhoa.Life <= 0 || !_minions.Contains(mounting.Rhoa) || now >= mounting.Way.Arrive && !mounting.Way.Reaches)
                CancelMounting(now);
            else if (now >= mounting.Way.Arrive && !mounting.There)
            {
                // The clip's own move takes him onto it: 90 units ahead in its one second (player-clips.json, "Mount").
                _mounting = mounting with { There = true };
                _actionFacing = mounting.Aim;
                MoveByClip("MountMinion", mounting.Way.Arrive, mounting.Rides - mounting.Way.Arrive, Walk.Cell(now), mounting.Aim);
            }
            else if (now >= mounting.Rides)
            {
                _mounting = null;
                foreach (var m in HideBuff(mounting.Rhoa.Id, MountingBuff, now)) yield return m;
                // The client takes the set that fits in hand as it mounts (0x141c61df4).
                if (RidingSet() is not { } set) LetGo(mounting.Rhoa, now);
                else
                {
                    if (set != _weaponSet) foreach (var m in SwapWeaponSet(set)) yield return m;
                    foreach (var m in Ride(mounting.Rhoa, now)) yield return m;
                }
            }
        }
        if (_ridden is not { } rhoa) yield break;
        if (_playerLife <= 0 || PlayerFrozen(now) || WornType(Poe2Equipment.MainRow(_weaponSet))?.ClassName is not ("Bow" or "Spear"))
            foreach (var m in EndRide(now)) yield return m;
        else rhoa.Walk.Place(Walk.Cell(now), now);
    }

    private IEnumerable<byte[]> Ride(Minion rhoa, double now)
    {
        _ridden = rhoa;
        HoldRhoa(rhoa);
        rhoa.Ridden = true;
        rhoa.ImmuneUntil = double.PositiveInfinity;     // minion_mounted: base_cannot_be_damaged
        return [.. ShowBuff(rhoa.Id, MountBuff, double.PositiveInfinity, now), .. ShowBuff(PlayerId, RiderBuff, double.PositiveInfinity, now), .. BuiltUpChanged(now)];
    }

    private IReadOnlyList<byte[]> EndRide(double now)
    {
        if (_ridden is not { } rhoa) return [];
        _ridden = null;
        rhoa.Walk.Place(Walk.Cell(now), now);
        rhoa.ImmuneUntil = now;
        LetGo(rhoa, now);
        return [.. HideBuff(rhoa.Id, MountBuff, now), .. HideBuff(PlayerId, RiderBuff, now), .. BuiltUpChanged(now)];
    }

    private IReadOnlyList<byte[]> Dismount(UseSkillPoe2 use, double now)
    {
        if (_playerLife <= 0 || _ridden is null) return [];
        CancelAttack(now);
        EndObjectWalks(now);
        var from = Walk.Cell(now);
        var sent = StartPlayerAction(from.X, from.Y, use.TargetId is null ? from.X + use.X : use.X, use.TargetId is null ? from.Y + use.Y : use.Y, use.SkillId, use.Flags);
        NoteActionTiming(use.SkillId, now, RideClipSeconds("DismountMinion") ?? 0);
        return [sent, .. EndRide(now)];
    }

    // The Rhoa's creation data: whose it is, without which the client takes no click on it, and the player on it when he arrives riding.
    private MonsterObjectPoe2 WithRider(MonsterObjectPoe2 minion, Minion m) => !RhoaRide || !SummonedAsRhoa(m) ? minion
        : minion with { Owner = PlayerId, Rider = Boards(m) ? PlayerId : null };

    // Before it is in the list of deployed objects, which IsRhoa asks.
    private bool SummonedAsRhoa(Minion m) => (SkillKind(m.SkillId)?.Gem.Effect ?? GemOf(m.SkillId)?.Gem.Effect)?.MinionType == RhoaMinionType;

    private bool Boards(Minion m) => RhoaRide && ArrivesRiding && !_arrivedRiding && RidingSet() == _weaponSet && SummonedAsRhoa(m);

    private IEnumerable<byte[]> Board(Minion m, double now)
    {
        if (!Boards(m)) return [];
        _arrivedRiding = true;
        return Ride(m, now);
    }
}
