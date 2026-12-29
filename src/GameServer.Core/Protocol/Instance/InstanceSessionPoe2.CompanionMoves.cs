using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The companions' own skills (<see cref="Poe2CompanionMoves"/>): the Azmerian Wolf's lunge, dash and howl, the wolves' and the bear's leap,
/// the bear's slam and roar, the hyenas' whoop, the werewolves' explosion on death, a manifested weapon's additional attack by its type; and the two Commands, Eternal Hunt and Mirror Breaker.
/// <para>Ours, as the monsters' AI files are not in the client: when each is used. One that is ready and has its target in reach goes before
/// the everyday attack; of two everyday attacks either one, evenly; a leap goes 10 to 40 cells, as the monsters', to the enemy's own cell.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // What the companion does in place of its everyday attack, or null.
    private List<byte[]>? CompanionActs(Minion m, int best, (int X, int Y) at, double now)
    {
        if (m.Monster is not { Attack: { } attack, Kit.CompanionMoves: { } own } || own.Count + BeastCasts(m).Count == 0) return null;
        bool appears = !m.Appeared;
        m.Appeared = true;
        if (appears && own.FirstOrDefault(o => o.OnAppearing) is { } first) return CompanionUses(m, first, attack, best, at, now);
        if (best < 0) return null;
        var c = MonsterCell(best, now);
        double d = Distance(at, c), reach = SwingReach(m, attack);
        bool Usable(CompanionMove o) => !o.OnAppearing && now >= m.MovesReady.GetValueOrDefault(o.SkillId, double.NegativeInfinity) && o.Kind switch
        {
            CompanionMoveKind.Clones => d <= reach,
            CompanionMoveKind.Strike or CompanionMoveKind.Slam => d <= reach + o.ReachCells && ShotLineClear(at, c),
            CompanionMoveKind.Shape => ShotLineClear(at, c) && o.Parts.Any(p => ShapeCast(m, p.Shape, at, c, o.Clip?.At) is { } cast && Poe2GeometryAttack.Contains(cast, c, MonsterBody(best).TargetingSize)),
            CompanionMoveKind.Sweep => d <= o.RadiusCells + MonsterBody(best).TargetingSize && ShotLineClear(at, c),
            CompanionMoveKind.Leap => d >= Poe2MonsterSkills.DashMinCells && d <= Poe2MonsterSkills.DashMaxCells && ShotLineClear(at, c),
            _ => d <= o.RadiusCells,
        };
        // An instant skill takes no time from its attacks.
        foreach (var o in own) if (o.Kind == CompanionMoveKind.Clones && Usable(o)) CompanionUses(m, o, attack, best, at, now);
        var usable = own.Where(o => o.Kind != CompanionMoveKind.Clones && Usable(o)).ToList();
        bool clear = ShotLineClear(at, c);
        var casts = BeastCasts(m).Where(x => now >= m.MovesReady.GetValueOrDefault(x.SkillId, double.NegativeInfinity) && CastReaches(x, d, reach, clear)).ToList();
        var ready = usable.Where(o => o.CooldownSeconds > 0).ToList();
        var readyCasts = casts.Where(x => x.CooldownSeconds > 0).ToList();
        if (ready.Count + readyCasts.Count > 0)
        {
            int n = _random.Next(ready.Count + readyCasts.Count);
            return n < ready.Count ? CompanionUses(m, ready[n], attack, best, at, now) : BeastUses(m, readyCasts[n - ready.Count], best, at, now);
        }
        // The everyday ones: its own swing is one of them while it reaches.
        bool swings = d <= reach;
        if (!swings) usable.Clear();
        int count = usable.Count + casts.Count;
        int pick = count == 0 ? 0 : swings ? _random.Next(count + 1) : 1 + _random.Next(count);
        return pick == 0 ? null : pick <= usable.Count ? CompanionUses(m, usable[pick - 1], attack, best, at, now) : BeastUses(m, casts[pick - 1 - usable.Count], best, at, now);
    }

    private List<byte[]> CompanionUses(Minion m, CompanionMove move, Poe2Monsters.Attack attack, int target, (int X, int Y) at, double now)
    {
        var sent = new List<byte[]>();
        if (move.CooldownSeconds > 0)
            m.MovesReady[move.SkillId] = now + move.CooldownSeconds / Math.Max(0.01, 1 + MinionStat(m, "minion_cooldown_recovery_+%") / 100.0);
        if (move.Kind == CompanionMoveKind.Clones) { SetClones(m, move, target, at, now); return sent; }
        if (m.Walk.Stop(now) is { } stop) sent.Add(SendWalk(m.Id, m.Walk, stop, now));
        var c = target >= 0 ? MonsterCell(target, now) : at;
        ushort sequence = NextActionSequence(m.Id);
        bool strike = move.Kind == CompanionMoveKind.Strike;
        int ms = strike || move.Skill.CastMs <= 0 ? attack.AttackMs : move.Skill.CastMs;
        double seconds = ms / 1000.0, contact = seconds * ContactPoint, more = MinionSpeedMore(m, now);
        // A strike whose clip carries it to its enemy is timed from there when it reaches nothing from here.
        var clip = move.Clip;
        string? key = clip is not null ? null : move.Skill.Animation ?? (strike ? DefaultMeleeKey : null);
        var clocked = clip is not null ? null : ClockedSwing(m.Monster, key, at, c, ms, melee: strike, sequence)
            ?? (strike ? ClockedSwing(m.Monster, key, BossToward(c, at, 1), c, ms, melee: true, sequence) : null);
        if (clocked is not null) (contact, seconds) = (clocked.ContactSeconds, clocked.DurationSeconds);
        double rate = 1;        // seconds of the action per ms of its clip
        if (clip is not null)
        {
            if (move.Skill.Flags?.Contains("action_attack_or_cast_time_uses_animation_length", StringComparer.Ordinal) == true) seconds = clip.LengthMs / 1000.0;
            rate = seconds / clip.LengthMs;
            contact = clip.ContactMs * rate;
        }
        (contact, seconds, rate) = (contact / more, seconds / more, rate / more);
        if (clip is not null) { if (clip.MovesToMs > 0) ClipCarries(m, move, clip, target, c, rate, sequence, now); }
        else if (move.Kind == CompanionMoveKind.Leap) contact = CompanionLeaps(m, move, clocked, target, c, contact, more, sequence, now);
        else if (clocked is not null) MinionClipMoves(m, clocked, at, c, more, sequence, now);
        (m.Hit, m.HitTarget, m.FreeAt) = (null, target, now + Math.Max(seconds, contact));
        m.ActionEnds = m.FreeAt;
        CountCast(m);
        sent.Add(InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, c.X, c.Y, move.SkillId, MonsterActionFlags, target >= 0 ? MonsterId(target) : null, sequence));
        Schedule(now + contact, t => m.Life > 0 && !m.Held && _minions.Contains(m) ? CompanionMoveLands(m, move, attack, target, c, at, t) : []);
        return sent;
    }

    // A manifested sword's Echo Swipe: its trigger's points on a ring round the target, a second later a clone at each, which swings at the target
    // 1.3 s after that. Each clone is an action of its own, so each hits. The weapon goes on with its attack (base_skill_is_instant). Inferred:
    // used as soon as it is ready and the target is in the sword's reach (its AI file is not in the client), and the clones turn to where the target is then.
    private void SetClones(Minion m, CompanionMove move, int target, (int X, int Y) at, double now)
    {
        if (move.Skill.Trigger is not { } trigger || target < 0) return;
        var aim = MonsterCell(target, now);
        var run = new GeometryTriggerRun(trigger, at, aim, (aim.X - at.X, aim.Y - at.Y), _random);
        for (int w = 0; w < trigger.Waves; w++)
            foreach (var p in run.Wave(w, q => (_walkable?.Invoke(q.X, q.Y) ?? true) && ShotLineClear(run.Origin, q)))
                Schedule(now + trigger.WaveSeconds(w) + trigger.DelayMs / 1000.0, t =>
                {
                    if (m.Life <= 0 || m.Held || !_minions.Contains(m)) return [];
                    var to = MonsterAlive(target) ? MonsterCell(target, t) : aim;
                    foreach (var part in move.Parts) ShapeHits(m, part.Effect, part.Shape, p, to, part.Damage, t + Poe2CompanionMoves.CloneSwingSeconds);
                    return [InstanceSkillsPoe2.TriggeredAction(m.Id, move.PartSkillId, NextActionSequence(m.Id), p.X, p.Y, TriggeredPartFlags)];
                });
    }

    private List<byte[]> CompanionMoveLands(Minion m, CompanionMove move, Poe2Monsters.Attack attack, int target, (int X, int Y) aim, (int X, int Y) began, double now)
    {
        var sent = new List<byte[]>();
        var at = MinionCell(m, now);
        IEnumerable<int> Within((int X, int Y) centre, double cells) => Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, centre, cells, now)).ToList();
        switch (move.Kind)
        {
            case CompanionMoveKind.Strike:
                if (target < 0 || !MonsterAlive(target)) break;
                var struck = MonsterCell(target, now);
                if (Distance(at, struck) > SwingReach(m, attack) + MinionHitLeeway)
                {
                    // On its way still: it hits once it is there. One that a body or a wall stops short hits nothing.
                    if (now + ClipMoveStep < m.ActionEnds)
                        Schedule(now + ClipMoveStep, t => m.Life > 0 && !m.Held && _minions.Contains(m) ? CompanionMoveLands(m, move, attack, target, aim, began, t) : []);
                    break;
                }
                sent.AddRange(MoveHits(m, move.Skill.Id, [target], move.Damage, now, shown: true));
                sent.AddRange(MinionSplash(m, attack with { MinimumDamage = move.Damage.Min, MaximumDamage = move.Damage.Max }, target, struck, now));
                break;
            case CompanionMoveKind.Slam:
                sent.AddRange(MoveHits(m, move.Skill.Id, Within(aim, move.RadiusCells * MinionReach(m)), move.Damage, now));
                break;
            case CompanionMoveKind.Leap:
                if (move.Parts.Count == 0) sent.AddRange(MoveHits(m, move.Skill.Id, Within(at, move.RadiusCells * MinionReach(m)), move.Damage, now));
                // It faces the way it came; the aimed cell stays where it was aimed: taken along the leap it lies another leap beyond the victim.
                (double X, double Y) facing = at == began ? (aim.X - at.X, aim.Y - at.Y) : (at.X - began.X, at.Y - began.Y);
                // A dash attack strikes as it leaves the ground, towards its target.
                bool leaves = move.Clip is not null;
                foreach (var part in move.Parts) ShapeHits(m, part.Effect, part.Shape, at, aim, part.Damage, now, contact: move.Clip?.At, began: leaves ? began : null, facing: leaves ? null : facing);
                break;
            case CompanionMoveKind.Shape:
                foreach (var part in move.Parts) ShapeHits(m, part.Effect, part.Shape, at, aim, part.Damage, now, contact: move.Clip?.At, began: began);
                break;
            case CompanionMoveKind.Sweep:
                sent.AddRange(MoveHits(m, move.Skill.Id, Within(at, move.RadiusCells), move.Damage, now));
                break;
            case CompanionMoveKind.Roar:
                foreach (int i in Within(at, move.RadiusCells * MinionReach(m)))
                {
                    Provoke(i, m.Id);
                    sent.AddRange(IntimidateMonster(i, move.Skill.Stat("warcry_intimidate_for_ms") / 1000.0, now));
                }
                break;
            case CompanionMoveKind.Whoop:
                foreach (int i in Within(at, move.RadiusCells))
                {
                    Provoke(i, m.Id);
                    sent.AddRange(HinderFor(i, Poe2CompanionMoves.WhoopHinderPercent, Poe2CompanionMoves.WhoopSeconds, m.SkillId, now));
                }
                break;
            case CompanionMoveKind.Howl:
                if (Distance(at, Walk.Cell(now)) <= move.RadiusCells)
                    sent.AddRange(GrantSupportBuff(m.SkillId, InspirationBuff, Poe2CompanionMoves.InspirationSeconds, now,
                        ("non_skill_base_all_damage_%_to_gain_as_physical", 17447, Poe2CompanionMoves.InspirationPercent)));
                foreach (var ally in _minions.Where(o => o.Life > 0 && o.TotemRadius <= 0 && o.Spike is null && Distance(at, MinionCell(o, now)) <= move.RadiusCells).ToList())
                {
                    ally.InspiredUntil = now + Poe2CompanionMoves.InspirationSeconds;
                    sent.AddRange(ShowBuff(ally.Id, InspirationBuff, Poe2CompanionMoves.InspirationSeconds, now));
                }
                break;
        }
        return sent;
    }

    private const string InspirationBuff = "primal_inspiration";

    private static double Inspired(Minion m, double now) => now < m.InspiredUntil ? Poe2CompanionMoves.InspirationPercent / 100.0 : 0;

    private static readonly SkillModifiers NoSupports = new();

    // The hits of one of its skills, with that skill's damage types and stats. What it leeches comes from the largest of them: of leeches
    // that last equally long only the largest one gives.
    private List<byte[]> MoveHits(Minion m, string effect, IEnumerable<int> targets, (int Min, int Max) damage, double now, bool command = false, bool shown = false)
    {
        var sent = new List<byte[]>();
        var at = MinionCell(m, now);
        var (had, own, commanded) = (m.HitEffect, m.OwnTypes, m.Commanded);
        (m.HitEffect, m.OwnTypes, m.Commanded) = (effect, true, command);
        double most = 0;
        try
        {
            foreach (int i in targets)
            {
                if (!MonsterAlive(i)) continue;
                int before = _monsterLife[i];
                Provoke(i, m.Id);
                // Away from where it stands; the player's own knockback distance is not the companion's.
                short? push = KnockbackOf(stat => KitStat(m, stat), KitFlag(m, "global_knockback"), NoSupports, i, at, radius: MinionReach(m), players: false);
                if (shown || push is not null)
                {
                    var c = MonsterCell(i, now);
                    byte angle = InstanceSkillsPoe2.HitAngle(c.X - at.X, c.Y - at.Y);
                    sent.Add(TrackHit(InstanceSkillsPoe2.ActionHit(m.Id, MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags, angle, knockback: push), i, now));
                    if (push is short percent) PushMonster(i, angle, percent, now);
                }
                sent.AddRange(MinionDamagesMonster(m, i, MinionRoll(damage.Min, damage.Max), now));
                if (KitStat(m, "inflict_%_of_damage_as_corrupted_blood_on_hit") is > 0 and var corrupts) InflictCorruptedBlood(i, (before - Math.Max(0, _monsterLife[i])) * (double)corrupts / 100);
                most = Math.Max(most, Poe2CombatRules.LeechDamage(before - Math.Max(0, _monsterLife[i])) * Poe2CombatRules.LeechFactor(MonsterLeechResistance(i)) * RavenousLeech(i, now));
            }
            if (most > 0 && KitStat(m, "base_life_leech_from_any_attack_damage_permyriad") is > 0 and var leech)
                _companionRecoveries.Add(new() { For = m.Id, PerSecond = most * leech / 10_000.0 / Poe2CombatRules.LeechSeconds, SecondsLeft = Poe2CombatRules.LeechSeconds });
        }
        finally { (m.HitEffect, m.OwnTypes, m.Commanded) = (had, own, commanded); }
        return sent;
    }

    private static Poe2GeometryAttack.Cast? ShapeCast(Minion m, GeometrySkill shape, (int X, int Y) from, (int X, int Y) to, StrikePlace? contact = null, (int X, int Y)? began = null, (double X, double Y)? facing = null) =>
        shape.Place(from, to, m.Monster.Variety is { ModelSizeMultiplier: > 0 } v ? v.ModelSizeMultiplier / 100.0 : 1, contact, began, facing);

    // A part's hit in the client's shape: each monster once, at the first step that reaches it.
    private void ShapeHits(Minion m, string effect, GeometrySkill shape, (int X, int Y) from, (int X, int Y) to, (int Min, int Max) damage, double start, bool command = false,
        StrikePlace? contact = null, (int X, int Y)? began = null, (double X, double Y)? facing = null)
    {
        if (ShapeCast(m, shape.WithMoreArea(AllyAreaModifier(m, start)), from, to, contact, began, facing) is not { } cast) return;
        var hit = new HashSet<int>();
        foreach (var (seconds, band) in Poe2GeometryAttack.Steps(cast))
            Schedule(start + seconds, t => m.Held ? [] : MoveHits(m, effect, [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i)
                && Poe2GeometryAttack.Contains(cast, MonsterCell(i, t), MonsterBody(i).TargetingSize, band) && hit.Add(i))], damage, t, command));
    }

    // A stat or flag of the skill the hit in progress is of (its everyday attack without another).
    private static int KitStat(Minion m, string stat) => KitRow(m)?.Stat(stat) ?? 0;
    private static bool KitFlag(Minion m, string flag) => KitRow(m)?.Flags?.Contains(flag, StringComparer.Ordinal) == true;
    private static Poe2MonsterSkills.Skill? KitRow(Minion m) => m.Monster.Kit?.Rows is not { } rows ? null
        : m.HitEffect is { } effect ? rows.FirstOrDefault(r => r.Id == effect) : rows.FirstOrDefault(r => r.Effect == m.Monster.Variety?.AttackEffect);

    // "Werewolves explode dealing Cold Damage on death."
    private void CompanionBurst(Minion m, double now)
    {
        if (!m.Companion || m.Life > 0 || m.Monster.Kit is not { } kit) return;
        var at = MinionCell(m, now);
        foreach (var burst in kit.OnDeath.Where(d => d.Damage.Max > 0))
            Schedule(now, t => MoveHits(m, burst.Effect, [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, at, burst.RadiusCells * MinionReach(m), t))], burst.Damage, t));
    }

    // "The raven grants you a Frenzy Charge for each enemy it Culls", by the player's own threshold
    // (use_owners_culling_threshold_instead_of_your_own); the gem's quality can give one more.
    private List<byte[]> CompanionCulls(Minion m, int i, double now)
    {
        var sent = new List<byte[]>();
        if (MonsterAlive(i)) sent.AddRange(HitWith(m.Elements, m, () => DamageMonster(i, _monsterLife[i], now, mitigated: true)));
        if (MonsterAlive(i)) return sent;
        sent.AddRange(GainChargesNow(ChargeTypePoe2.Frenzy, 1 + (Roll(MinionGemStat(m.SkillId, "chance_to_gain_1_more_frenzy_charge_%")) ? 1 : 0), now));
        return sent;
    }

    // ---- the Commands ----

    // "spirits manifest as spectral wolves to ambush foes, damaging and Maiming enemies they Hit before disappearing": the trigger's waves,
    // each at a random point round the wolf. Where a spirit runs is ours: at the enemy nearest to it, without one at the aim.
    private IEnumerable<byte[]> EternalHunt(Minion by, MinionCommand skill, (int X, int Y) aim, double now)
    {
        if (skill.Parts.FirstOrDefault(p => p.Trigger is { Supported: true })?.Trigger is not { } trigger
            || skill.Parts.FirstOrDefault(p => p.GeometryShape is not null) is not { GeometryShape: { } shape } spirit || by.Monster.Attack is null) return [];
        var at = MinionCell(by, now);
        var run = new GeometryTriggerRun(trigger, at, aim, (aim.X - at.X, aim.Y - at.Y), _random);
        for (int w = 0; w < trigger.Waves; w++)
        {
            int wave = w;
            Schedule(now + trigger.WaveSeconds(w), t =>
            {
                if (by.Life <= 0 || !_minions.Contains(by)) return [];
                foreach (var p in run.Wave(wave, p => (_walkable?.Invoke(p.X, p.Y) ?? true) && ShotLineClear(at, p)))
                {
                    int near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, t)).OrderBy(i => Distance(MonsterCell(i, t), p)).FirstOrDefault(-1);
                    ShapeHits(by, spirit.Id, shape, p, near >= 0 && Distance(MonsterCell(near, t), p) <= shape.ReachCells ? MonsterCell(near, t) : aim, skill.Damage, t, command: true);
                }
                return [];
            });
        }
        return [];
    }

    // "dive at target location, crashing through an otherworldly mirror and damaging enemies in an area".
    private IEnumerable<byte[]> MirrorBreaker(Minion by, MinionCommand skill, (int X, int Y) aim, double now)
    {
        by.Walk.Place(aim, now);
        double radius = AreaCells(skill.Stat("active_skill_base_area_of_effect_radius")) * MinionReach(by);
        return MoveHits(by, skill.Skill.Id, [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, aim, radius, now))], skill.Damage, now, command: true);
    }
}
