using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What single unique flasks do beside their recovery (Melting Maelstrom, Lavianga's Spirits, Opportunity) and the lines of other
/// uniques about flask charges, recoup and cooldowns (Vile Communion, Hinekora's Will). Each rule names its line.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Melting Maelstrom ----

    private const string FlaskNova = "local_unique_flask_nova_with_chaos_damage_equal_to_%_mana_spent_during_flask_effect";
    private const double FlaskNovaSeconds = 3, FlaskNovaMetres = 3;   // both in the line's text
    private double _novaMana;
    private double? _novaAt;

    // "Every 3 seconds during Effect, deal {0}% of Mana spent in those seconds as Chaos Damage to Enemies within 3 metres". Inferred: a
    // hit, which the monsters' chaos resistance meets; what is spent in a last part of three seconds is lost.
    private IEnumerable<byte[]> FlaskNovaTick(double now)
    {
        int share = FlaskDuring(FlaskNova);
        if (share <= 0) { (_novaMana, _novaAt) = (0, null); yield break; }
        if (_novaAt is not double due) { _novaAt = now + FlaskNovaSeconds; yield break; }
        if (now < due) yield break;
        double damage = _novaMana * share / 100.0;
        (_novaMana, _novaAt) = (0, due + FlaskNovaSeconds);
        if (damage <= 0) yield break;
        for (int i = 0; i < _monsterLife.Length; i++)
        {
            if (!MonsterAlive(i) || MetresTo(i, now) > FlaskNovaMetres) continue;
            NoteHitSkill(i, 0);
            var parts = new DamagePoe2 { Chaos = damage };
            if (CombatRules) parts = MitigateAttack(i, 0, new AttackRoll((int)Math.Round(damage), 0, null), parts, now);
            foreach (var m in WithParts(parts, () => DamageMonster(i, WholeHit(parts.Total), now, mitigated: CombatRules))) yield return m;
        }
    }

    // "Deals {0}% of current Mana as Chaos Damage to you when Effect ends".
    private IEnumerable<byte[]> ManaFlaskEnded(Recovery r, double now) => _playerLife <= 0 ? []
        : DamageYourself(Poe2DamageType.Chaos, _playerMana * (r.Local?.GetValueOrDefault("local_unique_flask_take_chaos_damage_equal_to_current_mana_%_when_flask_effect_ends") ?? 0) / 100, now);

    // ---- Lavianga's Spirits ----

    private const string AlwaysDrinking = "local_flask_always_drinking";

    // "This Flask cannot be Used but applies its Effect constantly". Inferred: its recovery begins anew each time it is through, beside
    // the other flasks', takes no charges and counts as no use.
    private void AlwaysDrink(double now)
    {
        var there = new HashSet<(byte, byte)>();
        foreach (var entry in _flasks.Items)
        {
            if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { Flask: { } flask } type || Poe2FlaskRules.KindOf(flask) == Poe2FlaskRules.Kind.Charm
                || LocalFlaskStats(entry.Item, type) is not { } local || local.GetValueOrDefault(AlwaysDrinking) == 0) continue;
            there.Add((entry.X, entry.Y));
            if (_recoveries.Any(r => r.Constant == (entry.X, entry.Y))) continue;
            var use = Poe2FlaskRules.UseOf(flask, entry.Item.Quality, local, PlayerStatBag(), PlayerOnLowLife, PlayerOnLowMana);
            bool life = use.Life > 0;
            int amount = (int)Math.Round(life ? use.Life : use.Mana, MidpointRounding.AwayFromZero);
            if (amount > 0) _recoveries.Add(new Recovery(life ? InstanceCombatPoe2.LifePool : InstanceCombatPoe2.ManaPool, amount, now, use.Seconds)
                { Local = local, Queues = false, Keeps = true, Constant = (entry.X, entry.Y) });
        }
        _recoveries.RemoveAll(r => r.Constant is { } cell && !there.Contains(cell));
    }

    // ---- Opportunity ----

    // "Cannot be Used manually".
    private static bool UsedByHand(Dictionary<string, int> local) =>
        local.GetValueOrDefault(AlwaysDrinking) == 0 && local.GetValueOrDefault("local_flask_cannot_be_used_manually") == 0;

    // "Used when you release a skill with Perfect Timing".
    private IEnumerable<byte[]> FlasksOfPerfectTiming(double now) => _playerLife <= 0 ? [] : _flasks.Items.ToList().SelectMany(entry =>
        _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is { Flask: { } flask } type && LocalFlaskStats(entry.Item, type).GetValueOrDefault("local_flask_use_on_perfect_timing") != 0
            ? UseFlaskWithRules(entry, type, flask, now, byHand: false) : []);

    // ---- Vile Communion ----

    private readonly Dictionary<uint, double> _flaskSpellMore = [];
    private double _powerToFlasks = double.NaN;

    // "When you cast a Spell, set a Mana Flask with greater than 50% of maximum Charges remaining to 50%. That Spell deals {0}% more Chaos
    // Damage over Time per Flask Charge removed this way". Inferred: a half charge stays in the flask; the next cast of the same spell
    // sets the factor anew.
    private void FeedSpellFromFlask(uint skillId, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "consume_up_to_50%_mana_flask_charges_on_spell_cast_for_chaos_damage_over_time_+%_final_per_charge") is not (> 0 and var each)) return;
        _flaskSpellMore.Remove(skillId);
        foreach (var entry in _flasks.Items.ToList())
        {
            if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { Flask: { } flask } type || Poe2FlaskRules.KindOf(flask) != Poe2FlaskRules.Kind.Mana) continue;
            int removed = entry.Item.Charges - (FlaskMaxCharges(entry.Item, type, flask) + 1) / 2;
            if (removed <= 0) continue;
            if (_flasks.Replace(entry.Id, entry.Item with { Charges = entry.Item.Charges - removed }) is { } change) _stormMessages.Add(change);
            _flaskSpellMore[skillId] = 1 + each * removed / 100.0;
            return;
        }
    }

    private double FlaskSpellMore(uint skillId, Poe2DamageType type) => type == Poe2DamageType.Chaos ? _flaskSpellMore.GetValueOrDefault(skillId, 1) : 1;

    // "Consume all Power Charges every 8 seconds to cause Mana Flasks to gain {0} Flask Charges per Power Charge Consumed".
    private IEnumerable<byte[]> PowerToFlasks(Dictionary<string, int> s, double now)
    {
        if (S(s, "mana_flasks_gain_X_charges_per_power_charge_consumed_every_8_seconds") is not (> 0 and var each)) { _powerToFlasks = double.NaN; yield break; }
        if (double.IsNaN(_powerToFlasks)) _powerToFlasks = now + 8;
        if (now < _powerToFlasks) yield break;
        _powerToFlasks += 8;
        var sent = ConsumeCharges(ChargeTypePoe2.Power, int.MaxValue, now, out int taken).ToList();
        foreach (var m in sent) yield return m;
        if (taken > 0) foreach (var m in AddFlaskCharges((kind, _) => kind == Poe2FlaskRules.Kind.Mana ? each * taken : 0)) yield return m;
    }

    // ---- Hinekora's Will ----

    // "{0}% chance for Recouped Life or Mana to have {1}% increased Recoup Speed": rolled for each amount recouped, one sum with the other
    // increases to the speed. The seconds it takes.
    private double RecoupSecondsRolled(double seconds, Dictionary<string, int> s)
    {
        if (!Poe2PassiveStats.Enabled || !Chance(S(s, "chance_%_for_life_mana_recoup_speed_+%_from_stat"))) return seconds;
        double increased = 1 + S(s, "recoup_speed_+%") / 100.0;
        return seconds * Math.Max(0.01, increased) / Math.Max(0.01, increased + S(s, "life_mana_recoup_speed_+%_from_chance") / 100.0);
    }
}
