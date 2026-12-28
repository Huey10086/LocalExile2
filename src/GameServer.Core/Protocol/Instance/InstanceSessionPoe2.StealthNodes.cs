using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The passive nodes on losing Stealth, Ambushing hits, Darkness spent and Shades (stats of the 1.0 client, build 27491293):
/// <list type="bullet">
/// <item>traps "Triggered by breaking Stealth": the ones an enemy stands at when Stealth ends, which nothing set off before
/// (<see cref="TrapTick"/>). The first three, in the order they were placed (KeywordPopups Trap), take the bonuses of their place;</item>
/// <item>"Collect all Remnants in your Presence when Stealth breaks";</item>
/// <item>"increased Blind Effect per Darkness spent in the last 8 seconds up to 30%" (0x142709280) in <see cref="BlindMagnitude"/>;</item>
/// <item>Spectral Shades: "100% of Physical damage converted to Chaos damage" (KeywordPopups SpectralShade, 0x14265a510);</item>
/// <item>additional Shades for all Power Charges (0x14230fec0): round the first at a distance of FarShadeSpawnDistanceMin to Max.</item>
/// </list>
/// Inferred: "when your Shades die" and "damage taken by your Shades" are of those an enemy's hit kills or hurts, not of one whose time ran
/// out, and at most the life it had; a "Dagger Skill" is an attack whose striking hand holds a dagger; an additional Shade without a
/// free place in <see cref="ShadePlaceTries"/> rolls stands where the first does. No calculator of the client reads any of these.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>GameConstants FarShadeSpawnDistanceMin and FarShadeSpawnDistanceMax, in grid cells (the client asks its grid for them).</summary>
    public const int FarShadeMinimum = 15, FarShadeMaximum = 30;

    private const int ShadePlaceTries = 20;

    private static readonly string[] FreedTrapOrder = ["first", "second", "third"];

    // Stealth has ended and the traps have not been looked at since.
    private bool _trapsFreed;

    // What answers the end of the player's Stealth.
    private IEnumerable<byte[]> StealthLost(double now)
    {
        _trapsFreed = _traps.Count > 0;
        if (_playerLife <= 0) return [];
        var surprised = SurpriseThePresence(now);
        if (BagStat("collect_all_remnants_in_presence_when_losing_stealth") == 0) return surprised;
        var player = Walk.Cell(now);
        double reach = PresenceCells();
        return [.. surprised, .. _remnants.Where(r => now < r.Until && Distance(player, r.Cell) <= reach && r.Wanted?.Invoke() != false).ToList().SelectMany(r => TakeRemnant(r, now))];
    }

    /// <summary>KeywordPopups Surprised: "a Debuff that causes Critical Hit chance against the target to be Lucky. This is removed when the
    /// affected target receives a Hit, and lasts for 4 seconds unless otherwise specified."</summary>
    public const double SurprisedSeconds = 4;
    private readonly Dictionary<int, double> _surprised = [];

    private bool MonsterSurprised(int i, double now) => _surprised.TryGetValue(i, out double until) && now < until;

    // "Surprise enemies in your Presence when you break Stealth".
    private List<byte[]> SurpriseThePresence(double now)
    {
        var sent = new List<byte[]>();
        if (BagStat("surprise_enemies_in_presence_when_you_lose_stealth") == 0) return sent;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || !MonsterInPresence(i, now)) continue;
            _surprised[i] = now + SurprisedSeconds;
            sent.AddRange(ApplyBuff(MonsterId(i), "surprised", SurprisedSeconds, now));
        }
        return sent;
    }

    // The monster was hit by the player. Open: that a minion's hit ends it as well.
    private IEnumerable<byte[]> SurpriseOver(int i) => _surprised.Remove(i) ? RemoveBuff(MonsterId(i), "surprised") : [];

    // "Shades cannot be damaged by enemies", or that "while you have no Equipped Helmet" (0x14282fb40).
    private bool ShadeUnharmed(Minion m) => m.Shade is not null && (BagStat("base_shades_cannot_be_damaged_by_enemies") != 0
        || BagStat("shades_cannot_be_damaged_by_enemies_while_no_helmet") != 0 && Equipment[Poe2Equipment.HelmRow].Items.Count == 0);

    // The bonuses of the n-th trap (from 0) that losing Stealth set off, on what it triggers.
    private AttackUse FreedTrap(AttackUse use, int n)
    {
        if (n >= FreedTrapOrder.Length) return use;
        use = use with { Modifiers = use.Modifiers.Copy() };
        int Of(string stat) => BagStat($"{FreedTrapOrder[n]}_trap_triggered_by_breaking_stealth_{stat}");
        void Add(string id, int value) { if (value != 0) use.Modifiers.Stats[id] = use.Modifiers.Stats.GetValueOrDefault(id) + value; }
        Add("hit_damage_immobilisation_multiplier_+%", Of("immobilisation_buildup_+%"));
        Add("non_damaging_ailment_effect_+%", Of("non_damaging_ailment_effect_+%"));
        return use with { Infused = use.Infused + Of("damage_+%"), LuckyPercent = Of("lucky_damage_chance_+%") };
    }

    // "chance for Damage with Hits to be Lucky": rolled twice, the better one counts.
    private int LuckyHit(AttackUse? use, int rolled, int minimum, int maximum) => use is { LuckyPercent: > 0 and var chance } && (LuckRandom ?? _random).Next(100) < chance
        ? Math.Max(rolled, (LuckRandom ?? _random).Next(minimum, Math.Max(minimum, maximum) + 1)) : rolled;

    // Its rolls (tests).
    internal Random? LuckRandom { get; set; }

    // "{0}% chance to Wither on Hit for 4 seconds with Ambushing Dagger Skills".
    private IEnumerable<byte[]> WitherFromAmbush(int i, AttackUse use, double now) =>
        use is { Ambushing: true, Actor: null } && _hitBy is null && MonsterAlive(i) && WordOf(use.OffHand ? OffHandWeapon : MainHandBase) == "dagger"
            && DebuffRolled(BagStat("withered_on_hit_%_chance_with_ambushing_dagger_skills")) ? Wither(i, 4, use.SkillId, now) : [];

    private int BlindPerDarkness(double now) =>
        Math.Min(30, BagStat("blind_effect_+%_per_darkness_spent_in_the_past_8_seconds_up_to_30%") * Within(_darknessSpent, 8, now));

    // "You Recoup {0}% of damage taken by your Shades as Life".
    private void RecoupFromShade(Minion m, int lost, double now)
    {
        if (m.Shade is null || lost <= 0) return;
        var stats = PassiveStatBag();
        if (Poe2PassiveStats.LifeRecoveryAllowed(stats))
            AddRecoup(InstanceCombatPoe2.LifePool, lost * S(stats, "recoup_%_of_damage_taken_by_your_shades_as_life") / 100.0, stats, now);
    }

    // "{0}% chance to gain a Power Charge when your Shades die".
    private IEnumerable<byte[]> PowerFromShade(ShadeEnd end, double now) =>
        end.Killed && _playerLife > 0 && Roll(BagStat("gain_power_charge_on_shade_death_%_chance")) ? GainChargesWithStats(ChargeTypePoe2.Power, 1, now, null) : [];

    // "When you create a Shade consume all your Power Charges to create an additional Shade per Power Charge consumed".
    private IEnumerable<byte[]> AdditionalShades((int X, int Y) first, double now, Func<(int X, int Y), IEnumerable<byte[]>> create)
    {
        if (BagStat("consume_all_power_charges_to_create_an_additional_shade_per_power_charge_consumed") == 0) return [];
        List<byte[]> sent = [.. ConsumeCharges(ChargeTypePoe2.Power, int.MaxValue, now, out int taken)];
        for (int n = 0; n < taken; n++) sent.AddRange(create(FarShadePlace(first)));
        return sent;
    }

    private (int X, int Y) FarShadePlace((int X, int Y) first)
    {
        for (int k = 0; k < ShadePlaceTries; k++)
        {
            double angle = _random.NextDouble() * 2 * Math.PI, far = FarShadeMinimum + _random.NextDouble() * (FarShadeMaximum - FarShadeMinimum);
            var cell = (first.X + (int)Math.Round(Math.Cos(angle) * far), first.Y + (int)Math.Round(Math.Sin(angle) * far));
            if (StraightWay(first, cell)) return cell;
        }
        return first;
    }

    // "Enemies within 2 metres of your Shades are Haunted".
    private IEnumerable<int> EnemiesByShades(double now)
    {
        if (BagStat("enemies_in_2m_of_your_shades_are_haunted") == 0) return [];
        var shades = StandingShades().Select(m => MinionCell(m, now)).ToList();
        return Enumerable.Range(0, _monsters.Count).Where(i => shades.Count > 0 && MonsterAlive(i) && shades.Any(c => InArea(i, c, AreaCells(20), now)));
    }
}
