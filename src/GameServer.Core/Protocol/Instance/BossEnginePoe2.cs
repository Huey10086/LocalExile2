using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The boss behaviour taken from the public boss pages because the client cannot hold it (the .ais AI is
/// server-side; Agents/docs/poe2-boss-fights-web.md): the moves a page chains (<see cref="BossMovePoe2.FollowUp"/>) and
/// the parts a page ties to a move (Beira's Icicle Cleave sweep). Env <c>Game_POE2_BOSS_WEB_MOVES=0</c> turns them off
/// (the thresholds the pages give stay: they only replace other non-client values).</summary>
public static class BossWebMovesPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_WEB_MOVES") != "0";
}

/// <summary>Where a boss move is aimed: at its target's cell (the player), at the boss's own cell, or ahead of the boss
/// towards the target (<see cref="BossMovePoe2.RadiusCells"/> in front).</summary>
public enum BossAim { Target, Self, Ahead }

/// <summary>How a boss move's hit is resolved: a melee swing on the target in reach, an area round a point, a cone or a
/// line from the boss, a projectile, a summon, a behaviour of its own (<see cref="BossMovePoe2.Use"/>), or nothing (an
/// animation whose triggered parts the script handles).</summary>
public enum BossShape { Melee, Circle, Cone, Line, Projectile, Summon, Custom, Nothing }

/// <summary>
/// One move of a boss (PORTING-POE2.md, wave 75; <c>bosses/B0-framework.md</c>): the skill its action names (a
/// GrantedEffects Id of the boss, data/poe2/bosses.json), how likely it is picked, its cooldown and range, and how its hit
/// is resolved. The client plays the action from the skill (animation, telegraph decals, voice lines its .ot ties to
/// <c>on_effect_start_&lt;effect&gt;</c>); the server times and resolves the hit.
/// </summary>
public sealed record BossMovePoe2(string Name)
{
    /// <summary>The GrantedEffects Id the action (0x1c8) names; null: the boss's first skill.</summary>
    public string? Effect { get; init; }
    /// <summary>The skill (GrantedEffects Id) that deals its damage when that is not <see cref="Effect"/>: it has the hit's
    /// damage types.</summary>
    public string? HitEffect { get; init; }
    /// <summary>The part that is sent and strikes for it with <see cref="BossShownPartsPoe2.Enabled"/>, where the ids alone do not name it: the
    /// skill whose damage its script gives it, or the one a map copy of the boss fires for it. Without that switch it changes nothing.</summary>
    public string? Shown { get; init; }
    /// <summary>Its <see cref="HitEffect"/> has only the boss's name in common with it: a guess good enough for a hit's damage, not for sending that
    /// skill's art and shape (Viper Napuatzi's dash is no snake sacrifice).</summary>
    public bool HitGuessed { get; init; }
    /// <summary>What its Use deals (null: nothing), for the daemons that strike in its place (InstanceSessionPoe2.DaemonPaths.cs).</summary>
    public Func<BossContextPoe2, (int Min, int Max)?>? SpellHit { get; init; }
    public int Weight { get; init; } = 1;
    /// <summary>Its weight with her so many cells away, in place of <see cref="Weight"/> (recorded: a boss's choice is first of all by distance).</summary>
    public Func<double, int>? WeightAt { get; init; }
    /// <summary>Its weight right after itself, in place of both.</summary>
    public int? RepeatWeight { get; init; }
    public double CooldownSeconds { get; init; }
    /// <summary>The cooldown group it shares with other moves; 0: its skill's (<see cref="Poe2Bosses.Skill"/>), if it has one.</summary>
    public int CooldownGroup { get; init; }
    /// <summary>The share of his life from which on he uses it; 1: from the start (<see cref="BossAttackStepsPoe2"/>).</summary>
    public double OpensBelow { get; init; } = 1;

    /// <summary>Used once in its phase, however often the skill was used in the one before (the Rust King's army).</summary>
    public bool OncePerPhase { get; init; }
    /// <summary>He does not use it in the first so many seconds of the fight.</summary>
    public double FirstAfterSeconds { get; init; }
    /// <summary>The range to the target (cells) for the move to be picked; <see cref="MaxCells"/> infinity: any.</summary>
    public double MinCells { get; init; }

    /// <summary>The action starts where he stands, whatever her distance (S>C 0x1c8 with <see cref="InstanceSkillsPoe2.InPlaceFlag"/>; the client then
    /// neither walks him to her nor takes the clip's step). Recorded on the official server, 28 Dec 2026, 1.0.1: 48 actions of monsters carry the flag, every
    /// one of Draven's three sweeps (from 35 to 59 cells) and Asinia's two swaps (47, 48) among them; of the Executioner's 105 only his leap (from 61) and his reverse slam.</summary>
    public bool StartsHere { get; init; }
    public double MaxCells { get; init; } = double.PositiveInfinity;

