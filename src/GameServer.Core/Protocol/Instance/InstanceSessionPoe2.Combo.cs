using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private sealed class Finisher(int required, int cap, SkillModifiers mods)
    {
        public readonly int Required = required;
        public readonly int Cap = cap;
        public readonly double Timeout = 6d / Math.Max(.01, 1 + mods.ComboDecay / 100d);
        public readonly int ChargeChance = mods.ChargeOnCombo;
        public int Count, Spent;
        public double Expires;
    }

    // Combo belongs to each supported skill, not to the character or the monster.
    private readonly Dictionary<uint, Finisher> _finishers = [];

    private void RefreshFinisher(byte slot)
    {
        uint id = InstanceGemsPoe2.FirstGemSkillId + slot;
        _finishers.Remove(id);
        ClearSupportCounters(id);
        var mods = GemModifiers(id);
        if (_gems.TryGetValue(slot, out var entry) && entry.Gem.Effect.Id == "MantraOfDestructionPlayer")
            mods.ComboRequired = Math.Max(mods.ComboRequired, SkillCooldownPoe2.SkillStats(entry.Gem, entry.Level)
                .GetValueOrDefault("active_skill_required_number_of_combo_stacks"));
        if (mods.GloryRequired > 0) _supportGlory[id] = new(mods);
        int cap = Math.Max(mods.ComboRequired, mods.ComboCap);
        if (cap > 0) _finishers[id] = new(mods.ComboRequired, cap, mods);
    }

    private void GainCombo(uint source, double now, int additional = 0)
    {
        int gained = additional > 0 && Roll(additional) ? 2 : 1;
        foreach (var (id, finisher) in _finishers)
        {
            if (source == id || AttackRefused(id)) continue;
            if (GemOf(id)?.Gem is { Effect.Id: "MantraOfDestructionPlayer" } mantra && !ReadyWeapon(id, mantra)) continue;
            if (now >= finisher.Expires) finisher.Count = 0;
            finisher.Count = Math.Min(finisher.Count + gained, finisher.Cap);
            finisher.Expires = now + finisher.Timeout;
        }
    }

    // The target, ground and held paths all check the same gate before mana or an action echo.
    private bool PayAttack(uint id, double now, SkillModifiers? mods, out byte[][] sent)
    {
        sent = [];
        int before = _playerMana;
        if (_finishers.TryGetValue(id, out var finisher) && !ComboReady(finisher, now)) return false;
        if (!SpendMana(id, out sent)) return false;
        if (finisher is not null) SpendCombo(id, finisher, now);
        PaidGlory(id);
        PaidShot(id, before, mods, ref sent);
        return true;
    }

    // Culmination and Vruun's can be used with zero combo. Finishers still require their threshold.
    private static bool ComboReady(Finisher f, double now) =>
        f.Required <= 0 || (now < f.Expires && f.Count >= f.Required);

    private void SpendCombo(uint id, Finisher f, double now)
    {
        f.Spent = now < f.Expires ? f.Count : 0;
        f.Count = 0;
        // 1.0.1 Ailith's Chimes awards a single charge on expenditure, not one per combo.
        if (f.Spent > 0 && Roll(f.ChargeChance))
        {
            var updates = GainCharges(ChargeTypePoe2.Power, 1, now);
            if (updates.Count > 0) Schedule(now, _ => updates);
        }
    }

    private void ApplySpentCombo(uint id, SkillModifiers mods, ref Poe2Gems.Combat? combat)
    {
        if (!_finishers.TryGetValue(id, out var f) || f.Spent == 0) return;
        int spent = f.Spent;
        f.Spent = 0;
        if (mods.ComboDamagePerStack != 0) mods.More.Add(new(spent * mods.ComboDamagePerStack));
        if (mods.ComboAreaPerStack == 0 || GemOf(id) is not { } gem) return;
        mods.AreaIncrease += spent * mods.ComboAreaPerStack;
        // Recalculate from the base radius so all area modifiers are rounded together.
        int level = InstanceGemsPoe2.SupportedLevel(gem.Gem, EquippedLevel(gem.Gem, gem.Level), mods);
        combat = InstanceGemsPoe2.Supported(gem.Gem.At(level)?.Combat, mods);
    }
}
