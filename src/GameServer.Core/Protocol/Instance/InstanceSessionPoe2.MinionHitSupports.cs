using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The supports of a minion gem that are not about minions: a support joins such a gem when it fits the gem's own types or those of
/// its minions' skills (ActiveSkills' minion types; IgnoreMinionTypes on the support says otherwise), so what it does to a hit, an
/// attack or a projectile it does to the minions' skills. Brutality on Skeletal Snipers changes their arrows' damage, Multishot gives
/// them more arrows, Pierce lets them go on. The player's own stats have no part in it.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The supports alone, with the types of what the minion does now; null for a totem, whose hits have the player's modifiers, and
    // without supports.
    private SkillModifiers? HitSupports(Minion m, bool area = false)
    {
        if (!SupportMechanicsPoe2.Minions || m.TotemRadius > 0 || m.SkillId == 0) return null;
        if (IsSquire(m)) return SquireSupports(m);   // those of the skill he uses
        m.HitSupports ??= GemOf(m.SkillId) is { } g ? SupportsPoe2.Modifiers(g.Gem, SupportsOf(g.Slot)) : new();
        if (m.HitSupports.Applied.Count == 0) return null;
        var types = m.HitSupports.SkillTypes;
        types.Clear();
        types.Add("Hit");
        types.Add(CastsSpells(m) ? "Spell" : "Attack");
        if (m.Ranged && Fires(m)) types.Add("Projectile");
        else if (!m.Ranged && !CastsSpells(m)) types.Add("Melee");
        if (m.Monster.Kit?.Own?.Is("Chains") == true) types.Add("Chains");
        if (area || m.Commanded || m.Monster.Kit?.Bomb is not null) types.Add("Area");
        return m.HitSupports;
    }

    // Whether what it does from afar is a projectile: a Storm Mage's Arc is none.
    private static bool Fires(Minion m) => m.Monster.Kit?.Own is not { } own || own.Is("Projectile");

    // The parts of its hit on the i-th monster with them: converted, gained, taken away, then each type's "more".
    private DamagePoe2 WithHitSupports(Minion m, int i, DamagePoe2 parts, double now)
    {
        var rolled = _minionRolled;
        _minionRolled = null;
        return m.Casting is null && HitSupports(m) is { } s
            ? s.Apply(parts with { Physical = parts.Physical * HeftShare(s, rolled) }, conditions: MinionHitConditions(m, i, now), pierced: _hitPierced) : parts;
    }

    // Elemental Penetration in a minion's gem is its hits' ("Supported Skills Penetrate {0}% Elemental Resistances"), as the player's skill has it.
    private int MinionPenetration(Minion m, DamageType t) => t is DamageType.Fire or DamageType.Cold or DamageType.Lightning
        && HitSupports(m) is { } s ? s.Stat("base_penetrate_elemental_resistances_%") : 0;

    // A roll of a minion's own damage, kept for its hit.
    private (int Least, int Most, int Rolled)? _minionRolled;

    private int MinionRoll(int least, int most)
    {
        int rolled = _random.Next(least, most + 1);
        _minionRolled = (least, most, rolled);
        return rolled;
    }

    // Heft: "{0}% more Maximum Physical Hit Damage". The least of a hit stays, so the same dice lie between it and the higher most.
    private static double HeftShare(SkillModifiers m, (int Least, int Most, int Rolled)? of) =>
        m.MaximumPhysicalMore == 0 || of is not ({ } least, var most, > 0 and var rolled) || most <= least ? 1
            : (least + (most * (1 + m.MaximumPhysicalMore / 100.0) - least) * (rolled - least) / (most - least)) / rolled;

    // What the hit meets, where the user is the minion; what a support asks of the player's own uses is not met.
    private HitConditionsPoe2 MinionHitConditions(Minion m, int i, double now)
    {
        int full = Math.Max(1, (int)_monsters[i].Object.Life);
        var met = new HitConditionsPoe2();
        if (_hitConditions is { } flight) met.UnionWith(flight);   // its projectile's fork, chain, pierce
        if (_monsterLife[i] <= full * LowLifeFraction) met.Add(SupportsPoe2.Conditions.TargetLowLife);
        if (_monsterLife[i] >= full) met.Add(SupportsPoe2.Conditions.TargetFullLife);
        if (m.Life <= m.MaximumLife * LowLifeFraction) met.Add(SupportsPoe2.Conditions.UserLowLife);
        long theirs = (long)_monsterLife[i] * m.MaximumLife, own = (long)m.Life * full;
        if (theirs != own) met.Add(theirs > own ? SupportsPoe2.Conditions.TargetMoreLife : SupportsPoe2.Conditions.TargetLessLife);
        met.Add(SupportsPoe2.Conditions.ElementalAilments, ElementalAilmentsOn(i, now));
        double metres = Distance(MinionCell(m, now), MonsterCell(i, now)) / AreaCells(10);
        met.Add(SupportsPoe2.Conditions.FarAway, Math.Clamp((metres - 3.5) / 3.5, 0, 1));
        met.Add(SupportsPoe2.Conditions.CloseBy, Math.Clamp((3.5 - metres) / 2.5, 0, 1));
        return met;
    }

    // ---- projectiles: additional ones, pierce, fork, chain ----

    // A shot whose supports make it more than one projectile, or let it go on after a hit: the client's fan round the aim
    // (Poe2Projectiles.Fan), each projectile striking the first monster on its way that no other of the volley has struck (one launch
    // has one hit list), then piercing, forking or chaining as the player's do (ProjectileContinuationPoe2). They leave at `released`.
    // False: a plain shot, which the caller lets land.
    private bool MinionVolley(Minion m, Poe2Monsters.Attack attack, (int X, int Y) from, (int X, int Y) aim, double released)
    {
        if (!m.Ranged || !Fires(m) || m.Healer || m.Spiritfire || m.Bolts is not null || m.Monster.Kit?.Bomb is not null) return false;
        // "Minions have {0:+d}% Surpassing chance to fire an additional Projectile", rolled for each shot.
        int more = m.TotemRadius > 0 ? 0 : Chances(PassiveStat("minion_chance_to_fire_1_additional_projectile_%_with_rollover"));
        var own = m.Monster.Kit?.Own;
        int granted = HolyRareStat(m, released, "number_of_additional_projectiles");
        int chains = HolyRareStat(m, released, "number_of_chains");
        if (TamedProjectiles(m) + granted is > 0 and var added && (own is null || !Poe2ProjectileCount.KeepsCount.Any(n => own.Stat(n) != 0 || own.Has(n))))
            more += added;
        bool far = HolyRareStat(m, released, "projectile_damage_+%_max_as_distance_travelled_increases") > 0;
        if ((HitSupports(m) ?? (more > 0 || chains > 0 || far ? new SkillModifiers() : null)) is not { } s) return false;
        ProjectileContinuationPoe2 Budget(Func<int> roll) => ProjectileContinuationPoe2.Of(s,
            n => (own?.Stat(n) ?? 0) + (n == "number_of_chains" ? chains : 0), f => own?.Has(f) == true, roll);
        if (!far && s.AdditionalProjectiles + more <= 0 && Budget(() => 0) is { PiercesAll: false, PiercesLeft: 0, ForksLeft: 0, ChainsLeft: 0 }) return false;
        if (Poe2Projectiles.Fire(from, aim, null, Poe2Projectiles.Facing(from, aim) ?? 0f, new(false, false, false)) is not { } release) return false;
        var struck = new HashSet<int>();
        // The fan's points give the directions; an arrow flies on as far as the minion shoots.
        double reach = SwingReach(m, attack) + MinionHitLeeway;
        var start = Poe2Projectiles.CellOf(release.Spawn);
        foreach (var point in Poe2Projectiles.Fan(release, 1 + Math.Max(0, s.AdditionalProjectiles + more), new()))
        {
            var way = (point - release.Spawn).Unit();
            FlyMinionShot(new(m, attack, struck, Budget(() => _random.Next(100)), Distance(from, start)), start, (way.X, way.Y), reach - Distance(from, start), released + Distance(from, start) / MinionShotCellsPerSecond);
        }
        return true;
    }

    // One projectile of a minion's volley: the volley's hit list, and what it may still do after a hit.
    private sealed record MinionShot(Minion By, Poe2Monsters.Attack Attack, HashSet<int> Struck, ProjectileContinuationPoe2 Goes, double Flown, bool Bounced = false);

    // It flies from a cell in a direction for so many cells, until it strikes and stops, or a wall stops it.
    private void FlyMinionShot(MinionShot shot, (int X, int Y) from, (double X, double Y) way, double length, double start, bool made = true)
    {
        if (length < 1) return;
        var cells = Poe2Projectiles.LineCells(from, ((int)Math.Round(from.X + way.X * length), (int)Math.Round(from.Y + way.Y * length)));
        Step(made ? -1 : 0, start);   // first who holds the cell it is made in (Poe2Projectiles.StartTouches), not on a chain's leg

        void Step(int k, double at) => Schedule(at, now =>
        {
            var sent = new List<byte[]>();
            for (; k < cells.Count; k++)
            {
                var cell = k < 0 ? from : cells[k];
                double along = Distance(from, cell), there = start + along / MinionShotCellsPerSecond;
                if (there > now + 1e-9) { Step(k, there); return sent; }
                if (k >= 0 && _walkable?.Invoke(cell.X, cell.Y) == false)
                {
                    // As for the player's shots, redirect at the last open cell.
                    // Only this linked rare stat can turn a plain minion shot here.
                    if (!shot.Bounced && shot.Goes.ChainsLeft > 0 && _holyLinks.Count > 0)
                    {
                        var foot = k > 0 ? cells[k - 1] : from;
                        var state = shot.Goes;
                        var m = shot.By;
                        int chance = HolyRareStat(m, now, "projectile_chain_from_terrain_chance_%");
                        if (chance <= 0) return sent;
                        state.Struck.UnionWith(shot.Struck);
                        if (ChainCandidate(state, foot, foot, now) is int targetIndex && !shot.Struck.Contains(targetIndex)
                            && state.TryChainFromTerrain(chance, _random.Next(100)))
                        {
                            var enemy = MonsterCell(targetIndex, now);
                            double leg = Distance(foot, enemy);
                            double travelled = Distance(from, foot);
                            FlyMinionShot(shot with { Bounced = true, Flown = shot.Flown + travelled }, foot,
                                leg < 1e-9 ? way : ((enemy.X - foot.X) / leg, (enemy.Y - foot.Y) / leg),
                                Math.Max(length - travelled, leg + 2), now, made: false);
                        }
                    }
                    return sent;
                }
                if (k >= 0) shot.Goes.Trail.Add((there, cell));
                int hit = Enumerable.Range(0, _monsters.Count).FirstOrDefault(i => MeetsShots(i) && !shot.Struck.Contains(i)
                    && ProjectileTouches(i, cell, k < 0 ? Poe2Projectiles.StartRadius : Poe2Spells.BaseProjectileCollisionRadius, now), -1);
                if (hit < 0) continue;
                shot.Struck.Add(hit);
                if (BossTakesNone(hit, now)) return sent;   // a boss that is away for a moment stops it and is not struck
                var goes = shot.Goes;
                int flames = FlameWallMet(goes.Trail, goes.Trail.Count, Poe2Spells.BaseProjectileCollisionRadius) is { } wall ? RollFlames(wall) : 0;
                sent.AddRange(WithHitConditions(goes.HitConditions, goes.PiercedEnemies, () => MinionShotHits(shot.By, shot.Attack, hit, from, now, flames, shot.Flown + along)));
                var target = MonsterCell(hit, now);
                goes.Struck.UnionWith(shot.Struck);
                int? next = goes.ChainsLeft > 0 ? ChainCandidate(goes, target, target, now, hit) : null;
                switch (goes.Next(next is not null))
                {
                    case ProjectileContinuationPoe2.Step.Pierce:
                        k--;   // another may stand in the same cell
                        continue;
                    case ProjectileContinuationPoe2.Step.Fork:
                        foreach (var d in ProjectileContinuationPoe2.ForkDirections(way, goes.ForkSpread))
                            FlyMinionShot(shot with { Goes = goes.Child(), Flown = shot.Flown + along }, target, d, length - along, now);
                        return sent;
                    case ProjectileContinuationPoe2.Step.Chain:
                        var to = MonsterCell(next!.Value, now);
                        double far = Distance(target, to);
                        // Far enough for whom it chains to, as the player's (ChainOn).
                        FlyMinionShot(shot with { Flown = shot.Flown + along }, target, far < 1e-9 ? way : ((to.X - target.X) / far, (to.Y - target.Y) / far), Math.Max(length - along, far + 2), now, made: false);
                        return sent;
                    default: return sent;
                }
            }
            return sent;
        });
    }

    private List<byte[]> MinionShotHits(Minion m, Poe2Monsters.Attack attack, int i, (int X, int Y) from, double now, int flames = 0, double flown = 0)
    {
        Provoke(i, m.Id);
        var target = MonsterCell(i, now);
        var sent = new List<byte[]> { TrackHit(InstanceSkillsPoe2.ActionHit(m.Id, MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags,
            InstanceSkillsPoe2.HitAngle(target.X - from.X, target.Y - from.Y)), i, now) };
        sent.AddRange(ResolveMinionDamage(m, i, MinionRoll(attack.MinimumDamage, attack.MaximumDamage) + flames,
            now, flown > 0 ? HolyFarShot(m, now, flown) : 0));
        sent.AddRange(AllyCold(m, i, now));
        return sent;
    }

    // ---- a beam that chains ----

    // A Skeletal Storm Mage's Arc goes on from the one it struck, number_of_chains times and as often as its supports add, each time to
    // the nearest enemy within arc_chain_distance that it has not struck (as the player's Arc, SpellChain).
    private IEnumerable<byte[]> MinionChains(Minion m, Poe2Monsters.Attack attack, int first, double now)
    {
        if (m.Monster.Kit?.Own is not { } own || !own.Is("Chains")) return [];
        var s = HitSupports(m);
        int chains = s?.CannotChain == true ? 0 : s is null ? own.Stat("number_of_chains") : ProjectileContinuationPoe2.BeamChains(s, own.Stat("number_of_chains"))
            + (s?.CannotChain == true ? 0 : HolyRareStat(m, now, "number_of_chains"));
        double reach = AreaCells(own.Stat("arc_chain_distance"));
        var sent = new List<byte[]>();
        var struck = new HashSet<int> { first };
        for (int at = first; chains > 0 && SpellNearest(MonsterCell(at, now), reach, struck, now, line: true) is int next; chains--)
        {
            var from = MonsterCell(at, now);
            struck.Add(at = next);
            sent.AddRange(WithHitConditions(ChainedStrike, 0, () => MinionShotHits(m, attack, next, from, now)));
        }
        return sent;
    }

    // ---- leech and culling ----

    // After its supported hit took the monster from `before`: Culling Strike, the leech of its attack's physical damage, and the life on
    // a cull. The minion is the supported skill's user, so the life is its own; it has no mana.
    private List<byte[]> AfterMinionHit(Minion m, int i, int before, DamagePoe2 taken, double now)
    {
        var s = HitSupports(m);
        // A sceptre's Bat Idol applies to physical minion attacks even with no linked gem.
        int rate = (s?.LifeLeechPermyriad ?? 0) + (m.TotemRadius == 0 && Poe2PassiveStats.Enabled
            ? S(PassiveStatBag(), "minion_base_life_leech_from_physical_attack_damage_permyriad") : 0);
        if (s is null && rate <= 0) return [];
        int dealt = Math.Max(0, before - _monsterLife[i]);
        var sent = new List<byte[]>();
        bool culled = s is not null && s.Culls((int)(_monsters[i].Rolled?.Rarity ?? _monsters[i].Object.Rarity), before / (double)Math.Max(1, (int)_monsters[i].Object.Life));
        if (culled && _monsterLife[i] > 0) sent.AddRange(DamageMonster(i, _monsterLife[i], now, mitigated: true));
        if (rate > 0 && !CastsSpells(m) && m.Casting is null && taken.Physical > 0 && taken.Total > 0)
        {
            double leech = Poe2CombatRules.LeechDamage(dealt) * taken.Physical / taken.Total * Poe2CombatRules.LeechFactor(MonsterLeechResistance(i)) * RavenousLeech(i, now) * rate / 10_000.0;
            if (leech > 0) m.Leeches.Add((leech / Poe2CombatRules.LeechSeconds, Poe2CombatRules.LeechSeconds));
        }
        if (culled && s is { LifeOnCullPercent: > 0 }) m.CullRecovery = (m.MaximumLife * s.LifeOnCullPercent / 100.0 / CullRecoverySeconds, CullRecoverySeconds);
        return sent;
    }

    // What its leech and its last cull give in this time: of the leeches the largest alone, none at full life (but Life Leech III's).
    private double MinionLeech(Minion m, double dt)
    {
        double life = 0;
        if (m.Leeches.Count > 0)
        {
            var best = m.Leeches.MaxBy(l => l.PerSecond);
            life = best.PerSecond * Math.Min(dt, best.Left);
            if (m.Life >= m.MaximumLife && HitSupports(m)?.Stat("life_leech_from_source_not_removed_at_full_life") is not > 0) m.Leeches.Clear();
            for (int k = 0; k < m.Leeches.Count; k++) m.Leeches[k] = (m.Leeches[k].PerSecond, m.Leeches[k].Left - dt);
            m.Leeches.RemoveAll(l => l.Left <= 1e-9);
        }
        if (m.CullRecovery is { Left: > 0 } cull)
        {
            life += cull.PerSecond * Math.Min(dt, cull.Left);
            m.CullRecovery.Left -= dt;
        }
        return life;
    }
}