    /// <summary>A boss that walks to his moves (<see cref="BossScriptPoe2.WalksToMoves"/>) and is farther off than this chooses it all the same and walks to here first, whatever it
    /// is aimed at. Null: by the client's own rule for the move at the player, and not at all for one aimed at himself.</summary>
    public double? WalksWithin { get; init; }
    public BossShape Shape { get; init; } = BossShape.Melee;
    public BossAim Aim { get; init; } = BossAim.Target;
    public double RadiusCells { get; init; } = 10;
    public double WidthCells { get; init; } = 4;
    /// <summary>A cone's half angle in degrees.</summary>
    public double AngleDegrees { get; init; } = 45;
    /// <summary>From the action's start to the (first) hit: the telegraph's time. Null: a melee's contact, else 60 % of
    /// the action.</summary>
    public double? DelaySeconds { get; init; }
    /// <summary>How long the boss is busy. Null: the skill's CastTime, else the boss's attack time.</summary>
    public double? ActionSeconds { get; init; }
    /// <summary>A multiplier on the boss's hit; null: 1 + the skill's BaseMultiplier / 10000.</summary>
    public double? DamageMore { get; init; }
    /// <summary><see cref="DamageMore"/> is what the data gives the skill's main stat set, not a script's word on the whole move:
    /// the strikes of its combo have their own shares of it, as without one.</summary>
    public bool OwnDamage { get; init; }
    /// <summary>Repeated hits (a barrage) <see cref="RepeatSeconds"/> apart.</summary>
    public int Hits { get; init; } = 1;
    public double RepeatSeconds { get; init; } = 0.3;
    /// <summary>One hit at each "contact" event of the clip the client plays for the move's skill (a barrage whose clip
    /// releases several times: Beira's HagBossIceSpearBarrage, ice_spear_combo_01's five contacts), instead of
    /// <see cref="Hits"/> × <see cref="RepeatSeconds"/>; without a timed clip, <see cref="Hits"/> as before.</summary>
    public bool HitPerContact { get; init; }
    /// <summary>A projectile's speed in cells per second.</summary>
    public double SpeedCells { get; init; } = 80;
    /// <summary>Summon: the variety woken (pre-placed dormant by the Gateway from <see cref="BossScriptPoe2.Adds"/>) and how many.</summary>
    public string? Variety { get; init; }
    public int Count { get; init; } = 1;
    /// <summary>A summon whose monsters are of several varieties: asked once a use, it gives the variety of each monster in turn (null, or one with none kept
    /// back: <see cref="Variety"/>).</summary>
    public Func<BossContextPoe2, Func<string?>>? Kinds { get; init; }
    /// <summary>A summon of all its <see cref="Count"/> monsters or none: picked only while so many of its variety are kept back
    /// or lie dead from the fight's earlier calls, which are called again (the skill has no limit per fight).</summary>
    public bool WholeGroup { get; init; }
    /// <summary>
    /// A summon move whose skill triggers its summon once per "contact" of its clip (with <see cref="HitPerContact"/>:
    /// Beira's GTCarrionCroneWolfSummon, raise_freeze_01's five contacts, each summoning one wolf) hands each woken
    /// monster (its index) to this at its contact time, instead of the woken monster's Emerge (the framework's default).
    /// </summary>
    public Func<BossContextPoe2, BossMoveCastPoe2, int, double, IEnumerable<byte[]>>? OnSummoned { get; init; }
    /// <summary>What goes out right before the action (a change of stance it plays over).</summary>
    public Func<BossContextPoe2, double, IEnumerable<byte[]>>? Before { get; init; }
    /// <summary>Custom (or extra) behaviour after the action is sent; its messages go out at once.</summary>
    public Func<BossContextPoe2, BossMoveCastPoe2, IEnumerable<byte[]>>? Use { get; init; }
    /// <summary>The move hits nobody: its skill deals no damage (base_deal_no_damage) and nothing else is known of it.</summary>
    public bool Harmless { get; init; }
    /// <summary>The move's skill moves the boss as the client's action for it does (<see cref="BossBodyMovesPoe2"/>: a
    /// DashToTarget leap, a Teleport): the server's estimate follows, and a circle or line hit lands where the boss lands
    /// (a leap's at its <c>hit_ground</c>). Ignored for a skill of no such class or with Game_POE2_BOSS_BODY_MOVES=0.</summary>
    public bool BodyMove { get; init; }
    /// <summary>A <see cref="BodyMove"/> only where its clip does not carry the boss itself (moves or a root track): there
    /// InstanceSessionPoe2.ClipMoves.cs follows the clip, and how the client adds the two is not known.</summary>
    public bool UnlessClipMoves { get; init; }

    /// <summary>Whether the move's Use strikes in the shape of its own skill (<see cref="BossContextPoe2"/>),
    /// so that it starts from where that shape reaches, as a move of a shape does.</summary>
    public bool OwnShape { get; init; }
    /// <summary>The move (its Effect, else its Name, in the same phase) the boss uses next, whatever its range and
    /// cooldown: a chain the server's AI makes (the fight guides describe it; the client data has no link), e.g. the
    /// Miller's swipe after his charge. Null: the next move is picked as usual.</summary>
    public string? FollowUp { get; init; }

