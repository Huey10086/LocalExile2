using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Pinned monsters (KeywordPopups Pinned; Agents/docs/poe2-gem-mechanics.md, "Pin"): a fourth bar beside heavy stun, freeze and
/// electrocute (client 0x14221bd00). A full one holds the monster in its place for <see cref="Poe2AilmentConstants.PinSeconds"/>:
/// it does not move, is not knocked back and does not evade, but acts. Becoming pinned light-stuns it.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>GameConstants PinThresholdModifier and PinModifierDuration (rows 48, 49).</summary>
    public const double PinThresholdModifier = 500, PinModifierSeconds = 13;

    /// <summary>The light stun of a hit that pins and neither heavy-stuns nor freezes (0x14221bfff: 300 ms at least).</summary>
    public const double PinLightStunSeconds = 0.3;

    private const string PinInsteadOfStun = "support_pin_buildup_pin_instead_of_stun";

    // What the pin of a skill's supports does beside holding: Breaking Pin's armour break, Sitting Duck, Pin II.
    internal sealed record Pinning(double Until, int ArmourBreak, int PhysicalTaken, int CriticalChance);

    internal readonly Dictionary<int, Bar> _pinBars = [];
    private readonly Dictionary<int, Pinning> _pinned = [];

    /// <summary>Whether the i-th monster is pinned at <paramref name="now"/>.</summary>
    public bool MonsterPinned(int i, double now) { lock (_lock) return PinOf(i, now) is not null; }

    /// <summary>The i-th monster's pin build-up as a share of its threshold.</summary>
    public double MonsterPinShare(int i) { lock (_lock) return _pinBars.TryGetValue(i, out var bar) ? bar.Value / PinThreshold(i) : 0; }

    internal Pinning? PinOf(int i, double now) => _pinned.GetValueOrDefault(i) is { } p && now < p.Until ? p : null;

    internal double PinThreshold(int i) => StunBar ? MonsterBarThreshold(i) : Math.Max(1, (int)_monsters[i].Object.Life);

    // The physical share of the hit being given, when its parts are known (as _stunHitMelee); else by its elements, each alike.
    private double? _hitPhysicalShare;
    // The cold part (InstanceSessionPoe2.Stun.cs), told and null as the physical one.
    private double? _hitColdShare;

    // The pin build-up of a hit of the player's skill on the i-th monster. `stunMore`: what the hit's stun is multiplied by (its
    // physical and melee parts, the player's and the supports' modifiers), which counts with the Pin support alone (0x1427e90b5).
    private IEnumerable<byte[]> PinMonster(int i, int damage, double stunMore, double now, bool critical)
    {
        if (_hitBy is not null || _hitSourceSet || _lastHitSkill.GetValueOrDefault(i) is not (not 0 and var skillId)) return [];
        var bag = SkillStatBag(skillId);
        int S(string id) => bag.GetValueOrDefault(id);
        // virtual_physical_damage_can_pin and its like: cannot_pin takes every one of them away.
        bool all = S("base_all_damage_can_pin") != 0 || _hitAllPins || BagStat("all_projectile_damage_can_pin") != 0 && HittingGem(skillId)?.Effect.Is("Projectile") == true
            || _tribute.Stacks > 0 && now < _tribute.Until && GemOf(skillId)?.Gem.Effect.Is("Spell") == true;      // Tribute of Beidat
        // Only the physical part of this spell critical builds Pin. A later hit must not inherit the previous roll.
        bool spellCrit = critical && BagStat("physical_spell_damage_can_pin_on_critical_hit") != 0 && HittingGem(skillId)?.Effect.Is("Spell") == true;
        if (S("cannot_pin") != 0 || NeverImmobilises || !all && !spellCrit && S("support_pin_physical_damage_can_pin") == 0 && S("base_physical_damage_can_pin") == 0
            && CombatStatsLocked(now).GetValueOrDefault("base_physical_damage_can_pin") == 0) return [];
        if (PinOf(i, now) is not null || MonsterModStat(i, "base_cannot_be_pinned") != 0 || MonsterModStat(i, "cannot_be_pinned") != 0) return [];
        double physical = _hitPhysicalShare ?? Poe2MonsterModEffects.Types(_playerHitElements).Average(t => t == Poe2DamageType.Physical ? 1.0 : 0);
        double pins = damage * (all ? 1 : physical) * (1 + S("support_pin_pin_buildup_+%_final") / 100.0)
            * (1 + S("active_skill_pins_as_though_dealt_damage_+%_final") / 100.0);      // Bone Cage
        if (S(PinInsteadOfStun) != 0) pins *= stunMore;
        // combined_physical_spell_hit_damage_pin_multiplier_+%_including_final and its like: the pin's own and the immobilisation's in one
        // sum; with the Pin support the latter is in what the stun is multiplied by.
        // The gem's own pin increase is in that sum too (0x1427e8f10).
        if (CombatStatsLocked(now) is var own)
            pins *= Math.Max(0, 1 + (S("hit_damage_pin_multiplier_+%") + own.GetValueOrDefault("hit_damage_pin_multiplier_+%") + (S(PinInsteadOfStun) != 0 ? 0 : own.GetValueOrDefault("hit_damage_immobilisation_multiplier_+%") + _hitImmobilisation + AddedAgainst(i, "hit_damage_immobilisation_multiplier_+%", now) + AmbushBuildup(skillId))) / 100.0);
        if (S(PinInsteadOfStun) == 0) pins *= ImmobilisationMore() * MarkedImmobilisation(i, now);
        if (pins <= 0) return [];
        StampBuildup(i, HitBuildupPoe2.Pin, pins / MonsterBarThreshold(i), now);
        double threshold = PinThreshold(i) * ImmobilisesAt;
        var bar = _pinBars.TryGetValue(i, out var had) ? had : _pinBars[i] = new Bar();
        if (!bar.Add(pins * Poe2AilmentConstants.PinDamageScale / ThresholdModifiersOf(i).Factor(now), threshold, now, MarkedFrom(i, now))) return [];
        ThresholdModifiersOf(i).Add(PinThresholdModifier, PinModifierSeconds, now);
        double seconds = Poe2AilmentConstants.PinSeconds * Longer("pin_duration_+%") * (1 + S("support_pin_pin_duration_+%_final") / 100.0)
            * (1 + S("support_pinned_pin_duration_+%_final") / 100.0);      // 0x5b46: each its own factor
        return PinNow(i, skillId, seconds, new Pinning(0, S("pinned_enemies_take_X_armour_break_when_hit"), S("pinned_enemies_have_physical_damage_taken_+%"),
            S("pinned_enemies_have_enemy_critical_strike_chance_+%_against_self")), now);
    }

    // The pin itself, once the bar is full.
    internal IEnumerable<byte[]> PinNow(int i, uint skillId, double seconds, Pinning pin, double now)
    {
        _pinned[i] = pin with { Until = now + seconds };
        if (MonsterPacified(i, now)) return [.. Pin(i, seconds, skillId, now), .. HoldCurses(i, seconds, now), .. ApplyBuff(MonsterId(i), "pacify", seconds, now, skillId), .. CombatFrenzyCharge(now), .. ScreamAtPinned(i, now), .. OnImmobilised(i, now), .. SkillsOnImmobilising(i, now)];
        return [.. Pin(i, seconds, skillId, now), .. HoldCurses(i, seconds, now), .. CombatFrenzyCharge(now), .. ScreamAtPinned(i, now), .. OnImmobilised(i, now), .. SkillsOnImmobilising(i, now)];
    }

    // Pin II: "{0}% increased chance to be Critically Hit" while pinned: one more increase of the attacker's (inferred: the
    // client only knows that the stat is there, 0x1427ac6b8).
    private int PinCriticalIncrease(int i, double now) => PinOf(i, now)?.CriticalChance ?? 0;

    private IEnumerable<byte[]> Pin(int i, double seconds, uint skillId, double now)
    {
        if (i < _monsterStates.Length)
        {
            var walk = _monsterStates[i].Walk;
            if (walk.Stop(now) is { } stop) yield return SendWalk(MonsterId(i), walk, stop, now);
            walk.HeldUntil = now + seconds;     // it acts, but does not move
        }
        foreach (var m in ApplyBuff(MonsterId(i), "pinned", seconds, now, skillId)) yield return m;
        _pins.Add(now);
        var poise = PoiseOf(i);
        if (poise.HeavyStunned(now) || IsMonsterFrozen(i, now)) yield break;
        // Right Where We Want Them, "Pinned enemies cannot perform actions".
        double until = now + (BagStat("pin_stops_enemies") != 0 ? seconds : PinLightStunSeconds);
        if (until <= poise.StunnedUntil) yield break;
        (poise.StunnedUntil, poise.Heavy) = (until, false);
        _stunnedBy[i] = HitSource(i);
        if (i < _monsterStates.Length)
        {
            var s = _monsterStates[i];
            (s.Hit, s.Curse) = (null, null);
            (s.FreeAt, s.NextDecision) = (Math.Max(s.FreeAt, until), Math.Max(s.NextDecision, until));
        }
        if (StunMessages) foreach (var m in ShowStun(MonsterId(i), StunPoe2.Outcome.Light, PinLightStunSeconds, now)) yield return m;
    }

    // Breaking Pin: "Pinned inflicted by Supported Skills also causes Hits against enemies to Break {0} Armour": whoever hits it.
    private IEnumerable<byte[]> BreakPinned(int i, Pinning? before, double now) =>
        before is { ArmourBreak: > 0 and var armour } && MonsterAlive(i) ? BreakArmour(_lastHitSkill.GetValueOrDefault(i), i, armour, now) : [];

    // A skill consumes the pin: it is over at once, and the monster may walk again.
    private IEnumerable<byte[]> ConsumePin(int i)
    {
        if (_pinned.Remove(i) && i < _monsterStates.Length) _monsterStates[i].Walk.HeldUntil = double.NegativeInfinity;
        return RemoveBuff(MonsterId(i), "pinned");
    }

    private void ForgetPin(int i)
    {
        _pinBars.Remove(i);
        if (_pinned.Remove(i) && i < _monsterStates.Length) _monsterStates[i].Walk.HeldUntil = double.NegativeInfinity;
    }
}
