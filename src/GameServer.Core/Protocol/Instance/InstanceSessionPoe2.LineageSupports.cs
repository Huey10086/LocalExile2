using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the lineage and Expedition supports add beside the common rules (build 27491293; they come from the currency exchange and from
/// Expedition2Recipes, not from uncut gems). The values are the supports' own stats; where only the text has one, it is named here.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- What counts the uses: Rigwald's Ferocity, Varashta's Blessing, Uhtred's Constellation ----

    internal const string WeaponSetInUse = "weapon_set_index", SpeedInSetOne = "support_rigwald_attack_speed_+%_in_weapon_set_one",
        SpeedInSetTwo = "support_rigwald_attack_speed_+%_in_weapon_set_two";

    private readonly Dictionary<uint, int> _usedInSet = [];              // by the skill, the weapon set of its last use
    private readonly Dictionary<string, double> _commandUsedAt = [], _cooldownSkillAt = [];   // by the effect, its last use

    private int UsedInSet(uint skillId) => _usedInSet.GetValueOrDefault(skillId, _weaponSet + 1);

    // Asked for every skill's modifiers, some hundred times a tick: without an enumerator or a closure.
    private bool AskedOfSupports(string stat)
    {
        foreach (var sockets in _supports.Values)
            for (int i = 0; i < sockets.Count; i++)
                if (sockets.Values[i] is var s && s.Gem.SupportData?.At(s.Level)?.Stats.ContainsKey(stat) == true) return true;
        return false;
    }

    // "each different Skill with a Cooldown you have used": this use is one of them (as for Rising Tempest's elements).
    private void NoteUseOf(uint skillId, Poe2Gems.Gem gem, double now)
    {
        _usedInSet[skillId] = _weaponSet + 1;
        if (GemCombat(skillId) is not { } combat || GemModifiers(skillId) is not { } m) return;
        var cooldown = SkillCooldownPoe2.Of(combat, m, PlayerCooldownRecovery(), SkillCooldownPoe2.SkillStats(gem, GemOf(skillId)?.Level ?? 1));
        if (!cooldown.HasCooldown) return;
        _cooldownSkillAt[gem.Effect.Id] = now;
        Chalice(skillId, m, cooldown, now);
    }

    // ---- Tasalio's Rhythm ----

    internal const string TasalioGain = "gain_X_tasalios_perfection_on_perfect_timing";

    /// <summary>Of the text alone: "Supported Skills deal 15% more Damage for each stack", "a 50% shorter Perfect Timing window for each
    /// stack", "stacks up to 3 times". It names no time: a stack stays until a Perfect Timing fails.</summary>
    public const int TasalioMore = 15, TasalioShorter = 50, TasalioMost = 3;

    private const string TasalioBuff = "tasalio_perfection_buff";
    private int _tasalio;

    // In the one sum of perfect_timing_window_ms_+% with the support's own (inferred: the buff carries that same stat).
    private int TasalioWindow(uint skillId) => _tasalio > 0 && GemModifiers(skillId).Stat(TasalioGain) > 0 ? -TasalioShorter * _tasalio : 0;

    private IEnumerable<byte[]> TasalioOn(uint skillId, bool perfect, double now)
    {
        int before = _tasalio;
        _tasalio = perfect ? Math.Min(TasalioMost, _tasalio + GemModifiers(skillId).Stat(TasalioGain)) : 0;
        return _tasalio == before ? [] : _tasalio == 0 ? RemoveBuff(PlayerId, TasalioBuff) : ApplyBuff(PlayerId, TasalioBuff, double.PositiveInfinity, now, stacks: _tasalio);
    }

    // ---- Arakaali's Lust ----

    // The poisons on the monster, the gas clouds' and the Necrotic one with them.
    private int PoisonsOn(int i, double now) => _spellDots.Count(d => d.Monster == i && d.Until > now
        && (PlainPoison(d) || d.Key.StartsWith(GasPoison, StringComparison.Ordinal) || d.Key.StartsWith(NecroticPoison + ":", StringComparison.Ordinal)));

    // ---- Rage: Prototype Seventeen ----

    // "{0}% increased Critical Hit chance per 5 Rage", whole fives.
    private int CriticalOfRage(SkillModifiers? m) => _hitBy is null ? (m?.Stat("critical_strike_chance_+%_per_5_rage") ?? 0) * (_rage / 5) : 0;

    private IEnumerable<byte[]> LoseRageOnCritical(SkillModifiers m, double now) =>
        m.Stat("lose_%_of_maximum_rage_on_dealing_critical_strike") is > 0 and var share && _rage > 0 ? SetRage(Math.Max(0, _rage - MaximumRageLocked() * share / 100), now) : [];

    // ---- Atziri's Impatience ----

    // "Lose {0}% of maximum Life, Mana, and Energy Shield": no cost, so it never keeps the skill from its use, and no damage; it leaves
    // one point of life (inferred, as Berserk's loss).
    private IEnumerable<byte[]> LoseOnUse(uint skillId, SkillModifiers m)
    {
        if (m.Stat("lose_%_of_life_es_and_mana_when_skill_is_used") is not (> 0 and var share)) yield break;
        int life = Math.Min(_playerLife - 1, _maximumLife * share / 100), mana = Math.Min(_playerMana, _maximumMana * share / 100), shield = Math.Min(_playerEnergyShield, _maximumEnergyShield * share / 100);
        if (life > 0) { _playerLife -= life; yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife); }
        if (mana > 0) { _playerMana -= mana; yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool); }
        if (shield > 0) { _playerEnergyShield -= shield; yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool); }
    }

    // ---- Ailith's Chimes ----

    // "{0}% chance to gain a Power Charge ... per Combo expended": a roll for each.
    private void ChargesOfCombo(uint skillId, int expended, double now)
    {
        if (GemModifiers(skillId).Stat("chance_%_to_gain_a_power_charge_per_combo_spent") is not (> 0 and var chance)) return;
        int gained = Enumerable.Range(0, expended).Count(_ => Roll(chance));
        if (gained > 0) _stormMessages.AddRange(GainChargesNow(ChargeTypePoe2.Power, gained, now));
    }

    // ---- Armour: Uul-Netol's Embrace, Breachlord's Rift, Meginord's Pride ----

    // "Break Armour equal to {0}% of Chaos Damage dealt".
    private IEnumerable<byte[]> ChaosBreaks(uint skillId, int i, double chaos, double now) =>
        chaos > 0 && MonsterAlive(i) && GemModifiers(skillId).Stat("chaos_damage_%_dealt_as_armour_break") is > 0 and var share
            ? BreakArmour(skillId, i, (int)(chaos * share / 100), now) : [];

    // "Break {0}% of Armour when Freezing or Electrocuting": of its whole armour, and as any break three times that on a normal monster
    // and twice on a magic one (both inferred).
    private IEnumerable<byte[]> BreakShare(uint skillId, SkillModifiers m, int i, double now) =>
        MonsterAlive(i) && m.Stat("support_break_%_armour_on_freeze_or_electrocute") is > 0 and var share
            ? BreakArmour(skillId, i, (int)((_monsters[i].LevelStats?.Armour ?? 0) * (long)share / 100), now) : [];

    // "Hits inflict Sundered Armour on enemies with Fully Broken Armour" (InstanceSessionPoe2.WarriorWaves.cs).
    private IEnumerable<byte[]> Sunder(SkillModifiers m, int i, uint skillId, double now) =>
        m.Stat("support_hits_inflict_sundered_armour_on_hit") == 0 || !MonsterAlive(i) || !MonsterArmourFullyBroken(i, now) ? []
            : SunderArmour(i, SunderedPhysicalTaken, skillId, now);

    // ---- Rakiata's Flow, Esh's Prowess ----

    private bool _hitEmpowered;     // while an Empowered skill's hit meets the resistances

    // The client's is_empowered_spell: is_empowered_skill (0x142806420: what empowers a next skill, Align Fate's flux, an Ancestral Boost) of a cast.
    private static bool EmpoweredSpell(SpellCast c) => c.Empowered || c.Cast.FateMore != 0 || c.Cast.TempestGain != 0 || c.Cast.TempestSplits != 0;

    private bool InvertsResistance(uint skillId) => _hitEmpowered && _hitBy is null && skillId != 0
        && Roll(GemModifiers(skillId).Stat("empowered_skills_treat_enemy_resistances_as_negated_on_elemental_damage_hit_%_chance"));

    internal const string AtItsEnds = "lightning_damage_roll_always_min_or_max";

    // "only roll the minimum or maximum Damage value for Lightning Damage": each as often as the other (inferred).
    private DamagePoe2 LightningAtItsEnds(AttackUse use, int set, DamagePoe2 types, double at)
    {
        if (types.Lightning <= 0 || use.Modifiers.Stat(AtItsEnds) == 0) return types;
        var (low, high) = use.TypedOf(set) is { } typed ? (typed.Minimum.Lightning, typed.Maximum.Lightning) : (use.Hand.Low.Lightning, (double)use.Hand.High.Lightning);
        double rolled = low + (Math.Max(low, high) - low) * at;
        return rolled <= 0 ? types : types with { Lightning = types.Lightning * (CombatRandom.NextDouble() < 0.5 ? low : high) / rolled };
    }
}
