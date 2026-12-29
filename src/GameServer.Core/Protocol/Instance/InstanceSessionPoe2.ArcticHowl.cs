using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Arctic Howl, the werewolf's warcry (action WolfWarcry). Its text: "damages enemies and Freezes Primed enemies. If an enemy
/// is Frozen or a Frozen enemy is Hit, this Skill Empowers your attacks with added Cold damage, causes Empowered Slams to
/// create Chilled Ground, and grants your Allies added Cold damage" (flags <c>has_freeze_cull</c>,
/// <c>wolf_warcry_apply_effect_on_freeze</c>, <c>global_knockback</c>).
/// <list type="bullet">
/// <item>The cold values are the level's (<c>wolf_warcry_empowered_attack_cold_damage_*_per_5_power_up_to_cap</c>,
/// <c>wolf_warcry_buff_cold_damage_*</c>), taken once whatever the power: the client copies them to the action as they are
/// (0x141dc4680 to 0x141dc4709) and arctic_howl.csd shows them with no "per Power".</item>
/// <item>The chilled ground lasts <c>base_secondary_skill_effect_duration</c> (4 s; the csd's "Chilled Ground duration") and
/// covers the slam's own area (our reading).</item>
/// <item>The hit's own freeze buildup is −100 % (<c>active_skill_hit_damage_freeze_multiplier_+%_final</c>): it freezes only
/// what is primed.</item>
/// </list>
/// Not here: the change of shape itself, and the allies' share for minions that shoot or cast (which of their skills are
/// attacks is not in the exported data).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string WolfWarcryBuff = "wolf_warcry_buff";

    // What the attacks the last warcry empowers add as cold, and how long the chilled ground of the slams among them lasts.
    private (int Minimum, int Maximum) _empowerCold;
    private double _empowerChillsSeconds;

    // The cold the allies' attacks add, until when.
    private (int Minimum, int Maximum, double Until) _allyCold;
    private int _allyFreeze;     // "Buff grants Allies {0}% increased Freeze buildup" (arctic_howl.csd; the gem's quality), as long as the cold

    /// <summary>Whether the i-th monster is primed for freeze (KeywordPopups PrimedFreeze: its buildup past its rarity's share).</summary>
    public bool MonsterPrimedForFreeze(int i, double now)
    {
        lock (_lock)
        {
            if (IsMonsterFrozen(i, now)) return false;
            double share;
            if (StunBar)
            {
                if (!_freezeBars.TryGetValue(i, out var bar)) return false;
                bar.Decay(MonsterBarThreshold(i), now);
                share = bar.Value / MonsterBarThreshold(i);
            }
            else
            {
                var a = SpellAilmentOf(i);
                share = now - a.BuildupAt > FreezeBuildupSeconds ? 0 : a.Buildup / MonsterAilmentThreshold(i);
            }
            return share >= StunPoe2.PrimedShare(_monsters[i].Object.Rarity);
        }
    }

    // Primed for freeze: frozen at once, whatever the hit.
    private IEnumerable<byte[]> FreezePrimed(int i, uint skillId, double now)
    {
        if (!MonsterPrimedForFreeze(i, now)) yield break;
        foreach (var m in FreezeNow(i, skillId, now)) yield return m;
    }

    internal IEnumerable<byte[]> FreezeNow(int i, uint skillId, double now)
    {
        if (!MonsterTargetable(i, now) || ConsumedLately(i, "frozen", now)) yield break;
        _freezeBars.Remove(i);
        SpellAilmentOf(i).Buildup = 0;
        ThresholdModifiersOf(i).Add(Poe2AilmentConstants.FreezeThresholdModifier, Poe2AilmentConstants.FreezeModifierSeconds, now);
        double frozen = FreezeLasts(skillId, i, now);
        SpellFreeze(i, now + frozen);
        foreach (var m in ApplyBuff(MonsterId(i), "frozen", frozen, now, skillId)) yield return m;
        foreach (var m in CombatFrenzyCharge(now)) yield return m;
        GainEnergy(EnergyOnFreeze, PowerOf(i), skillId, i, now);
        foreach (var m in AfterInflicted(skillId, GemModifiers(skillId), i, ignited: false, froze: true, false, false, now)) yield return m;
    }

    // The howl over the monsters in range: its hits, and whether it empowers.
    private (List<byte[]> Sent, bool Empowers) Howl(uint skillId, Poe2Gems.Gem gem, Poe2Gems.Combat c, IReadOnlyList<int> monsters, double now)
    {
        var sent = new List<byte[]>();
        bool empowers = false;
        var from = Walk.Cell(now);
        var stats = gem.Effect.Sets?[0];
        var modifiers = GemModifiers(skillId);
        foreach (int i in monsters)
        {
            if (!MonsterAlive(i)) continue;
            empowers |= FrozenForSkills(i, now);
            var rolled = KindRoll(skillId, c, Poe2DamageType.Cold, i, now);
            var to = MonsterCell(i, now);
            short? push = stats?.Flags.Contains("global_knockback") != true || RefusesPush(i, now) ? null : (short)0;
            byte angle = InstanceSkillsPoe2.HitAngle(to.X - from.X, to.Y - from.Y);
            NoteHitSkill(i, skillId);
            sent.Add(TrackHit(InstanceSkillsPoe2.ActionHit(PlayerId, MonsterId(i), InstanceSkillsPoe2.SpellChaosHitFlags,
                angle, sequence: null, knockback: push), i, now));
            if (push is short percent)
            {
                PushMonster(i, angle, percent, now);
                KnockedBack(i, skillId, now);
            }
            int before = _monsterLife[i];
            var was = LookBefore(i, now);
            sent.AddRange(HitWith(ElementsOf(rolled, Poe2SkillKinds.Element.Cold), null, () => DamageMonster(i, rolled.Sum(r => r.Amount), now)));
            TraceKindHit(i, gem.Effect.Id, from, rolled, before, now);
            if (!MonsterTargetable(i, now)) continue;   // killed, or a boss that it beat
            sent.AddRange(WarcryHit(skillId, i, was, rolled, now));
            sent.AddRange(ApplyHitAilments(skillId, id => stats?.Stats.GetValueOrDefault(id) ?? 0, flag => stats?.Flags.Contains(flag) == true,
                new SkillModifiers(), i, rolled, now, attack: false));
            if (stats?.Flags.Contains("has_freeze_cull") == true) sent.AddRange(FreezePrimed(i, skillId, now));
            empowers |= FrozenForSkills(i, now);
        }
        return (sent, empowers);
    }

    private IEnumerable<byte[]> HowlEmpowers(Poe2Gems.Gem gem, Poe2Gems.Combat c, double now)
    {
        int Level(string id) => c.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats?.GetValueOrDefault(id) ?? 0;
        _empowerCold = (Level("wolf_warcry_empowered_attack_cold_damage_min_per_5_power_up_to_cap"), Level("wolf_warcry_empowered_attack_cold_damage_max_per_5_power_up_to_cap"));
        _empowerChillsSeconds = c.Stat("base_secondary_skill_effect_duration") / 1000.0;
        double seconds = c.Stat("base_skill_effect_duration") / 1000.0;
        _allyCold = (Level("wolf_warcry_buff_cold_damage_min_per_5_power_up_to_cap"), Level("wolf_warcry_buff_cold_damage_max_per_5_power_up_to_cap"), now + seconds);
        _allyFreeze = gem.Effect.Own(c, 0, "wolf_warcry_buff_freeze_buildup_+%") ?? 0;
        foreach (var minion in _minions) foreach (var m in ShowBuff(minion.Id, WolfWarcryBuff, seconds, now)) yield return m;
    }

    // An empowered slam landed: its area is chilled ground for a while.
    private IEnumerable<byte[]> SlamLeavesChill(AttackUse use, (int X, int Y) centre, double radius, double now) =>
        GroundEffectsEnabled && use.ChillsSeconds > 0 && use.Gem.Effect.Is("Slam")
            ? AddGround(new("ChilledGround", 0, centre, radius, use.ChillsSeconds, Hostile: false, Dot: [], Key: $"slam:{use.SkillId}"), now) : [];

    // The cold a minion's melee attack adds to a hit on the i-th monster.
    private IEnumerable<byte[]> AllyCold(Minion m, int i, double now)
    {
        if (now >= _allyCold.Until || _allyCold.Maximum <= 0 || m.Monster.Attack?.Projectile is not null || !MonsterAlive(i)) yield break;
        int cold = _random.Next(_allyCold.Minimum, Math.Max(_allyCold.Minimum, _allyCold.Maximum) + 1);
        int dealt = Math.Max(1, (int)Math.Round(cold * MinionDamageMore(m, now), MidpointRounding.AwayFromZero));
        int before = _monsterLife[i];
        foreach (var msg in HitWith(Poe2SkillKinds.Element.Cold, m, () => DamageMonster(i, dealt, now))) yield return msg;
        TraceParts(i, DamagePoe2.Of(DamageType.Cold, dealt), false);
        TraceMinionHit(m, i, before, now);
        if (MonsterTargetable(i, now)) foreach (var msg in AllyChillsAndFreezes(m, i, dealt, dealt, now)) yield return msg;
    }
}
