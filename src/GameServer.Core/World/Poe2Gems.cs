using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>
/// PoE2's skill gems and uncut gems (PORTING-POE2.md, wave 30), from data/poe2/gems.json (scripts/re/poe2/gems.py): a
/// gem's base item, colour, kind, level requirement, its granted effect and, per gem level, the GrantedEffectsPerLevel
/// row and the GrantedEffectStatSetsPerLevel rows the Actor's skill record refers to. An uncut gem is cut into a skill
/// gem of its tier's level by the gem window. Each class starts with a gem (Characters StartSkillGem: Rolling Slam for
/// the Warrior, Spark for the Sorceress ...).
/// </summary>
public sealed class Poe2Gems
{
    /// <summary>The client's MinionType of a skill without one: 1.0's row count (0x14252be8c).</summary>
    public const int NoMinionType = 0x7a;

    /// <param name="Minion">The effect has a MinionType: its Actor skill record has a minion list.</param>
    /// <param name="CastMs">GrantedEffects CastTime (a spell's base cast time; 0 for most attacks).</param>
    /// <param name="Types">The ActiveSkill's ActiveSkillTypes ids (Spell, Projectile, Area, Nova, Channel, ...).</param>
    /// <param name="Weapon">The ActiveSkill's WeaponRequirements (ActiveSkillWeaponRequirement row), null for none.</param>
    /// <param name="Sets">The effect's stat sets' constant part (its StatSet first, then its AdditionalStatSets).</param>
    /// <param name="Action">The ActionTypes HASH16 of its ActiveSkills row, which the client's skill carries (0 for none).</param>
    /// <param name="MinionType">Its MinionType row (<see cref="NoMinionType"/> for none).</param>
    public sealed record Effect(int Row, string Id, uint Hash, string? ActiveSkill, string? SkillName, bool Minion = false,
        int CastMs = 0, IReadOnlyList<string>? Types = null, int? Weapon = null, IReadOnlyList<StatSet>? Sets = null,
        ushort Action = 0, int MinionType = NoMinionType)
    {
        /// <summary>Whether the skill has an ActiveSkillTypes entry (case-sensitive, as the table spells them).</summary>
        public bool Is(string type) => Types?.Contains(type) == true;

        /// <summary>GrantedEffects +0x9b, +0x9f and +0xa3: skill_behaviour_variation, skill_art_variation and
        /// damage_hit_effect_index (0 when the skill has none).</summary>
        public (int Behaviour, int Art, int HitEffect) Variations { get; init; }

        /// <summary>The ShapeShiftForms row the skill is used in (ActiveSkills ShapeShiftForm); 0 for none, and in a gems.json written before it.</summary>
        public int Form { get; init; }

        /// <summary>When the client's action spends the skill's use (ActiveSkills <c>_40</c>): 0 and 1 as it starts, 2 at the first of its
        /// clip's markers, 3 at the event 0xf41f, 4 at the contact, 8 to 10 the action class's own way. 0 in a file written before it.</summary>
        public int CooldownAt { get; init; }

        // ---- What a stat set has: the one place for it, attacks and spells alike. A further set has every stat and flag of the
        // main set but its IgnoredStats, and its own value adds to the inherited one. ----

        /// <summary>A stat set's own value of a stat, its constant and the level's together (Frost Bomb's radius is 24 + 7 at
        /// level 20); null when it has none of its own.</summary>
        public int? Own(Combat? level, int set, string stat)
        {
            bool has = false;
            int value = 0;
            if (Sets is { } sets && set < sets.Count && sets[set].Stats.TryGetValue(stat, out int constant)) (has, value) = (true, constant);
            if (level?.Sets?.FirstOrDefault(s => s.Set == set)?.Stats.TryGetValue(stat, out int added) == true) (has, value) = (true, value + added);
            return has ? value : null;
        }

        /// <summary>A stat set's value of a stat, null when neither it nor the main set gives it one.</summary>
        public int? Find(Combat? level, int set, string stat)
        {
            int? own = Own(level, set, stat), main = Inherits(set, stat) ? Own(level, 0, stat) : null;
            return own is null ? main : own + (main ?? 0);
        }

        /// <inheritdoc cref="Find"/>
        public int Stat(Combat? level, int set, string stat) => Find(level, set, stat) ?? 0;

        /// <summary>Whether a stat set has an implicit flag.</summary>
        public bool Flag(int set, string flag) => OwnFlag(set, flag) || Inherits(set, flag) && OwnFlag(0, flag);

        /// <summary>All stats of a stat set.</summary>
        public Dictionary<string, int> StatsOf(Combat? level, int set)
        {
            var all = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (int k in set > 0 ? new[] { 0, set } : [0])
            {
                if (Sets is { } sets && k < sets.Count) Add(k, sets[k].Stats);
                if (level?.Sets?.FirstOrDefault(s => s.Set == k) is { } made) Add(k, made.Stats);
            }
            return all;
            void Add(int from, IReadOnlyDictionary<string, int> stats)
            {
                foreach (var (stat, value) in stats)
                    if (from == set || Inherits(set, stat)) all[stat] = all.GetValueOrDefault(stat) + value;
            }
        }

        /// <summary>All implicit flags of a stat set.</summary>
        public HashSet<string> FlagsOf(int set)
        {
            var all = Sets is { } sets && set < sets.Count ? sets[set].Flags.ToHashSet(StringComparer.Ordinal) : [];
            if (set > 0 && Sets is [var main, ..]) all.UnionWith(main.Flags.Where(f => Inherits(set, f)));
            return all;
        }

        private bool OwnFlag(int set, string flag) => Sets is { } sets && set < sets.Count && sets[set].Flags.Contains(flag);

        private bool Inherits(int set, string stat) => set > 0 && Sets is { } sets && set < sets.Count && !sets[set].Ignores.Contains(stat);
    }

    /// <summary>One of an effect's stat sets: GrantedEffectStatSets Id, its implicit stats (flags such as
    /// base_is_projectile, always_pierce, is_area_damage) and its constant stats by Stats Id.</summary>
    public sealed record StatSet(string Id, IReadOnlyList<string> Flags, IReadOnlyDictionary<string, int> Stats)
    {
        /// <summary>The main set's stats and flags a further set does not have (IgnoredStats); every other one it inherits, and
        /// its own value of the same stat adds to it (<see cref="Effect.Stat"/>).</summary>
        public IReadOnlyList<string> Ignores { get; init; } = [];
    }

