using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Blink (1.0): the Spirit gem's buff blink_reservation grants the flag dodge_roll_is_replaced_by_blink, and with it the client's
/// dodge key (0x1401ae5a0) uses the player's skill of the effect BlinkPlayer, the gem's second effect, in place of the roll. The
/// client asks the player's own stats for the flag (0x1401ae692), and the buff alone does not put it there: with the buff shown it
/// still rolled (live 2026-12-27). So the server sends it with the player's stats, <see cref="DodgeReplacements"/>, and the
/// gem gives that skill beside its reservation (<see cref="HandRules"/>); it has the cooldown, the way (blink_travel_distance)
/// and the search radius of the gem's level.
/// <para>Its action (vtable 0x1436bb048) moves the player at its clip's contact, which is the clip's start (0x141cc4bf0). Where to is
/// each side's own reckoning, <see cref="BlinkPlace"/>. The client's bound on the difference in height (the action's +0x528) is
/// not modelled: the server's walk map has no heights.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string BlinkEffect = "BlinkReservationPlayer";

    // The flags (Stats rows + 1) of the reservations that take the place of the dodge roll. BuffDefinitions' GrantedFlags of their buffs.
    private static readonly Dictionary<string, (string Id, uint Key)> DodgeReplacements = new()
    {
        [BlinkEffect] = ("dodge_roll_is_replaced_by_blink", 0x481du),
        [BlitzEffect] = ("dodge_roll_is_replaced_by_black_powder_blitz", 0x5855u),
        [QueenEffect] = ("dodge_roll_is_replaced_by_locusts", 0x6943u),   // the dodge key still rolls with it (InstanceSessionPoe2.QueensProcession.cs)
    };

    // "While active, replaces your dodge roll": Sands of Silk's Sand Blink and Nightwalker's Shadowstep reserve nothing. Each has a buff
    // blink_fake_reservation_* with Blink's flag, and the dodge key takes the skill by the item's own stat (0x1401ae6c7, Shadowstep first,
    // then 0x1401ae7cc). That the buff is on for as long as the item is worn is inferred.
    internal static readonly (string Effect, string Buff, string Id, uint Key)[] WornBlinks =
        [("BlinkSandPlayer", "blink_fake_reservation_sand", "unique_blink_sand", 0x55f5u), ("ShadowstepPlayer", "blink_fake_reservation_shadow", "unique_shadowstep", 0x6f1du)];

    // Without one of these taken back the client would look for a skill that is gone, and neither blink nor roll.
    private static readonly HashSet<uint> DodgeFlags = [.. DodgeReplacements.Values.Select(r => r.Key), .. WornBlinks.Select(b => b.Key)];

    private IEnumerable<byte[]> WornBlinksTick(double now)
    {
        var sent = new List<byte[]>();
        foreach (var blink in WornBlinks)
        {
            bool worn = ModSkillPlaces.Any(place => ModSkillOf(place)?.Gem.Effect.Id == blink.Effect);
            if (worn == _spiritStats.ContainsKey(blink.Buff)) continue;
            sent.AddRange(worn ? ShowBuff(PlayerId, blink.Buff, double.PositiveInfinity, now) : HideBuff(PlayerId, blink.Buff, now));
            var (flag, key) = DodgeReplacements[BlinkEffect];
            sent.AddRange(worn ? GiveSpiritStats(blink.Buff, now, (flag, key, 1), (blink.Id, blink.Key, 1)) : GiveSpiritStats(blink.Buff, now));
        }
        return sent;
    }

    // blink_travel_distance, blink_valid_placement_search_radius and active_skill_override_turn_duration_ms (Stats rows + 1).
    internal static readonly (uint Key, string Id)[] BlinkRecordStats =
        [(0x45a9u, "active_skill_override_turn_duration_ms"), (0x481eu, "blink_travel_distance"), (0x481fu, "blink_valid_placement_search_radius")];

    private static IEnumerable<(uint Key, int Value)> BlinkStats(HandSkill hand)
    {
        var stats = SkillCooldownPoe2.SkillStats(hand.Effect, hand.Level);
        return BlinkRecordStats.Where(s => stats.ContainsKey(s.Id)).Select(s => (s.Key, stats[s.Id]));
    }

    // The direction (0x141cc4a80): the direction walk's, else towards the action's target, which the client cuts as the roll's (the
    // action has no range either, 0x141c1dfb0), else the facing.
    private IEnumerable<byte[]> BlinkAway(SkillCastPoe2 cast, double now)
    {
        if (cast.Gem is not { } gem || _playerLife <= 0) return [];
        var stats = SkillCooldownPoe2.SkillStats(gem, cast.Level);
        var from = Walk.Cell(now);
        (double X, double Y) way = Walk.Walking ? Walk.Direction : cast.Aim != (0, 0) ? RollAim(cast.Aim.X, cast.Aim.Y) : _actionFacing;
        double length = Math.Sqrt(way.X * way.X + way.Y * way.Y);
        if (length <= 0) return [];
        way = (way.X / length, way.Y / length);
        _actionFacing = ((int)Math.Round(way.X * 100), (int)Math.Round(way.Y * 100));
        int distance = stats.GetValueOrDefault("blink_travel_distance");
        var to = BlinkPlace(from, (from.X + RoundUp(way.X * distance), from.Y + RoundUp(way.Y * distance)),
            stats.GetValueOrDefault("blink_valid_placement_search_radius"));
        Walk.SetCell(to.X, to.Y, now);
        // Its clip then takes him on, 27.5 cells in 0.75 s, as an attack's does (seen in the real client with Sand Blink and Shadowstep, 2026-12-27).
        MoveByClip(gem.Effect.Id, now, cast.Seconds, to, ((int)Math.Round(way.X * 100), (int)Math.Round(way.Y * 100)));
        return [];
    }

    /// <summary>The gems' own blinks: Sand Blink and Shadowstep have Blink's action (ActionTypes 22231) and no reservation.</summary>
    public static readonly string[] BlinkGems = ["BlinkSandPlayer", "ShadowstepPlayer"];

    private IEnumerable<byte[]> CastBlink(SkillCastPoe2 cast)
    {
        double contact = PlayerContacts(cast.Gem!.Effect.Id, cast.SkillId, cast.Seconds) is [var first, ..] ? first : 0;
        Schedule(cast.Start + contact, t => BlinkAway(cast, t), cancellable: true);
        return [];
    }

    /// <summary>Where a blink at a cell ends (0x141cc4bf0). The place nearest to that cell (<see cref="BlinkRoom"/>), if nothing a
    /// projectile stops at is between, or if the walk there is at most 1.1 times the straight way. Else the player goes along the
    /// line as far as a projectile would, to a place near its end or the last free cell on it: over a gap, not through a wall.</summary>
    internal (int X, int Y) BlinkPlace((int X, int Y) from, (int X, int Y) goal, int radius)
    {
        var open = ShotOpen();
        bool Clear((int X, int Y) a, (int X, int Y) b) => open is null || open(a.X, a.Y) && LineCells(a, b).All(c => open(c.X, c.Y));
        if (BlinkRoom(goal, radius, Clear) is { } place)
        {
            if (Clear(from, place)) return place;
            if (_walkArea is not null && PlayerPath(from, place, []) is { Count: > 1 } path)
            {
                double walk = 0;
                for (int i = 1; i < path.Count; i++) walk += Distance(path[i - 1], path[i]);
                if (Distance(from, place) * 1.1 >= walk) return place;
            }
        }
        var (last, free) = (from, from);
        foreach (var cell in LineCells(from, goal))
        {
            if (open?.Invoke(cell.X, cell.Y) == false) break;
            last = cell;
            if (_playerWalkable?.Invoke(cell.X, cell.Y) != false) free = cell;
        }
        return BlinkRoom(last, Math.Min(radius, (int)Distance(last, free)), Clear) ?? free;
    }

    // The first free cell round a cell with a clear line to it, ring by ring, each from its lowest row and column (0x141cc4610).
    private (int X, int Y)? BlinkRoom((int X, int Y) at, int radius, Func<(int X, int Y), (int X, int Y), bool> clear)
    {
        for (int ring = 0; ring < radius; ring++)
            for (int y = -ring; y <= ring; y++)
                for (int x = -ring; x <= ring; x += Math.Abs(y) == ring ? 1 : 2 * ring)
                {
                    (int X, int Y) cell = (at.X + x, at.Y + y);
                    if (_playerWalkable?.Invoke(cell.X, cell.Y) != false && clear(cell, at)) return cell;
                }
        return null;
    }
}
