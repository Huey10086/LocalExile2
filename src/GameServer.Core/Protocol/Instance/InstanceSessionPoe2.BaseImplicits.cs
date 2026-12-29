using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the implicits of base types do that no other mod does (Agents/docs/poe2-gear-stats.md lists what measures each). Where the client
/// works a value out its function is named; the amounts of the others are their text's and KeywordPopups'.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- What the player deals ---------------------------------------------------------------------------------------

    // "Physical Damage with Hits is Lucky": rolled twice, the better counts (KeywordPopups Lucky; 0x14276d6a3).
    private bool PhysicalIsLucky => _hitBy is null && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "physical_damage_is_lucky") != 0;

    // "Aimed Shot causes Projectiles to start with 0% increased Critical Hit Chance against targets in the first 3.5 metres of their
    // movement, scaling up with distance travelled to reach 100% after 7 metres" (KeywordPopups AimedShot).
    private int AimedShot() => Poe2PassiveStats.Enabled && _hitBy is null && _hitFlown is double flown
        && S(PassiveStatBag(), "critical_strike_chance_+%_from_far_combat_distance") is > 0 and var most
            ? (int)(most * Math.Clamp((flown / AreaCells(10) - 3.5) / 3.5, 0, 1)) : 0;

    // "{0}% Surpassing chance for Empowered Slams to cause an Aftershock": in the one chance (0x142800c10).
    private int EmpoweredAftershock(AttackUse use) =>
        use.Empowered && Poe2PassiveStats.Enabled || EmpoweredHit(use.SkillId) ? S(PassiveStatBag(), "empowered_slam_aftershock_chance_%") : 0;

    /// <summary>How long jagged ground lasts that no support made (KeywordPopups JaggedGround).</summary>
    public const double JaggedGroundSeconds = 4;

    private int WeaponCorrupts => HitStats && Poe2PassiveStats.Enabled ? StrikingHandLocal("local_inflict_%_of_physical_damage_as_corrupted_blood_on_hit") : 0;

    // After a hit of the player's weapon.
    private IEnumerable<byte[]> ImplicitAfterHit(int i, AttackUse use, uint skillId, double now, double physical = 0)
    {
        if (!HitStats || !Poe2PassiveStats.Enabled) yield break;
        if (use.Boost == StrikeBoost.Holyflame)
        {
            // "Create Consecrated Ground in a radius of 2.5 metres around targets, lasting 4 seconds"; "cause targets Ignited by them to take
            // 20% increased damage": while the ignite burns that is there after the hit.
            var at = MonsterCell(i, now);
            foreach (var m in AddGround(new("Consecration", 0, (at.X, at.Y), AreaCells(25), 4, Hostile: false, Key: "holyflame"), now)) yield return m;
            if (_spellDots.Where(d => d.Monster == i && d.Key == "ignite" && d.Until > now).Select(d => (double?)d.Until).Max() is { } burns) _holyflameUntil[i] = burns;
        }
        if (_monsterLife[i] <= 0) yield break;
        // "Inflicts Corrupted Blood equal to {0}% of Physical Hit Damage".
        if (WeaponCorrupts is > 0 and var blood) InflictCorruptedBlood(i, physical * blood / 100);
        // "Attacks with this Weapon have {0}% chance to inflict Exposure".
        if (Chance(MainHandLocal("local_inflict_exposure_on_hit_%_chance"))) foreach (var m in ExposeMonster(i, ExposureSeconds, now)) yield return m;
        // "Snares targets Hit": maimed for four seconds, and snared for as long.
        if (StrikingHandLocal("local_apply_snare_on_hit") != 0)
        {
            foreach (var m in MaimMonster(use, i, MaimSeconds, now)) yield return m;
            _snaredUntil[i] = _maimedUntil[i];
            foreach (var m in ApplyBuff(MonsterId(i), "snare", _snaredUntil[i] - now, now, skillId)) yield return m;
        }
        // "Hits have {0}% chance to refresh Bleeding Duration": the whole of the duration it came with.
        if (_spellDots.Any(d => d.Monster == i && d.Key == "bleeding" && d.Until > now) && Chance(StrikingHandLocal("local_refresh_bleeding_duration_on_hit_%_chance")))
        {
            double ends = now;
            foreach (var dot in _spellDots.Where(d => d.Monster == i && d.Key == "bleeding" && d.Until > now)) ends = Math.Max(ends, dot.Until = Math.Max(dot.Until, now + dot.Seconds));
            foreach (var m in ShowBuff(MonsterId(i), "bleeding", ends - now, now)) yield return m;
        }
    }

    // ---- What the player takes ---------------------------------------------------------------------------------------

    // "Generate {0} Glory when Hit by an Enemy", "Intimidate enemies when they Hit you" for the stat's seconds.
    private IEnumerable<byte[]> HitByMonster(int monster, double now)
    {
        if (!Poe2PassiveStats.Enabled) return [];
        var s = PlayerStatBag();
        GainFlatGlory(s, S(s, "gain_X_glory_when_hit_by_an_enemy"), now);
        return [.. GlareWhenHit(monster, now), .. (MonsterAlive(monster) && S(s, "intimidate_enemies_for_X_seconds_when_they_hit_you") is > 0 and var seconds ? IntimidateMonster(monster, seconds, now) : [])];
    }

    // ---- What skills make --------------------------------------------------------------------------------------------

    private double _nextVerisium = double.NaN;

    // ---- Boosted strikes ---------------------------------------------------------------------------------------------

    internal enum StrikeBoost { None, Vampiric, Holyflame, Ancestral, Lunaris }

    /// <summary>What targets ignited by a Holyflame Boosted strike take more (KeywordPopups HolyflameBoost).</summary>
    public const int HolyflameTakenPercent = 20;

    /// <summary>"Snared is a Debuff which causes targets to take 20% increased Melee Damage" (KeywordPopups Snare).</summary>
    public const int SnaredMeleeTaken = 20;

    private readonly Dictionary<int, double> _holyflameUntil = [], _snaredUntil = [];
    private double _nextStrikeBoost;
    private StrikeBoost _strikeBoost;   // of the hit that lands now

    private int HolyflameTaken(int i, double now) => _holyflameUntil.TryGetValue(i, out double until) && now < until
        && _spellDots.Any(d => d.Monster == i && d.Key == "ignite" && d.Until > now) ? HolyflameTakenPercent : 0;

    // "Your Strikes are Vampirically (Holyflame) Boosted once every {0} seconds": a Strike used takes it.
    private StrikeBoost TakeStrikeBoost(Poe2Gems.Gem gem, double now)
    {
        if (!Poe2PassiveStats.Enabled || !gem.Effect.Is("Strike") || now < _nextStrikeBoost) return StrikeBoost.None;
        int vampiric = MainHandLocal("local_weapon_implicit_strikes_are_vampirically_boosted_once_every_x_ms"),
            holy = MainHandLocal("local_weapon_implicit_strikes_are_holyflame_boosted_once_every_x_ms"),
            ancestral = MainHandLocal("local_weapon_implicit_strikes_are_ancestral_boosted_once_every_x_ms");
        var (every, boost) = vampiric > 0 ? (vampiric, StrikeBoost.Vampiric) : holy > 0 ? (holy, StrikeBoost.Holyflame) : (ancestral, StrikeBoost.Ancestral);
        if (every <= 0) return StrikeBoost.None;
        _nextStrikeBoost = now + every / 1000.0;
        return boost;
    }

    private readonly Dictionary<uint, double> _nextAncestralCall = [];   // by the skill

    // Ancestral Call: "Supported Skills are Ancestrally Boosted once every {0} seconds", counted for each skill from the boosted use (inferred).
    private bool TakeAncestralCall(uint skillId, SkillModifiers modifiers, double now)
    {
        if (modifiers.Stat("support_ancestral_call_strike_is_ancestral_boosted") == 0 || now < _nextAncestralCall.GetValueOrDefault(skillId, double.NegativeInfinity)) return false;
        _nextAncestralCall[skillId] = now + modifiers.Stat("ancestral_call_spirit_strike_interval_ms") / 1000.0;
        return true;
    }

    /// <summary>"Ancestrally Boosted Strikes summon two ancestral spirits that Echo the Strike" (KeywordPopups AncestralBoost); "The Echo
    /// deals 50% less damage, but is otherwise identical ... and is part of the same Skill use" (Echo).</summary>
    public const int AncestralSpirits = 2;
    public const double EchoedShare = 0.5;

    // The skill type no ancestral spirit echoes. Of the client's data Ancestral Call alone names it (as excluded); that no other boost brings spirits either is its name's.
    private const string NoSpirits = "CannotSpiritStrike";

    /// <summary>How far from the strike the spirits look for targets (cells, 0x142314500), before extra_target_targeting_distance_+%.</summary>
    public const int SpiritSearchCells = 40;

    // Whom the spirits strike (0x142310450): one each, never where the strike's own target stands (DuplicantType AncestralCall, 0x142319620),
    // those in sight of the strike, the nearest to the player first (0x14231a720). A spirit left over stands somewhere without a target
    // (0x142314760): that it hits nothing there is ours, and that it hits its target alone.
    private List<int> SpiritTargets(AttackUse use, int set, (int X, int Y) at, int? target, (int X, int Y) player, double now, int count = AncestralSpirits)
    {
        const string farther = "extra_target_targeting_distance_+%";
        if (use.Has(set, "no_spirit_strikes") || use.Gem.Effect.Is(NoSpirits)) return [];
        int range = SpiritSearchCells * Math.Max(0, 100 + S(PassiveStatBag(), farther) + use.Modifiers.Stat(farther) + (use.Own(set, farther) ?? 0)) / 100;
        (int X, int Y)? taken = target is int own ? MonsterCell(own, now) : null;
        return [.. Enumerable.Range(0, _monsters.Count).Where(i => i != target && MonsterTargetable(i, now) && MonsterCell(i, now) != taken
                && InArea(i, at, range, now) && LineBlockedAt(at, MonsterCell(i, now)) is null)
            .OrderBy(i => Distance(player, MonsterCell(i, now))).Take(count)];
    }

    // "Final Strike targets {0} additional nearby enemies" (final_strike_number_of_spirit_strikes: Tempest Flurry's further quality), one sum with an
    // ancestral boost's two (virtual_number_of_spirit_strikes, 0x1427ef1f0). That these take the whole hit is inferred: only the boost's are named Echoes.
    private static int FinalTargets(AttackUse use, int set) => use.Final ? use.Own(set, "final_strike_number_of_spirit_strikes") ?? 0 : 0;

    // At the strike's own contact.
    private IEnumerable<byte[]> SpiritsEcho(AttackUse use, int set, (int Minimum, int Maximum) damage, int stun, (int X, int Y) at, int? target, (int X, int Y) player, double now)
    {
        int more = FinalTargets(use, set);
        var struck = use.Ancestral || more > 0 ? SpiritTargets(use, set, at, target, player, now, more + (use.Ancestral ? AncestralSpirits : 0)) : [];
        foreach (var (targets, share) in new[] { (struck.Take(more).ToList(), 1.0), (struck.Skip(more).ToList(), EchoedShare),
            (use.Echoes > 0 ? CloneTargets(use.Echoes, target, use.Sequence, player, now) : [], EchoedShare * use.EchoMore) })
        {
            if (targets.Count == 0) continue;
            var echo = Weaker(use, share) with { More = use.More * share, Boost = StrikeBoost.None, Spirits = false, Echoes = 0 };
            int Share(int whole) => (int)Math.Round(whole * share, MidpointRounding.AwayFromZero);
            foreach (int i in targets)
                foreach (var m in HitMonster(i, Share(damage.Minimum), Share(damage.Maximum), stun, player, melee: true, now, echo, set)) yield return m;
        }
    }

    private DamagePoe2 OfBoostedStrike(AttackUse use, DamagePoe2 types)
    {
        // Vampirism has the hit boosted already: a skill is Vampirically Boosted or not, never twice (inferred).
        _strikeBoost = use is { Boost: StrikeBoost.Vampiric, Vampiric: true } ? StrikeBoost.None : use.Boost;
        return _strikeBoost switch
        {
            StrikeBoost.Vampiric => types with { Physical = types.Physical * (1 + VampiricMore / 100.0) },
            // Converted already, before the increases, where the player's stats make the damage (WithPlayerDamage).
            StrikeBoost.Holyflame when use.Typed is null => types with { Physical = 0, Fire = types.Fire + types.Physical },
            StrikeBoost.Lunaris when use.Typed is null => types with { Physical = 0, Cold = types.Cold + types.Physical },
            _ => types,
        };
    }

    // "Buried Blades are Ancestrally Boosted": 30% more damage and 25% increased area (KeywordPopups AncestralBoost).
    private bool BladesBoosted => Poe2PassiveStats.Enabled && S(PassiveStatBag(), "buried_blade_is_ancestrally_boosted") != 0;
    private AttackUse BoostedBlade(AttackUse use) => BladesBoosted ? use with { Boosted = true, AnyBoost = true } : use;

    private AttackUse? AncestralBlade(AttackUse use, Poe2Gems.Gem gem, double now)
    {
        if (!BladesBoosted) return use;
        use = use with { Modifiers = use.Modifiers.Copy() };
        use.Modifiers.AreaIncrease += (int)AncestralBoostArea;
        return Weaker(use, 1 + AncestralBoostDamage) with { More = use.More * (1 + AncestralBoostDamage) };
    }

    // ---- Combo and Impale --------------------------------------------------------------------------------------------

    private int _comboExpended;

    // "Gain 1 Tailwind after expending a total of {0} Combo", the rest kept for the next.
    private IEnumerable<byte[]> TailwindOfCombo(int combo, uint skillId, double now)
    {
        if (combo <= 0 || !Poe2PassiveStats.Enabled) return [];
        // "Recover {0}% of Maximum Life (Mana) when you expend at least 10 Combo", in one use.
        var recovered = new List<byte[]>();
        if (combo >= 10)
        {
            var stats = CombatStatsLocked(now);
            if (S(stats, "recover_%_maximum_life_when_spending_at_least_10_combo") is > 0 and var life && Poe2PassiveStats.LifeRecoveryAllowed(stats))
                recovered.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * life / 100));
            if (S(stats, "recover_%_maximum_mana_when_spending_at_least_10_combo") is > 0 and var mana)
                recovered.AddRange(RecoverPlayer(InstanceCombatPoe2.ManaPool, _maximumMana * mana / 100));
        }
        if (S(PassiveStatBag(), "gain_tailwind_per_x_combo_lost_using_skills_with_global_persistent_remainder") is not (> 0 and var each)) return recovered;
        _comboExpended += combo;
        int gain = _comboExpended / each;
        _comboExpended %= each;
        if (gain <= 0 || _tailwind >= MaximumTailwind) return recovered;
        _tailwind = Math.Min(MaximumTailwind, _tailwind + gain);
        return [.. recovered, .. ApplyBuff(PlayerId, TailwindBuff, double.PositiveInfinity, now, skillId, stacks: _tailwind), .. BuiltUpChanged(now)];
    }
}