    /// <summary>A stat set's values at a gem level: <paramref name="Set"/> is its index in <see cref="Effect.Sets"/>;
    /// its level stats (AdditionalStats by Stats Id), its resolved base damage by element ("physical", "fire", "cold",
    /// "lightning", "chaos"; the tooltip's numbers), its damage over time per minute by element and its BaseMultiplier
    /// (1/10000: an attack's share of the weapon hit).</summary>
    public sealed record LevelSet(int Set, IReadOnlyDictionary<string, int> Stats,
        IReadOnlyDictionary<string, (int Min, int Max)> Damage, IReadOnlyDictionary<string, int> Dot, int Multiplier = 0)
    {
        /// <summary>The weapon damage by type an attack brings itself (main_ / off_hand_weapon_*_damage: a shield skill, a
        /// concoction), used instead of the item's; empty for an attack with the weapon's.</summary>
        public IReadOnlyDictionary<string, (int Min, int Max)> Weapon { get; init; } = new Dictionary<string, (int, int)>();

        /// <summary>The crit chance that goes with <see cref="Weapon"/>, in 1/100 percent.</summary>
        public int Critical { get; init; }

        /// <summary>The spell's own critical chance (GESSPL SpellCritChance), in 1/100 percent.</summary>
        public int SpellCritical { get; init; }

        /// <summary>Whether the set has a share of its own at some level: its 0 is then the whole weapon damage (Rapid
        /// Assault's final stab at level 1), not a share it leaves to the main set.</summary>
        public bool OwnShare { get; init; }
    }

    /// <summary>One gem level: the GEPL row and the GESSPL rows (the effect's StatSet first, then its AdditionalStatSets),
    /// and its <see cref="Combat"/> values when gems.json has them.</summary>
    public sealed record Level(int GemLevel, uint EffectsPerLevelRow, IReadOnlyList<uint> StatSetRows, Combat? Combat = null);

    /// <summary>A gem level's combat values (gems.py): the added attack time (1.0: the level's _23; before, total_attack_time_+_ms) and
    /// attack_maximum_action_distance_+ (game units), and the hits in the order they land (Rolling Slam: the first slam,
    /// then the second). A minion skill's level also has its minions' level (MinionGemLevelScaling), how many may be out
    /// (its MinionType's LimitStat) and their duration (base_skill_effect_duration, ms); 0 when gems.json has none.
    /// <paramref name="ActionTimeMultiplier"/>: the supports' factor of the action time (Rapid Attacks I: 1 / 1.15), set
    /// by <c>InstanceGemsPoe2.Supported</c>.</summary>
    /// <remarks>K0's skill engine values: GEPL Cooldown (ms), StoredUses, Reservation (spirit), AttackSpeedMultiplier (%)
    /// and the level's stat sets (<see cref="LevelSet"/>, in the order of the record's rows).</remarks>
    public sealed record Combat(int AddedAttackMs, int AddedReach, IReadOnlyList<Hit> Hits, int Mana = 0,
        int MinionLevel = 0, int MinionLimit = 0, int DurationMs = 0, Support? Support = null,
        int CooldownMs = 0, int Uses = 0, int Spirit = 0, int AttackSpeed = 0, IReadOnlyList<LevelSet>? Sets = null,
        Shot? Shot = null, double ActionTimeMultiplier = 1)
    {
        /// <summary>What the player's total_cast_time_+_ms adds to a spell's cast time after its speed.</summary>
        public int AddedCastMs { get; init; }

        /// <summary>The life a player with Sanguimancy pays for the skill besides: <see cref="Mana"/>, or with supports
        /// <c>SkillModifiers.BaseCost</c> of the level's mana cost, set by <c>InstanceGemsPoe2.Supported</c>.</summary>
        public int SanguimancyLife { get => _sanguimancyLife ?? Mana; init => _sanguimancyLife = value; }
        private readonly int? _sanguimancyLife;
        /// <summary>The mana cost with the supports' multiplier and what the player's stats add to its base (Archmage), before every
        /// increase, final and efficiency: what Lifetap turns into life and Derange asks as energy shield.</summary>
        public int TotalMana { get => _totalMana ?? SanguimancyLife; init => _totalMana = value; }
        private readonly int? _totalMana;

        /// <summary>Life the skill costs besides its mana: a share of the maximum (base_life_cost_%, Paquate's Pact), before every
        /// increase and efficiency.</summary>
        public int AddedLife { get; init; }

        /// <summary>The supports' cost final in percent, for the life and energy shield costs (<see cref="Mana"/> has it).</summary>
        public int CostFinal { get; init; }

        /// <summary>The percent of <see cref="Mana"/> its supports turn into life (Lifetap) and add as an energy shield cost
        /// (Derange), set by <c>InstanceGemsPoe2.Supported</c>.</summary>
        public int LifeInsteadOfMana { get; init; }
        public int EnergyShieldOfMana { get; init; }
        /// <summary>The Runic Ward a use costs: the level's own, with supports and player <c>SkillModifiers.WardCost</c>.</summary>
        public int Ward { get; init; }
        /// <summary>The energy shield a use costs (CostTypes ES: Blessing of Lunaris alone).</summary>
        public int EnergyShield { get; init; }
        /// <summary>The costs that are a percent of a pool, by the client's CostTypes: ManaPercent at once.</summary>
        public IReadOnlyDictionary<string, int>? PercentCosts { get; init; }

        /// <summary>What the skill costs a minute while it is channelled, by the pool's name ("Mana", "Life", "ES", "Rage", "Ward"; with
        /// "Percent" a share of the maximum), without supports: <c>ChannelCostPoe2</c>.</summary>
        public IReadOnlyDictionary<string, int> PerMinute { get; init; } = new Dictionary<string, int>();
        /// <summary>The player's cost increases and cost efficiency (without the mana cost's own) for this skill, which its life and
        /// energy shield costs take too.</summary>
        public int CostIncrease { get; init; }
        public int CostEfficiency { get; init; }

        /// <summary>GrantedEffectsPerLevel Reservation (<see cref="Spirit"/>): the Spirit a persistent skill takes while
        /// active (Skeletal Warrior 60 per minion past the free ones, Herald of Ash 30); 0 for a skill that reserves none.</summary>
        public int Reservation => Spirit;

        /// <summary>The Spirit the compatible supports socketed in the gem reserve themselves (their GrantedEffectsPerLevel
        /// Reservation: Thornskin I 20, Mysticism I 15), added once to a persistent skill's reservation; 0 without
        /// (SupportMechanicsPoe2.Spirit).</summary>
        public int SupportSpirit { get; init; }

        /// <summary>The compatible supports' ReservationMultipliers together, in ten thousandths (the client's stat
        /// combined_support_reservation_multiplier_permyriad); 10000 without.</summary>
        public int SupportReservationPermyriad { get; init; } = 10000;

        /// <summary>The mana of <see cref="PerMinute"/> (gems.py "manaPerMinute", CostTypes ManaPerMinute: 34 skills, mostly
        /// channels), beside <see cref="Mana"/> a use; 0 without, and with a gems.json older than the value.</summary>
        public int ManaPerMinute
        {
            get => PerMinute.GetValueOrDefault("Mana");
            init => PerMinute = new Dictionary<string, int>(PerMinute) { ["Mana"] = value };
        }

        /// <summary>A spell's (or a warcry's secondary) base damage at this level, the two BaseResolvedValues of its
        /// minimum / maximum base damage stats (gems.py "baseDamage": Detonate Dead 19–28 at level 1); 0 without.</summary>
        public int BaseMinimum { get; init; }
        public int BaseMaximum { get; init; }

        /// <summary>The main stat set's stats the server reads for minions, curses, offerings, persistent buffs and
        /// warcries (gems.py K3_STATS: constants and the level's own); empty without them.</summary>
        public IReadOnlyDictionary<string, int> Stats { get; init; } = new Dictionary<string, int>();

        /// <summary>What a meta gem's support effect gives the skills socketed in it at this level.</summary>
        public IReadOnlyDictionary<string, int> Meta { get; init; } = new Dictionary<string, int>();

        /// <summary>GrantedEffectsPerLevel AttackTime (ms): the skill's own attack time instead of the weapon's (the client's
        /// active_skill_base_attack_time_override, 0x14229f15e; Shield Charge 600); 0 without.</summary>
        public int AttackTimeMs { get; init; }

        /// <summary>A stat of <see cref="Stats"/>, or <paramref name="fallback"/>.</summary>
        public int Stat(string id, int fallback = 0) => Stats.TryGetValue(id, out int v) ? v : fallback;
    }

