using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// What a use of a skill spends or has gathered for its supports: Rage (Rageforged), Combo (Culmination, Combo Finisher), Voltaic
// Charge (Volt); and the Blind and Rage a supported hit gives.
public sealed partial class InstanceSessionPoe2
{
    // ---- Rageforged ----

    private const string RageforgedCost = "support_rageforged_consumes_X_rage_to_enrage_skill_use";

    private readonly HashSet<uint> _enraged = [];     // the skills whose last use spent its Rage

    // "Supported Skills spend {0} Rage if possible to deal {1}% more Damage"; II: "a chance to skip spending Rage while still
    // benefitting as though it had. If you don't have enough Rage to spend, the damage bonus will not apply." A channel's repeats
    // are one use, and loading a crossbow is none.
    private List<byte[]> SpendRageforged(uint skillId, double now)
    {
        if (Channels(skillId) || Loads(skillId)) return [];
        _enraged.Remove(skillId);
        var m = GemModifiers(skillId);
        if (m.Stat(RageforgedCost) is not (> 0 and var cost) || _rage < cost) return [];
        _enraged.Add(skillId);
        var sent = new List<byte[]>();
        if (m.Stat("rage_skip_consume_chance_%") is not (> 0 and var skips) || ChargeRandom.Next(100) >= skips) SpendRage(cost, now, sent);
        return sent;
    }

    // ---- Rage I to III, Bloodthirst ----

    // "Supported Skills grant {0} Rage on Melee Hit", "on Hitting a Bleeding enemy": in the one sum of the hit.
    private int RageOfSupports(uint skillId, bool melee, bool bleeding)
    {
        var m = GemModifiers(skillId);
        return (melee ? m.Stat("gain_x_rage_on_melee_hit") + RageOfFelling(skillId) : 0) + (bleeding ? m.Stat("gain_x_rage_on_hit_bleeding_enemy") : 0);
    }

    // ---- Combo ----

    private readonly Dictionary<uint, int> _comboSpent = [];     // by the skill's last use

    // The most Combo a skill gathers: what it needs, else what its support lets it have (the client's 0x1427c09d0 asks for both).
    internal int ComboMost(uint skillId) => ComboNeeded(skillId) is > 0 and var needed ? needed
        : HitDebuffs ? GemModifiers(skillId).Stat("skill_maximum_number_of_combo_stacks") : 0;

    private void ExpendCombo(uint skillId, double now)
    {
        _comboSpent.Remove(skillId);
        if (ComboMost(skillId) <= 0) return;
        _comboSpent[skillId] = Combo(skillId, now);
        ChargesOfCombo(skillId, _comboSpent[skillId], now);
        LoseCombo(skillId);
    }

    // ---- Volt ----

    private const string VoltPerMetre = "support_static_charge_charge_gain_per_metre", VoltMost = "support_static_charge_maximum_charge", VoltBuff = "support_static_charge";

    private readonly Dictionary<uint, (double From, int Shown)> _voltaic = [];
    private object? _voltaicSkills;

    // "{0} Voltaic Charge per Metre travelled", up to the maximum: since the last use, and at first since the support is in.
    private int VoltaicCharge(uint skillId, double now)
    {
        if (!_voltaic.TryGetValue(skillId, out var way)) return 0;
        var m = GemModifiers(skillId);
        return Math.Clamp((int)((MovedBy(now) - way.From) / AreaCells(10) * m.Stat(VoltPerMetre) + 1e-9), 0, m.Stat(VoltMost));
    }

    private List<byte[]> VoltTick(double now)
    {
        if (!ReferenceEquals(_voltaicSkills, _player.Skills))
        {
            _voltaicSkills = _player.Skills;
            var with = (_player.Skills ?? []).Select(s => s.Id).Where(id => GemModifiers(id).Stat(VoltPerMetre) > 0).ToHashSet();
            foreach (uint gone in _voltaic.Keys.Where(id => !with.Contains(id)).ToList()) _voltaic.Remove(gone);
            foreach (uint id in with) if (!_voltaic.ContainsKey(id)) _voltaic[id] = (MovedBy(now), 0);
            if (with.Count == 0) return [.. RemoveBuff(PlayerId, VoltBuff)];
        }
        var sent = new List<byte[]>();
        foreach (uint id in _voltaic.Keys.ToList()) sent.AddRange(ShowVolt(id, VoltaicCharge(id, now), now));
        return sent;
    }

    // The charge is the count of the skill's buff: the client's action reads it there (0x141d7e811).
    private IEnumerable<byte[]> ShowVolt(uint skillId, int charge, double now)
    {
        if (_voltaic[skillId].Shown == charge) return [];
        _voltaic[skillId] = _voltaic[skillId] with { Shown = charge };
        return charge > 0 ? ApplyBuff(PlayerId, VoltBuff, double.PositiveInfinity, now, skillId, stacks: charge) : RemoveBuff(PlayerId, VoltBuff);
    }

    // A use takes all of it: the lightning gained, in percent, and the chains (charge × the stat / 40, whole: 0x141cf3359).
    private int SpendVolt(uint skillId, SkillModifiers m, double now)
    {
        int charge = VoltaicCharge(skillId, now);
        if (charge <= 0) return 0;
        _stormMessages.AddRange(ShowVolt(skillId, 0, now));
        _voltaic[skillId] = (MovedBy(now), 0);
        m.Chains += charge * m.Stat("support_static_charge_X_chains_per_40_charge") / 40;
        return charge * m.Stat("support_static_charge_%_damage_gained_as_lightning_per_10_charge") / 10;
    }

    // ---- Surprise Attack ----

    // "Supported Skills Blind full life Enemies on Hit": full before the hit.
    private IEnumerable<byte[]> BlindFullLife(uint skillId, int i, bool wasFull, double now) =>
        wasFull && MonsterAlive(i) && GemModifiers(skillId).Stat("blind_on_hit_vs_enemies_on_full_life") != 0 ? BlindMonster(i, now, skillId) : [];
}
