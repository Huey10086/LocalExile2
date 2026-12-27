using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class SkillModifiers
{
    internal int GloryRequired, GloryOnSpend, GloryOnAttack, GloryDamage, BarrierMana;
    internal bool Sunder;

    internal bool ApplyGlorySupport(string stat, int value)
    {
        switch (stat)
        {
            case "active_skill_requires_X_glory": GloryRequired += value; return true;
            case "active_skill_generates_%_of_life_spent_as_glory": GloryOnSpend += value; return true;
            case "active_skill_generates_mp_%_glory_per_attack_hit": GloryOnAttack += value; return true;
            case "support_hits_inflict_sundered_armour_on_hit": Sunder |= value > 0; return true;
            case "support_zerphis_legacy_area_of_effect_+%": AreaIncrease += value; return true;
            case "support_zerphis_legacy_damage_+%_final":
            case "support_meginord_damage_+%_final": GloryDamage += value; More.Add(new(value)); return true;
            case "return_%_of_maximum_mana_as_lightning_damage_to_attacker_while_channelling": BarrierMana += value; return true;
            default: return false;
        }
    }
}

public sealed partial class InstanceSessionPoe2
{
    // A supported attack earns its own Glory, independently of the Chariot and other copies.
    private sealed class GloryPool(SkillModifiers m)
    {
        public readonly int Cap = m.GloryRequired * 100;
        public readonly int Power = m.GloryOnAttack;
        public readonly int Life = m.GloryOnSpend;
        private readonly Dictionary<int, double> _lastHit = [];
        private int _hundredths;
        private double _lastGain;
        public int At(double now) => Math.Max(0, _hundredths -
            (int)Math.Min(_hundredths, 200 * Math.Max(0, now - _lastGain - 15)));

        public void Gain(long units, double now, int target = -1)
        {
            if (units <= 0) return;
            if (target >= 0)
            {
                if (_lastHit.TryGetValue(target, out double t) && now < t + .5) return;
                _lastHit[target] = now;
            }
            _hundredths = (int)Math.Min(Cap, At(now) + units);
            _lastGain = now;
        }

        public void Spend() => _hundredths = 0;
    }

    private readonly Dictionary<uint, GloryPool> _supportGlory = [];

    private void ClearSupportCounters(uint id)
    {
        _supportGlory.Remove(id);
        foreach (var entry in _supportClocks)
        {
            if (entry.Key.Slot != id) continue;
            var clock = entry.Value;
            (clock.Shots, clock.Charged, clock.Shards, clock.Blocks, clock.LastSeal) = (0, false, 0, 0, null);
        }
    }

    internal int SupportGlory(uint skill, double now) =>
        _supportGlory.TryGetValue(skill, out var pool) ? pool.At(now) : 0;

    private void PaidGlory(uint skill)
    {
        if (_supportGlory.TryGetValue(skill, out var pool)) pool.Spend();
    }

    private void GloryFromLife(uint source, int paid, double now)
    {
        foreach (var (skill, pool) in _supportGlory)
            if (source != skill && pool.Life > 0) pool.Gain((long)paid * pool.Life, now);
    }

    private void GloryFromAttack(uint source, int monster, double now)
    {
        foreach (var (skill, pool) in _supportGlory)
            if (source != skill && pool.Power > 0)
                pool.Gain((long)pool.Power * Poe2SkillKinds.Power(_monsters[monster].Object.Rarity), now, monster);
    }

    private void SunderHit(int i, double now)
    {
        if (MonsterAlive(i) && _brokenArmour.TryGetValue(i, out var b) && b.Until > now)
            _brokenArmour[i] = b with { Until = now + 15, Sundered = true };
    }
}