    /// <summary>A crossbow ammo gem's shot at a gem level (gems.py "shot"): the effect that fires the loaded bolts, its
    /// GEPL and GESSPL rows, its combat values, the bolts a load gives and the load's time (ms). AttackSpeed (K0's
    /// "attackSpeed", K2's "speed": the same GrantedEffectsPerLevel AttackSpeedMultiplier, in percent: −40 attacks at 60 %
    /// of the weapon's speed, Boneshatter).</summary>
    public sealed record Shot(int EffectRow, string Id, uint EffectsPerLevelRow, IReadOnlyList<uint> StatSetRows,
        Combat Combat, int Bolts, int LoadMs);

    /// <summary>What a support gem's level does to the skill it supports, as the server applies it (gems.py
    /// <c>support</c>): GrantedEffectsPerLevel CostMultiplier in percent (Magnified Area 130), the combined "more damage"
    /// percent of its unconditional support_*damage_+%_final stats (Brutality 25, Multishot −35), its
    /// base_skill_area_of_effect_+% (Magnified Area 35) and its support_*cost_+%_final (Efficiency −30).</summary>
    public sealed record Support(int CostMultiplier = 100, int MoreDamage = 0, int AreaIncrease = 0, int CostFinal = 0);

    /// <summary>One hit: GESSPL BaseMultiplier in 1/10000 (−2500: 75 % of the damage, 5000: 150 %) and the area's radius
    /// in game units (0 without one). An attack's hit (K2, gems.py) also has its projectiles, the targets each pierces
    /// (<see cref="PierceAll"/> with always_pierce), chains, the stun multiplier (percent, more or less stun buildup) and
    /// <see cref="HitFlags"/>.</summary>
    public sealed record Hit(int Multiplier, int Radius, int Projectiles = 0, int Pierce = 0, int Chains = 0, int Stun = 0,
        HitFlags Flags = HitFlags.None);

    public const int PierceAll = 255;

    /// <summary>A hit's stat set flags (gems.py): it fires projectiles, deals area damage, is hidden from the gem's usage
    /// stats (a part that needs a condition, as Boneshatter's shockwave).</summary>
    [Flags]
    public enum HitFlags { None = 0, Projectile = 1, Area = 2, Hidden = 4 }

