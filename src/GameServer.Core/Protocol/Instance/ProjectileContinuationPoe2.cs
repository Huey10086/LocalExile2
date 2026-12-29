using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What a player's projectile does after it strikes a monster (Agents/docs/poe2-gem-coverage.md, "Projectile
/// continuation"): pierce, fork, chain or stop, in the client's order, with the skill's own and its supports' budgets
/// (Pierce I–III, Chain I–III, Fork, Projectile Acceleration II, the gems' own <c>number_of_chains</c> ...).
/// <para>The client's order (build 26744644): the contact handler <c>0x141b1d280</c> tries the split first
/// (<c>0x141b1b600</c>, <c>+0x4d0</c> = 3), then the pierce predicate (projectile vtable <c>+0x9b0</c> =
/// <c>0x141b1f9e0</c>: pierced so far <c>+0x59c</c> below the count <c>0x141b1b230</c> of
/// <c>projectile_number_of_targets_to_pierce</c>, none with <c>virtual_projectiles_cannot_pierce</c>, all with
/// <c>virtual_always_pierce</c>); a projectile that does not pierce ends at the contact, and its end handler
/// <c>0x141b1c100</c> forks first (<c>0x141b26b10</c>: forks used <c>+0x5ac</c> below vtable <c>+0x938</c> =
/// <c>virtual_number_of_forks_for_projectiles_final</c>, not <c>virtual_projectiles_cannot_fork</c>; the fork
/// <c>0x141b24ac0</c> fires 2 projectiles, 3 on <c>virtual_chance_to_fork_extra_projectile_%</c>, spread over π/2 ×
/// (1 + <c>forking_angle_+%</c> / 100), <c>0x141b1bb70</c>: from the direction − angle / 2 in equal steps), then
/// chains (<c>0x141b26cb0</c>: chains used <c>+0x5a0</c> + <c>+0x5a4</c> below the chain count, not
/// <c>virtual_projectiles_cannot_chain</c>; the target search <c>0x141b25230</c> looks within the chaining distance
/// <c>0x14197d270</c>, base 60 (<c>0x141b253ca</c>) with <c>chaining_range_+%</c>, and picks among the
/// candidates with its own seeded draw), then returns.</para>
/// <para>The pierce count from a chance (<c>base_chance_to_pierce_%</c>: Pierce I's 100, Projectile Acceleration II's
/// 40): every whole 100 % a pierce, the rest a chance of one more, rolled once per projectile. The client compares a
/// count (<c>projectile_number_of_targets_to_pierce</c> plus the projectile's own <c>+0x5da</c>, 0 at its constructor
/// <c>0x141b15ec6</c>); how its stat calculator makes the count from the chance is not traced, so the rule is the wiki's
/// (web:poe2wiki.net/wiki/Pierce: "chance to pierce … above 100% … an additional target").</para>
/// The server's flights (spells: InstanceSessionPoe2.Spells.cs, attacks: .Attacks.cs) ask <see cref="Next"/> at each
/// strike. Off with <c>Game_POE2_PROJECTILE_CONTINUATION=0</c> (the gems' own pierce and chains only, as before).
/// </summary>
public sealed class ProjectileContinuationPoe2
{
    /// <summary>Whether the supports' pierce, fork and chain act on the player's projectiles (env
    /// <c>Game_POE2_PROJECTILE_CONTINUATION</c>, on unless "0").</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PROJECTILE_CONTINUATION") != "0";

    /// <summary>The client's base chaining distance in cells (<c>0x141b253ca</c>: 0x3c passed to <c>0x14197d270</c>; 1.0's
    /// <c>0x141d02baa</c>, <c>0x141c13060</c>). It is no radius to convert: 1.0's test <c>0x141d16260</c> compares the squared
    /// difference of the cells with (distance + the target's targeting size)².</summary>
    public const int BaseChainRangeCells = 60;

    /// <summary>The same for what is no projectile: "Projectiles have a base chaining distance of 6 metres whereas other effects have a chaining
    /// distance of 4 metres" (KeywordPopups Chain), in the measure of the 60 cells.</summary>
    public const int EffectChainRangeCells = 40;

