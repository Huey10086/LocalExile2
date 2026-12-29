using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Regular monsters fighting with their whole skill set (PORTING-POE2.md, wave 96): a monster the Gateway gave a
/// <see cref="MonsterKit"/> (data/poe2/monster-skills.json, <c>Game_POE2_MONSTER_SKILLS=1</c>) picks, at each decision
/// once aggroed, a move of its kit: a ready move with a cooldown first, then an everyday ranged move, then its melee
/// (the generic swing, wave 23). Each is the monster's action (S→C 0x1c8 with the skill's Actor id, as the bosses') and a
/// hit the server times and resolves as the boss framework's do: a projectile flies as wave 45's shots, an area, mortar,
/// detonated corpse or leap lands round its cell, a summon wakes its children (placed dormant by the Gateway), a teleport
/// moves it (0x1dd), a curse lands on the player (InstanceSessionPoe2.PlayerDebuffs.cs), a howl only plays. Immobile monsters (the .ot's Pathfinding) never walk; ranged and caster
/// monsters stay at range and step back from a player who comes near; an on-death skill (the Fungal Zombie's explosion)
/// goes off round the corpse. Without a kit, or with <see cref="MonsterSkillsEnabled"/> off, nothing changes.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether this session plays the monsters' kits (default: <see cref="Poe2MonsterSkills.Enabled"/>).</summary>
    public bool MonsterSkillsEnabled { get; set; } = Poe2MonsterSkills.Enabled;

    /// <summary>Whether an on-death skill also sends the dead monster's action (0x1c8 with the death skill): off by default
    /// (env <c>Game_POE2_MONSTER_DEATH_ACTIONS=1</c>), as a corpse's action is not seen live; the hit (0x1cd) goes out
    /// either way.</summary>
    public bool MonsterDeathActions { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_DEATH_ACTIONS") == "1";

    private sealed class KitState
    {
        // (By the move itself, as a boss's: a twentieth of the time.)
        public readonly Dictionary<MonsterMove, double> Ready = new(ReferenceEqualityComparer.Instance);
        public bool Started;
        public double KiteAt = double.NegativeInfinity;
        public bool DeathDone;
        public (int X, int Y)? Along;   // where a fellow's charge takes it (InstanceSessionPoe2.ChargePauses.cs)
        public double RoomAsked = double.NegativeInfinity;      // when it was last without room for a charge
        public MonsterMove? Wants;      // an everyday move it has rolled that does not start from where it stands: it walks there first
        public double SteppingSince = double.NegativeInfinity;     // when it began to walk into the distance of a slam
    }

    private readonly Dictionary<int, KitState> _kitStates = [];

    /// <summary>The i-th monster's kit while the kits play, else null.</summary>
    private MonsterKit? KitOf(int i) =>
        MonsterSkillsEnabled && i >= 0 && i < _monsters.Count && !_bosses.ContainsKey(i) ? _monsters[i].Kit : null;

    private KitState KitStateOf(int i) => _kitStates.TryGetValue(i, out var k) ? k : _kitStates[i] = new KitState();

    /// <summary>Whether a monster's or boss's use of a move starts its cooldown on every move of the same cooldown group (env
    /// Game_POE2_SHARED_COOLDOWNS=0: on that move alone). Read: the client's cooldown manager does so (0x1422a13f0 → 0x1422a1890, all groups but
    /// 66). Inferred: that it holds for the monsters the server plays; the groups of their skills are the data's, mostly the left and the right
    /// form of one move.</summary>
    public static bool SharedCooldowns { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SHARED_COOLDOWNS") != "0";

    /// <summary>Whether the i-th monster's kit has the move ready (tests).</summary>
    public bool KitMoveReady(int i, string effect, double now)
    {
        lock (_lock)
            return KitOf(i)?.Moves.FirstOrDefault(m => m.Effect == effect) is { } move
                && (!KitStateOf(i).Ready.TryGetValue(move, out double at) || now >= at);
    }

    // Whether the monster stands still for good: Pathfinding immobile, unless its state that frees it has been set.
    private bool KitImmobile(int i, MonsterKit kit) =>
        kit.Immobile && !(kit.MobileState is { } free && CurrentObject(i).State(free.State) is int v && v >= free.Value);

    /// <summary>
    /// The i-th monster's decision with its kit (from MonsterTick, aggroed and free): the messages, and whether it acted
    /// (a move, a stand, a step back or an approach to range); false leaves the generic melee and chase to it.
    /// </summary>
    private (bool Acted, List<byte[]> Sent) KitDecide(int i, MonsterKit kit, (int X, int Y) at, (int X, int Y) foe,
        (int X, int Y) player, double now)
    {
        var sent = new List<byte[]>();
        var k = KitStateOf(i);
        var s = _monsterStates[i];
        if (!k.Started)
        {
            // The packs do not all fire at once: each cooldown move starts somewhere in its cooldown (ours).
            k.Started = true;
            foreach (var m in kit.Moves.Where(m => m.CooldownSeconds > 0))
                k.Ready[m] = now + _random.NextDouble() * m.CooldownSeconds * 0.5;
            PauseBeforeCharge(kit, k, now);
        }
        // (By orders its blow begins where the client's range test first holds, and that counts whole cells.)
        double d = s.Walk.ByOrder ? Distance(at, foe) : DistanceFrom(i, foe, now), toPlayer = Distance(at, player), reach = MonsterReach(i, s.Target);
        bool clear = ShotLineClear(at, player);
        bool immobile = KitImmobile(i, kit);
        // The line the client asks before an action that names no target (all but a melee's), to the cell it is aimed at. Not asked of one that never
        // walks: whether the client then starts it all the same is not proved, so it does as before.
        bool stays = immobile || _monsters[i].Variety is not { MovementSpeed: > 0 };
        bool Line((int X, int Y) aimed) => stays || StartLineClear(i, at, aimed, TargetBody(null), named: false);
        bool sees = Line(player);
        // (A shape strikes the player alone here, so a minion still takes the plain swing.)
        bool shaped = kit.BasicShape && s.Target is null, swings = !kit.BasicShot && !kit.SuppressBasicSwing && !shaped && _monsters[i] is { Attack: not null, NoSwing: false };
        bool Usable(MonsterMove m)
        {
            if (m.Generic || k.Ready.TryGetValue(m, out double ready) && now < ready) return false;
            if (HiddenApproach && m.Effect == Submerge) return !_hidden.Contains(i) && toPlayer >= SubmergeCells && OrdersMoves(i, s, now);
            if (HiddenApproach && m.Effect == EmergeReap && !_hidden.Contains(i)) return false;
            // A melee or a slam. All but the melee name no target, so they start from minimum - 1 to maximum - 1 cells of the aimed cell
            // (KitGround). Not through a wall from farther off than the plain reach.
            if (m.FromReach && !KitBlowSeen(i, m, reach, swings)) return false;
            if (m.FromReach) return d <= KitFarthest(i, m, reach) && (!KitGround(i, m) || Distance(at, foe) is var cells && cells >= KitMinimum(i) && cells <= KitFarthest(i, m, reach)) && (m.NeedsNoLine || (d <= reach || clear) && StartLineClear(i, at, foe, TargetBody(s.Target), named: !KitGround(i, m))) && KitReaches(i, m, at, foe, reach);
            switch (m.Kind)
            {
                case MonsterMoveKind.Projectile: return toPlayer <= (kit.ClosesIn ? Math.Max(m.MaxCells, reach) : m.MaxCells) && clear && sees;      // (also one that needs no line: its shot would stop there)
                case MonsterMoveKind.Mortar or MonsterMoveKind.Area or MonsterMoveKind.Curse:
                    return toPlayer >= m.MinCells && toPlayer <= KitFarthest(i, m, reach) && Open(m) && KitReaches(i, m, at, player, reach);
                case MonsterMoveKind.Dash when TableChargeOf(i, m) is { } row: return !immobile && toPlayer >= LeastFrom(row.Near ?? 0)
                    && toPlayer <= Poe2ClientReach.Reach(row.Far ?? (int)m.MaxCells, MonsterBody(i), Poe2ClientReach.Player) && clear && sees && ChargeHasRoom(i, k, m, at, player, now);
                case MonsterMoveKind.Dash: return !immobile && toPlayer >= m.MinCells && toPlayer <= m.MaxCells && clear && sees;
                case MonsterMoveKind.Teleport: return !immobile && toPlayer <= m.MaxCells && (!MonsterStartLine || KitTeleport(i, m, at, player) is not null);
                case MonsterMoveKind.Summon: return toPlayer <= m.MaxCells && DormantOf(m.SummonVariety).Count > 0 && Open(m);
                case MonsterMoveKind.DetonateDead: return m.Corpses is { } blast && toPlayer <= m.MaxCells + blast.RadiusCells && CorpseNear(player, at, m.MaxCells, blast, now) is int corpse && (m.NeedsNoLine || Line(CorpseCell(corpse, now)));
                case MonsterMoveKind.Action: return toPlayer <= m.MaxCells && (MonsterHeals.Of(m.Effect) is null || HurtAlly(i, m.MaxCells, now) is not null) && Open(m);
                default: return false;
            }
        }
        // To where KitUse aims it: a healing at the ally, the others at the player. (An explosion round its user aims at its own cell, which needs no
        // line; ours: it goes off where the monster sees the player, not behind a wall.)
        bool Open(MonsterMove m) => m.NeedsNoLine || (m.Shot is null && MonsterHeals.Of(m.Effect) is not null ? Line(HurtAlly(i, m.MaxCells, now) ?? at) : sees);
        // Under the ground it comes to her for its Reap alone.
        if (_hidden.Contains(i) && OrdersMoves(i, s, now) && kit.Moves.FirstOrDefault(m => m.Effect == EmergeReap) is { } reap && !HoldsOrderTo(s, reap))
        {
            if (MoveInRange(i, reap, at, player)) sent.AddRange(KitUse(i, kit, k, reap, at, player, player, now));
            else sent.Add(OrderAttack(i, s, player, now, move: reap));
            return (true, sent);
        }
        if (GoesAlong(i, kit, k, s, at, player, immobile, now) is { } goal)
        {
            sent.AddRange(KitUse(i, kit, k, kit.Moves.First(m => m.Effect == RhoaCharge), at, goal, goal, now, along: true));
            return (true, sent);
        }
        // Ordered to one of them: on until that begins.
        if (s.Walk.HoldsOrder && s.OrderMove is { } told)
        {
            if (!OrdersMoves(i, s, now)) s.Walk.OrderOver();
            else if (MoveInRange(i, told, at, player) && ChargeHasRoom(i, k, told, at, player, now))
            {
                sent.AddRange(KitUse(i, kit, k, told, at, player, player, now));
                return (true, sent);
            }
            else
            {
                if (OrderDue(i, s, player, now)) sent.Add(OrderAttack(i, s, player, now, move: told));
                return (true, sent);
            }
        }
        // A ready move with a cooldown, else an everyday one that is not the plain melee (with the plain melee in reach,
        // one of the two by an even roll).
        // (Ours: an explosion that ends it has no cooldown, but goes before the swing: it is what the monster comes for.)
        var special = kit.Moves.Where(m => (!m.Basic || m.EndsIt) && Usable(m)).ToList();
        MonsterMove? pick = special.Count > 0 ? special[_random.Next(special.Count)] : null;
        if (k.Wants is { } wanted && (pick is not null || Usable(wanted))) (pick, k.Wants) = (pick ?? wanted, null);
        // A slam that is ready, its target in the swing's reach but not at the distance the slam starts from: there first. The client would
        // walk the same way by itself, but after the action's message, while the server's hit clock already ran.
        // (Not behind a wall: that place lies behind it too, and it would turn back there on its way round.)
        bool sight = Line(foe);
        if (pick is null && !immobile && d <= reach && sight && KitStep(i, kit, k, swings, at, foe, reach, now) is { } there)
        {
            s.Walk.Speed = Math.Max(1, _monsters[i].Variety?.MovementSpeed ?? 1) * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
            if (s.Walk.Go(there, now, MonsterCorrectionSeconds) is { } order) sent.Add(SendWalk(MonsterId(i), s.Walk, order, now));
            return (true, sent);
        }
        // One that chases by its swing's order goes on to swing: a shot told on the way would be a second order.
        // (But one whose begin on the client is not known is only ever used from where it stands: it takes that on its way, as before.)
        bool goesOn = pick is null && s.Walk.HoldsOrder && s.OrderMove is null && swings && d > reach && !kit.KeepsDistance && !kit.ClosesIn && OrdersMoves(i, s, now);
        if (goesOn && !kit.Moves.Any(m => m.Basic && m is { FromReach: false, StartCells: 0 } && Usable(m))) return (false, sent);
        if (pick is null)
        {
            k.Wants = null;
            var basics = kit.Moves.Where(m => m.Basic && Usable(m)).ToList();
            // A monster whose own attack is a shot (MonsterKit.BasicShot) has no swing: its "reach" was the shot's range.
            // One whose own attack is a shape of the kit (MonsterKit.BasicShape) has none against the player either.
            bool meleeInReach = swings && d <= reach;
            // (One whose own range ends about where it swings from has no other place to be used from than the swing's: in the same roll.)
            // (But one that keeps its distance does not come on to swing: beyond its swing's reach it shoots, or it would stand there for good.)
            // (A hand that reaches as far as a shot is a bow, whose arrow the data lacks: its other shot goes into the roll with it, or it would never come.)
            bool Close(MonsterMove m) => m.FromReach || m.StartCells > 0 && meleeInReach && reach > Poe2MonsterSkills.AreaSpellCells || KitWalksOn && swings && m.MaxCells <= reach + CloseCells && (meleeInReach || !kit.KeepsDistance);
            var ranged = basics.Where(m => !Close(m) && !(goesOn && m.StartCells > 0)).ToList();
            var melee = basics.Where(Close).ToList();
            // Those that would start from nearer: rolled like the rest, and then it walks there (KitStep).
            var nearer = KitWalksOn && meleeInReach && !immobile && sight && now - k.SteppingSince > StepSeconds + StepPauseSeconds
                ? kit.Moves.Where(m => m.Basic && !Usable(m) && KitStepBounds(i, m, reach, Distance(at, foe)) is not null).ToList() : [];
            if (!meleeInReach && ranged.Count > 0) pick = ranged[_random.Next(ranged.Count)];
            else if (meleeInReach && melee.Count + nearer.Count > 0 && _random.Next(melee.Count + nearer.Count + 1) > 0)
            {
                int which = _random.Next(melee.Count + nearer.Count);
                if (which < melee.Count) pick = melee[which];
                else
                {
                    k.Wants = nearer[which - melee.Count];
                    if (KitStep(i, kit, k, swings, at, foe, reach, now) is not { } nearerPlace) { k.Wants = null; return (false, sent); }
                    s.Walk.Speed = Math.Max(1, _monsters[i].Variety?.MovementSpeed ?? 1) * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
                    if (s.Walk.Go(nearerPlace, now, MonsterCorrectionSeconds) is { } order) sent.Add(SendWalk(MonsterId(i), s.Walk, order, now));
                    return (true, sent);
                }
            }
            else if (meleeInReach) return (false, sent);      // the generic swing
            else if (ranged.Count > 0) pick = ranged[_random.Next(ranged.Count)];
            // Its shape is all it has, from as far as it reaches; or it has no plain swing, and this is what it has instead.
            else if ((shaped || kit.SuppressBasicSwing || KitWalksOn && !swings) && melee.Count > 0) pick = melee[_random.Next(melee.Count)];
        }
        if (pick is not null)
        {
            k.SteppingSince = double.NegativeInfinity;
            sent.AddRange(KitUse(i, kit, k, pick, at, KitGround(i, pick) ? StartAim(at, foe, KitMaximum(i, pick, reach)) : foe, player, now));
            return (true, sent);
        }
        // One that has only what a part of it grants (a banner) has nothing to strike with: it stands at the player.
        if (kit.SuppressBasicSwing && kit.Moves.Count == 0 && d <= reach)
        {
            if (s.Walk.Stop(now) is { } stopped) sent.Add(SendWalk(MonsterId(i), s.Walk, stopped, now));
            return (true, sent);
        }
        if (swings && d <= reach) return (false, sent);
        // Behind a wall it walks on, round it, to where it sees the player.
        bool round = shaped && d <= reach && !sees;
        if (immobile || shaped && d <= reach && !round)      // (in reach with its shape not ready: it waits)
        {
            if (s.Walk.Stop(now) is { } stop) sent.Add(SendWalk(MonsterId(i), s.Walk, stop, now));
            return (true, sent);
        }
        if (!kit.KeepsDistance && !round)
        {
            if (shaped && MoveToOrder(i, s, kit, k, at, player, now) is { } shape) { sent.Add(OrderAttack(i, s, player, now, move: shape)); return (true, sent); }
            // Recorded: the Twig Monster (a caster that is melee, too) chased nine times by its swing and three times by its beam; its caster kind by the
            // beam alone. Ours: an even roll, once a chase.
            if (swings && !kit.ClosesIn && !s.Walk.HoldsOrder && MoveToOrder(i, s, kit, k, at, player, now, everyday: true) is { } cast && (kit.FromAfar || _random.Next(2) == 0))
            {
                sent.Add(OrderAttack(i, s, player, now, move: cast));
                return (true, sent);
            }
            return (false, sent);
        }
        // A ranged monster: back off from a player who came near, walk into range, else hold its ground.
        // (A monster whose own attack is a shot has no melee reach to keep clear of: its "reach" is that shot's range.)
        double keep = Math.Max((kit.BasicShot ? 0 : reach) + 4, kit.RangeCells * Poe2MonsterSkills.KiteShare);
        if (!StandsItsGround && sees && !kit.BarelyMoves && toPlayer < keep && now >= k.KiteAt && KiteCell(i, at, player) is { } away)
        {
            k.KiteAt = now + Poe2MonsterSkills.KiteEverySeconds;
            s.Walk.Speed = Math.Max(1, _monsters[i].Variety?.MovementSpeed ?? 1) * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
            if (s.Walk.Go(away, now, MonsterCorrectionSeconds) is { } order) sent.Add(SendWalk(MonsterId(i), s.Walk, order, now));
            return (true, sent);
        }
        if (toPlayer > kit.RangeCells || !clear || !sees)
        {
            if (MoveToOrder(i, s, kit, k, at, player, now) is { } shot) { sent.Add(OrderAttack(i, s, player, now, move: shot)); return (true, sent); }
            // (Behind a wall on to the player himself: the nearest place in range can lie behind it too, and it would turn back there on its way round.)
            double stopAt = sees && toPlayer > kit.RangeCells ? kit.RangeCells * ShotApproach : 1;
            (int X, int Y) target;
            if (_walkable is { } walkable) target = ChaseInSight(i, walkable, at, clear && sees ? PlayerAhead(player, now) : player, stopAt);
            else
            {
                double share = toPlayer <= 0 ? 0 : Math.Max(0, (toPlayer - stopAt) / toPlayer);
                target = ((int)Math.Round(at.X + (player.X - at.X) * share), (int)Math.Round(at.Y + (player.Y - at.Y) * share));
            }
            s.Walk.Speed = Math.Max(1, _monsters[i].Variety?.MovementSpeed ?? 1) * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
            if (TooShortALeg(s, target, now)) target = RunsAlong(s, at, player, now) ?? at;
            if (s.Walk.Go(target, now, MonsterCorrectionSeconds, onlyWithAWay: OnlyWithAWay) is { } order) sent.Add(SendWalk(MonsterId(i), s.Walk, order, now));
            return (true, sent);
        }
        if (s.Walk.Stop(now) is { } hold) sent.Add(SendWalk(MonsterId(i), s.Walk, hold, now));
        return (true, sent);
    }

    // Whether a move is an attack at the ground from the monster's own reach, which the client starts by Poe2ClientReach.GroundInRange. Not one
    // that never walks: whether the client then starts it from anywhere or not at all is not proved, so it is used as before.
    private bool KitGround(int i, MonsterMove m) => Poe2GeometryAttack.StartDistance && m is { FromReach: true, Kind: not MonsterMoveKind.Melee }
        && !(_monsters[i].Kit is { } kit && KitImmobile(i, kit));

    // The nearest it starts such an attack from: main_hand_minimum_attack_distance - 1.
    private int KitMinimum(int i) => Math.Max(0, (_monsters[i].Variety?.MinimumAttackDistance ?? 0) - 1);

    // How long a monster tries to come to a slam's distance before it does something else, and how long it then leaves it (ours: the client
    // gives up only when it finds no path).
    private const double StepSeconds = 1.5, StepPauseSeconds = 3;

    // The bounds one cell narrower where a slam's shape misses the target from the last cell of them (whole cells: it may take one there from one side
    // and not from the other), so that the monster comes that cell on instead of standing there without ever using it.
    private (int Near, int Far)? KitInside(int i, MonsterMove m, (int X, int Y) at, (int X, int Y) foe, double reach) =>
        KitGround(i, m) && KitStarts(i, m, reach) is var (near, far) && far > near && Distance(at, foe) is var d && d > far - 1 && d <= far
        && far - 1 >= TouchCells(i) && !KitReaches(i, m, at, foe, reach) ? (near, far - 1) : null;

    // The cell from which a ready slam starts that does not from here; null: none, or none to be reached.
    private (int X, int Y)? KitStep(int i, MonsterKit kit, KitState k, bool swings, (int X, int Y) at, (int X, int Y) foe, double reach, double now)
    {
        double d = Distance(at, foe), tried = now - k.SteppingSince;
        if (tried is > StepSeconds and <= StepSeconds + StepPauseSeconds) return null;
        foreach (var m in kit.Moves)
        {
            // (One it uses without a cooldown beside a plain swing takes its turn with that: only the one it has rolled.)
            if (m.Generic || m.Basic && swings && m != k.Wants || k.Ready.TryGetValue(m, out double ready) && now < ready) continue;
            if ((KitStepBounds(i, m, reach, d) ?? KitInside(i, m, at, foe, reach)) is not { } from) continue;
            // (Nearer than its shape takes anyone, though the client would start it: with a swing it swings instead of stepping back.)
            if (swings && d < from.Near && d >= KitMinimum(i)) continue;
            if (StepInto(i, at, foe, from, now) is not { } leg) continue;
            if (tried > StepSeconds) k.SteppingSince = now;
            return leg;
        }
        return null;
    }

    /// <summary>Whether a monster walks on into the range of a move that ends before the place it swings from (env
    /// Game_POE2_KIT_WALKS_ON=0: it does not). Read: the client told an action walks until that action's own range test holds. Ours: that the
    /// server's monster picks a move it is too far for, as the monsters' AI is not in the client.</summary>
    public static bool KitWalksOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_KIT_WALKS_ON") != "0";

    private const double CloseCells = 4;        // about what a monster walks between two decisions (ours)

    // The distances a move starts from when the monster, d cells away, has to walk for it; null: it stands right, or no walk brings it there.
    // A ranged monster keeps its distance and waits for the player to come near, and so does a dash that needs room (ours).
    private (int Near, int Far)? KitStepBounds(int i, MonsterMove m, double reach, double d)
    {
        bool ground = KitGround(i, m);
        if (!ground && (!KitWalksOn || m.FromReach || _monsterStates[i].Target is not null || _monsters[i].Kit is { KeepsDistance: true }
            || m.Kind is MonsterMoveKind.Dash or MonsterMoveKind.Summon or MonsterMoveKind.DetonateDead or MonsterMoveKind.Action)) return null;
        if (KitStarts(i, m, reach) is not { } from || d >= from.Near && d <= from.Far || !ground && d < from.Near) return null;
        // (Not where the two bodies keep it farther off than that.)
        return KitWalksOn && from.Far < TouchCells(i) ? null : from;
    }

    // The farthest it is used from. Two bodies can touch at, or a cell or two outside of, the distance an attack at the ground starts from (hand 11 with
    // the bodies 7 and 4): no walk brings it in. The client asks for the distance to the aimed cell alone (GroundInRange), so from there it aims
    // that much short of its target (StartAim). Ours: what the game's own server aims at then is not known.
    private double KitFarthest(int i, MonsterMove m, double reach) =>
        KitMaximum(i, m, reach) is var most && KitWalksOn && (KitGround(i, m) || m is { FromReach: false, Kind: MonsterMoveKind.Area }) ? OrTouching(most, TouchCells(i)) : most;

    private const int TouchesShort = 3;
    private static double OrTouching(double most, int touch) => most < touch + 1 && touch - most <= TouchesShort ? touch + 1 : most;

    // The cell an attack at the ground is aimed at from `at`: the target's, or the last one towards it that is within `most` cells.
    private static (int X, int Y) StartAim((int X, int Y) at, (int X, int Y) target, double most)
    {
        double d = Distance(at, target);
        return !KitWalksOn || d <= most || most <= 0 ? target : (at.X + (int)((target.X - at.X) * most / d), at.Y + (int)((target.Y - at.Y) * most / d));
    }

    // The nearest the bodies let the i-th monster come to its target (Poe2Bodies.Blocks).
    private int TouchCells(int i) => MonsterBody(i).Size + TargetBody(_monsterStates[i].Target).Size;

    // The distance a monster walks to when it stands outside of these bounds: one cell inside of them, as the cells are whole.
    private static double StepRadius(double d, (int Near, int Far) from) => d > from.Far ? Math.Max(from.Near, from.Far - 1) : Math.Min(from.Far, from.Near + 1);

    // The next leg of the i-th monster's way to that distance from its target: to the nearest place round it that is open and that no other
    // monster has or is on its way to, so that a pack does not push itself about; null without one, or without a way there.
    private (int X, int Y)? StepInto(int i, (int X, int Y) at, (int X, int Y) foe, (int Near, int Far) from, double now)
    {
        double radius = StepRadius(Distance(at, foe), from);
        double dx = at.X - foe.X, dy = at.Y - foe.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0) (dx, length) = (1, 1);
        foreach (int degrees in (int[])[0, 30, -30, 60, -60, 90, -90])
        {
            double r = degrees * Math.PI / 180, ux = (dx * Math.Cos(r) - dy * Math.Sin(r)) / length, uy = (dx * Math.Sin(r) + dy * Math.Cos(r)) / length;
            var cell = ((int)Math.Round(foe.X + ux * radius), (int)Math.Round(foe.Y + uy * radius));
            if (cell == at || !PlaceFree(i, cell, now)) continue;
            if (_walkable is not { } walkable) return cell;
            if (!walkable(cell.Item1, cell.Item2) || GridPath.Route(walkable, at, cell, 0) is not { Count: > 1 } route || route[^1] != cell) continue;
            if (ChaseStep(i, walkable, at, cell, 0) is var leg && leg != at) return leg;
        }
        return null;
    }

    // From which whole distances a slam starts: the client's, and of those the ones its shape takes a target ahead from.
    private (int Near, int Far)? KitStarts(int i, MonsterMove m, double reach)
    {
        int near = m.FromReach ? KitMinimum(i) : (int)Math.Ceiling(m.MinCells), far = (int)KitFarthest(i, m, reach);
        if (near > far) return null;
        if (m is not { Kind: MonsterMoveKind.Area, Geometry: { } g, Released: null }) return (near, far);
        int more = MonsterMoreArea(i);
        return Poe2GeometryAttack.StartsFrom(g.WithMoreArea(more), m.CloseRange?.WithMoreArea(more), m.ActorScale,
            KitStrikeAt(i, m, KitNextContact(i, m, (0, 0), (1, 0)), reach), near, far);
    }

    // The farthest the i-th monster starts a move from, its melee reach being `reach`.
    private double KitMaximum(int i, MonsterMove m, double reach) => !m.FromReach ? m.MaxCells
        // (An archer's or a caster's own attack is no swing, but its hand has a distance all the same.)
        : KitGround(i, m) ? Math.Max(0, (_monsters[i].Attack?.Reach ?? (KitWalksOn ? _monsters[i].Variety?.MaximumAttackDistance : null) ?? 1) + m.MaxCells - 1)
        : m.Kind == MonsterMoveKind.Melee || m.MaxCells <= 0 ? reach + m.MaxCells : Math.Max(reach, (_monsters[i].Attack?.Reach ?? 1) + m.MaxCells - 1);

    // Where a move's shape starts when the i-th monster uses it with this clip (Poe2GeometryAttack.StrikeAt).
    private StrikePlace? KitStrikeAt(int i, MonsterMove m, StrikePlace? contactAt, double reach) =>
        m.Geometry is { } g && Poe2GeometryAttack.StrikePoint
            ? Poe2GeometryAttack.StrikeAt(m.Effect, g.WithMoreArea(MonsterMoreArea(i)), m.CloseRange?.WithMoreArea(MonsterMoreArea(i)), m.ActorScale, contactAt,
                MonsterBody(i).Size + Poe2ClientReach.Player.Size, (int)KitMaximum(i, m, reach))
            : null;

    // The contact of the clip the i-th monster's next action will play for a move.
    private StrikePlace? KitNextContact(int i, MonsterMove m, (int X, int Y) at, (int X, int Y) aim) =>
        ClockedSwing(_monsters[i], NextChainPart(i, KeyOfMove(i, m)), at, aim, (int)Math.Round(m.ActionSeconds * 1000), m.Kind == MonsterMoveKind.Melee, UpcomingSequence(MonsterId(i)))
            is { ContactsAt: [var first, ..] } ? first : null;

    // Whether the blow of a kit's melee can be seen to strike who stands before the monster: its clip's sweep goes there
    // (Poe2AnimationClips.StrikesAhead), and the client plays a clip for it at all where the monster has its plain swing instead. The choice is
    // ours: which arm the official server lets a starfish use is not known, and here it always faces its target.
    private bool KitBlowSeen(int i, MonsterMove m, double reach, bool swings)
    {
        if (m.Kind != MonsterMoveKind.Melee || !Poe2AnimationClips.Enabled || _monsters[i].Variety is not { } v || NextChainPart(i, KeyOfMove(i, m)) is not { } key) return true;
        return !(swings && AnimationClips.PlaysNothing(Stanced(i, key), key))
            && AnimationClips.StrikesAhead(Stanced(i, key), key, UpcomingSequence(MonsterId(i)), _monsters[i].Object.Model, (int)Math.Ceiling(KitFarthest(i, m, reach)), m.ActionSeconds, SweepReach(v));
    }

    // Whether a move started now takes what stands at `aim` (a move without a shape of its own, or with the rule off: yes).
    private bool KitReaches(int i, MonsterMove m, (int X, int Y) at, (int X, int Y) aim, double reach)
    {
        if (!Poe2GeometryAttack.StartDistance || m is not { Kind: MonsterMoveKind.Area, Geometry: { } g, Released: null }) return true;
        int more = MonsterMoreArea(i);
        if (Poe2GeometryAttack.StrikePoint && Poe2GeometryAttack.StrikesEach(m.HitEffect ?? m.Effect) && ClockedSwing(_monsters[i], NextChainPart(i, KeyOfMove(i, m)), at, aim,
                (int)Math.Round(m.ActionSeconds * 1000), false, UpcomingSequence(MonsterId(i))) is { ContactsAt: { Count: > 1 } places }
            && places.Any(place => Poe2GeometryAttack.Reaches(g.WithMoreArea(more), m.CloseRange?.WithMoreArea(more), at, aim, aim, m.ActorScale, place))) return true;
        return Poe2GeometryAttack.Reaches(g.WithMoreArea(more), m.CloseRange?.WithMoreArea(more), at, aim, aim, m.ActorScale,
            KitStrikeAt(i, m, KitNextContact(i, m, at, aim), reach));
    }

    // A walkable cell about KiteCells farther from the player, turned up to 60° either way; null when none.
    private (int X, int Y)? KiteCell(int i, (int X, int Y) at, (int X, int Y) player)
    {
        double dx = at.X - player.X, dy = at.Y - player.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0) (dx, dy, length) = (1, 0, 1);
        foreach (int degrees in (int[])[0, 30, -30, 60, -60])
        {
            double r = degrees * Math.PI / 180, ux = (dx * Math.Cos(r) - dy * Math.Sin(r)) / length, uy = (dx * Math.Sin(r) + dy * Math.Cos(r)) / length;
            var cell = ((int)Math.Round(at.X + ux * Poe2MonsterSkills.KiteCells), (int)Math.Round(at.Y + uy * Poe2MonsterSkills.KiteCells));
            if (_walkable is not { } walkable || walkable(cell.Item1, cell.Item2) && ShotLineClear(at, cell)) return cell;
        }
        return null;
    }

    // The unused corpse nearest the target, within maxCells of the monster and near enough for its explosion to reach the target. The radius
    // is the client's (CorpseBlast); that the monster waits for such a corpse is ours: its skill names no distance between the two.
    private int? CorpseNear((int X, int Y) target, (int X, int Y) from, double maxCells, CorpseBlast blast, double now)
    {
        int? best = null;
        double bestD = double.PositiveInfinity;
        for (int j = 0; j < _monsters.Count; j++)
        {
            if (_monsterLife[j] > 0 || _usedCorpses.Contains(j) || _dormant.Length > j && _dormant[j]) continue;
            var c = CorpseCell(j, now);
            double dt = Distance(c, target);
            if (dt > blast.RadiusCells || Distance(c, from) > maxCells || dt >= bestD) continue;
            (best, bestD) = (j, dt);
        }
        return best;
    }

    // The corpses round the aim that explode, each after its own time (CorpseBlast), whatever becomes of the caster. The client draws them
    // by a seeded shuffle when there are more than the skill takes; which it takes is not decoded: the nearest to the aim (ours).
    // The share of a corpse's life comes on top of the skill's hit, in its damage types (ours).
    private int CorpsesExplode(int i, CorpseBlast blast, (int X, int Y) aim, (int Min, int Max) damage, double now, string? effect, ModHelper? helper = null,
        KitImpact? source = null)
    {
        var taken = new List<(double D, int Corpse)>();
        for (int j = 0; j < _monsters.Count; j++)
        {
            if (_monsterLife[j] > 0 || _usedCorpses.Contains(j) || _dormant.Length > j && _dormant[j]) continue;
            double d = Distance(CorpseCell(j, now), aim);
            if (d <= blast.SearchCells) taken.Add((d, j));
        }
        taken.Sort();
        int count = Math.Min(blast.Count, taken.Count);
        for (int k = 0; k < count; k++)
        {
            int j = taken[k].Corpse;
            _usedCorpses.Add(j);
            double life = _monsters[j].Object.Life;
            int share = (int)(life * blast.LifePercent / 100);
            KitCircle(i, source ?? new KitImpact(KitAttack(i, damage).SkillId, null, null, effect), CorpseCell(j, now), blast.RadiusCells, (damage.Min + share, damage.Max + share),
                now + blast.FuseSeconds(life, _monsters[j].LevelStats?.Life ?? 0), needsAlive: false, helper: helper);
        }
        return count;
    }

    /// <summary>Whether a wolf's howl is ordered as recorded (env <c>Game_POE2_HOWL_ORDER</c>, on unless "0": flags 0x408, no target, no begin). Official server, 28 Dec 2026,
    /// 1.0.1: 30 of 30 howls of the Pack Werewolf and the Prowler were ordered with flags 0x880 and a target (24 another, 6 the wolf itself: when, is not known, so not built) and
    /// began by 0x1ca, in the order's frame or up to 2.5 s later (here: in its frame). 0x400, the begin at once, is in none of 27,428 orders of monsters.
    /// In our client (29 Dec) a prowler that had got its skills by 0x1ec began its howl by the old form with the clip it was running in, and never ended it.
    /// Its number and last byte are every order's. Other actions without a blow have 0x880 too (TauntWolf, at itself), 0x1880 or 0x1800; only these two are played here.</summary>
    public static bool HowlsAsRecorded { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HOWL_ORDER") != "0";

    internal const ushort HowlOrderFlags = 0x880;

    private IEnumerable<byte[]> KitUse(int i, MonsterKit kit, KitState k, MonsterMove move, (int X, int Y) at, (int X, int Y) foe,
        (int X, int Y) player, double now, bool along = false)
    {
        var s = _monsterStates[i];
        var sent = new List<byte[]>();
        // (What it was ordered to and walked in for begins now: the order is told already.)
        bool ordered = HoldsOrderTo(s, move);
        sent.AddRange(ComesUp(i, now));
        sent.AddRange(StopsRunning(i, now));
        if (StandsToAct(i, s, now) is { } stop) sent.Add(stop);
        sent.AddRange(ResyncIfDrifted(i, now));
        double slow = MonsterActionSpeed(i, now) * MonsterAttackSpeed(i, move.Spell, move.Effect);
        double seconds = move.ActionSeconds / slow, delay = move.DelaySeconds / slow;
        // The animation clock: the move's clip lands at its contact (its sweep for a melee) and lasts its length; the
        // action's own sequence seeds the clip the client picks.
        bool howls = !ordered && HowlsAsRecorded && s.Walk.ByOrder && move.Effect is "WerewolfPackHowlEAS" or "WerewolfProwlerHowlEAS";
        s.SwingSequence = ordered ? s.Order : howls || TellsAsRecorded(s) ? NextOrderNumber(MonsterId(i)) : NextActionSequence(MonsterId(i));
        bool queueable = false;
        string? clipKey = TakeChainPart(i, KeyOfMove(i, move), now);
        var swing = ClockedSwing(_monsters[i], clipKey, at, move.FromReach ? foe : player, (int)Math.Round(move.ActionSeconds * 1000),
            move.Kind == MonsterMoveKind.Melee, s.SwingSequence, near: true);
        // Whether the client plays a queued hit at that moment of its own (ClientPlaysQueued: a contact event, or the
        // Melee class's sweep).
        if (swing is { } clocked)
            (seconds, delay, queueable) = (clocked.DurationSeconds / slow, Math.Min(clocked.ContactSeconds, clocked.DurationSeconds) / slow,
                ClientPlaysQueued(clocked.Source, move.MeleeAction));
        // Every contact event of the clip (a projectile's volley and a TriggerBeam's part go off on each), else the move's one hit time.
        IReadOnlyList<double> contacts = swing is { } all ? [.. all.ContactsSeconds.Select(c => c / slow)] : [delay];
        IReadOnlyList<StrikePlace?> places = swing?.ContactsAt ?? [];
        (s.SwingFrom, s.Throw, s.Hit) = (at, false, null);
        StartClipMove(i, clipKey, at, move.FromReach ? foe : player, (int)Math.Round(move.ActionSeconds * 1000),
            s.SwingSequence, slow, now, ownWay: move.CarriesItself);
        // The client's action lasts its clip even when the clip times no hit (Monster.ot's
        // action_attack_or_cast_time_uses_animation_length; a walk before its end is not walked: Bosses.cs StartMove).
        s.FreeAt = s.NextDecision = now + Math.Max(seconds, ClipSecondsOf(i, clipKey, move.ActionSeconds, s.SwingSequence) / slow);
        ChainEnds(i, s.FreeAt);
        // A channel loops on the client until the server ends it, then plays its end clip (Bosses.cs StartMove).
        if (MonsterChannelEnds && move.Channels)
        {
            EndsChannel(i, s.SwingSequence, now, s.FreeAt);
            s.FreeAt = s.NextDecision = s.FreeAt + ClipSecondsOf(i, "ChannelEnd", move.ActionSeconds, s.SwingSequence) / slow;
        }
        // The cooldown runs from the move's start. A move whose action outlasts its cooldown would be ready again the
        // moment the monster is free, and a ready cooldown move is picked before anything else: the Hungering Stalker
        // (TauntStalker: cooldown 3 s, clip 3.1 s) taunted without end and never swung (live 2026-12-09). For such a move
        // the cooldown runs from the action's end (ours: the monsters' AI files are not in the client).
        if (move.CooldownSeconds > 0)
        {
            double ready = k.Ready[move] = (s.FreeAt - now >= move.CooldownSeconds ? s.FreeAt : now) + move.CooldownSeconds * ConcentrationCooldown(i, now);
            if (SharedCooldowns && move.CooldownGroup > 0)
                foreach (var other in kit.Moves.Where(m => m != move && m.CooldownSeconds > 0 && m.CooldownGroup == move.CooldownGroup))
                    k.Ready[other] = Math.Max(k.Ready.GetValueOrDefault(other), ready);
        }
        PauseAfterCharge(move, k, now);
        var aim = move.FromReach ? foe : player;
        // Its clip may carry it: what it does then starts from where it is by that time (InstanceSessionPoe2.MonsterClipMoves.cs).
        ushort sequence = s.SwingSequence;
        s.Sweep = null;
        bool charges = TableChargeOf(i, move) is not null && at != player && StartTableCharge(i, move.Charge, false, at, player, sequence, slow, now);
        if (charges)
        {
            // Its hit falls where it runs into her, once, in the row's reach; busy until its end has played.
            var (strikes, by) = ((move.Damage.Min, Math.Max(move.Damage.Min, move.Damage.Max)), ImpactOf(move));
            int reach = s.ClipMove!.Reach;
            s.ClipMove.NamesNobody = along;
            if (!along) TakesAlong(i, move, at, player, now);
            s.ClipMove.Meets = (cell, t) => KitCircle(i, by, cell, reach, strikes, t, needsAlive: true);
        }
        var air = move.Kind == MonsterMoveKind.Dash && !charges ? AirOf(i, move, slow, sequence) : null;
        bool moves = MonsterClipMoves(i, clipKey, move.ActionSeconds, at, aim, sequence, _ => slow, now, air);
        (int X, int Y) From(double t) => ActionCell(i, at, sequence, t);
        // A shot, a shell or an area whose clip takes the aim along (InstanceSessionPoe2.MonsterAim.cs); null: it aims where its target stood.
        var follow = s.Barred is null && move is { Kind: MonsterMoveKind.Projectile or MonsterMoveKind.Mortar } or { Kind: MonsterMoveKind.Area, RoundItself: false }
            ? FollowMonsterAim(i, clipKey, move.ActionSeconds, slow, at, aim, move.FromReach ? s.Target : null, sequence, [.. contacts.Append(delay).Select(c => now + c)], now, ordered) : null;
        (int X, int Y) Aimed((int X, int Y) began) => follow?.Cell ?? began;
        uint? target = charges ? along ? null : PlayerId : move.Kind == MonsterMoveKind.Melee ? s.Barred?.Id ?? s.Target ?? PlayerId
            : follow is null ? null : (move.FromReach ? s.Target : null) ?? PlayerId;
        var damage = (move.Damage.Min, Math.Max(move.Damage.Min, move.Damage.Max));
        var impact = ImpactOf(move);
        Poe2Monsters.Attack Blow(double share, double range = 1) => KitAttack(i, ShareOf(damage, share), range, move.HitEffect) with { SkillId = move.SkillId, HitProfile = move.Hit };
        switch (move.Kind)
        {
            case MonsterMoveKind.Melee:
            {
                var swingTarget = s.Target;
                double reach = MonsterReach(i, swingTarget) + move.MaxCells;
                // Queued (MonsterHitSync), the hit is decided and sent two frames before the clip's contact (or its sweep
                // reaching the player), its damage at that moment (MeleeHitOnPlayer).
                bool queued = s.Barred is null && QueuesHit(i, queueable, swingTarget);
                double lead = queued ? QueuedHitLeadSeconds : 0;
                IEnumerable<byte[]> Strike(double t, double strike, double share)
                {
                    if (!MonsterAlive(i) || IsMonsterFrozen(i, t) || IsTimeStopped(i, t) || _playerLife <= 0) return [];
                    IEnumerable<byte[]> crystals = _standing.Count == 0 ? [] : SwingReachesCrystals(i, Blow(share), at, aim, t);
                    if (_shieldWall.Count > 0) crystals = [.. crystals, .. SwingReachesWall(i, Blow(share), at, aim, t)];
                    if (swingTarget is uint minion) return crystals.Concat(MonsterHitMinion(i, Blow(share) with { Sequence = sequence }, minion, t));
                    var p = Walk.Cell(t);
                    var from = StrikesFrom(i, p, strike);
                    return crystals.Concat(Distance(from, p) <= reach + DodgeSlack
                        // The monster named: a kit melee is an attack, so the player's evasion and block apply to it
                        // (AvoidHit) and its hit types and ailments are the monster's, as the plain swing's.
                        ? Told(MeleeHitOnPlayer(i, from, p, DamagePlayer(Weakened(i, Blow(share), t) with { Sequence = sequence }, t, i, strikeAt: strike), queued, strike), from, t, true).Concat(StrikeBack(i, t))
                        : Told([], from, t, false));
                }
                IEnumerable<byte[]> Told(IEnumerable<byte[]> sent, (int X, int Y) from, double t, bool inside)
                {
                    TraceBlow(i, move.HitEffect ?? move.Effect, sequence, new("melee", "reach", from, reach + DodgeSlack), t, inside);
                    return sent;
                }
                // A swept one strikes when one of its sweeps comes to where its target is then (SweptSwing).
                if (SweepOf(swing, clipKey, at, aim, (int)Math.Round(move.ActionSeconds * 1000), s.SwingSequence,
                        // (A triggered part's damage has no set of this skill's.)
                        swing is not null && (move.HitEffect ?? move.Effect) == move.Effect ? AnimationClips.StrikeShares(move.Effect, swing.SweepSets) : null, move.DefersSwing) is { } sweep)
                {
                    s.Sweep = sweep;
                    FollowSwing(i, sweep, slow, at, aim, swingTarget, now);
                    ScheduleSweep(i, sweep with { Rate = slow }, now, lead, (swingTarget is null ? reach : MonsterReach(i)) + DodgeSlack,
                        (when, run) => Schedule(when, run),
                        t => !MonsterAlive(i) ? null : swingTarget is not uint struck ? Walk.Cell(t)
                            : FindMinion(struck) is { } victim ? MinionCell(victim, t) : null, Strike,
                        missed: t => { if (swingTarget is null) Told([], at, t, false); });
                }
                else Schedule(now + Math.Max(0, delay - lead), t => Strike(t, now + delay, 1));
                break;
            }
            case MonsterMoveKind.Projectile:
                if (move.Shot is { } shot)
                {
                    var aimAt = player;
                    ushort shotSequence = s.SwingSequence;
                    int fired = 0;
                    var ups = swing?.ContactsUp ?? [];
                    foreach (var (contact, place, up) in contacts.Select((c, n) => (c, n < places.Count ? places[n] : null, n < ups.Count ? ups[n] : null))) Schedule(now + contact, t =>
                    {
                        if (!MonsterAlive(i)) return [];
                        var from = From(t);
                        var on = StillAhead(at, Aimed(aimAt), from);
                        // An empty action's projectile is an action of its own at each contact, which the hits name (as Beira's ice spears):
                        // its clones count from the first and it shares nothing with the other contacts.
                        byte[][] shown = [];
                        ushort named = shotSequence;
                        if (move.TriggeredSkillId is uint part)
                        {
                            named = NextActionSequence(MonsterId(i));
                            shown = [InstanceSkillsPoe2.TriggeredAction(MonsterId(i), part, named, on.X, on.Y, TriggeredPartFlags,
                                height: up is { } high ? InstanceSkillsPoe2.ProjectileHeight(high * (move.TriggeredScales ? 1 : move.ActorScale)) : null)];
                        }
                        bool own = move.TriggeredSkillId is not null;
                        // The client's volley at each contact: its count, fan, range, steps and touch (Poe2MonsterVolley).
                        if (LaunchVolley(i, Blow(1, move.MaxCells) with { Projectile = shot, ColdDot = move.ColdDot }, from, on, t, named,
                            dot: move.Dot, contacts: own ? 1 : contacts.Count, fired: own ? 0 : fired, contactAt: place) is int released)
                        {
                            fired += released;
                            return shown;
                        }
                        double dx = on.X - from.X, dy = on.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
                        if (length == 0) (dx, dy, length) = (0, 1, 1);
                        _monsterShots.Add(new MonsterShot
                        {
                            Monster = i, Attack = Blow(1, move.MaxCells) with { Projectile = shot, ColdDot = move.ColdDot },
                            X = from.X, Y = from.Y, Ux = dx / length, Uy = dy / length, Length = move.MaxCells + ShotOvershootCells, Release = t,
                            Sequence = named, Dot = move.Dot,
                        });
                        return shown;
                    });
                }
                break;
            case MonsterMoveKind.Area:
                // A slam lands where its target stood in its reach; a ranged area at the player.
                aim = move.RoundItself ? at : move.FromReach ? foe : player;
                if (move.Released is { } released)
                {
                    // A delayed blast: released at the cast's contact (the effect placed at the target), its hit at the
                    // effect's own contact, whatever the caster's clip does meanwhile.
                    var blastAt = aim;
                    if (follow is not null)
                    {
                        Schedule(now + delay, t =>
                        {
                            if (!MonsterAlive(i)) return [];
                            KitCircle(i, impact, Aimed(blastAt), move.RadiusCells, damage, t + move.LandsAfterSeconds, needsAlive: true);
                            return ReleasedEffectObjects ? [ReleasedEffectObject(released, Aimed(blastAt), t)] : [];
                        });
                        break;
                    }
                    if (ReleasedEffectObjects)
                        Schedule(now + delay, t => MonsterAlive(i) ? [ReleasedEffectObject(released, blastAt, t)] : []);
                    KitCircle(i, impact, aim, move.RadiusCells, damage, now + delay + move.LandsAfterSeconds, needsAlive: true);
                }
                // A geometry skill: the client's shape from the caster towards its target (Poe2GeometryAttack).
                // An explosion that ends its caster is out at its contact: its first step comes 33 ms later, a volatile's clip ends after 20.
                else if ((moves || move.EndsIt || follow is not null) && move.Geometry is { } carried)
                {
                    // Its shape starts at the clip's contact as one that stands does, from the cell the monster has come to; each contact
                    // is a blow where the skill strikes at each.
                    bool each = swing is { Source: "contact" } && contacts.Count > 1 && Poe2GeometryAttack.StrikesEach(move.HitEffect ?? move.Effect);
                    var strikeAt = each ? BlowAt(move.Effect, places, 0) : KitStrikeAt(i, move, places.Count > 0 ? places[0] : null, MonsterReach(i, s.Target));
                    var goesOn = each ? StillActs(i, now) : null;
                    for (int n = 0; n < (each ? contacts.Count : 1); n++)
                    {
                        var (strikes, still) = n == 0 ? (strikeAt, null) : (BlowAt(move.Effect, places, n), goesOn);
                        Schedule(now + (n == 0 ? delay : contacts[n]), t =>
                        {
                            if (move.EndsIt && !MonsterAlive(i) || still?.Invoke(t) == false) return [];
                            KitGeometry(i, impact, carried, move.ActorScale, From(t), StillAhead(at, Aimed(aim), From(t)), damage, t, needsAlive: !move.EndsIt, slow,
                                strikes, move.CloseRange);
                            return [];
                        });
                    }
                }
                else if ((moves || follow is not null) && move.FromReach)
                    Schedule(now + delay, t =>
                    {
                        // Ours, as it is for one that stands: a slam lands where its target stood, within its reach.
                        var from = From(t);
                        var on = StillAhead(at, Aimed(aim), from);
                        KitCircle(i, impact, BossToward(from, on, Math.Min(Distance(from, on), MonsterReach(i, s.Target))), move.RadiusCells, damage, t, needsAlive: true);
                        return [];
                    });
                else if (move.Geometry is { } geometry)
                {
                    var strikeAt = KitStrikeAt(i, move, places.Count > 0 ? places[0] : null, MonsterReach(i, s.Target));
                    bool each = swing is { Source: "contact" } && contacts.Count > 1 && Poe2GeometryAttack.StrikesEach(move.HitEffect ?? move.Effect);
                    if (each) strikeAt = BlowAt(move.Effect, places, 0);
                    KitGeometry(i, impact, geometry, move.ActorScale, at, aim, damage, now + delay, needsAlive: true, slow, strikeAt, move.CloseRange);
                    if (each)
                    {
                        var goesOn = StillActs(i, now);
                        for (int n = 1; n < contacts.Count; n++)
                            KitGeometry(i, impact, geometry, move.ActorScale, at, aim, damage, now + contacts[n], needsAlive: true, slow,
                                BlowAt(move.Effect, places, n), move.CloseRange, goesOn);
                    }
                }
                else if (follow is not null)
                    Schedule(now + delay, t =>
                    {
                        KitCircle(i, impact, Aimed(aim), move.RadiusCells, damage, t, needsAlive: true);
                        return [];
                    });
                else KitCircle(i, impact, aim, move.RadiusCells, damage, now + delay, needsAlive: true);
                break;
            case MonsterMoveKind.Mortar:
            {
                // The client draws the shell itself from the 0x1c8 (MonsterMortar 0x141beb230, its projectile the
                // MonsterMortar row named by skill_behaviour_variation); its landing hit names the action's detached clone.
                // With the client's flight (Poe2MonsterVolley): each shell of the volley flies from the release to its fan
                // point at the projectile's speed and its area strikes there when it lands, naming its own clone.
                if (Poe2MonsterVolley.Enabled && move.Shot?.Volley is { } thrown)
                {
                    var volley = VolleyOf(i, thrown);
                    int shells = 0;
                    foreach (var (contact, place) in contacts.Select((c, n) => (c, n < places.Count ? places[n] : null)))
                    {
                        if (follow is not null)
                        {
                            Schedule(now + contact, t =>
                            {
                                if (!MonsterAlive(i)) return [];
                                var thrownNow = volley.Fly(at, Aimed(player), contacts.Count, shells, ActorScaled(i, place), ShotOpen());
                                shells += thrownNow.Count;
                                VolleyReleased(sequence, thrownNow);
                                foreach (var f in thrownNow)
                                    KitCircle(i, impact, f.End, move.RadiusCells, damage, t + f.Seconds, needsAlive: false, projectileSequence: sequence, clone: f.CloneIndex);
                                return [];
                            });
                            continue;
                        }
                        // (No mortar's clip moves its monster.)
                        var flights = volley.Fly(at, player, contacts.Count, shells, ActorScaled(i, place), ShotOpen());
                        shells += flights.Count;
                        VolleyReleased(s.SwingSequence, flights);
                        foreach (var f in flights)
                            KitCircle(i, impact, f.End, move.RadiusCells, damage, now + contact + f.Seconds, needsAlive: false,
                                projectileSequence: s.SwingSequence, clone: f.CloneIndex);
                    }
                    break;
                }
                double speed = move.Shot?.CellsPerSecond ?? Poe2MonsterSkills.MortarCellsPerSecond;
                KitCircle(i, impact, player, move.RadiusCells, damage, now + delay + Distance(at, player) / Math.Max(1, speed), needsAlive: false,
                    projectileSequence: s.SwingSequence);
                break;
            }
            case MonsterMoveKind.DetonateDead:
                if (move.Corpses is { } blast && CorpseNear(player, at, move.MaxCells, blast, now) is int corpse)
                {
                    var middle = aim = CorpseCell(corpse, now);
                    Schedule(now + delay, t =>
                    {
                        if (MonsterAlive(i)) CorpsesExplode(i, blast, middle, damage, t, move.HitEffect, source: impact);
                        return [];
                    });
                }
                break;
            case MonsterMoveKind.Dash when charges: break;
            case MonsterMoveKind.Dash:
            {
                // A long melee reach can leave a charge outside its own impact circle. The original stand-off stays for geometric slams and
                // moves without a hit.
                double stopDistance = Math.Max(1, MonsterReach(i) - 1);
                if (damage.Item2 > 0 && move.Geometry is null) stopDistance = Math.Min(stopDistance, Math.Max(2, move.RadiusCells));
                var landing = BossToward(player, at, stopDistance);
                if (MonsterLands(i) is { } lands) landing = Poe2MoveEnd.Of(at, landing, lands, MonsterCrosses(i, leap: true) ?? lands);
                aim = landing;
                // In the air from its clip's leave_ground to its hit_ground; a clip with a way of its own and neither goes that way only.
                if (air is { } flight)
                {
                    (s.MovesIn, delay) = (sequence, Math.Max(delay, flight.Land));
                    ScheduleAction(now + flight.Leave, t => { if (MonsterAlive(i) && s.MovesIn == sequence) s.Walk.Glide(landing, t, now + flight.Land); });
                }
                else if (!moves) ScheduleAction(now + delay, t => { if (MonsterAlive(i)) _monsterStates[i].Walk.Place(landing, t); });
                // The leap's slam: a geometry part from where it lands (the caster's cell then), facing the player.
                if (moves && air is null)
                {
                    if (damage.Item2 > 0) Schedule(now + delay, t =>
                    {
                        var from = From(t);
                        if (move.Geometry is { } struck) KitGeometry(i, impact, struck, move.ActorScale, from, StillAhead(at, player, from), damage, t, needsAlive: true, slow);
                        else KitCircle(i, impact, from, Math.Max(move.RadiusCells, 2), damage, t, needsAlive: true);
                        return [];
                    });
                }
                else if (damage.Item2 > 0 && move.Geometry is { } slam)
                    KitGeometry(i, impact, slam, move.ActorScale, landing, player, damage, now + delay, needsAlive: true, slow);
                else if (damage.Item2 > 0) KitCircle(i, impact, landing, Math.Max(move.RadiusCells, 2), damage, now + delay, needsAlive: true);
                if (move.Landing is { Geometry: { } landed } slams)
                    KitGeometry(i, ImpactOf(slams), landed, slams.ActorScale, landing, player, slams.Damage, now + delay, needsAlive: true, slow,
                        places.Count > 0 ? places[0] : null);
                break;
            }
            case MonsterMoveKind.Curse:
                KitCurse(i, move, player, now + delay);
                if (move.Curse is { Aura: true }) k.Ready[move] = double.PositiveInfinity;   // it is on for as long as the monster lives
                break;
            case MonsterMoveKind.Teleport:
            {
                var to = KitTeleport(i, move, at, player) ?? at;
                aim = to;
                Schedule(now + delay, t =>
                {
                    if (!MonsterAlive(i)) return [];
                    _monsterStates[i].Walk.Place(to, t);
                    return [InstanceMovementPoe2.Teleport(MonsterId(i), to.X, to.Y)];
                });
                break;
            }
            case MonsterMoveKind.Summon:
            {
                var pool = DormantOf(move.SummonVariety).OrderBy(j => Distance(MonsterCell(j, 0), at)).Take(Math.Max(1, move.SummonCount)).ToList();
                var around = player;
                Schedule(now + delay, t =>
                {
                    if (!MonsterAlive(i)) return [];
                    var woken = new List<byte[]>();
                    for (int n = 0; n < pool.Count; n++)
                    {
                        double angle = n * 2 * Math.PI / pool.Count;
                        var cell = ((int)Math.Round(around.X + Math.Cos(angle) * 4), (int)Math.Round(around.Y + Math.Sin(angle) * 4));
                        if (_walkable is { } w && !w(cell.Item1, cell.Item2)) cell = around;
                        if (!_dormant[pool[n]]) continue;
                        _summoned.Add(pool[n]);
                        woken.AddRange(WakeDormant(pool[n], StandingCell(pool[n], cell, t), t));
                    }
                    return woken;
                });
                break;
            }
        }
        // What it heals (MonsterRecovery): a cast at the ally that needs it most, a shot where it lands.
        if (MonsterHeals.Of(move.Effect) is { } heal)
        {
            double flight = move.Shot is { } thrown ? Distance(at, aim) / Math.Max(1, thrown.CellsPerSecond) : 0;
            if (move.Shot is null) aim = HurtAlly(i, move.MaxCells, now) ?? at;
            var place = ((double)aim.X, (double)aim.Y);
            Schedule(now + delay + flight, t => flight > 0 || MonsterAlive(i) ? HealMonsters(i, heal, place, t) : []);
        }
        // The objects the server creates for it (FungalCascade's mushrooms, the vine pod).
        if (move.Spawns is { } spawns && KitSpawnedObjects) KitSpawns(i, spawns, at, player, contacts, now);
        // Its ground at the target (wave 81's grounds; only with Game_POE2_GROUND_EFFECTS=1).
        if (move.Ground is { } ground && GroundEffectsEnabled)
        {
            var hit = move.Damage.Max > 0 ? damage : _monsters[i].Attack is { } a ? (a.MinimumDamage, a.MaximumDamage) : (1, 1);
            if (BossGroundSpec(ground.AsBossSkill(), aim, hit, $"kit:{i}:{ground.Id}") is { } spec)
                Schedule(now + delay, t => MonsterAlive(i) ? AddGround(spec, t) : []);
        }
        if (HiddenApproach && move.Effect == Submerge)
        {
            // (Its time is its clip's, action_attack_or_cast_time_uses_animation_length: recorded, the order to the Reap came as that ended.)
            if (ClipSecondsOf(i, clipKey, 0, s.SwingSequence) is > 0 and var clip) s.FreeAt = s.NextDecision = now + clip / slow;
            var acts = StillActs(i, now);
            Schedule(now + SubmergedSeconds / slow, t => acts(t) ? Hide(i, t) : []);
        }
        if (move.EndsIt) Schedule(now + (move.EndsAtHit ? delay : seconds * (move.EndsAtShare ?? 1)), t => MonsterEnds(i, t));
        TurnsTo(i, aim.X - at.X, aim.Y - at.Y);
        if (move.Kind == MonsterMoveKind.Melee) sent.AddRange(LosesRocks(i));
        if (howls)
        {
            sent.AddRange(ToldAsRecorded(i, at, foe, move.SkillId, s.Target ?? PlayerId, s.SwingSequence, HowlOrderFlags));
            return sent;
        }
        if (!ordered && TellsAsRecorded(s))
        {
            bool self = AtItself(move.Effect);
            if (self || target is not null || charges || !BendsWhenNamed(i, clipKey, move.ActionSeconds, sequence))
            {
                uint? named = self ? MonsterId(i) : charges && along ? null : target ?? (move.FromReach ? s.Target : null) ?? PlayerId;
                sent.AddRange(ToldAsRecorded(i, at, self ? at : aim, move.SkillId, named, sequence));
                return sent;
            }
        }
        sent.Add(ordered ? OrderBegins(MonsterId(i), now - s.OrderAt < HalfAFrame)
            : InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, aim.X, aim.Y, move.SkillId, MonsterActionFlags, target, s.SwingSequence));
        return sent;
    }

    // The everyday swing it has just started is its last: its explosion, when it has one, is out at the swing's contact in place of the blow. Neither
    // comes when the swing is broken off (StillActs).
    private void EndsBySwing(int i, MonsterMove swing, (int X, int Y) at, (int X, int Y) foe, double now)
    {
        var s = _monsterStates[i];
        var acts = StillActs(i, now);
        if (swing.Bursts is { Geometry: { } geometry } burst && s.Hit is double contact)
        {
            (s.Hit, s.Sweep, s.Follower, s.HitQueued) = (null, null, null, false);
            Schedule(contact, t =>
            {
                if (acts(t)) KitGeometry(i, ImpactOf(burst) with { Effect = burst.HitEffect ?? burst.Effect }, geometry, burst.ActorScale, at, foe, (burst.Damage.Min, Math.Max(burst.Damage.Min, burst.Damage.Max)), t, needsAlive: false, 1);
                return [];
            });
        }
        Schedule(now + (s.FreeAt - now) * (swing.EndsAtShare ?? 1), t => acts(t) ? MonsterEnds(i, t) : []);
    }

    // It dies of its own move: no kill of the player's, so no experience, no drops and nothing that follows a kill (ours: the client does not say).
    private List<byte[]> MonsterEnds(int i, double now)
    {
        if (!MonsterAlive(i)) return [];
        _monsterLife[i] = 0;
        _monsterStates[i].Walk.Stop(now);
        _usedCorpses.Add(i);
        if (_mirages.ContainsKey(i)) return [.. MirageGoes(i, now)];
        return [InstanceCombatPoe2.StatsUpdate(MonsterId(i), [(InstanceCombatPoe2.HideMiniLifeBar, 1)]), InstanceCombatPoe2.LifeUpdate(MonsterId(i), 0),
            .. MapObjectiveKill(i)];
    }

    /// <summary>Whether a kit move's SpawnObject part creates its objects (default <see cref="Act1BossScripts.SpawnedObjects"/>,
    /// env <c>Game_POE2_SPAWNED_OBJECTS=0</c> turns it off with the bosses').</summary>
    public bool KitSpawnedObjects { get; set; } = Act1BossScripts.SpawnedObjects;

    /// <summary>
    /// A move's server-spawned objects (PORTING-POE2.md, "Spawned objects of the regular monsters"). A GeometryTrigger:
    /// the waves from the clip's contact events by the row's mode (<see cref="GeometryTriggerData.WaveSeconds"/>), each at
    /// the points <see cref="GeometryTriggerRun"/> places (the caster's facing towards its target, as it turns to cast),
    /// those without a straight walkable way from the origin skipped unless the row skips the reachability test (+0x92). A TriggerBeam: one
    /// object per contact event at the beam's end, the action's target location (the part's placement 4). Each object is
    /// one of the SpawnObject row's types, turned by its orientation, and removed when its default clip ends (ours: the
    /// types' later clips and states are the server AI's). The monster must be alive at the first contact (the action
    /// reaches it); a mode-2 trigger's later waves come from its detached clone and go on.
    /// </summary>
    private void KitSpawns(int i, MonsterSpawns spawns, (int X, int Y) at, (int X, int Y) target, IReadOnlyList<double> contacts, double now)
    {
        if (contacts.Count == 0) return;
        var schedule = new List<(double At, (int X, int Y) Cell)>();
        if (spawns.Trigger is { } trigger)
        {
            var run = new GeometryTriggerRun(trigger, at, target, (target.X - at.X, target.Y - at.Y), _random);
            for (int w = 0; w < trigger.Waves; w++)
            {
                int contact = trigger.WaveContact(w);
                if (contact >= contacts.Count) break;
                double t = contacts[contact] + trigger.WaveSeconds(w) + trigger.DelayMs / 1000.0;
                foreach (var p in run.Wave(w, q => StraightWay(run.Origin, q))) schedule.Add((t, p));
            }
        }
        else if (spawns.Beam is not null)
            foreach (double c in contacts) schedule.Add((c, target));
        if (schedule.Count == 0) return;
        // (Asked at that contact itself: no object need be due then. Scheduled first, it runs before one that is.)
        bool started = false;
        ScheduleAction(now + contacts[0], _ => started = MonsterAlive(i));
        foreach (var (offset, cell) in schedule.OrderBy(x => x.At))
        {
            var point = cell;
            Schedule(now + offset, t => started && KitSpawnedObject(spawns.Spawn, point, t) is { } create ? [create] : []);
        }
    }

    // One of a SpawnObject row's types at a cell (0x2f7), removed (0x2fa) when its default clip ends; null for a type the
    // server cannot write or whose clip length is not known (it would never be removed).
    private byte[]? KitSpawnedObject(SpawnObjectData spawn, (int X, int Y) at, double now)
    {
        var o = spawn.Objects[spawn.Objects.Length == 1 ? 0 : _random.Next(spawn.Objects.Length)];
        if (o.Components is not { } components || !ServerObjectPoe2.CanSerialize(components) || o.ClipMs is not int length)
            return null;
        // Orientation 7: a random turn in [0, 2π) (0x141afb1d9); the other orientations are not built (0).
        float rotation = spawn.Orientation == 7 ? (float)(_random.NextDouble() * Math.Tau) : 0;
        var obj = new ServerObjectPoe2(o.Type, at.X, at.Y, components, Rotation: rotation, SharedStates: o.SharedStates)
        {
            SharedTimers = o.SharedTimers,
        };
        return SpawnObject(o.Type, obj.Blob(), now, length / 1000.0).Create;
    }

    /// <summary>Whether a released effect (a delayed blast) is shown as its own object, as the real server places it (env
    /// <c>Game_POE2_RELEASED_EFFECT_OBJECTS=0</c> turns the object off; the hit keeps its timing either way).</summary>
    public bool ReleasedEffectObjects { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RELEASED_EFFECT_OBJECTS") != "0";

    /// <summary>The type a released effect is created as: PermanentServerEffect.ot (Positioned, BaseEvents, Animated), so
    /// it plays its .ao's default clip until the server removes it. (ServerEffect.ot adds LimitedLifespan, whose data is
    /// not decoded.)</summary>
    public const string ReleasedEffectType = "Metadata/Effects/PermanentServerEffect";

    // The released effect's object at the target, removed when its clip ends (S→C 0x2f7, then 0x2fa).
    private byte[] ReleasedEffectObject(Poe2MonsterSkills.ReleasedData r, (int X, int Y) at, double now) => ShowEffect(r.Ao, at, now, r.LengthMs / 1000.0);

    internal byte[] ShowEffect(string ao, (int X, int Y) at, double now, double seconds, float scale = 1) =>
        SpawnObject(ReleasedEffectType, new ServerObjectPoe2(ReleasedEffectType, at.X, at.Y, ["Positioned", "BaseEvents", "Animated"], Model: ao)
            { Pose = scale == 1 ? null : new(System.Numerics.Quaternion.Identity, scale, false) }.Blob(), now, seconds).Create;

    // Where a teleport goes: a cell the client starts it to (StartLineClear), null without one.
    private (int X, int Y)? KitTeleport(int i, MonsterMove m, (int X, int Y) at, (int X, int Y) player) =>
        KiteCellAt(player, at, Poe2MonsterSkills.TeleportToCells + m.TeleportExtraCells, m.NeedsNoLine ? null : to => StartLineClear(i, at, to, TargetBody(null), named: false));

    // A walkable cell `cells` from the player, on the monster's side (turned up to 90° to find one).
    private (int X, int Y)? KiteCellAt((int X, int Y) player, (int X, int Y) at, double cells, Func<(int X, int Y), bool>? open = null)
    {
        double dx = at.X - player.X, dy = at.Y - player.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0) (dx, dy, length) = (1, 0, 1);
        foreach (int degrees in (int[])[0, 30, -30, 60, -60, 90, -90])
        {
            double r = degrees * Math.PI / 180, ux = (dx * Math.Cos(r) - dy * Math.Sin(r)) / length, uy = (dx * Math.Sin(r) + dy * Math.Cos(r)) / length;
            var cell = ((int)Math.Round(player.X + ux * cells), (int)Math.Round(player.Y + uy * cells));
            if ((_walkable is not { } walkable || walkable(cell.Item1, cell.Item2)) && open?.Invoke(cell) != false) return cell;
        }
        return null;
    }

    // A move's damage as an attack record (the shots and Weakened take one).
    private Poe2Monsters.Attack KitAttack(int i, (int Min, int Max) damage, double reach = 1, string? effect = null) =>
        (_monsters[i].Attack ?? _monsters[i].Ranged ?? new Poe2Monsters.Attack(1, 1, 1000, 1, 0, 0)) with
        {
            MinimumDamage = Math.Max(1, damage.Min), MaximumDamage = Math.Max(Math.Max(1, damage.Min), damage.Max), Reach = (int)Math.Ceiling(reach), Effect = effect,
        };

    // What a blow comes from: the skill the action names, its hit types, its projectile, and the skill whose damage it is (MonsterMove.HitEffect).
    private readonly record struct KitImpact(uint SkillId, Poe2HitTypes.Hit? Profile, Poe2Monsters.ShotProjectile? Shot, string? Effect);

    private static KitImpact ImpactOf(MonsterMove move) => new(move.SkillId, move.Hit, move.Shot, move.HitEffect);

    private IEnumerable<byte[]> KitImpactDamage(int i, (int Min, int Max) damage, KitImpact source, double now)
    {
        var attack = KitAttack(i, damage, effect: source.Effect) with
        {
            SkillId = source.SkillId, HitProfile = source.Profile, Projectile = source.Shot, AreaImpact = true
        };
        return DamagePlayer(Weakened(i, attack, now), now, i, avoidable: false);
    }

    // An area's hit at time `at`: the player within the radius (and the slack) of the centre takes the damage, with the
    // action hit from the monster (0x1cd); dropped when the monster died first, unless the area is already on its way.
    // A projectile's landing (a mortar shell) names the action that fired it (`projectileSequence`, MonsterProjectileHit).
    private void KitCircle(int i, KitImpact source, (int X, int Y) centre, double radius, (int Min, int Max) damage, double at, bool needsAlive,
        ushort? projectileSequence = null, byte clone = InstanceSkillsPoe2.FirstDetachedClone, ModHelper? helper = null)
    {
        if (damage.Max <= 0) return;
        if (MonsterMoreArea(i) is not 0 and var more) radius *= (100 + Poe2SkillRecordStats.RadiusOfArea(more)) / 100.0;
        string? effect = source.Effect;
        ushort? action = projectileSequence ?? (needsAlive ? _monsterStates[i].SwingSequence : null);
        Schedule(at, t =>
        {
            if (needsAlive && !MonsterAlive(i) || helper is { Gone: true } || _playerLife <= 0) return [];
            var p = Walk.Cell(t);
            var shape = new BlowShape("circle", "circle", centre, radius + AreaToPlayer);
            if (Distance(p, centre) > radius + AreaToPlayer)
            {
                TraceBlow(i, effect, action, shape, t, inside: false);
                return [];
            }
            var from = MonsterCell(i, t);
            byte angle = InstanceSkillsPoe2.HitAngle(p.X - from.X, p.Y - from.Y);
            var sent = HitOnPlayer(projectileSequence is ushort sequence
                    ? MonsterProjectileHit(i, sequence, angle, clone)
                    : InstanceSkillsPoe2.ActionHit(helper?.Id ?? MonsterId(i), PlayerId, MonsterShotHitFlags, angle, sequence: null),
                KitImpactDamage(i, damage, source, t));
            TraceBlow(i, effect, action, shape, t, inside: true);
            return sent.Concat(RetaliateToAnyHit(i, t));
        });
    }

    /// <summary>
    /// A geometry skill's hit (PORTING-POE2.md, "GeometryAttack and GeometrySpell: the record and the shape"): placed at
    /// its contact as the client's Geometry action places it (<see cref="Poe2GeometryAttack.Place"/>, the caster facing
    /// its target), the player taken once, at the first of the action's collections (<see cref="Poe2GeometryAttack.Steps"/>:
    /// the contact, or each step of the expansion) whose shape holds the player's cell with the player's targeting size
    /// (Character.ot's object_targeting_size 3, <see cref="Poe2ClientReach.Player"/>). With <paramref name="needsAlive"/>
    /// the monster must live at the contact (the action reaches it); its expansion goes on after.
    /// <paramref name="contactAt"/> is where the clip's contact event is (<see cref="Poe2GeometryAttack.StrikePoint"/>): a
    /// shape of origin 3 starts there. <paramref name="closeRange"/> (<see cref="MonsterMove.CloseRange"/>) covers the way to it.
    /// </summary>
    // Whether the action the i-th monster starts now still runs at a later blow of it: not after another one, a stun since, nor while frozen.
    internal Func<double, bool> StillActs(int i, double start)
    {
        ushort sequence = _monsterStates[i].SwingSequence;
        int cuts = _bosses.GetValueOrDefault(i)?.Cuts ?? 0;
        return t => MonsterAlive(i) && _monsterStates[i].SwingSequence == sequence && (_bosses.GetValueOrDefault(i)?.Cuts ?? 0) == cuts && PoiseOf(i).StunnedUntil <= start
            && !IsMonsterFrozen(i, t) && !IsTimeStopped(i, t);
    }

    // Where the shape of a clip's n-th contact starts when each is a blow: at that contact, also one that takes nobody ahead (null: the caster's cell).
    private static StrikePlace? BlowAt(string effect, IReadOnlyList<StrikePlace?> places, int n) =>
        Poe2GeometryAttack.AtOwnCell(effect) || n >= places.Count ? null : places[n];

    private void KitGeometry(int i, KitImpact source, GeometrySkill geometry, double actorScale, (int X, int Y) caster, (int X, int Y) target,
        (int Min, int Max) damage, double contact, bool needsAlive, double actionSpeed, StrikePlace? contactAt = null,
        GeometrySkill? closeRange = null, Func<double, bool>? goesOn = null)
    {
        if (!Poe2GeometryAttack.StrikePoint) contactAt = null;
        if (damage.Max <= 0 || geometry.WithMoreArea(MonsterMoreArea(i)).Place(caster, target, actorScale, contactAt) is not { } main) return;
        bool done = false;
        string? effect = source.Effect;
        var steps = Poe2GeometryAttack.Steps(main, actionSpeed).Select((s, k) => (Cast: main, s.Seconds, s.Band, First: k == 0));
        // Without a strike point the main shape starts at the monster itself, and there is no way to it.
        if (contactAt is not null && closeRange?.WithMoreArea(MonsterMoreArea(i)).Place(caster, target, actorScale, contactAt) is { } near)
        {
            steps = steps.Concat(Poe2GeometryAttack.Steps(near, actionSpeed).Select((s, k) => (Cast: near, s.Seconds, s.Band, First: k == 0)));
        }
        ushort? action = needsAlive ? _monsterStates[i].SwingSequence : null;
        var all = steps.ToList();
        int left = all.Count;   // lab only: after the last step the blow has missed
        foreach (var (cast, seconds, band, first) in all)
        {
            Schedule(contact + seconds, t =>
            {
                if (first && (needsAlive && !MonsterAlive(i) || goesOn?.Invoke(t) == false)) done = true;
                left--;
                if (done || _playerLife <= 0) return [];
                var p = Walk.Cell(t);
                if (!Poe2GeometryAttack.Contains(cast, p, Poe2ClientReach.Player.TargetingSize, band))
                {
                    if (left == 0) TraceBlow(i, effect, action, BlowShape.Of(cast, seconds), t, inside: false);
                    return [];
                }
                done = true;
                var from = MonsterCell(i, t);
                byte angle = InstanceSkillsPoe2.HitAngle(p.X - from.X, p.Y - from.Y);
                var sent = HitOnPlayer(InstanceSkillsPoe2.ActionHit(MonsterId(i), PlayerId, MonsterShotHitFlags, angle, sequence: null),
                    KitImpactDamage(i, damage, source, t));
                TraceBlow(i, effect, action, BlowShape.Of(cast, seconds), t, inside: true);
                return sent.Concat(RetaliateToAnyHit(i, t));
            });
        }
    }

    // After a hit on a monster (from DamageMonster): a kit monster's on-death skills, once.
    private IEnumerable<byte[]> KitAfterDamage(int i, double now)
    {
        if (_monsterLife[i] > 0 || KitOf(i) is not { OnDeath.Count: > 0 } kit) yield break;
        var k = KitStateOf(i);
        if (k.DeathDone) yield break;
        k.DeathDone = true;
        var at = MonsterCell(i, now);
        foreach (var death in kit.OnDeath)
        {
            var impact = new KitImpact(death.SkillId, death.Hit, null, death.Effect);
            if (MonsterDeathActions)
                yield return InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, at.X, at.Y, death.SkillId, MonsterActionFlags);
            if (death.Geometry is { } geometry)   // facing the player (the server's corpse has no other facing)
                KitGeometry(i, impact, geometry, death.ActorScale, at, PlayerCellAt(now), death.Damage, now + Poe2MonsterSkills.DeathDelaySeconds,
                    needsAlive: false, 1);
            else KitCircle(i, impact, at, death.RadiusCells, death.Damage, now + Poe2MonsterSkills.DeathDelaySeconds, needsAlive: false);
            if (death.Ground is { } ground && GroundEffectsEnabled
                && BossGroundSpec(ground.AsBossSkill(), at, death.Damage.Max > 0 ? death.Damage : (_monsters[i].Attack is { } a ? (a.MinimumDamage, a.MaximumDamage) : (1, 1)),
                    $"death:{i}:{ground.Id}") is { } spec)
                Schedule(now + Poe2MonsterSkills.DeathDelaySeconds, t => AddGround(spec, t));
        }
    }

    /// <summary>The kit moves of the i-th monster (tests, logs).</summary>
    public IReadOnlyList<MonsterMove> KitMoves(int i) { lock (_lock) return KitOf(i)?.Moves ?? []; }
}
