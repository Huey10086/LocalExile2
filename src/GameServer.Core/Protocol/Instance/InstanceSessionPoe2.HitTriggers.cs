using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What a hit sets off or does beyond its damage (client build 27491293):
/// <list type="bullet">
/// <item>Living Lightning (supports SupportLivingLightningPlayer, ...Two): a lightning hit of the supported skill summons a
/// Living Lightning (GrantedEffects TriggeredLivingLightningAttackPlayer...: cooldown, stored uses, duration and limit from
/// gems.json "triggered"). It uses Living Bolt at the supported skill's level: for an attack LivingLightningZapAttack... with the
/// player's weapon, for a spell LivingLightningZapSpell... (summoned by TriggeredLivingLightningSpellPlayer...) with its own damage. The client's action (0x141d51900) beams through the target and on to number_of_chains more, each
/// living_lightning_beam_attack_time_ms + 100 ms after the last, and ends where the last one is; after
/// living_lightning_maximum_number_of_attacks bolts it is gone.</item>
/// <item>Gale Force (TriggeredWindDancerPlayer): the hit that spends Wind Dancer's stages releases it, more damage, area and
/// knockback with each.</item>
/// <item>Knockback (global_knockback, <see cref="Poe2Knockback"/>): the client pushes the target by the action hit's flag
/// and distance; the server's monster goes to the same place.</item>
/// <item>Maim (maim_on_hit_%): 30 % slower movement and 15 % reduced evasion for 4 seconds (the client's keyword text).</item>
/// </list>
/// The supports of a skill support what its supports trigger too, unless they exclude the type SkillGrantedBySupport.
/// Ours, not in the data: a Living Lightning appears at the monster struck.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The Living Lightning support, the gale, knockback and Maim: on unless <c>Game_POE2_HIT_TRIGGERS=0</c>.</summary>
    public static bool HitTriggers { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HIT_TRIGGERS") != "0";

    private const string TriggersBolts = "supported_skill_triggers_living_lightning_on_dealing_lightning_damage",
        GaleEffect = "TriggeredWindDancerPlayer", LightningFlag = "is_source_of_chaining_lightning_damage";

    /// <summary>The Living Lightning's MonsterVarieties id.</summary>
    public const string LivingLightningVariety = "Metadata/Monsters/Monsters/LivingLightningPlayerSummoned";

    public const int MaimMovePercent = 30, MaimEvasionPercent = 15, MaimSeconds = 4;

    /// <summary>The rolls of Maim: their own, so that the damage rolls do not move.</summary>
    public Random MaimRandom { get; set; } = new(505);

    // Living Lightning's own state: the bolt it uses, how many it has left.
    // `spell`: what hits, when the bolt is a spell; the use then has only its supports and stats.
    internal sealed class Bolts(AttackUse use, double seconds, int left, SpellCast? spell = null)
    {
        public AttackUse Use { get; } = use;
        public SpellCast? Spell { get; } = spell;
        public double Seconds { get; } = seconds;
        public int Left = left;
    }

    // When each support's stored uses are all back.
    private readonly Dictionary<uint, double> _boltsFull = [];

    // The effects of the Living Lightning support in a gem: the summon's and the bolt's, or null.
    private (Poe2Gems.Gem Summon, Poe2Gems.Gem Bolt)? LivingLightningOf(uint skillId)
    {
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        if (slot >= InstanceGemsPoe2.GemSlotCount || GemOf(skillId) is not { } g) return null;
        foreach (var (gem, _) in SupportsPoe2.Compatible(g.Gem, SupportsOf((byte)slot)))
        {
            string tier = gem.Effect.Id switch { "SupportLivingLightningPlayer" => "", "SupportLivingLightningPlayerTwo" => "Two", _ => "-" };
            string kind = g.Gem.Effect.Is("Spell") ? "Spell" : "Attack";
            if (tier != "-" && GemModifiers(skillId).Stat(TriggersBolts) > 0 && _gemTable.Triggered($"TriggeredLivingLightning{kind}Player{tier}") is { } summon
                && _gemTable.Triggered($"LivingLightningZap{kind}{tier}") is { } bolt) return (summon, bolt);
        }
        return null;
    }

    // The Living Lightning types of the socketed gems: registered on entering.
    private IEnumerable<Poe2Monster> LivingLightningTypes()
    {
        if (!HitTriggers) yield break;
        foreach (byte slot in _gems.Keys.ToList())
        {
            if ((LivingLightningOf(InstanceGemsPoe2.GemSkillId(slot))
                ?? (_gems[slot].Gem.Effect.Id == ConduitEffect && _gemTable?.Triggered(LivingConduitEffect) is { } conduit && _gemTable.Triggered(LivingConduitBolt) is { } bolts
                    ? (conduit, bolts) : null)) is { } effects && LivingLightningType(effects.Bolt, _gems[slot].Level) is { } type) yield return type;
        }
    }

    private readonly Dictionary<(int Level, string Bolt, int GemLevel), Poe2Monster> _lightningTypes = [];

    // The type at the player's level, with the bolt of the gem's level in its skill list: made when first needed, as the support, the
    // gem's level and the player's can change after entering.
    private Poe2Monster? LivingLightningType(Poe2Gems.Gem bolt, int gemLevel)
    {
        var key = (Math.Clamp((int)_level, 1, 100), bolt.Effect.Id, gemLevel);
        if (_lightningTypes.TryGetValue(key, out var made)) return made;
        if (MinionOf?.Invoke(LivingLightningVariety, (byte)key.Item1) is not { } type) return null;
        return _lightningTypes[key] = type with { Object = type.Object with { Skills = [.. type.Object.Skills ?? [], BoltRecord(bolt, gemLevel)] } };
    }

    /// <summary>The Actor skill id of a Living Lightning's bolt, past its variety's own.</summary>
    public const uint BoltSkillId = ActorSkillsPoe2.FirstSkillId + 0x20;

    private static GrantedSkillPoe2 BoltRecord(Poe2Gems.Gem bolt, int level)
    {
        var rows = bolt.At(level) ?? bolt.Levels[^1];
        var keys = Poe2SkillStatKeys.ByName;
        var stats = new List<(uint, int)>();
        foreach (string id in new[] { "number_of_chains", "living_lightning_beam_attack_time_ms" })
            if (keys.TryGetValue(id, out uint key) && bolt.Effect.Sets?[0].Stats.GetValueOrDefault(id) is { } v and not 0) stats.Add((key, v));
        return new(BoltSkillId, rows.EffectsPerLevelRow, rows.StatSetRows[0], null, SkillStats: stats);
    }

    private readonly Dictionary<(string Effect, int Quality, bool Further), Poe2Gems.Gem?> _secondEffects = [];

    /// <summary>Whether everything a gem triggers has the gem's quality (57 of the triggered effects have quality stats of their own), and the second
    /// kind of it with Advanced Thaumaturgy: env <c>Game_POE2_TRIGGERED_QUALITY</c>, on unless "0". Off: only what asks <see cref="SecondEffect(uint, string)"/>.</summary>
    public static bool TriggeredQuality { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_TRIGGERED_QUALITY") != "0";

    // What a gem triggers, as good as the gem; what has a quality already, and the gem's own skill, stay as they are.
    private Poe2Gems.Gem AsGoodAs(Poe2Gems.Gem gem, Poe2Gems.Gem triggered) =>
        TriggeredQuality && triggered.Quality == 0 && gem.Quality > 0 && ReferenceEquals(_gemTable?.Triggered(triggered.Effect.Id), triggered)
            ? SecondEffect(gem, triggered.Effect.Id) ?? triggered : triggered;

    // A gem's second effect at the quality of the gem: GrantedEffectQualityStats has rows of its own for these (Gale Force, the nova of
    // Iron Ward, Blink ...), whose gem has no other quality stat; the further ones too when the gem has them (Freezing Trap's radius).
    private Poe2Gems.Gem? SecondEffect(uint skillId, string effect) => SecondEffect(GemOf(skillId)?.Gem, effect);

    private Poe2Gems.Gem? SecondEffect(Poe2Gems.Gem? gem, string effect)
    {
        var key = (effect, gem?.Quality ?? 0, TriggeredQuality && gem?.FurtherQuality == true);
        return _secondEffects.TryGetValue(key, out var made) ? made : _secondEffects[key] = _gemTable.Triggered(effect)?.WithQuality(key.Item2, key.Item3);
    }

    // The use of a skill that a socketed gem or its support triggers: at the gem's level, with the gem's supports.
    // `deals`: the weapon damage of one that has none of its own (Mana Flare).
    private AttackUse? TriggeredUse(uint skillId, Poe2Gems.Gem triggered, double now, int infused = 0, bool shade = false,
        (string Type, int Amount)? deals = null, IReadOnlyDictionary<string, int>? added = null, Func<AttackUse, AttackUse>? with = null)
    {
        if (GemOf(skillId) is not { } g || RecordOf(skillId) is not { } record) return null;
        if ((AttackPoe2.Of(record) ?? HandAttack()) is not { } weapon) return null;
        triggered = AsGoodAs(g.Gem, triggered);
        var supports = SupportsOf(g.Slot);
        var modifiers = SupportsPoe2.Modifiers(triggered, supports, SkillPlayerStats());
        var combat = InstanceGemsPoe2.SupportedCombat(triggered, g.Level, supports, SkillPlayerStats());
        if (deals is var (type, amount) && combat?.Sets is { Count: > 0 } sets)
            combat = combat with { Sets = [sets[0] with { Weapon = new Dictionary<string, (int, int)> { [type] = (amount, amount) }, Critical = Math.Max(sets[0].Critical, sets[0].SpellCritical), OwnShare = false }, .. sets.Skip(1)] };
        var use = new AttackUse(skillId, triggered, combat, weapon, modifiers, false) { Added = added, Infused = infused, WithShades = shade };
        if (QuenchTriggering && g.Gem.Effect.Id == triggered.Effect.Id) use = use with { ColdGain = QuenchCold(skillId) };     // a channelled use of its own (Blade Plunge)
        return WithPlayerDamage(with?.Invoke(use) ?? use, now);
    }

    // A skill's record, a socketed one's too.
    private GrantedSkillPoe2? RecordOf(uint skillId) => _player.Skills?.FirstOrDefault(s => s.Id == skillId) ?? _socketedSkills.GetValueOrDefault(skillId);

    private AttackPoe2? HandAttack() => _player.Skills?.FirstOrDefault(s => s.Id == Poe2StartingSkills.PunchId) is { } hand ? AttackPoe2.Of(hand) : null;

    // After a hit, an attack's or a spell's, that dealt lightning damage.
    private IEnumerable<byte[]> SummonLivingLightning(uint skillId, int struck, double now)
    {
        if (!HitTriggers || LivingLightningOf(skillId) is not { } effects
            || GemOf(skillId) is not { } g || effects.Summon.At(g.Level)?.Combat is not { } summon) return [];
        int uses = Math.Max(1, summon.Uses);
        double each = summon.CooldownMs / 1000.0, full = Math.Max(now, _boltsFull.GetValueOrDefault(skillId));
        if (full - now > each * (uses - 1) + 1e-9) return [];
        if (LivingLightningType(effects.Bolt, g.Level) is not { } type
            || TriggeredUse(skillId, effects.Bolt, now) is not { } bolt) return [];
        SpellCast? spell = null;
        if (effects.Bolt.Effect.Is("Spell") && (spell = TriggeredSpell(skillId, effects.Bolt, MonsterCell(struck, now), now)) is not { Def.Main: not null }) return [];
        _boltsFull[skillId] = full + each;
        int attacks = effects.Summon.Effect.Sets?[0].Stats.GetValueOrDefault("living_lightning_maximum_number_of_attacks") ?? 0;
        double seconds = spell is not null ? ActionSeconds(effects.Bolt.Effect, spell.Cast.Combat, null) : PlayerAttackClock(skillId, HandAttack() ?? bolt.Weapon, bolt.Combat).Seconds;
        var modifiers = SupportsPoe2.Modifiers(effects.Summon, SupportsOf((byte)InstanceGemsPoe2.SlotOf(skillId & ~0xf00u)), SkillPlayerStats());
        return SpawnMinion(type, MonsterCell(struck, now), summon.Stat("base_skill_effect_duration") / 1000.0 * modifiers.DurationMultiplier, skillId,
            summon.Stat("base_number_of_living_lightning_allowed"), now, m => (m.Untargetable, m.Bolts) = (true, new Bolts(bolt, seconds, attacks, spell)));
    }

    // The Living Lightning's attack: the client's beam to the target and on, the server's hits along it.
    private IEnumerable<byte[]> ThrowBolt(Minion m, Bolts bolts, (int X, int Y) at, int target, double now)
    {
        var use = bolts.Use;
        bolts.Left--;
        int chains = ProjectileContinuationPoe2.BeamChains(use.Modifiers, use.Value(0, "number_of_chains"));
        double hop = use.Value(0, "living_lightning_beam_attack_time_ms") / 1000.0, step = hop + 0.1;
        double radius = SwingReach(m, m.Monster.Attack!);
        var monsters = new HashSet<int> { target };
        var rods = new HashSet<GroundRod>();
        var (min, max) = use.Damage(0);
        m.FreeAt = now + Math.Max(bolts.Seconds, step * (chains + 1));
        if (bolts.Left <= 0) m.Expires = Math.Min(m.Expires, now + step * (chains + 1));

        IEnumerable<byte[]> Hop((GroundRod? Rod, int Monster, (int X, int Y) Cell) to, (int X, int Y) from, int left, double t)
        {
            if (!_minions.Contains(m)) yield break;
            if (to.Rod is { } rod) ChargeRod(rod, use, t, "beam");
            else
            {
                if (_monsterLife[to.Monster] > 0) to.Cell = MonsterCell(to.Monster, t);
                foreach (var msg in bolts.Spell is { } spell ? SpellHit(spell with { Cast = spell.Cast with { By = m.Id } }, spell.Def.Main!, to.Monster, from, t)
                    : HitMonster(to.Monster, min, max, 0, from, melee: true, t, use, 0, by: m.Id)) yield return msg;
            }
            m.Walk.Place(to.Cell, t);
            if (left <= 0 || BeamTargets(to.Cell, radius, 1, monsters, rods, t) is not [var next]) yield break;
            if (next.Rod is { } r) rods.Add(r); else monsters.Add(next.Monster);
            Schedule(t + step, u => Hop(next, to.Cell, left - 1, u));
        }
        var cell = MonsterCell(target, now);
        Schedule(now + hop, t => Hop((null, target, cell), at, chains, t));
        yield return InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, cell.X, cell.Y, BoltSkillId, MonsterActionFlags, MonsterId(target), NextActionSequence(m.Id));
    }

    // The player was Hit with `stages` of Wind Dancer: Gale Force round the player.
    private IEnumerable<byte[]> ReleaseGale(int stages, double now)
    {
        if (!HitTriggers || SocketedSkill(WindDancerEffect) is not uint skill || SecondEffect(skill, GaleEffect) is not { } gale
            || TriggeredUse(skill, gale, now) is not { } use || !AttacksPoe2.WeaponAllows(gale, WieldedClass())) return [];
        double more = 1 + stages * use.Value(0, "wind_dancer_damage_+%_final_per_stage") / 100.0;
        double area = 1 + stages * use.Value(0, "wind_dancer_area_of_effect_+%_final_per_stage") / 100.0;
        use = Weaker(use, more) with { KnockbackMore = 1 + stages * use.Value(0, "wind_dancer_knockback_+%_final_per_stage") / 100.0 };
        var at = Walk.Cell(now);
        return ShowGale(skill, gale, stages, at).Concat(AttackArea(use, 0, at, SetRadius(use, 0) * Math.Sqrt(area), now));
    }

    /// <summary>The default of each session's <see cref="GaleAction"/> (env Game_POE2_GALE_ACTION=0 turns it off).</summary>
    public static bool GaleActionDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GALE_ACTION") != "0";

    /// <summary>Whether the client is told to run Gale Force, which draws it (not seen in a real client yet).</summary>
    public bool GaleAction { get; set; } = GaleActionDefault;

    private (uint Id, uint Row, int Radius)? _galeShown;

    // The client's TriggeredWindDancer action draws the wave: it reads the stages from the triggered action's data
    // (0x141fe1250) and the area from its skill's stats (0x141fe12e0, 0x1417c1640). The skill is a further one of Wind
    // Dancer's gem (InstanceGemsPoe2.GemSkillId: bits 12 to 15), so the Actor gets its record before the first use.
    private IEnumerable<byte[]> ShowGale(uint skill, Poe2Gems.Gem gale, int stages, (int X, int Y) at)
    {
        if (!GaleAction || FurtherRecord(skill, gale) is not var (record, radius)) yield break;
        if (_galeShown != (record.Id, record.EffectsPerLevelRow, radius))
        {
            _galeShown = (record.Id, record.EffectsPerLevelRow, radius);
            yield return SkillsUpdate([record]);
        }
        yield return InstanceSkillsPoe2.TriggeredAction(PlayerId, record.Id, NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags, data: [stages]);
    }

    /// <summary>The default of each session's <see cref="SupportActions"/> (env Game_POE2_SUPPORT_ACTIONS=0 turns it off).</summary>
    public static bool SupportActionsDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SUPPORT_ACTIONS") != "0";

    /// <summary>Whether the client is told to run what Crater, Brambleslam and Stomping Ground trigger, which draws it. Its own Actor
    /// triggers nothing itself (ClientActor 0x143ac4370 +0x220 returns false; so in 1.0.1, 0x143ae00d8, and +0x228). Not seen in a real client yet.</summary>
    public bool SupportActions { get; set; } = SupportActionsDefault;

    // Which further skill of the gem each is: 1 is a gem's own second skill, and one skill may have all three supports.
    private const int CraterSkill = 2, BrambleSkill = 3, StompSkill = 4;

    /// <summary>disable_skill_repeats. The client's action takes its number of repeats (+0x3f8) as it is made (0x141d78030): the constructor's
    /// argument, which each of these actions' factories gives as 0 (0x14161e741, 0x1416b731c, 0x141d5333f, 0x141e7270f), and then
    /// spell_repeat_count or attack_repeat_count of the skill (0x141d7b010). Their calculators (0x14277b760, 0x14277b4a0) add
    /// skill_repeat_count, which an Echoing Shrine gives the player, and are 0 with this stat, which nothing else reads. The server
    /// carries each of these skills out once.</summary>
    internal static uint DisableRepeatsStat => 0x37b9u;

    private readonly Dictionary<uint, (uint Row, int Radius)> _supportSkillsShown = [];

    // The client's action of a skill that a support triggers, at its place, with its record before the first one. The sequence goes with
    // it: the client seeds its rolls with it, so the server rolls with the same.
    private List<byte[]> ShowSupportAction(uint skill, Poe2Gems.Gem triggered, int further, ushort sequence, (int X, int Y) at, IReadOnlyList<int>? data = null)
    {
        if (!SupportActions || FurtherRecord(skill, triggered, further) is not var (record, radius)) return [];
        var sent = new List<byte[]>();
        if (_supportSkillsShown.GetValueOrDefault(record.Id) != (record.EffectsPerLevelRow, radius))
        {
            _supportSkillsShown[record.Id] = (record.EffectsPerLevelRow, radius);
            sent.Add(SkillsUpdate([record with { SkillStats = [.. record.SkillStats ?? [], (DisableRepeatsStat, 1)] }]));
        }
        sent.Add(InstanceSkillsPoe2.TriggeredAction(PlayerId, record.Id, sequence, at.X, at.Y, TriggeredPartFlags, data: data));
        return sent;
    }

    // The Actor's record of a skill that this gem's skill sets off, a further one of the gem, with its area's radius.
    private (GrantedSkillPoe2 Record, int Radius)? FurtherRecord(uint skill, Poe2Gems.Gem triggered, int further = 1)
    {
        uint slot = InstanceGemsPoe2.SlotOf(skill & ~0xf00u);     // a socketed skill has its meta gem's
        if (!InstanceGemsPoe2.LocationSkillIds || slot >= InstanceGemsPoe2.GemSlotCount || GemOf(skill) is not { } g) return null;
        if (InstanceGemsPoe2.Skill(triggered, g.Level, (int)slot, HandOf(_player.Skills), SupportsOf((byte)slot), playerRecoveryPercent: PlayerCooldownRecovery(), playerStats: SkillPlayerStats()) is not { } record) return null;
        var modifiers = SupportsPoe2.Modifiers(triggered, SupportsOf((byte)slot), SkillPlayerStats());
        int radius = SkillModifiers.Radius(triggered.Effect.Sets?[0].Stats.GetValueOrDefault("active_skill_base_area_of_effect_radius") ?? 0, modifiers.RadiusMultiplier);
        return (record with
        {
            Id = skill | (uint)further << 12, Supports = null,
            SkillStats = [.. (record.SkillStats ?? []).Where(s => s.Key != InstanceGemsPoe2.AreaRadiusStat), (InstanceGemsPoe2.AreaRadiusStat, radius)],
        }, radius);
    }

    private int WieldedClass() => _player.Skills?.FirstOrDefault(s => s.Id == Poe2StartingSkills.PunchId) is { } hand ? AttackPoe2.WieldableOf(hand) : 0;

    // The distance percent of a hit that knocks the i-th monster back, null when it does not.
    // "Knocks Back Enemies on Hit" of the weapon that strikes.
    private bool WeaponKnocksBack => StrikingHandLocal("local_knockback") != 0;

    private short? KnockbackOf(AttackUse? use, int set, int i, (double X, double Y) from) => use is null ? null
        : use.Has(set, CannotKnockback) ? null
        : KnockbackOf(s => use.Value(set, s), use.Has(set, "global_knockback") || WeaponKnocksBack || LeapPushes(use, set, i, from)
            || LastAttackCritical && MainHandBase?.Wieldable == 16 && S(CombatStatsLocked(observationTime), "knockback_on_crit_with_quarterstaff") != 0, use.Modifiers, i, from, use.KnockbackMore);

    private const string CannotKnockback = "cannot_knockback";

    // The same of an attack's or a spell's own stats, its supports' and where it hits from. The distance's part is the client's
    // (0x141c139e0 and 0x141d0b960, the same sum; neither stops at the limit): from generic_knockback_+%_final_at_min_distance to ..._at_max_distance by the squared distance over the
    // squared generic_knockback_distance_limit in cells, which grows with the area; with no such values the limit does nothing.
    private short? KnockbackOf(Func<string, int> own, bool knocks, SkillModifiers m, int i, (double X, double Y) from, double more = 1, double? radius = null, bool players = true)
    {
        knocks |= m.SkillTypes.Contains("Area") && Roll(PassiveStatBag().GetValueOrDefault("area_skill_knockback_chance_%"));
        knocks |= HasBuff(MonsterId(i), "bleeding", observationTime) && Roll(PassiveStatBag().GetValueOrDefault("knockback_chance_%_against_bleeding_enemies_with_hits"));
        if (!HitTriggers || !knocks && !OwnKnockback(own) && m.Stats.GetValueOrDefault("global_knockback") == 0) return null;
        if (RefusesPush(i, observationTime)) return null;
        return KnockbackPercent(own, knocks, m, MonsterCell(i, observationTime), from, more * RarityKnockback(i)
            * (_monsters[i].Object.Rarity == MonsterRarity.Unique ? 1 + own("knockback_distance_+%_final_vs_unique_enemies") / 100.0 : 1), radius, players);
    }

    // Whether no hit knocks the i-th monster back: its kind, its modifiers, a pin, or the action it is in (skill_cannot_be_knocked_back; the client asks
    // the action, 0x142223f80 and 0x141c1d750, but its record of a boss's skill does not carry the stat, so the hit is not told to knock back).
    private bool RefusesPush(int i, double now) => Poe2Knockback.Immune.Contains(_monsters[i].VarietyId) || MonsterModStat(i, "cannot_be_knocked_back") != 0
        || PinOf(i, now) is not null || _bosses.TryGetValue(i, out var b) && b.Current is { } cast && now < _monsterStates[i].FreeAt
            && SkillOf(b, cast.Move)?.Flags?.Contains("skill_cannot_be_knocked_back") == true;

    // A hit whose skill has a distance of its own knocks back without the flag: the client counts it as one that does (0x14221ca88, also 0x141c91b9d
    // and 0x141ee1e6d for Tempest Bell).
    private static bool OwnKnockback(Func<string, int> own) => own("base_knockback_distance") > 0;

    // knockback_distance_+%_final_from_rarity of the monster struck.
    private double RarityKnockback(int i) => MonsterHitModifiers ? Math.Max(0, 1 + MonsterModStat(i, "knockback_distance_+%_final_from_rarity") / 100.0) : 1;

    // The same of what stands at a cell.
    private short? KnockbackPercent(Func<string, int> own, bool knocks, SkillModifiers m, (int X, int Y) at, (double X, double Y) from, double more = 1, double? radius = null, bool players = true, bool never = false) =>
        KnockbackFactor(own, knocks, m, at, from, more, radius, players, never) is > 0 and var factor
            ? (short)Math.Clamp(Math.Round((factor - 1) * 100), -100, short.MaxValue) : null;     // past the limit: not at all

    // The factor itself; null: the hit does not knock back.
    private double? KnockbackFactor(Func<string, int> own, bool knocks, SkillModifiers m, (int X, int Y) at, (double X, double Y) from, double more = 1, double? radius = null, bool players = true, bool never = false)
    {
        int Of(string stat) => own(stat) + m.Stats.GetValueOrDefault(stat);
        if (!HitTriggers || never || !knocks && !OwnKnockback(own) && m.Stats.GetValueOrDefault("global_knockback") == 0) return null;
        double factor = (1 + ((players ? PassiveStatBag().GetValueOrDefault("knockback_distance_+%") : 0) + m.Stats.GetValueOrDefault("knockback_distance_+%")) / 100.0)
            * (1 + m.Stats.GetValueOrDefault("support_arms_length_knockback_distance_+%_final") / 100.0) * more;
        int limit = Of("generic_knockback_distance_limit");
        int near = Of("generic_knockback_+%_final_at_min_distance"), far = Of("generic_knockback_+%_final_at_max_distance");
        double area = radius ?? m.RadiusMultiplier;
        factor *= Math.Max(0, 1 + (limit <= 0 ? near : GenericKnockbackPercent(near, far, limit, area * area,
            at.X - (int)Math.Round(from.X), at.Y - (int)Math.Round(from.Y))) / 100.0);
        // Its own distance as a share of the 4 cells the client takes without one (Poe2Knockback), and its quality.
        if (OwnKnockback(own)) factor *= own("base_knockback_distance") / 100.0 / Poe2Knockback.BaseCells;
        factor *= Math.Max(0, 1 + own("active_skill_knockback_distance_+%_final") / 100.0);
        // Engage's 50 % less with two weapons.
        if (own("active_skill_knockback_distance_+%_final_while_dual_wielding") is not 0 and var dual && players && SkillPlayerStats()?.ContainsKey(Poe2PassiveStats.DualWielding) == true)
            factor *= Math.Max(0, 1 + dual / 100.0);
        return factor;
    }

    // The client pushes the monster along the hit's angle: up to the wall its object size keeps off, or the body in its way that it does not shove
    // aside (Poe2Shove), and in as much less time (Poe2Knockback).
    private readonly Dictionary<int, ((int X, int Y) End, double Until)> _pushedTo = [];

    private void PushMonster(int i, byte angle, short percent, double now)
    {
        if (MonsterPinned(i, now)) return;
        var at = MonsterCell(i, now);
        var offset = KnockbackWay(Poe2Knockback.Offset(angle, percent, _monsters[i].Variety?.Pushiness ?? 0));
        var to = (X: at.X + offset.X, Y: at.Y + offset.Y);
        var end = MonsterLands(i) is { } lands ? Poe2MoveEnd.Of(at, to, lands, lands) : to;
        IReadOnlyList<(int Id, (int X, int Y) Cell)> shoved = [];
        if (MonsterBodiesEnabled && end != at) (end, shoved) = PushPast(i, at, end, now);
        if (end == at) return;
        _monsterStates[i].MovesIn = null;       // it takes the place of its clip's own way
        double there = now + Poe2Knockback.Seconds * Distance(at, end) / Distance(at, to);
        _pushedTo[i] = (end, there);
        // (Not when a move of its clip has taken it over: StepClipMove.)
        ScheduleAction(there, t => { if (MonsterAlive(i) && _pushedTo.TryGetValue(i, out var push) && push == (end, there)) _monsterStates[i].Walk.PushedTo(end, t); });
        foreach (var (id, cell) in shoved) Shove(id, cell, now, there - now);
    }

    private const int PlayersBody = -1, FixedBody = -2;

    // How far the i-th monster gets on its way and who steps aside for it: the whole way, else as many of its cells as go (0x1420fa710).
    private ((int X, int Y) End, IReadOnlyList<(int Id, (int X, int Y) Cell)> Shoved) PushPast(int i, (int X, int Y) at, (int X, int Y) to, double now, Poe2Shove.Push? push = null)
    {
        var (pushed, bodies) = BodiesToShove(i, at, Distance(at, to), now);
        if (Poe2Shove.Aside(pushed, to, bodies, push) is { } all) return (to, all);
        ((int X, int Y) End, IReadOnlyList<(int Id, (int X, int Y) Cell)> Shoved) last = (at, []);
        foreach (var cell in Poe2Projectiles.LineCells(at, to))
        {
            if (cell == at) continue;
            if (Poe2Shove.Aside(pushed, cell, bodies, push) is not { } aside) break;
            last = (cell, aside);
        }
        return last;
    }

    // The i-th monster as a body that is on its way, and those round it.
    private (Poe2Shove.Body Mover, List<Poe2Shove.Body> Others) BodiesToShove(int i, (int X, int Y) at, double way, double now)
    {
        int size = MonsterBody(i).Size, far = size + (int)Math.Ceiling(way);
        var bodies = new List<Poe2Shove.Body>();
        if (_playerLife > 0 && !(LeavesHerAlone && Shoves(i, Poe2Shove.PlayerPushiness))) bodies.Add(new(PlayersBody, Walk.Peek(now).Cell, Poe2ClientReach.Player.Size, Poe2Shove.PlayerPushiness, _playerWalkable));
        foreach (var b in FixedBodiesRound(i, now)) bodies.Add(new(FixedBody, (b.X, b.Y), b.Size, 0));
        foreach (var b in MinionBodies(now)) bodies.Add(new(FixedBody, (b.X, b.Y), b.Size, 0, Owner: PlayersBody));
        bodies.RemoveAll(b => Distance(b.Cell, at) > far + b.Size + ShoveRoom);
        for (int j = 0; j < _monsters.Count; j++)
        {
            if (j == i || !InTheWay(j, now)) continue;
            var (cell, room) = (_monsterStates[j].Walk.StandsOn(now), MonsterBody(j).Size);
            if (Distance(cell, at) > far + room + ShoveRoom) continue;
            bodies.Add(new(j, cell, room, _monsters[j].Variety?.Pushiness ?? 0, MonsterLands(j)));
        }
        return (new Poe2Shove.Body(i, at, size, _monsters[i].Variety?.Pushiness ?? 0), bodies);
    }

    // Bodies farther than this from the way are left out of the count, cells (ours: room for some that are shoved by others).
    private const double ShoveRoom = 40;

    // A body steps aside in the time of the push, however far it goes (0x1420fa84a: recorded 7.8 and 8.5 cells in 0.107 s). The client moves the player by itself; a move of his own goes on (ours: only one who still
    // stands there is put aside).
    internal void Shove(int id, (int X, int Y) cell, double now, double seconds)
    {
        if (id >= 0)
        {
            double there = now + seconds;
            _monsterStates[id].MovesIn = null;
            _pushedTo[id] = (cell, there);
            ScheduleAction(there, t => { if (MonsterAlive(id)) _monsterStates[id].Walk.PushedTo(cell, t); });
            return;
        }
        var from = Walk.Peek(now).Cell;
        double arrives = now + seconds;
        if (now >= _ownWay.Until) _ownWay = (from, cell, arrives, OwnWaySlack);
        ScheduleAction(arrives, t =>
        {
            if (_playerLife > 0 && _roll is null && _backflip is null && _slamTravel is null && Walk.Cell(t) == from) CarryPlayer(null, cell, t);
        });
    }

    private readonly Dictionary<int, double> _maimedUntil = [];
    private readonly Dictionary<int, double> _maimSlow = [];   // the slow of the monster's maim, percent

    internal bool Maimed(int i, double now) => _maimedUntil.TryGetValue(i, out double until) && now < until;

    /// <summary>The share of its movement speed a maimed monster keeps.</summary>
    public double MonsterMaimed(int i, double now) => Maimed(i, now) ? 1 - _maimSlow.GetValueOrDefault(i, MaimMovePercent) / 100.0 * MonsterSlowShare(i) : 1;

    /// <summary>The i-th monster's evasion rating now.</summary>
    public int MonsterEvasion(int i, double now) => MonsterPinned(i, now) ? 0 :
        (int)Math.Round(BaseEvasion(i) * (Maimed(i, now) ? 1 - MaimEvasionPercent / 100.0 : 1)
            * (MonsterParried(i, now) ? 0 : BlindMore(i, now)));

    // Its type's share counts as on the client, whose arrows roll with it; DefaultMonsterStats' plain Evasion without the ratio.
    private int BaseEvasion(int i) =>
        _monsters[i].LevelStats is not { } level ? 0
            : _monsters[i].Variety?.EvasionRatio is not { } ratio ? level.Evasion
            : World.Poe2Monsters.Evasion(ratio + (MonsterTypeArmour ? ModAndAuraStat(i, "monster_additional_dexterity_ratio_%_for_evasion") : 0), level.Level);

    private IEnumerable<byte[]> MaimOnHit(AttackUse use, int i, double now)
    {
        if (!HitTriggers) return [];
        int chance = PassiveStatBag().GetValueOrDefault("maim_on_hit_%") + use.Modifiers.Stats.GetValueOrDefault("maim_on_hit_%") + (use.Has(0, "global_maim_on_hit") || LastAttackCritical && StrikingHandLocal("local_always_maim_on_crit") != 0 ? 100 : 0) + StrikingHandLocal("local_maim_on_hit_%") + AddedAgainst(i, "maim_on_hit_%", now);
        return chance <= 0 || chance < 100 && MaimRandom.Next(100) >= chance ? [] : MaimMonster(use, i, MaimSeconds, now);
    }

    // A shorter maim leaves the longer one its time.
    // "Maims from this Skill Slow an additional {0}%": added to the maim's own (inferred).
    private IEnumerable<byte[]> MaimMonster(AttackUse use, int i, double seconds, double now) =>
        MaimMonster((MaimMovePercent + use.Value(0, "spearfield_maim_slows_an_additional_%")) * SlowMagnitude(use), use.SkillId, i, seconds, now);

    private IEnumerable<byte[]> MaimMonster(double slow, uint skillId, int i, double seconds, double now)
    {
        _maimSlow[i] = Maimed(i, now) ? Math.Max(slow, _maimSlow.GetValueOrDefault(i)) : slow;
        if (Maimed(i, now)) seconds = Math.Max(seconds, _maimedUntil[i] - now);
        _maimedUntil[i] = now + seconds;
        return ApplyBuff(MonsterId(i), "maim", seconds, now, skillId, values: [-(int)Math.Round(_maimSlow[i]), -MaimEvasionPercent]);
    }
}
