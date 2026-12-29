using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A tamed beast's projectiles, mortars, area attacks and spells (its kit's moves, <see cref="Poe2MonsterSkills.MoveOf"/>), fired and placed
/// as the wild monster's: the clip's contacts, the client's volley (<see cref="Poe2MonsterVolley"/>), its geometry shapes, its released
/// effects. They strike monsters in place of the player, with the types and stats of their own skill. A spell takes the monster spell
/// damage of the beast's level and rarity, without the monsters' share of it (DamageScalePercent), as its attacks do.
/// <para>A spectre (InstanceSessionPoe2.BindSpectre.cs) uses its projectile spells with a cooldown so, and nothing else of these.</para>
/// <para>Ours: when each is used (CompanionActs); that one volley strikes an enemy once.</para>
/// <para>For spectres only, also handles curse auras, cold, blood and tar grounds, and Soulrend. Not here: other grounds, summons, enrages and the dashes that are no
/// <see cref="CompanionMoveKind.Leap"/>.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Its ranged attack is among them unless it is the everyday one (a beast that attacks from afar).
    private IReadOnlyList<MonsterMove> BeastCasts(Minion m) => m.BeastCasts ??= m.Monster.Kit is { } kit && GemOf(m.SkillId)?.Gem.Effect.Id == TamedBeastEffect
        ? [.. kit.Moves.Where(x => x.Kind is MonsterMoveKind.Projectile or MonsterMoveKind.Mortar or MonsterMoveKind.Area && x.Damage.Max > 0
            && x.SkillId != kit.MeleeSkillId && !(m.Ranged && x.SkillId == kit.RangedSkillId) && x.SkillId != kit.Command?.SkillId && kit.CompanionMoves.All(o => o.SkillId != x.SkillId)
            && (x.Kind == MonsterMoveKind.Area || x.Shot is { DealsNothing: false, Volley: not null }))]
        : IsSpectre(m) && m.Monster.Kit is { } spells ? [.. spells.Moves.Where(x => IsCasterSpectre(m) && x.SkillId == spells.RangedSkillId && x is { Kind: MonsterMoveKind.Projectile, Shot: { DealsNothing: false, Volley: not null } } || Poe2MonsterSkills.SpectreSpell(x)
            && x.SkillId != spells.MeleeSkillId && !(m.Ranged && x.SkillId == spells.RangedSkillId) && x.SkillId != spells.Command?.SkillId)]
        : [];

    // What a spectre does in place of its everyday attack, or null: of its spells that are ready and reach the enemy any one, evenly (ours,
    // as the companions': the monsters' AI files are not in the client).
    private List<byte[]>? SpectreActs(Minion m, int best, (int X, int Y) at, double now)
    {
        if (best < 0 || BeastCasts(m) is not { Count: > 0 } casts) return null;
        var c = MonsterCell(best, now);
        double d = Distance(at, c);
        bool clear = ShotLineClear(at, c);
        var ready = casts.Where(x => now >= m.MovesReady.GetValueOrDefault(x.SkillId, double.NegativeInfinity) && CastReaches(x, d, 0, clear)).ToList();
        if (ready.Any(x => x.CooldownSeconds > 0)) ready.RemoveAll(x => x.CooldownSeconds <= 0);
        if (ready.Count > 0) return BeastUses(m, ready[_random.Next(ready.Count)], best, at, now);
        // One without an attack waits where it stands while its spells would reach.
        return IsCasterSpectre(m) && casts.Any(x => CastReaches(x, d, 0, clear)) ? [] : null;
    }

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

    private List<byte[]> BeastUses(Minion m, MonsterMove x, int target, (int X, int Y) at, double now,
        (int X, int Y)? corpseAim = null)
    {
        var sent = new List<byte[]>();
        if (m.Walk.Stop(now) is { } stop) sent.Add(SendWalk(m.Id, m.Walk, stop, now));
        var c = corpseAim ?? MonsterCell(target, now);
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
        if (corpseAim is not null && m.Spectre && IsSpectreDetonation(x))
        {
            Schedule(now + delay, t => Acts() ? SpectreDetonates(m, x, c, t) : []);
            return sent;
        }
        if (m.Spectre && IsSpectreGround(m, x))
        {
            Schedule(now + delay, t => Acts() ? SpectreGround(m, x, c, t) : []);
            return sent;
        }
        if (m.Spectre && IsFabricationAura(x))
        {
            Schedule(now + delay, t =>
            {
                if (Acts()) m.SpectreAura = (FabricationDebuff(x.Curse!), radius);
                return [];
            });
            return sent;
        }
        List<byte[]> Hits(IEnumerable<int> whom, double t) => As(m, x, () => m.Spectre && IsSpectreSoulrend(x)
            ? SpectreSoulrend(m, x, whom, t) : MoveHits(m, effect, whom, x.Damage, t, shown: true));
        IEnumerable<int> Round((int X, int Y) centre, double t) => [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, centre, radius, t))];
        if (x.Kind == MonsterMoveKind.Area)
        {
            if (m.Spectre && x.Effect == "EAAHarvestSpiderLacerate")
            {
                SpectreLacerate(m, x, c, now, more);
                return sent;
            }
            if (m.Spectre && swing is { Source: "contact", ContactsSeconds.Count: 1 } &&
                SpectreWavePart(m, x, out var trigger, out var wave) && (trigger.Origin != 3 || swing.ContactAt is not null))
            {
                Schedule(now + contacts[0], t =>
                {
                    if (Acts() && !m.Held) SpectreWaves(m, trigger, wave, c, swing.ContactAt, t, scale, more, Hits);
                    return [];
                });
                return sent;
            }
            Schedule(now + delay, t =>
            {
                if (!Acts()) return [];
                if (x.Released is { } released)
                {
                    Schedule(t + x.LandsAfterSeconds, landed => Hits(Round(c, landed), landed));
                    return ReleasedEffectObjects ? [ReleasedEffectObject(released, c, t)] : [];
                }
                if (x.Geometry is not { } shape) return Hits(Round(c, t), t);
                if (shape.WithMoreArea(AllyAreaModifier(m, t)).Place(MinionCell(m, t), c, scale) is not { } cast) return [];
                var hit = new HashSet<int>();
                foreach (var (after, band) in Poe2GeometryAttack.Steps(cast, more))
                    Schedule(t + after, s => Hits([.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i)
                        && Poe2GeometryAttack.Contains(cast, MonsterCell(i, s), MonsterBody(i).TargetingSize, band) && hit.Add(i))], s));
                return [];
            });
            return sent;
        }
        if (x.Shot?.Volley is not { } original) return sent;
        int linked = HolyRareStat(m, now, "number_of_additional_projectiles");
        var volley = linked > 0 ? original.WithMore?.Invoke(TamedProjectiles(m) + linked) ?? original : TamedVolley(m, original);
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