    /// <summary>The client's fork spread in radians before <c>forking_angle_+%</c> (<c>0x141b24af3</c>: 0x3fc90fdb, π/2).</summary>
    public const double BaseForkSpreadRadians = Math.PI / 2;

    /// <summary>The projectiles a fork fires (<c>0x141b24aec</c>: 2).</summary>
    public const int ForkProjectiles = 2;

    /// <summary>1.0's <c>virtual_chance_to_fork_extra_projectile_%</c> (<c>0x141d02362</c>), in percent.</summary>
    public static uint ForkExtraStat => 0x2b2du;

    /// <summary>The number from 0 to 99 that decides the third projectile of an action's forks (1.0's <c>0x141d02382</c>): one draw from
    /// the action's sequence, clone index, caster and repeats left, so all its forks have it or none.</summary>
    public static int ForkRoll(ushort sequence, uint caster) => new Poe2TinyMt(sequence, 0, caster, 0, 0, 0, 0, 0).Range(0, 99);

    /// <summary>Stats keys (Stats row + 1, build 26744644) of the record stats the client's continuation reads:
    /// <c>projectile_number_of_targets_to_pierce</c> (<c>0x141b1b9f0</c>), <c>virtual_always_pierce</c>
    /// (<c>0x141b1fc57</c>), <c>virtual_number_of_forks_for_projectiles_final</c> (<c>0x141b1b73d</c>) and
    /// <c>unscaled_number_of_chains_for_projectiles_from_modifiers</c> (<c>0x141b1b8c2</c>). 1.0's
    /// from the same functions of build 27491293: <c>0x141cf826e</c>, <c>0x141cfce4e</c>, <c>0x141cf7f4d</c>,
    /// <c>0x141cf80dc</c>.</summary>
    public static uint PierceCountStat => 0x16a4u;
    public static uint AlwaysPierceStat => 0x16aau;
    public static uint ForksStat => 0x25ddu;
    public static uint ChainsStat => 0x41bfu;

    public int PiercesLeft { get; private set; }

    /// <summary>This projectile came from a fork, has chained, has pierced a monster: the conditions of the supports'
    /// conditional "more" its later hits meet (Fork's <c>support_fork_forked_projectile_damage_+%_final</c>, Pierce I's
    /// <c>support_pierce_projectile_damage_+%_final_if_pierced_enemy</c>).</summary>
    public bool Forked { get; private set; }
    public bool Chained { get; private set; }
    /// <summary>Innocence's Ambition: once, an ignited target is pierced before the count is asked (<c>0x141cfcb40</c>, flag +0x6ee), and
    /// Sin's Lament: once, it forks from a frozen one before its forks are asked (<c>0x141d04b70</c>, flag +0x6f0; not asking "cannot fork").</summary>
    public bool PierceIgnitedLeft { get; private set; }
    public bool ForkFrozenLeft { get; private set; }
    public bool PiercedAnIgnited { get; private set; }
    public bool ForkedFromAFrozen { get; private set; }

    /// <summary>Among <see cref="HitConditions"/>: what those two gave its later hits, their added damage.</summary>
    public const string PiercedIgnited = "pierced_ignited", ForkedFromFrozen = "forked_from_frozen";
    /// <summary>cannot_chain_to_previous_targets: no chain goes back to one already struck.</summary>
    public bool NoReturn { get; init; }
    /// <summary>The cells a spell's projectile has flown, all its ways together; a fork's go on from its (inferred).</summary>
    public double Flown { get; set; }
    public bool Pierced => PiercedEnemies > 0;
    /// <summary>The enemies it has pierced (Pierce III's less damage is for each).</summary>
    public int PiercedEnemies { get; private set; }

