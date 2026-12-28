using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The town portal (PORTING-POE2.md, "Town portal"; <see cref="TownPortalPoe2"/>, <see cref="Poe2TownPortals"/>).
/// <list type="bullet">
/// <item>The HUD's "Create a Portal to Town" (C→S 0xd0), which costs nothing, or a Portal Scroll used from the main inventory
/// (C→S 0x70; one is spent; only old saves hold any) outside a town: the player casts BasicTownPortal (S→C 0x1c8, skill <see cref="TownPortalPoe2.CastSkillId"/>)
/// and at its contact (1.5 s) a portal opens beside the player (0x2f7 MultiplexPortal, then 0xb2 with the act's town),
/// replacing the character's previous one.</item>
/// <item>The town shows the portal back at its first TownPortal marker (0xb2 with the area it came from).</item>
/// <item>A click on a portal (C→S 0x1a5 on its object) walks there; then the field portal leads to the town, arriving by
/// the portal back, and the portal back leads into the same instance, arriving at the portal, which closes.</item>
/// <item>Entering the portal's own area and instance again (by waypoint, by an exit) shows it standing.</item>
/// </list>
/// The 0xb2 list goes <see cref="ListSeconds"/> after the create and again <see cref="RelistSeconds"/> later: the client
/// handles a list at once while a create waits for its world frame, so a list in the same read as the create is lost
/// (PoE1's 0x8f, live 2026-11-12). A portal that already stands is listed once before its create too, so it shows idle
/// instead of playing its opening.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the town portal is served (Game_POE2_TOWN_PORTAL, on unless 0). Off, C→S 0xd0 is framed and
    /// ignored as before.</summary>
    public bool TownPortalOn { get; init; }

    /// <summary>Whether the portal waits for the BasicTownPortal cast (the 0x1c8 and its 1.5 s contact; on unless
    /// Game_POE2_PORTAL_CAST=0); off, the portal opens at once.</summary>
    public bool TownPortalCast { get; init; } = true;

    /// <summary>The MultiplexPortal type the portals are created with (Game_POE2_PORTAL_TYPE, default 1 Player, PoE1's
    /// Portal Scroll portal; 5 is "Camp Teleport", labelled with the area and the owner).</summary>
    public byte TownPortalType { get; init; } = PortalObjectPoe2.PlayerPortal;

    /// <summary>The portals' owner: the name the client's portal list gets.</summary>
    public string? PortalCharacter { get; init; }

    /// <summary>What the portals are kept by (<see cref="Poe2TownPortals"/>): the character's id, else its name.</summary>
    public string? PortalKey { get => field ?? PortalCharacter; init; }

    /// <summary>This area's instance (Auth's id): the portal opened here leads back into it.</summary>
    public ulong PortalInstance { get; init; }

    /// <summary>Where the portal back stands in this area when it is a town (its first TownPortal marker), or null.</summary>
    public (int X, int Y, float Rotation)? TownPortalSpot { get; init; }

    /// <summary>Town portal lines for the Gateway's log.</summary>
    public Action<string>? PortalLog { get; set; }

    /// <summary>The portal the player is leaving through (set with the change area): the instance to enter (0: any) and
    /// where to arrive (null: by the destination's portal back), else null.</summary>
    public PortalTravel? LeavingByPortal { get; private set; }

    /// <summary>A transfer through a portal: the destination's <paramref name="Instance"/> (0 for the default choice) and
    /// the cell to arrive at (null: by the town's portal back).</summary>
    public sealed record PortalTravel(ulong Instance, (int X, int Y)? ArriveAt);

    public const double ListSeconds = 0.1, RelistSeconds = 0.6;

    /// <summary>PortalBase.ot's Positioned object_size and its InteractionAction's interaction_distance_override.</summary>
    public const int PortalObjectSize = 1, PortalInteractionDistance = 20;

    /// <summary>Cells from a portal that are always within its interaction's range.</summary>
    public const int PortalReach = 2;

    // A portal back holds the open portal it was shown for.
    private sealed record StandingPortal(uint Id, int X, int Y, ushort LeadsTo, bool Back, Poe2TownPortals.Open? Open = null);

    private StandingPortal? _portal;
    private double? _portalContactAt;
    private double _portalCastUntil;   // presses before this are ignored (the cast's lock_cancelling end)
    private bool _portalEntered;
    private readonly List<(double At, uint Id)> _portalLists = [];
    // Started: the 0x1c8 the client walks by, as the exit's (PendingExit).
    private (uint Id, GroundWay Way, byte[] Started)? _portalWalk;

    /// <summary>The portal standing in this area for the player (its object id, cell, where it leads), or null.</summary>
    public (uint Id, int X, int Y, ushort LeadsTo)? TownPortal
    {
        get { lock (_lock) return _portal is { } p ? (p.Id, p.X, p.Y, p.LeadsTo) : null; }
    }

    private IReadOnlyList<byte[]>? HandleTownPortal(ReadOnlySpan<byte> message, double now)
    {
        if (!TownPortalOn) return null;
        if (TownPortalPoe2.IsCreate(message)) return BeginTownPortal(now, scroll: null);
        if (InstanceFlasksPoe2.ReadUseFlask(message) is { } use && use.InventoryId == _mainInventory.InventoryId
            && _mainInventory.Find(use.ItemId) is { } item
            && _itemTypesByHash.GetValueOrDefault(item.Item.TypeHash)?.Id == TownPortalPoe2.PortalScrollType)
            return BeginTownPortal(now, scroll: item.Id);
        if (InstanceSkillsPoe2.ReadUseSkill(message, out _) is { TargetId: { } target } click && _portal is { } p && target == p.Id)
            return BeginPortalWalk(p, click, now);
        return null;
    }

    // 0xd0 or a Portal Scroll: the cast, the portal at its contact.
    private IReadOnlyList<byte[]> BeginTownPortal(double now, uint? scroll)
    {
        string how = scroll is null ? "0xd0" : "Portal Scroll";
        if (CampLocked || LeavingTo is not null || _playerLife <= 0 || _portalContactAt is not null) return [];
        if (now < _portalCastUntil)
        {
            PortalLog?.Invoke($"{how}: ignored, the cast is still locked ({_portalCastUntil - now:0.00} s left)");
            return [];
        }
        if (Poe2TownPortals.TownFor(_area, _waypoints) is not { } town)
        {
            PortalLog?.Invoke($"{how}: no portal from {_area?.Id ?? "this area"} (a town, or no town of its act is served)");
            return [];
        }
        var sent = new List<byte[]>();
        if (scroll is { } id && _mainInventory.Take(id, 1) is { } taken)
        {
            sent.Add(taken);
            ItemsChanged();
        }
        CancelAttack(now);
        EndObjectWalks(now);
        _portalWalk = null;   // one already due too
        var (x, y) = Walk.Cell(now);
        Walk.Place(x, y, now);
        _portalContactAt = now + (TownPortalCast ? TownPortalPoe2.ContactSeconds : 0);
        _portalCastUntil = TownPortalCast ? now + TownPortalPoe2.CastLockSeconds : 0;
        PortalLog?.Invoke($"{how}: casting a portal to {town.Id} at ({x}, {y})");
        if (TownPortalCast)
            sent.Add(StartPlayerAction(x, y, x, y, TownPortalPoe2.CastSkillId, MonsterActionFlags));
        return sent;
    }

    // A click on the portal: the approach (the use's echo with the portal as its target), the transfer when it is reached.
    private IReadOnlyList<byte[]> BeginPortalWalk(StandingPortal p, UseSkillPoe2 use, double now)
    {
        if (LeavingTo is not null || _playerLife <= 0) return [];
        CancelAttack(now);
        EndObjectWalks(now);
        (_approach, _held) = (null, null);
        var from = Walk.Cell(now);
        var started = StartPlayerAction(from.X, from.Y, p.X, p.Y, use.SkillId, use.Flags, p.Id);
        _portalWalk = (p.Id, WayInto(from, (p.X, p.Y),
            cell => InInteractionRange(cell, (p.X, p.Y), PortalObjectSize, PortalInteractionDistance), now), started);
        return [started];
    }

    // A move or another action drops the approach to a portal, the walk estimate where it has brought the player by now
    // (as CancelPickup).
    private void CancelPortalWalk(double now)
    {
        if (_portalWalk is not { } w || now >= w.Way.Arrive) return;
        PlaceOn(w.Way, now);
        _portalWalk = null;
    }

    private IEnumerable<byte[]> TownPortalTick(double now)
    {
        if (!TownPortalOn) yield break;
        if (!_portalEntered)
        {
            _portalEntered = true;
            foreach (var m in StandingPortalOnEntry(now)) yield return m;
        }
        if (_portalContactAt is { } at && now >= at)
        {
            _portalContactAt = null;
            foreach (var m in OpenTownPortal(now)) yield return m;
        }
        for (int i = _portalLists.Count - 1; i >= 0; i--)
        {
            if (now < _portalLists[i].At) continue;
            uint id = _portalLists[i].Id;
            _portalLists.RemoveAt(i);
            if (_portal is { } p && p.Id == id) yield return ListPortal(p);
        }
        if (_portalWalk is not { } w) yield break;
        if (_playerLife <= 0 || PlayerStunBlocks(now))
        {
            _portalWalk = null;
            yield break;
        }
        PlaceOn(w.Way, now);
        if (now >= w.Way.Arrive)
        {
            _portalWalk = null;
            if (_playerLife > 0 && _portal is { } p && p.Id == w.Id)
            {
                if (Reached(w.Way, (p.X, p.Y), PortalObjectSize, PortalInteractionDistance) && TakePortal(p) is { } change) yield return change;
            }
        }
    }

    // The portal the character has open, on entering: in its own area and instance it stands again; in the town it
    // leads to, the portal back stands at the town's marker.
    private IEnumerable<byte[]> StandingPortalOnEntry(double now)
    {
        if (Poe2TownPortals.Of(PortalKey) is not { } open || _area is null) yield break;
        StandingPortal p;
        if (open.Area == _area.Hash && open.Instance == PortalInstance && !_area.Town)
            p = new(NewObjectId(), open.X, open.Y, open.Town, Back: false);
        else if (open.Town == _area.Hash && TownPortalSpot is { } spot)
            p = new(NewObjectId(), spot.X, spot.Y, open.Area, Back: true, open);
        else yield break;
        _portal = p;
        float rotation = p.Back && TownPortalSpot is { } s ? s.Rotation : 0;
        PortalLog?.Invoke($"{(p.Back ? "the portal back" : "the town portal")} 0x{p.Id:x} stands at ({p.X}, {p.Y}), to 0x{p.LeadsTo:x4}");
        yield return ListPortal(p);   // before its create: it shows idle, not opening
        yield return InstanceProtocolPoe2.CreateObject(p.Id, InstanceEntities.ObjectTypeHash(PortalObjectPoe2.MetadataPath),
            new PortalObjectPoe2(p.X, p.Y, TownPortalType, rotation).Blob());
        _portalLists.Add((now + ListSeconds, p.Id));
        _portalLists.Add((now + ListSeconds + RelistSeconds, p.Id));
    }

    // The cast's contact: the portal beside the player (3 cells east when walkable, as PoE1's), the old one closed.
    private IEnumerable<byte[]> OpenTownPortal(double now)
    {
        if (LeavingTo is not null || _playerLife <= 0 || _area is null || PortalKey is not { } key
            || Poe2TownPortals.TownFor(_area, _waypoints) is not { } town) yield break;
        if (_portal is { } old)
        {
            yield return TownPortalPoe2.List([new(old.Id, 0)]);
            yield return InstanceProtocolPoe2.RemoveObject(old.Id);
            _portal = null;
        }
        var (px, py) = Walk.Cell(now);
        var (x, y) = _walkable is { } walkable && !walkable(px + 3, py) ? (px, py) : (px + 3, py);
        var p = new StandingPortal(NewObjectId(), x, y, town.Hash, Back: false);
        _portal = p;
        Poe2TownPortals.Set(key, new(_area.Hash, PortalInstance, x, y, town.Hash)
        {
            FromMap = MapRun is null ? null : new(MapRun),
        });
        PortalLog?.Invoke($"town portal 0x{p.Id:x} opens at ({x}, {y}) of {_area.Id} instance {PortalInstance}, to {town.Id}");
        yield return InstanceProtocolPoe2.CreateObject(p.Id, InstanceEntities.ObjectTypeHash(PortalObjectPoe2.MetadataPath),
            new PortalObjectPoe2(x, y, TownPortalType, Look: PortalObjectPoe2.Opening).Blob());
        _portalLists.Add((now + ListSeconds, p.Id));
        _portalLists.Add((now + ListSeconds + RelistSeconds, p.Id));
    }

    private byte[] ListPortal(StandingPortal p) => TownPortalPoe2.List([new(p.Id, p.LeadsTo, PortalCharacter ?? "", Style: 0)]);

    // Through the portal: the field's leads to the town (arriving by its portal back), the town's back into the
    // instance it was opened in, at the portal, which then closes.
    private byte[]? TakePortal(StandingPortal p)
    {
        if (LeavingTo is not null) return null;
        if (p.Back)
        {
            // Only the click that closes it goes through. A portal taken or replaced since it was shown here, also by one
            // in another instance of the same area, leads nowhere and leaves the character's new portal open.
            if (p.Open is not { } open) return null;
            if (open.FromMap is not null || Poe2Areas.EndgameAreas.Any(a => a.Hash == open.Area))
            {
                if (!EndgameOn || EndgameCharacter is not { } who ||
                    Poe2Endgame.TakePortal(who, fromTown: (PortalKey, open)) is not { } map) return null;
                EnteringMap = map;
            }
            else if (!Poe2TownPortals.Close(PortalKey, open)) return null;
            (LeavingTo, LeavingAtWaypoint, LeavingByPortal) = (open.Area, false, new PortalTravel(open.Instance, (open.X, open.Y)));
            // Into the open map as /atlas enter does: its instance now, or the same level again when that one expired
            // (the Gateway's TransferPoe2Map).
            PortalLog?.Invoke($"back through the portal to 0x{open.Area:x4} instance {open.Instance} at ({open.X}, {open.Y}); the portal closes");
        }
        else
        {
            (LeavingTo, LeavingAtWaypoint, LeavingByPortal) = (p.LeadsTo, false, new PortalTravel(0, null));
            PortalLog?.Invoke($"through the town portal to 0x{p.LeadsTo:x4}");
        }
        return InstanceProtocolPoe2.ChangeArea(LeavingTo!.Value);
    }
}