    /// <summary>A <see cref="FollowUp"/> that takes one of the phase's melee moves by their weights (a guide names the
    /// kind of follow-up, not the skill).</summary>
    public const string AnyMelee = "*melee";

    /// <summary>The <see cref="FollowUp"/> only when none of this move's hits reached the player (Count Geonor's Frost
    /// Cleave after an Impaling Charge that misses: web:poe2wiki.net/wiki/Count_Geonor).</summary>
    public bool FollowUpOnMiss { get; init; }

    /// <summary>The boss plays the move with the clip of a later stance, which the animation clock does not follow: the move's own
    /// times count (<see cref="DelaySeconds"/>, <see cref="ActionSeconds"/>).</summary>
    public bool OwnClock { get; init; }

    /// <summary>For a boss that keeps its heading (<see cref="BossScriptPoe2.KeepsHeading"/>): whether it uses the move on a player who
    /// is so many cells ahead of it and to its left (negative: behind, to its right).</summary>
    public Func<double, double, bool>? Where { get; init; }
    /// <summary>The move leaves such a boss turned by this (degrees, to its left; negative: to its right).</summary>
    public double TurnsDegrees { get; init; }
    /// <summary>The move goes to the player's cell though the boss keeps its heading (something it throws).</summary>
    public bool AtPlayer { get; init; }
    /// <summary>A charge simulated by a line hit. It needs an uninterrupted wind-up and a clear route to the player.</summary>
    public bool ChargeLine { get; init; }
    /// <summary>A body move's target cell (the 0x1c8's; a Teleport ends on it) as the server's AI picks it, from the boss's
    /// and the player's cells; null: the player's cell.</summary>
    public Func<BossContextPoe2, (int X, int Y), (int X, int Y), (int X, int Y)>? Destination { get; init; }

    /// <summary>A body move that ends at a place of the arena, not at her: that place for a boss who stands at the cell given (asked once, when the
    /// move begins), or null for a move at her as ever.</summary>
    public Func<BossContextPoe2, (int X, int Y), (int X, int Y)?>? Goes { get; init; }

    /// <summary>The cell the move is aimed at, from where he stands and she is; the action names her as ever. For a skill that does not turn him to
    /// her (action_do_not_face_target); null: <see cref="Aim"/>.</summary>
    public Func<BossContextPoe2, (int X, int Y), (int X, int Y), (int X, int Y)>? AimAt { get; init; }

    /// <summary>The stance the script has told him (S→C 0x1da) by the time he uses it, when the ACT has its clip in that one only; without the message
    /// (<see cref="InstanceSessionPoe2.StanceMessages"/>) the move falls out as one without a clip.</summary>
    public string? InStance { get; init; }

    /// <summary>What goes out right after the action (a stance the action itself has not to see).</summary>
    public Func<BossContextPoe2, double, IEnumerable<byte[]>>? After { get; init; }

    /// <summary>Asked when he picks: false, and the move is no choice now.</summary>
    public Func<BossContextPoe2, double, bool>? When { get; init; }

    /// <summary>He blocks nobody's way from his clip's <c>stop_collidable</c> to its <c>start_collidable</c>; a burrow, from its dive until he is up.</summary>
    public bool Submerges { get; init; }

    /// <summary>A trigger whose part strikes her at each of its points, not once in all.</summary>
    public bool EachPointStrikes { get; init; }

    public static BossMovePoe2 Melee(string? effect, int weight = 1, double cooldown = 0, double? damageMore = null) =>
        new(effect ?? "melee") { Effect = effect, Weight = weight, CooldownSeconds = cooldown, Shape = BossShape.Melee, DamageMore = damageMore };

    public static BossMovePoe2 Circle(string effect, double radiusCells, double delaySeconds, int weight = 1, double cooldown = 0,
        BossAim at = BossAim.Target, double maxCells = 40, double? damageMore = null) =>
        new(effect) { Effect = effect, RadiusCells = radiusCells, DelaySeconds = delaySeconds, Weight = weight, CooldownSeconds = cooldown,
            Aim = at, MaxCells = maxCells, Shape = BossShape.Circle, DamageMore = damageMore };

    public static BossMovePoe2 Cone(string effect, double rangeCells, double halfAngle, double delaySeconds, int weight = 1, double cooldown = 0,
        double? damageMore = null) =>
        new(effect) { Effect = effect, RadiusCells = rangeCells, AngleDegrees = halfAngle, DelaySeconds = delaySeconds, Weight = weight,
            CooldownSeconds = cooldown, MaxCells = rangeCells, Shape = BossShape.Cone, DamageMore = damageMore };

    public static BossMovePoe2 Line(string effect, double lengthCells, double widthCells, double delaySeconds, int weight = 1, double cooldown = 0,
        double? damageMore = null) =>
        new(effect) { Effect = effect, RadiusCells = lengthCells, WidthCells = widthCells, DelaySeconds = delaySeconds, Weight = weight,
            CooldownSeconds = cooldown, MaxCells = lengthCells, Shape = BossShape.Line, DamageMore = damageMore };

