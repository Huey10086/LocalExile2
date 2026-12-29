using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Detonate and Contingency Plan (docs/poe2-gem-mechanics.md, "Traps").
/// <list type="bullet">
/// <item>Detonate (0x141c5e600, 0x1423e3400) sets off every armed trap at its contact, all at once in the order they were thrown, with its own
/// machinations_damage_+%_final and machinations_area_of_effect_+%_final; it cannot be used without one (0x141c7fa30). The client asks
/// each trap for traps_can_be_manually_triggered, which nothing in the game's data gives: that the server sends it is our reading.</item>
/// <item>Contingency Plan's buff lets a throw throw more traps and more of them lie, and hastens the traps' cooldowns; its own cooldown
/// does not run meanwhile. Each trap thrown spends a use; with only one use left the throw is a plain one (0x141c9351b).</item>
/// </list>
/// Weaver's Trap throws the traps socketed in it. From Stealth all of Detonate's
/// detonations are Ambushing and have the damage of the Darkness it used. A trap that would fall on another is moved
/// by the client (0x1423e3590) and not here.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Stats keys (row + 1, build 27491293).
    private static uint ManualTriggerStat => 0x6e30u;
    private static uint MoreThrownStat => 0x722du;
    private const uint MoreAllowedStat = 0x3b6;
    private static uint TrapRecoveryStat => 0xdccu;

    private sealed record ContingencyPlan(uint SkillId, double From, double Until, int Thrown, int Allowed, int Recovery);

    private ContingencyPlan? _plan;

    private int PlannedTrapRecovery(double now) => _plan is { } p && now >= p.From && now < p.Until ? p.Recovery : 0;

    /// <summary>The uses a trap's skill has left, and how fast a spent one comes back, in base seconds a second (tests).</summary>
    public (int Left, double Rate) TrapUses(uint skillId, double now)
    {
        lock (_lock)
            return AttackCast(skillId, now) is { } cast && CooldownOf(cast) is var cooldown ? (_skillCooldowns.UsesLeft(skillId, cooldown, now), cooldown.Rate) : default;
    }

    private int TrapsAllowed(double now)
    {
        var bag = PassiveStatBag();
        return TrapsPoe2.Limit + bag.GetValueOrDefault("base_number_of_traps_allowed") + bag.GetValueOrDefault("number_of_additional_traps_allowed")
            + (_plan is { } p && now < p.Until ? p.Allowed : 0);
    }

    private const string MoreTrapsThrown = "base_number_of_additional_traps_to_attempt_to_throw";

    // The traps a throw lays beside the one, but for Contingency Plan's.
    private int MoreTraps(SkillModifiers m) => m.Stat(MoreTrapsThrown) + PassiveStatBag().GetValueOrDefault(MoreTrapsThrown);

    // virtual_number_of_additional_traps_to_attempt_to_throw: the client's action throws as many more (1.0.1: 0x141ca3284). It has no final of its own,
    // and a number of the record stands instead of the player's: the whole sum is in it.
    private GrantedSkillPoe2 WithMoreTraps(GrantedSkillPoe2 record, Poe2Gems.Gem gem) =>
        !TrapsPoe2.Throws(gem.Effect.Id) || MoreTraps(GemModifiers(record.Id)) + (_plan?.Thrown ?? 0) is not (> 0 and var more) ? record
            : record with { SkillStats = [.. record.SkillStats ?? [], (0x722eu, more)] };

    // What a use throws: the skill whose trap it is, what that sets off, and where it goes. The use has spent one of the skill's own
    // cooldown already. Weaver's Trap has none: it throws one trap for each socketed one and spends that one's use; a socketed trap
    // without a use is passed over for the next, and round again (0x141c95460).
    private IReadOnlyList<(uint Skill, TrapsPoe2.Detonation Detonation, (int X, int Y) Cell)> ThrownTraps(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double now)
    {
        int count = 1 + MoreTraps(use.Modifiers) + (_plan is { } p && now < p.Until ? p.Thrown : 0);
        bool weaves = use.Gem.Effect.Id == TrapsPoe2.Weaver;
        List<uint> socketed = weaves ? SocketedTraps(use.SkillId) : [];
        if (weaves) count += socketed.Count - 1;
        var skills = new List<uint>();
        if (weaves)
        {
            for (int next = 0, passed = 0; skills.Count < count && passed < socketed.Count; next = (next + 1) % socketed.Count)
                if (SpendTrap(socketed[next], now)) { skills.Add(socketed[next]); passed = 0; }
                else passed++;
        }
        else
        {
            bool last = count > 1 && AttackCast(use.SkillId, now) is { } cast && _skillCooldowns.UsesLeft(use.SkillId, CooldownOf(cast), now) <= 0;
            if (last) count = 1;
            skills.Add(use.SkillId);
            while (skills.Count < count && SpendTrap(use.SkillId, now)) skills.Add(use.SkillId);
        }
        double far = Distance(from, aim);
        if (count > 1 && far > TrapsPoe2.FarthestCells)
            aim = (from.X + (int)Math.Round((aim.X - from.X) * TrapsPoe2.FarthestCells / far), from.Y + (int)Math.Round((aim.Y - from.Y) * TrapsPoe2.FarthestCells / far));
        IReadOnlyList<(int X, int Y)> cells = count > 1 ? TrapsPoe2.Ring(aim, count, use.Sequence) : [aim];
        var lying = _traps.Where(t => t.LandsAt <= now).Select(t => t.Cell).ToList();
        return [.. skills.Select((skill, k) => (Skill: skill, Detonation: TrapsPoe2.Of(GemOf(skill)?.Gem.Effect.Id ?? ""), Cell: TrapsPoe2.Beside(cells[k], lying, PlayerId)))
            .Where(t => t.Detonation is not null).Select(t => (t.Skill, t.Detonation!, t.Cell))];
    }

    private bool SpendTrap(uint skillId, double now) => AttackCast(skillId, now) is { } cast && _skillCooldowns.TrySpend(skillId, CooldownOf(cast), now);

    // The traps socketed in Weaver's Trap, from left to right.
    private List<uint> SocketedTraps(uint weaver) =>
        [.. _socketedSkills.Keys.Where(id => (id & ~0xf00u) == weaver && SocketedGemOf(id)?.Gem.Is("ThrowsTrap") == true).Order()];

    // What Weaver's Trap gives the cooldowns of the traps in it.
    private int WeaverRecovery(uint skillId) => SocketedGemOf(skillId) is not null && GemOf(skillId & ~0xf00u) is { Gem.Effect.Id: TrapsPoe2.Weaver } weaver
        ? weaver.Gem.At(weaver.Level)?.Combat?.Meta?.GetValueOrDefault("base_cooldown_speed_+%") ?? 0 : 0;

    // "Base costs equal {0}% of the total base costs of all socketed skills". The fraction is cut off (ours).
    private Poe2Gems.Gem WithSocketedCost(Poe2Gems.Gem gem, int level, uint skillId)
    {
        int mana = SocketedTraps(skillId).Sum(id => SocketedGemOf(id) is { } inner ? inner.Gem.At(inner.Level)?.Combat?.Mana ?? 0 : 0)
            * (gem.Effect.Sets?[0].Stats.GetValueOrDefault("meta_skill_base_costs_equals_%_total_base_costs_from_all_socketed_skills") ?? 0) / 100;
        return gem with { Levels = [.. gem.Levels.Select(l => l.GemLevel == level && l.Combat is { } c ? l with { Combat = c with { Mana = mana } } : l)] };
    }

    private bool TrapToolInHand(Poe2Gems.Gem gem) => MainHand?.Wieldable is int hand && AttacksPoe2.WeaponAllows(gem, hand);

    private bool CanDetonateTraps(Poe2Gems.Gem gem, double now) => TrapToolInHand(gem) && _traps.Any(t => now >= t.ArmedAt);

    // The traps' skills whose last detonation was an Ambushing Detonate's.
    private readonly HashSet<uint> _detonatorAmbushes = [];

    // "If you use this Skill from Stealth, all of the detonations count as Ambushing, and gain damage from your Darkness."
    private void AmbushAs(uint trapSkill, uint? detonator)
    {
        if (detonator is uint by && Ambushes(by))
        {
            _detonatorAmbushes.Add(trapSkill);
            _ambushing.Add(trapSkill);
            if (_darknessUsed.TryGetValue(by, out int darkness)) _darknessUsed[trapSkill] = darkness;
            else _darknessUsed.Remove(trapSkill);
        }
        else if (_detonatorAmbushes.Remove(trapSkill))
        {
            _ambushing.Remove(trapSkill);
            _darknessUsed.Remove(trapSkill);
        }
    }

    private void DetonateTraps(uint skillId, Poe2Gems.Gem gem, Poe2Gems.Combat combat, double at)
    {
        int damage = gem.Effect.Stat(combat, 0, "machinations_damage_+%_final"), area = gem.Effect.Stat(combat, 0, "machinations_area_of_effect_+%_final");
        Schedule(at, t =>
        {
            var sent = new List<byte[]>();
            bool ambush = _ambushing.Contains(skillId);
            foreach (var trap in _traps.Where(x => t >= x.ArmedAt).ToList())
                if (_traps.Contains(trap)) sent.AddRange(Detonate(trap, t, damage, area, ambush ? ChainReaction(trap.SkillId) : 1, by: skillId));   // which takes it away or rearms it
            return sent;
        }, cancellable: true);
    }

    private bool CanPlan(uint skillId, Poe2Gems.Gem gem, double now)
    {
        SettlePlan(now);
        return _plan is null && TrapToolInHand(gem) && _skillCooldowns.Ready(skillId, RepeatsCooldown(skillId), now);
    }

    private void Plan(uint skillId, Poe2Gems.Gem gem, Poe2SkillKinds.Info info, Poe2Gems.Combat combat, double at)
    {
        int Stat(string name) => gem.Effect.Stat(combat, 0, name);
        double seconds = Stat("base_skill_effect_duration") / 1000.0 * GemModifiers(skillId).DurationMultiplier;
        Schedule(at, t =>
        {
            _plan = new(skillId, t, t + seconds, Stat("contingency_plan_additional_traps_to_attempt_to_throw"),
                Stat("contingency_plan_additional_max_number_of_active_traps"), Stat("contingency_plan_trap_cooldown_speed_granted_+%"));
            return [.. ShowBuff(PlayerId, info.Buff, seconds, t, skillId), .. PlanStats(_plan), .. PassiveSkillRecordsChanged()];
        }, cancellable: true);
    }

    // The buff's row carries no values (Poe2Buffs.Buff.Values 0): what it grants goes as the player's own stats.
    private IEnumerable<byte[]> PlanStats(ContingencyPlan? plan)
    {
        var bag = PassiveStatBag();
        return InstanceCombatPoe2.PlayerStatsUpdate(PlayerId,
        [
            (MoreAllowedStat, bag.GetValueOrDefault("number_of_additional_traps_allowed") + (plan?.Allowed ?? 0)),
            (TrapRecoveryStat, bag.GetValueOrDefault("placing_traps_cooldown_recovery_+%") + (plan?.Recovery ?? 0)),
            (MoreThrownStat, bag.GetValueOrDefault(MoreTrapsThrown) + (plan?.Thrown ?? 0)),
        ]);
    }

    // The buff has ended: the cooldown began then, and the traps it allowed beyond the limit go, the oldest first.
    private void SettlePlan(double now)
    {
        if (_plan is not { } p || now < p.Until) return;
        _plan = null;
        _skillCooldowns.TrySpend(p.SkillId, RepeatsCooldown(p.SkillId), p.Until);
        while (_traps.Count > TrapsAllowed(now)) _traps.RemoveAt(0);
        _stormMessages.AddRange([.. PlanStats(null), .. PassiveSkillRecordsChanged()]);
    }
}