    /// <summary>The <see cref="SupportsPoe2.Conditions"/> the projectile's next hit meets.</summary>
    public IReadOnlySet<string> HitConditions => new HashSet<string>(
        (Forked ? [SupportsPoe2.Conditions.ForkedProjectile] : Array.Empty<string>())
        .Concat(Chained ? [SupportsPoe2.Conditions.ChainedHit] : [])
        .Concat(Pierced ? [SupportsPoe2.Conditions.PiercedEnemy] : [])
        .Concat(PiercedAnIgnited ? [PiercedIgnited] : []).Concat(ForkedFromAFrozen ? [ForkedFromFrozen] : []), StringComparer.Ordinal);
    public bool PiercesAll { get; }
    /// <summary>The skill or a support forbids it.</summary>
    public bool CannotPierce { get; private init; }
    /// <summary>How many projectiles its first strike makes of it (projectile_number_to_split), 0 when it does not split or has.</summary>
    public int SplitsInto { get; private set; }
    /// <summary>"Arrows Pierce all targets after Forking".</summary>
    public bool PiercesAfterFork { get; private init; }
    public const string SplitStat = Poe2PassiveStats.Splits;
    public int ForksLeft { get; private set; }
    public int ChainsLeft { get; private set; }
    /// <summary>The chains it has left for walls alone (Ricochet): at one it turns to a target in its chaining distance, as from a
    /// monster, and stops without one (<c>0x141d04d20</c>, <c>0x141cf9260</c>).</summary>
    public int TerrainChainsLeft { get; private set; }

    /// <summary>It chains at a wall, to a target that was found.</summary>
    public void ChainAtWall() { TerrainChainsLeft--; Chained = true; }

    // projectile_chain_from_terrain_chance_% allows an ordinary chain to start
    // at a wall. It does not grant a separate extra chain (TerrainChainChance).
    internal bool TryChainFromTerrain(int chance, int roll)
    {
        if (ChainsLeft <= 0 || roll >= chance) return false;
        ChainsLeft--;
        Chained = true;
        return true;
    }

    /// <summary>The chaining distance in whole cells; a target is in it up to its targeting size farther.</summary>
    public double ChainRangeCells { get; }
    /// <summary>The projectiles a fork of it makes.</summary>
    public int ForkCount { get; private init; } = ForkProjectiles;
    /// <summary>The fork's total spread in radians.</summary>
    public double ForkSpread { get; }

    /// <summary>It returns where it would end (Breachlord's Amalgam's projectiles_return; <c>0x141d05240</c>, asked last, after its forks
    /// and chains, <c>0x141cf9373</c>, also at a wall and at the end of its range): once, from where it is to where its owner is then
    /// (<c>0x141d054e0</c>), at its own speed, with the hit list's second half, in which the one it turned at already stands
    /// (<c>0x141d05676</c>). What its end sets off comes at the end of the way back.</summary>
    public bool Returns { get; private init; }
    /// <summary>returning_projectiles_always_pierce (<c>0x141cfcd72</c>).</summary>
    public bool ReturnPierces { get; private init; }
    public bool Returning { get; private set; }

    /// <summary>It turns back, at the monster <paramref name="at"/> when it ended on one; false when it does not return.</summary>
    public bool TurnBack(int? at)
    {
        if (!Returns || Returning) return false;
        (Returning, Hits) = (true, Hits.Back);
        if (at is int monster) Hits.Struck.Add(monster);
        return true;
    }

    /// <summary>It flies back, with this list (the attacks: InstanceSessionPoe2.TurnsBack).</summary>
    public void GoBack(VolleyHitsPoe2 hits) => (Returning, Hits) = (true, hits);

    /// <summary>It is its volley's middle projectile, or comes from it.</summary>
    public bool Central { get; set; }

    /// <summary>The action's clone that owns the projectile on the client (<see cref="HitPlacesPoe2"/>); null when it is not known (one a fork made).</summary>
    public byte? Clone { get; set; }

    /// <summary>The hit list of its volley (<see cref="VolleyHitsPoe2"/>): what is in it is not struck again, by none of the volley.</summary>
    public VolleyHitsPoe2 Hits { get; private set; } = new();
    public HashSet<int> Struck => Hits.Struck;

    /// <summary>The cells it has flown through and when (the walls it passed: InstanceSessionPoe2.FlameWallShots.cs).</summary>
    internal List<(double At, (int X, int Y) Cell)> Trail { get; init; } = [];

