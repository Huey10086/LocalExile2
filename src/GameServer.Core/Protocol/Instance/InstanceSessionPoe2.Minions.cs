using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's minions (PORTING-POE2.md, wave 51): Unearth (GrantedEffects UnearthPlayer, MinionType SkeletalConstruct)
/// raises a Bone Crawler (Metadata/Monsters/SkeletalConstruct/BoneConstructPlayerSummoned) from each corpse in a cone in
/// front of the player. A minion is a monster object on the player's team (Positioned team 0 with the minion bit; the area's monsters are 1)
/// that the server runs: it goes for the monsters after the player first, else the nearest in its aggro range, else
/// follows the player, and dies after the skill's duration or when the monsters' hits take its life. Its level, and so
/// its life and damage, come from the gem's level (MinionGemLevelScaling), as do the limit (the MinionType's LimitStat)
/// and the duration (base_skill_effect_duration); the cone and the follow distances are ours. The monsters go for the
/// nearest of the player and its minions, or for whoever hit them last. A minion carries what its own skill's supports
/// give it from the moment it is summoned (<see cref="SkillModifiers.MinionLifeMore"/>, <see
/// cref="SkillModifiers.MinionDamageMore"/>, <see cref="SkillModifiers.MinionDamageTakenMore"/>).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Unearth's raise by a skill outside the engine: at its clip's contact, without a clip this long after the cast starts (ours),
    /// over corpses up to <see cref="UnearthRange"/> cells away within <see cref="UnearthHalfAngle"/> degrees of the aim.</summary>
    public const double UnearthDelay = 0.5, UnearthRange = 50, UnearthHalfAngle = 45, UnearthAimRadius = 12, UnearthFeetRadius = 8;

    /// <summary>The most minions at once (the oldest dies for a new one) and how long one lives (seconds), for a skill
    /// whose gem gives neither (gems.json "minionLimit" and "durationMs"; Unearth's gem gives 8 at level 1 and 15 s).</summary>
    public const int MinionLimit = 5;
    public const double MinionSeconds = 15;

    /// <summary>A minion without a target starts following the player once farther than this from it, and stops once
    /// within <see cref="MinionFollow"/>.</summary>
    public const double MinionLeash = 10, MinionFollow = 5;

    // How near a minion follows: no nearer than the two bodies allow, where the client stops its walk (Poe2Bodies.Blocks; a
    // minion does not own the player, so the player is a body to it), with a cell to spare. The leash is as much longer.
    private static double FollowCells(Minion m) => Math.Max(MinionFollow, BodyOf(m.Monster.Variety).Size + Poe2ClientReach.Player.Size + 2);
    private static double LeashCells(Minion m) => FollowCells(m) + MinionLeash - MinionFollow;

    /// <summary>How far a minion looks for a monster, and how far from the player it will chase one (cells; ours): the first only for a
    /// variety without a MaxAgroRange.</summary>
    public const double MinionAggro = 40, MinionChase = 50;

    // How far this minion looks: its variety's MaxAgroRange (Bone Constructs, Warriors and zombies 60, the shooting skeletons 80), with the
    // gem's minion_aggro_radius_+% (Unearth). Ours: one with that stat is not held back nearer to the player than it looks.
    private double AggroOf(Minion m, out double chase)
    {
        int more = OwnStat(m, "minion_aggro_radius_+%");
        double range = (m.Monster.Variety is { MaxAgroRange: > 0 } v ? v.MaxAgroRange : MinionAggro) * Math.Max(0, 1 + more / 100.0);
        chase = more > 0 ? Math.Max(MinionChase, range) : MinionChase;
        return range;
    }

    /// <summary>How often a minion decides (seconds); every 0.25 s, as the monsters, it was slow to turn on an attacker
    /// (live 2026-11-29). A monster waking up or swinging at the player also has the idle minions decide at once.</summary>
    public const double MinionDecisionSeconds = 0.1;

    /// <summary>How near a minion goes before it swings (cells): the Bone Crawler's MaximumAttackDistance (12) let it
    /// swing from where its hit then mostly missed a moving target (live 2026-11-29); and the leeway its hit allows for
    /// the target's move during the swing.</summary>
    public const int MinionSwingReach = 6, MinionHitLeeway = 6;

    /// <summary>A monster this near the player, or awake, is a minion's choice before the others (cells).</summary>
    public const double MinionGuard = 20;

    /// <summary>A raised minion stands this long before it acts (seconds; ours).</summary>
    public const double MinionRiseSeconds = 0.3;

    /// <summary>A monster goes for whoever hit it for this long (seconds), then for the nearest again; and it keeps its
    /// target unless another is this many cells nearer (ours).</summary>
    public const double GrudgeSeconds = 4, RetargetCells = 3;

    /// <summary>Positioned's team word of a minion: the player's team 0 with bit 15, Is Minion. The client walks a
    /// friendly body only when the bit differs between it and the walker (1.0.1: the path search's filter 0x1421cce30, the
    /// walk's 0x1421cb210 and 0x142104380; team = the low 15 bits, 0x142105370): with a plain 0 the player's own minions
    /// blocked the player. The monsters (team 1) are stopped by them as before.</summary>
    public const ushort MinionTeam = 0x8000;

    internal sealed class Minion
    {
        public uint Id;
        public required Poe2Monster Monster;
        public required MonsterWalk Walk;
        public double Expires, FreeAt, NextDecision;
        public int NarrowSteps;                 // as a monster's (InstanceSessionPoe2.MonsterSync.cs)
        public double LegAsked = double.NaN;    // the end of the leg after which it was asked for the next one (InstanceSessionPoe2.ChaseLegs.cs)
        public ushort Sequence;   // of a djinn's action whose contact it is
        public readonly World.EvasionEntropy Evasion = new();   // of attacks on it, and whether it evaded the last (InstanceSessionPoe2.Allies.cs)
        public bool Evaded;
        public double? Hit;
        public int HitTarget = -1, Target = -1, Life;
        public bool Following;
        public double StolenGuardUntil, StolenHealUntil, StolenHealPerSecond;   // InstanceSessionPoe2.StolenEffects.cs
        public ((int X, int Y) Cell, (int X, int Y) Goal, double Since, double Checked)? Blocked;
        public bool Held, Ridden;   // being mounted or ridden; ridden (InstanceSessionPoe2.RhoaRide.cs)
        // The skill that summoned it (its limit counts per skill), and the wave 64 kinds (InstanceSessionPoe2.MinionSkills.cs):
        // a persistent minion comes back after its resummon time; a ranged one (a Skeletal Sniper or mage) attacks from
        // its MaximumAttackDistance; monsters do not go for an untargetable one (Raging Spirits); its hits' elements.
        public uint SkillId;
        public bool Persistent, Ranged, Untargetable, Healer;
        public double OnslaughtUntil;
        public bool Companion;   // InstanceSessionPoe2.Companions.cs
        public bool Spectre;     // Bind Spectre, distinct from a tamed beast of the same variety
        public (Debuff Curse, double Radius)? SpectreAura;
        public Poe2Monsters.Attack? SpectreRange;
        public IReadOnlyList<MonsterMove>? BeastCasts;   // InstanceSessionPoe2.BeastCasts.cs, as the next one: the hit in progress is a spell's
        public bool Casts;
        public (double Time, (int X, int Y) Cell)? TamedTrail;
        public Poe2MonsterRarity.Rolled? Tamed;   // a tamed beast's modifiers (InstanceSessionPoe2.TameBeast.cs)
        public bool Magus;        // it casts the spells of its gem (InstanceSessionPoe2.DemonMagus.cs), as the next three
        public int Turn;
        public int? CastReach;          // the shortest reach of its spells that did not reach
        public List<GrantedSkillPoe2> Taught = [];
        public DamagePoe2? Casting;   // the parts of the spell hit it is dealing
        public bool OnlyCommanded;   // it follows and does nothing by itself, and nothing hurts it (InstanceSessionPoe2.Djinns.cs)
        public Dictionary<uint, List<double>>? CommandsBack;   // by skill id, when each spent use comes back
        public bool Spiritfire;   // it casts the player's spell (InstanceSessionPoe2.Solerai.cs)
        public Poe2SkillKinds.Element Elements = Poe2SkillKinds.Element.Physical;
        // A totem's slam radius and how far it targets (cells); 0 for a minion that walks.
        public double TotemRadius, TotemRange;
        // Every totem has a radius of its own; Izaro's Prototype has no range, as it attacks nothing.
        public bool IsTotem => TotemRadius > 0;
        // Tawhoa's Overgrowth (InstanceSessionPoe2.TotemNodes.cs).
        public bool Overgrown;
        // The slam's radius before its supports, and the share of it a splinter has (InstanceSessionPoe2.LineageTotems.cs).
        public double PlacedRadius, PlacedShare = 1, PlacedDeals = 1;
        // Splinter Totem: how often it has splintered, how often it still can, its actions and when it does (InstanceSessionPoe2.TotemSplinters.cs).
        public int Splintered, Splinters, Actions;
        public double SplintersAt = double.PositiveInfinity;
        public double AnsweredShot = double.NegativeInfinity;   // the player's shot it last used its skill for (Cannons, Ready!)
        // What a ballista fires (InstanceSessionPoe2.Ballistas.cs).
        public IReadOnlyList<BallistaSkill>? Ballista;
        // Commanded at a monster until FocusUntil (a use of its persistent skill).
        public int Focus = -1;
        public double FocusUntil;
        // A Living Lightning's (InstanceSessionPoe2.HitTriggers.cs).
        public Bolts? Bolts;
        public bool Toad, Leaps;   // a Witchtoad, and one in its leap (InstanceSessionPoe2.LineageCurses.cs)
        public double SwarmReach;   // a Ravenous Swarm: how far from the player it attacks, and the armour its hit breaks (InstanceSessionPoe2.RavenousSwarm.cs)
        public int SwarmBreak;
        public int StrengthAPercent;   // a Skittering Stone: how much Strength of the player's gives it a percent of damage (InstanceSessionPoe2.SkitteringStone.cs)
        public bool Demon;   // a demonic Shade (InstanceSessionPoe2.Nightmare.cs)
        // An illusion of the player's: what it leaves when an enemy destroys it (InstanceSessionPoe2.LingeringIllusion.cs).
        public Action<double>? Illusion;
        // A Shade, no minion at all (InstanceSessionPoe2.Shades.cs).
        public ShadeOf? Shade;
        // The summoning gem's supports (SupportMechanicsPoe2.Minions): its minions' damage and damage taken "more"
        // (Feeding Frenzy, Meat Shield, Minion Pact ...); their life "more" is in Monster.Object.Life.
        public double SupportDamageMore = 1, SupportTakenMore = 1;
        // An empowered zombie walks faster (InstanceSessionPoe2.MinionSkills.cs).
        public double WalkMore = 1, CriticalAt = double.NegativeInfinity;
        // What its own life was multiplied by when it was summoned.
        public double LifeMore = 1;
        // All of the summoning gem's supports, as they were then, when it was summoned and when it last came back from death
        // (InstanceSessionPoe2.MinionSupports.cs).
        public SkillModifiers? Supports;
        public SkillChargesPoe2? Charges;   // InstanceSessionPoe2.AllyItems.cs
        public SkillModifiers? HitSupports;   // what of them its own skills have (InstanceSessionPoe2.MinionHitSupports.cs)
        public double SummonedAt, RevivedAt = double.NegativeInfinity;
        public double LifeRest;      // of its regeneration, below one point
        public double? DiesAt;  // fatally wounded, fighting on until then (Last Gasp)
        // The lineage supports (InstanceSessionPoe2.MinionLineage.cs): its eaten souls, those the client shows, and its Unholy Might.
        public int SoulsShown;
        public double MightUntil = double.NegativeInfinity;
        public double Burnt;  // life lost to Infernal Legion that is not a whole point yet
        public double EnergyShield, RechargeFrom = double.NaN;   // InstanceSessionPoe2.Allies.cs, as the next two
        public int ShieldTold;
        public (uint Key, int Value)[] Told = [];
        public (int Move, int Action)? SpeedTold;   // InstanceSessionPoe2.SpeedTold.cs
        public bool LastCast;
        public int Guard, CastsLeft;   // InstanceSessionPoe2.WardSkills.cs, as the next line
        public int ColdGain;           // Bhatair's Vengeance, percent
        public double ColdGainUntil = double.NegativeInfinity;
        public double GuardUntil = double.NegativeInfinity, GuardSeconds, ShellAgain = double.NegativeInfinity;
        public int Souls;      // eaten souls and when the last was eaten (InstanceSessionPoe2.Covenants.cs)
        public double AteAt;
        public double Owed;   // life healed that is not a whole point yet (HealAlly)
        // A Skeletal Cleric's heal on it: life a second until then, paid up to HealedTo; and when a Cleric can revive again.
        public double HealPerSecond, HealUntil, HealedTo, ReviveAt;
        // Commands (InstanceSessionPoe2.MinionCommands.cs): when it can obey again; a Reaver's rage; Ice Armour.
        public double CommandAt, EnragedAt = double.NaN, Rage, RageAt = double.NegativeInfinity, RageHeld = double.NegativeInfinity, RageRest, IceUntil, IceTaken = 1, DamagedAt = double.NegativeInfinity, RageSpeed, RageEffect = 1, BreakAt, ImmuneUntil;
        public bool Breaks;   // the swing in progress is Bonebreaker
        public int EnragePaid, DecayPaid;
        public double DecayPercent, DecayMore;   // of a decaying minion (RaiseHusk.cs): % of its maximum life a second, and how much more each second
        public (int Min, int Max) IceDamage;
        public Poe2MonsterSkills.Skill? IceSkill;
        // Its hits have the types of its own skill, not Elements alike; it carries out a Command now; what it recoups (life a second,
        // seconds left) (InstanceSessionPoe2.MinionHits.cs).
        public bool OwnTypes, Commanded;
        // The skill the hit in progress is of, when it is another than its own attack: a Command, an offering's explosion.
        public Poe2MonsterSkills.Skill? With;
        // A companion's own skills (InstanceSessionPoe2.CompanionMoves.cs): the one its hit in progress is of, when each can be used again.
        public string? HitEffect;
        public bool Appeared;
        public readonly Dictionary<uint, double> MovesReady = [];
        // The action whose clip moves it, when a companion's own action ends, and where it stood when its everyday attack's clip began to
        // move it (InstanceSessionPoe2.ClipMoves.cs).
        public ushort MovesIn;
        public double ActionEnds;
        public (int X, int Y)? HitFrom;
        public double InspiredUntil = double.NegativeInfinity;
        // An offering's spike: the offering that ends with it.
        public Offering? Spike;
        // The ailments on it, and its last hit by type, before and after its armour and resistances (InstanceSessionPoe2.MinionAilments.cs).
        public MinionAilment? Ailments;
        public DamagePoe2 HitRaw, HitLanded;
        public SpellDot? Contagion;     // of the corpse it was raised from: its hits spread it (CorpseContagion)
        public readonly List<(double PerSecond, double Left)> Recoups = [], Leeches = [];
        public (double PerSecond, double Left) CullRecovery;   // InstanceSessionPoe2.MinionHitSupports.cs, as Leeches
        public int MaximumLife => (int)Math.Max(1, Monster.Object.Life);
    }

    // A raise once the cast is far enough: the minion type, limit and duration of the gem's level, and its supports.
    private sealed record PendingRaise(double At, (int X, int Y) From, (int X, int Y) Aim, Poe2Monster Type, int Limit, double Seconds,
        uint SkillId, SkillModifiers Supports, double Range = UnearthRange);

    // The monster types the client knows (S→C 0x21). The 1.0 client's handler appends to its list and loads the new ones
    // (0x14250b0eb: it reserves the old size + the count), so a type may also come during play.
    private readonly HashSet<(ushort Row, byte Level)> _registeredTypes = [];

    /// <summary>What a minion raised from a corpse with Contagion wears (BuffDefinitions 2318 on 1.0.1, ContagionDebuffAllied;
    /// BuffVisuals contagion_inactive, contagionAfflicted.epk): only its look, the server applies the Contagion.</summary>
    public const string ContagionCarrierBuff = "contagion_allied";

    private Poe2Monster? _minionType;
    private readonly Func<byte, Poe2Monster?>? _minionAt;
    internal readonly List<Minion> _minions = [];
    private readonly HashSet<int> _usedCorpses = [];
    private readonly List<PendingRaise> _raises = [];
    private readonly List<(double At, uint Id)> _removals = [];

    // The bodies of minions that died, the oldest gone past MinionCorpseLimit. "Generally, slain Allies do not leave usable
    // Corpses" (KeywordPopups Corpse); Unearth alone takes those of "dead Reviving Minions" too (its description).
    private readonly List<(uint Id, (int X, int Y) Cell, bool Reviving, uint SkillId, int Pushiness)> _minionCorpses = [];

    // KeywordPopups Corpse: "Corpses of Unique monsters cannot be destroyed or consumed".
    private bool UsableCorpse(int i) => _monsterLife[i] <= 0 && !IsAway(i) && !_usedCorpses.Contains(i) && _monsters[i].Object is { Rarity: not MonsterRarity.Unique, CorpseUnusable: false };

    public const int MinionCorpseLimit = 10;

    /// <summary>How long after its death a Living Lightning's object is taken away (seconds; ours).</summary>
    public const double LivingLightningGoneSeconds = 2;

    /// <summary>The player's live minions' object ids.</summary>
    public IReadOnlyList<uint> MinionIds { get { lock (_lock) return [.. _minions.Select(m => m.Id)]; } }

    // A minion's or a pet's walk estimate, for tests.
    internal MonsterWalk FollowerWalkOf(uint id) => _minions.Find(m => m.Id == id)?.Walk ?? _pets.Find(p => p.Id == id)!.Walk;

    /// <summary>A live minion's life (the server's), or null.</summary>
    public int? MinionLife(uint id) { lock (_lock) return FindMinion(id)?.Life; }

    /// <summary>A live minion's level (its type's), or null.</summary>
    public int? MinionLevel(uint id) { lock (_lock) return FindMinion(id)?.Monster.Level; }

    private Minion? FindMinion(uint id) => _minions.Find(m => m.Id == id);

    // The player's Bone Crawler and the levels available from gems in this area.
    private IReadOnlyList<(ushort Row, byte Level)> MinionTypes()
    {
        var types = new List<(ushort Row, byte Level)>();
        if (_minionType is { } own) types.Add((own.Row, own.Level));
        types.AddRange(SkillMinionTypes());
        return types;
    }

    /// <summary>Unearth's cone (its gem's bone_cone_angle, 40 at every level): the client draws bone_cone_angle / 360 of a
    /// circle (0x141dbdf2c), so it is the whole angle: the sector grows from the player, half of it to either side (1.0: 0x141dad9f0,
    /// 0x141dad550, 0x141db79e0), and takes each enemy once.</summary>
    public const int UnearthConeAngle = 40;

    static partial void RegisterMinionSkills(SkillRegistryPoe2 registry) =>
        registry.Add("UnearthPlayer", new SkillBehaviourPoe2((s, cast) => s.UnearthUse(cast)) { Echo = false });

    // Whether a skill with a MinionType is Unearth (one of no gem and no weapon too).
    private bool IsUnearth(uint skillId) => skillId == Poe2StartingSkills.WeaponGrantedSkillId && MainHand?.Grants is { } grants
        ? grants.Id == GemCoveragePoe2.UnearthEffect
        : GemOf(skillId) is not { } g || g.Gem.Effect.Id == GemCoveragePoe2.UnearthEffect;

    // Unearth's gem through the skill engine (mana, cast time, the held button). At its contact the cone's spell damage hits
    // the monsters in it, then the corpses in reach are raised, those it has just killed among them. The action starts
    // where the player stands (InPlaceFlag): the cone goes towards the cursor however far that is, and without the flag
    // the 1.0.1 client first asks whether the aimed cell is in range (0x141c20120).
    private IEnumerable<byte[]> UnearthUse(SkillCastPoe2 cast)
    {
        var at = cast.AimCell;
        var raise = RaiseOf(cast.SkillId, cast.From, cast.Aim, 0);
        var def = cast.Effect is { } effect ? Poe2Spells.Resolve(effect, cast.Combat) : null;
        cast = cast with { Sequence = UpcomingSequence(PlayerId) };   // a held use's next one is an action of its own
        double release = cast.Start + PlayerContact(cast.Effect?.Id, cast.SkillId, cast.Seconds, SpellRelease);
        Schedule(release, t => UnearthRelease(cast, def, raise, t), cancellable: true);
        NoteClientAction(cast.SkillId, cast.Start + cast.Seconds);
        return [StartPlayerAction(cast.From.X, cast.From.Y, at.X, at.Y, cast.SkillId,
            (ushort)(cast.Flags | InstanceSkillsPoe2.InPlaceFlag))];
    }

    private IEnumerable<byte[]> UnearthRelease(SkillCastPoe2 cast, SpellDef? def, PendingRaise? raise, double now)
    {
        var from = Walk.Cell(now);
        var aim = cast.Monster is null ? cast.Aim : ReleaseAim(cast, from, now);
        var sent = new List<byte[]>();
        double coneRange = UnearthRange;
        if (def?.Main is { Hit.Count: > 0 } main)
        {
            var (more, area) = SpellSupports(cast);
            var c = new SpellCast(cast with { From = from, Aim = aim }, def, more, area);
            double range = SpellRadius(main.Radius > 0 ? main.Radius : def.First.Radius, c);
            double half = main.Stat("bone_cone_angle", UnearthConeAngle) / 2.0;
            coneRange = Math.Max(coneRange, range);   // the corpses it reaches are used up as far as its hit goes
            foreach (int i in MonstersTouchedByCone(from, aim, range, half, now)) sent.AddRange(SpellHit(c, main, i, (from.X, from.Y), now));
        }
        if (raise is not null) sent.AddRange(Raise(raise with { From = from, Aim = aim, Range = coneRange }, now));
        return sent;
    }

    // The live monsters whose body reaches into a cone, nearest first (MonstersInCone goes by their cells alone).
    private List<int> MonstersTouchedByCone((int X, int Y) from, (int X, int Y) aim, double range, double halfAngle, double now)
    {
        double towards = Math.Atan2(aim.Y, aim.X);
        var found = new List<(int I, double D)>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i)) continue;
            var p = MonsterPosition(i, now);
            double dx = p.X - from.X, dy = p.Y - from.Y, d = Math.Sqrt(dx * dx + dy * dy), body = AreaSlackOn ? BodyRadius(_monsters[i].Variety) + SpellSlack : MonsterBody(i).TargetingSize;
            if (d > range + body - SpellSlack) continue;      // the range has the slack, when there is one
            double off = Math.Abs(Math.IEEERemainder(Math.Atan2(dy, dx) - towards, Math.Tau)) * 180 / Math.PI;
            if (d > body && aim != (0, 0) && off > halfAngle + Math.Asin(body / d) * 180 / Math.PI) continue;
            found.Add((i, d));
        }
        return [.. found.OrderBy(x => x.D).Select(x => x.I)];
    }

    // The raise of a use: the minion type, limit and duration of the gem's level, and its supports as they are now. Only a
    // skill without a minion level uses the player's Bone Crawler. Null without a type.
    private PendingRaise? RaiseOf(uint skillId, (int X, int Y) from, (int X, int Y) aim, double at)
    {
        var combat = GemCombat(skillId);
        var type = combat is { MinionLevel: > 0 } c ? SkillMinionType(Poe2Monsters.UnearthMinion, c) : _minionType;
        return type is null ? null : new(at, from, aim, type, combat is { MinionLimit: > 0 } ? combat.MinionLimit : MinionLimit,
            combat is { DurationMs: > 0 } ? combat.DurationMs / 1000.0 : MinionSeconds, skillId, GemModifiers(skillId));
    }

    // A minion skill without a behaviour of its own: its action, and the raise once the cast is far enough.
    private byte[] UseMinionSkill(uint skillId, ushort flags, (int X, int Y) aim, double now)
    {
        CancelAttack(now);
        var (x, y) = Walk.Cell(now);
        var cast = BeginCast(skillId, CastSeconds(skillId, GemCombat(skillId)), now);
        if (RaiseOf(skillId, (x, y), aim, CastRelease(skillId, cast, UnearthDelay)) is { } raise) _raises.Add(raise);
        return StartPlayerAction(x, y, x + aim.X, y + aim.Y, skillId, flags);
    }

    // A cast that ends before its release raises and explodes nothing.
    private void CancelRaises(double now)
    {
        _raises.RemoveAll(r => r.At > now);
        _skillRaises.RemoveAll(r => r.At > now);
        _detonations.RemoveAll(d => d.Release > now);
    }

    internal static (int X, int Y) MinionCell(Minion m, double now) => m.Walk.Cell(now);

    // The player was put somewhere else in the area (stairs, a checkpoint's travel, the Escape menu's respawn).
    internal bool _minionsLeftBehind;
    private double _minionsBroughtAt = double.NegativeInfinity;

    // His minions follow him there: no walk may lead to it. They are put beside him as a pet left behind is; that the official
    // server does it with minions is inferred from the pets. A totem, an offering's spike and an illusion stay where they stand,
    // and so does a Living Lightning, which lives for seconds and stands where its beam struck.
    private IEnumerable<byte[]> BringMinions(double now)
    {
        if (!_minionsLeftBehind) yield break;
        (_minionsLeftBehind, _minionsBroughtAt) = (false, now);
        foreach (var m in _minions)
        {
            if (m.Life <= 0 || m.Spike is not null || m.TotemRadius > 0 || m.Bolts is not null || FightingAttack(m) is null) continue;
            foreach (var msg in PutBesidePlayer(m, BesidePlayer(now, m.Monster.Variety), now)) yield return msg;
        }
        if (_reflection is not { } copy) yield break;
        if (FinishReflectionSpin(copy) is { } spun)
        {
            copy.DecideAt = now + MinionDecisionSeconds;
            yield return spun;
        }
        foreach (var msg in PutWalkerAt(copy.Id, copy.Walk, BesidePlayer(now), now)) yield return msg;
    }

    // It decides anew from there, at once.
    private IEnumerable<byte[]> PutBesidePlayer(Minion m, (int X, int Y) place, double now)
    {
        (m.Blocked, m.NarrowSteps, m.LegAsked) = (null, 0, double.NaN);
        (m.Hit, m.HitTarget, m.Target, m.Focus, m.Following, m.NextDecision) = (null, -1, -1, -1, false, now);
        return PutWalkerAt(m.Id, m.Walk, place, now);
    }

    // The player outran it: a minion walks at its variety's speed (the Squire 37 cells a second), and behind a faster player it came
    // after each fight, up to 170 cells late (live 2026-12-29). As a pet left behind (PetTeleport, the same distance), when it does
    // nothing and has no enemy nearer to it than to the player; one that was sent at an enemy (Focus) stays at it.
    private bool OutrunByPlayer(Minion m, (int X, int Y) at, (int X, int Y) player, double now) =>
        now >= m.FreeAt && m.Hit is null && m.Focus < 0 && m.TotemRadius <= 0 && m.Bolts is null && !IsSquad(m) && Distance(at, player) >= PetTeleport
        && !(m.Target >= 0 && MonsterTargetable(m.Target, now) && MonsterCell(m.Target, now) is var enemy && Distance(at, enemy) < Distance(player, enemy));

    private IEnumerable<byte[]> MinionTick(double now)
    {
        foreach (var message in BringMinions(now)) yield return message;
        if (GroundEffectsEnabled)
            foreach (var beast in _minions)
                if (beast.Tamed is not null && beast.Life > 0 && !beast.Held)
                    foreach (var message in TamedGrounds(beast, false, now)) yield return message;
        foreach (var message in ReflectionTick(now)) yield return message;
        foreach (var message in PresenceTick(now)) yield return message;
        foreach (var message in CompanionRecoveryTick(now)) yield return message;
        foreach (var message in MinionLifeTick(now)) yield return message;
        foreach (var message in MinionAilmentTick(now)) yield return message;
        foreach (var message in HealTick(now)) yield return message;
        foreach (var message in EnrageTick(now)) yield return message;
        AlliesRageTick(now);
        foreach (var message in LineageTick(now)) yield return message;
        foreach (var message in DecayTick(now)) yield return message;
        foreach (var message in SwarmTick(now)) yield return message;
        foreach (var message in ShowSwarms(now)) yield return message;
        for (int r = 0; r < _removals.Count; r++)
            if (now >= _removals[r].At) { yield return RemoveWorldObject(_removals[r].Id); _removals.RemoveAt(r--); }
        for (int r = 0; r < _raises.Count; r++)
        {
            if (now < _raises[r].At) continue;
            var raise = _raises[r];
            _raises.RemoveAt(r--);
            foreach (var m in Raise(raise, now)) yield return m;
        }
        var player = Walk.Cell(now);
        for (int k = 0; k < _minions.Count; k++)
        {
            var m = _minions[k];
            bool expired = now >= m.Expires && !(m.LastCast && m.Hit <= m.Expires) && !(m.Shade is not null && DarknessStat("shades_do_not_expire") != 0);
            if (expired || now >= m.DiesAt || _playerLife <= 0 || m.Life <= 0)
            {
                // Last Gasp kept the fatal hit at one life. Credit the kill exactly once when the delay
                // ends, never on dismissal, earlier expiry, owner death or a totem's Last Tremor.
                if (m.DiesAt is double death && now >= death && (!expired || death < m.Expires)
                    && _playerLife > 0 && m.Life > 0 && !m.IsTotem && m.Illusion is null)
                {
                    m.Life = 0;
                    _minionKilledAt = now;
                    foreach (var msg in OnMinionKilled(m, now)) yield return msg;
                }
                foreach (var msg in Unsummon(k--, now)) yield return msg;
                continue;
            }
            if (m.Held) continue;     // being mounted or ridden
            if (m.OnlyCommanded)
            {
                foreach (var msg in DjinnFollows(m, player, now)) yield return msg;
                continue;
            }
            // A bound necromancer has a verified Revive clip even when the client has no primary attack.
            if (m.Spectre && SpectreRevival(m) is { } raise)
            {
                foreach (var msg in SpectreTends(m, raise, player, now)) yield return msg;
                continue;
            }
            if (m.Spike is not null || FightingAttack(m) is not { } attack) continue;
            var at = MinionCell(m, now);
            // Not onto the player when nothing beside it is free (BesidePlayer's last answer).
            if (OutrunByPlayer(m, at, player, now) && BesidePlayer(now, m.Monster.Variety) is var place && place != player)
            {
                foreach (var msg in PutBesidePlayer(m, place, now)) yield return msg;
                continue;
            }
            if (now >= m.SplintersAt)
            {
                foreach (var msg in Splinter(k--, at, now)) yield return msg;
                continue;
            }
            if (m.Hit is double hitAt && now >= hitAt)
            {
                m.Hit = null;
                int t = m.HitTarget;
                if (m.TotemRadius > 0)
                {
                    foreach (var msg in TotemSlam(m, attack, at, now)) yield return msg;
                    if (m.Splinters > 0 && ++m.Actions >= Math.Max(1, m.Supports?.Stat("support_splinter_totem_splinter_after_X_actions") ?? 1)) m.SplintersAt = m.FreeAt;
                }
                else if (m.Healer) foreach (var msg in MinionHeal(m, now)) yield return msg;
                else if (m.Monster.Kit?.Bomb is { } bomb) { if (t >= 0) ThrowBomb(m, bomb, attack, t, now); }
                else if (t >= 0 && MonsterTargetable(t, now) && Distance(m.HitFrom ?? at, MonsterCell(t, now)) <= SwingReach(m, attack) + MinionHitLeeway
                    && (!m.Spectre || ShotLineClear(at, MonsterCell(t, now))))
                {
                    var target = MonsterCell(t, now);
                    if (m.Spiritfire)
                    {
                        foreach (var msg in Spiritfire(m, t, at, now)) yield return msg;
                        continue;
                    }
                    Provoke(t, m.Id);
                    yield return TrackHit(InstanceSkillsPoe2.ActionHit(m.Id, MonsterId(t), InstanceSkillsPoe2.MeleeHitFlags,
                        InstanceSkillsPoe2.HitAngle(target.X - at.X, target.Y - at.Y)), t, now);
                    foreach (var msg in m.Breaks && m.Monster.Kit?.Breaker is { } breaker ? Bonebreaker(m, breaker, t, target, now)
                                 : WithCoat(ShotCoat(m, at, target, now), () => MinionDamagesMonster(m, t, MinionRoll(attack.MinimumDamage, attack.MaximumDamage) + FlameWallAddedToShot(m, at, target, now), now))) yield return msg;
                    GainMinionRage(m, now);
                    foreach (var msg in MinionSplash(m, attack, t, target, now)) yield return msg;
                    foreach (var msg in AllyCold(m, t, now)) yield return msg;
                    foreach (var msg in MinionChains(m, attack, t, now)) yield return msg;
                }
            }
            if (m.LastCast && now >= m.Expires) continue;     // it has struck and goes with the next tick (InstanceSessionPoe2.WardSkills.cs)
            if (MinionWalksOn(m, now)) m.NextDecision = now;
            else if (m.Walk.Tick(now) is { } arrived) yield return SendWalk(m.Id, m.Walk, arrived, now);
            if (now < m.NextDecision || now < m.FreeAt) continue;
            foreach (var msg in DecideMinion(m, player, now)) yield return msg;
        }
        if (MinionListChanges() is { } list) yield return list;
    }

    // A monster woke up or swings at the player: the minions without a live target decide now, that monster first (they
    // waited for their next decision, and turned late, live 2026-11-29).
    private IEnumerable<byte[]> AlertMinions(int monster, double now)
    {
        if (_minions.Count == 0) yield break;
        var player = Walk.Cell(now);
        for (int k = 0; k < _minions.Count; k++)
        {
            var m = _minions[k];
            if (m.OnlyCommanded || m.Held || now < m.FreeAt || (m.Target >= 0 && MonsterTargetable(m.Target, now))) continue;
            foreach (var msg in DecideMinion(m, player, now, prefer: monster)) yield return msg;
        }
    }

    // What a minion does next: the monster `prefer` (one that just turned on the player), then those after the player,
    // then those after a minion or near the player, then any in its aggro range (the nearest of each; its own target
    // counts RetargetCells nearer, so that it does not swap between two). It swings in reach, else walks up; without a
    // target it follows the player.
    private IEnumerable<byte[]> DecideMinion(Minion m, (int X, int Y) player, double now, int prefer = -1)
    {
        if (FightingAttack(m) is not { } attack) yield break;
        m.NextDecision = now + MinionDecisionSeconds;
        if (m.Magus && TeachMagus(m) is { } taught) yield return taught;
        var at = MinionCell(m, now);
        if (m.TotemRadius > 0)
        {
            foreach (var msg in m.Ballista is { } skills ? DecideBallista(m, skills, at, now) : DecideTotem(m, attack, at, now)) yield return msg;
            yield break;
        }
        if (IsSquad(m)) yield break;     // it stands and waits for its Command
        // A Skeletal Cleric tends the minions (InstanceSessionPoe2.MinionSkills.cs) and never engages.
        if (m.Healer)
        {
            foreach (var msg in DecideHealer(m, attack, at, player, now)) yield return msg;
            yield break;
        }
        // Commanded (a use of its persistent skill): that monster while it lives.
        if (m.Focus >= 0 && (now > m.FocusUntil || _monsterLife[m.Focus] <= 0)) m.Focus = -1;
        if (m.Focus >= 0) prefer = m.Focus;
        int best = -1, bestTier = -1;
        double bestRank = double.MaxValue, aggro = AggroOf(m, out double chase);
        for (int i = PackWaits(m, now) ? _monsters.Count : 0; i < _monsters.Count; i++)
        {
            if (!MonsterTargetable(i, now)) continue;
            var c = MonsterCell(i, now);
            double d = Distance(at, c), fromPlayer = Distance(player, c);
            if (fromPlayer > chase && i != prefer) continue;
            if (m.SwarmReach > 0 && !InArea(i, player, m.SwarmReach, now)) continue;
            var s = _monsterStates[i];
            int tier = i == prefer ? 4 : s.Aggro && s.Target is null ? 2 : s.Aggro || fromPlayer <= MinionGuard ? 1 : d <= aggro ? 0 : -1;
            if (tier < 0) continue;
            double rank = i == m.Target ? d - RetargetCells : d;
            if (tier > bestTier || (tier == bestTier && rank < bestRank)) (best, bestRank, bestTier) = (i, rank, tier);
        }
        if (IsFlock(m)) best = -1;   // it has no AI and no attack: it stays with the player
        m.Target = best;
        if ((m.Spectre ? SpectreActs(m, attack, best, at, now) : IsSquire(m) ? SquireActs(m, best, at, now)
            : m.Companion ? CompanionActs(m, best, at, now) : null) is { } acted)
        {
            foreach (var msg in acted) yield return msg;
            yield break;
        }
        (int X, int Y) goal;
        double stopAt;
        if (best >= 0)
        {
            m.Following = false;
            var c = MonsterCell(best, now);
            // A ranged minion also needs a clear line (its shot stops at a wall).
            if (Distance(at, c) <= SwingReach(m, attack) && (!(m.Ranged || m.Spectre) || ShotLineClear(at, c))
                && (!m.Spectre || SpectreCanSwing(m)))
            {
                if (m.Walk.Stop(now) is { } stop) yield return SendWalk(m.Id, m.Walk, stop, now);
                if (m.Magus)
                {
                    var used = MagusCasts(m, best, at, now);
                    foreach (var msg in used ?? []) yield return msg;
                    if (used is not null || m.Monster.Attack is null) yield break;
                }
                if (m.Demon)
                {
                    foreach (var msg in DemonStrikes(m, at, best, now)) yield return msg;
                    yield break;
                }
                if (m.Toad)
                {
                    foreach (var msg in WitchtoadLeaps(m, at, best, now)) yield return msg;
                    yield break;
                }
                if (m.Bolts is { } bolts)
                {
                    if (bolts.Left > 0) foreach (var msg in ThrowBolt(m, bolts, at, best, now)) yield return msg;
                    yield break;
                }
                // Pain Offering's attack and cast speed shortens the attack (InstanceSessionPoe2.MinionSkills.cs).
                double more = MinionSpeedMore(m, now) * VarietyAttackSpeed(m, (m.Ranged ? m.Monster.Variety?.Ranged?.Effect : null) ?? m.Monster.Variety?.AttackEffect ?? -1) / VarietyAttackSpeed(m), seconds = attack.AttackMs / 1000.0 / more;
                double contact = attack.ContactMs > 0 ? attack.ContactMs / 1000.0 / more : seconds * ContactPoint;
                // The animation clock: the minion's clip (its variety's melee or shot key, chosen by the action's own
                // sequence) lands at its contact.
                ushort sequence = NextActionSequence(m.Id);
                // Bonebreaker, when it is ready and the enemy is Primed for Stun (its use is ours: the AI files are not in the client).
                var breaker = m.Monster.Kit?.Breaker is { } b && now >= m.BreakAt && MonsterPrimedForStun(best) ? b : null;
                m.Breaks = breaker is not null;
                if (breaker is not null)
                {
                    m.BreakAt = now + breaker.Skill.CooldownMs / 1000.0;
                    if (ClockedAction(m.Monster, breaker.Skill.Animation, at, c, attack.AttackMs, melee: false, sequence) is { } strike)
                        (contact, seconds) = (strike.Contact / more, strike.Duration / more);
                }
                else if (m.Monster.Variety is { } mv && ClockedAction(m.Monster,
                        AnimationKeyOf(m.Monster, m.Ranged && mv.Ranged is { } r ? r.Effect : mv.AttackEffect), at, c, attack.AttackMs,
                        melee: !m.Ranged, sequence) is { } clocked)
                    (contact, seconds) = (clocked.Contact / more, clocked.Duration / more);
                m.Hit = now + contact + (m.Ranged && m.Monster.Kit?.Bomb is null ? Distance(at, c) / MinionShotCellsPerSecond : 0);
                if (MinionVolley(m, attack, at, c, now + contact)) m.Hit = null;
                else if (m.Monster.Kit?.Own?.Is("Chains") == true) m.Hit = now + contact;   // a beam is there at once
                m.HitTarget = best;
                m.FreeAt = now + Math.Max(seconds, contact);
                CountCast(m);
                m.HitFrom = m.Companion && breaker is null && !m.Ranged && ClockedSwing(m.Monster, AnimationKeyOf(m.Monster, m.Monster.Variety?.AttackEffect ?? -1),
                    at, c, attack.AttackMs, melee: true, sequence) is { } swing && MinionClipMoves(m, swing, at, c, more, sequence, now) ? at : null;
                yield return InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, c.X, c.Y, breaker?.SkillId ?? (m.Spectre ? attack.SkillId : ActorSkillsPoe2.FirstSkillId),
                    MonsterActionFlags, MonsterId(best), sequence);
                yield break;
            }
            (goal, stopAt) = (c, Math.Max(1, SwingReach(m, attack) - 1));
            if (m.Spectre) stopAt = SpectreStopsAt(m, stopAt);
        }
        else
        {
            // Following: from past the leash until within FollowCells, the route planned again at each decision (the
            // walk turns with the player instead of standing until the player is out of the leash again).
            foreach (var msg in FollowPlayer(m, at, player, now)) yield return msg;
            yield break;
        }
        foreach (var msg in WalkMinion(m, at, goal, stopAt, now)) yield return msg;
    }

    // A minion whose leg is over takes its next decision then, unless it waits for something longer than decisions are apart.
    private bool MinionWalksOn(Minion m, double now) =>
        now >= m.FreeAt && m.NextDecision <= now + 1.5 * MinionDecisionSeconds && WalksOnAtLegEnd(m.Walk, ref m.LegAsked, now);

    private static int SwingReach(Poe2Monsters.Attack attack) => Math.Min(attack.Reach, MinionSwingReach) + ReachSlack;

    // A ranged minion attacks from its MaximumAttackDistance, at most MinionRangedReach; a melee one as above.
    private static int SwingReach(Minion m, Poe2Monsters.Attack attack) =>
        m.Magus && m.Ranged && m.CastReach is int near ? Math.Min(near, m.Monster.Variety?.MaximumAttackDistance ?? near)
        : m.Bolts is not null || m.Demon || m.Toad || m.Magus && m.Ranged ? Math.Max(1, m.Monster.Variety?.MaximumAttackDistance ?? 0) : m.Ranged ? Math.Min(attack.Reach, MinionRangedReach) : SwingReach(attack);

    // What its walk is faster or slower by than its type's, and the walk's cells a second.
    private double MinionMoveMore(Minion m, double now) => AllyMoveSpeed(m, now) * m.WalkMore * (1 - ActionSlow(m, now))
        * Math.Max(0.01, 1 + HolyRareStat(m, now, "base_movement_velocity_+%") / 100.0);
    private double MinionWalkSpeed(Minion m, double now) => Math.Max(1, IsFlock(m) ? 36 : m.Monster.Variety?.MovementSpeed ?? 30) * MonsterSpeedScale * MinionMoveMore(m, now);

    private static bool CanReturnToOwner(Minion m) => m.Persistent && !m.Held && !m.Ridden &&
        m.TotemRadius <= 0 && m.Spike is null && m.Bolts is null && m.DiesAt is null;

    private IEnumerable<byte[]> WalkMinion(Minion m, (int X, int Y) at, (int X, int Y) goal, double stopAt, double now,
        bool separated = false)
    {
        (int X, int Y) next;
        if (_walkable is { } walkable)
        {
            // Searching the same disconnected island on every decision stalls the instance with a large army.
            // A moving goal, a changed cell or a long gap between walks invalidates the retry delay.
            var blocked = m.Blocked;
            if (blocked is { } b && b.Cell == at && Distance(b.Goal, goal) <= 2 && now - b.Checked < 0.4)
                yield break;
            next = WideStep(BodyOf(m.Monster.Variety).ObjectSize, ref m.NarrowSteps, walkable, at, goal, stopAt)
                ?? GridPath.Next(walkable, at, goal, stopAt, body: BodyRadius(m.Monster.Variety));
            if (next == at && Distance(at, goal) > stopAt && CanReturnToOwner(m))
            {
                double since = blocked is { } prev && prev.Cell == at && now - prev.Checked <= 1 ? prev.Since : now;
                m.Blocked = (at, goal, since, now);
                var owner = Walk.Cell(now);
                // Only recover a stranded follower after repeated failed routes. Do not jump to an enemy,
                // move a stationary summon or stack on the owner if the landing ring is full.
                if (now - since >= 2 && (separated || Distance(at, owner) > LeashCells(m)) &&
                    BesidePlayer(now, m.Monster.Variety) is var landing && landing != owner &&
                    GridPath.Clear(walkable, owner, landing))
                {
                    (m.Blocked, m.Following, m.Target, m.NarrowSteps, m.LegAsked) = (null, false, -1, 0, double.NaN);
                    foreach (var msg in PutWalkerAt(m.Id, m.Walk, landing, now)) yield return msg;
                    yield break;
                }
            }
            else m.Blocked = null;
        }
        else
        {
            double d = Distance(at, goal), share = d <= stopAt ? 0 : (d - stopAt) / d;
            next = ((int)Math.Round(at.X + (goal.X - at.X) * share), (int)Math.Round(at.Y + (goal.Y - at.Y) * share));
        }
        // Always its full speed: a player's minion has minion_does_not_amble (PlayerMinionIntrinsicStats).
        m.Walk.Speed = MinionWalkSpeed(m, now);
        if (m.Walk.Go(next, now, MonsterCorrectionSeconds) is { } order) yield return SendWalk(m.Id, m.Walk, order, now);
    }

    // Who the i-th monster goes for (its Target: a minion's id, null for the player) and where that is: whoever hit it in
    // the last GrudgeSeconds while alive, else the nearest of the player and the minions.
    private (int X, int Y) MonsterTarget(int i, (int X, int Y) at, (int X, int Y) player, double now)
    {
        var s = _monsterStates[i];
        if (s.Grudge is uint by)
        {
            if (double.IsNaN(s.GrudgeAt)) s.GrudgeAt = now;     // Provoke has no time: the hit's decision stamps it
            if (now - s.GrudgeAt > GrudgeSeconds) s.Grudge = null;
            else if (by == PlayerId) { s.Target = null; return player; }
            else if (FindMinion(by) is { Untargetable: false, Ridden: false } hitter) { s.Target = by; return MinionCell(hitter, now); }
            else s.Grudge = null;
        }
        (uint? Id, (int X, int Y) Cell, double Rank) best = (null, player, _stealthUntil is not null ? double.PositiveInfinity : Distance(at, player) - (s.Target is null ? RetargetCells : 0));
        foreach (var m in _minions)
        {
            if (m.Untargetable || m.Ridden) continue;      // Raging Spirits: enemies do not engage them
            var c = MinionCell(m, now);
            double rank = Distance(at, c) - (s.Target == m.Id ? RetargetCells : 0);
            if (rank < best.Rank) best = (m.Id, c, rank);
        }
        s.Target = best.Id;
        return best.Cell;
    }

    // A monster's swing at a minion lands if the minion is still in reach: the damage roll off its life (0x1cf on the
    // minion); at 0 it dies as at the end of its time.
    private IEnumerable<byte[]> MonsterHitMinion(int i, Poe2Monsters.Attack attack, uint id, double now) => MonsterStrikesMinion(i, attack, id, now, reaches: false);

    // The same blow; with `reaches` it lands however far away the monster is.
    private IEnumerable<byte[]> MonsterStrikesMinion(int i, Poe2Monsters.Attack attack, uint id, double now, bool reaches)
    {
        int k = _minions.FindIndex(m => m.Id == id);
        if (k < 0 || !reaches && MinionCell(_minions[k], now) is var struck && Distance(StrikesFrom(i, struck, now), struck) > MonsterReach(i) + DodgeSlack) yield break;
        var m = _minions[k];
        if (m.DiesAt is not null || Undamageable(m, now) || ShadeUnharmed(m) || SpikeUnharmed(m, now) || _pacified.ContainsKey(i)) yield break;
        // Enfeeble on the monster, Bone Offering on the minion (InstanceSessionPoe2.Curses.cs / .MinionSkills.cs).
        int damage = (int)Math.Round(_random.Next(attack.MinimumDamage, attack.MaximumDamage + 1) * MonsterDamageMore(i, now)
            * MinionTakenMore(m, now) * (now < m.IceUntil ? m.IceTaken : 1), MidpointRounding.AwayFromZero);
        double energyShield = m.EnergyShield;
        var takes = AllyTakes(m, i, attack, damage, now);
        if (!m.Evaded) SwingTakesAlong(i, now, m);   // InstanceSessionPoe2.SwingPush.cs, a blocked blow too
        if (takes is not { } taken) yield break;
        damage = taken;
        if (m.EnergyShield < energyShield) m.DamagedAt = now;
        foreach (var msg in IceArmourStrikesBack(m, i, now)) yield return msg;
        if (m.EnergyShield != energyShield) foreach (var msg in AllyShieldTick(m, 0, now)) yield return msg;
        if (damage <= 0) yield break;
        var shield = new List<byte[]>();
        damage = BoneShield(m, damage, now, shield);
        foreach (var msg in shield) yield return msg;
        int before = m.Life;
        int lost = LoseLife(m, damage, now);
        if (lost > 0) m.DamagedAt = now;
        MinionRecoups(m, lost);
        SpikeRecoups(m, lost, now);
        RecoupFromShade(m, lost, now);
        measure?.Emit("pool", now, MonsterId(i), m.Id, new { pool = "life", cause = "damage", before, after = m.Life, maximum = m.MaximumLife, rolled = damage, owner = PlayerId });
        foreach (var msg in TotemRetaliates(i, m, now)) yield return msg;
        if (m.Life > 0)
        {
            yield return InstanceCombatPoe2.LifeUpdate(m.Id, m.Life);
            foreach (var msg in EmergencyAid(m, before, now)) yield return msg;
            foreach (var msg in Instability(m, before, now)) yield return msg;
            if (CombatRules) foreach (var msg in AilmentsOnMinion(m, HitTypes.HitOf(_monsters[i].VarietyId, attack.Projectile is not null, attack.Effect), m.HitRaw, m.HitLanded, now, i)) yield return msg;
            foreach (var msg in LightStunOnMinion(m, attack, damage, now)) yield return msg;
            yield break;
        }
        _minionKilledAt = now;
        foreach (var msg in OnMinionKilled(m, now)) yield return msg;
        foreach (var msg in Unsummon(k, now)) yield return msg;
    }

    /// <summary>"Larger Corpses create more than one Bone Construct": one, two from a pushiness of 50, three from 80 (the client's
    /// 0x14173b340, which counts them up to the skill's limit).</summary>
    public static int ConstructsOf(int pushiness) => pushiness >= 80 ? 3 : pushiness >= 50 ? 2 : 1;

    // Unearth's raise: every unused corpse in the cone is used up, and the nearest become minions, up to the limit in all; past the
    // limit the oldest minion dies. (Ours: a living minion that counts as a corpse is not killed when nothing would come of it.)
    private IEnumerable<byte[]> Raise(PendingRaise raise, double now)
    {
        var (from, aim, type) = (raise.From, raise.Aim, raise.Type);
        double aimLength = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        int limit = double.IsFinite(raise.Seconds) ? TemporaryLimit(raise.Limit) : raise.Limit;
        var corpses = Enumerable.Range(0, _monsters.Count)
            .Where(UsableCorpse)
            .Select(i => (Index: i, Id: MonsterId(i), Cell: CorpseCell(i, now), Size: _monsters[i].Variety?.Pushiness ?? 0))
            .Concat(_minionCorpses.Where(c => c.Reviving).Select(c => (Index: -1, c.Id, c.Cell, Size: c.Pushiness)))
            .Concat(LivingCorpses().Select(m => (Index: -1, m.Id, Cell: MinionCell(m, now), Size: m.Monster.Variety?.Pushiness ?? 0)))
            .Where(c => InCone(from, aim, aimLength, c.Cell, raise.Range))
            .OrderBy(c => Distance(from, c.Cell))
            .ToList();
        int made = 0;
        foreach (var (index, corpseId, cell, size) in corpses)
        {
            int more = Math.Min(limit - made, ConstructsOf(size));
            if (more <= 0 && FindMinion(corpseId) is not null) continue;
            made += Math.Max(0, more);
            foreach (var msg in ConsumeCorpse(new(index, corpseId, cell, 0), raise.SkillId, now)) yield return msg;
            for (int k = 0; k < more; k++)
                foreach (var msg in SpawnMinion(type, cell, raise.Seconds, raise.SkillId, raise.Limit, now,
                         z => z.Contagion = index >= 0 ? _contagiousCorpses.GetValueOrDefault(index) : null, supports: raise.Supports)) yield return msg;
        }
    }

    // The one place where the server adds it (SupportsPoe2 only puts it into the skill's record). "Temporary Minion Skills have {0:+d} to Limit of Minions summoned", and an archon's.
    private int TemporaryLimit(int limit) => limit <= 0 ? limit :
        (int)((limit + PassiveStat("temporary_minion_limit_+")) * (1 + PassiveStat("temporary_minion_limit_+%_final_from_archon_of_undeath") / 100.0));

    // A new minion of `type` at `cell` for `seconds` (infinity: persistent), summoned by skillId; past `limit` minions of
    // that skill the oldest dies first. The creation (0x2f7) and the Actor's hands (0x324), as a monster's. The skill's
    // supports now, unless the use has kept its own; `type` is shared by every minion of its variety and level, so more or
    // less life goes on a copy.
    private IEnumerable<byte[]> SpawnMinion(Poe2Monster type, (int X, int Y) cell, double seconds, uint skillId, int limit,
        double now, Action<Minion>? setup = null, bool totem = false, bool ownTypes = false, SkillModifiers? supports = null)
    {
        var sent = new List<byte[]>();
        // The supports of the summoning gem (SupportMechanicsPoe2.Minions): its minions' life, damage and damage taken.
        supports = SupportMechanicsPoe2.Minions && skillId != 0 ? supports ?? GemModifiers(skillId) : null;
        // With the player's minion_maximum_life_+% (gear, passives), as they are when it is summoned; a totem takes totem_life_+%
        // (KeywordPopups Totem: "Totems are not Minions").
        // "Companions gain your Strength" (virtual_companion_additional_strength, 0x142782f10: all of it). What it gives them is not in the
        // client: Path of Building (PoE2, CalcPerform.lua, StrengthAddedToCompanions) counts the player's own 2 life a point, before the increases.
        if (!totem && Poe2PassiveStats.Enabled && PassiveStat("companions_gain_your_strength") != 0 && GemOf(skillId)?.Gem.Effect.Is(CreatesCompanion) == true)
            type = type with { Object = type.Object with { Life = type.Object.Life + 2 * (uint)Math.Max(0, CurrentSheet().Strength) } };
        double lifeMore = (supports?.MinionLifeMore ?? 1) * GiganticFactor(supports, totem, skillId) * (1 + MinionGemStat(skillId, "active_skill_minion_life_+%_final") / 100.0) * (type.VarietyId == Poe2Squire.Variety ? 1 : MinionIncrease(totem ? "totem_life_+%" : "minion_maximum_life_+%",
            (!totem && Poe2PassiveStats.Enabled && GemOf(skillId)?.Gem.Effect.Is(CreatesCompanion) == true ? PassiveStatBag().GetValueOrDefault("companion_maximum_life_+%") / 100.0 : 0)
                + (IsSpike(type.VarietyId) ? PassiveStat("offering_life_+%") / 100.0 : 0)));   // the Squire's are Toughness (SquireTaken)
        if (lifeMore != 1)
            type = type with { Object = type.Object with { Life = (uint)Math.Max(1, Math.Round(type.Object.Life * lifeMore, MidpointRounding.AwayFromZero)) } };
        if (limit > 0 && !totem && double.IsFinite(seconds))
            limit = TemporaryLimit(limit);
        while (limit > 0 && _minions.Count(m => SharesLimit(m, skillId, totem)) >= limit)
            sent.AddRange(Unsummon(_minions.FindIndex(m => SharesLimit(m, skillId, totem)), now));
        var minion = new Minion
        {
            Id = _nextItemId++, Monster = type, Walk = new MonsterWalk(cell.X, cell.Y, Math.Max(1, type.Variety?.MovementSpeed ?? 30)),
            Expires = now + seconds, FreeAt = now + MinionRiseSeconds, Life = (int)Math.Max(1, type.Object.Life), SkillId = skillId,
            Ranged = (type.Variety?.MaximumAttackDistance ?? 0) >= RangedMinionDistance,
            Healer = Poe2SkillKinds.IsHealer(type.VarietyId), OnlyCommanded = IsOnlyCommanded(type.VarietyId), Untargetable = IsOnlyCommanded(type.VarietyId),
            Supports = supports, SummonedAt = now, LifeMore = lifeMore,
            SupportDamageMore = (supports?.MinionDamageMore ?? 1) * GiganticFactor(supports, totem, skillId) * MinionGemDamage(skillId), SupportTakenMore = (supports?.MinionDamageTakenMore ?? 1) * Math.Max(0, 1 + MinionGemStat(skillId, "active_skill_minion_damage_taken_+%_final") / 100.0),
        };
        setup?.Invoke(minion);
        if (minion.Persistent && GemOf(skillId)?.Gem.Effect.Id == SpectreEffect)
        {
            minion.Spectre = true;
            // A caster may have a playable secondary spell but no clip for its primary shot (Mushroom Fungus).
            // Only use the variety's range for positioning. SpectreActs still requires a playable move and record.
            if (type.Attack is null && type.Variety is { } v && type.Kit is { Moves.Count: > 0 })
                minion.SpectreRange = type.Ranged ?? Poe2Monsters.RangedOf(v, type.LevelStats, minion: true);
            // A long spell range in MonsterVarieties must not turn a caster's ordinary melee swing into a shot.
            if (type.Kit is { } kit && kit.Moves.Any(x => x.Kind is MonsterMoveKind.Projectile or MonsterMoveKind.Mortar))
                minion.Ranged = false;
        }
        if (ownTypes) (minion.OwnTypes, minion.Elements) = (true, HitElements(type));
        _minions.Add(minion);
        measure?.Emit("minion_spawn", now, PlayerId, minion.Id, new { type = type.VarietyId, maximum = minion.MaximumLife,
            expires = double.IsFinite(minion.Expires) ? (double?)minion.Expires : null }, skillId);
        if (_registeredTypes.Add((type.Row, type.Level))) sent.Add(InstanceProtocolPoe2.MonsterTypes([(type.Row, type.Level)]));
        // A totem's type has parent_pays_for_me: the client needs to know whose it is (read on 1.0 only).
        var obj = type.Object with { GridX = cell.X, GridY = cell.Y, Team = MinionTeam, Owner = totem ? PlayerId : null };
        if (GiganticFactor(supports, totem, skillId) != 1) obj = obj with { ExtraStats = [.. obj.ExtraStats, GiganticSize] };
        sent.Add(InstanceProtocolPoe2.CreateObject(minion.Id, InstanceEntities.ObjectTypeHash(type.TypePath), (WithRider(obj, minion) with { Stance = CreatedStance(type.VarietyId) }).Blob()));
        if (obj.Skills is { Count: > 0 }) sent.Add(InstanceSkillsPoe2.WeaponRecords(minion.Id, obj.MainHandType, obj.OffHandType));
        DeployMinion(minion);
        sent.AddRange(LineageOnSpawn(minion, now));
        sent.AddRange(Board(minion, now));
        if (minion.Contagion is not null) sent.AddRange(ApplyBuff(minion.Id, ContagionCarrierBuff, double.PositiveInfinity, now));
        return sent;
    }

    // What the player's skills have out, by the object's id: the client is sent the list by MinionListChanges
    // (InstanceSessionPoe2.MinionCount.cs), and what a command, the Rhoa and a summon's return go by is here too. A persistent minion
    // that died keeps its entry until the next one takes its place. Action and Type are what the entry was made with.
    private readonly SortedDictionary<uint, (uint SkillId, uint ObjectId, bool Waiting, ushort Action, int Type)> _deployed = [];

    private void DeployMinion(Minion m)
    {
        if (m.SkillId == 0) return;
        var effect = SkillKind(m.SkillId)?.Gem.Effect ?? GemOf(m.SkillId)?.Gem.Effect;
        if (effect?.Id == Pounce) effect = _gemTable?.Triggered(SummonWolf)?.Effect;     // its wolves' MinionType is the summoning skill's
        _deployed.Remove(_deployed.FirstOrDefault(d => d.Value.Waiting && d.Value.SkillId == m.SkillId).Key);
        _deployed[m.Id] = (m.SkillId, m.Id, false, effect?.Action ?? 0, effect?.MinionType ?? Poe2Gems.NoMinionType);
    }

    // The entries of a skill that goes off, or of one minion that does not come back.
    private void Undeploy(Func<(uint SkillId, uint ObjectId, bool Waiting, ushort Action, int Type), bool> which)
    {
        foreach (uint number in _deployed.Where(d => which(d.Value)).Select(d => d.Key).ToList()) _deployed.Remove(number);
    }

    /// <summary>A minion whose variety attacks from this far or farther (MaximumAttackDistance, cells) is ranged: the
    /// Skeletal Sniper, Arsonist and mages (80); it attacks from up to <see cref="MinionRangedReach"/> with a clear line,
    /// and its hit lands after the shot's flight at <see cref="MinionShotCellsPerSecond"/> (ours).</summary>
    public const int RangedMinionDistance = 30, MinionRangedReach = 40;
    public const double MinionShotCellsPerSecond = 80;

    private static bool InCone((int X, int Y) from, (int X, int Y) aim, double aimLength, (int X, int Y) cell, double range)
    {
        double dx = cell.X - from.X, dy = cell.Y - from.Y, d = Math.Sqrt(dx * dx + dy * dy);
        if (d > range) return false;
        // At the player's feet: 8 cells, as the server's cell of the player can be a few off the client's (a corpse right
        // under the player was not raised with 3, live 2026-11-29).
        if (d <= UnearthFeetRadius || aimLength == 0) return true;
        // Near where the player aimed (the cone alone still left corpses by the cursor, live 2026-11-29).
        double ax = cell.X - from.X - aim.X, ay = cell.Y - from.Y - aim.Y;
        if (ax * ax + ay * ay <= UnearthAimRadius * UnearthAimRadius) return true;
        double cos = (dx * aim.X + dy * aim.Y) / (d * aimLength);
        return cos >= Math.Cos(UnearthHalfAngle * Math.PI / 180);
    }

    // The k-th minion dies (life 0 plays its death); its body stays. Impaled on an offering's spike it falls only with that.
    internal IEnumerable<byte[]> Unsummon(int k, double now, bool impaled = false)
    {
        var m = _minions[k];
        _holyLinks.Remove(m.Id);
        if (m == _ridden) foreach (var msg in EndRide(now)) yield return msg;
        _tended.Remove(m.Id);
        _minions.RemoveAt(k);
        if (m.Contagion is not null) foreach (var msg in RemoveBuff(m.Id, ContagionCarrierBuff)) yield return msg;
        if (!impaled) yield return InstanceCombatPoe2.LifeUpdate(m.Id, 0);
        if (m.Shade is not null)
        {
            foreach (var msg in ShadeGone(m, now)) yield return msg;
            yield break;
        }
        if (m.Persistent && _activePersistent.Values.Any(a => a.SkillId == m.SkillId))
        {
            foreach (var (number, d) in _deployed.Where(d => d.Value.ObjectId == m.Id).ToList()) _deployed[number] = d with { Waiting = true };
        }
        else Undeploy(d => d.ObjectId == m.Id);
        // A persistent minion comes back after its resummon time (InstanceSessionPoe2.MinionSkills.cs).
        if (m.Tamed is not null && m.Life <= 0 && GroundEffectsEnabled)
            foreach (var msg in TamedGrounds(m, true, now)) yield return msg;
        MinionDied(m, now);
        CompanionBurst(m, now);
        foreach (var msg in CurseOfDeadTotem(m, now)) yield return msg;
        foreach (var msg in SupportsOnMinionDeath(m, now)) yield return msg;
        foreach (var msg in HuskCloud(m, now)) yield return msg;
        if (m.Illusion is { } leaves)
        {
            if (m.Life <= 0) leaves(now);
            yield return RemoveWorldObject(m.Id);
            yield break;
        }
        // A Living Lightning leaves no corpse (its .ot deletes the object at the end of its death animation).
        if (m.Bolts is not null || m.Demon || m.Toad || m.SwarmReach > 0)
        {
            _removals.Add((now + LivingLightningGoneSeconds, m.Id));
            yield break;
        }
        if (m.TotemRadius > 0 || m.Spike is not null)
        {
            foreach (var msg in SpikeGone(m, now)) yield return msg;
            foreach (var msg in TawhoasVengeance(m, now)) yield return msg;
            _removals.Add((now + TotemBodySeconds, m.Id));
            yield break;
        }
        if (!impaled) foreach (var msg in LeaveCorpse(m, now)) yield return msg;
    }

    private IEnumerable<byte[]> LeaveCorpse(Minion m, double now)
    {
        _minionCorpses.Add((m.Id, MinionCell(m, now), m.Persistent, Poe2SkillKinds.IsSkeleton(m.Monster.VarietyId) ? m.SkillId : 0, m.Monster.Variety?.Pushiness ?? 0));
        while (_minionCorpses.Count > MinionCorpseLimit)
        {
            yield return RemoveWorldObject(_minionCorpses[0].Id);
            _minionCorpses.RemoveAt(0);
        }
    }
}
