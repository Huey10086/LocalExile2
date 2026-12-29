using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Intimidate, a debuff on monsters (KeywordPopups Intimidate, buff <c>intimidated</c>: <c>base_damage_taken_+%</c> 10,
/// <c>damage_+%</c> −10), and what the warcry of that name gives the melee attacks it empowers: their hits set off
/// TriggeredIntimidateShockwavePlayer round the monster struck, at most
/// <c>insulting_cry_max_triggered_shockwaves_per_action</c> (5) for one attack.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>KeywordPopups Intimidate: "10% increased damage taken and 10% reduced damage dealt".</summary>
    public const int IntimidatePercent = 10;

    /// <summary>"has a default duration of 4 seconds".</summary>
    public const double IntimidateSeconds = 4;

    private const string IntimidatedBuff = "intimidated", IntimidateShockwaveEffect = "TriggeredIntimidateShockwavePlayer";

    private readonly Dictionary<int, double> _intimidated = [];
    private readonly Dictionary<int, int> _intimidatedBy = [];      // percent, both halves

    // The last warcry's shockwaves: whose they are and how many one attack sets off; and how many the current attack may still.
    private (uint Skill, int PerAction)? _empowerShockwaves;
    private int _shockwavesLeft;
    private readonly HashSet<int> _shockwaved = [];         // whom this use has struck already

    /// <summary>Whether the i-th monster is intimidated.</summary>
    public bool MonsterIntimidated(int i, double now) => _intimidated.TryGetValue(i, out double until) && now < until;

    // What the i-th monster takes through "increased damage taken", all of it one sum: a shock, Intimidate, Jagged Ground, Easy Target, the passive
    // "Enemies you Electrocute have 20% increased Damage taken" and, for the physical part of a hit, a fully broken armour, an open
    // wound and Sitting Duck's pin. Predator's Mark is one of the sum too.
    private double MonsterDamageTaken(int i, double now, bool physicalHit = false) => MonsterShockFactor(i, now) + JaggedTaken(i, now) + _hitEasyTarget / 100.0
        + (TakenForAilments(i, now) + CursedTaken(i, now) + PreyTaken(i, now) + HolyflameTaken(i, now) + (_stunHitMelee && now < _snaredUntil.GetValueOrDefault(i) ? SnaredMeleeTaken : 0) + IntimidatedPercent(i, now)
            + (MonsterMarked(i, now) ? S(CombatStatsLocked(now), "marked_enemy_damage_taken_+%") : 0)     // "Enemies you Mark take {0}% increased Damage"
            + (MonsterElectrocuted(i, now) ? S(CombatStatsLocked(now), "electrocuted_enemy_damage_taken_+%") : 0)
            + (physicalHit ? (MonsterArmourFullyBroken(i, now) ? BrokenArmourTaken() : 0) + SunderedTaken(i, now) + MonsterPhysicalTaken(i, now) : 0)) / 100.0;

    // What `more` percent of increased damage taken make beside the ones of MonsterDamageTaken, by which DamageMonster multiplies after
    // this: they are one sum (virtual_*_damage_taken_+% 0x1427765c0 and its like), so a shock of 20 % and Withered's 50 % are 1.7.
    private double AlsoTaken(int i, double now, double more)
    {
        double taken = MonsterDamageTaken(i, now);
        return (taken + more / 100) / taken;
    }

    private int IntimidatedPercent(int i, double now) => MonsterIntimidated(i, now) ? _intimidatedBy.GetValueOrDefault(i, IntimidatePercent) : 0;

    internal IEnumerable<byte[]> IntimidateMonster(int i, double seconds, double now, bool boosted = false)
    {
        // virtual_intimidate_effect_+% (0x1427cb8c0): one sum with "increased effect of Intimidate inflicted by Boosted Skills".
        var own = Poe2PassiveStats.Enabled ? PassiveStatBag() : null;
        int effect = own is null ? 0 : S(own, "base_intimidate_effect_+%") + (boosted ? S(own, "effect_of_initimidate_applied_by_boosted_skills_+%") : 0);
        _intimidatedBy[i] = Math.Clamp((int)Math.Round(IntimidatePercent * (1 + effect / 100.0), MidpointRounding.AwayFromZero), 0, 100);
        _intimidated[i] = Math.Max(_intimidated.GetValueOrDefault(i), now + seconds);
        return ShowBuff(MonsterId(i), IntimidatedBuff, _intimidated[i] - now, now);
    }

    // Debilitate (KeywordPopups Debilitate, buff `debilitate`): "20% reduced movement speed and 10% reduced damage dealt. Unless
    // specified, Debilitate lasts 1 second"; the buff's two stats are finals.
    public const int DebilitateMovePercent = 20, DebilitateDamagePercent = 10;
    public const double DebilitateSeconds = 1;
    private readonly Dictionary<int, double> _debilitated = [];
    /// <summary>Whether the i-th monster is debilitated.</summary>
    public bool MonsterDebilitated(int i, double now) => _debilitated.TryGetValue(i, out double until) && now < until;
    private double DebilitatedMove(int i, double now) => MonsterDebilitated(i, now) ? 1 - DebilitateMovePercent / 100.0 * MonsterSlowShare(i) : 1;
    private double DebilitatedDamage(int i, double now) => MonsterDebilitated(i, now) ? 1 - DebilitateDamagePercent / 100.0 : 1;

    private IEnumerable<byte[]> DebilitateMonster(int i, double seconds, double now)
    {
        _debilitated[i] = Math.Max(_debilitated.GetValueOrDefault(i), now + seconds);
        return ShowBuff(MonsterId(i), "debilitate", _debilitated[i] - now, now);
    }

    private static bool IsMelee(Poe2Gems.Gem gem) => gem.Effect.Is("Melee");

    /// <summary>Whether an area of an attack (a slam's, a shockwave's) hits as melee where the client says so: Rage, the stun of melee hits
    /// (<c>Game_POE2_AREA_MELEE=0</c>: only the blow itself does).</summary>
    public static bool AreaMelee { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_AREA_MELEE") != "0";

    // The client's attack_is_melee (0x142707ab0): by the stat set's own word, else an attack of a melee weapon that is no projectile.
    private bool MeleeOf(AttackUse? use, int set)
    {
        if (!AreaMelee || use is null) return false;
        var told = new Dictionary<string, int>();
        World.Poe2SkillFlags.Apply(told, use.Gem.Effect.Types, use.FlagsOf(set), (use.OffHand ? OffHandWeapon?.Wieldable : null) ?? MainHandClass);
        return told["attack_is_melee"] != 0;
    }

    // An empowered melee attack hit the i-th monster: "on up to the first 5 enemies Hit", so a second hit of the same enemy gives none
    // (inferred: the Japanese text counts hits).
    private IEnumerable<byte[]> EmpoweredShockwave(uint skillId, int i, double now)
    {
        if (!_empoweredUse || _shockwavesLeft <= 0 || _hitBy is not null || skillId != _empoweredSkill || _empowerShockwaves is not { } wave
            || GemOf(wave.Skill) is not { } g || SecondEffect(wave.Skill, IntimidateShockwaveEffect) is not { } shockwave
            || TriggeredUse(wave.Skill, shockwave, now) is not { } use || !_shockwaved.Add(i)) yield break;
        _shockwavesLeft--;
        var at = MonsterCell(i, now);
        foreach (var m in ShowTriggered(wave.Skill, shockwave, at)) yield return m;
        foreach (var m in AttackArea(use, 0, at, SetRadius(use, 0), now)) yield return m;
    }

    private (uint Id, uint Row, int Radius)? _shockwaveShown;

    // The client's action draws it at its target place, by the area radius of its skill's record (TriggeredInsultingCryShockwave:
    // 0x141e2e280); its data would be an angle in degrees (0x141e2e200), 0 without.
    private IEnumerable<byte[]> ShowTriggered(uint skill, Poe2Gems.Gem triggered, (int X, int Y) at, (int X, int Y)? start = null)
    {
        if (FurtherRecord(skill, triggered) is not var (record, radius)) yield break;
        if (_shockwaveShown != (record.Id, record.EffectsPerLevelRow, radius))
        {
            _shockwaveShown = (record.Id, record.EffectsPerLevelRow, radius);
            yield return SkillsUpdate([record]);
        }
        yield return InstanceSkillsPoe2.TriggeredAction(PlayerId, record.Id, NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags, start: start);
    }
}
