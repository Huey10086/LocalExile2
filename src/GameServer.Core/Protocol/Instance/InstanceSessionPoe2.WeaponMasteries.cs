using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// General stats that the Master at Arms' Weapon Masteries and warband nodes and the Assassin's poison bring (passive_skill
/// stat texts, build 27491293), each read from the player's stats, so that an item or a gem that has it works too:
/// <list type="bullet">
/// <item>Bait and Switch: deflection without a chance after four seconds without a hit (the client's 0x142757520, which asks
/// number_of_times_have_been_hit_recently where the text says "haven't Deflected Recently"), and its Frenzy Charge.</item>
/// <item>Restraint: a share of the life lost to hits for each Rage over 4 seconds.</item>
/// <item>From the Ashes: ignites spread to enemies that stay within 1.5 metres for half a second.</item>
/// <item>Lethal Venom: a poison that ran out comes back as Necrotic Poison.</item>
/// <item>Conviction: Lucky physical damage, and Blood Loss leeched on a Killing Blow.</item>
/// <item>Determination: enemies in the Presence Intimidated on a kill.</item>
/// <item>Ruin: Strikes splash.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Deflection ----

    private double _frenzyChargeGainedAt = double.NegativeInfinity;

    private bool AlwaysDeflects(double now) => _stealthUntil is not null && BagStat("deflect_all_hits_while_in_stealth") != 0 ||
        BagStat("always_deflect_if_you_havent_been_hit_recently") != 0 && _hitsTaken.Within(RecentlySeconds, now) == 0 ||
        BagStat("always_deflect_if_you_have_endurance_charges") != 0 && _charges.Count(ChargeTypePoe2.Endurance, now) > 0;

    // A hit was deflected. The charge goes out with the frame's timed messages: the hit's damage is still being worked out.
    private void OnDeflected(double now)
    {
        if (BagStat("gain_a_frenzy_charge_when_you_deflect_if_you_havent_gained_a_frenzy_charge_recently") == 0
            || now - _frenzyChargeGainedAt < RecentlySeconds) return;
        var gained = GainChargesNow(ChargeTypePoe2.Frenzy, 1, now).ToList();
        if (gained.Count > 0) Schedule(now, _ => gained);
    }

    // ---- Life loss ----

    /// <summary>"Prevent {0}% of Life Loss from Hits per Rage, up to a maximum of 50%, then lose that much Life over 4 seconds".</summary>
    public const int MostLifeLossSpreadByRage = 50;

    // The percent of a hit's life loss that is lost over 4 seconds instead.
    private double LifeLossSpread() => BagStat("lose_%_of_life_loss_over_4_seconds_instead")
        + Math.Min(MostLifeLossSpreadByRage, BagStat("lose_permilliage_of_life_per_rage_over_4_seconds_instead") * _rage / 10.0);

    // ---- Lucky damage ----

    // Where a roll stands in its range when it is rolled a second time and the better one counts (KeywordPopups Lucky).
    // "Rolls only the minimum or maximum Damage value for Physical Damage": the weapon's; either as often as the other (inferred).
    private double PhysicalLuck(double at)
    {
        bool ends = StrikingHandLocal(RollsEnds) != 0;
        double Again() => ends ? _random.Next(2) : _random.NextDouble();
        double first = ends ? Again() : at;
        return PhysicalIsLucky ? Math.Max(first, Again()) : first;
    }

    private const string RollsEnds = "local_physical_damage_roll_always_min_or_max";

    // The hit's types with the physical part where its luck puts it in its own range; the other types stay where they rolled.
    private DamagePoe2 LuckyPhysical(AttackUse? use, int set, int minimum, int maximum, DamagePoe2 types, double at)
    {
        if (types.Physical <= 0 || PhysicalLuck(at) is var better && better == at) return types;
        var (low, high) = use is null ? (minimum, maximum)
            : use.TypedOf(set) is { } typed ? (typed.Minimum.Physical, typed.Maximum.Physical) : (use.Hand.Low.Physical, (double)use.Hand.High.Physical);
        double rolled = low + (Math.Max(low, high) - low) * at, lucky = low + (Math.Max(low, high) - low) * better;
        return rolled <= 0 ? types : types with { Physical = types.Physical * lucky / rolled };
    }

    // A spell's or another skill's roll of one type.
    private int RollDamage(Poe2DamageType type, int minimum, int maximum)
    {
        int rolled = _random.Next(minimum, Math.Max(minimum, maximum) + 1);
        return type == Poe2DamageType.Physical && PhysicalIsLucky
            ? Math.Max(rolled, _random.Next(minimum, Math.Max(minimum, maximum) + 1)) : rolled;
    }

    // ---- Ignites spread ----

    /// <summary>"spread to other Enemies that stay within 1.5 metres for 0.5 seconds".</summary>
    public const double IgniteSpreadSeconds = 0.5;
    private const int IgniteSpreadUnits = 15;

    // Since when a monster has been near a burning one.
    private readonly Dictionary<(int From, int To), double> _nearIgnited = [];

    private IEnumerable<byte[]> SpreadIgnites(double now)
    {
        if (BagStat("ignite_proliferation_radius_15") == 0) { _nearIgnited.Clear(); return []; }
        var sent = new List<byte[]>();
        var near = new HashSet<(int, int)>();
        foreach (var d in _spellDots.Where(d => d.Key is "ignite" or ChaosIgnite && d.Until > now && MonsterAlive(d.Monster)).ToList())
        {
            var at = MonsterCell(d.Monster, now);
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (i == d.Monster || !MonsterAlive(i) || d.Had.Contains(i) || !InArea(i, at, AreaCells(IgniteSpreadUnits), now)) continue;
                near.Add((d.Monster, i));
                if (!_nearIgnited.TryGetValue((d.Monster, i), out double since)) { _nearIgnited[(d.Monster, i)] = now; continue; }
                if (now - since < IgniteSpreadSeconds - 1e-6) continue;
                sent.AddRange(PassIgnite(d, i, now));
            }
        }
        foreach (var gone in _nearIgnited.Keys.Where(k => !near.Contains(k)).ToList()) _nearIgnited.Remove(gone);
        return sent;
    }

    // One ignite to one other monster: "a new, matching ailment ... from the same source ... never back to the same target twice". New, so with
    // the whole duration (inferred), and one that burns stronger already keeps its own.
    private IEnumerable<byte[]> PassIgnite(SpellDot d, int i, double now)
    {
        if (i == d.Monster || d.Had.Contains(i)
            || _spellDots.Any(o => o.Monster == i && o.Key == d.Key && o.Until > now && o.PerSecond >= d.Inflicted && o.Had.Contains(d.Monster))) return [];
        Provoke(i);
        var sent = SpellAddDot(i, d.Key, d.Inflicted, now + d.Seconds, now, "ignited").ToList();
        if (_addedDot is { } spread) (spread.Seconds, spread.Had) = (d.Seconds, [.. d.Had, d.Monster]);
        d.Had.Add(i);
        return sent;
    }

    // ---- Poison ----

    /// <summary>"re-inflicted as Necrotic Poison after expiring, with an unscalable duration of 16 seconds".</summary>
    public const double NecroticPoisonSeconds = 16;

    // Necrotic Poison stands beside the others and does not count towards their number (KeywordPopups NecroticPoison).
    private const string NecroticPoison = "plague";
    private const int MostNecroticPoisons = 1000;

    private static bool PlainPoison(SpellDot d) => d.Key.StartsWith("poison:", StringComparison.Ordinal);

    private bool PoisonBarred(int i, double now) => _hitBy is null && BagStat("cannot_poison_enemies_poisoned_by_non_necrotic_poison") != 0
        && _spellDots.Any(d => d.Monster == i && PlainPoison(d) && d.Until > now);

    // A poison ran its time on a monster that lives.
    private IEnumerable<byte[]> PoisonExpired(SpellDot d, double now) =>
        PlainPoison(d) && Rolled(BagStat("non_necrotic_poison_%_chance_to_reapply_on_expiry") / 100.0)
            ? AddPoison(d.Monster, NecroticPoison, d.Inflicted, NecroticPoisonSeconds, MostNecroticPoisons, null, now) : [];

    // ---- Kills ----

    /// <summary>KeywordPopups Intimidate: "has a default duration of 4 seconds".</summary>
    public const double IntimidateDefaultSeconds = 4;

    // A Killing Blow of the player's own (a hit; damage over time deals none), before the monster's Blood Loss is forgotten.
    private IEnumerable<byte[]> OnKillingBlow(int i, double now)
    {
        if (BagStat("leech_%_blood_loss_of_target_on_kill") is > 0 and var share && _bloodLoss.GetValueOrDefault(i) is > 0 and var blood
            && BagStat("base_cannot_leech") == 0 && BagStat("base_cannot_leech_life") == 0)
            foreach (var m in Leech(InstanceCombatPoe2.LifePool, blood * share / 100)) yield return m;
        if (Roll(BagStat("chance_to_intimidate_enemies_in_presence_on_killing_blow_%")))
            foreach (int near in EnemiesInPresence(now).ToList())
                foreach (var m in IntimidateMonster(near, IntimidateDefaultSeconds, now)) yield return m;
    }

    // ---- Blood Loss ----

    private const string ArenaEffect = "WeaponmasterBloodLossReservationPlayer", HitBloodLoss = "%_of_physical_hit_damage_you_deal_causes_additional_blood_loss",
        ConsumedBloodLeech = "leech_life_equal_to_%_blood_loss_consumed", KilledBloodLeech = "leech_%_blood_loss_of_target_on_kill";

    // Blood of the Arena (Pit Fighter): what the skill grants are the player's own stats while it is on.
    private IEnumerable<byte[]> BloodOfTheArenaTick(double now) => StatsWhileOn(ArenaEffect) is { } stats
        ? GiveSpiritStats(ArenaEffect, now, (HitBloodLoss, Poe2Build.Stat(0x64d2), stats.GetValueOrDefault("skill_grants_" + HitBloodLoss)),
            (ConsumedBloodLeech, Poe2Build.Stat(0x7314), stats.GetValueOrDefault("skill_grants_" + ConsumedBloodLeech)), (KilledBloodLeech, Poe2Build.Stat(0x7315), stats.GetValueOrDefault("skill_grants_" + KilledBloodLeech)))
        : GiveSpiritStats(ArenaEffect, now);

    /// <summary>A skill of the player's consumes so much (percent) of a target's Blood Loss: what it took, with "Leech Life equal to {0}% of
    /// Blood Loss consumed". Blood Hunt and Rending Dash are the skills that do.</summary>
    internal double ConsumeBloodLoss(int i, double percent)
    {
        double taken = _bloodLoss.GetValueOrDefault(i) * Math.Clamp(percent, 0, 100) / 100;
        if (taken <= 0) return 0;
        _bloodLoss[i] -= taken;
        if (BagStat(ConsumedBloodLeech) is > 0 and var share && BagStat("base_cannot_leech") == 0 && BagStat("base_cannot_leech_life") == 0)
            _stormMessages.AddRange(Leech(InstanceCombatPoe2.LifePool, taken * share / 100));
        return taken;
    }

    // ---- Vampiric Boost ----

    /// <summary>KeywordPopups VampiricBoost: "30% more Physical damage and Leech 30% of Physical damage as Life".</summary>
    public const int VampiricBoostPercent = 30;

    private double _vampiricStrikeReady = double.NegativeInfinity;
    private int _vampiricLeech;   // of the hit whose leech is worked out, permyriad of its physical damage

    // Determination, "Your Strikes are Vampirically Boosted once every {0} seconds". The use that has it starts the time, as the
    // Ancestral Boost's does.
    private bool TakeVampiricBoost(Poe2Gems.Gem gem, double now)
    {
        int every = BagStat("ascendancy_master_at_arms_strikes_are_vampirically_boosted_once_every_x_ms");
        // The coin's "once every 6 seconds"; with both, the shorter time (inferred).
        if (BagStat("assassin_coin_mod_strikes_are_vampirically_boosted_once_every_6_sec") != 0) every = every > 0 ? Math.Min(every, 6000) : 6000;
        bool flask = TakeFlaskBoost(gem, now);
        if (!gem.Is("Strike") || every <= 0 || now < _vampiricStrikeReady) return flask;
        _vampiricStrikeReady = now + every / 1000.0;
        return true;
    }

    // Whether that boost is what boosts the hit: Vampirism or the weapon's own may have boosted it already, and a skill is Vampirically
    // Boosted or not, never twice (inferred).
    // "Your Sand Disks are Vampirically Boosted" (Blood's sword suffix) boosts them alike. The Blood Pool that they leave then is not laid:
    // no table gives its size.
    private bool BoostedByNode(AttackUse use, int set) => use is { Vampiric: false, Boost: not StrikeBoost.Vampiric }
        && (use.VampiricStrike || use.Has(set, DiskSet) && BagStat("sand_disks_are_vampiric") != 0);

    // ---- Splash ----

    /// <summary>KeywordPopups MeleeSplash: "The base radius of Splash damage is 1.5 metres".</summary>
    public const int SplashUnits = 15;
}