    /// <summary>The skill has projectiles_can_shotgun: each projectile its own list.</summary>
    public bool CanShotgun { get; private init; }

    /// <summary>It takes that list, whatever the skill says (Spiral Volley: "Each target can only be Hit once").</summary>
    public void Share(VolleyHitsPoe2 hits) => Hits = hits;

    /// <summary>It is one of that volley's projectiles.</summary>
    public ProjectileContinuationPoe2 Join(VolleyHitsPoe2 volley)
    {
        Hits = volley.For(CanShotgun);
        return this;
    }

    ProjectileContinuationPoe2(int pierces, bool all, int forks, int chains, double chainRange, double forkSpread)
    {
        (PiercesLeft, PiercesAll, ForksLeft, ChainsLeft, ChainRangeCells, ForkSpread) = (pierces, all, forks, chains, chainRange, forkSpread);
    }

    /// <summary>"Projectiles have {0}% chance to Fork" (0x1427ca940), the player's.</summary>
    public const string ForkChance = "projectile_chance_to_fork_%";

    /// <summary>
    /// The budgets of one projectile: the skill's own stats (<paramref name="skillStat"/>, <paramref name="skillFlag"/>:
    /// its main stat set) and the supports' (<paramref name="m"/>). <paramref name="roll"/> gives 0–99 for the fractional
    /// pierce chance. Without <see cref="Enabled"/> only the skill's own pierce flag, pierce count and chains count.
    /// </summary>
    public static ProjectileContinuationPoe2 Of(SkillModifiers? m, Func<string, int> skillStat, Func<string, bool> skillFlag, Func<int> roll,
        Func<int>? terrainRoll = null, Func<int>? gamble = null, int chainRange = BaseChainRangeCells,
        Func<int>? forkRoll = null, bool pierceAfterFork = false, int splits = 0)
    {
        m ??= new SkillModifiers();
        bool on = Enabled;
        bool cannotPierce = skillFlag("cannot_pierce") || skillFlag("projectiles_cannot_pierce") || (on && m.CannotPierce);
        bool all = !cannotPierce && (skillFlag("always_pierce") || (on && m.AlwaysPierce));
        int pierces = 0;
        if (!cannotPierce)
        {
            int chance = skillStat("base_chance_to_pierce_%") + (on ? m.PierceChance : 0);
            pierces = skillStat("projectile_base_number_of_targets_to_pierce") + (on ? m.PierceCount : 0) + chance / 100;
            if (chance % 100 > 0 && roll() < chance % 100) pierces++;
        }
        bool cannotFork = skillFlag("projectiles_cannot_fork") || (on && m.CannotFork);
        int forks = cannotFork || !on ? 0
            : (skillFlag("projectiles_fork") || m.Fork || skillStat(ForkChance) is > 0 and var fork && roll() < fork ? 1 : 0) + skillStat("number_of_additional_forks_base") + m.AdditionalForks;
        // 1.0 names it base_projectiles_cannot_chain (virtual_projectiles_cannot_chain 0x1427902b0 reads it); the other is the older name.
        bool cannotChain = skillFlag("base_projectiles_cannot_chain") || skillFlag("projectiles_cannot_chain") || (on && m.CannotChain);
        int chains = cannotChain ? 0 : skillStat("number_of_chains") + (on ? m.Chains : 0);
        if (on) chains += MoreChains(m, chains);
        // Gambleshot (0x141cf37d8): one draw from 0 to 299 for the use: from 200 it forks, from 100 one more chain, else one more pierce.
        if (on && m.Stat("projectile_randomly_fork_chain_or_pierce") != 0 && gamble is not null)
            switch (gamble())
            {
                case >= 200: if (!cannotFork) forks = Math.Max(forks, 1); break;
                case >= 100: if (!cannotChain) chains++; break;
                default: if (!cannotPierce) pierces++; break;
            }
        double range = Math.Max(1, chainRange * (100 + skillStat("chaining_range_+%") + m.ChainRangeIncrease) / 100);
        double spread = BaseForkSpreadRadians * Math.Max(0, 1 + (skillStat("forking_angle_+%") + m.ForkAngleIncrease) / 100.0);
        int third = on ? skillStat("chance_to_fork_extra_projectile_%") + m.ForkExtraChance : 0;
        return new(Math.Max(0, pierces), all, Math.Max(0, forks), Math.Max(0, chains), range, spread)
        {
            CannotPierce = cannotPierce, CanShotgun = skillFlag(VolleyHitsPoe2.ShotgunFlag), NoReturn = skillFlag("cannot_chain_to_previous_targets"),
            Returns = on && m.Stat("projectiles_return") != 0 && !skillFlag("projectiles_cannot_return"), ReturnPierces = !cannotPierce && m.Stat("returning_projectiles_always_pierce") != 0,
            PierceIgnitedLeft = on && !cannotPierce && m.Stat("flamepierce_pierce_one_ignited_enemy") != 0, ForkFrozenLeft = on && m.Stat("freezefork_fork_once_on_hitting_frozen_enemy") != 0,
            TerrainChainsLeft = on && !cannotChain && m.Stat(TerrainChainChance) is > 0 and var wall && (terrainRoll?.Invoke() ?? 100) <= wall ? 1 : 0,
            ForkCount = ForkProjectiles + (third > 0 && forks > 0 && (forkRoll ?? roll)() < third ? 1 : 0),
            SplitsInto = !on || skillFlag("projectiles_cannot_split") ? 0 : Math.Max(0, m.Stat(SplitStat) + splits), PiercesAfterFork = pierceAfterFork,
        };
    }

