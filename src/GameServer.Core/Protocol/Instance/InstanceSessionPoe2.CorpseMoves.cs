using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Where a monster's corpse goes: the client moves the body along its death clip (the clip's move events, or its root motion), and tells nobody.
/// Measured at the client (2026-12-27): of 88 bodies of one mass death 73 went the clip's whole way, 82 of the 87 that moved in the clip's
/// direction from their facing. No message changes: only the server's own corpse searches ask the new place. The drops stay at the cell of the death.
/// <para>Which row of Animation.dat it plays: DeathWhileMoving when it moves, else Death. The client can do more (read, build 27491293, the Actor's
/// death handler 0x142222720): when a hit's angle (Actor +0x468) is still set, the row by the side of the blow or by the pose of a heavy stun.
/// Measured, it never is with our messages: of over 1000 bodies seen none played one of those rows, among them the 48 that stood in one fight with a bow. Where
/// the angle is lost between our hit (0x1cd) and the life at 0 (0x1cf) that follows it in the same send is not found.</para>
/// <para>A boss dies by the same rule, but its corpse is not followed: no skill of the player's can use a unique's.</para>
/// <para>A pool of several clips is not followed: the death's request carries no seed (0x142222d30), so the client draws by itself.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether corpses go the way of their death clip (env <c>Game_POE2_CORPSE_MOVES</c>, on unless "0").</summary>
    public bool CorpseMovesOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CORPSE_MOVES") != "0";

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
        string key = s.Walk.Walking ? "DeathWhileMoving" : "Death";
        if (AnimationClips.OnlyClip(v.Id, key, _monsters[i].Object.Model) is not { } clip) return;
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
