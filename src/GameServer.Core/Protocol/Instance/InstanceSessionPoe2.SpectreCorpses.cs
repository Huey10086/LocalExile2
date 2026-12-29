using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private static bool IsSpectreDetonation(MonsterMove x) => x is
        { Kind: MonsterMoveKind.DetonateDead, Active: "monster_detonate_dead_area", Corpses.Count: > 0,
          CarriesItself: false, Damage.Max: > 0 };

    // Reuse the monster explosion's own search, radius, count and fuse. An allied spectre may not
    // use a unique, a dormant object or the player's living Sacrifice minions in place of a corpse.
    private bool SpectreCanConsume(int j) => UsableCorpse(j) && (_dormant.Length <= j || !_dormant[j]);

    private (int X, int Y)? SpectreCorpse(Minion m, MonsterMove x, (int X, int Y) at, (int X, int Y) aim, double now)
    {
        double radius = x.Corpses!.RadiusCells * MinionReach(m);
        if (Distance(at, aim) > x.MaxCells + radius) return null;
        (int X, int Y)? best = null;
        double near = double.PositiveInfinity;
        for (int j = 0; j < _monsters.Count; j++)
        {
            if (!SpectreCanConsume(j)) continue;
            var cell = CorpseCell(j, now);
            double d = Distance(cell, aim);
            if (d > radius || d >= near || Distance(cell, at) > x.MaxCells || !ShotLineClear(at, cell)) continue;
            (best, near) = (cell, d);
        }
        return best;
    }

    private List<byte[]> SpectreDetonates(Minion m, MonsterMove x, (int X, int Y) aim, double now)
    {
        var blast = x.Corpses!;
        var corpses = Enumerable.Range(0, _monsters.Count).Where(SpectreCanConsume)
            .Select(j => (Index: j, Cell: CorpseCell(j, now)))
            .Where(c => Distance(c.Cell, aim) <= blast.SearchCells && ShotLineClear(aim, c.Cell))
            .OrderBy(c => Distance(c.Cell, aim)).Take(blast.Count).ToList();
        double radius = blast.RadiusCells * MinionReach(m);
        foreach (var (j, cell) in corpses)
        {
            if (!_usedCorpses.Add(j)) continue;
            double life = _monsters[j].Object.Life;
            int extra = (int)(life * blast.LifePercent / 100);
            Schedule(now + blast.FuseSeconds(life, _monsters[j].LevelStats?.Life ?? 0), t =>
            {
                var targets = Enumerable.Range(0, _monsters.Count).Where(i =>
                    MonsterTargetable(i, t) && InArea(i, cell, radius, t) && ShotLineClear(cell, MonsterCell(i, t))).ToList();
                var hit = As(m, x, () => MoveHits(m, x.HitEffect ?? x.Effect, targets,
                    (x.Damage.Min + extra, x.Damage.Max + extra), t, shown: true));
                hit.Add(RemoveWorldObject(MonsterId(j)));
                return hit;
            });
        }
        return [];
    }
}
