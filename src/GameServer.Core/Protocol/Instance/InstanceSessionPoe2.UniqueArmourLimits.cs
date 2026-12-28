using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Limits, leech for allies and what being hit gives, of unique helmets, body armours, gloves and boots and of body armours' implicits. The
/// amounts are the texts'; an address names the client's calculator.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string NoBodyArmour = "disable_chest_slot";

    // "+{0} to maximum number of Summoned Totems", before Ancestral Bond doubles it (0x14276be50: 1 + 1 is 4 then).
    private int TotemsAdded => Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "number_of_additional_totems_allowed") : 0;

    // "+{0} to Level of all Corrupted Skill Gems".
    private int CorruptedLevels(Poe2Gems.Gem gem) => Poe2PassiveStats.Enabled && S(PassiveStatBag(), "corrupted_skill_gem_level_+") is not 0 and var added
        && _gemItems.Values.Any(i => i.TypeHash == gem.Hash && i.Corrupted) ? added : 0;

    // "Mana Recovery other than Regeneration cannot Recover Mana" (0x142655ca0, 0x142655590).
    private bool OnlyRegeneratesMana => WornFlag("cannot_recover_mana_except_regeneration");

    // "Gain Guard equal to {0}% of missing Energy Shield for 4 seconds when you Dodge Roll".
    private IEnumerable<byte[]> GuardForRoll(double now) =>
        Poe2PassiveStats.Enabled && S(PassiveStatBag(), "gain_guard_equal_to_%_of_your_missing_energy_shield_for_4_seconds_on_dodge_roll") is > 0 and var share
            ? GainGuard((int)((_maximumEnergyShield - _playerEnergyShield) * (long)share / 100), 4, now) : [];

    // ---- "Leeching Life from your Hits causes Allies in your Presence to also Leech the same amount of Life" ----------

    private readonly List<(Minion Ally, double PerSecond, double From, double Until)> _alliesLeech = [];

    // The ally's leech as the player's: the same amount, over the same time.
    private void AlliesLeech(double amount, double now)
    {
        if (!WornFlag("life_leeched_from_hits_also_leeches_same_amount_to_allies_in_presence")) return;
        var (more, rate) = Poe2PassiveStats.Leech(PassiveStatBag(), life: true);
        double seconds = Poe2CombatRules.LeechSeconds / Math.Max(0.01, rate);
        foreach (var m in _minions)
            if (m.Life > 0 && m.Life < m.MaximumLife && PresenceStat(m, "life_leeched_from_hits_also_leeches_same_amount_to_allies_in_presence", now) > 0)
                _alliesLeech.Add((m, amount * more / seconds, now, now + seconds));
    }

    // Of each ally the largest instance recovers, as the player's.
    private IEnumerable<byte[]> AlliesLeechTick(double now)
    {
        if (_alliesLeech.Count == 0) yield break;
        foreach (var of in _alliesLeech.GroupBy(l => l.Ally).ToList())
        {
            var best = of.MaxBy(l => l.PerSecond);
            if (HealAlly(best.Ally, best.PerSecond * Math.Max(0, Math.Min(now, best.Until) - best.From)) is { } healed) yield return healed;
        }
        for (int k = 0; k < _alliesLeech.Count; k++) _alliesLeech[k] = _alliesLeech[k] with { From = now };
        _alliesLeech.RemoveAll(l => now >= l.Until || l.Ally.Life <= 0 || l.Ally.Life >= l.Ally.MaximumLife);
    }

    // ---- Blind on you -----------------------------------------------------------------------------------------------

    private bool _blindOnYou;

    // "You are Blind": 20% less Accuracy and Evasion Rating; "The Effect of Blind on you is reversed" makes it more (0x142726dd0, 0x142709e30).
    private int BlindOnYou(IReadOnlyDictionary<string, int> s) => !Poe2PassiveStats.Enabled || S(s, "blind_from_sightless_conviction_unique") == 0 ? 0
        : S(s, "effects_from_blinded_are_inverted") != 0 ? BlindPercent : -BlindPercent;

    private IEnumerable<byte[]> BlindOnYouTick(Dictionary<string, int> s, double now)
    {
        bool blind = S(s, "blind_from_sightless_conviction_unique") != 0;
        if (blind == _blindOnYou && !(blind && !HasBuff(PlayerId, BlindBuff, now))) yield break;
        _blindOnYou = blind;
        foreach (var m in blind ? ApplyBuff(PlayerId, BlindBuff, double.PositiveInfinity, now, values: [-BlindPercent, -BlindPercent]) : RemoveBuff(PlayerId, BlindBuff)) yield return m;
    }

    // "Targets you Fully Armour Break count as on Full Life".
    private bool CountsAsFullLife(int i) => WornFlag("enemies_you_fully_armour_break_count_as_on_full_life") && MonsterArmourFullyBroken(i, observationTime)
        || _lifeReserved.TryGetValue(i, out int reserved) && _monsterLife[i] >= SpellMaximumLife(i) - reserved;

    // ---- Life reserved on enemies -----------------------------------------------------------------------------------

    internal const string LifeReservedBuff = "unique_blood_price_enemies_in_presence_have_life_reserved";
    private readonly Dictionary<int, int> _lifeReserved = [];   // of each monster in the Presence, what of its life it cannot have

    // "Enemies in your Presence have at least {0}% of Life Reserved" (KeywordPopups Reservation: the maximum stays): their life is no more than the
    // rest while they are in the Presence, and all of the rest is full life. Rounded up (inferred); what they lost does not come back outside.
    private IEnumerable<byte[]> ReserveEnemyLife(Dictionary<string, int> s, double now)
    {
        int share = Math.Clamp(S(s, "unique_blood_price_enemies_in_presence_have_at_least_%_life_reserved"), 0, 100);
        if (share == 0 && _lifeReserved.Count == 0) yield break;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (share > 0 && MonsterAlive(i) && MonsterInPresence(i, now))
            {
                int reserved = (int)Math.Ceiling(SpellMaximumLife(i) * share / 100.0);
                if (!_lifeReserved.TryGetValue(i, out int before) || before != reserved || !HasBuff(MonsterId(i), LifeReservedBuff, now))
                    foreach (var m in ApplyBuff(MonsterId(i), LifeReservedBuff, double.PositiveInfinity, now, values: [share])) yield return m;
                _lifeReserved[i] = reserved;
                int left = Math.Max(1, SpellMaximumLife(i) - reserved);
                if (_monsterLife[i] <= left) continue;
                _monsterLife[i] = left;
                yield return InstanceCombatPoe2.LifeUpdate(MonsterId(i), left);
            }
            else if (_lifeReserved.Remove(i)) foreach (var m in RemoveBuff(MonsterId(i), LifeReservedBuff)) yield return m;
        }
    }
}
