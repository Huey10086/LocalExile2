using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A tamed beast's projectiles, mortars, area attacks and spells (its kit's moves, <see cref="Poe2MonsterSkills.MoveOf"/>), fired and placed
/// as the wild monster's: the clip's contacts, the client's volley (<see cref="Poe2MonsterVolley"/>), its geometry shapes, its released
/// effects. They strike monsters in place of the player, with the types and stats of their own skill. A spell takes the monster spell
/// damage of the beast's level and rarity, without the monsters' share of it (DamageScalePercent), as its attacks do.
/// <para>Ours: when each is used (CompanionActs); that one volley strikes an enemy once.</para>
/// <para>Not here: what does no damage itself (curses, grounds, summons, enrages, a Soulrend's damage over time) and the dashes that are no
/// <see cref="CompanionMoveKind.Leap"/>.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Its ranged attack is among them unless it is the everyday one (a beast that attacks from afar).
    private IReadOnlyList<MonsterMove> BeastCasts(Minion m) => m.BeastCasts ??= m.Monster.Kit is { } kit && GemOf(m.SkillId)?.Gem.Effect.Id == TamedBeastEffect
        ? [.. kit.Moves.Where(x => x.Kind is MonsterMoveKind.Projectile or MonsterMoveKind.Mortar or MonsterMoveKind.Area && x.Damage.Max > 0
            && x.SkillId != kit.MeleeSkillId && !(m.Ranged && x.SkillId == kit.RangedSkillId) && x.SkillId != kit.Command?.SkillId && kit.CompanionMoves.All(o => o.SkillId != x.SkillId)
            && (x.Kind == MonsterMoveKind.Area || x.Shot is { DealsNothing: false, Volley: not null }))]
        : [];

    // In range, as the wild monsters use them.
    private static bool CastReaches(MonsterMove x, double d, double reach, bool clear) =>
        x.FromReach ? d <= reach + x.MaxCells : d >= x.MinCells && d <= x.MaxCells && (clear || x.Kind != MonsterMoveKind.Projectile);

    // What it does counts as a spell or an attack.
    private static T As<T>(Minion m, MonsterMove x, Func<T> does)
    {
        bool had = m.Casts;
        m.Casts = x.Spell;
        try { return does(); }
        finally { m.Casts = had; }
    }

    private List<byte[]> BeastUses(Minion m, MonsterMove x, int target, (int X, int Y) at, double now)
    {
        var sent = new List<byte[]>();
        if (m.Walk.Stop(now) is { } stop) sent.Add(SendWalk(m.Id, m.Walk, stop, now));
        var c = MonsterCell(target, now);
        ushort sequence = NextActionSequence(m.Id);
        double more = As(m, x, () => MinionSpeedMore(m, now)), seconds = x.ActionSeconds / more, delay = x.DelaySeconds / more;
        var swing = ClockedSwing(m.Monster, x.Animation, at, c, (int)Math.Round(x.ActionSeconds * 1000), melee: false, sequence);
        if (swing is not null) (seconds, delay) = (swing.DurationSeconds / more, Math.Min(swing.ContactSeconds, swing.DurationSeconds) / more);
        IReadOnlyList<double> contacts = swing is { ContactsSeconds.Count: > 0 } ? [.. swing.ContactsSeconds.Select(t => t / more)] : [delay];
        IReadOnlyList<StrikePlace?> places = swing?.ContactsAt ?? [];
        if (swing is not null) MinionClipMoves(m, swing, at, c, more, sequence, now);
        (m.Hit, m.HitTarget, m.FreeAt) = (null, target, now + Math.Max(seconds, delay));
        m.ActionEnds = m.FreeAt;
        // An action longer than its cooldown: from its end, as the wild ones'.
        if (x.CooldownSeconds > 0)
            m.MovesReady[x.SkillId] = (m.FreeAt - now >= x.CooldownSeconds ? m.FreeAt : now) + x.CooldownSeconds / Math.Max(0.01, 1 + MinionStat(m, "minion_cooldown_recovery_+%") / 100.0);
        CountCast(m);
        sent.Add(InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, c.X, c.Y, x.SkillId, MonsterActionFlags, null, sequence));

        string effect = x.HitEffect ?? x.Effect;
        double scale = m.Monster.Variety is { ModelSizeMultiplier: > 0 } v ? v.ModelSizeMultiplier / 100.0 : 1, radius = x.RadiusCells * MinionReach(m);
        bool Acts() => m.Life > 0 && _minions.Contains(m);
        List<byte[]> Hits(IEnumerable<int> whom, double t) => As(m, x, () => MoveHits(m, effect, whom, x.Damage, t, shown: true));
        IEnumerable<int> Round((int X, int Y) centre, double t) => [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, centre, radius, t))];
        if (x.Kind == MonsterMoveKind.Area)
        {
            Schedule(now + delay, t =>
            {
                if (!Acts()) return [];
                if (x.Released is { } released)
                {
                    Schedule(t + x.LandsAfterSeconds, landed => Hits(Round(c, landed), landed));
                    return ReleasedEffectObjects ? [ReleasedEffectObject(released, c, t)] : [];
                }
                if (x.Geometry is not { } shape) return Hits(Round(c, t), t);
                if (shape.Place(MinionCell(m, t), c, scale) is not { } cast) return [];
                var hit = new HashSet<int>();
                foreach (var (after, band) in Poe2GeometryAttack.Steps(cast, more))
                    Schedule(t + after, s => Hits([.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i)
                        && Poe2GeometryAttack.Contains(cast, MonsterCell(i, s), MonsterBody(i).TargetingSize, band) && hit.Add(i))], s));
                return [];
            });
            return sent;
        }
        if (x.Shot?.Volley is not { } volley) return sent;
        int fired = 0;
        for (int n = 0; n < contacts.Count; n++)
        {
            var place = n < places.Count && places[n] is { } p ? ((float X, float Y)?)(p.X * (float)scale, p.Y * (float)scale) : null;
            Schedule(now + contacts[n], t =>
            {
                if (!Acts()) return [];
                var flights = volley.Fly(MinionCell(m, t), c, contacts.Count, fired, place, ShotOpen());
                fired += flights.Count;
                var struck = new HashSet<int>();
                foreach (var f in flights)
                {
                    if (x.Kind == MonsterMoveKind.Mortar) Schedule(t + f.Seconds, landed => Hits(Round(f.End, landed), landed));
                    else BeastShot(f, -1, t, volley.CollisionRadius, struck, Hits);
                }
                return [];
            });
        }
        return sent;
    }

    // One projectile from its k-th cell on, until a wall or an enemy that none of its volley has struck.
    private void BeastShot(Poe2MonsterVolley.Flight f, int k, double released, int radius, HashSet<int> struck, Func<IEnumerable<int>, double, List<byte[]>> hits)
    {
        // Before its first step: who holds the cell it is made in (Poe2Projectiles.StartTouches).
        double At(int step) => step < 0 ? released : released + f.Times[step];
        if (k >= f.Cells.Count) return;
        Schedule(At(k), now =>
        {
            var open = ShotOpen(radius);
            for (; k < f.Cells.Count; k++)
            {
                if (At(k) > now + 1e-9) { BeastShot(f, k, released, radius, struck, hits); return []; }
                var cell = k < 0 ? f.Start : f.Cells[k];
                if (k >= 0 && open?.Invoke(cell.X, cell.Y) == false) return [];
                int hit = Enumerable.Range(0, _monsters.Count).FirstOrDefault(i => MonsterTargetable(i, now) && !struck.Contains(i) && ProjectileTouches(i, cell, k < 0 ? Poe2Projectiles.StartRadius : radius, now), -1);
                if (hit < 0) continue;
                struck.Add(hit);
                return hits([hit], now);
            }
            return [];
        });
    }
}