    /// <param name="GemType">SkillGems GemType (0 skill, 1 support, 2 spirit); -1 unknown, then <paramref name="Kind"/> decides.</param>
    /// <param name="CraftingLevel">SkillGems CraftingLevel (gems.json "tier"): the lowest uncut gem it is cut from, 0 for a gem
    /// that is never cut; -1 unknown, then <see cref="SupportData"/>'s counts.</param>
    /// <param name="Experience">ItemExperiencePerLevel Experience for levels 1, 2, … of the gem's ItemExperienceType
    /// (gems.json "experience"); null: <see cref="RegularExperience"/>.</param>
    public sealed record Gem(string Id, int Row, string Name, uint Hash, int SkillGemsRow, int GemEffectsRow, byte Colour,
        string Kind, int MinLevel, int Strength, int Dexterity, int Intelligence, Effect Effect, IReadOnlyList<Level> Levels,
        int GemType = -1, IReadOnlyList<int>? Experience = null, IReadOnlyList<string>? SkillTypes = null,
        IReadOnlyList<int>? Weapons = null, int CraftingLevel = -1)
    {
        /// <summary>What quality gives (GrantedEffectQualityStats): thousandths of a stat for each percent, in these stat sets.</summary>
        public IReadOnlyList<(string Stat, int Permille, IReadOnlyList<int> Sets)> QualityStats { get; init; } = [];

        /// <summary>What quality gives as well with Advanced Thaumaturgy (its AltStats), like <see cref="QualityStats"/>.</summary>
        public IReadOnlyList<(string Stat, int Permille, IReadOnlyList<int> Sets)> FurtherQualityStats { get; init; } = [];

        /// <summary>What a meta gem's support effect gives the skills socketed in it (gems.json "meta"), flags as 1.</summary>
        public IReadOnlyDictionary<string, int> MetaStats { get; init; } = NoMeta;

        // One table for every gem without: records compare it by reference.
        internal static readonly IReadOnlyDictionary<string, int> NoMeta = new Dictionary<string, int>();

        /// <summary>Whether the shot of an ammunition gem is of the type Merging: that is on the shot's own effect.</summary>
        public bool ShotMerges { get; init; }

        /// <summary>Whether its projectiles count as arrows: a bow's, with skill_can_fire_arrows (the client's 0x14275d220).</summary>
        public bool FiresArrows => Weapons is [6] && Effect.Sets is [var set, ..] && (set.Flags.Contains("skill_can_fire_arrows") || set.Stats.ContainsKey("skill_can_fire_arrows"));

        /// <summary>This gem's quality in percent, its stats already added (<see cref="WithQuality"/>).</summary>
        public int Quality { get; private init; }

        /// <summary>Whether the gem's item is corrupted ("+{0} to Level of all Corrupted Spell Skill Gems").</summary>
        public bool Corrupted { get; internal init; }

        /// <summary>The gem as its item has it: the quality and whether it is corrupted.</summary>
        /// <summary>Whether <see cref="FurtherQualityStats"/> are among them.</summary>
        public bool FurtherQuality { get; private init; }

        /// <summary>The levels its item adds to its own (<see cref="Protocol.Instance.Item.GemLevelBonus"/>).</summary>
        public int LevelBonus { get; private init; }

        /// <summary>This gem as that item of it: with the item's quality and added levels, and the quality the player adds.</summary>
        public Gem As(Protocol.Instance.Item item, int addedQuality = 0, bool further = false) => WithQuality(item.Quality + addedQuality, further) with { LevelBonus = item.GemLevelBonus, Corrupted = item.Corrupted };

        /// <summary>The gem at a quality: its quality stats (rounded down) added to its stat sets' values, at every level
        /// where a level gives that stat (one without it has none of it, not the constant's), else to the constant ones.</summary>
        public Gem WithQuality(int percent, bool further = false)
        {
            if (Quality != 0) throw new InvalidOperationException($"{Id} has quality {Quality} already");
            percent = Math.Clamp(percent, 0, MaximumQuality);
            if (percent == 0) return this;
            static Dictionary<string, int> Plus(IReadOnlyDictionary<string, int> stats, string id, int value)
            {
                var d = new Dictionary<string, int>(stats);
                d[id] = d.GetValueOrDefault(id) + value;
                return d;
            }
            var made = this;
            foreach (var (stat, permille, sets) in further ? QualityStats.Concat(FurtherQualityStats) : QualityStats)
            {
                int value = percent * permille / 1000;
                if (value == 0) continue;
                // The hits' own values (gems.py combat()) come from the same stats: the main set's hit, or the further sets' when the main deals none.
                int skipped = made.Effect.Sets is [var first, ..] && first.Flags.Contains("base_deal_no_damage") ? 1 : 0;
                IReadOnlyList<Hit> Hits(Combat c) => [.. c.Hits.Select((h, at) => !sets.Contains(at + skipped) ? h : stat switch
                {
                    "active_skill_base_area_of_effect_radius" => h with { Radius = h.Radius + value },
                    "active_skill_base_secondary_area_of_effect_radius" when made.Effect.Own(c, at + skipped, "active_skill_base_area_of_effect_radius") is null => h with { Radius = h.Radius + value },
                    "base_number_of_projectiles" => h with { Projectiles = h.Projectiles + value },
                    "projectile_base_number_of_targets_to_pierce" when h.Pierce != PierceAll => h with { Pierce = h.Pierce + value },
                    "number_of_chains" => h with { Chains = h.Chains + value },
                    "active_skill_hit_damage_stun_multiplier_+%_final" => h with { Stun = h.Stun + value },
                    _ => h,
                })];
                made = made with { Levels = [.. made.Levels.Select(l => l.Combat is { } c ? l with { Combat = c with { Hits = Hits(c) } } : l)] };
                foreach (int k in sets)
                {
                    bool levelled = made.Levels.Any(l => l.Combat?.Sets?.Any(s => s.Set == k && s.Stats.ContainsKey(stat)) == true);
                    bool summed = made.Levels.Any(l => l.Combat?.Stats.ContainsKey(stat) == true);
                    made = made with
                    {
                        Levels = [.. made.Levels.Select(l => l.Combat is not { } c ? l : l with { Combat = c with
                        {
                            Stats = summed ? Plus(c.Stats, stat, value) : c.Stats,
                            // What gems.py also writes as values of their own (minion()).
                            DurationMs = c.DurationMs > 0 && k == 0 && stat == "base_skill_effect_duration" ? c.DurationMs + value : c.DurationMs,
                            MinionLimit = c.MinionLimit > 0 && k == 0 && stat.StartsWith("base_number_of_", StringComparison.Ordinal) && stat.EndsWith("_allowed", StringComparison.Ordinal)
                                ? c.MinionLimit + value : c.MinionLimit,
                            Sets = c.Sets?.Select(s => s.Set == k && levelled ? s with { Stats = Plus(s.Stats, stat, value) } : s).ToList(),
                        } })],
                        Effect = levelled || made.Effect.Sets is not { } constant ? made.Effect
                            : made.Effect with { Sets = [.. constant.Select((s, at) => at == k ? s with { Stats = Plus(s.Stats, stat, value) } : s)] },
                    };
                }
            }
            return made with { Quality = percent, FurtherQuality = further };
        }

        /// <summary>Whether an uncut gem of a tier (UncutGems Tier; 0: an uncut gem without one) can be cut into this gem,
        /// as the gem window has it (1.0: 0x140b9606a).</summary>
        public bool CutFrom(int tier) =>
            (CraftingLevel >= 0 ? CraftingLevel : SupportData?.CraftingLevel) is not { } lowest || lowest != 0 && (tier <= 0 || lowest <= tier);

        /// <summary>Whether the data has a row for this very level: <see cref="At"/> takes the next lower one, which is right for a
        /// level that items raise, but a gem must not be made or raised to a level it does not have.</summary>
        public bool HasLevel(int level) => Levels.Any(l => l.GemLevel == level);

        /// <summary>Whether the gem's skill has the ActiveSkillTypes Id (gems.json "skillTypes"; false without them).</summary>
        public bool Is(string skillType) => SkillTypes?.Contains(skillType) == true;

        /// <summary>A support gem's supports.json entry (its type expressions and level stats, wave 46 follow-up); null without it.</summary>
        public Poe2Supports.Support? SupportData { get; init; }

        /// <summary>A skill gem's supports.json entry (its ActiveSkillTypes); null without it.</summary>
        public Poe2Supports.Skill? SkillData { get; init; }

        /// <summary>The character level the gem needs by its item's level (gems.json "requiredLevels"); empty without it.</summary>
        public IReadOnlyList<(int GemLevel, int Character)> RequiredLevels { get; init; } = [];

        /// <summary>The character level the gem needs at a level, within the levels the item may have as the client looks
        /// it up (0x14290a450); null when gems.json does not say.</summary>
        public int? RequiredLevel(int gemLevel) => RequiredLevels.Count == 0 ? null
            : RequiredLevels[Math.Max(0, RequiredLevels.Count(r => r.GemLevel <= gemLevel) - 1)].Character;

        /// <summary>What the skill adds to the base gold of an item that carries it, for levels 1, 2, … of the carried skill
        /// (gems.json "inherentGold", GoldInherentSkillPricesPerLevel); empty for a skill without a price.</summary>
        public IReadOnlyList<int> InherentGold { get; init; } = [];

        /// <summary>The price of the skill at a level; 0 at a level without a row, as the client's exact lookup gives
        /// (0x142b93b2d on build 27491293).</summary>
        public int InherentPrice(int level) => level >= 1 && level <= InherentGold.Count ? InherentGold[level - 1] : 0;

        /// <summary>The level a socketed support of this gem has from its item's SkillGem i32 (<see cref="ItemExperience"/>:
        /// a support's i32 is its level): at least 1, at most the highest level its tables have.</summary>
        public int SupportLevel(int itemValue) =>
            Math.Clamp(itemValue, 1, Math.Max(1, SupportData?.MaxLevel ?? (Levels.Count > 0 ? Levels[^1].GemLevel : 1)));

        /// <summary>The gem's rows at a level: the highest level the table has up to it (the first one below the table).</summary>
        public Level? At(int level)
        {
            // Asked for thousands of times a second: without an enumerator or a closure.
            for (int i = Levels.Count - 1; i >= 0; i--) if (Levels[i].GemLevel <= level) return Levels[i];
            return Levels.Count > 0 ? Levels[0] : null;
        }

        /// <summary>The SkillGem item component's first i32 for this gem at a level (build 26744644, reader 0x1421f7690):
        /// a GemType 1 (support) gem takes it as its level; any other gem as experience, from which the client derives
        /// the level (0x1421f8730: the highest level whose threshold it reaches). Level 2 is 768, not 0 (level 1).</summary>
        public int ItemExperience(int level)
        {
            if (GemType == 1 || (GemType < 0 && Kind == SupportKind)) return Math.Max(1, level);
            var thresholds = Experience is { Count: > 0 } own ? own : RegularExperience;
            return thresholds[Math.Clamp(level, 1, thresholds.Count) - 1];
        }

        /// <summary>The level the client derives from a SkillGem item component's first i32, as <see cref="ItemExperience"/>
        /// writes it.</summary>
        public int ItemLevel(int itemValue)
        {
            if (GemType == 1 || (GemType < 0 && Kind == SupportKind)) return SupportLevel(itemValue);
            var thresholds = Experience is { Count: > 0 } own ? own : RegularExperience;
            return Math.Max(1, thresholds.Count(t => t <= itemValue));
        }

        /// <summary>The character level a skill gem asks for at a level: <see cref="RequiredLevel"/>, or with a gems.json that does not
        /// say what the client has for the most (0x14290a450: ItemExperiencePerLevel Level of its ItemExperienceType): none for the types
        /// of Pinnacle of Power (46, level 20) and the playtest gems (47, six levels); the fixed levels 8, 11 and 14 ask what type 0
        /// does. None for a support.</summary>
        public int AskedLevel(int level) =>
            Kind == SupportKind ? 0 : RequiredLevel(level) ?? (Experience is { Count: 6 or 20 } ? 0 : RegularRequiredLevel[Math.Clamp(level, 1, RegularRequiredLevel.Count) - 1]);
    }