    /// <summary>What Dominus' Grasp adds to a number of chains ("Supported Skills Chain {0}% more times").</summary>
    public static int MoreChains(SkillModifiers m, int chains) => chains <= 0 ? 0 : chains * m.Stat("support_dominus_grasp_chain_count_+%_final") / 100;

    /// <summary>How often a skill's beams chain: their own number and the supports', and what is more of that.</summary>
    public static int BeamChains(SkillModifiers m, int own) => own + m.Chains + MoreChains(m, own + m.Chains);

    public const string TerrainChainChance = "projectile_chance_to_chain_1_extra_time_from_terrain_%";

    /// <summary>A budget of plain numbers (tests, the attacks' older hit values).</summary>
    public static ProjectileContinuationPoe2 Fixed(int pierces = 0, int forks = 0, int chains = 0, bool piercesAll = false,
        double chainRangeCells = 0, double forkSpread = BaseForkSpreadRadians) =>
        new(pierces, piercesAll, forks, chains, chainRangeCells > 0 ? chainRangeCells : BaseChainRangeCells, forkSpread);

    public enum Step { Stop, Pierce, Fork, Chain, Split }

    /// <summary>What the projectile does after striking a monster, spending that budget: pierce, else fork (when
    /// <paramref name="forkable"/>: it struck a target), else chain (when <paramref name="hasChainTarget"/>), else stop.</summary>
    /// <param name="chainFree">A chain from here takes none of those it has.</param>
    public Step Next(bool hasChainTarget, bool forkable = true, bool chainFree = false, bool ignited = false, bool frozen = false)
    {
        if (forkable && SplitsInto > 0) return Step.Split;   // the client tries it first (0x141cf8fad)
        if (ignited && PierceIgnitedLeft) { (PierceIgnitedLeft, PiercedAnIgnited) = (false, true); PiercedEnemies++; return Step.Pierce; }
        if (PiercesAll || Returning && ReturnPierces) { PiercedEnemies++; return Step.Pierce; }
        if (PiercesLeft > 0) { PiercesLeft--; PiercedEnemies++; return Step.Pierce; }
        if (forkable && frozen && ForkFrozenLeft) { (ForkFrozenLeft, ForkedFromAFrozen) = (false, true); return Step.Fork; }
        if (forkable && ForksLeft > 0) { ForksLeft--; return Step.Fork; }
        if (chainFree && hasChainTarget) { Chained = true; ChainsMade++; return Step.Chain; }
        if (ChainsLeft > 0 && (hasChainTarget || AnyWay)) { ChainsLeft--; Chained = true; ChainsMade++; return Step.Chain; }
        return Step.Stop;
    }

