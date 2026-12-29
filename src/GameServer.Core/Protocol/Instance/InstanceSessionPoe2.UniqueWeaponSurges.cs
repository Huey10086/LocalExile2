using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Surges that a unique weapon gives itself (KeywordPopups Surge, ChaosSurge): Spire of Ire's Chaotic Surge and Double Vision's Gemini
/// Surge. "Elemental Surges are consumed when you use a non-Melee Projectile Attack to suffuse the Projectiles fired by that Attack,
/// causing them to trigger a Surging Blast when they reach the end of their flight ... Surges last 15 seconds ... are not carried over
/// if you weapon swap. Projectiles which Split or Fork do not gain the benefits of Surges."
/// One Surge suffuses one projectile: a published correction of the game says that no more projectiles gain it than there are stacks.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Each kind: the skill of ItemSkills it is of, the stat set of its blast, the buff that counts it.
    private static class SurgeKinds
    {
        public static readonly (int Skill, int Set, string Buff)[] All = [(ChaoticSurge, 0, "instilling_chaos"), (GeminiSurge, 0, "instilling_cold"), (GeminiSurge, 1, "instilling_fire")];
    }

    private const int ChaoticSurge = 4, GeminiSurge = 5, ColdSurge = 1, FireSurge = 2;
    internal readonly (int Count, double Until)[] _weaponSurges = new (int, double)[3];
    private bool _fireSurgeNext;

    /// <summary>The Chaos, Cold and Fire Surges the weapon has.</summary>
    public (int Chaos, int Cold, int Fire) Surges(double now)
    {
        lock (_lock) return (SurgesOf(0, now), SurgesOf(ColdSurge, now), SurgesOf(FireSurge, now));
    }

    private int SurgesOf(int kind, double now) => now < _weaponSurges[kind].Until ? _weaponSurges[kind].Count : 0;

    // The skill triggers and the weapon gains so many of the kind, up to maximum_number_of_instilling_stacks; all of the kind last from
    // the newest on (ours, as the infusions').
    private IEnumerable<byte[]> GainWeaponSurges(int kind, int amount, double now)
    {
        var sent = new List<byte[]>();
        var (skill, set, buff) = SurgeKinds.All[kind];
        if (amount <= 0 || TriggerItemSkill(skill, -1, now, sent) is null || ItemSkill(skill)?.Gem.Effect.Sets is not [var main, ..]) return sent;
        int count = Math.Min(main.Stats.GetValueOrDefault("maximum_number_of_instilling_stacks", int.MaxValue), SurgesOf(kind, now) + amount);
        double seconds = main.Stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0;
        _weaponSurges[kind] = (count, now + seconds);
        sent.AddRange(ApplyBuff(PlayerId, buff, seconds, now, ItemSkillId(skill), stacks: count));
        return sent;
    }

    // "When you Consume a Charge Trigger Chaotic Surge to gain {0} Chaos Surges": for each charge (ours: of several at once).
    private IEnumerable<byte[]> SurgesOfCharges(int consumed, double now) =>
        MainHandLocal("gain_X_instilling_chaos_when_any_charge_is_consumed") is > 0 and var each ? GainWeaponSurges(0, each * consumed, now) : [];

    // "When you Reload, triggers Gemini Surge to alternately gain {0} Cold Surges or {1} Fire Surges": cold first, as the text has it.
    private void SurgesOfReload(double at)
    {
        if (MainHandLocal("trigger_reload_infusion_on_reload") == 0) return;
        Schedule(at, t =>
        {
            int kind = _fireSurgeNext ? FireSurge : ColdSurge;
            _fireSurgeNext = !_fireSurgeNext;
            return GainWeaponSurges(kind, MainHandLocal(kind == FireSurge ? "gain_X_instilling_fire_on_reload" : "gain_X_instilling_cold_on_reload"), t);
        });
    }

    // The attack's projectiles from `first` on take the Surges there are, one each, at most
    // surge_can_apply_to_X_number_of_projectiles_per_skill_use of them a use (Gemini Surge: 1).
    private void Suffuse(Poe2Gems.Gem gem, int first, double now)
    {
        if (!gem.Is("Projectile") || IsMelee(gem)) return;
        for (int kind = 0; kind < SurgeKinds.All.Length; kind++)
        {
            int has = SurgesOf(kind, now);
            if (has == 0) continue;
            var (skill, _, buff) = SurgeKinds.All[kind];
            int most = ItemSkill(skill)?.Gem.Effect.Sets?[0].Stats.GetValueOrDefault("surge_can_apply_to_X_number_of_projectiles_per_skill_use") is > 0 and var limit ? limit : int.MaxValue;
            int taken = 0;
            for (int p = first; p < _skillProjectiles.Count && taken < Math.Min(has, most); p++, taken++) (_skillProjectiles[p].Surges ??= []).Add(kind);
            if (taken == 0) continue;
            _weaponSurges[kind].Count = has - taken;
            _stormMessages.AddRange(has > taken ? ApplyBuff(PlayerId, buff, _weaponSurges[kind].Until - now, now, ItemSkillId(skill), stacks: has - taken) : RemoveBuff(PlayerId, buff));
        }
    }

    // The Surging Blast of each kind at the end of its flight.
    private IEnumerable<byte[]> WeaponSurgingBlasts(SkillProjectile p, (int X, int Y) at, double now)
    {
        foreach (int kind in p.Surges ?? [])
        {
            var (skill, set, _) = SurgeKinds.All[kind];
            if (ItemSkill(skill) is null || ItemAttack(skill, now) is not { } use) continue;
            foreach (var m in AttackArea(use, set, at, AreaCells(use.Value(0, "active_skill_base_area_of_effect_radius") * use.Modifiers.RadiusMultiplier), now)) yield return m;
        }
    }

    // Another weapon has none of them.
    private IEnumerable<byte[]> WeaponSurgeTick(double now)
    {
        for (int kind = 0; kind < _weaponSurges.Length; kind++)
            if (_weaponSurges[kind].Count > 0 && (now >= _weaponSurges[kind].Until || ItemSkill(SurgeKinds.All[kind].Skill) is null))
            {
                bool swapped = now < _weaponSurges[kind].Until;
                _weaponSurges[kind] = default;
                if (swapped) foreach (var m in RemoveBuff(PlayerId, SurgeKinds.All[kind].Buff)) yield return m;
            }
    }

    // ---- Bloodstone Lances ------------------------------------------------------------------------------------------

    /// <summary>"Spear Skills inflict a Bloodstone Lance on Hit, up to a maximum of 30 on each target".</summary>
    public const int MostBloodstoneLances = 30;
    private readonly Dictionary<int, int> _lances = [];

    /// <summary>The Bloodstone Lances in the i-th monster. They do nothing by themselves; Shattering Spite takes them.</summary>
    public int BloodstoneLances(int i) { lock (_lock) return _lances.GetValueOrDefault(i); }

    private IEnumerable<byte[]> LanceOnHit(int i, IReadOnlyDictionary<string, int> s, uint skillId, double now)
    {
        if (S(s, "spear_skills_inflict_bloodstone_lance_on_hit") == 0 || GemOf(skillId)?.Gem is not { } gem || !OnlyWith(gem, 17) || _lances.GetValueOrDefault(i) >= MostBloodstoneLances) return [];
        return ApplyBuff(MonsterId(i), "bloodstone_lance", double.PositiveInfinity, now, skillId, stacks: _lances[i] = _lances.GetValueOrDefault(i) + 1);
    }
}