    /// <summary>ItemExperiencePerLevel Level for levels 1-20 of ItemExperienceTypes row 0 (build 27491293).</summary>
    public static readonly IReadOnlyList<int> RegularRequiredLevel = [0, 3, 6, 10, 14, 18, 22, 26, 31, 36, 41, 46, 52, 58, 64, 66, 72, 78, 84, 90];

    /// <summary>The attribute a gem asks for (1.0's 0x14290c070): <paramref name="percent"/> is its SkillGems share of the
    /// attribute, <paramref name="requiredLevel"/> its <see cref="Gem.AskedLevel"/>; 7 or less is none.</summary>
    public static int RequiredAttribute(int requiredLevel, int percent)
    {
        if (percent <= 0) return 0;
        int value = (int)Math.Floor(Math.Pow(percent / 100.0, 0.9) * ((requiredLevel - 3) * 1.7 + 5) + 0.5) + 4;
        return value > 7 ? value : 0;
    }

    /// <summary>ItemExperiencePerLevel Experience for levels 1–20 of ItemExperienceTypes row 0 "PoE2GemProgressionRegular"
    /// (440 skill and 36 spirit gems: Unearth, Rolling Slam ...); used when gems.json has no "experience".</summary>
    public static readonly IReadOnlyList<int> RegularExperience = [0, 768, 9702, 67178, 243700, 824190, 2104945, 5520325,
        14891562, 36390616, 72329816, 140079525, 265807499, 488536627, 774300949, 1028313681, 1282326412, 1536339143,
        1790351874, 2044364605];

    public sealed record Uncut(string Id, int Row, string Name, uint Hash, int Tier, string Kind);

    public const string DefaultPath = "data/poe2/gems.json";
    public const string SkillKind = "skill", SupportKind = "support", SpiritKind = "spirit";

    readonly IReadOnlyDictionary<int, Gem> _byRow;
    readonly IReadOnlyDictionary<uint, Gem> _byHash;
    readonly IReadOnlyList<Uncut> _uncut;
    readonly IReadOnlyDictionary<string, int> _starting;

    /// <param name="starting">The classes' starting gems: the class's object type (Characters Id) → the gem's row.</param>
    public Poe2Gems(IReadOnlyList<Gem> gems, IReadOnlyList<Uncut> uncut, IReadOnlyDictionary<string, int>? starting = null)
    {
        _byRow = gems.GroupBy(g => g.Row).ToDictionary(g => g.Key, g => g.First());
        _byHash = gems.GroupBy(g => g.Hash).ToDictionary(g => g.Key, g => g.First());
        _uncut = uncut;
        _starting = starting ?? new Dictionary<string, int>();
    }

    IReadOnlyDictionary<string, Gem> _triggered = new Dictionary<string, Gem>();

    /// <summary>A skill that another skill or a support triggers, by its GrantedEffects id (gems.json "triggered"); it has
    /// levels and no item.</summary>
    public Gem? Triggered(string effectId) => _triggered.GetValueOrDefault(effectId);

    /// <summary>The off hand of a <see cref="WeaponAttack"/> row that takes whatever it holds.</summary>
    public const int AnyWieldable = 30;

    IReadOnlyList<int> _formAttacks = [];

    /// <summary>A talisman's basic attack by the form chosen for it, a row of the client's CharacterShapeShiftBasicSkills (gems.json
    /// "formAttacks"): Maul, Shred or Rend. "Each form grants a basic attack skill" (ClientStrings 9067). Null without the data.</summary>
    public Gem? FormAttack(int row) => (uint)row < (uint)_formAttacks.Count ? FindRow(_formAttacks[row]) : null;

    IReadOnlyDictionary<(int Main, int Off), int> _weaponAttacks = new Dictionary<(int, int), int>();

    /// <summary>The default attack of a character by what the hands hold (WieldableClasses rows, 0 an empty hand): the first
    /// gem of the client's CharacterMeleeSkills row (gems.json "weaponAttacks"), the one naming the off hand before the one
    /// for any. Null for a hand without a row, or without the data.</summary>
    public Gem? WeaponAttack(int mainHand, int offHand) =>
        _weaponAttacks.TryGetValue((mainHand, offHand), out int row) || _weaponAttacks.TryGetValue((mainHand, AnyWieldable), out row)
            ? FindRow(row) : null;

    public static readonly Poe2Gems Empty = new([], []);

    IReadOnlyDictionary<int, IReadOnlyList<int>> _tags = new Dictionary<int, IReadOnlyList<int>>();

    /// <summary>A gem's GemEffects GemTags rows (gems.json "tags": 0 fire, 1 cold, 2 lightning, 3 chaos, 4 spell, 30 physical,
    /// and <see cref="Poe2SkillKinds.AttackTag"/>), empty when the table has none.</summary>
    public IReadOnlyList<int> Tags(Gem gem) => _tags.GetValueOrDefault(gem.Row) ?? [];

    /// <summary>The same table with these tags (tests).</summary>
    public Poe2Gems WithTags(IReadOnlyDictionary<int, IReadOnlyList<int>> tags) => new(_byRow.Values.ToList(), _uncut, _starting) { _tags = tags, _triggered = _triggered };

    /// <summary>The same table with one gem changed (tests: what a stat of a gem does).</summary>
    internal Poe2Gems With(Gem changed) => new([.. _byRow.Values.Select(g => g.Row == changed.Row ? changed : g)], _uncut, _starting) { _tags = _tags, _triggered = _triggered };