    /// <summary>It pierces what it struck without spending anything ("Projectiles Pierce all Ignited enemies").</summary>
    public Step PierceFreely() { PiercedEnemies++; return Step.Pierce; }
    /// <summary>One chain more, for a hit it always chains from (0x141d03c8c).</summary>
    public void ChainAlways() => ChainsLeft++;

    /// <summary>Cobra Lash (<c>0x141d09284</c>): the chains it gets, once, at the first target it finds poisoned.</summary>
    public const string PoisonedChainsStat = "number_of_additional_chains_to_add_after_hitting_the_first_poisoned_target";
    /// <summary>With no target to chain to it chains all the same, up to a quarter turn off its way (<c>0x141d143d0</c>).</summary>
    public const string AnyWayFlag = "projectiles_can_chain_off_to_a_random_direction";
    public int PoisonedChains { get; set; }
    public bool AnyWay { get; set; }
    /// <summary>The chains it has made (the client's +0x69c), a word of that turn's seed.</summary>
    public int ChainsMade { get; private set; }
    /// <summary>The poisons it took up at that target and gives to each it hits after.</summary>
    internal List<InstanceSessionPoe2.CarriedPoison> Carried { get; private set; } = [];

    /// <summary>It struck its first poisoned target; false when it gains nothing there.</summary>
    internal bool MeetPoisoned(IEnumerable<InstanceSessionPoe2.CarriedPoison> poisons)
    {
        if (PoisonedChains <= 0) return false;
        (ChainsLeft, PoisonedChains, Carried) = (ChainsLeft + PoisonedChains, 0, [.. poisons]);
        return true;
    }

    /// <summary>The turn of a chain to nowhere, in radians: uniform from -90 to +90 degrees, the seed the use's sequence, the projectile's
    /// clone index, its owner, no repeats, no hits and the chains it has made.</summary>
    public double RandomTurn(ushort sequence, byte clone, uint owner) =>
        new Poe2TinyMt(sequence, clone, owner, 0, 0, (uint)Math.Max(0, ChainsMade - 1), 0, 0).Uniform(-MathF.PI / 2, MathF.PI / 2);

    /// <summary>A copy for one of the projectiles a fork makes: the forks and chains left, no pierces (the client's fork
    /// children are new projectiles with the parent's counters, <c>0x141b1bb70</c>), and the hit list.</summary>
    public ProjectileContinuationPoe2 Child() =>
        new(0, PiercesAll || PiercesAfterFork && !CannotPierce, ForksLeft, ChainsLeft, ChainRangeCells, ForkSpread) { PoisonedChains = PoisonedChains, AnyWay = AnyWay, ChainsMade = ChainsMade, Carried = Carried, Returns = Returns, ReturnPierces = ReturnPierces, PierceIgnitedLeft = PierceIgnitedLeft, ForkFrozenLeft = ForkFrozenLeft, PiercedAnIgnited = PiercedAnIgnited, ForkedFromAFrozen = ForkedFromAFrozen, Forked = true, Chained = Chained, CannotPierce = CannotPierce, ForkCount = ForkCount, PiercesAfterFork = PiercesAfterFork, Trail = [.. Trail], TerrainChainsLeft = TerrainChainsLeft, NoReturn = NoReturn, Flown = Flown, CanShotgun = CanShotgun, Hits = Hits.Onward(CanShotgun) };

    /// <summary>Whether it has split to more targets (Mana Tempest), which it does once; a copy does not.</summary>
    public bool Split { get; set; }

