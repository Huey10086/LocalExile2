using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Impact Shockwave: "Supported Skills cause an Aftershock when they Heavy Stun an enemy, Damaging other enemies within {0} metre.
// Aftershocks caused this way cannot Stun."
public sealed partial class InstanceSessionPoe2
{
    private const string ShockwaveRadius = "support_impact_shockwave_base_non_slam_aftershock_on_heavy_stun_radius";

    // An increase that leaves no stun build-up whatever adds to it.
    private const int NoStunBuildup = -1_000_000;

    // The last hit of a supported skill on each monster.
    private readonly Dictionary<int, (AttackUse Use, int Set, int Minimum, int Maximum)> _shockwaveHits = [];

    private void NoteShockwaveHit(int i, AttackUse? use, int set, int minimum, int maximum)
    {
        if (use is { StunsNot: false } && use.Modifiers.Stat(ShockwaveRadius) > 0) _shockwaveHits[i] = (use, set, minimum, maximum);
        else _shockwaveHits.Remove(i);
    }

    // The i-th monster is stunned heavily: the aftershock of the hit that did it, where it stands, after an aftershock's usual delay
    // (inferred: the client's action for it was not read), with the damage of that hit (KeywordPopups Aftershock).
    private void ImpactShockwave(int i, (AttackUse Use, int Set, int Minimum, int Maximum) hit, double now)
    {
        _shockwaveHits.Remove(i);
        var centre = MonsterCell(i, now);
        double radius = AreaCells(hit.Use.Modifiers.Stat(ShockwaveRadius), hit.Use.Modifiers.RadiusMultiplier) + AreaSlack;
        var use = hit.Use with { StunsNot = true };
        Schedule(now + AftershockDelayMs / 1000.0, t =>
        {
            var sent = new List<byte[]>();
            if (_playerLife <= 0) return sent;
            for (int k = 0; k < _monsters.Count; k++)
                if (k != i && _monsterLife[k] > 0 && InArea(k, centre, radius, t))
                    sent.AddRange(HitMonster(k, hit.Minimum, hit.Maximum, 0, centre, melee: false, t, use, hit.Set));
            return sent;
        });
    }
}