    /// <summary>The same table with these client tables (tests).</summary>
    public Poe2Gems WithClientTables(Poe2ClientTables tables) => new(_byRow.Values.ToList(), _uncut, _starting) { _tags = _tags, ClientTables = tables };

    /// <summary>The gem a new character of a class (its object type, Characters Id) starts with, or null.</summary>
    public Gem? StartingGem(string characterId) => _starting.TryGetValue(characterId, out int row) ? FindRow(row) : null;

    public int Count => _byRow.Count;
    public IEnumerable<Gem> Gems => _byRow.Values;
    public IReadOnlyList<Uncut> UncutGems => _uncut;

    public Gem? FindRow(int row) => _byRow.GetValueOrDefault(row);
    /// <summary>The gem of a GrantedEffects Id, or null.</summary>
    public Gem? FindEffect(string id) => _byRow.Values.FirstOrDefault(g => g.Effect.Id == id);
    public Gem? FindHash(uint hash) => _byHash.GetValueOrDefault(hash);
    public Uncut? UncutByHash(uint hash) => _uncut.FirstOrDefault(u => u.Hash == hash);

    /// <summary>The uncut gem of a kind and tier (the tiered "Uncut Skill Gem (Level n)" items), or null.</summary>
    public Uncut? UncutFor(string kind, int tier) => _uncut.FirstOrDefault(u => u.Kind == kind && u.Tier == tier);

    /// <summary>
    /// The gem the gem window's cut request names. Which key the client sends is not verified live (the builder
    /// 0x140a4ca20 sends the selected entry's +0x8c): the BaseItemTypes row is tried first, then the item HASH32, the
    /// SkillGems row and the GemEffects row. Null when none names a gem.
    /// </summary>
    public Gem? Resolve(uint key) =>
        FindRow((int)key) ?? FindHash(key)
        ?? _byRow.Values.FirstOrDefault(g => g.SkillGemsRow == key) ?? _byRow.Values.FirstOrDefault(g => g.GemEffectsRow == key);

    /// <summary>A socketed gem as the character record keeps it: the BaseItemTypes row in the low 16 bits, the gem
    /// level in the next 8, the skill slot in the top 7.</summary>
    public static int Encode(int row, int level, int slot) => (row & 0xffff) | (level & 0xff) << 16 | (slot & 0x7f) << 24;

    public static (int Row, int Level, int Slot) Decode(int value) => (value & 0xffff, (value >> 16) & 0xff, (value >> 24) & 0x7f);

    /// <summary>A support gem socketed in the skill gem of a slot, as the same list keeps it (wave 46): the top bit set,
    /// the BaseItemTypes row in the low 16 bits, the socket in bits 16–19, the gem level in bits 20–23, the skill slot in
    /// bits 24–27 and its fifth bit in bit 30 (the skills passives grant, from slot 15 on), the level's higher bits in bits
    /// 28–29 (a skill gem socketed in a meta gem goes above 15, at most to 40; a save from before has 0 there). Skill gem entries never have the top bit (<see cref="Encode"/>).</summary>
    public static int EncodeSupport(int row, int level, int slot, int socket) =>
        (row & 0xffff) | (socket & 0xf) << 16 | (level & 0xf) << 20 | (slot & 0xf) << 24 | (level >> 4 & 3) << 28 | (slot >> 4 & 1) << 30 | int.MinValue;

    /// <summary>The most quality a gem has here (its item's quality is a byte), and the "socket" that keeps it.</summary>
    public const int MaximumQuality = 255, QualitySocket = 15;

    /// <summary>The quality of the skill gem of a slot in the same list: a support entry of a socket that no gem has (a reader
    /// that does not know it finds no such socket), the quality in the row's place. A save has it in the gem's item instead
    /// (<see cref="Poe2SavedGems"/>).</summary>
    public static int EncodeQuality(int quality, int slot) => EncodeSupport(quality, 0, slot, QualitySocket);

    /// <summary>The slots' gem qualities of a list.</summary>
    public static Dictionary<int, int> Qualities(IEnumerable<int> gems) => gems.Where(IsSupport).Select(DecodeSupport)
        .Where(s => s.Socket == QualitySocket).GroupBy(s => s.Slot).ToDictionary(g => g.Key, g => g.First().Row);

    public static bool IsSupport(int value) => value < 0;

    public static (int Row, int Level, int Slot, int Socket) DecodeSupport(int value) =>
        (value & 0xffff, (value >> 20) & 0xf | (value >> 24) & 0x30, (value >> 24) & 0xf | (value >> 26) & 0x10, (value >> 16) & 0xf);

    // The entry holds the crafted state of a support: bit 30 as EncodeSupport has it for a slot from 16 on, with a level of 0, which
    // no support has, and a socket that is not QualitySocket's.
    const int SupportStateMask = unchecked((int)0xf0f00000), SupportStateBits = unchecked((int)0xc0000000);

    /// <summary>The quality and corruption of a socketed support, a second entry beside its <see cref="EncodeSupport"/>
    /// one, which has no bit left for them: the top bit set, the quality in the low 8 bits, corrupted in bit 8, the socket
    /// in bits 16–19, the skill slot + 64 in bits 24–30. A server from before these entries sees a support of a skill slot
    /// that does not exist and drops it. Only written for a support that has either.</summary>
    public static int EncodeSupportState(byte quality, bool corrupted, int slot, int socket) =>
        quality | (corrupted ? 0x100 : 0) | (socket & 0xf) << 16 | (slot & 0xf) << 24 | SupportStateBits;

    public static bool IsSupportState(int value) => (value & SupportStateMask) == SupportStateBits && (value >> 16 & 0xf) != QualitySocket;

    public static (byte Quality, bool Corrupted, int Slot, int Socket) DecodeSupportState(int value) =>
        ((byte)value, (value & 0x100) != 0, (value >> 24) & 0xf, (value >> 16) & 0xf);

    /// <summary>The tables of <paramref name="path"/>, or <see cref="Empty"/> without the file. The support data of
    /// supports.json beside it (<see cref="Poe2Supports"/>, wave 46 follow-up) joins each gem when that file is there.</summary>
    public static Poe2Gems Load(string path = DefaultPath)
    {
        var folder = Path.GetDirectoryName(path) ?? "";
        var gems = WithSupports(LoadGems(path), Poe2Supports.Load(Path.Combine(folder, "supports.json")));
        if (!ReferenceEquals(gems, Empty)) (gems.ClientTables, gems.ReadFrom) = (Poe2ClientTables.Load(folder), path);
        return gems;
    }

    public Poe2ClientTables ClientTables { get; internal set; } = Poe2ClientTables.Empty;

    /// <summary>The gems.json these tables were read from.</summary>
    public string ReadFrom { get; private set; } = DefaultPath;