    public static BossMovePoe2 Projectile(string effect, double rangeCells = 50, double speedCells = 80, double widthCells = 2.5, int weight = 1,
        double cooldown = 0, double? delaySeconds = null, double? damageMore = null) =>
        new(effect) { Effect = effect, RadiusCells = rangeCells, MaxCells = rangeCells, SpeedCells = speedCells, WidthCells = widthCells,
            Weight = weight, CooldownSeconds = cooldown, DelaySeconds = delaySeconds, Shape = BossShape.Projectile, DamageMore = damageMore };

    public static BossMovePoe2 Summon(string effect, string variety, int count, double cooldown = 15, int weight = 1) =>
        new(effect) { Effect = effect, Variety = variety, Count = count, CooldownSeconds = cooldown, Weight = weight, Shape = BossShape.Summon };

    public static BossMovePoe2 Custom(string effect, Func<BossContextPoe2, BossMoveCastPoe2, IEnumerable<byte[]>> use, int weight = 1,
        double cooldown = 0, double maxCells = double.PositiveInfinity) =>
        new(effect) { Effect = effect, Use = use, Weight = weight, CooldownSeconds = cooldown, MaxCells = maxCells, Shape = BossShape.Custom };
}

/// <summary>One use of a move: the move, the skill id the action named, where it came from and was aimed, its times and
/// the damage range of one hit.</summary>
public sealed record BossMoveCastPoe2(BossMovePoe2 Move, uint SkillId, (int X, int Y) From, (int X, int Y) At, double Start,
    double HitAt, double Seconds, (int Min, int Max) Damage)
{
    /// <summary>When a phase's change cut it short (never: infinity).</summary>
    public double CutAt { get => _mark.CutAt; set => _mark.CutAt = value; }

    /// <summary>When each of its hits lands: <see cref="HitAt"/> + k × the move's RepeatSeconds for its Hits, or the
    /// clip's contact events for a <see cref="BossMovePoe2.HitPerContact"/> move.</summary>
    public IReadOnlyList<double> HitTimes { get; init; } = [HitAt];

    /// <summary>When its last hit is due.</summary>
    internal double LastHitAt => HitTimes[^1];

    /// <summary>The action sequence the move's 0x1c8 carried (the hits of a projectile skill name its detached clone).</summary>
    public ushort Sequence { get; init; } = InstanceSkillsPoe2.ServerActionSequence;

    /// <summary>Whether the move's skill fires projectiles (its stat set's <c>base_is_projectile</c>: Beira's
    /// HagBossIceShard): its hits name the action's first detached clone, as every monster projectile's
    /// (<c>MonsterProjectileHit</c>), so the client plays them with the action that fired the shards.</summary>
    public bool Shot { get; init; }

    /// <summary>Where the contact event of the clip that times the move is (model space, world units), or null: a geometry
    /// skill of origin 3 is centred there (<see cref="Poe2GeometryAttack.ContactCell"/>).</summary>
    public StrikePlace? ContactAt { get; init; }

    /// <summary>Where each of <see cref="HitTimes"/> strikes, for an attack that strikes at every contact (<see cref="Poe2GeometryAttack.StrikesEach"/>);
    /// null: all at <see cref="ContactAt"/>.</summary>
    public IReadOnlyList<StrikePlace?>? EachAt { get; init; }

    /// <summary>Where it aims now: at <see cref="At"/>, until its clip turns the boss after the player (<see cref="AimFollows"/>).</summary>
    public (int X, int Y) AimNow { get; set; } = At;

    /// <summary>A cell he faces now, when his clip turns him (by a target update or a face event) and does not move him; null: he keeps the direction
    /// from <see cref="From"/> to <see cref="At"/>.</summary>
    public (int X, int Y)? FacesNow { get; set; }

    /// <summary>Whether its clip takes the aim along (<see cref="World.Poe2AnimationClips.Clip.Aims"/>).</summary>
    public bool AimFollows { get; set; }

    /// <summary>A body move's course (<see cref="BossMovePoe2.BodyMove"/>), or null.</summary>
    public BossBodyMoveState? Body { get; init; }

    /// <summary>A melee move's sweeps, when its damage patterns timed it: they strike the player where the player is when one passes.</summary>
    internal InstanceSessionPoe2.SweptSwing? Sweep { get; init; }

    /// <summary>Whether one of its hits reached the player (<see cref="BossMovePoe2.FollowUpOnMiss"/>): one mark for the cast and every copy of
    /// it (a table charge strikes with a copy aimed at the player's cell).</summary>
    public bool Landed { get => _mark.Landed; set => _mark.Landed = value; }

    /// <summary>Whether the other is this cast or a copy of it.</summary>
    internal bool IsOf(BossMoveCastPoe2? other) => other is not null && ReferenceEquals(_mark, other._mark);

    /// <summary>For a shape that sweeps over the contacts of its clip and takes who it meets once (<see cref="Poe2GeometryAttack.SweepsOnce"/>): asked
    /// when it has the player, true the first time only. Null for every other skill.</summary>
    internal Func<double, bool>? Takes(string effect) => !Poe2GeometryAttack.SweepsOnce(effect) ? null : _ =>
    {
        bool first = !_mark.Taken;
        _mark.Taken = true;
        return first;
    };

    private sealed class Mark { public bool Landed, Taken; public double CutAt = double.PositiveInfinity; }
    private readonly Mark _mark = new();
}