    /// <summary>A copy for one of a split's targets (a clone with the same counters, <c>0x141cd66b3</c>), with the parent's hit list (<c>0x141d02931</c>): it passes the monster struck.</summary>
    public ProjectileContinuationPoe2 SplitCopy(int struck)
    {
        var hits = Hits.Onward(CanShotgun);
        hits.Struck.Add(struck);
        return new(PiercesLeft, PiercesAll, ForksLeft, ChainsLeft, ChainRangeCells, ForkSpread)
            { PoisonedChains = PoisonedChains, AnyWay = AnyWay, ChainsMade = ChainsMade, Carried = Carried, Returns = Returns, ReturnPierces = ReturnPierces, PierceIgnitedLeft = PierceIgnitedLeft, ForkFrozenLeft = ForkFrozenLeft, PiercedAnIgnited = PiercedAnIgnited, ForkedFromAFrozen = ForkedFromAFrozen, Forked = Forked, Chained = Chained, Split = true, SplitsInto = SplitsInto, PiercesAfterFork = PiercesAfterFork, CannotPierce = CannotPierce, ForkCount = ForkCount, Trail = [.. Trail], TerrainChainsLeft = TerrainChainsLeft, NoReturn = NoReturn, Flown = Flown, CanShotgun = CanShotgun, Hits = hits };
    }

    /// <summary>A copy for one of the projectiles a split makes: new ones with the budgets as they were, that do not split again.</summary>
    public ProjectileContinuationPoe2 SplitChild() =>
        new(PiercesLeft, PiercesAll, ForksLeft, ChainsLeft, ChainRangeCells, ForkSpread)
            { PoisonedChains = PoisonedChains, AnyWay = AnyWay, ChainsMade = ChainsMade, Carried = Carried, Returns = Returns, ReturnPierces = ReturnPierces, PierceIgnitedLeft = PierceIgnitedLeft, ForkFrozenLeft = ForkFrozenLeft, PiercedAnIgnited = PiercedAnIgnited, ForkedFromAFrozen = ForkedFromAFrozen, Forked = Forked, Chained = Chained, Split = Split, PiercesAfterFork = PiercesAfterFork, CannotPierce = CannotPierce, ForkCount = ForkCount, Trail = [.. Trail], CanShotgun = CanShotgun, Hits = Hits.Onward(CanShotgun) };

    /// <summary>The directions of a fork's projectiles from the direction <paramref name="dir"/>: <paramref name="count"/>
    /// over the spread, from −spread / 2 in equal steps (<c>0x141b1bb70</c>).</summary>
    public static (double X, double Y)[] ForkDirections((double X, double Y) dir, double spread, int count = ForkProjectiles)
    {
        double a = Math.Atan2(dir.Y, dir.X);
        var list = new (double, double)[count];
        for (int k = 0; k < count; k++)
        {
            double t = count == 1 ? a : a - spread / 2 + spread * k / (count - 1);
            list[k] = (Math.Cos(t), Math.Sin(t));
        }
        return list;
    }

    /// <summary>The record stats the client's continuation reads for a skill with these budgets (when not 0), so the
    /// client's own projectiles pierce, fork and chain as the server's: the pierce count, always-pierce, the forks and
    /// the chains from modifiers. Empty when off.</summary>
    public static IReadOnlyList<(uint Key, int Value)> RecordStats(SkillModifiers m, Func<string, int> skillStat, Func<string, bool> skillFlag)
    {
        if (!Enabled) return [];
        var b = Of(m, skillStat, skillFlag, () => 100);   // the record carries the whole pierces only
        var list = new List<(uint, int)>();
        if (b.PiercesLeft > 0) list.Add((PierceCountStat, b.PiercesLeft));
        if (b.PiercesAll) list.Add((AlwaysPierceStat, 1));
        if (b.ForksLeft > 0) list.Add((ForksStat, b.ForksLeft));
        if (b.ForksLeft > 0 && skillStat("chance_to_fork_extra_projectile_%") + m.ForkExtraChance is > 0 and var third) list.Add((ForkExtraStat, third));
        if (!m.CannotChain && m.Chains + MoreChains(m, skillStat("number_of_chains") + m.Chains) is > 0 and var chains) list.Add((ChainsStat, chains));
        if (b.Returns) list.AddRange(b.ReturnPierces ? [(0x45du, 1), (0x24ddu, 1)] : [(0x45du, 1)]);   // 0x141d05300, 0x141cfcd72
        return list;
    }
}
