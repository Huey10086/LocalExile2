using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Why a use is not answered, for the log. Nothing is sent for such a use: the client plays its own line, or nothing (a test's key press then
/// looks like a server that stands still).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Called with one line for a use that a known requirement refuses, and for a persistent skill that cannot be on:
    /// <c>refused: Contagion level 20 0x86000000: level needs 90, has 88</c>. The word before "needs" is one of level, support, attribute,
    /// form, glory, charges, combo, weapon, cooldown, cost, spirit. A press without an answer that none of these explains:
    /// <c>unanswered: Contagion level 20 0x86000000: none of the known requirements is short</c>.</summary>
    public Action<string>? SkillLog { get; set; }

    private readonly Dictionary<uint, (string Line, double At)> _refusedNoted = [];

    // A key held down repeats the use: one line a second for each skill. A persistent skill is asked twice a second: one until it changes.
    private void NoteRefused(uint skillId, double now, bool once = false)
    {
        if (SkillLog is null || WhyRefused(skillId, now) is not { } why) return;
        Note(skillId, now, $"refused: {NameOf(skillId)}: {why.What} needs {why.Needs}, has {why.Has}", once);
    }

    private string NameOf(uint skillId) => $"{GemOf(skillId)?.Gem.Name ?? "no gem"} level {GemOf(skillId)?.Level ?? 0} 0x{skillId:x8}";

    private void Note(uint skillId, double now, string line, bool once)
    {
        if (_refusedNoted.TryGetValue(skillId, out var last) && (once ? last.Line == line : now - last.At < 1)) return;
        _refusedNoted[skillId] = (line, now);
        SkillLog?.Invoke(line);
    }

    // After a key press that nothing came of. One that waits (the queue, a walk up to its target) is not refused.
    private void NoteRefusedUse(ReadOnlySpan<byte> message, IReadOnlyList<byte[]> answers, double now)
    {
        if (SkillLog is null || !InWorld || answers.Count > 0 || _queuedUse is not null || _approach is not null || _pickup is not null) return;
        if (InstanceSkillsPoe2.ReadUseSkill(message, out _) is not { } use) return;
        if (WhyRefused(use.SkillId, now) is not null) NoteRefused(use.SkillId, now);
        // A repeat of a key held down goes on with the hold that runs here; a click to walk or to talk is no skill.
        else if (!InstanceHeldPoe2.IsContinuation(use) && use.SkillId is not (ClickMoveSkill or InstanceNpcsPoe2.InteractSkillId)) Note(use.SkillId, now, $"unanswered: {NameOf(use.SkillId)}: none of the known requirements is short", once: false);
    }

    // In the order the use itself asks; null when none of these is short.
    private (string What, string Needs, string Has)? WhyRefused(uint skillId, double now)
    {
        if (GemOf(skillId) is not { } g) return null;
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        if (GemUnusable(skillId, now))
        {
            if (SupportsOf((byte)slot).FirstOrDefault(s => s.Gem.RequiredLevel(s.Level) > _level) is { Gem: { } support } short_)
                return ("support", $"level {support.RequiredLevel(short_.Level)} for {support.Name}", $"level {_level}");
            int saved = _gems[(byte)slot].Level;
            if (g.Gem.AskedLevel(saved) is var level && level > _level) return ("level", $"{level}", $"{_level}");
            var have = CurrentSheet().ForGems;
            var stats = CombatStatsLocked(now);
            var needs = Poe2GemRequirements.Of(g.Gem, saved, GemRequirementPercent(stats)) ?? default;
            return ("attribute", $"{needs.Strength} Str {needs.Dexterity} Dex {needs.Intelligence} Int", $"{have.Strength} Str {have.Dexterity} Dex {have.Intelligence} Int");
        }
        if (FormRefused(skillId, now))
            return ("form", $"{FormFor(skillId)}", CannotShapeshift(now) ? "no shapeshifting" : TalismanTakes(g.Gem, _weaponSet) ? $"{_form} (too soon after the last)" : $"a talisman of {SetForm(_weaponSet)}");
        if (GlorySkillOf(skillId) is { } glory && GloryRefused(skillId)) return ("glory", $"{glory.Required}", $"{_glory.GetValueOrDefault(glory.Effect)?.Amount ?? 0:0.#}");
        if (!ClientEnderRefused(skillId) && ChargesRefused(skillId, now))
            return ("charges", "those of the skill", string.Join(" ", Enum.GetValues<ChargeTypePoe2>().Select(t => $"{_charges.Count(t, now)} {t}")) + $" {_rage:0} Rage");
        if (Combo(skillId, now) < ComboNeeded(skillId) && FurtherUses(skillId, now) == 0) return ("combo", $"{ComboNeeded(skillId)}", $"{Combo(skillId, now)}");
        // A use for other hands waits for the swap to its weapon set; with none that takes it, the attack is refused.
        if (g.Gem.Weapons is { Count: > 0 } weapons && !HandsTake(g.Gem, _weaponSet) && AttackRefused(skillId, now))
            return ("weapon", string.Join("/", weapons.Select(WieldableName).Distinct()), $"{MainHand?.ClassName ?? "nothing"}{(OffHand is { } off ? " and " + off.ClassName : "")}");
        if (AttackCast(skillId, now) is { } cast && _skillCooldowns.PeekReadyIn(cast.SkillId, CooldownOf(cast), now) is > 0 and var left) return ("cooldown", "0 s", $"{left:0.##} s left");
        if (SkillKind(skillId) is { } k && IsPersistent(k.Info))
        {
            if (slot >= InstanceGemsPoe2.GemSlotCount || _activePersistent.ContainsKey((byte)slot)) return null;
            int free = SpiritMaximum - SpiritReserved, asks = MinionsFor((byte)slot, k, _weaponSet, free).Reservation;
            return asks > free ? ("spirit", $"{asks}", $"{free}") : null;
        }
        if (SpendCost(skillId, out _, ask: true) || GemCombat(skillId) is not { } combat) return null;
        var (mana, life, shield) = Poe2PassiveStats.Costs(PassiveStatBag(), ShotCombat(skillId) ?? combat, g.Gem.Effect.Types);
        var running = RunningCostOf(skillId) is { None: false } rate ? rate.For(ShortestChannel(skillId)) : default;
        return ("cost", $"{mana + running.Mana} mana {life + running.Life} life {shield + running.EnergyShield} energy shield {combat.Ward + running.Ward} ward {AddedRageCost(skillId) + running.Rage} Rage",
            $"{_playerMana} mana {_playerLife} life {_playerEnergyShield} energy shield {_playerWard} ward {_rage:0} Rage");
    }

    private string WieldableName(int wieldable) => _itemTypesByHash.Values.FirstOrDefault(t => t.Wieldable == wieldable)?.ClassName ?? $"wieldable {wieldable}";
}