/// <summary>Where a body move takes the boss: its class, the cell it leaves from and the cell it lands on (a leap's is
/// worked out when it leaves the ground, as the client's), and when it lands.</summary>
public sealed class BossBodyMoveState
{
    public BossBodyMoveKind Kind { get; init; }
    public (int X, int Y) From { get; set; }
    public (int X, int Y)? Landing { get; set; }
    /// <summary>The cell the move aimed at when it left (a leap's target object's cell then): a dash ends short of it.</summary>
    public (int X, int Y)? Target { get; set; }
    public double LandAt { get; set; }
}

/// <summary>A phase of a fight: entered when the boss's life falls to <paramref name="EnterBelow"/> of its maximum (the
/// first phase: 1.0).</summary>
public sealed record BossPhasePoe2(string Name, double EnterBelow = 1.0)
{
    /// <summary>The order his moves come in (their effects), as a recording has it: of those he may use now, the next in this order, after the last one
    /// from its beginning again. Empty: by their weights.</summary>
    public IReadOnlyList<string> Order { get; init; } = [];

    /// <summary>What happens the moment his life comes to the threshold, while the action he is in still runs on.</summary>
    public Func<BossContextPoe2, double, IEnumerable<byte[]>>? OnReached { get; init; }

    public IReadOnlyList<BossMovePoe2> Moves { get; init; } = [];
    /// <summary>Shared states set on entering (the type's StateMachine; ignored when it has no such state).</summary>
    public IReadOnlyList<(string State, int Value)> States { get; init; } = [];
    public Func<BossContextPoe2, double, IEnumerable<byte[]>>? OnEnter { get; init; }
    /// <summary>Seconds after entering in which the boss takes no damage (a transition).</summary>
    public double UntargetableSeconds { get; init; }
    /// <summary>The phase begins with a kneel that only a bolt of the arena's ballistas ends (the Prisoner,
    /// InstanceSessionPoe2.BallistaKneel.cs).</summary>
    public bool NeedsBallista { get; init; }
    /// <summary>The phase begins with the death of another boss of the same fight, not at a share of his own life: how that one's variety begins (its copies
    /// for maps count too). Such a phase is entered once the action in progress is over and holds nobody.</summary>
    public string? PartnerDies { get; init; }
    /// <summary>A hit cannot take the boss past this phase's threshold before the phase is entered.</summary>
    public bool HoldAtThreshold { get; init; } = true;
    /// <summary>An action played on entering (a stance change, a roar): its GrantedEffects Id, and how long it keeps the
    /// boss busy.</summary>
    public string? EnterEffect { get; init; }
    public double EnterSeconds { get; init; } = 1;
    /// <summary>A basic action played on entering (wave 89: an ActionTypes Id the variety's .ot declares, e.g.
    /// <c>ChangeToStance2</c>); null: none (<see cref="BossBasicActionsPoe2.ForPhase"/>). On unless Game_POE2_BOSS_BASIC_ACTIONS=0.</summary>
    public string? EnterBasicAction { get; init; }

    /// <summary>An <see cref="EnterBasicAction"/> that plays none (not the default ChangeToStance(n + 1): the
    /// Executioner's stance2 is his pre-emerge stance, not a phase form).</summary>
    public const string NoBasicAction = "";

    /// <summary>Whether the phase is a real change of the fight, null: when something of its own happens as it begins (a clip, an
    /// action, a time without damage, a kneel, adds or a new form). A phase that only adds or takes away moves is a step: it holds
    /// nobody at its threshold. Given where a page names the change and the server plays nothing of it yet. The rule follows the
    /// official 0.2.0 notes ("a boss that must do something at a life threshold becomes immune until it has done it"); which
    /// thresholds are changes is our reading, one by one.</summary>
    public bool? RealChange { get; init; }

    /// <summary><see cref="RealChange"/>, or what the phase itself says.</summary>
    public bool IsChange => RealChange ?? (EnterBasicAction is { Length: > 0 } || EnterEffect is not null || UntargetableSeconds > 0 || NeedsBallista || OnEnter is not null);

    /// <summary>Stance changes and actions one after the other as a phase begins (basic actions of the type or skills of the boss, each
    /// with its clip's seconds); the boss does nothing else until the last is over.</summary>
    public static Func<BossContextPoe2, double, IEnumerable<byte[]>> OneAfterTheOther(params (string Action, double Seconds)[] parts) => (b, now) =>
    {
        double at = now, all = parts.Sum(p => p.Seconds);
        var sent = new List<byte[]>();
        foreach (var (action, seconds) in parts)
        {
            double left = now + all - at;
            if (at <= now) sent.AddRange(Part(now));
            else b.Schedule(at, t => b.MonsterAlive(b.Index) ? Part(t).ToList() : []);
            at += seconds;

            IEnumerable<byte[]> Part(double t) => b.SkillData(action) is null ? b.BasicAction(b.Index, action, t, left) : b.Action(action, b.Cell(t), t, left);
        }
        b.Busy(now + all);
        return sent;
    };
}

