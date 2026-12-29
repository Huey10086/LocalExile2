using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What an attack gem's hit does beyond its weapon damage, for every gem alike from its stat sets (gems.json): the damage
/// types (active_skill_base_physical_damage_%_to_convert_to_*, then the supports' conversions), the ailments of those
/// types, poison and bleeding, the supports' on-hit effects (Execute, culling, leech), the cap on extra targets, and the
/// gem's further stat sets that follow the hit (<see cref="AttackFollowUpsPoe2"/>: an explosion, a later bolt, shards, a
/// poison cloud). The numbers are the data's; which set follows what is not in it, so the table names the sets.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>How often a poison cloud poisons what stands in it, in seconds (ours).</summary>
    public const double PoisonCloudTickSeconds = 0.5;

    // One use of an attack gem, kept with its hits and projectiles: a hit that lands later still has its own skill's data.
    internal sealed record AttackUse(uint SkillId, Poe2Gems.Gem Gem, Poe2Gems.Combat? Combat, AttackPoe2 Weapon, SkillModifiers Modifiers, bool Ammo)
    {
        // A set's hit by type with so much more increased damage and these gains (the conditions met at the hit; they add up with the
        // ones the use has), at this place of its range (0 to 1).
        public Func<int, int, Dictionary<string, int>?, DamagePoe2, double, DamagePoe2>? Growth { get; init; }

        /// <summary>The Toxic Residue on its projectile: more poison effect, percent; null: none (InstanceSessionPoe2.ToxicResidue.cs).</summary>
        public int? Coat { get; init; }
        // The use of a projectile that has passed a Flame Wall (InstanceSessionPoe2.FlameWallShots.cs).
        public Func<FlameWallAddedPoe2, AttackUse>? Walled { get; init; }

        // What gains of the hit's own (by its target) add of each type, as a share of the whole hit without them.
        public Func<int, List<(string Stat, int Value)>, DamagePoe2>? Gained { get; init; }
        // What flat added damage makes of each point of the hit without it: the set, the damage, where the roll stands.
        public Func<int, AddedOnWay, double, DamagePoe2>? GainedFlat { get; init; }

        // Its action's sequence, from which the client rolls (StartPlayerAction).
        public ushort Sequence { get; init; } = NoActionSequence;

        // The numbers its action's copies get, one after the other.
        public CloneNumbers Clones { get; init; } = new();

        // Where it was aimed, relative to the player.
        public (int X, int Y) Aim { get; init; }

        // It strikes with the off hand's weapon (InstanceSessionPoe2.DualWield.cs), and the same attack of the off hand that
        // lands with this one.
        public bool OffHand { get; init; }
        public AttackUse? Other { get; init; }

        // Both weapons hit with every set of it (AsAttack).
        public bool Both { get; init; }

        // Whose action it is when not the player's: the mirage's, which numbers its actions itself.
        public uint? Actor { get; init; }

        // The companion that strikes with its own damage (InstanceSessionPoe2.DemonMagus.cs).
        public uint? Companion { get; init; }

        // The Mantra of Destruction that empowers it (InstanceSessionPoe2.MonkBuffs.cs).
        public Mantra? Mantra { get; init; }

        // Stats its sets have beside the gem's own (what a bell's ailments give its shockwave).
        public IReadOnlyDictionary<string, int>? Extra { get; init; }

        // How far the player moves during it, for Momentum (InstanceSessionPoe2.MovedDistance.cs).
        public UseWay? Way { get; init; }

        // Its plants are Overgrown (Lifesprig, InstanceSessionPoe2.Coatings.cs), or the totem that uses it is (InstanceSessionPoe2.TotemNodes.cs).
        public bool Overgrown { get; init; }

        // Its damage is a splash's under Divine Strikes: all of it lightning.
        public bool SplashConverts { get; init; }

        // It fired the last bolt loaded.
        public bool FinalBolt { get; init; }

        // Its hits are a detonation's.
        public bool Detonates { get; init; }

        // One grenade of several that are thrown one after another (InstanceSessionPoe2.GrenadeSeries.cs).
        public bool InTurn { get; init; }

        // What it does once, however many it hits.
        public UseOnce Once { get; } = new();

        // A totem of the player's uses it (skill_used_by_totem).
        public bool ByTotem { get; init; }

        // A ballista of the player's uses it: base_skill_is_ballistified, a flag of the ballistas' own skills and of what a Mortar Cannon
        // makes of its grenades (SupportMortarCannonPlayer).
        public bool ByBallista { get; init; }
        // It is a Shade that attacks (InstanceSessionPoe2.Shades.cs), and what infuses a demonic one, percent.
        public bool WithShades { get; init; }
        public int Infused { get; init; }

        // The chance of its hits' damage to be Lucky (InstanceSessionPoe2.StealthNodes.cs).
        public int LuckyPercent { get; init; }

        // Its hits are its hazards', though the set of the use itself is none (Spearfield).
        public bool Hazards { get; init; }

        // Its hits (0x1cd) name no action.
        public bool Unbound { get; init; }

        // For the character panel, not a use: nothing is drawn, and nothing counts that a single use has.
        public bool Shown { get; init; }

        // Its hits build up no stun.
        public bool StunsNot { get; init; }

        /// <summary>What Cadiro's Gambit made of this arrow.</summary>
        public Arrows Arrow { get; init; }

        /// <summary>Whether it is the final strike of its sequence.</summary>
        public bool Final { get; init; }

        /// <summary>The physical damage a life flask's charges add (The Lethal Draw).</summary>
        public int PhysicalAdded { get; init; }

        /// <summary>The Chords of Death's Harp it plays.</summary>
        public Chords Chords { get; init; }

        /// <summary>The Reckoning a strike used up: its splash and how wide that is.</summary>
        public int Reckoning { get; init; }

        /// <summary>The percent of the hit it gains as physical damage (a sacrificed minion's, Spinehail).</summary>
        public int PhysicalGain { get; init; }

        // A warcry empowers the attack, and what it then gains of its damage as extra fire (Infernal Cry; a slam: what the
        // Forged in Flame it spent gives, too) and chaos (InstanceSessionPoe2.LinkedFates.cs), percent.
        public int FireGain { get; init; }

        public int ChaosGain { get; init; }
        // Ferocious Roar's empowerment: the armour a hit breaks, and the increased damage (InstanceSessionPoe2.FerociousRoar.cs).
        public int EmpoweredBreaks { get; init; }
        public int EmpoweredDamage { get; init; }
        /// <summary>The percent of the hit it gains as lightning: a Charged Shot.</summary>
        public int LightningGain { get; init; }
        /// <summary>The targets each of its projectiles splits to at its first hit (Mana Tempest, InstanceSessionPoe2.ManaTempest.cs).</summary>
        public int TempestSplits { get; init; }
        /// <summary>And as cold: Quench with its Frenzy Charge.</summary>
        public int ColdGain { get; init; }
        // The aftershocks Seismic Cry adds to a slam, and how much more all of its aftershocks deal, percent.
        public (int Count, int More) Aftershocks { get; init; }
        public int? TimedSlamChance { get; init; }

        // The blade it is, made from an extracted Impale (InstanceSessionPoe2.MaligarosExtraction.cs).
        public ImpaleBlade? Blade { get; init; }

        // The cold damage such an attack adds, and how long the chilled ground of a slam lasts (InstanceSessionPoe2.ArcticHowl.cs).
        public (int Minimum, int Maximum) ColdAdded { get; init; }
        public double ChillsSeconds { get; init; }

        // How long the attack takes, and the further strikes at monsters it can cull (InstanceSessionPoe2.HitDebuffs.cs).
        public double Seconds { get; init; }
        public CullChain? Culls { get; init; }

        // Whether it consumed a Frenzy Charge (InstanceSessionPoe2.AttackForms.cs).
        public bool Frenzied { get; init; }
        public bool Electric { get; init; }     // of an Oil Barrage that a Power Charge empowers
        public int AfterParry { get; init; }   // the increase a parry left for it
        public bool Boosted { get; init; }   // an Ancestral Boost is on it
        public bool AnyBoost { get; init; }  // that or another boost: "Boosted skills are considered Empowered" (KeywordPopups Boosted)
        public bool VampiricStrike { get; init; }   // a Vampiric Boost of a passive, a coin or Silas' Hunger is on it (InstanceSessionPoe2.WeaponMasteries.cs)
        public bool Empowered { get; init; }
        public bool Runic { get; init; }   // Runically Boosted (InstanceSessionPoe2.RunicSupports.cs)
        public bool Ambushing { get; init; }   // InstanceSessionPoe2.Stealth.cs
        public bool Bursts { get; init; }   // Viper Strike empowered it
        public bool Dashes { get; init; }   // the strike dashes to its target
        public (int X, int Y)? DashedFrom { get; init; }   // where it began, when the way it goes makes it deal more (WithDistance)
        public bool Divine { get; init; }    // it consumed a Fragment of Divinity

        // The boost a weapon's implicit gave this Strike (InstanceSessionPoe2.BaseImplicits.cs).
        public StrikeBoost Boost { get; init; }
        public bool Spirits { get; init; }   // it is Ancestrally Boosted by something else (a unique, Ancestral Call, the boost of the next attack)
        public bool Ancestral => Spirits || Boost == StrikeBoost.Ancestral;
        public int Echoes { get; init; }   // how many clones echo it (StanceEchoes, TakeEchoes)
        public double EchoMore { get; init; } = 1;   // what Echoing Strikes makes of their damage
        public int ComboSpent { get; init; }   // the Combo it consumed

        // Whether it consumed Heat (InstanceSessionPoe2.Bolts.cs), and the Power Charges it consumed (InstanceSessionPoe2.ComboStrikes.cs).
        public bool Heated { get; init; }

        // Stats of the moment that every one of its sets has beside its own (an ignited anvil's extra fire).
        public IReadOnlyDictionary<string, int>? Added { get; init; }

        public bool Bleeds { get; init; }   // its hits inflict Bleeding, by the state it was used in

        // Whether its channel was let go with Perfect Timing (InstanceSessionPoe2.PerfectTiming.cs).
        public bool Perfect { get; init; }
        public bool Vampiric { get; init; }   // Vampirically Boosted (Vampirism)

        // The stages it was let go with (Detonating Arrow, Supercharged Slam), null for an attack without.
        public int? Stages { get; init; }
        public int PowerCharges { get; init; }

        // The Elemental Surges it consumed, by stat set (InstanceSessionPoe2.AscendancySkills.cs).
        public IReadOnlyList<int> Surges { get; init; } = [];

        // How many merged fragments its hit is (the client's damage_batch_hit_count; InstanceSessionPoe2.CrossbowShots.cs).
        public int Fragments { get; init; } = 1;
        // What its shocks are more (a stag's further leaps, InstanceSessionPoe2.Wildspeaker.cs).
        public double ShockMore { get; init; } = 1;

        // The Frenzy Charges Spiral Volley consumed (InstanceSessionPoe2.SpiralVolley.cs).
        public int SpiralCharges { get; init; }

        // What Ice-Tipped Arrows gives it (InstanceSessionPoe2.IceTippedArrows.cs).
        public IceTips? IceTips { get; init; }

        // Physical damage each hit deals beside, which nothing of the player's scales (Herald of Blood's share of the Blood Loss).
        public double Unscalable { get; init; }

        // The pairs of aftershocks this use has beside its supports' (Mountain Splitter).
        public int CascadePairs { get; init; }

        // The use's own "more" stun build-up (a full Shield Charge).
        public double StunMore { get; init; } = 1;

        /// <summary>Fire damage that nothing scales and that is all of the hit: secondary damage, no attack's.</summary>
        public double UnscalableFire { get; init; }

        // The skill's own "more" knockback distance.
        public double KnockbackMore { get; init; } = 1;

        // The weapon's own damage range by type, without the supports (GrantedSkillPoe2.HandStats).
        public (DamagePoe2 Low, DamagePoe2 High) Hand { get; init; }

        // The weapon set it was begun with; null for what no use of the player's hands began.
        public byte? WeaponSet { get; init; }

        // An ammo gem's sets are the loading action's, not its bolt's.
        private IReadOnlyList<Poe2Gems.StatSet> Sets => Ammo ? [] : Gem.Effect.Sets ?? [];

        public int Count => Sets.Count;
        public string Id(int set) => set < Sets.Count ? Sets[set].Id : "";

        // The stat set of the k-th hit (gems.py): the main one, or the further ones in order when the main deals no damage.
        public int SetOfHit(int k) => Sets is [var main, ..] && main.Flags.Contains("base_deal_no_damage") ? k + 1 : 0;

        // What the set brings itself; what it has is Value (Poe2Gems.Effect.Stat: Lightning Arrow converts 80 %, its beams 20 % more).
        public int? Own(int set, string stat) => Ammo ? null : Gem.Effect.Own(Combat, set, stat);

        public int Value(int set, string stat) => Ammo ? 0 : Gem.Effect.Stat(Combat, set, stat);

        public bool OwnFlag(int set, string flag) => set < Sets.Count && Sets[set].Flags.Contains(flag);

        public bool Has(int set, string flag) => !Ammo && (Gem.Effect.Flag(set, flag) || ByBallista && flag == Ballistified);

        // Its "more" area of effect, percent (a trap that Detonate set off).
        public int AreaMore { get; init; }

        // Whom it made erupt already (InstanceSessionPoe2.BloodyStrikes.cs).
        public HashSet<int> Erupted { get; } = [];

        // The set's share of the weapon's damage: its own BaseMultiplier, else the main set's.
        public int Multiplier(int set)
        {
            var level = Combat?.Sets?.FirstOrDefault(s => s.Set == set);
            int own = level?.Multiplier ?? 0;
            return own != 0 || set == 0 || level is { OwnShare: true } ? own : Combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.Multiplier ?? 0;
        }

        public (int Minimum, int Maximum) Damage(int set) => Damage(set, Multiplier(set));

        public (int Minimum, int Maximum) Damage(int set, int multiplier) => Typed?.Invoke(set, multiplier) is { } typed ? typed.Whole
            : Scaled(AttacksPoe2.Damage(Weapon, new Poe2Gems.Hit(multiplier, 0)), More);

        // What it deals of the weapon's damage alone (a repeat of Barrage's); Typed has it in it (Weaker).
        public double More { get; init; } = 1;

        private static (int, int) Scaled((int Low, int High) d, double more) =>
            more == 1 ? d : ((int)Math.Round(d.Low * more), (int)Math.Round(d.High * more));

        /// <summary>The hit damage by type of a stat set at a share of the weapon's damage, with the player's own stats
        /// (InstanceSessionPoe2.AttackDamage.cs); null: the weapon's damage alone.</summary>
        public Func<int, int, TypedAttackDamage?>? Typed { get; init; }

        public TypedAttackDamage? TypedOf(int set) => Typed?.Invoke(set, Multiplier(set));

        // A set's flags and stats, for the calculators.
        public IEnumerable<string> FlagsOf(int set) => Ammo ? [] : ByBallista ? Gem.Effect.FlagsOf(set).Append(Ballistified) : Gem.Effect.FlagsOf(set);

        public IEnumerable<KeyValuePair<string, int>> StatsOf(int set) => Ammo ? [] : Extra is { } extra ? Gem.Effect.StatsOf(Combat, set).Concat(extra) : Gem.Effect.StatsOf(Combat, set);

        // How many more monsters than the one struck a hit's area takes (*_maximum_number_of_extra_targets), null for all.
        public int? ExtraTargets()
        {
            if (Count == 0) return null;
            var names = Sets[0].Stats.Keys.Concat(Combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats.Keys ?? []);
            return names.FirstOrDefault(k => k.EndsWith("_maximum_number_of_extra_targets", StringComparison.Ordinal)) is { } name ? Value(0, name) : null;
        }

        private IEnumerable<AttackFollowUpsPoe2.Rule> FollowUps =>
            Enumerable.Range(0, Count).Skip(1).Select(k => AttackFollowUpsPoe2.Of(Id(k))).OfType<AttackFollowUpsPoe2.Rule>();

        // Whether the sets that follow this gem's hit use its radius themselves, so the hit has no area of its own.
        // Spiral Volley's is how far its arrows find their targets.
        public bool RadiusIsFollowUps => Id(0) == SpiralVolley || Count > 1 && !OwnFlag(0, "is_area_damage") && (FollowUps.Any() || Id(0) == GlacialLance);

        // The flight of its projectile in cells, and whether that ends on the ground aimed at (a ground-targeted shot, a
        // spear that stays and explodes).
        public (double Length, bool Lands) Flight((int X, int Y) aim)
        {
            // As far as the client flies it (0x141b1ba30): 150 cells unless the skill says otherwise.
            double length = Poe2MonsterVolley.RangeCellsOf(stat => Value(0, stat) + Modifiers.Stats.GetValueOrDefault(stat),
                Poe2ProjectileCount.ActionKind.Attack, (float)(AttackProjectileSpeed(Gem.Effect.Id) * SpeedFactor(Modifiers)));
            bool lands = OwnFlag(0, "projectiles_fire_at_ground") && Gem.Is("GroundTargetedProjectile") || FollowUps.Any(r => r.Lands);
            if (!lands || aim == (0, 0)) return (length, false);
            double least = Math.Max(1, AreaCells(Value(0, "remote_spear_mine_minimum_target_distance")));
            return (Math.Min(length, Math.Max(least, Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y))), true);
        }
    }

    // An attack's damage by type: the weapon's own types, the skill's conversion of the physical part first, then the
    // supports' (KeywordPopups Conversion). `damage` is the weapon's with the supports applied to it before the skill's
    // conversion (the record's), so a type the conversion makes and the supports change or take away (Pure Brutality on
    // Lightning Arrow's lightning) changes the sum; the weapon's own elemental damage has met them in the record. `at` is
    // where the hit's roll stood in its range (0 to 1): each type stands there in its own.
    private static DamagePoe2 AttackDamageTypes(AttackUse use, int set, double damage, double at)
    {
        // As the player's stats make it (TypedAttackDamage), when the use has them.
        if (use.TypedOf(set) is { } typed) return typed.Split(damage);
        var weapon = DamagePoe2.From(t => use.Hand.Low[t] + (Math.Max(use.Hand.Low[t], use.Hand.High[t]) - use.Hand.Low[t]) * at);
        if (weapon.Total <= 0) weapon = DamagePoe2.Of(DamageType.Physical, 1);   // a skill without a hand's stats
        double fire = use.Value(set, "active_skill_base_physical_damage_%_to_convert_to_fire"),
            cold = use.Value(set, "active_skill_base_physical_damage_%_to_convert_to_cold"),
            lightning = use.Value(set, "active_skill_base_physical_damage_%_to_convert_to_lightning"),
            chaos = use.Value(set, "active_skill_base_physical_damage_%_to_convert_to_chaos");
        double total = fire + cold + lightning + chaos, share = weapon.Physical / Math.Max(100, total);
        var converted = new DamagePoe2(weapon.Physical - total * share, weapon.Fire + fire * share, weapon.Cold + cold * share,
            weapon.Lightning + lightning * share, weapon.Chaos + chaos * share);
        // What `damage` stands for: the same roll with the supports and without the skill's conversion.
        double record = use.Modifiers.Apply(weapon).Total;
        if (record <= 0) return default;   // the supports leave the weapon nothing
        var supported = use.Modifiers.Apply(converted);
        return DamagePoe2.From(t => damage * (supported[t] / record));
    }

    // Where a roll stands in its range, 0 to 1.
    private static double RollShare(int roll, int minimum, int maximum) =>
        maximum > minimum ? (roll - minimum) / (double)(maximum - minimum) : 1;

    // Ailments of the attack gem's hit on the i-th monster: `types` is its damage before the monster's defences (ApplyHitAilments).
    private IEnumerable<byte[]> AttackAilments(AttackUse use, int set, int i, DamagePoe2 types, double now, bool ofWeapon = false, bool ignites = false)
    {
        var rolled = DamagePoe2.Types.Where(t => types[t] >= 0.5).Select(t => (SpellType(t), (int)Math.Round(types[t]))).ToList();
        // "The final bolt of Crossbow Attacks inflicts Bleeding on Hit".
        bool bleeds = use.Bleeds || use.FinalBolt && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "crossbow_final_bolt_inflicts_bleed") != 0;
        bool Has(string f) => use.Has(set, f) || use.Blade?.Flag(f) == true || bleeds && f == "global_bleed_on_hit" || ignites && f == "always_ignite"
            || f == "cannot_poison" && use.Value(0, ProjectileContinuationPoe2.PoisonedChainsStat) != 0;   // Cobra Lash: "Cannot otherwise inflict Poison"
        _hitOfWeapon = ofWeapon;
        try { return WithCoat(use.Coat, () => ApplyHitAilments(use.SkillId, s => AilmentStat(use, set, s), Has, use.Modifiers, i, rolled, now, attack: true)); }
        finally { _hitOfWeapon = false; }
    }

    private static Poe2DamageType SpellType(DamageType t) => t switch
    {
        DamageType.Fire => Poe2DamageType.Fire,
        DamageType.Cold => Poe2DamageType.Cold,
        DamageType.Lightning => Poe2DamageType.Lightning,
        DamageType.Chaos => Poe2DamageType.Chaos,
        _ => Poe2DamageType.Physical,
    };

    // Snapshot both effects before either ailment is applied. The target and the supported hit can belong to a minion too.
    private (double Poison, double Bleed) AdmixtureOn(SkillModifiers mods, int i, double now) =>
        (mods.PoisonVsBleeding != 1 && HasBuff(MonsterId(i), "bleeding", now) ? mods.PoisonVsBleeding : 1,
         mods.BleedVsPoisoned != 1 && HasBuff(MonsterId(i), "poison", now) ? mods.BleedVsPoisoned : 1);

    // Poison (of a hit's physical and chaos damage) and bleeding (of its physical damage): the chance is the skill's, the
    // supports' and the player's; the amounts are GameConstants' (Poe2AilmentConstants).
    private IEnumerable<byte[]> ApplyPoisonAndBleeding(uint skillId, Func<string, int> stat, Func<string, bool> flag, SkillModifiers mods, int i,
        double physical, double chaos, bool attack, double now, double? bleeding = null, double all = 0, double fire = 0, double cold = 0)
    {
        var sent = new List<byte[]>();
        double bleeds = bleeding ?? physical;   // Wildwood Persistence: the elements' damage too
        var player = CombatStatsLocked(now);
        // "All Damage from Hits Contributes to Poison Magnitude" (0x142707290), "Fire Damage also Contributes to Bleeding Magnitude" (0x14281de60).
        double venom = S(player, "all_damage_can_poison") != 0 ? all : physical + chaos, wound = bleeds + (S(player, "fire_damage_can_inflict_bleeding") != 0 ? fire : 0)
            + (S(player, "cold_damage_can_inflict_bleeding") != 0 || flag("cold_damage_can_inflict_bleeding") ? cold : 0);   // 0x14281de20
        if (venom + wound <= 0) return sent;
        // The modifiers hold the player's own chances already (Poe2PassiveStats.SkillStats, folded in by GemModifiers and
        // ModifiersOf): they are read here only when that did not happen, so they never count twice.
        int Own(string id) => mods.PlayerStats.ContainsKey(id) ? 0 : S(player, id);
        var increase = HitStatOf(stat, mods, now, i);
        double Applied(AilmentPoe2 a) => Math.Max(0, 1 + Poe2HitStats.AilmentIncrease(a, increase, mods.SkillTypes.Contains("Projectile")) / 100.0);
        // "Ambushing Hits inflict Poison": as global_poison_on_hit does (0x1427f0c80).
        Func<string, bool> poison = _hitBy is null && Ambushes(skillId) && BagStat("poison_on_ambushing_hit") != 0 ? f => f == "global_poison_on_hit" || flag(f) : flag;
        if (_coat is not null) poison = f => f == "global_poison_on_hit" || flag(f);
        var more = AdmixtureOn(mods, i, now);
        venom *= more.Poison;
        wound *= more.Bleed;
        if (venom > 0 && !PoisonBarred(i, now) && PoisonChance(stat, poison, mods, attack, now, i) is var poisons && poisons >= 0)
        {
            if (Rolled(poisons / 100))
            {
                sent.AddRange(AddPoison(skillId, stat, flag, mods, i, venom, null, now, critical: attack ? LastAttackCritical : LastSpellCritical,
                    necrotic: _serpentHits || _hitOfWeapon && StrikingHandLocal("local_hits_with_this_weapon_ignore_poison_limit") != 0));
                sent.AddRange(ConquerorsOnPoison(i, skillId, now));
                if (Poe2PassiveStats.Enabled && S(player, "blind_on_poison_inflicted") != 0) sent.AddRange(BlindMonster(i, now, skillId));   // "Blind Targets when you Poison them"
            }
        }
        if (wound > 0 && !flag("cannot_cause_bleeding") && !mods.NeverInflicts.Contains(AilmentPoe2.Bleed))
        {
            double chance = flag("global_bleed_on_hit") || !attack && mods.SkillTypes.Contains("Spell") && mods.SkillTypes.Contains("Physical") && S(player, "physical_spells_inflict_bleed") != 0 /* 0x1427b7f80 */ || attack && (flag("attacks_inflict_bleeding_on_hit") || S(player, "attacks_inflict_bleeding_on_hit") != 0 || StrikingHandLocal("local_bleed_on_hit") != 0 || (_hitChords & Chords.Bleeding) != 0 || S(player, "fangs_of_agnar_attacks_inflict_bleeding_on_hit") != 0) ? 100
                : mods.AilmentChanceOf(AilmentPoe2.Bleed, stat("base_chance_to_inflict_bleeding_%") + Own("base_chance_to_inflict_bleeding_%") + (attack ? StrikingHandLocal("local_chance_to_bleed_on_hit_%") + (_hitOfWeapon && Ambushes(skillId) ? StrikingHandLocal("local_chance_to_inflict_bleeding_%_with_ambushing_skills") : 0) : LastSpellCritical ? S(player, "bleed_on_crit_%_with_spells") : 0)) * Applied(AilmentPoe2.Bleed);
            if (Rolled(chance / 100))
            {
                double until = now + BleedSeconds * mods.AilmentDurationOf(AilmentPoe2.Bleed, Poe2HitStats.DurationIncrease(AilmentPoe2.Bleed, increase, WieldedClass() == 6));
                OpenWoundOn(i, mods, until, now);
                sent.AddRange(SpellAddDot(i, "bleeding", BleedMore * wound * Poe2AilmentConstants.BleedingPercentPerMinute / 100 / 60
                        * OwnDamagingMore(stat) * (1 + stat("active_skill_bleeding_effect_+%_final") / 100.0) * mods.AilmentEffectOf(AilmentPoe2.Bleed, Poe2HitStats.EffectIncrease(AilmentPoe2.Bleed, increase, attack ? LastAttackCritical : LastSpellCritical) + BleedingMagnitudeNow(now)),
                    until, now, "bleeding", aggravated: AggravatesBleeding()));
                // "{0}% chance for Bleeding to be Aggravated when Inflicted against Enemies on Jagged Ground".
                if (MonsterOnJagged(i, now) < 1 && Roll(S(player, "aggravate_bleeding_when_inflicted_vs_enemies_on_jagged_ground_chance_%"))) AggravateBleeding(i);
                GougeAfterBleeding(skillId, mods, i, now);
            }
        }
        return sent;
    }

    // One poison: as many as the limit (one, and the supports' and the skill's more) deal their damage at a time, the
    // strongest ones; a weaker one than all of them adds nothing.
    private IEnumerable<byte[]> AddPoison(uint skillId, Func<string, int> stat, Func<string, bool> flag, SkillModifiers mods, int i, double damage, double? seconds, double now, bool gas = false, bool critical = false, bool necrotic = false)
    {
        var (perSecond, until, limit, kind) = PoisonOf(stat, flag, mods, damage, seconds, now, critical, gas, i);
        // KeywordPopups NecroticPoison: any number of them beside the others, never spread (Heralds.cs), else as any poison.
        if (necrotic) (limit, kind) = (int.MaxValue, NecroticPoison);
        if (_hitBy is null) NoteDealt(_poisonsDealt, now);
        return AddPoison(i, kind, perSecond, until - now, limit, null, now, (skillId, mods.Stat("armour_break_for_%_of_poison_damage_over_poison_duration")),
            _hitBy is null && mods.Stat("support_bursting_plague_store_%_poison_applied_magnitude_towards_burst") > 0 ? skillId : 0,
            stored: !flag(NotStoredByPlagueBearer));
    }

    // The chance of a hit to poison, percent; -1 when it never does. `target`: the monster, -1 for what is none (a pustule).
    private double PoisonChance(Func<string, int> stat, Func<string, bool> flag, SkillModifiers mods, bool attack, double now, int target = -1)
    {
        if (flag("cannot_poison") || mods.NeverInflicts.Contains(AilmentPoe2.Poison)) return -1;
        if (flag("global_poison_on_hit")) return 100;
        var player = CombatStatsLocked(now);
        int own = mods.PlayerStats.ContainsKey("base_chance_to_poison_on_hit_%") ? 0 : S(player, "base_chance_to_poison_on_hit_%");
        return mods.AilmentChanceOf(AilmentPoe2.Poison, stat("base_chance_to_poison_on_hit_%") + (target < 0 ? 0 : AddedAgainst(target, "base_chance_to_poison_on_hit_%", now)) + own + (attack ? S(player, "chance_to_poison_on_hit_with_attacks_%") + StrikingHandLocal("local_poison_on_hit_%") : S(player, "spells_chance_to_poison_on_hit_%")))
            * Math.Max(0, 1 + Poe2HitStats.AilmentIncrease(AilmentPoe2.Poison, HitStatOf(stat, mods, now, target), mods.SkillTypes.Contains("Projectile")) / 100.0);
    }

    private (double PerSecond, double Until, int Limit, string Kind) PoisonOf(Func<string, int> stat, Func<string, bool> flag, SkillModifiers mods, double damage, double? seconds, double now, bool critical, bool gas, int target = -1)
    {
        // Tacati's Ire: "Poisons from Supported Skills deal Damage {0}% faster per Rage", of the Rage at the hit.
        int plain = mods.AilmentFaster.GetValueOrDefault(AilmentPoe2.Poison), faster = _hitBy is null ? mods.Stat("faster_poison_%_per_current_rage") * _rage : 0;
        if (faster != 0) (mods = mods.Copy()).AilmentFaster[AilmentPoe2.Poison] = plain + faster;
        var increase = HitStatOf(stat, mods, now, target);
        double perSecond = damage * Poe2AilmentConstants.PoisonPercentPerMinute / 100 / 60
            * OwnDamagingMore(stat) * (1 + stat("active_skill_poison_effect_+%_final") / 100.0) * mods.AilmentEffectOf(AilmentPoe2.Poison, Poe2HitStats.EffectIncrease(AilmentPoe2.Poison, increase, critical) + (target < 0 ? 0 : PoisonPerImpale(target, now))
                // In the one sum (0x142788eb0).
                + (_hitBy is null && BagStat("poison_effect_+%_per_shade_you_have") is not 0 and var perShade ? perShade * StandingShades().Count() : 0));
        if (_coat is int coat && !gas) perSecond *= 1 + coat / 100.0;
        double until = now + (seconds ?? Poe2AilmentConstants.PoisonSeconds) * mods.AilmentDurationOf(AilmentPoe2.Poison, Poe2HitStats.DurationIncrease(AilmentPoe2.Poison, increase, WieldedClass() == 6) + (target < 0 ? 0 : PoisonDurationNow(target, now))
                + (QualityGifts ? stat("base_poison_duration_+%") : 0))
            * PoisonDurationMore(now);
        int limit = gas ? 1 : flag("poisons_you_inflict_can_stack_infintely") ? 50 : (1 + Math.Max(0, mods.AdditionalPoisonStacks + (mods.PlayerStats.ContainsKey("number_of_additional_poison_stacks") ? 0 : S(CombatStatsLocked(now), "number_of_additional_poison_stacks"))
            + (MainHandUsable && OffHandWeapon is { Weapon: not null } ? stat("number_of_additional_poison_stacks_while_dual_wielding") : 0))) * PoisonLimitFactor(now);
        // Plague Bearer's own poisons are not stored by it again, and as Necrotic Poison they stand beside the others.
        return (perSecond, until, limit, gas ? GasPoison : flag(NotStoredByPlagueBearer) ? NecroticPoison : "poison");
    }

    // `had`: the monsters a spread poison has been on.
    private IEnumerable<byte[]> AddPoison(int i, string kind, double perSecond, double seconds, int limit, HashSet<int>? had, double now,
        (uint SkillId, int Percent) breaks = default, uint plagues = 0, bool stored = true)
    {
        string key = "";
        double weakest = double.MaxValue;
        for (int k = 0; k < limit; k++)
        {
            string slot = $"{kind}:{k}";
            double rate = _spellDots.FirstOrDefault(d => d.Monster == i && d.Key == slot && d.Until > now)?.PerSecond ?? 0;
            if (rate < weakest) (key, weakest) = (slot, rate);
            if (rate == 0) break;
        }
        if (perSecond <= 0 || perSecond < weakest) return [];
        var sent = SpellAddDot(i, key, perSecond, now + seconds, now, kind == GasPoison ? GasPoisonBuff : "poison");
        if (_spellDots.FirstOrDefault(d => d.Monster == i && d.Key == key) is { } dot)
        {
            (dot.Seconds, dot.Limit, dot.Had) = (seconds, limit, [.. had ?? []]);
            // Corrosion: "Poison applied by supported Skills also Breaks Armour equal to {0}% of Poison damage".
            dot.Breaks = breaks;
            dot.Plagues = plagues;
            dot.Unstored = !stored;
        }
        return sent;
    }

    // ---- the gem's further stat sets ----

    /// <summary>Whether a further stat set's own active_skill_area_of_effect_+%_final counts for its radius, as the second quality of Blade Plunge,
    /// Boneshatter and Glacial Cascade gives it (Game_POE2_SET_AREA). The main set's is in the modifiers.</summary>
    public static bool SetsOwnArea { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SET_AREA") != "0";

    private static double SetArea(AttackUse use, int set) =>
        SetsOwnArea && set > 0 ? Math.Max(0, 1 + (use.Own(set, "active_skill_area_of_effect_+%_final") ?? 0) / 100.0) : 1;

    private double SetRadius(AttackUse use, int set, int added = 0)
    {
        const string Radius = "active_skill_base_area_of_effect_radius", Secondary = "active_skill_base_secondary_area_of_effect_radius";
        int units = added + use.Value(set, use.Own(set, Radius) is null && use.Own(set, Secondary) is not null ? Secondary : Radius);
        return Math.Max(StrikeRadius, AreaCells(SkillModifiers.Radius(units, use.Modifiers.RadiusMultiplierWith(Math.Max(0, 1 + use.AreaMore / 100.0) * SetArea(use, set), DiskArea(use, set)))));
    }

    /// <summary>Whether a bolt that went through enemies still explodes at the wall (<c>Game_POE2_WALL_BURSTS=0</c>: only one that met
    /// nobody).</summary>
    public static bool WallBursts { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WALL_BURSTS") != "0";

    private static bool BurstsAtWalls(AttackUse use) =>
        Enumerable.Range(1, Math.Max(0, use.Count - 1)).Any(k => AttackFollowUpsPoe2.Of(use.Id(k)) is { Terrain: true });

    // The sets that follow a hit of `use` at `point` (on `struck`, when a monster was; along `way`, a projectile's).
    private IEnumerable<byte[]> AttackFollowUps(AttackUse use, (int X, int Y) point, int? struck, (double X, double Y) way, double now, GroundRod? rod = null)
    {
        var sent = new List<byte[]>();
        TriggerFragments(use, point, now);
        for (int k = 1; k < use.Count; k++)
        {
            int set = k;
            if (use.OwnFlag(set, AttackFollowUpsPoe2.PoisonsWithoutHit))
            {
                if (use.Id(0) == PestilentVolley) continue;   // its knives make the cloud as they explode
                if (use.Own(set, PoisonsMakeCloud) is null or 0 || use.Once.PoisonsTaken > 0) sent.AddRange(PoisonCloud(use, set, point, now));
                continue;
            }
            if (FormFollowUp(use, set, point, struck, way, now) is { } form)
            {
                sent.AddRange(form);
                continue;
            }
            if (AttackFollowUpsPoe2.Of(use.Id(set)) is not { } rule) continue;
            if (rule.Terrain && struck is not null) continue;
            if (use.Stages is int gained && gained < use.Value(0, MostStages)) continue;   // explodes "at maximum stages"
            switch (rule.Kind)
            {
                case AttackFollowUpsPoe2.FollowUp.Explosion:
                    sent.AddRange(AttackArea(use, set, point, SetRadius(use, set), now));
                    break;
                case AttackFollowUpsPoe2.FollowUp.Lodged:
                    Schedule(now + FuseMs(use.Modifiers, use.Value(0, "base_skill_detonation_time"), MeleeFuse(use.Gem)) / 1000.0, t => KnifeExplodes(use, set, struck, point, t));
                    break;
                case AttackFollowUpsPoe2.FollowUp.Delayed:
                    int fuse = use.Value(0, "base_skill_detonation_time");   // the skill's: Explosive Spear's explosions ignore it, for they have none of their own
                    bool fused = fuse > 0;
                    double wait = fused ? FuseMs(use.Modifiers, fuse, MeleeFuse(use.Gem))
                        : use.Value(set, "base_skill_effect_duration") * use.Modifiers.DurationMultiplier;
                    if (use.Id(set) == EarthquakeAftershock && !OpenQuake(use, point, now + Math.Max(0, wait) / 1000.0, now)) break;
                    var blast = use with { Detonates = fused };
                    if (use.Id(set) == SpearBlast)
                    {
                        LodgeExplosive(blast, set, point, now + Math.Max(0, wait) / 1000.0, now);
                        break;
                    }
                    Schedule(now + Math.Max(0, wait) / 1000.0, t =>
                    {
                        var at = struck is int m && _monsterLife[m] > 0 ? MonsterCell(m, t) : point;
                        double radius = SetRadius(use, set);
                        return use.Id(set) == "StormcallerArrowBoltPlayer" ? ShockingBolt(blast, set, at, radius, t) : AttackArea(blast, set, at, radius, t);
                    });
                    break;
                case AttackFollowUpsPoe2.FollowUp.AtIgnited:
                    ThrowAtIgnited(use, set, rule, point, now);
                    break;
                case AttackFollowUpsPoe2.FollowUp.Beams:
                    sent.AddRange(ChainingBeams(use, set, point, struck, now, rod));
                    break;
                case AttackFollowUpsPoe2.FollowUp.Cone:
                    sent.AddRange(BoltCone(use, set, point, struck, way, now));
                    break;
                case AttackFollowUpsPoe2.FollowUp.IceWalls:
                    RaiseIceWalls(use, set, point, way, now);
                    break;
                case AttackFollowUpsPoe2.FollowUp.Hazard:
                    LeaveShard(use, set, point, now);
                    break;
                case AttackFollowUpsPoe2.FollowUp.Shards:
                    AddShards(use, set, rule, point, struck, way, now);
                    break;
            }
        }
        return sent;
    }

    // Pestilent Volley: a knife sticks in its target and explodes after the skill's detonation time. The client's (0x141fab9c0) counts it
    // down itself and asks then, not as it lodges, whether the target has the regular poison: that explosion is wider (0x141fabde0), and
    // "Knives lodged in a Poisoned enemy create a Gas Cloud in the same area, Spreading the strongest Poison affecting the enemy".
    private const string PestilentVolley = "PestilentVolleyPlayer", WiderIfPoisoned = "pestilent_volley_explosion_radius_+_if_target_poisoned";

    private IEnumerable<byte[]> KnifeExplodes(AttackUse use, int set, int? struck, (int X, int Y) point, double now)
    {
        var at = struck is int m && MonsterAlive(m) ? MonsterCell(m, now) : point;
        var strongest = struck is int stuck && MonsterAlive(stuck) ? PoisonsToCarry(stuck, now).MaxBy(p => p.PerSecond) : null;
        double radius = SetRadius(use, set, strongest is null ? 0 : use.Value(0, WiderIfPoisoned));
        var sent = AttackArea(use with { Detonates = true }, set, at, radius, now).ToList();
        if (strongest is null) return sent;
        int cloud = Enumerable.Range(1, use.Count - 1).First(k => use.OwnFlag(k, AttackFollowUpsPoe2.PoisonsWithoutHit));
        sent.AddRange(AddGasCloud(use, cloud, at, radius, use.Value(cloud, "base_skill_effect_duration") / 1000.0 * GroundDuration(use.Modifiers), now, strongest));
        return sent;
    }

    // `takes`, when given, is asked of each monster in it.
    private IEnumerable<byte[]> AttackArea(AttackUse use, int set, (int X, int Y) centre, double radius, double now, Func<int, bool>? takes = null)
    {
        var (min, max) = use.UnscalableFire > 0 ? (0, 0) : use.Damage(set);
        var ignited = use.Id(set) == GrenadeBlast ? IgnitedIn(centre, radius + AreaSlack, now) : [];
        bool landed = false;
        for (int i = 0; i < _monsters.Count; i++)
            if (_monsterLife[i] > 0 && InArea(i, centre, radius + AreaSlack, now) && takes?.Invoke(i) != false)
                foreach (var msg in HitMonster(i, min, max, 0, centre, melee: false, now, use, set))
                {
                    landed = true;
                    yield return msg;
                }
        if (landed) foreach (var msg in ComboOfAnyHit(use, now, now)) yield return msg;
        if (use.Has(set, "is_ice_crystal_explosion")) yield break;   // a crystal's explosion breaks no other (inferred)
        PoisonPustules(use, set, cell => Distance(cell, centre) <= radius + AreaSlack, now);
        foreach (var msg in HitStanding(use, set, min, max, centre, (cell, size) => Distance(cell, centre) <= radius + AreaSlack + size, projectile: false, now)) yield return msg;
        if (use.Id(set) == GrenadeBlast) SetOffGrenades(centre, radius + AreaSlack, now);
        foreach (var msg in SecondaryExplosions(use, set + 1, ignited, now)) yield return msg;
        if (IsDetonator(use.Gem)) foreach (var msg in DetonateAround(centre, radius + AreaSlack, now)) yield return msg;
    }

    // Stormcaller Arrow's bolt: "Shocking any enemy with the Bolt also applies Shock to all enemies near the impact", in the
    // set's secondary radius. They get the strongest shock the bolt gave, for as long as it lasts (ours: the text names no other).
    private IEnumerable<byte[]> ShockingBolt(AttackUse use, int set, (int X, int Y) centre, double radius, double now)
    {
        var before = _monsters.Select((_, i) => _spellAilments.TryGetValue(i, out var a) ? a.ShocksLaid : 0).ToArray();
        foreach (var msg in AttackArea(use, set, centre, radius, now)) yield return msg;
        var given = Enumerable.Range(0, before.Length).Where(i => _spellAilments.TryGetValue(i, out var a) && a.ShockUntil > now && a.ShocksLaid != before[i])
            .Select(i => (Monster: i, Shock: _spellAilments[i].LaidShock)).ToList();
        if (given.Count == 0) yield break;
        var shock = given.MaxBy(g => g.Shock.Value).Shock;
        double near = AreaCells(use.Value(set, "active_skill_base_secondary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier);
        for (int i = 0; i < before.Length; i++)
        {
            if (!MonsterTargetable(i, now) || given.Any(g => g.Monster == i) || !InArea(i, centre, near, now)) continue;
            LayShock(i, shock.Value, shock.Until - now, now, shock.Beside, use.SkillId);
            foreach (var msg in ShowShock(i, now, use.SkillId)) yield return msg;
        }
    }

    // The client numbers the copies of an action (the projectiles of a volley, what they throw at their impact) from 2 on with one counter
    // that every copy shares (action +0x1b8, 0x141646e70, 0x141c1f190: after 255 comes 2 again); their rolls are seeded with it.
    internal sealed class CloneNumbers
    {
        private byte _last = 1;
        public byte Next() => _last = _last == byte.MaxValue ? (byte)2 : (byte)(_last + 1);
    }

    /// <summary>The factor of a projectile's speed with active_skill_projectile_speed_+%_variation_final: 1 give or take a 200th of it, which
    /// the client rolls for each at its release (0x141cfdce4) from the action's sequence, the copy's number and the caster.</summary>
    internal static double SpeedVariation(int variation, ushort sequence, byte clone, uint caster) =>
        variation == 0 ? 1 : 1 + new World.Poe2TinyMt(sequence, clone, caster, 0, 0, 0, 0, 0).Uniform(-variation / 200f, variation / 200f);

    private const string SpeedVaries = "active_skill_projectile_speed_+%_variation_final", FragmentSpeedVaries = "support_scattered_fragments_projectile_speed_+%_variation_final";

    /// <summary>The variation of a volley's speeds: the skill's own, its other one when more than one flies (build 27643583: 0x141d0e8bf), and the
    /// supports' upon it (0x14272b3d0).</summary>
    internal static int SpeedVariationOf(Func<string, int> own, SkillModifiers supports, int projectiles) =>
        (int)Math.Round((100 + own(SpeedVaries)) * (100 + supports.Stat(FragmentSpeedVaries)) / 100.0, MidpointRounding.AwayFromZero) - 100
        + (projectiles > 1 ? own(SpeedVaries + "_if_multiple_projectiles") : 0);

    // Projectiles from the impact: a cone on along the flight, all round, or one at each monster near.
    private void AddShards(AttackUse use, int set, AttackFollowUpsPoe2.Rule rule, (int X, int Y) point, int? struck, (double X, double Y) way, double now)
    {
        int count = Math.Max(1, use.Value(set, rule.CountStat));
        // A range of the set's own (cells, 0x141b1ba30) is the main set's and its own together: Molten Blast's 60 - 30.
        double length = use.Own(set, "projectile_maximum_range_override") is not null && use.Value(set, "projectile_maximum_range_override") is > 0 and var range ? range
            : AreaCells(use.Own(set, "projectile_spread_radius") ?? rule.RangeUnits);
        var ways = new List<(double X, double Y)>();
        if (rule.Aim == AttackFollowUpsPoe2.Aim.Nearest)
            ways.AddRange(Enumerable.Range(0, _monsters.Count).Where(i => i != struck && _monsterLife[i] > 0)
                .Select(i => (At: MonsterCell(i, now), Far: Distance(MonsterCell(i, now), point)))
                .Where(x => x.Far > 0 && x.Far <= length).OrderBy(x => x.Far).Take(count)
                .Select(x => ((x.At.X - point.X) / x.Far, (x.At.Y - point.Y) / x.Far)));
        else
        {
            double facing = way == (0, 0) ? 0 : Math.Atan2(way.Y, way.X);
            // A set with a spread of its own is fanned as the client fans any volley (Ice Shot: 20 degrees between two shards).
            // Molten Blast's are an ordinary volley at a point molten_blast_target_range on in the projectile's own direction (0x141f91850).
            double step = count == 1 ? 0 : use.Own(set, "molten_blast_target_range") is > 0 and var ahead
                ? Poe2Projectiles.FanStep(Poe2Projectiles.DefaultSpread, 1, ahead / Poe2Projectiles.CellsPerUnit, count, 0, 0) : use.Own(set, "total_projectile_spread_angle_override") is > 0 and var wide
                ? Poe2Projectiles.FanStep(wide, 1, (float)(length / Poe2Projectiles.CellsPerUnit), count, 0, 0) : AttackFollowUpsPoe2.ConeDegrees * Math.PI / 180 / (count - 1);
            for (int k = 0; k < count; k++)
            {
                double a = facing + (rule.Aim == AttackFollowUpsPoe2.Aim.Round ? 2 * Math.PI * k / count : (k - (count - 1) / 2.0) * step);
                ways.Add((Math.Cos(a), Math.Sin(a)));
            }
        }
        var (min, max) = use.Damage(set);
        double radius = use.Own(set, "active_skill_base_area_of_effect_radius") is > 0 and var units ? AreaCells(units, use.Modifiers.RadiusMultiplier) : 0;
        var together = new VolleyHitsPoe2();
        // Only Molten Blast's shards are known to be copies of the projectile that struck (0x141f91850, which also has them rolled anew).
        int variation = use.Own(set, "molten_blast_target_range") is > 0 ? use.Value(set, SpeedVaries) : 0;
        foreach (var (x, y) in ways)
        {
            var shard = new SkillProjectile
            {
                X = point.X, Y = point.Y, Ux = x, Uy = y, Release = now, Length = length, Radius = radius, FromPlayer = false,
                Minimum = min, Maximum = max, Use = use, Set = set, Hits = together.For(use.Has(set, VolleyHitsPoe2.ShotgunFlag)),
                CellsPerSecond = (ProjectileGeometry ? ByAttackTime(use) ?? AttackProjectileSpeed(Poe2Spells.ProjectileSpeeds.ContainsKey(use.Id(set)) ? use.Id(set) : use.Gem.Effect.Id) : ProjectileCellsPerSecond) * SpeedFactor(use.Modifiers)
                    * SpeedVariation(variation, use.Sequence, use.Clones.Next(), use.Actor ?? PlayerId),
            };
            TraceShot(use.Id(set), point.X, point.Y, x, y, shard.CellsPerSecond, 0);
            if (struck is int s) shard.Struck.Add(s);
            _skillProjectiles.Add(shard);
        }
    }

    // A set that poisons without a hit, as if it hit with its damage: once at the burst when the poison lasts as long as
    // the skill (Poisonburst Arrow), else whatever stands in the cloud while it lasts; the cloud grows.
    private IEnumerable<byte[]> PoisonCloud(AttackUse use, int set, (int X, int Y) centre, double now)
    {
        double wider = 1 + (use.Own(set, PoisonsWidenCloud) ?? 0) * use.Once.PoisonsTaken / 100.0;
        double radius = SetRadius(wider == 1 ? use : use with { AreaMore = (int)Math.Round((100 + use.AreaMore) * wider - 100) }, set), seconds = use.Value(set, "base_skill_effect_duration") / 1000.0
            * (use.Gem.Effect.Is("CreatesGroundEffect") ? GroundDuration(use.Modifiers) : use.Modifiers.DurationMultiplier);
        if (use.Has(set, "poison_duration_is_skill_duration")) return PoisonArea(use, set, centre, radius, seconds, now);
        return AddGasCloud(use, set, centre, radius, seconds, now);
    }

    private IEnumerable<byte[]> PoisonArea(AttackUse use, int set, (int X, int Y) centre, double radius, double? seconds, double now, bool gas = false, CarriedPoison? spread = null)
    {
        var sent = new List<byte[]>();
        var (min, max) = use.Damage(set);
        double more = 1 + (use.Own(set, PoisonsMakeCloud) ?? 0) * use.Once.PoisonsTaken / 100.0;
        PoisonPustules(use, set, cell => Distance(cell, centre) <= radius + AreaSlack, now, cloud: true, seconds, gas, more);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsterLife[i] <= 0 || !InArea(i, centre, radius + AreaSlack, now)) continue;
            Provoke(i);
            NoteHitSkill(i, use.SkillId);
            if (spread is not null)
            {
                sent.AddRange(AddPoison(i, GasPoison, spread.PerSecond, spread.Seconds, 1, null, now));
                continue;
            }
            int roll = AilmentRandom.Next(min, Math.Max(min, max) + 1);
            var types = AttackDamageTypes(use, set, roll, RollShare(roll, min, max));
            sent.AddRange(AddPoison(use.SkillId, s => use.Value(set, s), f => use.Has(set, f), use.Modifiers, i, (types.Physical + types.Chaos) * more, seconds, now, gas: gas));
        }
        return sent;
    }
}

/// <summary>The stat sets of the attack gems that follow the main hit without a condition the server cannot judge. A set
/// that needs one (gas lit by fire, a perfectly timed or infused use, a consumed mark or charge, the third strike of a
/// combo) is left out, so the gem deals its main hit only.</summary>
public static class AttackFollowUpsPoe2
{
    /// <summary>What follows: an area hit at once, an area hit after the skill's fuse (base_skill_detonation_time) or
    /// duration, projectiles from the impact, or lightning that chains from it (InstanceSessionPoe2.Storms.cs).</summary>
    public enum FollowUp { Explosion, Lodged, Delayed, Shards, Beams, Cone, Hazard, IceWalls, AtIgnited }

    /// <summary>Where shards go: on in a cone, all round, or at the nearest monsters.</summary>
    public enum Aim { Cone, Round, Nearest }

    /// <param name="Kind">What follows.</param>
    /// <param name="Lands">The projectile stays in the ground where it was aimed and the set follows there.</param>
    /// <param name="Aim">Where the shards go.</param>
    /// <param name="CountStat">The stat with the number of shards.</param>
    /// <param name="RangeUnits">How far the shards go without a projectile_spread_radius (radius units, ours).</param>
    public sealed record Rule(FollowUp Kind, bool Lands = false, Aim Aim = Aim.Cone,
        string CountStat = "base_number_of_projectiles", int RangeUnits = 30)
    {
        /// <summary>It follows where the projectile hits terrain, not on an enemy.</summary>
        public bool Terrain { get; init; }
    }

    /// <summary>The flag of a set that poisons an area without hitting it.</summary>
    public const string PoisonsWithoutHit = "display_skill_poisons_without_hit";

    /// <summary>The whole angle of a cone of shards (ours; no stat gives it).</summary>
    public const double ConeDegrees = 60;

    private static readonly Dictionary<string, Rule> Rules = new(StringComparer.Ordinal)
    {
        ["DetonatingArrowExplosionPlayer"] = new(FollowUp.Explosion),
        ["SnipeExplosionPlayer"] = new(FollowUp.Explosion),          // both with Perfect Timing alone (InstanceSessionPoe2.PerfectTiming.cs)
        ["SnipeFrozenExplosionPlayer"] = new(FollowUp.Explosion),
        ["PestilentVolleyExplodePlayer"] = new(FollowUp.Lodged),
        ["ExplosiveSpearExplodePlayer"] = new(FollowUp.Delayed, Lands: true),
        ["EarthquakeAftershockPlayer"] = new(FollowUp.Delayed),
        ["WhirlwindLanceStormPlayer"] = new(FollowUp.Explosion, Lands: true),   // the whirlwind (InstanceSessionPoe2.Whirlwinds.cs)
        ["StormcallerArrowBoltPlayer"] = new(FollowUp.Delayed),
        ["ShockchainArrowExplosionPlayer"] = new(FollowUp.Explosion),    // InstanceSessionPoe2.LightningObjects.cs
        ["StormLanceBeamPlayer"] = new(FollowUp.Explosion, Lands: true),
        ["PhantasmalArrowExplosionPlayer"] = new(FollowUp.Delayed),
        ["LightningArrowArcPlayer"] = new(FollowUp.Beams),
        ["GalvanicRoundsBeamPlayer"] = new(FollowUp.Beams),
        ["PermafrostBoltsConePlayer"] = new(FollowUp.Cone),
        ["IncendiaryShotConePlayer"] = new(FollowUp.Cone),
        ["PlasmaBlastExplosionPlayer"] = new(FollowUp.Explosion) { Terrain = true },
        ["GlacialBoltWallPlayer"] = new(FollowUp.IceWalls, Lands: true),   // the same file
        ["IceShardsShardPlayer"] = new(FollowUp.Hazard, Lands: true),   // InstanceSessionPoe2.CrossbowShots.cs
        ["ExplosiveShotExplosionPlayer"] = new(FollowUp.Explosion),
        ["IceShotShardPlayer"] = new(FollowUp.Shards),
        ["MoltenBlastSecondaryPlayer"] = new(FollowUp.Shards),
        ["ExplosiveConcoctionSecondPlayer"] = new(FollowUp.AtIgnited, CountStat: "explosive_concoction_number_of_secondary_projectiles"),
        ["LightningSpearSecondaryProjectilePlayer"] = new(FollowUp.Shards, Aim: Aim.Nearest, RangeUnits: 50),
    };

    /// <summary>The rule of a stat set (GrantedEffectStatSets Id), or null.</summary>
    public static Rule? Of(string statSetId) => Rules.GetValueOrDefault(statSetId);
}
