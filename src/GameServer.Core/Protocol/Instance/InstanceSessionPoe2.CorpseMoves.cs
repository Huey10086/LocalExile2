using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Where a monster's corpse goes: the client moves the body along its death clip (the clip's move events, or its root motion), and tells nobody.
/// Measured at the client (2026-12-27): of 88 bodies of one mass death 73 went the clip's whole way, 82 of the 87 that moved in the clip's
/// direction from their facing. No message changes: only the server's own corpse searches ask the new place. The drops stay at the cell of the death.
/// <para>Which row of Animation.dat it plays (read, build 27491293, the Actor's death handler 0x142222720): DeathWhileMoving when it moves, else the row by
/// the side of the blow or by the pose of a heavy stun when a hit's angle (Actor +0x468, for one frame) is set, else Death; Death too for a row the type has
/// no clip of. On the official server (2026-12-27, 1.0.1) it always was: every werewolf and urchin fell by the side or running; the "Death" ones are kinds without a
/// DeathWhileMoving. With ours it never was (over 1000 bodies): the client played the hit (0x1cd) about 0.1 ms after the death though it came first on
/// the wire; watched in memory, 0 of 11 fell by the side with the hit first, 12 of 12 with the life at 0 (0x1cf) first (<see cref="DeathsBySide"/>).
/// The official server sends the hit first always; its hits have a place in the client's frame, and one of a projectile has it here too and stays in front, its death at a later step
/// (<see cref="HitPlacesPoe2"/>).</para>
/// <para>A boss dies by the same rule, but its corpse is not followed: no skill of the player's can use a unique's.</para>
/// <para>A pool of several clips is not followed: the death's request carries no seed (0x142222d30), so the client draws by itself.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether corpses go the way of their death clip (env <c>Game_POE2_CORPSE_MOVES</c>, on unless "0").</summary>
    public bool CorpseMovesOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CORPSE_MOVES") != "0";

    /// <summary>Whether a blow goes out behind the death it causes, so that the client lets the body fall by its side (env <c>Game_POE2_DEATHS_BY_SIDE</c>,
    /// on unless "0").</summary>
    public static bool DeathsBySide { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DEATHS_BY_SIDE") != "0";

    // The last blow played now on a monster, without a place in the frame, goes behind the life at 0 that follows it in the same batch. Not on the player: only monsters were watched.
    internal static IReadOnlyList<byte[]> BlowsAfterDeaths(IReadOnlyList<byte[]> batch, uint player = 0)
    {
        if (!DeathsBySide) return batch;
        List<byte[]>? moved = null;
        for (int i = 0; i < batch.Count; i++)
        {
            if (!InstanceCombatPoe2.IsDeath(batch[i], out uint dead) || dead == player) continue;
            var list = moved ?? [.. batch];
            int at = -1;
            for (int j = 0; j < i; j++) if (InstanceSkillsPoe2.PlayedNowOn(list[j]) == dead) at = HitPlacesPoe2.IsPlaced(list[j]) ? -1 : j;
            if (at < 0) continue;
            var blow = list[at];
            list.RemoveAt(at);
            list.Insert(i, blow);     // the death moved up by one
            moved = list;
        }
        return moved ?? batch;
    }

    // The side a standing monster falls to: the blow's direction against its facing, as the client's death handler reads them.
    internal static string DeathRow(byte hitAngle, double facing)
    {
        double a = ((hitAngle / 256.0 * 360 - (facing * 180 / Math.PI + 90) + 180) % 360 + 360) % 360;
        return a is <= 45 or > 315 ? "DeathBackward" : a <= 135 ? "DeathRight" : a <= 225 ? "DeathForward" : "DeathLeft";
    }

    private const double CorpseStep = 1 / 30.0;
    private const int FarAhead = 10_000;

    /// <summary>Where the i-th monster's corpse lies; a living monster's own cell.</summary>
    public (int X, int Y) CorpseCell(int i, double now)
    {
        var cell = MonsterCell(i, now);
        if (!CorpseMoved(i)) return cell;
        foreach (var (at, there) in _monsterStates[i].CorpseWay!)
        {
            if (at > now) break;
            cell = there;
        }
        return cell;
    }

    /// <summary>The corpses within <paramref name="cells"/> of a cell that nothing has used yet.</summary>
    internal List<int> CorpsesWithin((int X, int Y) centre, double cells, double now) =>
        [.. Enumerable.Range(0, _monsters.Count).Where(j => _monsterLife[j] <= 0 && !_usedCorpses.Contains(j) && !(_dormant.Length > j && _dormant[j])
            && Distance(CorpseCell(j, now), centre) <= cells)];

    /// <summary>A monster's skill takes the corpse: nothing else can use it from now on.</summary>
    internal void TakeCorpse(int j) => _usedCorpses.Add(j);

    internal byte[] RemoveCorpse(int j) => RemoveWorldObject(MonsterId(j));

    private bool CorpseMoved(int i) => CorpseMovesOn && _monsterLife[i] <= 0 && _monsterStates[i].CorpseWay is not null;

    // The way it last walked, or its last action's aim (the client turns an object to both).
    private void TurnsTo(int i, double dx, double dy)
    {
        if (dx != 0 || dy != 0) _monsterStates[i].Facing = Math.Atan2(dy, dx);
    }

    private void CorpseGoes(int i, double now)
    {
        var s = _monsterStates[i];
        s.CorpseWay = null;
        if (!CorpseMovesOn || !Poe2AnimationClips.Enabled || _bosses.ContainsKey(i) || _monsters[i].Variety is not { } v) return;
        double facing = s.ClipMove is { Done: false } run ? run.Move.Facing : s.Facing ?? _monsters[i].Object.Rotation - Math.PI / 2;
        bool walks = s.Walk.Walking && !s.Walk.Paused(now);
        string key = walks ? "DeathWhileMoving" : "Death";
        if (!walks && DeathsBySide && _trackedHits.TryGetValue(i, out var blow) && blow.At == now && InstanceSkillsPoe2.AngleOf(blow.Hit) is { } angle)
        {
            if (MonsterHeavyStunned(i, now)) return;    // its own rows by the pose, not followed
            string side = DeathRow(angle, facing);
            if (_monsters[i].VarietyId is { } type && AnimationClips.PlayedKey(type, side) == side) key = side;
        }
        if (AnimationClips.OnlyClip(Stanced(i, key), key, _monsters[i].Object.Model) is not { } clip) return;
        var at = MonsterCell(i, now);
        (int X, int Y) aim = (at.X + (int)Math.Round(Math.Cos(facing) * FarAhead), at.Y + (int)Math.Round(Math.Sin(facing) * FarAhead));
        var move = new Poe2ClipMove(clip, at, aim, BossScale(i));
        if (!move.Goes) return;
        var lands = MonsterLands(i);
        var bodies = MonsterBodiesEnabled ? BodiesRound(i, now) : [];     // where they are at its death
        int size = MonsterBody(i).Size;
        var way = new List<(double At, (int X, int Y) Cell)>();
        for (double t = CorpseStep; t < clip.Length / 1000.0 + CorpseStep && !move.Over; t += CorpseStep)
        {
            var before = move.Cell;
            move.Step(CorpseStep, aim, (here, there, stops) =>
                !(stops is "Everything" or "Terrain" && lands is not null && !lands(there.X, there.Y))
                && !(stops is "Everything" or "ObjectsOnly" && Poe2Bodies.WalkUntilBlocked([here, there], size, bodies)[^1] != there));
            if (move.Cell != before) way.Add((now + t, move.Cell));
        }
        if (way.Count > 0) s.CorpseWay = way;
    }
}
