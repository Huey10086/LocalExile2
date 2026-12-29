using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Pragmatism: "Grants Wildwood Empowerment Bonuses based on your Charms". CharmEmpowerments has the buff of each charm's base and of each
/// unique charm (item-types.json flask.empowerment); KeywordPopups WildwoodEmpowerment: "Bonuses are different if the Charm is Unique ... You
/// cannot benefit from multiple of the same Wildwood Empowerment Bonus." A unique charm has its own bonus alone. The bonuses are the player's
/// stats, most of them read where they already were; the others are here. Inferred: hits of Rare and Unique enemies are the unlucky ones, a
/// timed charge's clock starts when the charm is worn. Rite of Passage's is in InstanceSessionPoe2.Possession.cs.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string WildwoodPerCharm = "gain_wildwood_empowerment_bonus_per_charm", WildwoodBuffs = "wildwood_empowerment_";
    internal static readonly (string Stat, ChargeTypePoe2 Type)[] TimedCharges =
        [("body_armour_implicit_gain_power_charge_every_x_ms", ChargeTypePoe2.Power), ("body_armour_implicit_gain_frenzy_charge_every_x_ms", ChargeTypePoe2.Frenzy)];

    private string _wildwoodHeld = "";
    private readonly double[] _timedChargeAt = [double.NaN, double.NaN];

    /// <summary>The Wildwood Empowerment bonuses of the charms worn.</summary>
    public IReadOnlyList<string> WildwoodBonuses { get { lock (_lock) return WornStat(WildwoodPerCharm) == 0 ? [] : [.. CharmBonuses().Select(e => e.Id)]; } }

    private List<Poe2Items.CharmEmpowerment> CharmBonuses()
    {
        var found = new List<Poe2Items.CharmEmpowerment>();
        foreach (var charm in _flasks.Items)
            if (_itemTypesByHash.GetValueOrDefault(charm.Item.TypeHash)?.Flask is { Type: Poe2Items.CharmFlaskType, Empowerment: { } bonuses }
                && bonuses.FirstOrDefault(e => charm.Item.Rarity == ItemRarity.Unique ? e.Word is { } word && charm.Item.NameWords.Contains(word) : e.Word is null) is { } bonus
                && !found.Any(e => e.Id == bonus.Id)) found.Add(bonus);
        return found;
    }

    private IEnumerable<byte[]> PragmatismTick(double now)
    {
        if (!Poe2PassiveStats.Enabled) yield break;
        var bonuses = WornStat(WildwoodPerCharm) == 0 ? [] : CharmBonuses();
        string held = string.Join(' ', bonuses.Select(e => e.Id));
        if (held != _wildwoodHeld)
        {
            string[] before = _wildwoodHeld.Split(' ', StringSplitOptions.RemoveEmptyEntries), after = [.. bonuses.Select(e => e.Id)];
            _wildwoodHeld = held;
            ForgetCombatStats();
            foreach (string gone in before.Except(after)) foreach (var m in RemoveBuff(PlayerId, gone)) yield return m;
            foreach (string added in after.Except(before)) foreach (var m in ApplyBuff(PlayerId, added, double.PositiveInfinity, now)) yield return m;
            foreach (var m in BuiltUpChanged(now)) yield return m;
        }
        var s = PassiveStatBag();
        for (int k = 0; k < TimedCharges.Length; k++)
        {
            if (S(s, TimedCharges[k].Stat) is not (> 0 and var ms) || _playerLife <= 0) { _timedChargeAt[k] = double.NaN; continue; }
            if (double.IsNaN(_timedChargeAt[k])) _timedChargeAt[k] = now + ms / 1000.0;
            if (now < _timedChargeAt[k]) continue;
            _timedChargeAt[k] += ms / 1000.0;
            foreach (var m in GainChargesWithStats(TimedCharges[k].Type, 1, now, null)) yield return m;
        }
    }

    private int WornStat(string id) => ActiveRows.Sum(row => WeaponLocal(row, id));

    // "{0}% less Damage taken" of a type, hits and damage over time.
    private static double CharmTaken(IReadOnlyDictionary<string, int> s, Poe2DamageType type) =>
        Math.Max(0, 1 + S(s, $"charm_empowerment_{type.ToString().ToLowerInvariant()}_damage_taken_+%_final") / 100.0);

    // The factor on damage over time on the player that is asked for as it is taken.
    private double TakenOverTime(double now) => InfluxTaken(now, hit: false) * (Poe2PassiveStats.Enabled && _playerDots.Any(d => d.Kind == "poison" && now < d.Until)
        ? Math.Max(0, 1 + S(PassiveStatBag(), "wildwood_empowerment_damage_over_time_taken_+%_final_while_poisoned") / 100.0) : 1);

    private bool UnluckyEnemy(int monster) => monster >= 0 && monster < _monsters.Count && _monsters[monster].Object.Rarity is MonsterRarity.Rare or MonsterRarity.Unique
        && S(PassiveStatBag(), "enemy_hits_are_unlucky_vs_rare_and_unique_enemies") != 0;
}
