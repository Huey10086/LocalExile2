using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The bosses from Act 4 on (PORTING-POE2.md, wave 78) on wave 75's boss framework: Acts 4 to 6, the
/// Trial of the Sekhemas and the Trial of Chaos, the map bosses and the pinnacle / league bosses. Data-driven: every
/// boss of data/poe2/bosses-late.json (scripts/re/poe2/bosses_late.py) gets its script from
/// <see cref="Poe2BossesLate.Plan"/>; without the file none is registered and the framework's FromData plays them.
/// Behind <c>Game_POE2_BOSSES=1</c> like the framework.
/// <list type="bullet">
/// <item>Moves: the variety's GrantedEffects with their own action (<see cref="Poe2BossesLate.Picked"/>), each with its
/// GEPL cooldown, its clip's landing as the delay and the clip's length as the action (the .ao's events).</item>
/// <item>Damage: an attack is the boss's hit × its more; a spell is its own effectiveness formula at the boss's level,
/// scaled like the boss's hit (<see cref="Poe2BossesLate.SpellHit"/>); an action without damage of its own takes
/// that of the hit it triggers (<see cref="Poe2BossesLate.TriggeredBy"/>); a body move (dodge, stance) plays its action
/// only.</item>
/// <item>Phases: the guides' thresholds (<see cref="Poe2BossesLate.Phases"/>); one phase for the others. A stage
/// change of its own (<see cref="Poe2BossesLate.StageChange"/>) begins its phase.</item>
/// <item>Adds: the varieties the skills summon (SummonedSpecificMonsters), one per summon move.</item>
/// </list>
/// A variety another agent already registered is left to its script.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    static partial void RegisterLateBosses(BossRegistryPoe2 registry)
    {
        registry.Add(HeartOfTheBlight, HeartOfTheBlightScript);
        RegisterLate(registry, Poe2BossesLate.Load());
    }

    public const string HeartOfTheBlight = "Metadata/Monsters/PrimordialBlightedCore/PrimordialBlightedCore",
        BlightedRevulsion = "Metadata/Monsters/PrimordialBlightBoss/PrimordialBlightBoss";

    /// <summary>The swarm of the Blighted Crypt: the area's own four packs, each with its MinCount (MonsterPacks 532 to 535).</summary>
    public static readonly IReadOnlyList<(string Variety, int Count)> BlightedSwarm =
    [
        ("Metadata/Monsters/PrimordialMonsters/PrimordialHound", 3), ("Metadata/Monsters/PrimordialMonsters/PrimordialMonster3", 2),
        ("Metadata/Monsters/RootedGuys/RootedGuy01/RootedGuy1____", 3), ("Metadata/Monsters/RootedGuys/RootedGuy02/RootedGuy2_", 3),
    ];

    /// <summary>
    /// The Heart of the Blight (G5_8_2). It has no attack: MonsterVarieties 1765 stands still and knows two skills, one that calls the
    /// swarm and one that calls the boss. QuestStates 658 is the swarm, 657 (Act5BlightedBossEngaged without Act5BlightedCoreKilled)
    /// asks for the Heart and the Revulsion, 656 for the Revulsion alone: so he comes while the Heart lives, and both must die.
    /// Ours, as no client file or page says: half its life as the moment he comes, a pack every 8 seconds, 25 cells round it, and
    /// that the packs are the area's.
    /// </summary>
    public static BossScriptPoe2 HeartOfTheBlightScript
    {
        get
        {
            const string swarm = "EASPrimordialBlightedCoreSummonReinforcements", boss = "EASPrimordialBlightedCoreSummonBoss";
            var call = BossMovePoe2.Custom(swarm, (b, cast) =>
            {
                var (variety, count) = BlightedSwarm[b.Random.Next(BlightedSwarm.Count)];
                return b.Summon(variety, count, b.Cell(cast.Start), 25, cast.Start, again: true, skill: b.SkillData(swarm));
            }, cooldown: 8);
            return new()
            {
                Immobile = true,
                Adds = BlightedSwarm,
                NextVariety = BlightedRevulsion,
                FightsBesideNext = true,
                Phases =
                [
                    new("swarm") { Moves = [call] },
                    new("revulsion", 0.5)
                    {
                        EnterEffect = boss,
                        OnEnter = (b, now) => [.. b.SetQuestFlags("Act5BlightedBossEngaged"), .. b.HandOver(now, BlightedRevulsion)],
                        Moves = [call],
                    },
                ],
            };
        }
    }

    /// <summary>Registers a script for each boss not registered yet; returns how many. Every boss's own waystone chance and
    /// experience go with it (<see cref="BossRewards"/>).</summary>
    public static int RegisterLate(BossRegistryPoe2 r, IReadOnlyDictionary<string, Poe2BossesLate.Boss> bosses)
    {
        int added = 0;
        foreach (var b in bosses.Values)
        {
            if (Poe2BossesLate.RewardsOf(b) is { } own && (own.MapKeyChance > 0 || own.ExperiencePercent > 0)) r.AddRewards(b.Id, own);
            if (r.Find(b.Id) is not null) continue;
            var script = LikeCampaign(r, b, Act5(b, LateScript(b)));
            // No move to pick (a trap variety, a boss whose every move is triggered): the framework's FromData.
            if (script.Phases.All(p => p.Moves.Count == 0)) continue;
            if (Poe2BossesLate.EndArenaSector.Contains(b.Id)) script = script with { FixedStates = BossScriptPoe2.EndsArenaSector() };
            r.Add(b.Id, script);
            added++;
        }
        return added;
    }

    /// <summary>
    /// A map copy of a campaign boss whose own script has phases (CrowBellBossMap_, RudjaDreadEngineerMAP) goes through the same ones: their thresholds, changes
    /// and adds are the campaign script's, the moves stay the copy's own, each in the phases in which the campaign boss uses it (one he does not use in all of
    /// them). INFERRED: the copies have the same skills, stances and clips, but no page describes their fights. Not for a boss who gives way to a next form.
    /// </summary>
    public static BossScriptPoe2 LikeCampaign(BossRegistryPoe2 r, Poe2BossesLate.Boss b, BossScriptPoe2 script)
    {
        string campaign = System.Text.RegularExpressions.Regex.Replace(b.Id, "_?(MAP|Map)[0-9]*_*$", "");
        if (campaign == b.Id || script.Phases.Count != 1 || script.NextVariety is not null
            || new[] { "", "_", "__" }.Select(end => r.Find(campaign + end)).FirstOrDefault(s => s is not null) is not { NextVariety: null, Phases.Count: > 1 } own) return script;
        var used = own.Phases.SelectMany(p => p.Moves).Select(m => m.Effect).ToHashSet();
        var entered = own.Phases.Select(p => p.EnterEffect).OfType<string>().Where(e => !used.Contains(e)).ToHashSet();
        var phases = own.Phases.Select(p => p with
        {
            EnterEffect = p.EnterEffect is { } effect && b.Skills?.Any(s => s.Effect == effect) == true ? effect : null,
            Moves = [.. script.Phases[0].Moves.Where(m => m.Effect is null || !entered.Contains(m.Effect) && (used.Contains(m.Effect) ? p.Moves.Any(o => o.Effect == m.Effect)
                : !m.Effect.EndsWith("Enraged", StringComparison.Ordinal) || p.Moves.Any(o => o.Effect?.EndsWith("Enraged", StringComparison.Ordinal) == true)))],
        }).ToList();
        return phases.Any(p => p.Moves.Count == 0) ? script
            : script with { Phases = phases, Adds = [.. script.Adds, .. own.Adds.Where(a => script.Adds.All(x => !string.Equals(x.Variety, a.Variety, StringComparison.OrdinalIgnoreCase)))] };
    }

    static readonly Lazy<IReadOnlyList<Poe2Monsters.LevelStats>> LateLevels = new(() => Poe2Monsters.LoadLevels());

    /// <summary>Connal, the Tormented (MapWillow): Lachlann's map variety. BitterGuyBossMap_.ot creates him in the state fight 0: immobile, no target,
    /// his idle clip paused; fight 1 sets him free. No other type of the server's monsters waits for a state so (all .ot chains searched).</summary>
    public const string Connal = "Metadata/Monsters/BitterGuy/BitterGuyBossMap";

    /// <summary>A late boss's script from its plan.</summary>
    public static BossScriptPoe2 LateScript(Poe2BossesLate.Boss b, IReadOnlyList<Poe2Monsters.LevelStats>? levels = null)
    {
        var plan = Poe2BossesLate.Plan(b);
        var all = Poe2BossesLate.Moves(b);
        var table = levels ?? LateLevels.Value;
        var made = new Dictionary<Poe2BossesLate.Move, BossMovePoe2?>();
        BossMovePoe2? MoveOf(Poe2BossesLate.Move m) => made.TryGetValue(m, out var x) ? x : made[m] = AtPoints(b, LateMove(b, m, all, table), all) is { } x2 ? x2 with { CooldownGroup = m.Skill.CooldownGroup, FollowUp = Poe2BossesLate.StepAfter(b, m) } : null;
        var next = Poe2BossesLate.NextForms.GetValueOrDefault(b.Id);
        var phases = plan.Phases.Where(p => next?.EnterBelow is not { } change || p.EnterBelow > change)
            .Select(p => new BossPhasePoe2(p.Name, p.EnterBelow)
            {
                NeedsBallista = p.Ballista,
                PartnerDies = p.Partner?.Variety,
                OnEnter = p.Change is { } change ? (ctx, now) => ChangeStage(ctx, now, change, p.Partner?.FullLifeAfter)
                    : p.Parts is { } parts ? BossPhasePoe2.OneAfterTheOther(parts) : null,
                UntargetableSeconds = p.Parts?.Sum(x => x.Seconds) ?? 0,
                RealChange = p.Real,
                Moves = [.. p.Moves.Where(m => next?.Effect is null || m.Effect != next.Effect).Select(MoveOf).OfType<BossMovePoe2>()],
            }).ToList();
        if (next is { EnterBelow: { } below })
            phases.Add(new BossPhasePoe2("transform", below)
            {
                EnterBasicAction = next.BasicAction,
                OnEnter = (ctx, now) => [.. ctx.SetQuestFlags(next.Flags), .. Act1BossScripts.Transform(ctx, now, next.Variety, next.Effect,
                    atStart: [], atRemove: next.Leaves, removeEvent: next.LeavesAt, basicAction: next.BasicAction)],
                Moves = [],
            });
        bool later = Poe2BossesLate.NextForms.Values.Any(f => string.Equals(f.Variety, b.Id, StringComparison.OrdinalIgnoreCase));
        var script = new BossScriptPoe2
        {
            Adds = [.. plan.Adds, .. Raised(phases)],
            NextVariety = next?.Variety,
            OnAggro = later ? LaterFormArrives : b.Id == Connal ? (ctx, now) => ctx.SetState("fight", 1) : null,
            Phases = phases,
        };
        return b.Id == BeastTwo ? WithCocoon(script, b, all, table) : script;
    }

    // A stage begins: the boss is busy for the clip of its change, whose events set the states and give its life back. A stance
    // change aims at the boss's own cell, as BossIntroStanceChange's.
    static IEnumerable<byte[]> ChangeStage(BossContextPoe2 b, double now, Poe2BossesLate.StageChange change, double? fullLifeAfter = null)
    {
        if (fullLifeAfter is { } wait) b.Schedule(now + wait, _ => b.MonsterAlive(b.Index) ? b.FillLife().ToList() : []);
        double clip = b.KeySeconds(b.Index, change.Key) ?? BasicActionSeconds;
        double At(string name) => now + (b.KeyEventSeconds(change.Key, name) is [var at, ..] ? at : 0);
        // A death in the clip does not end the attempt: the look of the new stage would come back on the corpse.
        foreach (var (state, value, name) in change.States)
            b.Schedule(At(name), _ => b.MonsterAlive(b.Index) ? b.SetState(state, value).ToList() : []);
        if (change.LifeBackAt is { } back)
        {
            b.Untargetable(clip, now);
            b.Schedule(At(back), _ => b.FillLife().ToList());
        }
        b.Busy(now + clip);
        return b.SkillData(change.Effect) is null ? []
            : b.Action(change.Effect, change.Key.StartsWith("ChangeToStance", StringComparison.Ordinal) ? b.Cell(now) : b.PlayerCell(now), now, clip);
    }

    /// <summary>
    /// A fight's later form begins: its ChangeToStance1 (just sent) is the clip of the change, in which it takes no damage
    /// ("Tavakai will become invulnerable", web:poe2wiki). Tavakai's later forms are created hidden (KaruiCaptainBoss2.ot and
    /// 3.ot: invis = 1, on_or_create_state_invis_1 = DisableRendering) and shown at the clip's <c>visible</c> event, the
    /// moment the old form's <c>invis1</c> hides it. Doryani's mech is created out of the fight (DoryaniMech.ot: <c>enabled</c> 0
    /// disables its targeting and collision) and enters it with <c>enabled</c> 2, here as its clip ends (inferred; its 1, a camera
    /// scene, is not set).
    /// </summary>
    static IEnumerable<byte[]> LaterFormArrives(BossContextPoe2 b, double now)
    {
        double? clip = b.KeySeconds(b.Index, "ChangeToStance1");
        if (clip is { } seconds) b.Untargetable(seconds, now);
        return [.. Set("invis", 0, b.KeyEventSeconds("ChangeToStance1", "visible") is [var shown, ..] ? shown : null), .. Set("enabled", 2, clip)];

        IEnumerable<byte[]> Set(string state, int value, double? after)
        {
            if (after is not { } wait) return b.SetState(state, value);
            b.Schedule(now + wait, _ => b.SetState(state, value).ToList());
            return [];
        }
    }

    // The triggers whose parts go off at their own points, as in the campaign (BoneStorms, DevourerHeadMoves): the radius there (cells) and the skill that strikes.
    static readonly Dictionary<string, (double Radius, string Strikes)> LateTriggers = new()
    {
        ["GTBoneStorm"] = (18, "GSBoneStorm"), ["MudBurrowerGoopGT"] = (8, "GAMudBurrowerGoopSmallImpact"),
    };

    // The triggers whose part summons, as in the campaign: the part, whose data names the monster, how many one use raises (the row's waves), and how many are
    // kept back (the campaign's: one use, of the Shaman's corpses four groups). The Miller's and the Rust King's parts name a register of several: the campaign's.
    static readonly Dictionary<string, string> LateRaised = new()
    {
        ["GTSwollenMillerZombieSummon"] = Act1BossScripts.MillerDrowned, ["RustKingBossSummonSkeletonsGT"] = Act1BossScripts.RustKingSoldier,
    };
    static readonly Dictionary<string, (string Part, int Count, int Kept)> LateSummons = new()
    {
        ["GTSwollenMillerZombieSummon"] = ("SSMMillerZombieHoardSpawn", 10, 10), ["RustKingBossSummonSkeletonsGT"] = ("RustKingBossSummonSkeleton", 17, 17),
        ["GTCarrionCroneWolfSummon"] = ("SSMCarrionCroneRaiseWolves", 5, 5),
        ["GTWifeMonsterBoneWall"] = ("SSMWifeMonsterBoneWall", 38, 38), ["GTVampireQueenBoneWall"] = ("SSMVampireQueenBoneWall", 38, 38),
        ["GTDredgeFiendShamanBossZombieLeft"] = ("SSMDredgeFiendShamanBossZombieDefense", 5, 24),
        ["GTDredgeFiendShamanBossZombieRight"] = ("SSMDredgeFiendShamanBossZombieDefense", 5, 24),
        ["GTDredgeFiendShamanBossZombieWall"] = ("SSMDredgeFiendShamanBossZombieDefense", 6, 24),
        ["GTDredgeFiendShamanBossZombieCircleDefensive"] = ("SSMDredgeFiendShamanBossZombieDefense", 6, 24),
        ["GTDredgeFiendShamanBossZombieBullrush"] = ("SSMDredgeFiendShamanBossZombieOffense", 6, 24),
        ["GTDredgeFiendShamanBossZombieCircleOffensive"] = ("SSMDredgeFiendShamanBossZombieOffense", 6, 24),
    };

    static BossMovePoe2 Raises(BossMovePoe2 move, string variety, int count)
    {
        bool wolves = move.Effect == "GTCarrionCroneWolfSummon", walls = move.Effect!.EndsWith("BoneWall", StringComparison.Ordinal);
        var raises = (move with
        {
            Shape = BossShape.Summon, Variety = variety, Count = count, Use = null, WholeGroup = move.Effect.StartsWith("GTDredgeFiend", StringComparison.Ordinal),
            OnSummoned = wolves ? Act1BossScripts.RaiseWolf : walls ? Act1BossScripts.StandWall : null,
        }).Triggered();
        return wolves && raises.Use is { } use ? raises with { Use = (ctx, cast) => [.. use(ctx, cast), .. Act1BossScripts.BeiraReviveWave(ctx, cast)] } : raises;
    }

    // What a script's triggers raise and nothing else of the plan brings.
    static IEnumerable<(string Variety, int Count)> Raised(IEnumerable<BossPhasePoe2> phases) =>
        phases.SelectMany(p => p.Moves).Where(m => m is { Variety: not null, Effect: not null } && LateSummons.ContainsKey(m.Effect))
            .GroupBy(m => m.Variety!, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.Max(m => LateSummons[m.Effect!].Kept)));

    static BossMovePoe2? AtPoints(Poe2BossesLate.Boss b, BossMovePoe2? move, IReadOnlyList<Poe2BossesLate.Move> all) =>
        move?.Effect is { } summons && LateSummons.TryGetValue(summons, out var of)
            && (all.FirstOrDefault(m => m.Effect == of.Part)?.Summons.FirstOrDefault() ?? LateRaised.GetValueOrDefault(summons)) is { } variety
            ? Raises(move, variety, of.Count)
        : move?.Effect is { } effect && LateTriggers.TryGetValue(effect, out var at) && all.FirstOrDefault(m => m.Effect == at.Strikes) is { } part
            ? move.Triggered(at.Radius, explosion: at.Strikes, deals: ctx => PartHit(ctx, b, part)) with { SpellHit = null } : move;

    // A TriggerBeam that fires a part of his own where it ends (generic_skill_trigger_skills_with_id 1 and the part's generic_skill_trigger_id 1): the
    // Prisoner's tendrils. The part deals what the beam does.
    static readonly Dictionary<string, string> BeamParts = new() { ["TBPrisonerBossBloodTendrils"] = "GSPrisonerBossBloodTendrilImpact" };

    /// <summary>One move on the framework, or null for a move it cannot play. The cooldowns are the data's; where it has none, the 4 s of a move
    /// without a hit of its own or with a spell's and the 15 s of a summons are ours. A teleport takes the boss along
    /// (<see cref="BossBodyMovesPoe2.TeleportCell"/>), and so does a dash to the target whose clip does not move him itself
    /// (<see cref="BossBodyMovesPoe2.DashDestination"/>).</summary>
    public static BossMovePoe2? LateMove(Poe2BossesLate.Boss b, Poe2BossesLate.Move m, IReadOnlyList<Poe2BossesLate.Move> all,
        IReadOnlyList<Poe2Monsters.LevelStats> levels)
    {
        if (LateMoveOf(b, m, all, levels) is not { } move) return null;
        if (move.HitEffect is { } part && all.FirstOrDefault(t => t.Effect == part) is { } hit && Poe2BossesLate.ByNameOnly(m, hit, all)) move = move with { HitGuessed = true };
        return BossBodyMovesPoe2.KindOf(m.Skill.ActiveSkill) switch
        {
            BossBodyMoveKind.Teleport => move with { BodyMove = true },
            BossBodyMoveKind.DashToTarget => move with { BodyMove = true, UnlessClipMoves = true },
            _ => move,
        };
    }

    static BossMovePoe2? LateMoveOf(Poe2BossesLate.Boss b, Poe2BossesLate.Move m, IReadOnlyList<Poe2BossesLate.Move> all,
        IReadOnlyList<Poe2Monsters.LevelStats> levels)
    {
        int weight = Poe2BossesLate.Weight(m);
        double cooldown = m.CooldownMs / 1000.0, delay = m.TelegraphMs / 1000.0, action = m.ActionMs / 1000.0;
        bool knownDelay = m.Skill.HitMs is > 0;
        // An action without damage of its own deals its triggered hit's.
        var source = BeamParts.TryGetValue(m.Effect, out var ends) && all.FirstOrDefault(t => t.Effect == ends) is { } blast ? blast : m.IsSpell || m.Kind is Poe2BossesLate.MoveKind.Melee or Poe2BossesLate.MoveKind.AreaAttack
            or Poe2BossesLate.MoveKind.Projectile ? m : Poe2BossesLate.TriggeredBy(m, all) ?? m;
        switch (m.Kind)
        {
            case Poe2BossesLate.MoveKind.Summon when m.Summons.Count > 0:
                return BossMovePoe2.Summon(m.Effect, m.Summons[0], 1, cooldown > 0 ? cooldown : 15, weight) with
                { DelaySeconds = delay, ActionSeconds = action, MaxCells = m.MaxCells };
            case Poe2BossesLate.MoveKind.Melee when !source.IsSpell:
                return BossMovePoe2.Melee(m.Effect, weight, cooldown, source.AttackMore) with
                {
                    DelaySeconds = knownDelay ? delay : null, ActionSeconds = m.Skill.ClipMs is > 0 ? action : null,
                    // (The late bosses outside Act 5 keep the one hit they had: open.)
                    OwnDamage = b.Areas.Any(a => a.Kind == "act5"),
                };
            // A charge from the table runs, and hits, as the client plays it (Poe2TableCharge); its reach is the generic fight's.
            case Poe2BossesLate.MoveKind.Dodge when m.Skill.ActiveSkill == "table_charge":
                return BossMovePoe2.Circle(m.Effect, source.RadiusCells, delaySeconds: 0, weight, cooldown, maxCells: 30, damageMore: m.AttackMore);
        }
        if (source.IsSpell)
            return SpellMove(b, m, source, levels, weight, cooldown, delay, action);
        if (source.Kind is Poe2BossesLate.MoveKind.AreaAttack or Poe2BossesLate.MoveKind.Melee)
            return BossMovePoe2.Circle(m.Effect, source.RadiusCells, delay, weight, cooldown, BossAim.Target, m.MaxCells, source.AttackMore)
                with { ActionSeconds = action, HitEffect = source.Effect };
        if (source.Kind is Poe2BossesLate.MoveKind.Projectile)
            return BossMovePoe2.Projectile(m.Effect, m.MaxCells, weight: weight, cooldown: cooldown, delaySeconds: delay,
                damageMore: source.AttackMore) with { ActionSeconds = action, HitEffect = source.Effect };
        // A body move or a plain action: the action alone (the client plays it; no hit).
        return m.Kind is Poe2BossesLate.MoveKind.Dodge or Poe2BossesLate.MoveKind.Stance or Poe2BossesLate.MoveKind.Action
            or Poe2BossesLate.MoveKind.Summon or Poe2BossesLate.MoveKind.AreaSpell
            ? BossMovePoe2.Custom(m.Effect, (_, _) => [], weight, cooldown > 0 ? cooldown : 4, m.MaxCells) with { ActionSeconds = action }
            : null;
    }

    // A spell move: its hit at the boss's level as a circle at the target (a projectile spell as a shot), scheduled at the
    // landing; the framework sends the action.
    static BossMovePoe2 SpellMove(Poe2BossesLate.Boss b, Poe2BossesLate.Move m, Poe2BossesLate.Move source,
        IReadOnlyList<Poe2Monsters.LevelStats> levels, int weight, double cooldown, double delay, double action)
    {
        bool shot = source.Kind == Poe2BossesLate.MoveKind.Projectile;
        double radius = source.RadiusCells, range = m.MaxCells;
        bool triggers = m.Skill.ActiveSkill is "geometry_trigger" or "trigger_beam", atTarget = Poe2BossesLate.AtTarget.Contains(source.Effect),
            own = !shot && !triggers && !atTarget && source.Effect == m.Effect;   // (one at the target reaches as far as it is aimed)
        Poe2Monsters.LevelStats? LevelOf(BossContextPoe2 ctx) => ctx.Level >= 1 && ctx.Level <= levels.Count ? levels[ctx.Level - 1] : null;
        (int Min, int Max)? HitOf(BossContextPoe2 ctx) => Poe2BossesLate.SpellHit(source, b, LevelOf(ctx), ctx.Hit);
        return BossMovePoe2.Custom(m.Effect, (ctx, cast) =>
        {
            // (A Soulrend's shot has no hit, but leaves its damage over time, as an ordinary monster's.)
            if (shot && Poe2BossesLate.SpellDot(source, b, LevelOf(ctx), ctx.Hit) is { } dot)
                ctx.Schedule(cast.HitAt, t => { ctx.Shoot(source.Effect, cast.AimNow, 80, 2.5, range, (0, 0), t, dot: dot); return []; });
            if (HitOf(ctx) is not { } hit) return [];
            if (shot)
                ctx.Schedule(cast.HitAt, t =>
                {
                    var shown = ctx.Session.ShownShot(ctx.Index, cast.Move, cast.AimNow);
                    ctx.Shoot(source.Effect, cast.AimNow, 80, 2.5, range, hit, t, shown?.Sequence);
                    return shown is { } seen ? [seen.Message] : [];
                });
            // A geometry spell the boss's own action fires hits in the client's shape (Poe2GeometryAttack), from the boss
            // towards the action's target; a GeometryTrigger's or a beam's part goes off elsewhere and keeps the circle.
            else if (triggers || !(own ? ctx.HitGeometry(ctx.SkillData(source.Effect), cast, hit)
                : ctx.HitGeometry(ctx.SkillData(source.Effect), cast, atTarget, hit)))
                ctx.Schedule(cast.HitAt, t => ctx.HitCircle(cast.AimNow, radius, hit, t));
            return [];
        }, weight, cooldown > 0 ? cooldown : 4, range) with { DelaySeconds = delay, ActionSeconds = action, DamageMore = 1, HitEffect = source.Effect, OwnShape = own, SpellHit = HitOf };
    }
}