    /// <summary>The gems with their supports.json entries (<see cref="Gem.SupportData"/>, <see cref="Gem.SkillData"/>).</summary>
    public static Poe2Gems WithSupports(Poe2Gems gems, Poe2Supports supports)
    {
        if (ReferenceEquals(supports, Poe2Supports.Empty)) return gems;
        return new([.. gems.Gems.Select(g => g with { SupportData = supports.SupportOf(g.Row), SkillData = supports.SkillOf(g.Row) })],
            gems._uncut, gems._starting) { _tags = gems._tags, _triggered = gems._triggered, _supportData = supports, _weaponAttacks = gems._weaponAttacks, _formAttacks = gems._formAttacks };
    }

    private Poe2Supports _supportData = Poe2Supports.Empty;

    /// <summary>How many Kalguuran supports a character of this level can have.</summary>
    public int KalguuranLimit(int level) => _supportData.KalguuranLimit(level);

    static Poe2Gems LoadGems(string path)
    {
        if (!File.Exists(path)) return Empty;
        _maps = new() { [("{}", false)] = NoStats, [("{}", true)] = NoRanges };
        try { return ReadGems(path); }
        finally { _maps = null; }
    }

    static Poe2Gems ReadGems(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var gems = new List<Gem>();
        var tagsOf = new Dictionary<int, IReadOnlyList<int>>();
        int items = -1;
        IEnumerable<JsonElement> all = doc.RootElement.GetProperty("skills").EnumerateArray();
        if (doc.RootElement.TryGetProperty("triggered", out var others)) (items, all) = (all.Count(), all.Concat(others.EnumerateArray()));
        foreach (var e in all)
        {
            var fx = e.GetProperty("effect");
            var levels = e.GetProperty("levels").EnumerateArray()
                .Select(l => new Level(l[0].GetInt32(), l[1].GetUInt32(), [.. l[2].EnumerateArray().Select(r => r.GetUInt32())],
                    l.GetArrayLength() > 3 ? ReadCombat(l[3]) : null)).ToList();
            var shares = levels.SelectMany(l => l.Combat?.Sets ?? []).Where(s => s.Multiplier != 0).Select(s => s.Set).ToHashSet();
            var shotShares = levels.SelectMany(l => l.Combat?.Shot?.Combat.Sets ?? []).Where(s => s.Multiplier != 0).Select(s => s.Set).ToHashSet();
            levels = [.. levels.Select(l => l.Combat is { } c ? l with { Combat = WithShares(c, shares) with { Shot = c.Shot is { } s ? s with { Combat = WithShares(s.Combat, shotShares) } : null } } : l)];
            gems.Add(new Gem(Str(e, "id"), e.GetProperty("row").GetInt32(), Str(e, "name"), e.GetProperty("hash").GetUInt32(),
                Int(e, "skillGemsRow"), Int(e, "gemEffectsRow"), (byte)Int(e, "colour"), Str(e, "kind"), Int(e, "minLevel"),
                Int(e, "strength"), Int(e, "dexterity"), Int(e, "intelligence"),
                new Effect(Int(fx, "row"), Str(fx, "id"), fx.GetProperty("hash").GetUInt32(), NullableStr(fx, "activeSkill"), NullableStr(fx, "skillName"),
                    fx.TryGetProperty("minion", out var minion) && minion.ValueKind == JsonValueKind.True,
                    Int(fx, "castMs"),
                    fx.TryGetProperty("types", out var types) && types.ValueKind == JsonValueKind.Array
                        ? [.. types.EnumerateArray().Select(One)] : null,
                    fx.TryGetProperty("weapon", out var weapon) && weapon.ValueKind == JsonValueKind.Number ? weapon.GetInt32() : null,
                    fx.TryGetProperty("sets", out var sets) && sets.ValueKind == JsonValueKind.Array
                        ? [.. sets.EnumerateArray().Select(s => new StatSet(Str(s, "id"),
                            s.TryGetProperty("flags", out var f) ? [.. f.EnumerateArray().Select(One)] : [],
                            IntMap(s, "stats")) { Ignores = s.TryGetProperty("ignores", out var no) ? [.. no.EnumerateArray().Select(One)] : [] })] : null, (ushort)Int(fx, "action"),
                    fx.TryGetProperty("minionType", out var minionType) && minionType.ValueKind == JsonValueKind.Number ? minionType.GetInt32() : NoMinionType)
                    { Variations = fx.TryGetProperty("variations", out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 3 ? (v[0].GetInt32(), v[1].GetInt32(), v[2].GetInt32()) : default,
                      Form = fx.TryGetProperty("form", out var form) ? form.GetInt32() : 0, CooldownAt = Int(fx, "cooldownAt") },
                levels,
                e.TryGetProperty("gemType", out var gemType) && gemType.ValueKind == JsonValueKind.Number ? gemType.GetInt32() : -1,
                e.TryGetProperty("experience", out var xp) && xp.ValueKind == JsonValueKind.Array
                    ? xp.EnumerateArray().Select(x => x.GetInt32()).ToList() : null,
                // The skill types as gems.py writes them, or as the effect's "types" (K0's map writes them there).
                (e.TryGetProperty("skillTypes", out var gemTypes) || fx.TryGetProperty("types", out gemTypes)) && gemTypes.ValueKind == JsonValueKind.Array
                    ? gemTypes.EnumerateArray().Select(One).ToList() : null,
                e.TryGetProperty("weapons", out var weapons) && weapons.ValueKind == JsonValueKind.Array
                    ? weapons.EnumerateArray().Select(w => w.GetInt32()).ToList() : null,
                e.TryGetProperty("tier", out var tier) && tier.ValueKind == JsonValueKind.Number ? tier.GetInt32() : -1)
            {
                MetaStats = IntMap(e, "meta") is { Count: > 0 } meta ? meta : Gem.NoMeta,
                QualityStats = QualityOf(e, "quality"), FurtherQualityStats = QualityOf(e, "altQuality"),
                InherentGold = e.TryGetProperty("inherentGold", out var inherent) && inherent.ValueKind == JsonValueKind.Array
                    ? [.. inherent.EnumerateArray().Select(v => v.GetInt32())] : [],
                RequiredLevels = e.TryGetProperty("requiredLevels", out var required) && required.ValueKind == JsonValueKind.Array
                    ? [.. required.EnumerateArray().Select(r => (r[0].GetInt32(), r[1].GetInt32())).OrderBy(r => r.Item1)] : [],
            });
            if (e.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
                tagsOf.TryAdd(gems[^1].Row, [.. tags.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32())]);
        }
        var triggered = items < 0 ? [] : gems.Skip(items).ToDictionary(g => g.Effect.Id);
        if (items >= 0) gems.RemoveRange(items, gems.Count - items);
        for (int k = 0; k < gems.Count; k++)
            if (gems[k].Levels.Select(l => l.Combat?.Shot?.Id).FirstOrDefault(id => id is not null) is { } shotId && triggered.GetValueOrDefault(shotId)?.Effect.Is("Merging") == true)
                gems[k] = gems[k] with { ShotMerges = true };
        var uncut = doc.RootElement.GetProperty("uncut").EnumerateArray()
            .Select(u => new Uncut(Str(u, "id"), Int(u, "row"), Str(u, "name"), u.GetProperty("hash").GetUInt32(), Int(u, "tier"), Str(u, "kind"))).ToList();
        var starting = new Dictionary<string, int>();
        if (doc.RootElement.TryGetProperty("starting", out var list))
            foreach (var s in list.EnumerateArray()) starting.TryAdd(Str(s, "character"), Int(s, "gem"));
        var weaponAttacks = new Dictionary<(int, int), int>();
        if (doc.RootElement.TryGetProperty("weaponAttacks", out var hands))
            foreach (var h in hands.EnumerateArray())
                if (h[2].GetArrayLength() > 0) weaponAttacks.TryAdd((h[0].GetInt32(), h[1].GetInt32()), h[2][0].GetInt32());
        int[] formAttacks = doc.RootElement.TryGetProperty("formAttacks", out var forms) ? [.. forms.EnumerateArray().Select(f => f.GetInt32())] : [];
        return new(gems, uncut, starting) { _tags = tagsOf, _triggered = triggered, _weaponAttacks = weaponAttacks, _formAttacks = formAttacks };
    }

    static Combat WithShares(Combat c, HashSet<int> shares) =>
        c.Sets is null ? c : c with { Sets = [.. c.Sets.Select(s => shares.Contains(s.Set) ? s with { OwnShare = true } : s)] };

    static Combat ReadCombat(JsonElement c) => new(Int(c, "attackMs"), Int(c, "reach"),
        c.TryGetProperty("hits", out var hits)
            ? [.. hits.EnumerateArray().Select(ReadHit)]
            : [], Int(c, "mana"), Int(c, "minionLevel"), Int(c, "minionLimit"), Int(c, "durationMs"),
        c.TryGetProperty("support", out var s) && s.ValueKind == JsonValueKind.Object
            ? new Support(s.TryGetProperty("costMultiplier", out _) ? Int(s, "costMultiplier") : 100, Int(s, "more"), Int(s, "area"), Int(s, "cost"))
            : null,
        Int(c, "cooldownMs"), Int(c, "uses"), c.TryGetProperty("spirit", out _) ? Int(c, "spirit") : Int(c, "reservation"),
        c.TryGetProperty("attackSpeed", out _) ? Int(c, "attackSpeed") : Int(c, "speed"),
        c.TryGetProperty("sets", out var sets) && sets.ValueKind == JsonValueKind.Array
            ? [.. sets.EnumerateArray().Select((l, i) => new LevelSet(l.TryGetProperty("set", out var at) ? at.GetInt32() : i, IntMap(l, "stats"),
                Ranges(l, "damage"), IntMap(l, "dot"), Int(l, "multiplier")) { Weapon = Ranges(l, "weapon"), Critical = Int(l, "critical"), SpellCritical = Int(l, "spellCritical") })]
            : null,
        c.TryGetProperty("shot", out var shot) && shot.ValueKind == JsonValueKind.Object
            ? new Shot(Int(shot, "effect"), Str(shot, "id"), shot.GetProperty("gepl").GetUInt32(),
                [.. shot.GetProperty("rows").EnumerateArray().Select(r => r.GetUInt32())], ReadCombat(shot), Int(shot, "bolts"),
                Int(shot, "loadMs"))
            : null)
    {
        // K3: a spell's base damage and the stats the minion, curse and persistent skills read.
        BaseMinimum = c.TryGetProperty("baseDamage", out var bd) && bd.ValueKind == JsonValueKind.Array && bd.GetArrayLength() >= 2 ? bd[0].GetInt32() : 0,
        BaseMaximum = c.TryGetProperty("baseDamage", out var bx) && bx.ValueKind == JsonValueKind.Array && bx.GetArrayLength() >= 2 ? bx[1].GetInt32() : 0,
        Stats = IntMap(c, "stats"),
        Meta = IntMap(c, "meta"),
        AttackTimeMs = Int(c, "attackTimeMs"),
        Ward = Int(c, "ward"),
        EnergyShield = Int(c, "energyShield"),
        PercentCosts = IntMap(c, "percentCosts"),
        PerMinute = IntMap(c, "perMinute") is { Count: > 0 } costs ? costs
            : Int(c, "manaPerMinute") is > 0 and var mana ? new Dictionary<string, int> { ["Mana"] = mana } : IntMap(c, "perMinute"),
    };

    static IReadOnlyDictionary<string, (int, int)> Ranges(JsonElement e, string name) =>
        e.TryGetProperty(name, out var d) && d.ValueKind == JsonValueKind.Object
            ? Shared<IReadOnlyDictionary<string, (int, int)>>(d, true, () => d.EnumerateObject().ToDictionary(p => string.Intern(p.Name), p => (p.Value[0].GetInt32(), p.Value[1].GetInt32())))
            : NoRanges;

    // [multiplier, radius] (wave 30), then (K2) projectiles, pierce, chains, stun, flags when gems.json has them.
    static Hit ReadHit(JsonElement h)
    {
        int At(int i) => h.GetArrayLength() > i ? h[i].GetInt32() : 0;
        return new(At(0), At(1), At(2), At(3), At(4), At(5), (HitFlags)At(6));
    }

    private static IReadOnlyList<(string Stat, int Permille, IReadOnlyList<int> Sets)> QualityOf(JsonElement gem, string name) => gem.TryGetProperty(name, out var quality)
        ? [.. quality.EnumerateArray().Select(q => (One(q[0]), q[1].GetInt32(), (IReadOnlyList<int>)[.. q[2].EnumerateArray().Select(x => x.GetInt32())]))] : [];

    // The names of stats, flags and types come back in thousands of levels: one string for each name, not one for each place. The table
    // stays for as long as the server runs, and every full garbage collection goes through all of it.
    static string One(JsonElement name) => string.Intern(name.GetString() ?? "");

    static IReadOnlyDictionary<string, int> IntMap(JsonElement e, string name) =>
        e.TryGetProperty(name, out var m) && m.ValueKind == JsonValueKind.Object
            ? Shared<IReadOnlyDictionary<string, int>>(m, false, () => m.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number)
                .ToDictionary(p => string.Intern(p.Name), p => p.Value.TryGetInt32(out int v) ? v : (int)Math.Clamp(p.Value.GetDouble(), int.MinValue, int.MaxValue)))
            : NoStats;

    // Forty levels of a gem mostly have the same few values, or none: one map for each content. Nobody writes into them.
    static readonly IReadOnlyDictionary<string, int> NoStats = new Dictionary<string, int>();
    static readonly IReadOnlyDictionary<string, (int, int)> NoRanges = new Dictionary<string, (int, int)>();
    [ThreadStatic] static Dictionary<(string Json, bool Range), object>? _maps;      // while a table is loaded

    static T Shared<T>(JsonElement json, bool range, Func<T> make) where T : class
    {
        if (_maps is not { } maps) return make();
        if (maps.TryGetValue((json.GetRawText(), range), out var known)) return (T)known;
        var made = make();
        maps[(json.GetRawText(), range)] = made;
        return made;
    }

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static string? NullableStr(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
}