/// <summary>How a fight starts: the player within <see cref="TriggerCells"/> (0: the variety's MaxAgroRange), an intro
/// action (<see cref="Effect"/>, e.g. BossBase's <c>CTS1BossFightStart</c>) that keeps the boss busy
/// <see cref="Seconds"/>, and shared states set at its creation (<see cref="StartStates"/>: <c>introsequence</c> 1 makes
/// BossBase types start in stance 2).</summary>
public sealed record BossIntroPoe2
{
    public double TriggerCells { get; init; }

    /// <summary>How long after the player has come so near the fight starts.</summary>
    public double WaitSeconds { get; init; }

    /// <summary>The object of the level that starts the fight: its shared state <c>activated</c> goes to 1 when the player is so near, and its clip runs for
    /// <see cref="WaitSeconds"/> (the medallions of the Mausoleum and the Tomb).</summary>
    public string? Medallion { get; init; }
    public string? Effect { get; init; }
    public double Seconds { get; init; } = 1;
    public IReadOnlyList<(string State, int Value)> StartStates { get; init; } = [];
}

/// <summary>The arena: a radius round the boss's spawn. A player out of it (or dead) for <see cref="ResetAfterSeconds"/>
/// resets the fight, but not one whom the arena's raised force field holds in (InstanceSessionPoe2.ArenaDoors.cs); <see cref="DoorType"/> is BossBase's <c>door_type</c> shared state set at aggro (1: the force field
/// door, 2: the prisoner door; the door object itself is the level's).
/// OUR CHOICE, not the game's: the radius (70-80 cells for most of Act 1's bosses), the time (8 s there) and that the boss
/// heals when the player walks away have no recorded source; a tester does not remember what the real Lachlann does. The
/// Bloated Miller has none: the real one follows the player across the bridge without his fight starting again (seen 2026-12-28).</summary>
public sealed record BossArenaPoe2
{
    public double RadiusCells { get; init; } = 80;
    public double ResetAfterSeconds { get; init; } = 10;
    public int DoorType { get; init; }
}

/// <summary>The flight of a beaten boss (PORTING-POE2.md, "A beaten boss leaves"): the basic action <paramref name="Stance"/>
/// once his current action is over, its clip <paramref name="StanceSeconds"/> long when he is in phase
/// <paramref name="FromPhase"/> or later (before it the ACT has none and the client changes the stance at once), then his life
/// goes to 0, which plays that stance's Death, <paramref name="Seconds"/> long, then <paramref name="GoneStates"/>.</summary>
public sealed record BossFlightPoe2(string Stance, double StanceSeconds, int FromPhase, double Seconds, IReadOnlyList<(string State, int Value)> GoneStates);

/// <summary>
/// A boss's fight (PORTING-POE2.md, wave 75; <c>bosses/B0-framework.md</c>): phases of moves, the start, the arena, the
/// adds it may summon, what its death does. Registered per MonsterVarieties Id in <see cref="BossRegistryPoe2"/>; a boss
/// of data/poe2/bosses.json without one fights with <see cref="FromData"/>.
/// </summary>
public sealed record BossScriptPoe2
{
    public IReadOnlyList<BossPhasePoe2> Phases { get; init; } = [];
    public BossIntroPoe2? Intro { get; init; }

    /// <summary>Its .ot's Pathfinding immobile: it never walks to the player.</summary>
    public bool Immobile { get; init; }

    /// <summary>His own rest after an attack (seconds, drawn anew each time) in place of the random part of every boss's pause; null: that.</summary>
    public Func<Random, double>? Rest { get; init; }

    /// <summary>No voice line of his holds an attack back (<see cref="RecordedBossesPoe2"/>).</summary>
    public bool NeverWaits { get; init; }

    /// <summary>Its .ot's <c>set_cannot_die</c>: a hit that would kill it leaves it 1 life and ends the fight (the kill's
    /// flags, experience and drops), and <see cref="BeatenStates"/> take it out of the arena.</summary>
    public bool CannotDie { get; init; }
    public IReadOnlyList<(string State, int Value)> BeatenStates { get; init; } = [];

    /// <summary>The shared states besides BossBase's <c>dead</c> its .ot keeps for the character's checkpoint
    /// (<c>define_shared_checkpoint_state</c>): the fight's reset leaves them as they are.</summary>
    public IReadOnlyList<string> CheckpointStates { get; init; } = [];

    /// <summary>Shared states sent as set from its creation on. The client may take one sent without flag 0x02 as the 0 it came with, not as its .ot
    /// default (<see cref="MonsterObjectPoe2.ServerSet"/>).</summary>
    public IReadOnlyList<(string State, int Value)> FixedStates { get; init; } = [];

