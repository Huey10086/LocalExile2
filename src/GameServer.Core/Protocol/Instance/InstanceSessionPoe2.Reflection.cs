using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private const int ReflectionLevel = Poe2Uniques.ReflectionLevel;

    private bool HasReflection => MainHandInventory.Items.FirstOrDefault()?.Item is { Identified: true } item &&
        Poe2Uniques.IsReflectionWeapon(item) && !UnmetRows().Contains(Poe2Equipment.MainRow(_weaponSet));   // else it gives nothing, as any item

    private Poe2Gems.Gem? ReflectionGem => HasReflection &&
        _gemTable.FindHash(Poe2Uniques.ReflectionGemHash) is { Effect.Id: "ReflectionPlayer" } gem ? gem : null;

    private GrantedSkillPoe2? ReflectionGrant(InstanceGemsPoe2.Hand hand) =>
        ReflectionGem is { } gem && gem.At(ReflectionLevel)?.GemLevel == ReflectionLevel &&
        InstanceGemsPoe2.Skill(gem, ReflectionLevel, 0, hand, SupportsOf(byte.MaxValue), playerRecoveryPercent: PlayerCooldownRecovery(), playerStats: SkillPlayerStats()) is { } skill
            ? skill with { Id = Poe2StartingSkills.WeaponGrantedSkillId } : null;

    // A remote actor with the owner's class and visible gear. It is never registered as a local
    // player, a damage target, a corpse or a persistent character. The session owns its lifetime.
    private sealed class Reflection(uint id, MonsterWalk walk, double now, uint source)
    {
        public readonly uint Id = id, Source = source;
        public readonly MonsterWalk Walk = walk;
        public double DecideAt = now + MinionRiseSeconds, LegAsked = double.NaN;
        public int NextSkill;
        public bool HasMirrorClips;
        public readonly double[] Owed = new double[5];   // of its channel's running cost (PayStroke)
        // The channel in progress (Cyclone) and the time before which it does not end; null for none.
        public (uint Skill, double Least)? Spin;
        public bool Spinning => Spin is not null;
        // The last strike of a sequence: its skill, which part it was and when it ended.
        public (uint Skill, int Part, double End)? Strike;
        // Its own cooldowns (ours: the data does not say whether it shares the owner's).
        public readonly SkillCooldownsPoe2 Cooldowns = new();
        public IReadOnlyList<GrantedSkillPoe2> Skills = [];
    }

    // 1.0 Character.act, TwoHandSword. Both clips on companions/reflection.atl
    // drive the original glass_clone_pass effect with a 750 ms release curve.
    private static ushort MirroredBladeEmerge => 469;
    private static ushort MirroredBladeMinionSurplusDeath => 471;
    private const double ReflectionTransition = .75;

    private Reflection? _reflection;
    internal uint? ReflectionId => _reflection?.Id;

    private IEnumerable<byte[]> CastReflection(SkillCastPoe2 cast)
    {
        Schedule(cast.Start + cast.Seconds, now => SummonReflection(cast, now), cancellable: true);
        return [];
    }

    private IEnumerable<byte[]> DismissReflection()
    {
        if (_reflection is not { } copy) yield break;
        _reflection = null;
        if (copy.Spinning) yield return InstanceSkillsPoe2.FinishChannel(copy.Id);
        if (copy.HasMirrorClips)
        {
            // Retire the AI immediately. Only the outgoing visual survives this interval.
            yield return StunPoe2.ActorAnimation(copy.Id, (float)ReflectionTransition, MirroredBladeMinionSurplusDeath);
            _removals.Add((observationTime + ReflectionTransition, copy.Id));
        }
        else yield return RemoveWorldObject(copy.Id);
    }

    private bool CanReflect(uint source) => _playerLife > 0 && WornType(Poe2Equipment.MainRow(_weaponSet))?.Wieldable is 3 or 8 &&
        _player.Skills?.Any(skill => skill.Id == source) == true && GemOf(source)?.Gem.Effect.Id == "ReflectionPlayer";

    private IEnumerable<byte[]> SummonReflection(SkillCastPoe2 cast, double now)
    {
        if (!CanReflect(cast.SkillId)) yield break;
        foreach (var msg in DismissReflection()) yield return msg;
        var from = Walk.Cell(now);
        var direction = cast.Direction;
        var goal = (from.X + (int)Math.Round(direction.X * 9), from.Y + (int)Math.Round(direction.Y * 9));
        var at = _walkable is null ? goal : GridPath.Next(_walkable, from, goal, 0, lookAhead: 9, maxNodes: 120);
        if (at == from) at = BesidePlayer(now);
        var copy = _reflection = new Reflection(_nextItemId++, new MonsterWalk(at.Item1, at.Item2, _walkSpeed), now, cast.SkillId);
        copy.Skills = ReflectionSkills(now);
        var actor = _player with
        {
            Name = "Reflection", GridX = at.Item1, GridY = at.Item2, Skills = copy.Skills,
            QuestFlags = null, LeagueQuestFlags = null, Life = Math.Max(1u, _player.Life),
        };
        yield return InstanceProtocolPoe2.CreateObject(copy.Id, InstanceEntities.ObjectTypeHash(_objectType), actor.Blob());
        yield return WeaponRecordsOf(copy.Id);
        copy.HasMirrorClips = InstanceSkillsPoe2.UsesSwordStance(HandTypes(_weaponSet));
        if (!copy.HasMirrorClips) yield break;
        // The actor needs its own hand records before the client can resolve the
        // stance-specific entrance. Let the stance land first, then play the clip: in the client's next frame.
        copy.DecideAt = now + ReflectionTransition;
        ScheduleBehindThis(() =>
        {
            if (_reflection != copy || !CanReflect(copy.Source)) return [];
            copy.DecideAt = observationTime + ReflectionTransition;
            return [StunPoe2.ActorAnimation(copy.Id, (float)ReflectionTransition, MirroredBladeEmerge)];
        });
    }

    // Only socketed sword attacks. Use each skill's supported damage, speed, cost and hits.
    // What a skill does beside its hits (drills, blood slashes, sand disks) is not reproduced, and no channelled skill but Cyclone:
    // the copy would hold it and nothing would end it.
    private IReadOnlyList<GrantedSkillPoe2> ReflectionSkills(double now) =>
        [.. (_player.Skills ?? []).Where(s => InstanceGemsPoe2.IsGemSkill(s.Id) &&
            GemOf(s.Id)?.Gem is { Weapons: { Count: > 0 } weapons } gem &&
            weapons.All(w => w is 3 or 8) && weapons.Contains(AttackPoe2.WieldableOf(s)) &&
            gem.Effect.Is("Attack") && gem.Effect.Is("Melee") && (!gem.Effect.Is("Channel") || gem.Effect.Id == "CyclonePlayer") && AttackPoe2.Of(s) is not null && !GemUnusable(s.Id, now))];

    private uint _copyRunsOn;

    private IEnumerable<byte[]> ReflectionTick(double now)
    {
        if (_reflection is not { } copy) yield break;
        if (!CanReflect(copy.Source))
        {
            foreach (var msg in DismissReflection()) yield return msg;
            yield break;
        }
        var walk = copy.Walk;
        if (copy.DecideAt <= now + 1.5 * MinionDecisionSeconds && WalksOnAtLegEnd(walk, ref copy.LegAsked, now)) copy.DecideAt = now;
        else if (walk.Tick(now) is { } arrived) yield return SendWalk(copy.Id, walk, arrived, now);
        if (now < copy.DecideAt) yield break;
        double due = copy.DecideAt;
        copy.DecideAt = now + MinionDecisionSeconds;
        var at = walk.Cell(now);
        var player = Walk.Cell(now);
        var skills = ReflectionSkills(now);
        if (!skills.SequenceEqual(copy.Skills))
        {
            if (FinishReflectionSpin(copy) is { } changed) yield return changed;   // before its skill's record is another one
            var removed = copy.Skills.Select(s => s.Id).Except(skills.Select(s => s.Id)).ToList();
            copy.Skills = skills;
            yield return InstanceGemsPoe2.ActorSkills(copy.Id, skills, removed, player: false);
        }
        int turn = ReflectionTurn(copy, skills, now);
        int best = -1;
        double nearest = MinionAggro;
        if (turn >= 0)
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (!MonsterTargetable(i, now)) continue;
                var cell = MonsterCell(i, now);
                double distance = Distance(at, cell);
                if (distance <= nearest && Distance(player, cell) <= MinionChase) (best, nearest) = (i, distance);
            }
        var goal = best < 0 ? PlayerAhead(player, now) : MonsterCell(best, now);
        double stop = MinionFollow;
        if (best >= 0)
        {
            var skill = skills[turn];
            var weapon = AttackPoe2.Of(skill)!;
            stop = Math.Max(2, weapon.Range - 3);
            if (_walkable is not null && !GridPath.Clear(_walkable, at, goal)) stop = 1;
            else if (nearest <= weapon.Range)
            {
                if (walk.Walking && walk.Stop(now) is { } hold) yield return SendWalk(copy.Id, walk, hold, now);
                bool goesOn = copy.Spin is { } spinning && spinning.Skill == skill.Id;
                if (!goesOn && FinishReflectionSpin(copy) is { } other) yield return other;
                copy.NextSkill = (turn + 1) % skills.Count;
                _copyRunsOn = goesOn ? skill.Id : 0;      // what a channel needs to begin is not asked at its later strokes
                bool paid = SpendMana(skill.Id, out var spent);
                _copyRunsOn = 0;
                if (!paid)
                {
                    if (FinishReflectionSpin(copy) is { } unpaid) yield return unpaid;
                    yield break;
                }
                // A stroke that goes on begins where the last one ended, not at the frame that finds it (HeldStartTime).
                double start = goesOn && now - due <= HeldCatchUp ? Math.Min(now, due) : now;
                var cast = CastOf(skill, GemOf(skill.Id)!.Value.Gem.Effect.Id, 0x400, MonsterId(best),
                    (goal.X - at.X, goal.Y - at.Y), now, false, null, at);
                var stroke = new List<byte[]>();
                if (!goesOn) Array.Clear(copy.Owed);      // a new channel owes no fraction of the one before
                if (!PayStroke(skill.Id, cast.Seconds, copy.Owed, now, stroke))
                {
                    if (FinishReflectionSpin(copy) is { } dry) yield return dry;
                    yield break;
                }
                copy.Cooldowns.TrySpend(skill.Id, CooldownOf(cast), start);
                SpendGlory(skill.Id, now);
                _gloryPaid = null;      // the owner's action does not give it back
                var use = ReflectionUse(copy, cast);
                var part = ReflectionPart(copy, use, start);
                if (part is { } step) cast = cast with { Seconds = PlayerAttackClock(skill.Id, weapon, AtComboSpeed(use, step.Part, step.Set)).Seconds };
                copy.Strike = part is { } struck ? (skill.Id, struck.Part, start + cast.Seconds) : null;
                copy.DecideAt = start + Math.Max(0.1, cast.Seconds);
                if (!goesOn)
                {
                    // Inferred: channel_start_lock_cancelling_of_attack_time_% is the least a channel lasts, in shares of a stroke.
                    if (use.Gem.Effect.Is("Channel")) copy.Spin = (skill.Id, start + cast.Seconds * use.Value(0, "channel_start_lock_cancelling_of_attack_time_%") / 100.0);
                    yield return InstanceSkillsPoe2.ActionStarted(copy.Id, at.X, at.Y, goal.X, goal.Y, skill.Id, 0x400, MonsterId(best));
                }
                foreach (var msg in spent.Concat(stroke)) yield return msg;
                var contacts = ReflectionContacts(cast, use, part, start);
                for (int k = 0; k < contacts.Length; k++)
                {
                    int hit = k;
                    Schedule(contacts[k], t => ReflectionHit(copy, best, cast, use, part?.Set, hit, t));
                }
                yield break;
            }
        }
        // No stroke follows: the channel ends, but not before its least time (even if the last target died).
        if (copy.Spin is { } held && now < held.Least)
        {
            copy.DecideAt = Math.Min(held.Least, now + MinionDecisionSeconds);
            yield break;
        }
        if (FinishReflectionSpin(copy) is { } finish) yield return finish;
        if (best < 0 && (walk.Walking ? Distance(at, goal) <= MinionFollow + 1 : Distance(at, player) <= MinionLeash))
        {
            if (walk.Walking && walk.Stop(now) is { } stopOrder) yield return SendWalk(copy.Id, walk, stopOrder, now);
            yield break;
        }
        var next = _walkable is null ? goal : GridPath.Next(_walkable, at, goal, stop, body: 1);
        if (walk.Go(next, now, MonsterCorrectionSeconds) is { } order) yield return SendWalk(copy.Id, walk, order, now);
    }

    private static byte[]? FinishReflectionSpin(Reflection copy)
    {
        if (copy.Spin is null) return null;
        copy.Spin = null;
        return InstanceSkillsPoe2.FinishChannel(copy.Id);
    }

    // Which of its skills the copy uses next: in turn, past those that the owner could not use either for want of charges or Glory
    // ("paying their costs with your resources") and those on the copy's own cooldown; -1 for none. A channel keeps its turn for its least time (ours).
    private int ReflectionTurn(Reflection copy, IReadOnlyList<GrantedSkillPoe2> skills, double now)
    {
        bool Ready(GrantedSkillPoe2 skill) => !GloryRefused(skill.Id) && !ChargesRefused(skill.Id, now)
            && copy.Cooldowns.Ready(skill.Id, CooldownOf(CastOf(skill, GemOf(skill.Id)!.Value.Gem.Effect.Id, 0x400, null, (0, 0), now, false, null, copy.Walk.Cell(now))), now);
        if (copy.Spin is { } spin && now < spin.Least)
            for (int k = 0; k < skills.Count; k++)
                if (skills[k].Id == spin.Skill && Ready(skills[k])) return k;
        for (int k = 0; k < skills.Count; k++)
            if ((copy.NextSkill + k) % skills.Count is var at && Ready(skills[at])) return at;
        return -1;
    }

    // The copied attack: the weapon's damage with the supports, the skill's own conversion and the shares of its sets. Its parts and
    // times go by this; what it deals is the owner's own stroke's (StrokeUse; ours: no client code or recording settles it).
    private AttackUse ReflectionUse(Reflection copy, SkillCastPoe2 cast) => new(cast.SkillId, cast.Gem!, cast.Combat, cast.Weapon!, GemModifiers(cast.SkillId), false)
    {
        Actor = copy.Id, Seconds = cast.Seconds, Hand = cast.Skill.HandStats is { } hand ? InstanceGemsPoe2.DamageRange(hand) : default,
    };

    // The part of a sequence (Perforate, Haemorrhage) this strike is, as the owner's (NextComboStrike), by the copy's own last strike.
    private (int Part, int Set)? ReflectionPart(Reflection copy, AttackUse use, double start)
    {
        if (!HitDebuffs || use.Own(0, "statset_index_for_final_animation_combo_index") is not { } final) return null;
        int parts = PlayerClips.Parts(ClassRow.ObjectType, use.Gem.Effect.Id, MainHand?.Stance, OffHand?.Stance);
        if (parts < 2) return null;
        int part = copy.Strike is { } last && last.Skill == use.SkillId && start < last.End + Poe2AnimationClips.ChainSeconds ? (last.Part + 1) % parts : 0;
        int set = part == parts - 1 ? final : part == 0 || part >= ComboSetStats.Length ? 0 : use.Own(0, $"statset_index_for_{ComboSetStats[part]}_animation_combo_index") ?? 0;
        return (part, set < use.Count ? set : 0);
    }

    // When each hit of the copied attack lands: as the owner's own strike or slam (BeginSkillAttack), at the
    // contacts of the clip the client plays, else at even shares of the swing. A channelled charge (the Cyclones)
    // has none of its own: its stroke lands at its middle, as the owner's Cyclone does (Spin).
    private double[] ReflectionContacts(SkillCastPoe2 cast, AttackUse use, (int Part, int Set)? part, double start)
    {
        string? effect = cast.Effect?.Id;
        var combat = part is { } of ? AtComboSpeed(use, of.Part, of.Set) : cast.Combat;
        var contacts = ReflectionShape(cast) == AttackShapePoe2.Charge ? null
            : PlayerContacts(effect, cast.SkillId, cast.Seconds, PlayerAttackClock(cast.SkillId, cast.Weapon!, combat).ByHand, part?.Part);
        int hits = part is { } strike ? ComboHits(use, strike.Set) : Math.Max(1, cast.Combat?.Hits.Count ?? 0);
        return [.. Enumerable.Range(0, hits).Select(k => HitTime(contacts, k, hits, start, cast.Seconds, effect))];
    }

    private static AttackShapePoe2? ReflectionShape(SkillCastPoe2 cast) => cast.Gem is { } gem ? AttacksPoe2.ShapeOf(gem, cast.Combat) : null;

    // One contact, an attack hit of the owner's at the copy's place. The copy, its target, the range and the line between them are checked at each. A hit with an area lands on all within
    // it: Cyclone's round the copy, whether its target still stands or not, another's round the target (ours for a slam and a dash, which
    // the owner places by his own reach and way).
    private IEnumerable<byte[]> ReflectionHit(Reflection copy, int monster, SkillCastPoe2 cast, AttackUse use, int? comboSet, int hit, double now)
    {
        if (_reflection != copy || !CanReflect(copy.Source) || !MonsterTargetable(monster, now)) yield break;
        var at = copy.Walk.Cell(now);
        bool Open((int X, int Y) from, (int X, int Y) to) => _walkable is null || GridPath.Clear(_walkable, from, to);
        var shape = cast.Combat?.Hits.ElementAtOrDefault(hit) ?? new Poe2Gems.Hit(0, 0);
        List<int> struck;
        if (ReflectionShape(cast) == AttackShapePoe2.Charge)
        {
            double radius = AreaCells(cast.Combat?.Stats?.GetValueOrDefault("active_skill_base_area_of_effect_radius") is > 0 and var r ? r : 25) * cast.AreaMore;
            struck = [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && InArea(i, at, radius, now) && Open(at, MonsterCell(i, now)))];
        }
        else
        {
            var cell = MonsterCell(monster, now);
            if (_monsterLife[monster] <= 0 || Distance(at, cell) > cast.Weapon!.Range + MinionHitLeeway || !Open(at, cell)) yield break;
            struck = [monster];
            if (comboSet is null && shape.Radius > 0)
                struck.AddRange(Enumerable.Range(0, _monsters.Count).Where(i => i != monster && MonsterTargetable(i, now)
                    && InArea(i, cell, AreaCells(shape.Radius) + AreaSlack, now) && Open(cell, MonsterCell(i, now))));
        }
        use = StrokeUse(cast, now, copy.Id) ?? use;
        int set = comboSet ?? use.SetOfHit(hit);
        var (low, high) = comboSet is null ? use.Damage(set, shape.Multiplier) : use.Damage(set);
        foreach (int i in struck)
            foreach (var msg in HitMonster(i, low, high, shape.Stun, at, melee: true, now, use, set)) yield return msg;
    }
}
