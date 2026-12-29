using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The totems that use socketed skills (build 27491293; ActiveSkills, meta_gem_stat_descriptions.csd, KeywordPopups Totem: "their skills
/// benefit from your stats").
/// <list type="bullet">
/// <item>Spell Totem: consumes 3 Power or Endurance Charges; each Power Charge gives its spells 20 % more damage, each Endurance Charge the
/// totem 20 % more life and duration. Socketed: spells of the type Totemable without a cooldown or a condition; 25 % less cast speed.</item>
/// <item>Ancestral Warrior Totem: consumes 3 Endurance Charges; "conjures a spirit warrior every 150% of socketed Attack time", which uses the
/// socketed mace skill once; at most ten of these totems.</item>
/// </list>
/// The totem's type has parent_pays_for_me: the player pays what its skills cost, and without the mana it waits
/// (InstanceSessionPoe2.TotemCosts.cs).
/// Its AI (Metadata/Monsters/Totems/MetaTotem.ais) is not in the bundles. Inferred: it takes the nearest enemy in range it can see, the
/// socketed skills in turn, and the effect comes at ContactPoint of the time; Power Charges are taken before Endurance Charges; its hits
/// are the player's; a warrior stands its weapon's reach before the enemy, on the totem's side. Earthquake uses the same
/// ground and aftershock as the player's cast. Other follow-ups and what the client shows of the warrior's skills remain unverified.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SpellTotemEffect = "SummonMetaTotemSpellTotemPlayer",
        AncestralTotem = "AncestralWarriorTotemPlayer";

    private sealed class MetaTotem(uint id, uint skill, double damageMore)
    {
        public uint Id { get; } = id;
        public uint Skill { get; } = skill;
        public double DamageMore { get; } = damageMore;
        public double Next;
        public int Turn;
    }

    private readonly List<MetaTotem> _metaTotems = [];

    /// <summary>ActionTypes HASH16 of MetaAncestralTotem, and the totem's row in SkillTotemVariations (SkillTotemId 15, skin 0).</summary>
    public const ushort AncestralTotemAction = 0x6feb, AncestralTotemLook = 16;

    // The placing by the player's own cast of this sequence. The client fades the Ancestral Warrior Totem's look in only when it is told
    // which object it belongs to (0x141780c80).
    private IEnumerable<byte[]> BuildMetaTotem(uint skillId, (int X, int Y) cell, int power, int endurance, ushort sequence, double now)
    {
        int standing = _metaTotems.Count;
        var sent = PlaceMetaTotem(skillId, cell, power, endurance, now).ToList();
        if (Untried.Contains(AncestralTotemShown) && _metaTotems.Count > standing && GemOf(skillId)?.Gem.Effect.Id == AncestralTotem)
            sent.Add(InstanceSkillsPoe2.DetachedAction(PlayerId, AncestralTotemAction, skillId, sequence, InstanceSkillsPoe2.FirstDetachedClone,
                InstanceSkillsPoe2.TotemLookData(_metaTotems[^1].Id, AncestralTotemLook)));
        return sent;
    }

    private static bool IsMetaTotem(string effect) => effect is SpellTotemEffect or AncestralTotem;

    // Whether it counts to the limit of what the skill summons. "Totem Limit is shared between different types of Totem by default"
    // (KeywordPopups Totem); inferred: the Ancestral Warrior Totem, with a limit of its own (non_modifiable_totem_limit), stands apart.
    private bool SharesLimit(Minion m, uint skillId, bool totem) => m.SkillId == skillId
        || totem && m.TotemRadius > 0 && !OwnTotemLimit(skillId) && !OwnTotemLimit(m.SkillId);

    private bool OwnTotemLimit(uint skillId) => GemOf(skillId)?.Gem.Effect.Sets?[0].Stats.ContainsKey("non_modifiable_totem_limit") == true;

    // The socketed skills the totem can use (its support's allowed and excluded ActiveSkillTypes), by socket.
    private List<uint> TotemSkills(uint metaSkill)
    {
        string? totem = GemOf(metaSkill)?.Gem.Effect.Id;
        bool Fits(Poe2Gems.Effect e) => !e.Is("Meta") && !e.Is("HasUsageCondition") && !e.Is("Triggered") && !e.Is("Persistent") && !e.Is("UsedByProxy")
            && e.Is("Totemable") && !e.Is("Cooldown") && (totem == SpellTotemEffect ? e.Is("Spell") : e.Is("Attack") && !e.Is("Channel"));
        return [.. _socketedSkills.Keys.Where(id => (id & ~0xf00u) == metaSkill && SocketedGemOf(id)?.Gem.Effect is { } e && Fits(e)).Order()];
    }

    // "Spells Cast by Totems have {0}% increased Cast Speed", "Attacks used by Totems have {0}% increased Attack Speed": beside the skill's
    // other increases (skill_used_by_totem in intermediary_combined_cast_speed_+% and the attack speed's sum, Poe2OffenceConditions100).
    private int TotemSpeed(SkillModifiers m, bool attack) => TotemStat(m, attack ? "totem_skill_attack_speed_+%" : "totem_skill_cast_speed_+%") + TotemStat(m, "totem_skill_skill_speed_+%");

    // What it makes of the time the skill takes the player.
    private double TotemTime(SkillModifiers m, bool attack)
    {
        int increase = attack ? m.AttackSpeedIncrease : m.CastSpeedIncrease;
        return Math.Max(0.01, 1 + increase / 100.0) / Math.Max(0.01, 1 + (increase + TotemSpeed(m, attack)) / 100.0);
    }

    // A socketed spell's record for the totem, which the client times its cast with.
    private GrantedSkillPoe2 AtTotemSpeed(uint id)
    {
        var record = _socketedSkills[id];
        if (SocketedGemOf(id)?.Gem.Effect.Is("Attack") != false || record.SkillStats is not { } stats || TotemSpeed(GemModifiers(id), attack: false) is not (not 0 and var more)) return record;
        int own = stats.Where(s => s.Item1 == InstanceGemsPoe2.CombinedCastSpeedStat).Sum(s => s.Item2);
        return record with { SkillStats = [.. stats.Where(s => s.Item1 != InstanceGemsPoe2.CombinedCastSpeedStat).Append((InstanceGemsPoe2.CombinedCastSpeedStat, own + more)).OrderBy(s => s.Item1)] };
    }

    private int MetaTotemStat(uint metaSkill, string stat) => GemOf(metaSkill)?.Gem.MetaStats.GetValueOrDefault(stat) ?? 0;

    // The totem's own cooldown.
    private SkillCooldownPoe2 MetaTotemCooldown(uint skillId, double now) =>
        _player.Skills?.FirstOrDefault(s => s.Id == skillId) is { } record && GemOf(skillId) is { } gem
            ? CooldownOf(CastOf(record, gem.Gem.Effect.Id, 0, null, (0, 0), now, repeat: false, null)) : SkillCooldownPoe2.None;

    // Whether the totem can be placed now, and with what: the charges are gone when it can. Its cooldown: UseSkillKind.
    private bool ReadyMetaTotem(uint skillId, double now, List<byte[]> sent, out int power, out int endurance)
    {
        (power, endurance) = (0, 0);
        if (GemOf(skillId) is not { } gem) return false;
        var cooldown = MetaTotemCooldown(skillId, now);
        if (!_skillCooldowns.Ready(skillId, cooldown, now)) return false;
        // Ancestral Bond: "No cost or Charge requirement for placing Totems".
        var stats = Keystone(AncestralBond) ? null : gem.Gem.Effect.Sets?[0].Stats;
        int only = stats?.GetValueOrDefault("active_skill_requires_X_endurance_charges") ?? 0, needed = only + (stats?.GetValueOrDefault("active_skill_requires_X_power_or_endurance_charges") ?? 0);
        if ((only > 0 ? 0 : _charges.Count(ChargeTypePoe2.Power, now)) + _charges.Count(ChargeTypePoe2.Endurance, now) < needed) return false;
        if (!SpendMana(skillId, out var spent)) return false;
        sent.AddRange(spent);
        if (needed > only) sent.AddRange(ConsumeCharges(ChargeTypePoe2.Power, needed, now, out power, GemModifiers(skillId).Stat(KeepsCharges)));
        if (needed > power) sent.AddRange(ConsumeCharges(ChargeTypePoe2.Endurance, needed - power, now, out endurance, GemModifiers(skillId).Stat(KeepsCharges)));
        return true;
    }

    private IEnumerable<byte[]> PlaceMetaTotem(uint skillId, (int X, int Y) cell, int power, int endurance, double now)
    {
        if (_playerLife <= 0 || SkillKind(skillId) is not { Info.Variety: { } variety } kind || SkillMinionType(variety, kind.Combat) is not { } type) yield break;
        var stats = kind.Gem.Effect.Sets?[0].Stats ?? new Dictionary<string, int>();
        var m = GemModifiers(skillId);
        double Per(string stat, int charges) => 1 + stats.GetValueOrDefault(stat) * charges / 100.0;
        type = type with { Object = type.Object with { Life = (uint)Math.Round(type.Object.Life * Per("spell_totem_maximum_life_+%_final_per_endurance_charge_consumed", endurance)
            * (100 + m.Stat("support_totem_life_+%_final")) / 100.0, MidpointRounding.AwayFromZero), Skills = [.. TotemSkills(skillId).Select(AtTotemSpeed)] } };
        int duration = SupportMechanicsPoe2.ScaleMs(stats.GetValueOrDefault("base_totem_duration", DefaultTotemMs), Math.Max(0, 100 + TotemStat(m, "totem_duration_+%") + m.DurationIncrease) / 100.0
            * m.DurationMore * Per("spell_totem_totem_duration_+%_final_per_endurance_charge_consumed", endurance));
        double range = stats.GetValueOrDefault("base_totem_range") * (100 + TotemStat(m, "totem_range_+%")) / 100.0;
        _totemAt = now;
        foreach (var msg in RageFor("gain_x_rage_when_you_summon_a_totem", now)) yield return msg;
        int limit = TotemLimit(m, kind.Combat, kind.Gem, kind.Gem.Effect.Sets is [var main, ..] ? main : null);     // the passives' too (Spell Totem)
        if (stats.GetValueOrDefault("non_modifiable_totem_limit") is > 0 and var most) limit = most;
        int leaving = Math.Max(0, _minions.Count(t => SharesLimit(t, skillId, totem: true)) + 1 - limit);
        if (TotemSpirit > 0 && SpiritReserved + (1 - leaving) * TotemSpirit > SpiritMaximum) yield break;
        uint id = 0;
        foreach (var msg in SpawnMinion(type, cell, duration / 1000.0, skillId, limit, now, t =>
            { (t.TotemRadius, t.TotemRange, t.Supports) = (range, range, m); id = t.Id; }, totem: true)) yield return msg;
        _metaTotems.Add(new(id, skillId, Per("spell_totem_damage_+%_final_per_power_charge_consumed", power)) { Next = now + MinionRiseSeconds });
    }

    private IEnumerable<byte[]> MetaTotemTick(double now)
    {
        for (int k = _metaTotems.Count - 1; k >= 0; k--)
        {
            var totem = _metaTotems[k];
            if (FindMinion(totem.Id) is not { Life: > 0 } body || now >= body.Expires) { _metaTotems.RemoveAt(k); continue; }
            if (now < totem.Next || TotemSkills(totem.Skill) is not { Count: > 0 } skills) continue;
            var at = MinionCell(body, now);
            var open = ShotOpen();
            int target = Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && Distance(at, MonsterCell(i, now)) <= body.TotemRange
                && (open is null || GridPath.Clear(open, at, MonsterCell(i, now)))).DefaultIfEmpty(-1).MinBy(i => i < 0 ? 0 : Distance(at, MonsterCell(i, now)));
            if (target < 0) continue;
            for (int n = 0; n < skills.Count; n++)
            {
                uint id = skills[(totem.Turn + n) % skills.Count];
                if (UseTotemSkill(totem, body, id, target, at, now) is not { } sent) continue;
                totem.Turn = (totem.Turn + n + 1) % skills.Count;
                foreach (var msg in sent) yield return msg;
                break;
            }
        }
    }

    // One use of a socketed skill by the totem; null when it cannot now.
    private List<byte[]>? UseTotemSkill(MetaTotem totem, Minion body, uint id, int target, (int X, int Y) at, double now)
    {
        if (!_socketedSkills.TryGetValue(id, out var record) || SocketedGemOf(id) is not { } inner) return null;
        var aimed = MonsterCell(target, now);
        var cast = CastOf(record, inner.Gem.Effect.Id, 0, MonsterId(target), (0, 0), now, repeat: false, null, origin: at) with
            { Sequence = NextActionSequence(totem.Id), ByTotem = true };
        double seconds;
        if (inner.Gem.Effect.Is("Attack"))
        {
            if (cast.Combat is not { Hits: { Count: > 0 } hits } combat || AttackPoe2.Of(record) is not { } weapon || AttacksPoe2.ShapeOf(inner.Gem, combat) is not { } shape
                || shape is AttackShapePoe2.Ammo or AttackShapePoe2.Rain || !AttacksPoe2.WeaponAllows(inner.Gem, WieldedClass()) || !SpendMana(id, out var paid, TotemUseCost(id))) return null;
            seconds = PlayerAttackClock(id, weapon, combat, cast.Sequence).Seconds * TotemTime(GemModifiers(id), attack: true);
            var use = Overgrew(WithPlayerDamage(new AttackUse(id, inner.Gem, combat, weapon, GemModifiers(id), false) { ByTotem = true }, now) with { Sequence = cast.Sequence, Actor = totem.Id }, body);
            StrikeFor(use, inner.Gem, combat, hits, weapon, shape, target, at, now, seconds);
            totem.Next = now + seconds * (100 + kindStats().GetValueOrDefault("ancestral_warrior_totem_total_use_time_%_as_idle_after_animation")) / 100.0;
            return [Started(), .. paid];

            IReadOnlyDictionary<string, int> kindStats() => GemOf(totem.Skill)?.Gem.Effect.Sets?[0].Stats ?? new Dictionary<string, int>();
        }
        if (OffenceDamage(cast, now) is { } typed) cast = cast with { TypedDamage = typed };
        cast = cast with { DamageMore = cast.DamageMore * totem.DamageMore, MoreBeforeSupports = (cast.MoreBeforeSupports ?? cast.DamageMore) * totem.DamageMore };
        if (SpellDefOf(cast) is not { Main: { } main } def || Distance(at, aimed) > SpellActionRange(def) || !SpendMana(id, out var spent, TotemUseCost(id))) return null;
        def = SupportMechanicsPoe2.WithDuration(def, cast.DurationMore);
        seconds = Math.Max(0.05, cast.Seconds * TotemTime(ModifiersOf(cast), attack: false)) * 100 / (100 + MetaTotemStat(totem.Skill, "support_spell_totem_cast_speed_+%_final"));
        var (more, area) = SpellSupports(cast);
        var spell = new SpellCast(cast, def, more, area);
        Schedule(now + seconds * ContactPoint, t =>
        {
            var to = MonsterAlive(target) ? MonsterCell(target, t) : aimed;
            var leaves = spell with { Cast = cast with { Aim = (to.X - at.X, to.Y - at.Y), Monster = MonsterAlive(target) ? target : null } };
            return FindMinion(totem.Id) is { Life: > 0 } ? SpellLands(leaves, main, at, to, t) : [];
        });
        totem.Next = now + seconds;
        return [Started(), .. spent];

        byte[] Started() => InstanceSkillsPoe2.ActionStarted(totem.Id, at.X, at.Y, aimed.X, aimed.Y, id, MonsterActionFlags, MonsterId(target), cast.Sequence);
    }

    // One attack of a warrior or visage in the player's place, from its weapon's reach before the enemy on the side of `side`
    // (a projectile from `side` itself): its hits at the shares of the time that an attack without a known clip has.
    private void StrikeFor(AttackUse use, Poe2Gems.Gem gem, Poe2Gems.Combat combat, IReadOnlyList<Poe2Gems.Hit> hits, AttackPoe2 weapon, AttackShapePoe2 shape,
        int target, (int X, int Y) side, double now, double seconds)
    {
        var aimed = MonsterCell(target, now);
        double contact = now + seconds * ContactPoint;
        if (shape == AttackShapePoe2.Projectile) { ShootFrom(use.Actor ?? PlayerId, side, use, gem, combat, aimed, now, contact, seconds); return; }
        var stands = Toward(aimed, (side.X - aimed.X, side.Y - aimed.Y), Math.Min(Distance(side, aimed), weapon.Range / UnitsPerCell));
        var way = (X: aimed.X - stands.X, Y: aimed.Y - stands.Y);
        if (shape == AttackShapePoe2.Slam && (AddCascade(use, stands, way, contact) || AddFissure(use, stands, way, contact) || AddFissures(use, stands, way, 0, contact))) return;
        for (int k = 0; k < hits.Count; k++)
        {
            var (hit, set) = (hits[k], use.SetOfHit(k));
            var (min, max) = use.Damage(set, hit.Multiplier);
            bool quake = use.ByTotem && k == 0 && use.Count > 1 && use.Id(1) == EarthquakeAftershock;
            Schedule(HitTime(null, k, hits.Count, now, seconds, gem.Effect.Id), t =>
            {
                if (hit.Radius <= 0) return MonsterAlive(target) ? StrikeOf(t) : [];
                double radius = SetRadius(use, set);
                if (use.Overgrown && use.Gem.Effect.Is("Slam") && Chance(OvergrownAftershockChance))
                    ScheduleAftershock(use, new SkillHit(t, aimed, null, radius, false, min, max, hit.Stun, null, 0, Use: use, Set: set), aimed, t + AftershockDelayMs / 1000.0);
                return [.. AttackArea(use, set, aimed, radius, t), .. quake ? AttackFollowUps(use, aimed, null, way, t) : []];
            });

            IEnumerable<byte[]> StrikeOf(double t)
            {
                var beside = use.Overgrown ? SplashOf(use, [target], t) : [];
                return [.. HitMonster(target, min, max, hit.Stun, stands, melee: false, t, use, set), .. beside.SelectMany(i => HitMonster(i, min, max, hit.Stun, stands, melee: false, t, use, set))];
            }
        }
    }
}