    /// <summary>The <see cref="FixedStates"/> with which the client deletes the arena's <c>hide_teleports</c> sector at the boss's death
    /// (BossBase.ot, Life on_death). Both are 1 by its .ot and went out as 0. Only for the boss that ends the fight.</summary>
    /// <param name="sector">The sector its room lays: 1 SectorDisableInstantTeleports, 2 and 3 the ones named so.</param>
    public static IReadOnlyList<(string State, int Value)> EndsArenaSector(int sector = 1) => [("arena_sector_id", sector), ("am_final_boss_in_fight", 1)];

    /// <summary>How one that cannot die leaves after <see cref="BeatenStates"/>, or null: he is gone at once.</summary>
    public BossFlightPoe2? Flight { get; init; }
    public BossArenaPoe2? Arena { get; init; }
    /// <summary>Monsters the boss may summon: the Gateway places this many of each variety dormant with the boss.</summary>
    public IReadOnlyList<(string Variety, int Count)> Adds { get; init; } = [];
    /// <summary>Those of <see cref="Adds"/> that are of the unique rarity, as a boss is.</summary>
    public IReadOnlyList<string> UniqueAdds { get; init; } = [];
    /// <summary>The variety the fight continues with after this one's death (Count Geonor → Geonor, the Putrid Wolf):
    /// placed dormant at the boss's spawn; <see cref="BossContextPoe2.HandOver"/> (by default at the death) wakes it.</summary>
    public string? NextVariety { get; init; }

    /// <summary>The move (its Effect) the fight begins with, once the player is in its range: what the guides tell of it (web).</summary>
    public string? Opens { get; init; }

    /// <summary>The moves that follow <see cref="Opens"/> in this order before he chooses for himself (recorded: Lachlann's first five).</summary>
    public IReadOnlyList<string> OpensThen { get; init; } = [];

    /// <summary>Its skills with the client's <c>action_do_not_face_target</c> strike along its own heading, which only its walks, its
    /// other actions and its turns (<see cref="BossMovePoe2.TurnsDegrees"/>) change; without this every move faces the player.</summary>
    public bool KeepsHeading { get; init; }

    /// <summary>It chooses its next move wherever the player is and walks to where that starts. Recorded for the Miller and the Rust King; no rule for all: Beira
    /// has a melee too, and in 58 s never walked for it.</summary>
    public bool WalksToMoves { get; init; }

    /// <summary>He walks to his attacks by their own orders (InstanceSessionPoe2.BossOrders.cs), as recorded; else by direction moves.</summary>
    public bool ByOrder { get; init; }

    /// <summary>On the way to where a move starts he chooses anew every <see cref="InstanceSessionPoe2.RepickSeconds"/>, as the official server's bosses do:
    /// what he may start from where he is comes sooner than by one choice held to the end.</summary>
    public bool Repicks { get; init; }

    /// <summary>The bar and <c>first_aggro</c> come so many seconds after the fight's start (the end of his entrance); 0: with it.</summary>
    public double BarAfterSeconds { get; init; }

    /// <summary>Shares of his life (falling) at each of which <see cref="OnLifeStep"/> runs once in a fight, with the step's number; a hit that passes
    /// several runs each. They hold nobody and change no move.</summary>
    public IReadOnlyList<double> LifeSteps { get; init; } = [];
    public Func<BossContextPoe2, int, double, IEnumerable<byte[]>>? OnLifeStep { get; init; }

    /// <summary>The next variety joins this one instead of following it: both must die, in any order (the Heart of the Blight).</summary>
    public bool FightsBesideNext { get; init; }

    /// <summary>Set the <c>boss_life_bar</c> shared state to 1 at aggro (BossBase.ot: "controls when to show the big life
    /// bar (also requires the checkbox in MonsterVarieties to be checked)").</summary>
    public bool ShowBar { get; init; } = true;
    public Func<BossContextPoe2, double, IEnumerable<byte[]>>? OnAggro { get; init; }

    /// <summary>How long after the start of his fight he chooses his first move, once nothing keeps him busy; null: at his next ordinary decision.</summary>
    public double? FirstMoveAfter { get; init; }
    public Func<BossContextPoe2, double, IEnumerable<byte[]>>? OnDeath { get; init; }
    /// <summary>Quest flags its death sets besides the variety's own (MonsterVarieties Questflag).</summary>
    public IReadOnlyList<string> KillFlags { get; init; } = [];

    /// <summary>The cells a boss's default area move covers without a radius stat.</summary>
    public const double DefaultRadiusCells = 10;

