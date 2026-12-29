using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Player attack skills from their gems' data (K2; <see cref="AttacksPoe2"/>): strikes, slams, projectiles with pierce,
/// fork and chains, falling arrows, jumps, charges and escapes, the crossbow's ammo, and the stun their hits build up on the
/// monsters. A gem without the attack data (an older gems.json: no "skillTypes") keeps the earlier paths (wave 30
/// follow-up: <see cref="BeginAreaAttack"/>, the single hit of <see cref="BeginAttack"/>).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The gem behind a skill id (InstanceGemsPoe2.GemSkillId(slot)), its level's combat values with its supports applied and the
    // supports' values; null for the other skills.
    internal (Poe2Gems.Gem Gem, Poe2Gems.Combat? Combat, IReadOnlyList<Poe2Gems.Support> Supports)? GemAttackOf(uint skillId)
    {
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        if (DefaultStrike(skillId) is { } strike) return (strike, GemCombat(skillId), []);
        if (skillId == Poe2StartingSkills.WeaponAttackId)
            return GemOf(skillId) is { } own ? (own.Gem, InstanceGemsPoe2.AtItsSpeed(own.Gem, own.Gem.At(own.Level)?.Combat, InstanceGemsPoe2.Supported(own.Gem.At(own.Level)?.Combat, GemModifiers(skillId))), []) : null;
        if (skillId == Poe2StartingSkills.WeaponGrantedSkillId && ThrowGem is { } thrown) return (thrown, GemCombat(skillId), InstanceGemsPoe2.SupportValues(SupportsOf(byte.MaxValue - 3)).ToList());
        if (ModSkillGem(skillId) is { } granted) return (granted.Gem, GemCombat(skillId), InstanceGemsPoe2.SupportValues(SupportsOf(granted.Slot)).ToList());
        if (slot >= InstanceGemsPoe2.GemSlotCount || !_gems.TryGetValue((byte)slot, out var g))
            return null;
        var supports = InstanceGemsPoe2.SupportValues(SupportsOf((byte)slot)).ToList();
        // As the record has it: with the player's own attack speed and area, not the supports' alone.
        return (WithSupportQuality(g.Gem, (byte)slot), GemCombat(skillId), supports);
    }

    /// <summary>
    /// How many projectiles a gem attack fires: when its record carries the count (<see
    /// cref="Poe2SkillRecordStats.PlayerProjectileStats"/>, the main stat set fires projectiles), the client's volley count
    /// over the same stats (<see cref="Poe2ProjectileCount.Volley"/>, an attack, Character.ot's innate minimum of one) with
    /// the compatible supports' <c>number_of_additional_projectiles</c>; else the hit's own count as before.
    /// </summary>
    internal int AttackProjectileCount(uint skillId, int hitProjectiles, ushort sequence, uint? caster = null)
    {
        // Also the bow's own attack, which has no slot.
        if (!Poe2SkillRecordStats.AdditionalCount || GemOf(skillId) is not { } g) return hitProjectiles;
        var stats = SkillCooldownPoe2.SkillStats(g.Gem, g.Level);   // GemOf's level has the items' and the supports' in it
        var flags = g.Gem.Effect.Sets is [var set, ..] ? set.Flags : null;
        if (!Poe2SkillRecordStats.FiresProjectiles(stats, flags)) return hitProjectiles;
        int additional = SupportsPoe2.Modifiers(g.Gem, SupportsPoe2.Compatible(g.Gem, SupportsOf(g.Slot)), SkillPlayerStats()).AdditionalProjectiles + SealProjectiles(skillId) + BountyProjectiles(skillId);
        // The Darkness an Ambushing use expended counts with the additional ones, before the finals (0x141cf7bf0).
        if (_ambushing.Contains(skillId) && _darknessUsed.TryGetValue(skillId, out int darkness))
            additional += darkness * (stats?.GetValueOrDefault("num_additional_projectiles_per_darkness_consumed") ?? 0);
        bool dual = MainHandUsable && OffHandUsable(skillId);
        var extra = new Dictionary<string, int> { ["number_of_additional_projectiles"] = additional, [Poe2PassiveStats.DualWielding] = dual ? 1 : 0 };
        var view = Poe2ProjectileCount.RecordView(Poe2ProjectileCount.Stats(stats, flags, g.Gem.Effect.Types, extra), innateMinimum: true);
        var mine = GemModifiers(skillId);
        int moving = TwoMoreWhileMoving(g.Gem);
        var (extraArrows, doubled) = Poe2ProjectileCount.RolledVolley(Poe2ProjectileCount.ExtraChance(SkillPlayerStats(), g.Gem.Weapons is [6]),
            mine.Stat(Poe2ProjectileCount.TwoMoreChance) + moving, mine.Stat(Poe2ProjectileCount.MergingDoubles), sequence, caster ?? PlayerId, mine.Stat(Poe2ProjectileCount.DaggerDoubles));
        // Twice as many with a weapon in each hand (Molten Blast) is in the view (CombinedFinal); the hands take turns (ThrowerOf).
        int volley = Math.Max(1, Poe2ProjectileCount.Volley(view, Poe2ProjectileCount.KindOf(g.Gem.Effect.Types)));
        int fired = volley + extraArrows + (_minionArrows.Sequence == sequence ? _minionArrows.Count : 0);
        // "Bow Rain Skills fire {0}% increased number of Projectiles", then "chance to double" (0x141d78bb1, 0x141d78848), cut to a whole number.
        if (g.Gem.Effect.Is("Bow") && g.Gem.Effect.Is("Rain")) fired = (int)((100 + mine.Stat(Poe2ProjectileCount.BowRainArrows)) / 100f * fired);
        return doubled ? fired * 2 : fired;
    }

    // "Projectile Attacks have a {0}% chance to fire two additional Projectiles while moving" (0x14278e8cd).
    private int TwoMoreWhileMoving(Poe2Gems.Gem gem) => gem.Is("Attack") && Poe2PassiveStats.Enabled
        && S(PassiveStatBag(), "projectile_attacks_%_chance_to_fire_2_additional_projectiles_while_moving") is > 0 and var chance && PlayerStateLocked("is_moving", observationTime) != 0 ? chance : 0;

    // Ammo Conservation; "Bolts fired by Crossbow Attacks have {0}% chance to not expend Ammunition if you've Reloaded Recently"
    // (0x1427a5413): one sum.
    private bool KeepsBolt(uint skillId, double now) => Roll(GemModifiers(skillId).Stat("crossbow_attack_%_chance_to_not_consume_ammo")
        + (_reloadedAt.Values.Any(at => at <= now && now - at < RecentlySeconds) ? S(CombatStatsLocked(now), "crossbow_attack_%_chance_to_not_consume_ammo_if_reloaded_recently") : 0));

    // How many projectiles a shot fires that is not the action of its gem's own effect (a crossbow's bolts, a mirage's attack): its own
    // number and what the supports and the player add to it, as the client counts them.
    private int ShotCount(AttackUse use, int own, uint? caster = null)
    {
        if (!Poe2SkillRecordStats.AdditionalCount) return own;
        var stats = SkillCooldownPoe2.SkillStats(use.Gem, GemOf(use.SkillId)?.Level ?? 1);
        var flags = use.Gem.Effect.Sets is [var set, ..] ? set.Flags : null;
        int Count(int additional) => Poe2ProjectileCount.Volley(Poe2ProjectileCount.RecordView(Poe2ProjectileCount.Stats(stats, flags, use.Gem.Effect.Types,
            additional == 0 ? null : new Dictionary<string, int> { ["number_of_additional_projectiles"] = additional }), innateMinimum: true), Poe2ProjectileCount.KindOf(use.Gem.Effect.Types));
        int added = use.Modifiers.AdditionalProjectiles;
        var (extra, doubled) = Poe2ProjectileCount.RolledVolley(Poe2ProjectileCount.ExtraChance(SkillPlayerStats(), use.Gem.Weapons is [6]),
            use.Modifiers.Stat(Poe2ProjectileCount.TwoMoreChance) + TwoMoreWhileMoving(use.Gem), use.Modifiers.Stat(Poe2ProjectileCount.MergingDoubles), use.Sequence, caster ?? PlayerId,
            use.Modifiers.Stat(Poe2ProjectileCount.DaggerDoubles));
        return (Math.Max(1, own + (added == 0 ? 0 : Count(added) - Count(0))) + extra) * (doubled ? 2 : 1);
    }

    /// <summary>Whether the server refuses a use of the skill: a gem attack whose weapon requirement the main hand does not
    /// meet (Lightning Arrow without a bow, Rolling Slam without a mace). The client greys it; a use that still comes gets
    /// no echo and costs nothing.</summary>
    private bool AttackRefused(uint skillId, double now)
    {
        // With a trap tool in hand her ACT has no blow: the client plays such an action without a clip, never ends it and starts nothing after it.
        if (skillId == Poe2StartingSkills.PunchId && MainHand?.ClassName == "TrapTool") return true;
        if (GemAttackOf(skillId) is not { } g) return HandsRefuse(skillId);
        // Nor does the client throw Weaver's Trap without a socketed trap that has a use left (0x141ca3eb0, 0x141ca3030).
        if (g.Gem.Effect.Id == TrapsPoe2.Weaver && !SocketedTraps(skillId).Any(id => AttackCast(id, now) is { } trap && _skillCooldowns.UsesLeft(id, CooldownOf(trap), now) > 0)) return true;
        if (AmmoRefused(skillId)) return true;
        if (CadenceDisabled(skillId, observationTime)) return true;
        if (Combo(skillId, now) < ComboNeeded(skillId) && FurtherUses(skillId, now) == 0) return true;
        // A trap the server does not have is not thrown either: it would lie there and do nothing.
        if (g.Gem.Is("ThrowsTrap") && !TrapsPoe2.Throws(g.Gem.Effect.Id)) return true;
        // An attack of its own way (Blade Plunge, Flame Breath) needs its weapon as the others do.
        if (AttacksPoe2.ShapeOf(g.Gem, g.Combat) is null && !(g.Gem.Is("Attack") && Skills.Find(g.Gem.Effect.Id) is not null)) return HandsRefuse(skillId);
        if (g.Gem.Effect.Is("CrossbowAmmoSkill") && NoAmmo(MainHandBase)) return true;
        var skill = _player.Skills?.FirstOrDefault(s => s.Id == skillId);
        int wieldable = skill is null ? 0 : AttackPoe2.WieldableOf(skill);
        if (!AttacksPoe2.HandsAllow(g.Gem, wieldable, OffHand?.Wieldable ?? 0)) return true;
        // A shield skill's weapon is the shield, which only the off hand holds.
        if (g.Gem.Is("ShieldSkill") && OffHand?.Wieldable is int shield && AttacksPoe2.WeaponAllows(g.Gem, shield)) return false;
        if (HollowPalm && HollowPalmPoe2.Fits(g.Gem)) return false;
        if (ProjectilesBarred(g.Gem)) return true;
        return !AttacksPoe2.WeaponAllows(g.Gem, wieldable) && !(g.Gem.Is("Grenade") && Poe2PassiveStats.GrenadeWith(PassiveStatBag(), wieldable)) && !FeralAllows(g.Gem, wieldable) && !AsMaceUnarmed(g.Gem);
    }

    /// <summary>Whether a skill without a blow of its own is refused too when no hand fits it, as the client greys it
    /// (<c>Game_POE2_HANDS_NEEDED=0</c>: only attacks are).</summary>
    public static bool HandsNeeded { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HANDS_NEEDED") != "0";

    private bool Strikes(uint skillId) => GemAttackOf(skillId) is { } g && AttacksPoe2.ShapeOf(g.Gem, g.Combat) is not null;

    // Fortifying Cry without a shield, Walking Calamity without a talisman: no weapon set it may be used with takes it.
    private bool HandsRefuse(uint skillId) => HandsNeeded && InstanceGemsPoe2.IsGemSkill(skillId) && GemOf(skillId)?.Gem is { Weapons.Count: > 0 } gem
        && !(SkillKind(skillId) is { } k && IsPersistent(k.Info)) && SetForSkill(skillId) is null && !FeralAllows(gem, WieldedClass()) && !AsMaceUnarmed(gem);

    // A hit of an attack skill on its way: it lands at At, on the live monster Target when it is still within Reach cells
    // of the player (a strike on a target), else on the monsters within Radius cells of Centre (the nearest one only when
    // Single). Carry, when set, is where the action has taken the player by then.
    private sealed record SkillHit(double At, (int X, int Y) Centre, int? Target, double Radius, bool Single, int Minimum,
        int Maximum, int Stun, (int X, int Y)? Carry, double Reach, double? Released = null, AttackUse? Use = null, int Set = 0,
        bool Rain = false, PlayerSwing? Swing = null)
    {
        // The action's clone whose arrow comes down here (a rain's), as the client numbers them.
        public byte ArrowClone { get; init; } = InstanceSkillsPoe2.FirstDetachedClone;
        // The area is all within the radius of this line, not of the centre.
        public ((int X, int Y) From, (int X, int Y) To)? Line { get; init; }

        // The area is a square turned along this way, its half side the radius; and whom the use's hits have struck, each once.
        public (double X, double Y)? Square { get; init; }
        public HashSet<int>? Once { get; init; }
        // The area is what lies this far (radians) to either side of the way from the centre.
        public ((int X, int Y) Way, double Half)? Cone { get; init; }
        // One pattern of a swing that strikes with each of them.
        public PatternHits? Pattern { get; init; }
        // When a grenade comes down where it will burst.
        public double? Down { get; init; }
        // The clip rolls the player on, past the place too when it is near: the area lies at most so far from where he then stands, towards
        // the place (inferred: the clip has him turn to it again before each blow, its events start_target_update).
        public ((int X, int Y) Place, double Cells)? RolledTo { get; init; }
        // The clip carries the player on before the blow, and the area with him: by how far, or (Strikes) where it then lies.
        public ContactCell? Carried { get; init; }
        public Func<(int X, int Y), (int X, int Y)>? Strikes { get; init; }
        // Where he stood as the swing began: whom it would have struck from there, it strikes too, for his clip may carry him past one beside him. Ours: the
        // client's code only says that the area lies ahead of where he stands at the contact, and no film shows one he has passed.
        public (int X, int Y)? Began { get; init; }
        // Its set stands in the main one's place (an enraged Furious Slam), and the Rage it pays as it lands.
        public bool Leads { get; init; }
        public int Rage { get; init; }
        // It is one of Cross Slash's two (InstanceSessionPoe2.CrossSlash.cs).
        public Gouges? Gouges { get; init; }

        // Whether what follows the skill's main hit follows it.
        public bool Main => Use is { } use && (Leads || Set == use.SetOfHit(0));
    }

    // How far the player has come from the start of his swing until its contact, taken once: the later waves of a slam go on from there.
    private sealed class ContactCell((int X, int Y) from)
    {
        private (int X, int Y)? _way;
        public (int X, int Y) Way((int X, int Y) stands) => _way ??= (stands.X - from.X, stands.Y - from.Y);
    }

    // A slam strikes ahead of the cell he stands on at the contact, not of the one its swing began on (0x141e94fe0 -> 0x1420fe960 -> 0x1420fe630).
    private void StrikeFromTheContact(int first, (int X, int Y) from, bool each = false)
    {
        var carried = new ContactCell(from);
        for (int k = first; k < _skillHits.Count; k++) _skillHits[k] = _skillHits[k] with { Carried = each ? new(from) : carried, Began = each || k == first ? from : null };
    }

    private bool WithHim(bool added, int first, (int X, int Y) from)
    {
        if (added) StrikeFromTheContact(first, from);
        return added;
    }

    private SkillHit WhereItLands(SkillHit due)
    {
        if (due.RolledTo is var (place, cells) && Walk.Cell(due.At) is var rolled) return due with { Centre = Toward(rolled, (place.X - rolled.X, place.Y - rolled.Y), cells) };
        if (due.Strikes is { } strikes) return due with { Centre = strikes(Walk.Cell(due.At)) };
        if (due.Carried?.Way(Walk.Cell(due.At)) is not var (x, y) || (x, y) == (0, 0)) return due;
        return due with { Centre = (due.Centre.X + x, due.Centre.Y + y), Line = due.Line is var (a, b) ? ((a.X + x, a.Y + y), (b.X + x, b.Y + y)) : null };
    }

    private readonly List<SkillHit> _skillHits = [];

    // Whom the hit that is landing meets: a further dash of its use goes to another ("other Primed targets", "other Cullable targets").
    // Killing Palm's class goes through all it struck, not the clicked one alone (0x141d5b320), so each of them may call for it.
    private List<int> _swingMeets = [];

    // A projectile of an attack (an arrow, a bolt, a thrown spear): it leaves (X, Y) at Release along (Ux, Uy), flies
    // Length cells, strikes the live monsters it passes (each once), pierces PierceLeft more, then chains ChainsLeft
    // times to the nearest monster not struck yet (its supports may split, fork or chain it: InFlight, ForkedInFlight, ArrowChains); a hit with a Radius also hits the monsters round the one struck.
    private sealed class SkillProjectile
    {
        public double X, Y, Ux, Uy, Release, Flown, Length, Radius;
        // It has left her hand and flies from the next beat on (ArrowsOnBeats).
        public bool Waits;
        // Where the player faced at its release (radians, from +x to +y).
        public double Facing;
        public int PierceLeft, ChainsLeft, Minimum, Maximum, Stun;
        // The use and the stat set it is of; the main shot's impact brings the gem's further sets (AttackFollowUps). Lands:
        // it comes down at the end of its flight.
        public AttackUse? Use;
        public int Set;
        public bool Follows, Lands;
        public bool Explodes;   // where it lands and at whom it meets before (InstanceSessionPoe2.OilBarrage.cs)
        public int Pellets;   // how many a burst bolt fires together (InstanceSessionPoe2.Bolts.cs); 0 for the others
        // Sent out by a tornado, and by which: it is not copied again, but for a vortex's by another vortex (TornadoAt).
        public bool Copied;
        // It has passed a Flame Wall (InstanceSessionPoe2.FlameWallShots.cs).
        public bool FlameWalled;
        public AttackUse? Energised;   // by which Voltaic Barrier it passed (InstanceSessionPoe2.VoltaicBarrier.cs)
        public readonly HashSet<uint> Conduits = [];                     // those it has passed (InstanceSessionPoe2.ThrownWeapons.cs)
        public Func<(int X, int Y), double, IEnumerable<byte[]>>? Ends;   // what its end sets off
        public GroundTornado? CopiedBy;
        // How far it had flown before this leg (a fork, a chain).
        public double Before;
        // It pierced a target whose armour is fully broken; it flies back to the player (TurnsBack).
        public bool PiercedBroken, Returning;
        // Its hit set off the gem's further sets: the wall behind does not again.
        public bool Burst;
        // The Surges that suffuse it (InstanceSessionPoe2.UniqueWeaponSurges.cs).
        public List<int>? Surges;
        public bool FromPlayer = true;
        // It is on a leg that a chain began: no new projectile, so nothing is asked in the cell it begins in (Poe2Projectiles.StartTouches).
        public bool Turned;
        // Death's Dagger: it goes on from each Deathtouched enemy, to another one before any other (InstanceSessionPoe2.AssassinSkills.cs).
        public bool Hunts;
        // The monster the use named, and this arrow's place in its volley: at the release the volley turns to where
        // the monster is then (ReleaseAim, InstanceSessionPoe2.Spells.cs).
        public int? Target;
        public int VolleyIndex, VolleyCount = 1;
        public byte? Clone;      // the action's clone that owns it on the client (HitPlacesPoe2); null for one a fork made
        // The target monster's cell when the attack's action started (AimAtStart; shared by the volley's arrows).
        public StartCell AtStart = new();
        public Spiral? Spiral;   // InstanceSessionPoe2.SpiralVolley.cs
        public bool Whirls;      // InstanceSessionPoe2.WhirlingBlades.cs
        // The volley's hit list: who (and which Lightning Rods and crystals) it does not strike again.
        public VolleyHitsPoe2 Hits = new();
        public HashSet<int> Struck => Hits.Struck;
        // Whom it has hit itself, with its area too: those it hits no second time. The other projectiles of the volley do not know
        // of its area (the client's areas neither ask nor fill the list). That one projectile hits only once is the earlier rule.
        public HashSet<int> Own = [];
        // The pierce, fork and chain budgets with the supports (ProjectileContinuationPoe2); null: PierceLeft and
        // ChainsLeft alone (an ammo shot), as before. It shares Hits.
        public ProjectileContinuationPoe2? Continuation;
        // The use's aimed cell (absolute, after StartAim) and the player's cell then; the volley's release geometry
        // (shared by its arrows), null for the earlier straight lines from the player's cell.
        public (int X, int Y) AimCell, UseFrom;
        public VolleyGeometry? Geometry;
        // The Projectiles row's CollisionRadius (the touch test), the base Projectile.ot's 1 when the row is not known.
        public readonly HashSet<int> Shattered = [];   // by the explosions in its wake
        public int CollisionRadius = Poe2Spells.BaseProjectileCollisionRadius;
        // Its speed (cells a second): the Projectiles row's ProjectileSpeed when the row is known, else ours; with the supports'.
        public double CellsPerSecond = ProjectileCellsPerSecond;
        // The cells of its way (WayPoint), and the way they are of.
        public (double X, double Y, double Ux, double Uy, double Length) LineOf;
        public List<(int X, int Y)>? Line;
    }

    /// <summary>Game_POE2_ARROW_CELLS: a player's projectile meets things in the cells the client steps it through.</summary>
    public static bool ArrowCells { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ARROW_CELLS") != "0";

    // Where a projectile is after `along` cells of its way: the cell the client has stepped it into (Poe2Projectiles.LineCells, the k-th at k / steps of the
    // way, as a spell's: SpellFlyCells). The rounded points of the straight way touch cells beside that line too, and with them targets that the drawn
    // arrow passes.
    private static (double X, double Y) WayPoint(SkillProjectile p, double along)
    {
        if (!ArrowCells || !(p.Length > 0) || !double.IsFinite(p.Length)) return (p.X + p.Ux * along, p.Y + p.Uy * along);
        (int X, int Y) start = ((int)Math.Round(p.X), (int)Math.Round(p.Y));
        var of = (p.X, p.Y, p.Ux, p.Uy, p.Length);
        if (p.Line is null || p.LineOf != of)
            (p.LineOf, p.Line) = (of, Poe2Projectiles.LineCells(start, ((int)Math.Round(p.X + p.Ux * p.Length), (int)Math.Round(p.Y + p.Uy * p.Length))));
        int k = Math.Min(p.Line.Count, (int)Math.Floor(along / p.Length * p.Line.Count + 1e-9));
        return k <= 0 ? start : p.Line[k - 1];
    }

    private static (int X, int Y) WayCell(SkillProjectile p, double along)
    {
        var (x, y) = WayPoint(p, along);
        return ((int)Math.Round(x), (int)Math.Round(y));
    }

    /// <summary>An attack gem's projectile speed in cells a second: its Projectiles row's ProjectileSpeed (world units a
    /// second, <see cref="Poe2Spells.ProjectileSpeeds"/>) when the row is known by the effect's name, else
    /// <see cref="ProjectileCellsPerSecond"/> (ours, Chaos Bolt's wand row).</summary>
    public static double AttackProjectileSpeed(string effectId) =>
        Poe2Spells.ProjectileSpeeds.TryGetValue(effectId, out int speed) ? speed / UnitsPerCell : ProjectileCellsPerSecond;

    // Molten Blast's: its row's speed over molten_blast_projectile_speed_as_%_of_attack_time of the attack time in seconds
    // (0x141f91e60, in the place of the plain row's speed, 0x141d0b690); its shards get the same number (0x141f91c52). Null for every other skill.
    private static double? ByAttackTime(AttackUse use) =>
        use.Seconds > 0 && use.Value(0, "molten_blast_projectile_speed_as_%_of_attack_time") is > 0 and var percent
            ? AttackProjectileSpeed(use.Gem.Effect.Id) / (use.Seconds * percent / 100) : null;

    /// <summary>1.0's arrow_speed_+% and projectile_speed_+%.</summary>
    internal const uint ArrowSpeedStat = 0x124;
    internal static uint ProjectileSpeedStat => 0x56bu;

    // The projectile speed of a skill's supports and of the player, as the client folds them into projectile_speed_+%
    // (0x142716200 the increases, 0x1427167d0 the finals), at least 1 % (0x141c506c0).
    private double ProjectileSpeedFactor(uint skillId) => SpeedFactor(GemModifiers(skillId));

    internal static double SpeedFactor(SkillModifiers m) => m.SkillTypes.Contains("FixedSpeedProjectile") ? 1 : Math.Max(0.01, m.ProjectileSpeedMultiplier);

    // A projectile attack that hits nothing in flight (GroundShot's two kinds), as an area at the ground where it comes
    // down: at the aim; an arrow at most the 150 cells the client flies any (0x141b1ba30), a grenade RangedAttackRange (ours). A ProjectileNoCollision + GroundTargetedProjectile shot lands when
    // its flight there ends (its speed, AttackProjectileSpeed); a grenade (Grenade + DetonatesAfterTime) bursts
    // base_skill_detonation_time after the release (its bounces, ballistic_projectiles_always_bounce, are not ported: it
    // bursts where it first comes down). Each hit of the level is an area of its radius there. False for other skills.
    private bool GroundShot(AttackUse use, Poe2Gems.Gem gem, IReadOnlyList<Poe2Gems.Hit> hits, AttackPoe2 weapon, (int X, int Y) from,
        (int X, int Y) aim, double contact, double seconds, HashSet<(int X, int Y)>? sought = null)
    {
        var effect = gem.Effect;
        bool ground = gem.Is("ProjectileNoCollision") && gem.Is("GroundTargetedProjectile") && !gem.Is("Jumping");
        bool grenade = gem.Is("Grenade") && gem.Is("DetonatesAfterTime");
        if (!ground && !grenade) return false;
        var centre = Toward(from, aim, grenade ? AttackPoe2.RangedAttackRange : (int)Poe2MonsterVolley.DefaultRangeCells);
        bool planned = grenade && use.Modifiers.Stat(OnlyByDetonators) != 0;
        double at, flown = contact + Distance(from, centre) / (AttackProjectileSpeed(effect.Id) * ProjectileSpeedFactor(use.SkillId));
        if (grenade)
        {
            int fuse = effect.Sets is { Count: > 0 } sets ? sets[0].Stats.GetValueOrDefault("base_skill_detonation_time") : 0;
            // grenade_fuse_duration: its own and the skills' detonation time in one sum.
            // Explosive Fervour: "makes Grenades explode on any impact".
            at = planned || Fervour(contact) ? flown : contact + FuseMs(use.Modifiers, fuse, Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "grenade_fuse_duration_+%") : 0) / 1000.0;
            use = use with { Detonates = true };
            _grenadesFiredAt[effect.Hash] = contact;
        }
        else at = flown;
        // "Grenades have {0}% chance to activate a second time", of the supports (Payload) and of the player: each rolls it at its explosion
        // (0x141d3fb12, seeded as the volley's rolls with its own clone index), and bursts again half a second later (its +0x7fc).
        int again = grenade ? use.Modifiers.Stat(Poe2PassiveStats.ExplodeTwice) : 0;     // the player's in it (Poe2PassiveStats.SkillStats)
        byte clone = InstanceSkillsPoe2.FirstDetachedClone;
        foreach (var lands in SalvoPoints(use, GroundPoints(use, hits, from, centre, seconds), from, aim, contact))
        {
            // A missile that goes to a bolt or an arrow lands there after its own way.
            double down = effect.Id == MagneticSalvo ? contact + Distance(from, lands) / (AttackProjectileSpeed(effect.Id) * ProjectileSpeedFactor(use.SkillId)) : at;
            bool twice = again > new Poe2TinyMt(use.Sequence, clone++, PlayerId, 0, 0, 0, 0, 0).Range(0, 99);
            if (planned)
            {
                _plannedGrenades.Add(new(use, hits, weapon, lands, down, contact, twice));
                continue;
            }
            if (grenade && effect.Id == OilGrenade && flown < at) BurstOnImpact(use, lands, flown);
            foreach (double bursts in twice ? new[] { down, down + SecondBlastSeconds } : [down])
            {
                AddAreaHits(use, hits, weapon, bursts, lands, null, contact, grenade ? Math.Min(flown, at) : null);
                if (grenade) ScheduleAction(bursts, t => LeaveScraps(lands, t));
            }
        }
        if (sought is not null) SeekFragment(use, centre, at, sought);
        return true;
    }

    private const double SecondBlastSeconds = 0.5;

    // Where each arrow of a ground shot comes down: the points of the client's fan (Poe2Projectiles.Fan), at the aim's distance.
    private IReadOnlyList<(int X, int Y)> GroundPoints(AttackUse use, IReadOnlyList<Poe2Gems.Hit> hits, (int X, int Y) from, (int X, int Y) centre, double seconds)
    {
        int count = use.InTurn ? 1 : AttackProjectileCount(use.SkillId, hits.Count > 0 ? hits[0].Projectiles : 1, use.Sequence);
        if (count <= 1) return [centre];
        var geometry = AttackVolleyGeometry(use.Gem.Effect, seconds, use.Modifiers);
        float facing = Poe2Projectiles.Facing(from, centre) ?? 0f;
        if (Poe2Projectiles.Fire(from, centre, geometry.Contact, facing, geometry.Stats, ReleaseSeed(use.Sequence)) is not { } release) return [centre];
        return [.. Poe2Projectiles.Fan(release, count, geometry.Fan).Select(Poe2Projectiles.CellOf)];
    }

    // An attack volley's release as the client's (Poe2Projectiles.Fire and Fan), computed once at its release.
    private sealed class VolleyGeometry(Poe2Projectiles.ReleaseStats stats, (float X, float Y)? contact, Poe2Projectiles.FanStats fan)
    {
        public Poe2Projectiles.ReleaseStats Stats { get; } = stats;
        public (float X, float Y)? Contact { get; } = contact;
        public Poe2Projectiles.FanStats Fan { get; } = fan;
        public bool Done;
        public Poe2Projectiles.Release? Release;
        public Poe2Projectiles.Point[]? Points;
    }

    private readonly List<SkillProjectile> _skillProjectiles = [];

    /// <summary>The chains each projectile in flight has left, and the projectiles that a fork made (tests).</summary>
    internal IReadOnlyList<int> ArrowChains => [.. _skillProjectiles.Select(p => p.Continuation?.ChainsLeft ?? p.ChainsLeft)];
    internal IReadOnlyList<int> ArrowPierces => [.. _skillProjectiles.Select(p => p.Continuation?.PiercesLeft ?? p.PierceLeft)];
    internal IReadOnlyList<int> ArrowForks => [.. _skillProjectiles.Select(p => p.Continuation?.ForksLeft ?? 0)];
    internal int ForkedInFlight => _skillProjectiles.Count(p => p.Continuation is { Forked: true });
    // Whether the weapon in hand can use this crossbow ammo skill but its load is not done yet. The load goes on when
    // another action or a weapon swap takes its place as the player's action.
    private bool LoadingAmmo(uint skillId, double now) =>
        _reloadedAt.TryGetValue(skillId, out double ready) && now < ready && !AttackRefused(skillId, now);

    /// <summary>A strike's area round its target when the data gives none (cells, ours): the bodies and the estimates' error.</summary>
    public const double StrikeRadius = 1.5;

    /// <summary>
    /// Starts an attack skill of a gem: the use of <paramref name="skillId"/> with the main hand's <paramref
    /// name="weapon"/>, on <paramref name="monster"/> or at <paramref name="aim"/> (relative to the player). False for a
    /// skill this model does not take (not a gem attack, or a gem without the attack data): the caller's older path goes
    /// on. A refused weapon is handled (true) and does nothing.
    /// </summary>
    private bool BeginSkillAttack(uint skillId, AttackPoe2 weapon, int? monster, (int X, int Y) aim, double now, bool inPlace = false)
    {
        if (GemAttackOf(skillId) is not { } g || AttacksPoe2.ShapeOf(g.Gem, g.Combat) is not { } shape)
        {
            _stormMessages.AddRange(GainTailwind(skillId, now));   // the plain attack
            return false;
        }
        if (AttackRefused(skillId, now)) return true;
        BeginUse(now, skillId);
        if (monster is null && g.Gem.Effect.Id == FlickerStrike) monster = FlickerTarget(Walk.Cell(now), FlickerReach(GemModifiers(skillId), FirstFlickerCells), new Dictionary<int, int>(), now);
        if (_timedEnd is null && BeginTimed(skillId, g.Gem, weapon, g.Combat, monster, aim, now)) return true;
        ChannelLetGo(skillId, now);
        if (_timedEnd is null && BeginCharge(skillId, g.Combat, weapon, monster, aim, now)) return true;
        // One of the further uses a met requirement gives spends none.
        if (ComboNeeded(skillId) > 0 && TakeFurtherUse(skillId, now)) _comboSpent.Remove(skillId);
        else
        {
            if (ComboMost(skillId) is > 0 and var expended)
            {
                ComboSpent(Combo(skillId, now), now);
                int spends = Math.Min(expended, Combo(skillId, now));
                _stormMessages.AddRange(TailwindOfCombo(spends, skillId, now));
                // Martial Adept, "{0} second to current Energy Shield Recharge delay per Combo expended when using Skills".
                _lastHitAt += spends * BagStat("add_X_ms_to_energy_shield_recharge_delay_per_combo_spent") / 1000.0;
            }
            ExpendCombo(skillId, now);
        }
        int comboSpent = _comboSpent.GetValueOrDefault(skillId);
        bool recall = RecallsHammer(skillId, now);       // Forge Hammer (InstanceSessionPoe2.WarriorHammer.cs)
        var stands = Walk.Cell(now);
        bool divine = TakeFragment(g.Gem, g.Combat, stands, monster is int leapt ? MonsterCell(leapt, now) : (stands.X + aim.X, stands.Y + aim.Y), now);
        SkillCastPoe2? later = null;                     // its use is spent in the swing (InstanceSessionPoe2.Cooldowns.cs)
        if (!recall && !divine && AttackCast(skillId, Math.Max(now, _attackFreeAt)) is { } spent && !(Fervour(now) && g.Gem.Is("Grenade")))
        {
            if (shape != AttackShapePoe2.Ammo && _timedEnd is null && SpendsUseLater(g.Gem.Effect) && CooldownOf(spent).HasCooldown) later = spent;
            else StartCooldown(spent);
        }
        GrenadeUsed(skillId, g.Gem, now);
        if (_timedEnd is { Perfect: true }) PerfectlyTimed(now);
        _attackSkillInFlight = skillId;   // wave 95: its hits' kills and stuns give that skill's charges
        var combat = g.Combat;
        var from = Walk.Cell(now);
        if (monster is int m)
        {
            var at = MonsterCell(m, now);
            aim = (at.X - from.X, at.Y - from.Y);
            Provoke(m);
        }
        bool ammo = shape == AttackShapePoe2.Ammo;
        var gem = g.Gem;
        // A projectile attack aimed at the player's own cell goes where the projectile action's start sends it (StartAim,
        // InstanceSessionPoe2.Spells.cs); a crossbow's ammo shot keeps the earlier rule (its shot effect's flags are not
        // in the gem's sets).
        bool gemProjectile = shape == AttackShapePoe2.Projectile;
        if (gemProjectile && monster is null && aim == (0, 0) && OwnCellAim && ProjectileGeometry && !g.Gem.Effect.Is("Rain"))
        {
            var moved = Poe2Projectiles.OwnCellAim(from, ReleaseSeed(UpcomingSequence(PlayerId)));
            aim = (moved.X - from.X, moved.Y - from.Y);
        }
        bool finalBolt = false;
        int fired = 1;
        double emergency = 1;
        _emergencyShot = false;
        if (ammo)
        {
            if (combat?.Shot is not { } shot) return true;
            if (Loads(skillId))
            {
                LoadAmmo(skillId, g.Gem, now);
                return true;
            }
            _shotFired = skillId;
            // "Fire all loaded bolts into the sky".
            fired = shot.Id == CrossbowRainPoe2.Hailstorm ? Math.Max(1, _bolts[skillId]) : 1;
            if (now >= _boltsKeptUntil && now >= _freeBolts.GetValueOrDefault(skillId) && !KeepsBolt(skillId, now) && !LifeForLastBolt(skillId, now)) _bolts[skillId] -= fired;
            else TellBolts(skillId);
            _ammunitionFiredAt[skillId] = now;
            finalBolt = _bolts[skillId] <= 0;
            emergency = TakeEmergency(skillId, fired, now);
            combat = InstanceGemsPoe2.Supported(shot.Combat, GemModifiers(skillId));
            // The bolt as the effect it is (InstanceSessionPoe2.Bolts.cs).
            if (BoltOf(skillId, shot) is { } bolt)
            {
                (gem, combat, ammo) = (bolt.Gem, InstanceGemsPoe2.Supported(bolt.Combat, GemModifiers(skillId)), false);
                HeatUp(gem, bolt.Combat, now);
            }
            shape = AttackShapePoe2.Projectile;
        }
        var modifiers = GemModifiers(skillId).Copy();   // this use adds its own
        var (boost, cascades) = CountSlam(g.Gem, TakeAncestralBoost(skillId, g.Gem, modifiers, now));
        // "Ancestrally Boosted Strikes summon two ancestral spirits"; only "Other Ancestrally Boosted Skills have 30% more damage and 25% increased area" (KeywordPopups AncestralBoost).
        bool boostedStrike = boost > 0 && g.Gem.Is("Strike") && !g.Gem.Is("Slam");
        if (boostedStrike) boost = 0;
        bool unique = !ammo && UniqueBoosts(g.Gem, now), called = !ammo && TakeAncestralCall(skillId, modifiers, now),
            finale = !ammo && shape == AttackShapePoe2.Strike && modifiers.Stat(FinalBoosted) != 0 && NextComboStrike(new AttackUse(skillId, gem, combat, weapon, modifiers, ammo), Math.Max(now, _attackFreeAt), now) is { Final: true };
        bool echoes = (unique || called || boostedStrike) && CreatesBells(g.Gem), spirits = (unique || called || finale || boostedStrike) && !echoes && g.Gem.Is("Strike");
        if (boost == 0 && unique && !echoes && !spirits) boost = 1;
        boost *= AncestralBoostEffect();
        int wider = (int)(AncestralBoostArea * boost) + _readiedArea + AreaOfCombo(skillId, modifiers);
        bool vampiric = TakeVampiricBoost(skillId, modifiers, now), vampiricStrike = !ammo && (modifiers.Stat("your_strikes_are_vampirically_boosted") != 0 || TakeVampiricBoost(gem, now));
        var strikeBoost = TakeStrikeBoost(g.Gem, now);
        bool ancestral = boost > 0 || unique || called || spirits || strikeBoost == StrikeBoost.Ancestral || EmbodiesKaom(now) && g.Gem.Effect.Is("Melee") && g.Gem.Effect.Is("Strike"),
            boosted = ancestral || vampiric || vampiricStrike || strikeBoost != StrikeBoost.None;
        if (ancestral) wider += PassiveStatBag().GetValueOrDefault("ancestral_boosted_area_of_effect_+%");
        if (boosted) wider += PassiveStatBag().GetValueOrDefault("boosted_skills_area_of_effect_+%");
        if (wider > 0 && GemOf(skillId) is { } slam)
        {
            modifiers.AreaIncrease += wider;
            combat = InstanceGemsPoe2.AtItsSpeed(slam.Gem, slam.Gem.At(slam.Level)?.Combat, InstanceGemsPoe2.Supported(slam.Gem.At(slam.Level)?.Combat, modifiers));
        }
        var mantra = ammo ? null : TakeMantra(gem);
        int reckoning = ammo ? 0 : TakeReckoning(g.Gem);
        int minion = ammo ? 0 : SacrificeForArrows(g.Gem, now);
        var tempest = ammo ? default : TempestForAttack(gem, combat);
        var (readiedEchoes, echoMore) = ammo ? (0, 1) : TakeEchoes(g.Gem, modifiers, now);
        var use = WithPlayerDamage(new AttackUse(skillId, gem, combat, weapon, modifiers, ammo)
        {
            WeaponSet = _weaponSet, Mantra = mantra, Overgrown = !ammo && _overgrownUse == skillId,
            Aim = aim, Perfect = _timedEnd is { Perfect: true }, Stages = _timedEnd?.Stages, Vampiric = vampiric, VampiricStrike = vampiricStrike, CascadePairs = cascades,
            Hand = _player.Skills?.FirstOrDefault(s => s.Id == skillId)?.HandStats is { } own ? InstanceGemsPoe2.DamageRange(own) : default,
            Boosted = ancestral, AnyBoost = Boosts(boosted, now), ComboSpent = ammo ? 0 : comboSpent, Divine = divine, Bursts = !ammo && _burstingUse == skillId, AfterParry = ammo ? 0 : TakeAfterParry(gem),
            Frenzied = !ammo && TakeFrenzy(gem, skillId, now), Heated = !ammo && TakeHeat(gem, now), PowerCharges = TakePower(gem, skillId, now),
            SpiralCharges = ammo ? 0 : TakeSpiralCharges(gem, skillId, now), IceTips = ammo ? null : TakeIceTips(gem, now),
            Sequence = _timedEnd is null && !_beatGoesOn ? UpcomingSequence(PlayerId) : _clientSequence, FireGain = (_empoweredUse ? _empowerFire : 0) + SpendForgedInFlame(g.Gem, now), ChaosGain = (_empoweredUse ? _empowerChaos : 0) + (mantra?.Chaos ?? 0) + (ammo ? 0 : TakeEndurance(gem, modifiers, now)),
            ColdAdded = _empoweredUse ? _empowerCold : default, ChillsSeconds = _empoweredUse ? _empowerChillsSeconds : 0,
            LightningGain = ChargedShotGain(skillId, modifiers, now) + SpendVolt(skillId, modifiers, now) + tempest.Gain, TempestSplits = tempest.Splits, ColdGain = QuenchCold(skillId),
            // Keep the same chance the client received, even if a later weapon swap changes the skill record before impact.
            TimedSlamChance = modifiers.Stat(InstanceGemsPoe2.AftershockPerQuarter) > 0 && RecordOf(skillId)?.SkillStats?.FirstOrDefault(p => p.Key == InstanceGemsPoe2.AftershockChanceStat).Value is > 0 and var chance ? chance : null,
            Aftershocks = _empoweredUse ? (_empowerAftershocks, _empowerAftershockMore) : default, Way = OpenUseWay(skillId, now), Runic = !ammo && _runicBoosted.Contains(skillId),
            EmpoweredBreaks = _empoweredUse ? _empowerBreaks : 0, EmpoweredDamage = _empoweredUse ? _empowerDamage : 0,
            PhysicalGain = minion, Reckoning = reckoning, Chords = ammo ? default : PlayChord(gem, now), PhysicalAdded = ammo || gem != g.Gem ? 0 : FlaskForArrows(gem),
            Boost = strikeBoost, Spirits = spirits, Echoes = StanceEchoes(modifiers, UpcomingSequence(PlayerId)) + readiedEchoes, EchoMore = echoMore, FinalBolt = finalBolt,
        }, now);
        if (!ammo) _countsEmpowered = use.Empowered ? skillId : 0;
        use = InHand(use, now);
        if (gem.Effect.Is("ActiveBlock")) _shieldAim = aim;
        bool shoots = ammo || gem != g.Gem;   // a crossbow's bolt
        int bolts = shoots ? ShotCount(use, Math.Max(1, combat?.Hits is [var burst, ..] ? burst.Projectiles : 1)) : 0;
        if (SpiralMore(use) is > 1 and var spun) use = Weaker(use, spun) with { More = use.More * spun };
        if (boost > 0) use = Weaker(use, 1 + AncestralBoostDamage * boost) with { More = use.More * (1 + AncestralBoostDamage * boost) };
        if (emergency > 1) use = Weaker(use, emergency) with { More = use.More * emergency };
        if (!ammo) _stormMessages.AddRange(TriggerMirage(use, now));
        _stormMessages.AddRange(GainTailwind(skillId, now));   // from the next use on
        if (!ammo) _stormMessages.AddRange(GainFlame(g.Gem, now));
        if (shape == AttackShapePoe2.Projectile && !gem.Effect.Is("Melee")) use = use with { Surges = TakeSurges(now) };
        IReadOnlyList<Poe2Gems.Hit> hits = combat?.Hits is { Count: > 0 } h ? OwnHits(use, h) : [new Poe2Gems.Hit(0, 0)];
        // The time the client asks the swing's animation for: the hand it picks, at the speed the record carries
        // (InstanceSessionPoe2.PlayerAttackTime.cs).
        var clock = PlayerAttackClock(skillId, weapon, combat);
        if (LeapsByDistance(gem.Effect.Id)) clock = LeapSlamClock(use, clock, aim);
        if (recall)
        {
            var (thrown, faster) = (clock, 1 + use.Value(2, "supplementary_stat_container_attack_speed_+%_final") / 100.0);
            clock = new(thrown.Seconds / faster, hand => thrown.ByHand(hand) / faster);
        }
        if (use.Stages > 0) use = Charged(use);          // Supercharged Slam (InstanceSessionPoe2.WarriorCharge.cs)
        double seconds = clock.Seconds;
        use = use with { Seconds = seconds, Culls = use.Value(0, CullDashes) > 0 ? new() : null };
        double reach = weapon.Projectile ? 0 : (weapon.Range + Math.Max(0, combat?.AddedReach ?? 0)) / UnitsPerCell;
        // On a monster, the reach is where the client's range test holds (PlayerMeleeReach): it walks until then.
        double hitReach = reach + ReachSlack;
        // Also when he does not walk up first: a strike used where he stands hits whom the client's range test holds for.
        if (PlayerClientReach && !weapon.Projectile && shape == AttackShapePoe2.Strike && monster is int near && NeverWalks(gem.Effect)) hitReach = PlayerMeleeReach(skillId, weapon, combat, near);
        double swing = Math.Max(now, _attackFreeAt);
        (int X, int Y)? dashed = null;
        bool falls = FallsFromAfar(use), walked = false;
        // Whirling Blades: its projectiles are thrown from within the hands' reach of the place, as the real client does (2026-12-27: aimed 61 cells
        // away he walks some 47 first). Seen, not read; what its dash range of 60 does is not known.
        // A strike or a slam out of reach of its monster or aimed cell: the client walks into reach first, the swing starts on arrival,
        // from there. Recorded in the client for slams at the ground too: Sunder aimed 79 cells away starts at 72, Earthshatter at 78.
        if (!inPlace && !weapon.Projectile && !NeverWalks(gem.Effect) && (gem.Effect.Id == WhirlingBlades || shape == AttackShapePoe2.Strike && (monster is not null || !StartsWhereHeStands.Contains(gem.Effect.Id)) || shape == AttackShapePoe2.Escape && monster is not null || (shape == AttackShapePoe2.Slam && !falls || g.Gem.Effect.Id == StampedeEffect) && (monster is not null || PlayerClientReach && WalksToTheGround(g.Gem.Effect.Action)) && !AttacksPoe2.AroundThePlayer.Contains(g.Gem.Effect.Id)))
        {
            var target = (from.X + aim.X, from.Y + aim.Y);
            GroundWay way;
            bool reaches = true;
            if (monster is int enemy)
            {
                if (PlayerClientReach) hitReach = PlayerMeleeReach(skillId, weapon, combat, enemy);
                int dash = g.Gem.Effect.Id == FlickerStrike ? (int)FlickerReach(use.Modifiers, FirstFlickerCells) : shape == AttackShapePoe2.Strike ? StrikeDash(g.Gem, skillId) : 0;
                (way, reaches) = WalkUp(from, enemy, skillId, weapon, combat, now, dash);
                target = MonsterCellAhead(enemy, now, way.Arrive);
                // The rest of the way is the strike's own dash.
                if (dash > 0 && Distance(way.Stop, target) > hitReach) dashed = DashEnd(way.Stop, target, use);
            }
            else reaches = (way = GroundApproach(from, target, skillId, weapon, combat, now,
                use.PowerCharges > 0 ? use.Value(0, "lightning_strike_maximum_action_distance_+_when_empowered") : 0)).Reaches;
            _approach = way.Walks ? way : null;
            walked = way.Walks;
            swing = Math.Max(way.Arrive, _attackFreeAt);
            (from, aim) = (way.Stop, (target.Item1 - way.Stop.X, target.Item2 - way.Stop.Y));
            if (!reaches)
            {
                DropAtArrival(skillId, way);
                return true;
            }
            if (walked && monster is int alive) DropIfDead(alive, skillId, swing);
        }
        // An Ambushing strike of the daggers (InstanceSessionPoe2.AmbushStrikes.cs).
        int ambush = shape == AttackShapePoe2.Strike && use.Ambushing && !_usedReadied ? AmbushSet(g.Gem.Effect) : 0;
        if (ambush > 0) hitReach += SetRange(use, ambush) - weapon.Range;
        if (dashed is not null) use = use with { Dashes = true };
        if (shape == AttackShapePoe2.Strike && use.Value(0, MoreByDistance) != 0) use = use with { DashedFrom = from };
        // Out of a walk a weapon's own strike has another clip, which carries her some ten cells further (the real client, 2026-12-27, after a walk up).
        // That one with a direction held and the enemy in reach already has it too is inferred (moving_animation asks only whether she moves); not away from him.
        // Standing too, when what he strikes at is farther than the reach without the step (0x141c20aa0): a held swing at nothing goes on stepping.
        _strikeClip = (g.Gem.Effect.Id, StrikeClip(use) ?? ((walked || Walk.Walking && !HeldAwayFrom((from.X + aim.X, from.Y + aim.Y), from))
            && (SlamMovingClip || !FasterOutOfAWalk.Contains(g.Gem.Effect.Id))
            || SlamPlaysItsMovingClip(g.Gem.Effect.Id, skillId, weapon, combat, from, aim, monster)
            || shape == AttackShapePoe2.Strike && StepsWhileStanding(skillId, weapon, combat, Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y), monster) ? Poe2PlayerClips.MovingSuffix : null));
        // The next strike of a sequence has its own set and speed (InstanceSessionPoe2.ComboStrikes.cs).
        var combo = shape == AttackShapePoe2.Strike ? NextComboStrike(use, swing, now) : null;
        if (combo is { Final: true }) use = use with { Final = true };
        else if (finale && !unique && !called && !boostedStrike) use = use with { Spirits = false };   // the way to the target broke the sequence
        if (combo is { } step && AtComboSpeed(use, step.Part, step.Set) is var strikeCombat && strikeCombat != use.Combat)
        {
            clock = PlayerAttackClock(skillId, weapon, strikeCombat);
            seconds = clock.Seconds;
            use = use with { Seconds = seconds };
        }
        // Rend with its buff (InstanceSessionPoe2.DruidAttacks.cs).
        int empowered = EmpoweredSet(gem, swing);
        if (empowered > 0 && AtComboSpeed(use, 0, empowered) is var slower && slower != use.Combat)
        {
            clock = PlayerAttackClock(skillId, weapon, slower);
            seconds = clock.Seconds;
            use = use with { Seconds = seconds };
        }
        EmpowerRend(use, now);
        // The contacts of the clip the client plays (InstanceSessionPoe2.PlayerClock.cs), else the earlier shares.
        string effectId = skillId == Poe2StartingSkills.PunchId ? PlayerEffectId(skillId)! : gem.Effect.Id;
        string clip = empowered > 0 ? EmpoweredClip(effectId) : effectId == FlickerStrike ? FirstFlickerClip() : effectId;
        int? played = combo?.Part ?? ClipPart(clip, swing, now);
        PlaysClipPart(clip, played, swing, seconds, now);
        var contacts = PlayerContacts(clip, skillId, seconds, clock.ByHand, played, swing);
        bool reckoned = ContactsAhead && contacts is not null && _timedEnd is null;       // with what the client is ahead
        if (shoots) _boltTakenAt = swing + (contacts is [var taken, ..] ? taken : seconds);
        if (_timedEnd is { } ended) (seconds, contacts) = (ended.Seconds, effectId == ChargedShot ? [0] : TimedContacts(effectId, ended));
        double contact = swing + (contacts is [var first, ..] ? first
            : (shape == AttackShapePoe2.Leap ? LandsByClip(effectId, seconds) : null) ?? seconds * ContactPoint);
        if (later is { } spending)
            SpendUseAt(skillId, swing, UseSpentAfter(gem.Effect, seconds, contact - swing, clock.ByHand, played), t =>
            {
                StartCooldown(spending with { Start = t });
                return [];
            });
        // Barrage (InstanceSessionPoe2.Barrage.cs): the attack it readied shoots again in the clip's repeat zone.
        double[] shots = [contact];
        var repeated = use;
        if (!shoots && shape is AttackShapePoe2.Projectile or AttackShapePoe2.Rain)
        {
            shots = AttackShots(skillId, g.Gem, use, swing, seconds, contact, out double longer, out double share);
            if (shots.Length > 1) (repeated, seconds) = (Weaker(use, share) with { More = share }, seconds + longer);
        }
        if (!shoots) use = CalledShot(use, aim, swing);
        if (!shoots) use = KeepSpectralArrow(use, (from.X + aim.X, from.Y + aim.Y), monster, contact);
        if (shape == AttackShapePoe2.Strike)
        {
            int struckSet = _usedReadied ? ReadiedSet(g.Gem.Effect) : combo?.Set ?? 0;
            ThrowDrill(use, struckSet, combo?.Part, from, aim, contact, seconds);
            AssaultWithShades(use, struckSet, monster, from, aim, contact);
            FlingSand(use, aim, contact);
        }
        ReadyStaffWave(gem, aim, contact);
        if (HitDebuffs && effectId == StampedeEffect)
        {
            double end = AddStampede(use, from, aim, swing, seconds);
            StartUseWay(skillId, swing, end - swing, now);
            _attackFreeAt = end;
            return true;
        }
        if (effectId == ResonatingShieldEffect) _beats = use.Sequence;
        int ownHits = _skillHits.Count;
        switch (shape)
        {
            case var _ when effectId == NightmareEffect:
                InvokeNightmare(use, from, contact);
                break;
            case var _ when HitDebuffs && effectId == ElementalSundering:
                (int X, int Y) aimed = (from.X + aim.X, from.Y + aim.Y);
                Schedule(contact, t => Sunder(use, NovaMiddle(use, Walk.Cell(t), aimed), t), cancellable: true);
                break;
            case var _ when HitDebuffs && effectId == WindSerpents:
                ThrustWithSerpents(use, from, aim, contact);
                break;
            case var _ when HitDebuffs && effectId == Twister:
                for (int n = 0; n < shots.Length; n++)
                    SendTwisters(n == 0 ? use : repeated, from, aim, AttackProjectileCount(skillId, hits is [var spin, ..] ? spin.Projectiles : 1, use.Sequence), shots[n]);
                break;
            case var _ when HitDebuffs && effectId == Squall && use.Perfect && use.Count > 1:
                SendCyclone(use, from, aim, contact, seconds);
                break;
            case AttackShapePoe2.Throw:
                ThrowTrap(use, from, aim, contact);
                break;
            case AttackShapePoe2.Strike when effectId == ChargedSlash && _usedReadied && contacts is { Length: > 0 } spins:
                SpinSlash(use, from, aim, swing, seconds, spins);
                break;
            case AttackShapePoe2.Strike when effectId == SandblastEffect:
                break;      // only its disk hits (InstanceSessionPoe2.SandDisks.cs)
            case AttackShapePoe2.Strike when effectId == ShadowExtraction && contacts is { Length: > 0 } cuts:
                SpinExtraction(use, from, aim, swing, seconds, cuts, hits[0].Stun);
                break;
            // "Releasing with Perfect Timing will create a damaging wave": the further set in the first one's place (0x1416480d0 sets the
            // action's stat set), on all that its longer swing covers.
            case AttackShapePoe2.Strike when effectId == Worldcutter && _timedEnd is not null:
                Cleave(use, from, aim, contact, seconds, hits[0].Stun);
                break;
            case AttackShapePoe2.Strike when effectId == PerfectStrike && use.Perfect && use.Count > 1:
            {
                var (min, max) = use.Damage(1);
                _skillHits.Add(new(HitTime(contacts, 0, 1, swing, seconds, effectId), Toward(from, aim, reach), null, StrikeRadius + StrikeSlack, false, min, max,
                    hits[0].Stun, dashed, 0, Use: use, Set: 1, Swing: SwingOf(effectId + "|perfect", seconds, aim, SetRange(use, 1), 0, 1)));
                break;
            }
            case AttackShapePoe2.Strike when combo is { } next:
                (_comboStrike, _finalAgain) = ((skillId, next.Part, swing + seconds), next.Again);
                use = AsAttack(use, next.Part);
                hitReach += SetRange(use, next.Set) - weapon.Range;
                for (int k = 0, strikes = ComboHits(use, next.Set); k < strikes; k++)
                {
                    var (min, max) = use.Damage(next.Set);
                    _skillHits.Add(new(contacts is { } at && at.Length > k ? swing + at[k] : swing + seconds * (k + 1) / (strikes + 1), Toward(from, aim, reach), monster,
                        StrikeRadius + StrikeSlack, true, min, max, hits[0].Stun, k == 0 ? dashed : null, hitReach + StrikeSlack, Use: use, Set: next.Set,
                        Swing: SwingOf(effectId, seconds, aim, SetRange(use, next.Set), k, strikes, next.Part)));
                }
                break;
            case AttackShapePoe2.Strike when effectId == EviscerateEffect && HitDebuffs:
                seconds += BeginKillZone(use, monster, swing + seconds, seconds, now);
                break;
            case AttackShapePoe2.Strike when effectId == WhirlingAssault && AddWhirl(use, from, aim, swing, seconds):
                break;
            case AttackShapePoe2.Strike when StabsRapidly(use):
                for (int k = 0; k < RapidStabs; k++)
                {
                    int set = k == RapidStabs - 1 ? 1 : 0;
                    var (min, max) = use.Damage(set);
                    _skillHits.Add(new(HitTime(contacts, k, RapidStabs, swing, seconds, effectId), Toward(from, aim, reach), monster, StrikeRadius + StrikeSlack,
                        true, min, max, hits[0].Stun, k == 0 ? dashed : null, hitReach + StrikeSlack, Use: use, Set: set,
                        Swing: SwingOf(effectId, seconds, aim, SetRange(use, set), k, RapidStabs)));
                }
                break;
            case AttackShapePoe2.Strike when ambush > 0 && effectId == BladeOfNight:
                AddSwathe(use, from, aim, dashed, contact, seconds, hits[0].Stun);
                break;
            case AttackShapePoe2.Strike:
                int readied = _usedReadied ? ReadiedSet(g.Gem.Effect) : ambush != 0 ? ambush : empowered;
                // Bloodied Blade: "perform two slashing Strikes", three with a sword in each hand (display_hits_X_additional_times_while_dual_wielding 1):
                // as many contacts its clips have.
                int slashed = effectId == BloodiedBlade && contacts is { Length: > 0 } slashes ? slashes.Length : hits.Count;
                // A channel let go of strikes with its release's clip.
                string swung = _timedEnd is not null && PlayerClips.Knows(clip + "|end") ? clip + "|end" : clip;
                for (int n = 0; n < slashed; n++)
                {
                    int k = Math.Min(n, hits.Count - 1), set = readied > 0 ? readied : use.SetOfHit(k);
                    var (min, max) = readied > 0 ? use.Damage(set) : use.Damage(set, hits[k].Multiplier);
                    // Shattering Palm's radius is its shards'.
                    int wide = effectId == ShatteringPalm ? 0 : hits[k].Radius;
                    double radius = HitRadius(wide);
                    _skillHits.Add(new(HitTime(contacts, n, slashed, swing, seconds, effectId), Toward(from, aim, reach), monster, radius,
                        wide == 0, min, max, hits[k].Stun, n == 0 ? dashed : null, hitReach + StrikeSlack, Use: use, Set: set,
                        Swing: SwingOf(swung, seconds, aim, readied > 0 ? SetRange(use, set) : weapon.Range, n, slashed, played))
                        { Began = HitDebuffs && monster is null && effectId == Boneshatter ? from : null });
                }
                if (effectId == FlickerStrike)
                {
                    seconds += AddFlickers(use, monster, swing + seconds, seconds, PlayerClips.MeanContactShare(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance) ?? ContactPoint);
                    if (use.Has(0, "cannot_gain_power_charges_during_skill")) _noPowerUntil = swing + seconds;
                }
                break;
            case AttackShapePoe2.Slam when HitDebuffs && effectId == FuriousSlam:
                SlamFuriously(use, from, aim, contacts, swing, seconds, hits[0].Stun);
                StrikeFromTheContact(ownHits, from, each: true);
                break;
            case AttackShapePoe2.Slam when effectId == BuriedBladesPoe2.Fissures:
                OpenFissure(use, from, aim, contact);
                break;
            case AttackShapePoe2.Slam:
            {
                if (AddCrossSlash(use, from, aim, contacts, swing, seconds, hits[0].Stun) || AddSpears(use, from, aim, swing, contact) || AddShieldWall(use, from, aim, contact, seconds) || AddVoltaicBarrier(use, from, aim, contact) || AddForgeHammer(use, hits, from, aim, contact, recall) || WithHim(AddCascade(use, from, aim, contact), ownHits, from) || WithHim(AddFissure(use, from, aim, contact), ownHits, from) || WithHim(AddSunder(use, from, aim, contact), ownHits, from) || AddFissures(use, from, aim, SlamReach(use, SlamClip(effectId), seconds), contact) || AddFall(use, hits, from, aim, contact)) break;
                // As wave 30's: the first area at the weapon's reach, the later ones at the reach plus the gem's action
                // distance plus a roll, where the player ends.
                // A clip whose root's way alone is in the data (a file without the glides, which GlideByClip follows; with ClipMoves off nothing
                // carries him then) carries him by that.
                if (monster is null && aim != (0, 0) && contacts?.Length == hits.Count
                    && PlayerClips.Glides(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, seconds).Length == 0
                    && PlayerTravel(effectId, seconds) is { } root)
                {
                    BeginSlam(use, hits, weapon, root.Travel, root.Contact, from, aim, contacts, swing, seconds);
                    break;
                }
                double weaponReach = AttacksPoe2.AroundThePlayer.Contains(effectId) ? 0 : SlamReach(use, SlamClip(effectId), seconds);
                // Rolling Slam's clip carries him on instead, where the data has it (GlideByClip): both areas are reached from where he then is.
                bool rolls = RollsByClip(effectId, seconds);
                double far = weaponReach + (rolls ? 0 : (combat?.AddedReach ?? 0) / UnitsPerCell + (hits.Count > 1 ? RollCells : 0));
                for (int k = 0; k < hits.Count; k++)
                {
                    var (min, max) = use.Damage(use.SetOfHit(k), hits[k].Multiplier);
                    bool last = k == hits.Count - 1 && hits.Count > 1;
                    double radius = HitRadius(hits[k].Radius);
                    double at = HitTime(contacts, k, hits.Count, swing, seconds, effectId);
                    if (last && !rolls) _slamTravel = new(from, Toward(from, aim, Math.Max(0, far - weaponReach)), at, swing + seconds);
                    var centre = effectId == TempestBell ? BellCell(from, aim) : !HitDebuffs ? Toward(from, aim, k == 0 ? weaponReach : far)
                        : Ahead(k == 0 ? from : Toward(from, aim, Math.Max(0, far - weaponReach)), aim, weaponReach);
                    if (effectId == BladeConduit)
                    {
                        centre = NovaMiddle(use, from, (from.X + aim.X, from.Y + aim.Y));
                        LeaveConduitGround(use, centre, at);
                    }
                    _skillHits.Add(new(at, centre, null,
                        radius, false, min, max, hits[k].Stun, null, 0,
                        Use: use, Set: use.SetOfHit(k))
                    {
                        RolledTo = rolls ? ((from.X + aim.X, from.Y + aim.Y), weaponReach) : null,
                        Carried = HitDebuffs && k == 0 && effectId != BladeConduit ? new(from) : null,
                        Began = HitDebuffs && k == 0 && effectId != BladeConduit && effectId != TempestBell ? from : null,
                        Strikes = HitDebuffs && effectId == TempestBell ? stands => BellCell(stands, aim) : null,
                    });
                    if (k == 0 && effectId == FallingThunder) _skillHits[^1] = ThunderCone(_skillHits[^1], aim, weaponReach);
                    if (effectId == WindBlast) _skillHits[^1] = _skillHits[^1] with { Centre = from, Cone = (aim, WindHalfAngle) };
                }
                break;
            }
            case AttackShapePoe2.Projectile when shoots && CrossbowRainPoe2.FromTheSky(effectId):
                FireAtSky(use, bolts + fired - 1, Toward(from, aim, AttackPoe2.RangedAttackRange), contact);
                break;
            case AttackShapePoe2.Projectile:
                // A projectile that never collides (ActiveSkillTypes ProjectileNoCollision with GroundTargetedProjectile:
                // Freezing Salvo) or a grenade that detonates on a timer (Grenade with DetonatesAfterTime) strikes
                // nothing on its way: its area lands round where it comes down (GroundShot).
                if (gemProjectile && ProjectileGeometry && shots.Length == 1 && ThrowsInTurn(use, hits, now) is int throws)
                {
                    seconds = ThrowInTurn(use, g.Gem, hits, weapon, from, aim, swing, seconds, contact, throws);
                    break;
                }
                var turns = shoots && hits.Count > 0 ? BoltsInTurn(use, bolts, swing, seconds, contact) : null;
                if (turns is { } inTurn) (shots, seconds) = inTurn;
                var sought = new HashSet<(int X, int Y)>();
                int ownFirst = _skillProjectiles.Count;
                double ahead = swing <= now && !reckoned ? PlayedAhead(now) : 0;
                for (int n = 0; n < shots.Length; n++)
                {
                    var (shot, release) = (n == 0 ? use : repeated, shots[n]);
                    if (gemProjectile && ProjectileGeometry && ThrowMagma(shot, g.Gem, hits, weapon, aim, release, clock.Seconds)) continue;
                    if (gemProjectile && ProjectileGeometry && GroundShot(shot, g.Gem, hits, weapon, from, aim, release, clock.Seconds, n > 0 ? sought : null)) continue;
                    foreach (var hit in hits.Take(1))
                    {
                        int volleySet = VolleySet(shot);
                        var (min, max) = volleySet == shot.SetOfHit(0) ? shot.Damage(volleySet, hit.Multiplier) : shot.Damage(volleySet);
                        // An ammo gem's bolts are its shot effect's, not the record's skill: their own count.
                        var pellets = shoots ? BoltBurst(shot, aim, bolts) : null;
                        var volley = pellets ?? AttacksPoe2.Volley(aim, turns is not null ? 1 : shoots ? bolts : AttackProjectileCount(skillId, hit.Projectiles, shot.Sequence));
                        var geometry = gemProjectile && ProjectileGeometry ? AttackVolleyGeometry(g.Gem.Effect, clock.Seconds, shot.Modifiers, volleySet) : null;
                        _firedAt = release;
                        var (length, lands) = IsSpectralKnife(shot, volleySet) ? (Math.Clamp(Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y), SpectralNearest, SpectralFarthest), false) : shot.Flight(aim);
                        var atStart = new StartCell();
                        TakeStartCell(monster, swing, now, (from.X + aim.X, from.Y + aim.Y), atStart);
                        int before = _skillProjectiles.Count;
                        var together = new VolleyHitsPoe2();
                        int variation = SpeedVariationOf(x => shot.Value(volleySet, x), shot.Modifiers, volley.Count);
                        for (int k = 0; k < volley.Count; k++)
                        {
                            // Fragments merge by their use (CrossbowShots.Merge): only an arrow with an effect of its own gets a copy.
                            var flies = !ammo && ArrowOf(shot.Gem) is not Arrows.None and var arrow ? shot with { Arrow = arrow } : shot;
                            var thrower = ThrowerOf(flies, k);
                            var (low, high) = ReferenceEquals(thrower, flies) ? (min, max) : volleySet == shot.SetOfHit(0) ? thrower.Damage(volleySet, hit.Multiplier) : thrower.Damage(volleySet);
                            byte number = shot.Clones.Next();
                            var continuation = ammo ? null : AttackContinuation(thrower, hit, now)?.Join(together.Launch(shot.Gem.Effect.Id));
                            _skillProjectiles.Add(new SkillProjectile
                            {
                                Ux = volley[k].X, Uy = volley[k].Y, Release = release - ahead, Length = length, Lands = lands,
                                Use = thrower, Set = volleySet, Follows = true, Pellets = pellets?.Count ?? 0,
                                Radius = shot.RadiusIsFollowUps ? 0 : AreaCells(hit.Radius), PierceLeft = hit.Pierce, ChainsLeft = hit.Chains + (continuation is null ? AddedChains(shot, now) : 0),
                                Minimum = low, Maximum = high, Stun = hit.Stun,
                                Target = monster, VolleyIndex = k, VolleyCount = volley.Count, Clone = number, AtStart = atStart,
                                AimCell = (from.X + aim.X, from.Y + aim.Y), UseFrom = from, Geometry = geometry,
                                CollisionRadius = Poe2Spells.ProjectileRows.GetValueOrDefault(effectId)?.CollisionRadius ?? Poe2Spells.BaseProjectileCollisionRadius,
                                CellsPerSecond = (ProjectileGeometry ? ByAttackTime(shot) ?? AttackProjectileSpeed(effectId) : ProjectileCellsPerSecond) * ProjectileSpeedFactor(skillId)
                                    * SpeedVariation(variation, shot.Sequence, number, shot.Actor ?? PlayerId)
                                    * (IsSpectralKnife(shot, volleySet) ? 1 + shot.Value(volleySet, "active_skill_projectile_speed_+%_final") / 100.0 : 1),
                                Continuation = continuation, Hits = continuation?.Hits ?? together.Launch(shot.Gem.Effect.Id).For(shot.Has(shot.SetOfHit(0), VolleyHitsPoe2.ShotgunFlag)),
                            });
                        }
                        if (HitDebuffs && effectId == SpiralVolley) SpinArrows(_skillProjectiles.Skip(before).ToList(), swing, seconds);
                        if (effectId == WhirlingBlades) WhirlKnives(_skillProjectiles.Skip(before).ToList(), swing, seconds);
                    }
                }
                if (!ammo) Suffuse(gem, ownFirst, now);
                break;
            case AttackShapePoe2.Rain when effectId == RainOfSteelPoe2.Effect:
                RainSteel(use, from, aim, hits is [var sword, ..] ? sword.Projectiles : 1, seconds, contact);
                break;
            case AttackShapePoe2.Rain when HitDebuffs && effectId == SpearOfSolaris:
                ThrowSolaris(use, Toward(from, aim, AttackPoe2.RangedAttackRange), contact);
                break;
            case AttackShapePoe2.Rain when HitDebuffs && effectId == RainOfArrows:
                for (int n = 0; n < shots.Length; n++)
                    StartArrowRain(n == 0 ? use : repeated, Toward(from, aim, AttackPoe2.RangedAttackRange),
                        AttackProjectileCount(skillId, hits is [var hail, ..] ? hail.Projectiles : 1, use.Sequence), shots[n], seconds);
                break;
            case AttackShapePoe2.Rain:
            {
                // The arrows go up at the contact and fall on the aimed area a moment later (ours).
                var centre = Toward(from, aim, AttackPoe2.RangedAttackRange);
                for (int n = 0; n < shots.Length; n++)
                {
                    var (shot, release) = (n == 0 ? use : repeated, shots[n]);
                    for (int k = 0; k < hits.Count; k++)
                    {
                        var hit = hits[k];
                        var (min, max) = shot.Damage(shot.SetOfHit(k), hit.Multiplier);
                        if (shot.Own(0, TornadoHits) is not null)
                        {
                            foreach (var (cell, late) in TornadoShots(shot, centre, AttackProjectileCount(skillId, hit.Projectiles, shot.Sequence)))
                                _skillHits.Add(new(release + RainLands(shot, seconds) + late, cell, null, HitRadius(hit.Radius),
                                    false, min, max, hit.Stun, null, 0, release, shot, shot.SetOfHit(k), Rain: true));
                            continue;
                        }
                        // Each arrow of Lightning Rod is its own burst and rod. The arrows are in the air from the contact: the
                        // next use no longer takes them back.
                        int arrows = shot.Own(0, RodChains) is null && !(HitDebuffs && effectId is (ToxicGrowth or VineArrow)) ? 1 : AttackProjectileCount(skillId, hit.Projectiles, shot.Sequence);
                        for (int arrow = 0; arrow < arrows; arrow++)
                            _skillHits.Add(new(release + RainLands(shot, seconds), RainCell(shot, centre, arrow), null,
                                HitRadius(hit.Radius),
                                false, min, max, hit.Stun, null, 0, release, shot, shot.SetOfHit(k), Rain: true)
                                { ArrowClone = (byte)Math.Min(byte.MaxValue, InstanceSkillsPoe2.FirstDetachedClone + n * arrows + arrow) });
                    }
                }
                break;
            }
            case AttackShapePoe2.Leap when effectId == RendingDash:
                RendThrough(use, monster, from, aim, swing, contact);
                break;
            case AttackShapePoe2.Leap when effectId == ShroudEffect:
                CastShroud(use, hits, (from.X + aim.X, from.Y + aim.Y), swing, seconds, contact);
                break;
            case AttackShapePoe2.Leap:
            {
                // The jump lands at the contact, where the slam hits.
                LandsAgile(g.Gem, contact);
                if (effectId == Pounce) WolvesMayLeap();
                // Leap Slam's own reach; else as far as the client's action reaches when the gem says how far (inferred: aimed at the ground too), else ours.
                var land = PlayerMoveEnd(from, aim, LeapsByDistance(effectId) ? LeapSlamReach(use)
                    : effectId == Pounce ? PounceCells
                    : combat?.AddedReach is > 0 ? PlayerMeleeMaximum(skillId, weapon, combat) : AttacksPoe2.LeapCells);
                var strikes = land;
                if (effectId == VaultingImpact) land = BeforeTheBlow(effectId, seconds, from, land);
                bool stops = LeapByClip(effectId, swing, seconds, from, aim, land, contact, effectId == Pounce) && effectId == Pounce;
                (int X, int Y)? lands = stops ? null : land;    // null: where he then stands, for a body may have stopped him
                if (use.Divine)
                {
                    var (min, max) = use.Damage(1);
                    _skillHits.Add(new(contact, strikes, null, SetRadius(use, 1) + AreaSlack, false, min, max, hits[0].Stun, land, 0, Use: use, Set: 1));
                }
                else AddAreaHits(use, hits, weapon, contact, strikes, lands);
                for (int k = ownHits; stops && k < _skillHits.Count; k++) _skillHits[k] = _skillHits[k] with { Carry = null, RolledTo = (land, 0) };
                HolyDescent(use, contact, lands);
                FieryReclamation(use, contact, lands);
                OpenCrater(use, contact, lands);
                StompGround(use, swing, seconds, contact, from, lands);
                RunOut(effectId, swing, seconds, aim, contact, lands);
                break;
            }
            case AttackShapePoe2.Charge when _timedEnd is not null && effectId == StormDash:
                DashThrough(use, from, aim, contact, swing, seconds);
                RunOut(effectId + (use.Perfect ? "|perfect" : "|end"), swing, seconds, aim, contact);
                break;
            case AttackShapePoe2.Charge when effectId == ShieldChargeEffect:
            {
                double runs = swing + seconds;
                var charge = _charging = new(use, hits, monster, aim) { FreeAt = runs };
                _attackFreeAt = runs;
                ScheduleAction(runs, t =>
                {
                    double end = AddShieldCharge(charge, t);
                    StartUseWay(skillId, t, end - t, t);
                    charge.After = _scheduleOrder;
                    _attackFreeAt = Math.Max(end, runs);
                }, cancellable: true);
                return true;
            }
            case AttackShapePoe2.Charge:
            {
                var end = PlayerMoveEnd(from, aim, AttacksPoe2.ChargeCells);
                double arrive = swing + Distance(from, end) / AttacksPoe2.ChargeCellsPerSecond;
                AddAreaHits(use, hits, weapon, arrive, end, end);
                LandsAgile(g.Gem, arrive);
                StartUseWay(skillId, swing, arrive - swing, now);
                _attackFreeAt = Math.Max(arrive, contact);
                return true;
            }
            case AttackShapePoe2.Escape:
            {
                // The hit where the player stands (a melee one in front), then the jump back, away from the aim.
                var centre = weapon.Projectile ? from : Toward(from, aim, reach);
                bool melee = g.Gem.Is("Melee");
                // Wave of Frost jumps nowhere: the real client stood still in all five uses filmed on 2026-12-27, standing, at the ground and at
                // monsters. Its -20 only shortens its area's 60 cells to its distance (0x141f096c0). Whether it jumps out of a walk is not known.
                if (AddFrostWave(use, from, aim, contact)) break;
                (int X, int Y)? back = JumpByClip(effectId, swing, seconds, aim, out var dodges, out double landsAt) ? null : PlayerJumpBackEnd(from, (-aim.X, -aim.Y), AttacksPoe2.EscapeCells, melee);
                // Disengage strikes what its clip's cone covers from where he then is.
                if (melee && SwingOf(effectId, seconds, aim, weapon.Range, 0, hits.Count) is { } cone)
                {
                    var (min, max) = use.Damage(use.SetOfHit(0), hits[0].Multiplier);
                    _skillHits.Add(new(contact, centre, null, 0, true, min, max, hits[0].Stun, back, 0, Use: use, Set: use.SetOfHit(0), Swing: cone));
                }
                else AddAreaHits(use, hits, weapon, contact, centre, back);
                double lands = back is null ? landsAt : contact;
                LandsAgile(g.Gem, lands);
                HolyDescent(use, lands, back);
                FieryReclamation(use, lands, back);
                OpenCrater(use, lands, back);
                StompGround(use, swing, seconds, lands, from, back);
                if (use.Gem.Effect.Id == EvasiveLeap) _missedUntil = dodges ?? contact;
                break;
            }
        }
        int ownTo = _skillHits.Count;
        if (dashed is not null && monster is int prey && shape == AttackShapePoe2.Strike)
            DashOnlyToTheLiving(use, prey, (from.X + aim.X, from.Y + aim.Y), swing + (PlayerClips.DashStartsAt(ClassRow.ObjectType, ReadiedClip(clip)!, MainHand?.Stance, OffHand?.Stance, seconds, combo?.Part) ?? 0));   // without the event (Ice Strike) he dashes at once
        if (shape == AttackShapePoe2.Strike && EmbodiesKaom(now)) EchoStrike(use, ownHits);
        if (echoes) EchoStrikes(ownHits, ownTo);
        if (shape is not (AttackShapePoe2.Leap or AttackShapePoe2.Charge or AttackShapePoe2.Escape) && dashed is null && !shoots && !MovesItself(g.Gem.Effect))
            // A channel let go plays its end clip; the channel's own has moved him already.
            MoveByClip(_timedEnd is { } let ? effectId + (let.Perfect ? "|perfect" : "|end") : effectId, swing, seconds, from, aim, monster, weapon.Projectile ? 0
                : DashingMaximum(skillId, weapon, combat, shape == AttackShapePoe2.Strike ? StrikeDash(g.Gem, skillId) : 0), weapon.Projectile ? 0 : PlayerMeleeStep(skillId, combat), combo?.Part,
                weapon.Projectile ? 0 : StepsBeyond(skillId, weapon, combat), walked);
        if (effectId == "RakePlayer" && monster is null) RakeTheGround(effectId, swing, seconds, from, aim, contact, RakeGroundCells + (combat?.AddedReach ?? 0));
        _attackFreeAt = swing + seconds;
        NoteActionTiming(skillId, swing, seconds);
        return true;
    }

    // A slam at the ground where its clip takes it: the player goes along the aim as the clip's root motion does, up to a
    // wall or a monster, and each contact is an area in front of the cell it has reached. The aim's distance counts only for
    // the variant. (Without InPlaceFlag the client first walks until the aim is in range, which this does not follow.)
    private void BeginSlam(AttackUse use, IReadOnlyList<Poe2Gems.Hit> hits, AttackPoe2 weapon, Poe2PlayerClips.Travel travel, double contact,
        (int X, int Y) from, (int X, int Y) aim, double[] contacts, double swing, double seconds)
    {
        bool moving = Walk.Walking, step = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y) > weapon.Range;
        var motion = new SlamMotion(aim, swing, swing + seconds, share => travel.At(share, moving, step) / UnitsPerCell,
            FreeWay(from, aim, swing), use, contact);
        _slamTravel = new(from, from, swing + contacts[^1], swing + seconds, Motion: motion);
        for (int k = 0; k < hits.Count; k++)
        {
            var (min, max) = use.Damage(use.SetOfHit(k), hits[k].Multiplier);
            double at = swing + contacts[k];
            _skillHits.Add(new(at, SlamCentre(_slamTravel, motion, at), null,
                HitRadius(hits[k].Radius), false, min, max, hits[k].Stun, null, 0,
                Use: use, Set: use.SetOfHit(k)));
        }
    }

    /// <summary>How long a rain's arrows take to fall after the contact when its own time is not read (<see cref="Poe2RainFall"/>; seconds, ours).</summary>
    public const double RainFallSeconds = 0.3;

    // Each of an attack's hits as an area at `centre` at time `at`, the player taken to `carry` by the first; `released`,
    // when set, is when its projectile left (a later use no longer takes the hit back).
    private void AddAreaHits(AttackUse use, IReadOnlyList<Poe2Gems.Hit> hits, AttackPoe2 weapon, double at, (int X, int Y) centre, (int X, int Y)? carry,
        double? released = null, double? down = null)
    {
        for (int k = 0; k < hits.Count; k++)
        {
            var (min, max) = use.Damage(use.SetOfHit(k), hits[k].Multiplier);
            _skillHits.Add(new(at, centre, null, HitRadius(hits[k].Radius), false, min, max,
                hits[k].Stun, k == 0 ? carry : null, 0, released, use, use.SetOfHit(k)) { Down = down });
        }
    }

    // A new use drops the hits of the last one not landed yet and the projectiles not released (the client drops that
    // action); a move (dropCasts false) drops only the melee hits: projectile attacks are used while moving.
    private void CancelSkillHits(double now, bool dropCasts)
    {
        // A hit whose projectile has left (a grenade on its fuse, a shot on its way down) stays.
        int dropped = _skillHits.RemoveAll(h => h.At > now && !(h.Released is double left && now >= left))
            + _areaHits.RemoveAll(h => h.At > now) + _plannedGrenades.RemoveAll(g => g.Released > now);   // a swing at the ground (InstanceSessionPoe2.Slams.cs)
        if (dropCasts && _timed is { } channel)
        {
            (_timed, dropped) = (null, dropped + 1);
            ChannelDropped(channel.Skill, now);
        }
        if (dropCasts) dropped += _skillProjectiles.RemoveAll(p => p.Release > now && p.Use?.Actor is null) + _arrowRains.RemoveAll(r => r.Start > now) + _twisters.RemoveAll(t => t.Start > now);
        if (dropCasts) (_noPowerUntil, _noFrenzyUntil) = (Math.Min(_noPowerUntil, now), Math.Min(_noFrenzyUntil, now));
        if (dropCasts || dropped > 0) ReturnGlory(now);   // the mirage's shot is its own action's
        if (dropped > 0) _attackFreeAt = Math.Min(_attackFreeAt, now);
    }

    // The attack skills' hits and projectiles that land by now.
    private IEnumerable<byte[]> SkillAttackTick(double now)
    {
        SettleRepeats(now);
        NotePresence(now);
        foreach (var msg in TimedTick(now)) yield return msg;
        foreach (var msg in StanceTick(now)) yield return msg;
        // What stands beside the player or lasts on him waits while the client is paused (the game clock, InstanceSessionPoe2.Pause.cs).
        if (_pausedAt is null)
        {
            foreach (var msg in StormTick(now)) yield return msg;
            HammerTick(now);
            foreach (var msg in KaomTick(now)) yield return msg;
            foreach (var msg in FissuresTick(now)) yield return msg;
            foreach (var msg in WhirlwindTick(now)) yield return msg;
            foreach (var msg in TrapTick(now)) yield return msg;
            foreach (var msg in BladeTick(now)) yield return msg;
            ThrownTick(now);
            foreach (var msg in DrillTick(now)) yield return msg;
            foreach (var msg in BuiltUpTick(now)) yield return msg;
            foreach (var msg in SpiritBuffsTick(now)) yield return msg;
            foreach (var msg in MirageTick(now)) yield return msg;
        }
        var landed = _skillHits.Where(h => h.At <= now).OrderBy(h => h.At).ToList();
        if (landed.Count > 0) _skillHits.RemoveAll(h => h.At <= now);
        foreach (var due in landed)
        {
            var hit = WhereItLands(due);
            // An early detonator can move At after the grenade was queued. Use the actual burst time, not the fuse or tick time.
            if (hit is { Down: double down, Use: { } grenade })
                hit = hit with { Use = StationaryGrenade(grenade, down, hit.At) };
            if (hit.Carry is { } carry) CarryPlayer(hit.Use?.Way, carry, now);
            foreach (var msg in Enrage(hit, now)) yield return msg;
            var player = Walk.Cell(now);
            hit = WithDistance(hit with { Swing = Follows(hit.Swing, hit.Target, player, now) }, player);
            bool landedOne = false;
            if (SalvoExplodes(hit, now) is { } blast)
            {
                foreach (var msg in blast) yield return msg;
                continue;
            }
            List<int> struck = [], reached = [];
            // Arrows that rain down, grenades and the like are no melee hits, though they are queued as a strike's; a hammer's or a slam's
            // later fall is one. Their message is a projectile's then: the cast while it is the client's action, else its clone.
            bool melee = hit.Use is not { } by || IsMelee(by.Gem);
            List<int> meets = hit.Use is { } locus && OnlyPutsDown(locus) ? [] : [.. Struck(hit, player, now)];
            if (hit.Began is { } began && began != player && hit.Use is { } gone && !OnlyPutsDown(gone)) meets = [.. meets.Union(Struck(due, began, now))];
            _swingMeets = meets;
            foreach (int i in meets)
            {
                if (hit.Once?.Add(i) == false || hit.Pattern?.Before.Any(p => p.Contains(i)) == true) continue;
                reached.Add(i);
                foreach (var msg in HitMonster(i, hit.Minimum, hit.Maximum, hit.Stun, player, melee, now, hit.Use, hit.Set))
                {
                    landedOne = true;
                    if (struck is not [.., var last] || last != i) struck.Add(i);
                    yield return msg;
                }
            }
            _swingMeets = [];
            if (hit is { Rain: false, Use: { } boosted } && (boosted.Ancestral || boosted.Echoes > 0 || FinalTargets(boosted, hit.Set) > 0) && !OnlyPutsDown(boosted))
                foreach (var msg in SpiritsEcho(boosted, hit.Set, (hit.Minimum, hit.Maximum), hit.Stun, hit.Target is int own ? MonsterCell(own, now) : hit.Centre, hit.Target, player, now)) yield return msg;
            if (hit.Use is { } wave) foreach (var msg in SunderShockwaves(wave, hit, reached, now)) yield return msg;
            if (hit.Use is { } splashing)
                foreach (int i in SplashOf(splashing, struck, now))
                    if (hit.Once?.Add(i) != false)
                        foreach (var msg in HitMonster(i, hit.Minimum, hit.Maximum, hit.Stun, player, melee, now, AsSplash(splashing, now), hit.Set)) yield return msg;
            if (hit.Use is { } swung)
            {
                StrikeByConduit(swung, player, now);
                StrikeForged(swung, player, hit.Centre, now);
                StrikeHonourbound(swung, player, hit.Centre, now);
                EchoStrike(hit, struck, player, now);
            }
            hit.Pattern?.Struck.UnionWith(struck);
            foreach (var msg in AfterGouge(hit, struck, now)) yield return msg;
            foreach (var msg in AfterMonkStrike(hit, struck, now)) yield return msg;
            if (hit.Use is { } pounced) MarkPrey(pounced, hit.Set, struck, now);
            // A strike begun with the other weapon set gives this one's skills no Combo.
            if (landedOne && hit.Use is { } strike && (strike.WeaponSet is not byte begun || begun == _weaponSet || BagStat("share_combo_across_weapon_sets_and_weapon_types") != 0)) foreach (var msg in GainCombo(strike, hit.At, now)) yield return msg;
            bool atOne = hit is { Target: not null, Single: true };
            if ((!atOne || hit.Swing is not null) && !(hit.Use is { } none && OnlyPutsDown(none)))
                foreach (var msg in HitStanding(hit.Use, hit.Set, hit.Minimum, hit.Maximum, player, (cell, size) => Swings(hit.Swing, player, cell, size) || !atOne && Reaches(hit, cell, size), projectile: false, now)) yield return msg;
            PoisonPustules(hit.Use, hit.Set, cell => Reaches(hit, cell, 0), now);
            if (hit is { Main: true, Use: { } puts })
            {
                PutDown(puts, hit.Centre, now);
                PlaceAnvil(puts, hit.Centre, now);
                if (puts.Gem.Is("Melee")) RaiseWhirlwind(puts, player, now);
            }
            if (hit.Use is { } strikes)
                foreach (var msg in ChargeBlades(strikes, hit.Set, hit.Centre, hit.Radius, SwingCharges ? cell => Swings(hit.Swing, player, cell, BladeSize) : null, now)) yield return msg;
            if (hit is { Rain: true, Use: { } rain }) RainLanded(rain, hit.Centre, now, hit.ArrowClone);
            if (_volcanoes.Count > 0 && hit.Use is { } erupts && SetsOffAsSlam(erupts)) SlamVolcanoes(hit.Centre, hit.Radius, now);
            if (_moltenFissures.Count > 0 && hit.Use is { } slams && SetsOffAsSlam(slams)) SlamFissures(slams, hit.Centre, hit.Radius, now);
            if (hit is { Main: true, Use: { ChillsSeconds: > 0 } chills })
                foreach (var msg in SlamLeavesChill(chills, hit.Centre, hit.Radius, now)) yield return msg;
            if (hit.Use is { } slam) AfterSlam(slam, hit, player, now);
            if (hit is { Target: null, Use: { } lights } && IsDetonator(lights.Gem)) foreach (var msg in DetonateAround(hit.Centre, hit.Radius, now)) yield return msg;
            if (hit is { Main: true, Use: { } use })
            {
                // His clip may have carried him past the place he strikes: what flies on from it still goes the way he faces.
                (double X, double Y) way = (hit.Centre.X - player.X, hit.Centre.Y - player.Y);
                if (way.X * use.Aim.X + way.Y * use.Aim.Y < 0) way = use.Aim;
                foreach (var msg in AttackFollowUps(use, hit.Centre, null, way, now)) yield return msg;
            }
        }
        AmmunitionTick(now);
        foreach (var msg in ShardTick(now)) yield return msg;
        foreach (var bolt in _lodged.Where(b => now >= b.Until).ToList()) DropLodged(bolt);
        foreach (var msg in ProjectilesTick(now)) yield return msg;
        foreach (var msg in StormMessages()) yield return msg;
    }

    /// <summary>Whether an area hits the i-th monster: its cell within the radius + its targeting size of the centre, as the
    /// client collects a shape's targets (0x14199c890, its circle |d|² ≤ (r + T)²; PORTING-POE2.md, "The collection").</summary>
    internal bool InArea(int i, (int X, int Y) centre, double radius, double now) =>
        !IsAway(i) && ReachedNow(Distance(MonsterCell(i, now), centre) <= radius + MonsterBody(i).TargetingSize, i, centre.X, centre.Y, radius, now);

    // The monsters a hit lands on.
    private IEnumerable<int> Struck(SkillHit hit, (int X, int Y) player, double now)
    {
        var centre = hit.Centre;
        // A strike lands on every monster its swing covers (Poe2PlayerSwing), clicked or not; a strike with an area of its
        // own on those within it too. The clicked one counts by the reach she walked up for, as without the swing's data.
        if (hit.Swing is { } swing)
        {
            int? clicked = hit.Target is int own && _monsterLife[own] > 0 && Distance(player, MonsterCell(own, now)) <= hit.Reach ? own : null;
            if (clicked is int first)
            {
                centre = MonsterCell(first, now);
                yield return first;
            }
            for (int i = 0; i < _monsters.Count; i++)
                if (i != clicked && _monsterLife[i] > 0 && (Swings(swing, player, i, now) || !hit.Single && InArea(i, centre, hit.Radius, now)))
                    yield return i;
            yield break;
        }
        if (hit.Target is int t)
        {
            if (_monsterLife[t] <= 0 || Distance(player, MonsterCell(t, now)) > hit.Reach) yield break;
            centre = MonsterCell(t, now);
            yield return t;
            if (hit.Single) yield break;
        }
        if (hit.Single)
        {
            int? nearest = null;
            double best = double.MaxValue;
            for (int i = 0; i < _monsters.Count; i++)
            {
                double d = Distance(MonsterCell(i, now), centre);
                if (MeetsShots(i) && InArea(i, centre, hit.Radius, now) && d < best) (nearest, best) = (i, d);
            }
            if (nearest is int n) yield return n;
            yield break;
        }
        for (int i = 0; i < _monsters.Count; i++)
            if (i != hit.Target && _monsterLife[i] > 0
                && ReachedNow(Reaches(hit with { Centre = centre }, MonsterCell(i, now), MonsterBody(i).TargetingSize), i, centre.X, centre.Y, hit.Radius, now)) yield return i;
    }

    // Whether a hit's area reaches what stands at a cell and is so large.
    private static bool Reaches(SkillHit hit, (int X, int Y) cell, double size) => hit.Square is { } square ? InSquare(cell, hit.Centre, square, hit.Radius, size)
        : hit.Line is { } line ? FromLine(cell, line.From, line.To) <= hit.Radius + size
        : hit.Cone is { } cone ? InWedge(cell, size, hit.Centre, cone.Way, cone.Half, hit.Radius) : Distance(cell, hit.Centre) <= hit.Radius + size;

    // One hit of an attack skill on the i-th monster: it turns on the player, the action hit (0x1cd; a melee one with the
    // action's sequence, a projectile's applied at once) and the damage with its stun.
    private IEnumerable<byte[]> HitMonster(int i, int minimum, int maximum, int stun, (int X, int Y) from, bool melee, double now,
        AttackUse? use = null, int set = 0, uint? by = null)
    {
        int lifeBefore = _monsterLife[i];   // lab only: which part of a skill hit whom, from where
        if (IsSpectralKnife(use, set))
        {
            foreach (var m in SpectralKnife(i, use!, set, now)) yield return m;
            yield break;
        }
        foreach (var m in Strike(use?.OffHand == true, HitMonsterOnce(i, minimum, maximum, stun, from, melee, now, use, set, by))) yield return m;
        Told(use);
        if (OffHandHit(use, set, maximum) is not var (other, low, high)) yield break;
        lifeBefore = _monsterLife[i];
        foreach (var m in Strike(other.OffHand, HitMonsterOnce(i, low, high, stun, from, melee, now, other, set, by))) yield return m;
        Told(other);

        // Lab only: the line of each hand's blow.
        void Told(AttackUse? blow)
        {
            if (lifeBefore <= 0 || MonsterTrace is not { } labHit) return;
            var (at, her) = (MonsterCell(i, now), PlayerCellAt(now));
            TraceArea(i, now);
            labHit($"lab-hit {MonsterId(i)} by {blow?.Id(set) ?? "plain"} actor {blow?.Actor ?? PlayerId} from {from.X},{from.Y} at {at.X},{at.Y} her {her.X},{her.Y} life {lifeBefore}->{_monsterLife[i]}");
        }
    }

    private IEnumerable<byte[]> HitMonsterOnce(int i, int minimum, int maximum, int stun, (int X, int Y) from, bool melee, double now,
        AttackUse? use = null, int set = 0, uint? by = null)
    {
        if (_monsterLife[i] <= 0 || BossTakesNone(i, now)) yield break;
        if (use?.Companion is uint companion)
        {
            if (FindMinion(companion) is { } striker) foreach (var m in CompanionStrikeHit(striker, use, set, i, minimum, maximum, from, now)) yield return m;
            yield break;
        }
        bool rives = RivesArmour(use, set, i, now);
        if (rives) ((minimum, maximum), set) = (use!.Damage(1), 1);
        // The set's own, its quality in it (`stun` is the table's, for an ammo gem's bolt and a hit without a use).
        if (use is { Ammo: false, Count: > 0 } && use.Value(set, "active_skill_hit_damage_stun_multiplier_+%_final") is not 0 and var ofSet)
            stun = StunIsFreeze(use.FlagsOf(set), now) ? 0 : ofSet;   // Parry's goes over to the freeze buildup
        bool flew = _hitFlown is not null;
        bool meleeHit = melee || by is null && !flew && MeleeOf(use, set);    // `melee` itself is only the form of the message
        uint skill = use?.SkillId ?? _attackSkillInFlight;
        Provoke(i);
        var to = MonsterCell(i, now);
        byte angle = InstanceSkillsPoe2.HitAngle(to.X - from.X, to.Y - from.Y);
        // Defy: "Attack Damage with Hits with Supported Skills is Lucky while you are Surrounded": two rolls, the better one.
        bool defies = use is not null && by is null && use.Modifiers.Stat("attack_damage_is_lucky_if_surrounded") != 0 && Surrounded(now)
            || by is null && AmbushingLocal(use, set, "local_damage_lucky_with_ambushing_skills") != 0;
        int damage = LuckyHit(use, defies ? Math.Max(_random.Next(minimum, Math.Max(minimum, maximum) + 1), _random.Next(minimum, Math.Max(minimum, maximum) + 1)) : LuckyDamage(i, minimum, maximum, now), minimum, maximum);
        int rolledDamage = damage;
        (_hitChords, _hitArrow, _hitArrowOn) = by is null && use is not null ? (use.Chords, use.Arrow, (i, now)) : (Chords.None, Arrows.None, (i, now));
        bool ofWeapon = by is null && WithWeapon(use, set);
        var ends = ofWeapon ? RollEnds(use!, set, maximum) : null;
        if (ends is { } picked) damage = WholeHit(picked.Total);
        double at = RollShare(damage, minimum, maximum);
        int uncritical = damage;
        double unrounded = Unrounded(use, set, ends, uncritical, at, minimum, maximum);
        // Wave 104 (Game_POE2_COMBAT_RULES): accuracy against its evasion (a miss lands nothing) and a crit.
        _hitFinal = by is null && use is { Final: true };
        _hitRangePenalty = use?.Value(set, "accuracy_range_penalty_+%") ?? 0;
        AttackRoll? roll;
        _hitByBallista = use?.ByBallista == true;
        _hitByTrap = by is null && use?.Gem.Is("TriggeredByTrap") == true ? use : null;
        try { roll = CombatRules ? PlayerAttackRoll(i, skill, from, now, damage, use?.OffHand == true, ofWeapon, always: use?.Has(set, "global_always_hit") == true) : null; }
        finally { (_hitByBallista, _hitByTrap) = (false, null); }
        _hitRangePenalty = 0;
        if (CombatRules && roll is null) yield break;
        NoteHitSkill(i, skill);   // wave 95: only a hit that lands earns the kill's and stun's charges
        if (use is not null && by is null) AggravateOld(i, now);
        damage = roll?.Damage ?? damage;
        // `by`: a Living Lightning's hit, of its own action. The Reflection's hits are its own too, its actions unnumbered.
        bool mirrored = use?.Actor is { } copy && copy == _reflection?.Id;
        short? push = KnockbackOf(use, set, i, from);
        yield return TrackHit(melee
            ? InstanceSkillsPoe2.ActionHit(by ?? (mirrored ? use!.Actor!.Value : PlayerId), MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags, angle,
                by is not { } own ? mirrored ? NoActionSequence : use is { Unbound: true } ? null : (ushort?)_clientSequence : _actionSequences.TryGetValue(own, out ushort n) ? ActionSequence(n) : NoActionSequence, knockback: push)
            : ProjectileHitAction   // a projectile's: the cast while current, else its detached clone (PlayerProjectileHit)
                // The mirage's hit names the mirage: its sequences overlap with the player's, whose action the client would take.
                ? use is { Actor: { } actor } ? ShotHit(actor, MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags, angle, push, use.Sequence)
                    : PlayerProjectileHit(skill, MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags, angle, now, push, use?.Sequence)
                : InstanceSkillsPoe2.ActionHit(PlayerId, MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags, angle, sequence: null, knockback: push), i, now);
        foreach (var m in TakeEasyTarget(i, use, flew)) yield return m;
        if (push is short percent)
        {
            PushMonster(i, angle, percent, now);
            if (by is null) KnockedBack(i, skill, now);
            foreach (var m in EasyTargetOnKnockback(i, use, now)) yield return m;
        }
        var types = ends is { Total: > 0 } parts0 ? DamagePoe2.From(e => damage * parts0[e] / parts0.Total)
            : LuckyPhysical(use, set, minimum, maximum, use is null ? DamagePoe2.Of(DamageType.Physical, damage) : OfRoll(AttackDamageTypes(use, set, uncritical, at)), at);
        // A critical hit multiplies the rolled hit, each type of it alike: its types are the roll's, not those of a higher roll of the same sum.
        DamagePoe2 OfRoll(DamagePoe2 parts) => damage == uncritical || uncritical <= 0 ? parts : DamagePoe2.From(e => parts[e] * damage / uncritical);
        if (types.Total > damage || StrikingHandLocal(RollsEnds) != 0) { damage = WholeHit(types.Total); if (roll is { } luckier) roll = luckier with { Damage = damage }; }
        if (use is not null && LightningAtItsEnds(use, set, types, at) is var atEnds && atEnds.Lightning != types.Lightning)
        {
            types = atEnds;
            damage = WholeHit(types.Total);
            if (roll is { } either) roll = either with { Damage = damage };
        }
        if (use?.GainedFlat is { } flat && _hitConditions is not null)
        {
            double rolledTotal = types.Total * unrounded;     // each is added to the hit itself, not to what another one has added
            foreach (var added in AddedByWay(use.Modifiers).ToList())
            {
                var (had, gains2) = (types, flat(set, added, at));
                types = DamagePoe2.From(e => had[e] + (TypesRoundedDown ? rolledTotal : had.Total) * gains2[e]);
                if (roll is { } further) roll = further with { Damage = WholeHit(types.Total) };
            }
        }
        if (use is { Modifiers.IsEmpty: false }) types = SupportedTypes(use, i, types);
        double lightning = types.Lightning;
        if (by is null) types = LuckyLightning(i, types, rolledDamage, minimum, maximum, now);
        if (by is null && use is not null) types = OfBoostedStrike(use, types);
        bool boosted = by is null && use is { Boost: not StrikeBoost.None };
        damage = WholeHit(types.Total);
        if ((boosted || types.Lightning > lightning) && roll is { } luckyRoll) roll = luckyRoll with { Damage = damage };
        if (use is { SplashConverts: true })
        {
            types = SplashConverted(use, set, types, at);
            damage = WholeHit(types.Total);
            if (roll is { } splashHit) roll = splashHit with { Damage = damage };
        }
        if (use?.Growth is not null)
        {
            types = GrownHit(use, set, i, now, types, at, unrounded);
            damage = WholeHit(types.Total);
            if (roll is { } grownHit) roll = grownHit with { Damage = damage };
        }
        List<(string Stat, int Value)> onTarget = by is null && use is not null ? TargetGains(i, spell: false, now) : [];
        // Immolate: "Supported Attacks Gain {0}% of Damage as extra Fire Damage against Ignited enemies".
        if (use?.Modifiers.Stat("non_skill_base_all_damage_%_to_gain_as_fire_with_attacks_vs_burning_enemies") is int burns and not 0 && HasBuff(MonsterId(i), "ignited", now))
            onTarget.Add(("non_skill_base_all_damage_%_to_gain_as_fire", burns));
        if (onTarget.Count > 0 && use?.Gained is { } gains)
        {
            var (share, without) = (gains(set, onTarget), types);
            types = DamagePoe2.From(e => without[e] + without.Total * unrounded * share[e]);
            damage = WholeHit(types.Total);
            if (roll is { } gainedHit) roll = gainedHit with { Damage = damage };
        }
        // Without the calculators (WithPlayerDamage has them in the damage): shares of the hit again.
        if (use is { Typed: null } && (use.FireGain, use.ChaosGain, ArrowRodGain(i, now) + use.LightningGain, use.ColdGain, use.PhysicalGain) is var (asFire, asChaos, asLightning, asCold, asPhysical) && asFire + asChaos + asLightning + asCold + asPhysical > 0)
        {
            double share = types.Total / 100;
            types = types with { Physical = types.Physical + share * asPhysical, Fire = types.Fire + share * asFire, Cold = types.Cold + share * asCold, Lightning = types.Lightning + share * asLightning, Chaos = types.Chaos + share * asChaos };
            damage = WholeHit(types.Total);
            if (roll is { } rolledHit2) roll = rolledHit2 with { Damage = damage };
        }
        if (use?.Way is { More: not 0 } empowered && types.Total > 0)
        {
            var before1 = types;
            types = DamagePoe2.From(e => before1[e] * (100 + empowered.More) / 100);
            damage = WholeHit(types.Total);
            if (roll is { } rolledHit3) roll = rolledHit3 with { Damage = damage };
        }
        var spirit = by is null ? SpiritHitMore(i, now, use?.Typed is not null) : DamagePoe2.From(_ => 1);
        if (spirit != DamagePoe2.From(_ => 1))
        {
            var plain = types;
            types = DamagePoe2.From(e => plain[e] * spirit[e]);
            damage = WholeHit(types.Total);
            if (roll is { } more) roll = more with { Damage = damage };
        }
        var found = FindOnMonster(use, set, i, now);
        bool bled = use is not null && HasBuff(MonsterId(i), "bleeding", now);
        if (use is not null && DebuffMore(use, set, found) * TargetMore(use, set, i, now) * NearMore(use, set, i, now) is var foundMore && foundMore != 1)
        {
            var plain = types;
            types = DamagePoe2.From(e => plain[e] * foundMore);
            damage = WholeHit(types.Total);
            if (roll is { } rolledHit3) roll = rolledHit3 with { Damage = damage };
        }
        if (use is not null && BoostedByNode(use, set) && types.Physical > 0)
        {
            types = types with { Physical = types.Physical * (1 + VampiricBoostPercent / 100.0) };
            damage = WholeHit(types.Total);
            if (roll is { } rolledHit5) roll = rolledHit5 with { Damage = damage };
        }
        if (by is null && use is not null && LegacyFactor(use, now) is var legacy && legacy != 1)
        {
            var plain = types;
            types = DamagePoe2.From(e => plain[e] * legacy);
            damage = WholeHit(types.Total);
            if (roll is { } further) roll = further with { Damage = damage };
        }
        // Before what it has stored, and before mitigation.
        var impaling = by is null ? ImpaleStats(skill, now) : null;   // once for the hit: it sums up the skill's stats
        double physicalCut = types.Physical, cut = ImpalingCold(use, set, types) is > 0 and var crystal ? physicalCut + crystal : ImpaleBase(physicalCut, types.Cold, skill, now, impaling);
        int impales = by is null ? ImpalesInflicted(i, skill, roll is not null && LastAttackCritical, use?.Gem.Effect, now, use is { Empowered: true, Actor: null }, impaling) + TriggeredImpales(use, set) + CrystalImpales(use, set) : 0;
        var extracted = new List<byte[]>();
        bool poisoned = HasBuff(MonsterId(i), "poison", now);
        var impaled = by is null && use is not { UnscalableFire: > 0 } ? ExtractImpale(i, skill, now, extracted, impales, critical: roll is not null && LastAttackCritical, weapon: use is not null, use: use, set: set) : default;
        // "Immediately Freezing enemies which are Primed for Freeze" (Wave of Frost): primed before the hit, as for a Crushing Blow.
        bool freezes = HitDebuffs && use is not null && use.Has(set, "has_freeze_cull") && MonsterPrimedForFreeze(i, now);
        double stance = by is null && use is not null ? MonsterBrokenStance(i, now) : 0;
        double stored = (by is null && use is not null ? MonsterRiven(i, now) : 0) + stance + impaled.Physical;
        if (stored > 0 || impaled.Total > 0)
        {
            types = types with { Physical = types.Physical + stored, Chaos = types.Chaos + impaled.Chaos, Lightning = types.Lightning + impaled.Lightning };
            damage = WholeHit(types.Total);
            if (roll is { } rolledHit4) roll = rolledHit4 with { Damage = damage };
        }
        if (by is null) GainAffinity(types, now);
        double whole = types.Total;
        if (use is { UnscalableFire: > 0 })
        {
            types = DamagePoe2.Of(DamageType.Fire, use.UnscalableFire);
            damage = WholeHit(types.Total);
            if (roll is { } burst) roll = burst with { Damage = damage };
        }
        if (use is { Unscalable: > 0 })
        {
            types = types with { Physical = types.Physical + use.Unscalable };
            damage = WholeHit(types.Total);
            if (roll is { } struck) roll = struck with { Damage = damage };
        }
        bool wasBleeding = _spellDots.Any(d => d.Monster == i && d.Key == "bleeding"), wasFull = AtFullLife(i);
        bool wasShocked = now < SpellAilmentOf(i).ShockUntil, wasFrozen = FrozenForSkills(i, now) || ShattersAsFrozen(i, now);
        var was = LookBefore(i, now);
        var dealt = types;
        // Under the rules each part then meets its own defence, and what follows the hit gets the parts that are left.
        if (roll is { } landed)
        {
            (_hitOfWeapon, _hitEmpowered) = (ofWeapon, use is { Empowered: true });
            try { types = MitigateAttack(i, skill, landed, types, now, weapon: use is not null, own: use is null ? null : name => use.Value(set, name),
                    ignoresArmour: use?.Has(set, "hits_ignore_enemy_monster_physical_damage_reduction") == true || IgnoresReduction()); }
            finally { (_hitOfWeapon, _hitEmpowered) = (false, false); }
            whole = types.Total;
            damage = WholeHit(whole);
            if (by is null && LastAttackCritical) ManaRemnantOnCritical(i, now);
            if (by is null && LastAttackCritical) foreach (var m in BlazingCritical(skill, now)) yield return m;
            if (by is null && LastAttackCritical) GainEnergy(EnergyOnCrit, PowerOf(i) * ThresholdShare(whole, MonsterAilmentThreshold(i)), skill, i, now);
            if (by is null && use?.Actor is null && LastAttackCritical) OnOwnCritical(skill, i, meleeHit, now);
        }
        TraceParts(i, types, by is null && roll is not null && LastAttackCritical);
        int before = _monsterLife[i];
        _hitCritical = by is null && roll is not null && LastAttackCritical;
        int ambushBlood = use is { Ambushing: true, Actor: null } ? BagStat("ambushing_strikes_inflict_corrupted_blood_%_damage_dealt")
            + (by is null ? AmbushingLocal(use, set, "local_ambushing_strikes_inflict_corrupted_blood_%_damage_dealt") : 0) : 0;
        var blow = ofWeapon ? BlowOf(i, now) : default;
        _hitOpens = blow.Stuns;
        _stunHitMelee = meleeHit;      // melee hits build up more stun (InstanceSessionPoe2.Stun.cs)
        _hitStunIncrease = use is { StunsNot: true } ? NoStunBuildup : StunIncrease(use, set, projectile: !melee && flew, now)            + (HitStats && MetresTo(i, now) <= 2 ? S(CombatStatsLocked(now), "hit_damage_stun_multiplier_+%_vs_enemies_at_close_range") : 0)   // by its text
            + (EmpoweredHit(skill) ? S(PassiveStatBag(), "empowered_attack_hit_damage_stun_multiplier_+%") : 0);
        _hitImmobilisation = HitStats ? UsesImmobilisation(use, set, now) : 0;
        NoteShockwaveHit(i, use, set, minimum, maximum);
        (_hitCrushes, _hitBuildsNoStun) = (HitDebuffs && use?.Has(set, CrushingBlow) == true, HitDebuffs && use?.Has(set, "cannot_heavy_stun") == true);
        // "Bow Attacks that Sacrifice a Minion are Pinning": base_all_damage_can_pin on the use (0x141d7a190).
        _hitAllPins = use is not null && by is null && (StrikingHandLocal("local_all_damage_can_pin") != 0
            || use.PhysicalGain > 0 && S(PassiveStatBag(), "sacrificed_minion_bow_attacks_are_pinning") != 0);
        _hitStunDoubled = use is not null && by is null && StrikingHandLocal("local_double_hit_damage_stun_build_up") != 0;
        _hitPhysicalShare = whole > 0 ? Math.Clamp(types.Physical / whole, 0, 1) : 0;    // what of it pins (InstanceSessionPoe2.Pin.cs)
        double consumed = BrokenArmourStun(use, set, i, now);
        (_hitStunMore, _hitLightStuns) = ((use?.StunMore ?? 1) * consumed, HitDebuffs && use?.Has(set, "always_light_stun") == true);
        (_hitStunnedHeavily, _allysStun) = (false, by is not null || use?.Actor is not null);   // a copy of the player is an ally, too
        bool stunnedHeavily = false;
        if (by is null) (_bloodShare, _bloodOfHit) = (HitBloodShare(_hitPhysicalShare ?? 0), true);
        try
        {
            _hitOfWeapon = ofWeapon;
            var dealtNow = WithChaosShare(types.Chaos, whole, () => WithParts(types, () => DamageMonster(i, damage, now, stun, mitigated: roll is not null,
                keepsBlood: ambushBlood > 0 || use is not null && by is null && (types.Physical > 0 && WeaponCorrupts > 0 || SkillCorrupts(use, set) > 0))), cold: types.Cold).ToList();
            _hitOfWeapon = false;
            foreach (var m in dealtNow) yield return m;
            stunnedHeavily = _hitStunnedHeavily;
        }
        finally { _allysStun = false; _hitImmobilisation = 0; (_hitCritical, _hitOfWeapon, _hitOpens) = (false, false, false); (_stunHitMelee, _hitStunIncrease, _hitStunDoubled, _hitAllPins, _hitPhysicalShare, _hitEasyTarget, _hitCrushes, _hitBuildsNoStun, _hitStunnedHeavily, _hitStunMore, _hitLightStuns) = (false, 0, false, false, null, 0, false, false, false, 1, false); (_bloodShare, _bloodOfHit) = (0, false); }
        int overkill = _overkill;
        if (consumed > 1) foreach (var m in ConsumeBrokenArmour(i, now)) yield return m;
        if (ambushBlood > 0) InflictCorruptedBlood(i, (before - _monsterLife[i]) * ambushBlood / 100.0);
        double physicalShare = whole > 0 ? Math.Clamp(types.Physical / whole, 0, 1) : 0;
        _leechTypes = whole > 0 ? DamagePoe2.From(t => types[t] / whole) : null;
        _vampiricLeech = use is not null && BoostedByNode(use, set) ? VampiricBoostPercent * 100 : 0;
        if (use is null || use.Modifiers.IsEmpty)
            foreach (var m in LeechFromHit(null, i, DealtTo(i, before), physicalShare, now)) yield return m;
        if (by is null) NoteDealt(_hitsDealt, now);
        if (use?.Actor is null && by is null) NoteHitKind(meleeHit, flew, DealtTo(i, before), now);
        if (use is { Modifiers.IsEmpty: false })
            foreach (var m in AfterSupportedHit(use.Modifiers, i, before, now, physicalShare)) yield return m;
        _vampiricLeech = 0;
        if (use is not null && by is null) foreach (var m in WeaponCull(i, before, now)) yield return m;
        if (by is null) foreach (var m in SpiritAfterHit(i, before, now)) yield return m;
        if (use?.ByTotem == true) foreach (var m in TotemHit(i, now)) yield return m;
        if (by is null && use is not null)
        {
            foreach (var m in UniqueAfterHit(i, before, attack: true, skill, now, blow.Broken, wasFrozen)) yield return m;
            foreach (var m in ImplicitAfterHit(i, use, skill, now, types.Physical)) yield return m;
            if (SkillCorrupts(use, set) is > 0 and var corrupts) InflictCorruptedBlood(i, whole * corrupts / 100);
            BreakOwnArmour(types.Physical, now);
        }
        // "{0}% chance to deal your Thorns Damage to Enemies you Hit with Melee Attacks".
        if (by is null && use is not null && IsMelee(use.Gem) && Poe2PassiveStats.Enabled && Chance(S(PassiveStatBag(), "melee_attack_deal_thorns_damage_chance_%_on_hit")))
            foreach (var m in Retaliate(i, now, own: true)) yield return m;
        if (ofWeapon) WeaponAggravates(i);
        if (by is null && use is not null && IsMelee(use.Gem)) GainEnergy(EnergyOnMeleeHit, PowerOf(i), use.SkillId, i, now);
        foreach (var m in extracted) yield return m;
        if (by is null) foreach (var m in ImpaleMonster(i, cut, impales, skill, now, stats: TriggeredMagnitude(use, set, skill, impaling), weapon: use is not null)) yield return m;
        foreach (var m in AfterExtraction(i, skill, impaled, poisoned, now)) yield return m;
        if (by is null && use?.Has(set, "cannot_apply_wind_blade") != true) foreach (var m in InflictWindBlades(i, physicalCut, skill, use?.SkillId == skill ? use.Modifiers : GemModifiers(skill), now, OwnWindBlades(use, set) + SwordBlades(skill, use, now))) yield return m;
        if (by is null && wasShocked) foreach (var m in Fulminate(i, skill, (object?)use ?? now, dealt, now)) yield return m;
        if (by is null) foreach (var m in AnvilsWeight(skill, i, types.Total, now)) yield return m;
        if (by is null && use is not null)
        {
            foreach (var m in ChaosBreaks(skill, i, types.Chaos, now)) yield return m;
            foreach (var m in Sunder(use.Modifiers, i, skill, now)) yield return m;
            foreach (var m in CrushedBreaks(skill, i, types.Physical, now)) yield return m;
            foreach (var m in CrushMonster(skill, i, now)) yield return m;
            if (roll is not null && LastAttackCritical) foreach (var m in LoseRageOnCritical(use.Modifiers, now)) yield return m;
        }
        if (by is null) foreach (var m in KillingNodes(i, before, now)) yield return m;
        if (use is null)
        {
            if (by is null) foreach (var m in HeraldsAfterHit(i, to, before > 0, wasShocked, wasFrozen, overkill, now)) yield return m;
            yield break;
        }
        if (stance > 0) foreach (var m in SpendStance(i, now)) yield return m;
        foreach (var m in AfterDebuffHit(use, set, i, found, now)) yield return m;
        foreach (var m in BlindFullLife(skill, i, wasFull, now)) yield return m;
        if (set == 0 && by is null && before > 0 && _monsterLife[i] <= 0 && use.Id(1) == FearNova) foreach (var m in CrushFears(use, i, now)) yield return m;
        if (bled) foreach (var m in AfterBleedingHit(use, set, i, types.Physical, now)) yield return m;
        if (_engulfed.Count > 0) foreach (var m in ExtractShade(use, set, i, now)) yield return m;
        if (MonsterTargetable(i, now) && by is null) foreach (var m in BreakStance(use, set, i, cut, now)) yield return m;
        if (by is null) foreach (var m in DetonateSpearheads(use.Gem, i, now)) yield return m;
        if (MonsterTargetable(i, now)) foreach (var m in StickSpearhead(use, set, i, now)) yield return m;
        if (stunnedHeavily && by is null) EarnStance(use, sand: true);
        if (stunnedHeavily && by is null) foreach (var m in AfterPalmStun(use, set, i, now).Concat(AfterBoneshatter(use, set, i, now)).Concat(AfterWingBlast(use, set, i, now))) yield return m;
        if (by is null) foreach (var m in KaomErupts(use, i, now)) yield return m;
        if (rives && MonsterTargetable(i, now)) foreach (var m in RiveArmour(use, i, cut, now)) yield return m;
        if (by is null) NotePowerHit(i, now);
        foreach (var m in ShockingLeap(use, i, now)) yield return m;
        if (meleeHit && wasBleeding && before > 0 && _monsterLife[i] <= 0) LeaveBloodRemnant(use, i, now);
        if (by is null && before > 0 && _monsterLife[i] <= 0) PurifyCorpse(use, i, now);
        if (MonsterTargetable(i, now)) foreach (var m in AttachArrowRod(use, set, i, now)) yield return m;
        if (poisoned && by is null) LureSerpent(use, set, i, now);
        if (MonsterTargetable(i, now) && set == 0 && poisoned) foreach (var m in TransformPoisons(use, i, now)) yield return m;
        if (MonsterTargetable(i, now) && use.Has(set, "inflict_all_exposure_on_hit")) foreach (var m in ExposeMonster(i, ExposureSeconds, now, skillId: use.SkillId)) yield return m;
        if (MonsterTargetable(i, now)) foreach (var m in OpenToElectrocution(use, set, i, now)) yield return m;
        if (MonsterTargetable(i, now) && by is null) foreach (var m in AttachPustule(use, i, now)) yield return m;
        if (MonsterTargetable(i, now)) foreach (var m in AttackAilments(use, set, i, dealt, now, ofWeapon, blow.Ignites)) yield return m;
        if (by is null) RollAggravation(i, use.Value(set, "base_aggravate_bleeding_on_attack_hit_chance_%"));
        if (_monsterLife[i] > 0 && ofWeapon) foreach (var m in UniqueWeaponHit(skill, i, blow, types, now)) yield return m;
        if (freezes) foreach (var m in FreezePrimed(i, use.SkillId, now)) yield return m;
        if (MonsterTargetable(i, now) && HitDebuffs && use.Value(set, "inflict_exposure_on_hit_%_chance") is > 0 and var exposes && Roll(exposes))
            foreach (var m in ExposeMonster(i, ExposureSeconds, now, skillId: use.SkillId)) yield return m;
        if (MonsterTargetable(i, now)) foreach (var m in MaimOnHit(use, i, now)) yield return m;
        if (MonsterTargetable(i, now)) foreach (var m in WeaponDebuffs(use.SkillId, !use.Has(set, "cannot_daze"), i, now)) yield return m;
        foreach (var m in ExposeAndWitherOnHit(i, use.SkillId, now)) yield return m;
        foreach (var m in WitherFromAmbush(i, use, now)) yield return m;
        bool breaksArmour = !(HitDebuffs && use.Has(set, "cannot_break_armour"));
        if (MonsterTargetable(i, now)) foreach (var m in SunderArmour(use, set, i, now)) yield return m;
        if (MonsterTargetable(i, now) && breaksArmour) foreach (var m in BreakArmour(skill, i, now, SandDiskBreaks(use, set) + StrikingHandLocal("local_apply_X_armour_break_on_hit") + use.EmpoweredBreaks
            + (by is null ? AmbushingLocal(use, set, "local_break_X_armour_with_ambushing_skills") : 0))) yield return m;
        if (wasFrozen) foreach (var m in BreakFrozen(skill, i, types.Physical, now)) yield return m;
        if (MonsterTargetable(i, now) && by is null) foreach (var m in BreakByDamage(skill, i, types.Physical, now)) yield return m;
        // Tumult: the use's Frenzy Charge breaks armour by a share of the physical damage dealt.
        if (MonsterTargetable(i, now) && by is null && breaksArmour && WithCharge(skill, ChargeTypePoe2.Frenzy, "skill_consume_frenzy_charge_to_armour_break_for_%_of_physical_damage") is > 0 and var breaks)
            foreach (var m in BreakArmour(skill, i, (int)(types.Physical * breaks / 100), now)) yield return m;
        if (by is null) foreach (var m in TriggersAfterHit(use.SkillId, use.Modifiers, i, was, roll is not null && LastAttackCritical, now)) yield return m;
        if (by is null && _groundingRods.Count > 0 && use.Has(set, LightningFlag)) foreach (var m in RodStruck(i, MonsterCell(i, now), now)) yield return m;
        if (types.Lightning > 0 && !use.Gem.Effect.Is("SkillGrantedBySupport")) foreach (var m in SummonLivingLightning(use.SkillId, i, now)) yield return m;
        if (by is null) TipFragments(use, i, now);
        if (by is null && use.Actor is null && IsMelee(use.Gem)) CallBolt(i, now);
        if (by is null) foreach (var m in StunforgedStrike(i, use, now)) yield return m;
        if (by is null) foreach (var m in LeaveRune(use, i, now)) yield return m;
        if (before > 0 && _monsterLife[i] <= 0 && by is null) foreach (var m in FlameOnKill(use, now)) yield return m;
        if (IsMelee(use.Gem)) foreach (var m in EmpoweredShockwave(use.SkillId, i, now)) yield return m;
        if (by is null) foreach (var m in Combust(use.SkillId, i, now)) yield return m;
        if (by is null && before > _monsterLife[i] && use.Gem.Effect.Is("ShieldSkill")) foreach (var m in ShieldWave(use.SkillId, now)) yield return m;
        if (by is null && use.Actor is null && IsMelee(use.Gem)) foreach (var m in FirePalm(use.SkillId, use.Sequence, i, now)) yield return m;
        if (by is null && use.Actor is null && IsMelee(use.Gem)) foreach (var m in FireChargedBolts(i, now)) yield return m;
        if (by is null && use.Actor is null && IsMelee(use.Gem)) foreach (var m in CallMoonbeams(use, i, now)) yield return m;
        GainGlory(i, now);
        GainGemGlory(GloryPerAttackHit, i, now);
        foreach (var m in RageOnAttackHit(use, meleeHit, wasBleeding, now)) yield return m;
        if (by is null) foreach (var m in GainFury(use, now)) yield return m;
        if (!use.Gem.Effect.Is("Herald"))
            foreach (var m in HeraldsAfterHit(i, to, before > 0, wasShocked, wasFrozen, overkill, now)) yield return m;
    }

    // The projectiles' flight since the last tick (as the monsters' shots: FlightStep cells at a time, stopped by walls).
    private IEnumerable<byte[]> ProjectilesTick(double now)
    {
        var forked = new List<SkillProjectile>();
        for (int k = 0; k < _skillProjectiles.Count; k++)
        {
            var p = _skillProjectiles[k];
            if (now < p.Release) continue;
            if (p.FromPlayer)
            {
                p.Waits = ArrowsOnBeats;
                // It leaves from where the player is at its release.
                var origin = Walk.Cell(p.Release);
                (p.X, p.Y, p.FromPlayer) = (origin.X, origin.Y, false);
                // A volley at a monster leaves towards where the monster was when the attack's action started
                // (AimAtStart: the client's fire reads the action's +0x150, set from the target object at the start);
                // with Game_POE2_AIM_AT_START=0, where it is at the release (ReleaseAim).
                bool onMonster = p.Target is int t && t >= 0 && t < _monsters.Count;
                var aimCell = !onMonster ? TurnedAim(p.AimCell, p.Release) ?? p.AimCell
                    : AimsAtStart && p.AtStart.Cell is { } started ? started : MonsterCell(p.Target!.Value, p.Release);
                p.Facing = aimCell == origin ? Math.Atan2(p.Uy, p.Ux) : Math.Atan2(aimCell.Y - origin.Y, aimCell.X - origin.X);
                if (p.Spiral is not null) (p.Ux, p.Uy) = SpiralWay(p, origin);
                else if (p.Whirls) (p.Ux, p.Uy) = WhirlWay(p, origin);
                else if (p.Geometry is { } geo && AttackRelease(geo, p, origin, aimCell) is { } leg)
                    (p.X, p.Y, p.Ux, p.Uy) = leg;
                else if (onMonster)
                {
                    (int X, int Y) towards = (aimCell.X - origin.X, aimCell.Y - origin.Y);
                    var (ux, uy) = (p.Pellets > 0 ? BoltBurst(p.Use!, towards, p.Pellets) : null)?[p.VolleyIndex]
                        ?? AttacksPoe2.Volley(towards, p.VolleyCount)[p.VolleyIndex];
                    (p.Ux, p.Uy) = (ux, uy);
                }
                if (p.Use is { } sown && sown.Modifiers.Stat("random_projectile_direction") != 0)    // Salvo
                    (p.Ux, p.Uy) = Poe2Projectiles.RandomDirection((ushort)sown.Sequence, p.VolleyIndex, PlayerId);
                TraceShot(p.Use?.Id(0) ?? "plain", p.X, p.Y, p.Ux, p.Uy, p.CellsPerSecond, now - p.Release);
            }
            if (ArrowsOnBeats && !_onBeat) continue;
            if (p.Waits) (p.Release, p.Waits) = (now, false);
            double reach = Math.Min(p.Length, (now - p.Release) * p.CellsPerSecond);
            bool done = reach >= p.Length, burst = false;
            double? wall = null;
            (int Monster, double Along)? ended = null;
            bool made = false;     // it split or forked
            (int X, int Y)? endedAt = null;   // where it struck its last target
            (int X, int Y)? impact = null;
            var open = ShotOpen(p.CollisionRadius);
            for (double along = p.Flown; along <= reach; along = along >= reach ? double.PositiveInfinity : Math.Min(reach, along + FlightStep))
            {
                var (bx, by) = WayPoint(p, along);
                if (along >= 1 && open?.Invoke((int)Math.Round(bx), (int)Math.Round(by)) == false)
                {
                    if (p.Continuation is { TerrainChainsLeft: > 0 } bounces)
                    {
                        double before = Math.Max(0, along - FlightStep);
                        var foot = WayCell(p, before);
                        if (ChainCandidate(bounces, foot, foot, now) is int off)
                        {
                            bounces.ChainAtWall();
                            ChainOn(p, foot, off, before, now);
                            (reach, done) = (-1, false);
                            break;
                        }
                    }
                    // It bursts at the wall, on the last open ground.
                    (wall, done) = (Math.Max(0, along - FlightStep), true);
                    break;
                }
                if (_residues.Count > 0 && p.Use is { Coat: null } bare && CoatAt(((int)Math.Round(bx), (int)Math.Round(by)), p.Release + along / p.CellsPerSecond) is { } coat)
                    p.Use = bare with { Coat = coat };
                if (p.Energised is null && _barriers.Count > 0)
                    p.Energised = BarrierAt(((int)Math.Round(bx), (int)Math.Round(by)), p.CollisionRadius, p.Release + along / p.CellsPerSecond);
                if (!p.FlameWalled && _flameGates.Count > 0
                    && FlameWallAt(((int)Math.Round(bx), (int)Math.Round(by)), p.CollisionRadius, p.Release + along / p.CellsPerSecond) is { } flames) TakeFlameWall(p, flames);
                if (_gasClouds.Count + _minionGas.Count + _spellGas.Count + _oil.Count + _oiled.Count + _spears.Count + _explosiveSpears.Count + _lodged.Count + _trapBombs.Count + _plannedGrenades.Count > 0 && IsDetonator(p.Use?.Gem))   // "explode on contact"
                    foreach (var msg in DetonateAround(((int)Math.Round(bx), (int)Math.Round(by)), 0, now)) yield return msg;
                if (_tornados.Count > 0 && TornadoAt(p, bx, by, now) is { } tornado)
                {
                    forked.AddRange(Copies(p, tornado, now));
                    (done, burst, made) = (true, true, true);
                    break;
                }
                (ended, endedAt) = (null, null);
                if (_thrownWeapons.Count > 0)
                {
                    PassConduits(p, bx, by, forked, now);
                    if (TempestAt(p, bx, by) is { } tempest)
                    {
                        if (CopyThrough(p, tempest, now) is { } copy)
                        {
                            forked.Add(copy);
                            (done, burst, made) = (true, true, true);
                            break;
                        }
                    }
                }
                int? size = SizeAt(p, ((int)Math.Round(bx), (int)Math.Round(by)), along);
                if (_rods.Count > 0 && size is int near && RodStruckBy(p, near, bx, by, now) is { } rod)
                {
                    p.Hits.Objects.Add(rod);
                    ChargeRod(rod, p.Use!, now, "arrow");
                    if (p.Follows) foreach (var msg in AttackFollowUps(p.Use!, rod.Cell, null, (p.Ux, p.Uy), now, rod)) yield return msg;
                    if (p.Continuation is { } onward)
                    {
                        // The client's fork asks only for a target object it struck (0x141d04b70), which a rod is.
                        int? nextTo = onward.ChainsLeft > 0 ? ChainCandidate(onward, rod.Cell, ((int)Math.Round(bx), (int)Math.Round(by)), now) : null;
                        var step = onward.Next(nextTo is not null);
                        if (step == ProjectileContinuationPoe2.Step.Pierce) continue;
                        if (step == ProjectileContinuationPoe2.Step.Fork) { forked.AddRange(ForkFrom(p, onward, rod.Cell, along, now)); made = true; }
                        if (step == ProjectileContinuationPoe2.Step.Chain && nextTo is int linked)
                        {
                            ChainOn(p, rod.Cell, linked, along, now);
                            (reach, done) = (-1, false);
                            break;
                        }
                    }
                    (done, burst) = (true, true);
                    break;
                }
                if (size is int close && CrystalStruckBy(p, close, bx, by) is { } crystal)
                {
                    p.Hits.Objects.Add(crystal);
                    foreach (var msg in StrikeStandingBy(crystal, p.Minimum, p.Maximum, now, p.Use, p.Set, (p.X, p.Y))) yield return msg;
                    (wall, done) = (along, true);
                    break;
                }
                if (size is int icy && IceAt(((int)Math.Round(bx), (int)Math.Round(by)), icy, now) is { } ice)
                {
                    bool breaks = ShattersIce(p.Use) || AttackPushesIce(p.Use, p.Set, ice.Cell, (bx, by));
                    foreach (var msg in StrikeIce(ice, breaks ? double.MaxValue : Roll((p.Minimum, Math.Max(p.Minimum, p.Maximum))), now)) yield return msg;
                    (wall, done) = (along, true);
                    break;
                }
                if (size is int wide && p.Use is { } venomous && PustuleMet(((int)Math.Round(bx), (int)Math.Round(by)), wide, p.Hits.Objects) is { } pustule)
                {
                    p.Hits.Objects.Add(pustule);
                    if (pustule.Use.Gem.Effect.Id != venomous.Gem.Effect.Id) PoisonObjects(venomous, p.Set, [pustule], now);
                    var step = p.Continuation?.Next(false) ?? (p.PierceLeft-- > 0 ? ProjectileContinuationPoe2.Step.Pierce : ProjectileContinuationPoe2.Step.Stop);
                    if (step == ProjectileContinuationPoe2.Step.Pierce) continue;
                    if (step == ProjectileContinuationPoe2.Step.Fork) { forked.AddRange(ForkFrom(p, p.Continuation!, pustule.Cell, along, now)); made = true; }
                    (wall, done) = (along, true);
                    break;
                }
                int? struck = null;
                for (int i = 0; size is not null && i < _monsters.Count && struck is null; i++)
                {
                    if (!MeetsShots(i) || p.Struck.Contains(i) || p.Own.Contains(i) || p.Before + along <= NoTouchCells(p.Use?.Modifiers)) continue;
                    // The client's touch (Poe2Projectiles.Touches: the monster's body and the projectile's
                    // CollisionRadius, 1 for the arrow and wand rows, DefaultArrow / WandProjectile) at the cell the
                    // point is in; Game_POE2_PROJECTILE_GEOMETRY=0 keeps the earlier width.
                    if (ProjectileGeometry ? ProjectileTouches(i, ((int)Math.Round(bx), (int)Math.Round(by)), size.Value, now)
                        : WithinProjectileWidth(MonsterPosition(i, now), bx, by)) struck = i;
                }
                if (struck is not int hit) continue;
                // The impact (its area, the next chain) is at the monster struck.
                var point = MonsterCell(hit, now);
                p.Struck.Add(hit);
                p.Own.Add(hit);
                if (p.Continuation is { } arrived) p.Hits.Aimed.Remove(arrived);
                impact = point;
                endedAt = point;
                var source = ((int)Math.Round(p.X), (int)Math.Round(p.Y));
                var met = p.Continuation?.HitConditions ?? new HashSet<string>();   // a fork's or a pierce's conditional "more"
                int pierced = p.Continuation?.PiercedEnemies ?? 0;
                bool ignited = HasBuff(MonsterId(hit), "ignited", now), frozen = IsMonsterFrozen(hit, now);   // as the projectile finds it
                bool wasBroken = MonsterArmourFullyBroken(hit, now);
                bool feeds = p.Continuation is { PoisonedChains: > 0 } hungry && Poisoned(MonsterId(hit), now) && hungry.MeetPoisoned(PoisonsToCarry(hit, now));
                (_hitFlown, _hitClone) = (p.Before + along, p.Clone);
                if (p.Use?.Gem.Is("Merging") == true) Merge(p, hit, source, p.Before + along);
                else foreach (var msg in WithHitConditions(met, pierced, () => HitMonster(hit, p.Minimum, p.Maximum, p.Stun, source, melee: false, now, p.Use, p.Set))) yield return msg;
                (_hitFlown, _hitClone) = (null, null);
                if (p.Energised is { } barrier) foreach (var msg in VoltaicBeams(barrier, hit, point, now)) yield return msg;
                if (!feeds && p.Continuation is { Carried.Count: > 0 } carrier)
                    foreach (var msg in SpreadCarried(carrier.Carried, hit, now)) yield return msg;
                foreach (var msg in ComboOfAnyHit(p.Use, 0, now)) yield return msg;
                _hitClone = p.Clone;
                if (p.Radius > 0)
                    foreach (int i in ProjectileArea(p, point, now).Take(p.Use?.ExtraTargets() ?? int.MaxValue).ToList())
                    {
                        p.Own.Add(i);
                        foreach (var msg in WithHitConditions(met, pierced, () => HitMonster(i, p.Minimum, p.Maximum, p.Stun, point, melee: false, now, p.Use, p.Set))) yield return msg;
                    }
                _hitClone = null;
                if (p is { Follows: true, Use: { } use } && (!p.Lands || p.Explodes))
                {
                    burst = p.Burst = true;
                    _finalTarget = FinalTarget(p);
                    foreach (var msg in AttackFollowUps(use, point, hit, (p.Ux, p.Uy), now)) yield return msg;
                    _finalTarget = true;
                }
                forked.AddRange(TempestCopies(p, hit, point, along, now));
                if (ShockchainPierces(p, hit, now)) continue;
                if (PiercesNear(p, hit, now)) continue;
                if (p.Continuation is { } cont)
                {
                    bool freely = hit is int bled && ChainsFreely(p.Use, bled, now);
                    if (p.Hunts && Deathtouched(hit, now)) cont.ChainAlways();
                    int? chainTo = cont.ChainsLeft > 0 || freely ? p.Hunts ? HuntedNext(cont, point, now) : ChainCandidate(cont, point, ((int)Math.Round(bx), (int)Math.Round(by)), now, hit) : null;
                    var step = PiercesBroken(cont, hit, now) ? ProjectileContinuationPoe2.Step.Pierce : hit is int struckOne && (AlwaysPierces(struckOne, now) || p.Returning && p.Use?.Has(0, "returning_projectiles_always_pierce") == true) ? cont.PierceFreely() : cont.Next(chainTo is not null, chainFree: freely, ignited: ignited, frozen: frozen);
                    if (step == ProjectileContinuationPoe2.Step.Pierce)
                    {
                        p.PiercedBroken |= wasBroken;
                        continue;
                    }
                    ended = (hit, along);
                    if (step is ProjectileContinuationPoe2.Step.Split or ProjectileContinuationPoe2.Step.Fork) (ended, made) = (null, true);
                    if (step == ProjectileContinuationPoe2.Step.Split)
                    {
                        burst = true;
                        forked.AddRange(MadeFrom(p, cont, point, along, SplitDirections(point, cont, now), now));
                    }
                    if (step == ProjectileContinuationPoe2.Step.Fork)
                    {
                        burst |= p.Length - along > 1;   // its children go on to what follows where they strike or land
                        forked.AddRange(ForkFrom(p, cont, point, along, now));
                        made = true;
                    }
                    else if (step != ProjectileContinuationPoe2.Step.Split) endedAt = point;
                    if (step == ProjectileContinuationPoe2.Step.Chain && chainTo is null)
                    {
                        ChainNowhere(p, cont, point, along, now);
                        (reach, done) = (-1, false);
                        break;
                    }
                    if (step == ProjectileContinuationPoe2.Step.Chain && chainTo is int chained)
                    {
                        ChainOn(p, point, chained, along, now);
                        (reach, done) = (-1, false);
                        break;
                    }
                    done = true;
                    break;
                }
                if (p.PierceLeft > 0) { p.PierceLeft--; continue; }
                if (p.ChainsLeft > 0 && ChainTarget(p, point, now) is int next)
                {
                    var to = MonsterCell(next, now);
                    double dx = to.X - point.Item1, dy = to.Y - point.Item2, d = Math.Max(1e-9, Math.Sqrt(dx * dx + dy * dy));
                    (p.X, p.Y, p.Ux, p.Uy, p.Release, p.Flown, p.Length) = (point.Item1, point.Item2, dx / d, dy / d, now, 0, AttacksPoe2.ChainCells);
                    p.Turned = true;
                    p.ChainsLeft--;
                    (reach, done) = (-1, false);
                    break;
                }
                (endedAt, done) = (point, true);
                break;
            }
            if (p.Use is { Actor: null } flying && p.VolleyIndex == (p.VolleyCount - 1) / 2 && _bountied.Count > 0)
                foreach (var msg in SoaringTrail(flying.SkillId, (p.X + p.Ux * p.Flown, p.Y + p.Uy * p.Flown), (p.X + p.Ux * Math.Max(p.Flown, reach), p.Y + p.Uy * Math.Max(p.Flown, reach)), now)) yield return msg;
            if (reach >= 0)
            {
                LanceWake(p, p.Flown, Math.Min(reach, wall ?? reach), now);
                p.Flown = reach;
            }
            if (!done) continue;
            if (p.Use is { Surges.Count: > 0 } surged && !p.Copied && p.Continuation is not { Forked: true })
            {
                double far = wall ?? p.Flown;
                foreach (var msg in SurgingBlasts(surged, impact ?? WayCell(p, far), now)) yield return msg;
            }
            // It struck nothing that set its further sets off: they follow at the wall, or where it lands.
            if (p is { Follows: true, Use: { } landed } && (!p.Burst && !burst && (wall is not null || p.Lands) || WallBursts && wall is not null && BurstsAtWalls(landed)))
            {
                double at = wall ?? p.Flown;
                var cell = WayCell(p, at);
                if (p.Radius > 0 && p.Lands)
                    foreach (int i in ProjectileArea(p, cell, now).ToList())
                        foreach (var msg in HitMonster(i, p.Minimum, p.Maximum, p.Stun, cell, melee: false, now, p.Use, p.Set)) yield return msg;
                foreach (var msg in AttackFollowUps(landed, cell, null, (p.Ux, p.Uy), now)) yield return msg;
            }
            if (!made && (ended is not null || !burst) && TurnsBack(p, ended, wall, now)) continue;
            if (p.Use is { } flown && (endedAt is not null || !burst))
                DropSupportCaltrop(flown, endedAt ?? WayCell(p, wall ?? p.Flown), now);
            if (p.Continuation is { } finished) p.Hits.Aimed.Remove(finished);
            if (p.Ends is { } ends)
            {
                double stop = wall ?? p.Flown;
                foreach (var msg in ends(endedAt ?? WayCell(p, stop), now)) yield return msg;
            }
            _skillProjectiles.RemoveAt(k--);
            if (p.Surges is not null && !(made && ended is null))
            {
                double far = wall ?? ended?.Along ?? p.Flown;
                foreach (var msg in WeaponSurgingBlasts(p, WayCell(p, far), now)) yield return msg;
            }
        }
        foreach (var msg in MergedHits(now)) yield return msg;
        // A fork's projectiles fly from the next tick (released now: they make up the time since).
        _skillProjectiles.AddRange(forked);
    }

    // "{0}% chance for Projectiles to Pierce Enemies within 3m distance of you", beside the pierces it has: rolled at each
    // (inferred); none for a projectile that cannot pierce.
    private bool PiercesNear(SkillProjectile p, int i, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "projectile_chance_to_piece_vs_enemies_within_3m_distance_of_player") is not (> 0 and var chance)
            || p.Continuation?.CannotPierce == true || p.Continuation is null && p.PierceLeft > 0 || MetresTo(i, now) > 3 || _random.Next(100) >= chance) return false;
        p.Continuation?.PierceFreely();
        return true;
    }

    // The projectiles a fork at `point` makes, with the range the parent had left.
    private static List<SkillProjectile> ForkFrom(SkillProjectile p, ProjectileContinuationPoe2 cont, (int X, int Y) point, double along, double now) =>
        MadeFrom(p, cont, point, along, ProjectileContinuationPoe2.ForkDirections((p.Ux, p.Uy), cont.ForkSpread, cont.ForkCount), now, forks: true);

    private static List<SkillProjectile> MadeFrom(SkillProjectile p, ProjectileContinuationPoe2 cont, (int X, int Y) point, double along,
        IEnumerable<(double X, double Y)> directions, double now, bool forks = false)
    {
        var made = new List<SkillProjectile>();
        double left = p.Length - along;
        if (left <= 1) return made;
        foreach (var (fx, fy) in directions)
        {
            var child = forks ? cont.Child() : cont.SplitChild();
            var one = new SkillProjectile
            {
                X = point.X, Y = point.Y, Ux = fx, Uy = fy, Release = now, Length = left, Radius = p.Radius, Before = p.Before + along,
                Facing = p.Facing, VolleyIndex = p.VolleyIndex,
                Minimum = p.Minimum, Maximum = p.Maximum, Stun = p.Stun, FromPlayer = false,
                CollisionRadius = p.CollisionRadius, CellsPerSecond = p.CellsPerSecond,
                Use = p.Use, Set = p.Set, Follows = p.Follows, Lands = p.Lands, Explodes = p.Explodes, FlameWalled = p.FlameWalled, Energised = p.Energised, Hunts = p.Hunts, Copied = p.Copied, CopiedBy = p.CopiedBy,
                Continuation = child, Hits = child.Hits, Own = [.. p.Own],
            };
            made.Add(one);
        }
        return made;
    }

    // Mana Tempest's split of an attack's projectile, as of a spell's (TempestSplit): copies from the monster struck to others near it.
    private List<SkillProjectile> TempestCopies(SkillProjectile p, int monster, (int X, int Y) point, double along, double now)
    {
        var made = new List<SkillProjectile>();
        if (p is not { Use.TempestSplits: > 0 and var splits, Continuation: { Split: false } state }) return made;
        state.Split = true;
        foreach (var way in TempestWays(splits, monster, point, now))
        {
            var child = state.SplitCopy(monster);
            made.Add(new SkillProjectile
            {
                X = point.X, Y = point.Y, Ux = way.X, Uy = way.Y, Release = now, Length = p.Length, Radius = p.Radius, Before = p.Before + along,
                Facing = p.Facing, VolleyIndex = p.VolleyIndex, Minimum = p.Minimum, Maximum = p.Maximum, Stun = p.Stun, FromPlayer = false,
                CollisionRadius = p.CollisionRadius, CellsPerSecond = p.CellsPerSecond,
                Use = p.Use, Set = p.Set, Follows = p.Follows, Lands = p.Lands, Explodes = p.Explodes, FlameWalled = p.FlameWalled, Energised = p.Energised, Hunts = p.Hunts, Copied = p.Copied, CopiedBy = p.CopiedBy,
                Continuation = child, Hits = child.Hits, Own = [.. p.Own],
            });
        }
        return made;
    }

    // The projectile turns at `point` to the monster it chains to.
    private void ChainOn(SkillProjectile p, (int X, int Y) point, int to, double along, double now)
    {
        var cell = MonsterCell(to, now);
        double dx = cell.X - point.X, dy = cell.Y - point.Y, d = Math.Max(1e-9, Math.Sqrt(dx * dx + dy * dy)), left = p.Length - along;
        p.Before += along;
        if (p.Continuation is { } cont) p.Hits.Aimed[cont] = to;
        (p.X, p.Y, p.Ux, p.Uy, p.Release, p.Flown, p.Length) = (point.X, point.Y, dx / d, dy / d, now, 0, Math.Max(left, d + 2));
        p.Turned = true;
    }

    // With no one to chain to: the client turns the projectile's own facing (0x141d144e5), from the target it struck.
    private void ChainNowhere(SkillProjectile p, ProjectileContinuationPoe2 cont, (int X, int Y) point, double along, double now)
    {
        double turn = cont.RandomTurn(p.Use?.Sequence ?? 0, (byte)(2 + p.VolleyIndex), PlayerId), c = Math.Cos(turn), s = Math.Sin(turn), left = p.Length - along;
        p.Before += along;
        p.Hits.Aimed.Remove(cont);
        (p.X, p.Y, p.Ux, p.Uy, p.Release, p.Flown, p.Length) = (point.X, point.Y, p.Ux * c - p.Uy * s, p.Ux * s + p.Uy * c, now, 0, left);
        p.Turned = true;
    }

    // Cobra Lash: "spreads that target's non-Necrotic Poison to each subsequent target Hit", each poison to none it has been on.
    internal sealed record CarriedPoison(double PerSecond, double Seconds, int Limit, HashSet<int> Had);

    private List<CarriedPoison> PoisonsToCarry(int i, double now) =>
        [.. _spellDots.Where(d => d.Monster == i && d.Until > now && PlainPoison(d)).Select(d => new CarriedPoison(d.Inflicted, d.Seconds, d.Limit, [.. d.Had, i]))];

    private IEnumerable<byte[]> SpreadCarried(List<CarriedPoison> carried, int to, double now)
    {
        var sent = new List<byte[]>();
        foreach (var poison in carried)
            if (MonsterAlive(to) && poison.Had.Add(to)) sent.AddRange(AddPoison(to, "poison", poison.PerSecond, poison.Seconds, poison.Limit, poison.Had, now));
        return sent;
    }

    // With which size of its own a projectile asks who it meets in a cell of its way: its row's CollisionRadius in each it steps into, none in the
    // one it is made in, asked once as it leaves (Poe2Projectiles.StartTouches); null where it asks nothing. The earlier rule without the geometry.
    private int? SizeAt(SkillProjectile p, (int X, int Y) cell, double along) =>
        !ProjectileGeometry || cell != ((int)Math.Round(p.X), (int)Math.Round(p.Y)) ? p.CollisionRadius
            : along <= 0 && !p.Turned ? Poe2Projectiles.StartRadius : null;

    // The standing crystal (or anvil) an attack's projectile of this size touches at a point of its way, or null; a bell lets it by.
    private StandingObject? CrystalStruckBy(SkillProjectile p, int size, double x, double y) => _standing.Count == 0 || p.Use is null ? null
        : _standing.FirstOrDefault(o => !o.Bell && !p.Hits.Objects.Contains(o) && Distance(o.Cell, ((int)Math.Round(x), (int)Math.Round(y))) <= o.Size + size);

    // The chains the player and the weapon give a projectile attack, as the client adds them (0x142790390, 0x142790630): the
    // additional ones, and one more by the sum of the chances, which the action rolls once for all of its projectiles.
    private int AddedChains(AttackUse use, double now)
    {
        var s = CombatStatsLocked(now);
        return use.SpiralCharges * use.Value(0, "spiral_volley_X_chains_per_frenzy_charge_consumed") + S(s, "attacks_num_of_additional_chains")
            + (Poe2ProjectileCount.ChainsOnceMore(use.Modifiers.Stat(Poe2ProjectileCount.ChainChance), use.Sequence, use.Actor ?? PlayerId) ? 1 : 0);
    }

    // The bolts one load gives: the ammunition's, its supports' (Double Barrel, Streamlined Rounds) (its quality's too) and the player's, times the increase, rounded (the client's 0x1427da771).
    private int ClipOf(uint skillId, double now) => GemOf(skillId) is { } g && GemCombat(skillId)?.Shot is { } shot
        ? LoadOf((SkillCooldownPoe2.SkillStats(g.Gem, g.Level)?.GetValueOrDefault("base_number_of_crossbow_bolts") is > 0 and var own ? own : shot.Bolts)
            + LoadingModifiers(skillId).Stat("base_number_of_crossbow_bolts") + LoadingModifiers(skillId).Stat("support_double_barrel_number_of_crossbow_bolts_+"), now) : 0;

    private int LoadOf(int bolts, double now)
    {
        var s = CombatStatsLocked(now);
        return Math.Max(1, (int)Math.Round((bolts + S(s, "base_number_of_crossbow_bolts")) * (100 + S(s, "number_of_crossbow_bolts_+%")) / 100.0, MidpointRounding.AwayFromZero));
    }

    // A gem attack's projectile budgets (ProjectileContinuationPoe2): its main set's stats and flags at its level with
    // its compatible supports; null for a skill id that is not a socketed gem's.
    // The hit's own pierce and chains (gems.py's from the same stats: 255 for always_pierce) stand in for a stat the
    // stat set does not name.
    private ProjectileContinuationPoe2? AttackContinuation(AttackUse use, Poe2Gems.Hit hit, double now, int chainRange = ProjectileContinuationPoe2.BaseChainRangeCells)
    {
        // The bow's own attack has budgets when its wearer gives it some.
        bool own = use.Arrow != Arrows.None || use.Modifiers is { Fork: true } or { PierceCount: > 0 } or { PierceChance: > 0 } || use.Modifiers.Stat(ProjectileContinuationPoe2.SplitStat) > 0;
        if ((GemOf(use.SkillId)?.Level ?? (own ? 1 : 0)) is not (> 0 and var level)) return null;
        var stats = SkillCooldownPoe2.SkillStats(use.Gem, level);
        var flags = use.Gem.Effect.Sets is [var set, ..] ? set.Flags : [];
        int added = AddedChains(use, now);
        if (use.Arrow == Arrows.Crescendo) added += CrescendoChains;
        int Stat(string n) => (n == "number_of_chains" ? added : 0) + (stats.TryGetValue(n, out int v) ? v : n switch
        {
            "number_of_chains" => hit.Chains,
            "projectile_base_number_of_targets_to_pierce" when hit.Pierce != Poe2Gems.PierceAll => hit.Pierce,
            _ => 0,
        }) + (n == "projectile_base_number_of_targets_to_pierce" && use.Gem.Effect.Is("Bow") ? S(CombatStatsLocked(now), "arrow_base_number_of_targets_to_pierce") : 0)
            + (n == ProjectileContinuationPoe2.ForkChance ? S(PassiveStatBag(), n) : 0)
            + (n == "number_of_additional_forks_base" ? ForksAfterMelee(now) : 0);
        bool Flag(string n) => flags.Contains(n) || use.Electric && use.Has(ElectricOilSet, n) || n == "always_pierce" && (hit.Pierce == Poe2Gems.PierceAll || (use.Chords & Chords.Pierce) != 0 || use.Arrow == Arrows.Reversing);
        var made = ProjectileContinuationPoe2.Of(use.Modifiers, Stat, Flag, () => _random.Next(100), TerrainRoll(use.Sequence), Gamble(use.Sequence), chainRange,
            () => ProjectileContinuationPoe2.ForkRoll(use.Sequence, PlayerId),
            use.Gem.Is("Bow") && S(CombatStatsLocked(now), "arrows_always_pierce_after_forking") != 0,
            splits: use.Arrow == Arrows.Splinter ? ArrowSplits : 0);
        (made.PoisonedChains, made.AnyWay) = (use.Value(0, ProjectileContinuationPoe2.PoisonedChainsStat), Flag(ProjectileContinuationPoe2.AnyWayFlag));
        return made;
    }

    // The release geometry of a gem attack's volley (an arrow, a thrown spear, a grenade): the effect's main stat set's
    // release flags (Poe2Projectiles.ReleaseStats), the contact position of the clip the client plays, the fan's stats
    // and the Projectiles row's UseTargetLocation and CollisionCandidateRadius when the row is known by name.
    private VolleyGeometry AttackVolleyGeometry(Poe2Gems.Effect effect, double seconds, SkillModifiers modifiers, int own = 0)
    {
        bool Has(string flag) => effect.Flag(own, flag);
        int Stat(string stat) => effect.Stat(null, own, stat);
        var row = Poe2Spells.ProjectileRows.GetValueOrDefault(effect.Id);
        var stats = ReleaseStatsOf(Has, Stat("projectile_firing_forward_distance_override"), Stat("minimum_projectile_target_distance_+"),
            row?.CandidateRadius, effect.Id);
        var contact = PlayerContactAt(effect.Id, seconds);
        if (contact is null && (stats.ContactPosition || stats.ContactDirection))
            Poe2AnimationClips.NoteGap($"player {ClassRow.ObjectType} {effect.Id} contact position",
                "player-clips.json has no contactAt for the clip (regenerate it with scripts/re/poe2/player_clips.py): the projectiles start 30 units ahead of the player's cell");
        var fan = new Poe2Projectiles.FanStats(Stat("total_projectile_spread_angle_override"), Stat("multiple_projectiles_projectile_spread_+%"),
            Stat("fixed_projectile_spread"), Has("projectile_remove_default_spread"), Stat("minimum_per_projectile_spread_angle_degrees"),
            row?.UseTargetLocation == true, Has("reverse_projectile_spread"), Has("projectiles_nova") || modifiers.Stat("projectiles_nova") != 0);
        return new VolleyGeometry(stats, contact, fan);
    }

    // A volley arrow's start cell and direction (cells) from the client's release (Poe2Projectiles.Fire, then Fan: the
    // arrow's own fan point), computed once for the volley at its release; null keeps the earlier straight line.
    private (double X, double Y, double Ux, double Uy)? AttackRelease(VolleyGeometry geo, SkillProjectile p, (int X, int Y) origin, (int X, int Y) aimCell)
    {
        if (!geo.Done)
        {
            geo.Done = true;
            float facing = Poe2Projectiles.Facing(origin, aimCell) ?? Poe2Projectiles.Facing(p.UseFrom, p.AimCell) ?? 0f;
            geo.Release = Poe2Projectiles.Fire(origin, aimCell, geo.Contact, facing, geo.Stats, OwnCellAim ? ReleaseSeed(p.Use?.Sequence ?? _clientSequence, p.Use?.Actor) : null, ShotOpen(),
                geo.Stats.CheckTargetsBetween ? ProjectileCandidates(p.Release) : null);
            if (geo.Release is { } made)
            {
                geo.Points = Poe2Projectiles.Fan(made, p.VolleyCount, geo.Fan);
                LastRelease = (made, geo.Points);
            }
        }
        if (geo.Release is not { } release || geo.Points is not { } points || p.VolleyIndex >= points.Length) return null;
        var spawn = release.SpawnCell;
        // A burst has its own directions, not a fan's.
        if (p.Pellets > 0 && BoltBurst(p.Use!, (aimCell.X - origin.X, aimCell.Y - origin.Y), p.Pellets) is { } burst)
            return (spawn.X, spawn.Y, burst[p.VolleyIndex].X, burst[p.VolleyIndex].Y);
        var u = (points[p.VolleyIndex] - release.Spawn).Unit();
        if (u.IsZero) return null;
        return (spawn.X, spawn.Y, u.X, u.Y);
    }

    // The live monsters in a projectile's area round a cell that it has not hit itself, the nearest first.
    private IEnumerable<int> ProjectileArea(SkillProjectile p, (int X, int Y) cell, double now) =>
        Enumerable.Range(0, _monsters.Count)
            .Where(i => _monsterLife[i] > 0 && !p.Own.Contains(i) && InArea(i, cell, p.Radius + AreaSlack, now))
            .OrderBy(i => Distance(MonsterCell(i, now), cell));

    // The nearest live monster within ChainCells of the point that the projectile has not struck.
    private int? ChainTarget(SkillProjectile p, (int X, int Y) point, double now)
    {
        int? best = null;
        double nearest = AttacksPoe2.ChainCells;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MeetsShots(i) || p.Struck.Contains(i)) continue;
            double d = Distance(MonsterCell(i, now), point);
            if (d <= nearest && ChainLineClear(point, MonsterCell(i, now))) (best, nearest) = (i, d);
        }
        return best;
    }
}