    /// <summary>
    /// The generic fight of a boss from its data: one phase; a move per skill the boss starts itself
    /// (<see cref="Poe2Bosses.Skill.IsMove"/>): <c>melee</c> → a melee swing (weight 3), a projectile skill → a shot (40
    /// cells), any other (<c>geometry_*</c>, <c>empty_action_*</c>, mortars, dashes) → an area at the target with the
    /// skill's <c>active_skill_base_area_of_effect_radius</c> (else <see cref="DefaultRadiusCells"/>), within 30 cells;
    /// each with its GEPL cooldown, else 4 s (a melee none). Summons are left out (no adds without a script), and so are the
    /// others without an animation, unless nothing else is left: the parts a move triggers (as in <see
    /// cref="World.Poe2BossesLate.Move"/>; not a <c>table_charge</c> with a cooldown, whose action class has its own), an <c>empty_action_*</c> without a cooldown (a turn, the end of another move) and
    /// what <see cref="World.Poe2BossesLate.LeftOut"/> names. bosses.json has no spell damage, so an area move deals the
    /// boss's attack hit times its own multiplier, not the hit of the part it triggers; the late records have both. What the client
    /// has no animation for falls out before the fight in any case (<see cref="Poe2ActionStart"/>). A skill that deals no damage plays without a hit.
    /// </summary>
    public static BossScriptPoe2 FromData(Poe2Bosses.Boss boss)
    {
        var moves = DataMoves(boss.Skills.Where(s => s.IsMove && !Poe2BossesLate.LeftOut.Contains(s.Id) && (s.Active == "melee"
            || (s.Animation is not null ? s.CooldownMs > 0 || !s.Active.StartsWith("empty_action_", StringComparison.Ordinal)
                : s.Active == "table_charge" && s.CooldownMs > 0))));
        if (moves.Count == 0) moves = DataMoves(boss.Skills.Where(s => s.IsMove));
        return new BossScriptPoe2 { Phases = [new BossPhasePoe2("data") { Moves = moves }] };
    }

    static List<BossMovePoe2> DataMoves(IEnumerable<Poe2Bosses.Skill> skills)
    {
        var all = skills.ToList();
        var moves = new List<BossMovePoe2>();
        foreach (var s in all)
        {
            double cooldown = s.CooldownMs > 0 ? s.CooldownMs / 1000.0 : 4;
            if (s.Active == "melee") moves.Add(BossMovePoe2.Melee(s.Id, weight: 3, cooldown: s.CooldownMs / 1000.0));
            else if (s.Active.StartsWith("monster_projectile", StringComparison.Ordinal))
                moves.Add(BossMovePoe2.Projectile(s.Id, rangeCells: 40, cooldown: cooldown));
            else if (!s.Active.StartsWith("summon", StringComparison.Ordinal))
            {
                int units = s.Stat("active_skill_base_area_of_effect_radius");
                double radius = units > 0 ? InstanceSessionPoe2.AreaCells(units) : DefaultRadiusCells;
                moves.Add(BossMovePoe2.Circle(s.Id, radius, delaySeconds: 0, cooldown: cooldown, maxCells: 30));
            }
        }
        if (Poe2ActionStart.Enabled)
            moves = [.. moves.Select(m => all.First(s => s.Id == m.Effect) is { GeometryShape: not null, Flags: { } f }
                && f.Contains("base_deal_no_damage", StringComparer.Ordinal) ? m with { Harmless = true } : m)];
        return moves;
    }
}

/// <summary>The boss scripts by MonsterVarieties Id. B1, B2 and B3 each fill it in their own partial method
/// (<c>InstanceSessionPoe2.RegisterAct1Bosses</c>, <c>RegisterAct2And3Bosses</c>, <c>RegisterLateBosses</c>).</summary>
public sealed class BossRegistryPoe2
{
    readonly Dictionary<string, BossScriptPoe2> _scripts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds a boss's script; a variety added twice throws (two agents claiming one boss).</summary>
    public BossRegistryPoe2 Add(string varietyId, BossScriptPoe2 script)
    {
        // The daemons of its moves are kept back with its adds unless they are switched off.
        if (InstanceSessionPoe2.LaserSpotsAsked) script = DaemonPathPoe2.WithDaemons(script);
        script = RecordedBossesPoe2.Apply(varietyId, BossAttackStepsPoe2.Apply(varietyId, script)!);
        if (!_scripts.TryAdd(varietyId, script)) throw new InvalidOperationException($"boss script '{varietyId}' registered twice");
        return this;
    }

    /// <summary>The same script under several varieties (the campaign, CRUEL and STANDALONE copies).</summary>
    public BossRegistryPoe2 Add(IEnumerable<string> varietyIds, BossScriptPoe2 script)
    {
        foreach (var id in varietyIds) Add(id, script);
        return this;
    }

    readonly Dictionary<string, Poe2BossesLate.Rewards> _rewards = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a boss's own mods add to its kill, whether it has a script here or not.</summary>
    public void AddRewards(string varietyId, Poe2BossesLate.Rewards rewards) => _rewards[varietyId] = rewards;
    public Poe2BossesLate.Rewards? RewardsOf(string varietyId) => _rewards.GetValueOrDefault(varietyId);

    public BossScriptPoe2? Find(string? varietyId) => varietyId is not null && _scripts.TryGetValue(varietyId, out var s) ? s : null;
    public IEnumerable<string> Keys => _scripts.Keys;
    public int Count => _scripts.Count;
}
