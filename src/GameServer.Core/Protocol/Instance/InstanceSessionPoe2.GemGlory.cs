using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Glory of a gem's own skill (build 27491293): <c>active_skill_requires_X_glory</c> of its effect, at most that much held, all
/// of it spent when the action starts, and a use without it refused (the client darkens the icon and sends the use all the same,
/// InstanceSessionPoe2.Glory.cs). What it comes from is named by the effect's stats: a share of the monster's Power for each heavy stun,
/// attack hit, ignite, freeze or elemental hit, or an amount in hundredths for each shock or ignite.
/// The rules every Glory shares (one gain from a monster in 0.5 s for hits, half from uniques where the effect says so, the loss
/// after 15 s, the increases) are the banners'.
/// Skyfall's is a share of the Runic Ward the player spends.
/// <para>Not here: Glory from life or Ward, from chaos hits, Armour Break and kills (Hammer of
/// Ngamahu, some supports): such a skill is not held back by the server.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string GloryNeeded = "active_skill_requires_X_glory",
        GloryPerHeavyStun = "active_skill_generates_mp_%_glory_per_heavy_stun", GloryPerAttackHit = "active_skill_generates_mp_%_glory_per_attack_hit",
        GloryPerIgnite = "active_skill_generates_mp_%_glory_per_ignite", GloryPerFreeze = "active_skill_generates_mp_%_glory_per_freeze",
        GloryPerElementalHit = "active_skill_generates_mp_%_glory_per_elemental_hit",
        GloryPerShade = "gain_X_glory_when_a_shade_is_created",
        GloryEachShock = "active_skill_hundred_times_generates_glory_per_shock", GloryEachIgnite = "active_skill_hundred_times_generates_glory_per_ignite",
        GloryPerWard = "active_skill_generates_%_of_ward_spent_as_glory", GloryPerLife = "active_skill_generates_%_of_life_spent_as_glory";

    private const string GloryRetained = "chance_to_retain_40%_of_glory_on_use_%";

    private static readonly string[] GlorySources =
        [GloryPerHeavyStun, GloryPerAttackHit, GloryPerIgnite, GloryPerFreeze, GloryPerElementalHit, GloryEachShock, GloryEachIgnite, GloryPerShade, GloryPerExcessRage, GloryPerDarkness, GloryPerWard, GloryPerLife];

    private readonly record struct GlorySkill(uint Id, string Effect, int Required, IReadOnlyDictionary<string, int> Stats);

    /// <summary>The Glory a skill needs with its supports; 0 for one that needs none.</summary>
    public static int GloryRequired(IReadOnlyDictionary<string, int>? stats, SkillModifiers modifiers) => stats?.GetValueOrDefault(GloryNeeded) is > 0 and var needed
        // 0x1427c0b70: in single precision, cut to a whole number.
        ? (int)(needed * Math.Max(0, (100 + modifiers.Stat(Harder)) / 100f) * Math.Max(0, (100 + modifiers.Stat("support_glory_required_+%_final")) / 100f)) : 0;

    // ---- Delayed Gratification ----

    internal const string Harder = "difficulty_of_meeting_conditional_requirement_+%";
    private readonly Dictionary<uint, (int Left, double Until)> _furtherUses = [];

    /// <summary>The uses of a skill left that ask for no Glory or Combo ("can be used an additional time within {1} seconds of using them
    /// after meeting their requirements"). The client asks no requirement while the player has the
    /// buff skill_additional_usage_condition_usages of that skill and action with a count (0x141c1ba9c): one buff for each skill.</summary>
    public int FurtherUses(uint skillId, double now) => _furtherUses.TryGetValue(skillId, out var f) && now <= f.Until ? f.Left : 0;

    // A use begins: one of the further ones (true), or one that met the requirement, which gives them.
    private bool TakeFurtherUse(uint skillId, double now)
    {
        if (FurtherUses(skillId, now) is > 0 and var left)
        {
            _furtherUses[skillId] = (left - 1, _furtherUses[skillId].Until);
            ShowFurtherUses(skillId, now);
            return true;
        }
        var m = GemModifiers(skillId);
        if (m.Stat("conditional_skill_additional_usages_after_meeting_requirement") is > 0 and var uses)
            _furtherUses[skillId] = (uses, now + m.Stat("conditional_skill_additional_usages_duration_ms") / 1000.0);
        ShowFurtherUses(skillId, now);
        return false;
    }

    private const string FurtherUsesBuff = "skill_additional_usage_condition_usages";
    private readonly Dictionary<uint, ushort> _furtherUsesShown = [];

    // The player's buff with the count, by skill (ApplyBuff keeps one of a name only). Sent with the next tick.
    private void ShowFurtherUses(uint skillId, double now)
    {
        if (_furtherUsesShown.Remove(skillId, out ushort shown)) _hazardMessages.Add(InstanceBuffsPoe2.RemoveBuff(PlayerId, shown));
        int left = FurtherUses(skillId, now);
        if (left <= 0 || Buffs.Find(FurtherUsesBuff) is not { } def || GemOf(skillId) is not { } g) return;
        if (UntriedBuffWithheld(FurtherUsesBuff) || !def.Sendable(0)) { BuffsWithheld++; return; }
        double until = _furtherUses[skillId].Until;
        ushort instance = _furtherUsesShown[skillId] = _nextBuffInstance++;
        if (_nextBuffInstance == 0) _nextBuffInstance = 1;
        _hazardMessages.Add(InstanceBuffsPoe2.AddBuff(PlayerId, instance, (ushort)def.Row, PlayerId, 0, seconds: (float)(until - now), stacks: (ushort)left,
            skillId: skillId, values: new int[def.Values], extra: def.Extra ? (ushort)0 : null, action: g.Gem.Effect.Action));
        // Its end; a later use moves it on.
        IEnumerable<byte[]> Expire(double t)
        {
            if (_furtherUsesShown.GetValueOrDefault(skillId) != instance) return [];
            if (t < _furtherUses[skillId].Until) { Schedule(_furtherUses[skillId].Until, Expire); return []; }
            _furtherUsesShown.Remove(skillId);
            return [InstanceBuffsPoe2.RemoveBuff(PlayerId, instance)];
        }
        Schedule(until, Expire);
    }

    /// <summary>The Glory stats of an effect that needs some and gets it from a source the server has; null for every other. Any
    /// set may name them (Spear of Solaris: its second).</summary>
    internal static IReadOnlyDictionary<string, int>? GloryStats(Poe2Gems.Effect effect, Poe2Gems.Combat? level, SkillModifiers? supports = null)
    {
        // Skyfall's grows with its level. Meginord's Pride and Zerphi's Infamy give a skill the need and the source.
        var all = (effect.Sets ?? []).SelectMany(s => s.Stats).Concat((level?.Sets ?? []).SelectMany(s => s.Stats)).Concat(supports?.Stats ?? []).ToList();
        if (!all.Any(s => s.Key == GloryNeeded)) return null;
        var stats = all.Where(s => s.Key.Contains("glory", StringComparison.Ordinal))
            .GroupBy(s => s.Key).ToDictionary(s => s.Key, s => s.First().Value);
        return GlorySources.Any(stats.ContainsKey) ? stats : null;
    }

    private IEnumerable<GlorySkill> GlorySkills()
    {
        if (!GloryEnabled) yield break;
        foreach (var (slot, g) in _gems)
            if (g.Gem.Kind == Poe2Gems.SkillKind && GlorySkillOf(slot, g.Gem, g.Level) is { } skill) yield return skill;
    }

    private GlorySkill? GlorySkillOf(byte slot, Poe2Gems.Gem gem, int level)
    {
        // Asked at each hit and each death for every gem: a skill's modifiers are made only where one of its stats can name the need.
        uint id = InstanceGemsPoe2.GemSkillId(slot);
        var combat = gem.At(EquippedLevel(gem, level))?.Combat;
        if (!(gem.Effect.Sets ?? []).Any(s => s.Stats.ContainsKey(GloryNeeded)) && !(combat?.Sets ?? []).Any(s => s.Stats.ContainsKey(GloryNeeded))
            && !SupportsOf(slot).Any(s => s.Gem.SupportData?.At(s.Level)?.Stats.ContainsKey(GloryNeeded) == true)) return null;
        var supports = GemModifiers(id);
        if (GloryStats(gem.Effect, combat, supports) is not { } stats) return null;
        return GloryRequired(stats, supports) is > 0 and var required ? new(id, gem.Effect.Id, required, stats) : null;
    }

    private GlorySkill? GlorySkillOf(uint skillId)
    {
        if (!GloryEnabled || _gems.Count == 0) return null;
        foreach (var skill in GlorySkills()) if (skill.Id == skillId) return skill;
        return null;
    }

    // A use of a skill that has not all its Glory.
    private bool GloryRefused(uint skillId) => GlorySkillOf(skillId) is { } s && FurtherUses(skillId, observationTime) == 0 && (_glory.GetValueOrDefault(s.Effect)?.Amount ?? 0) < s.Required;

    // "{0}% chance for Skills to retain 40% of Glory on use".
    // The skill's own chance and the player's are the same stat: one sum.
    private double GloryKept(double spent, int own = 0) =>
        own + (Poe2PassiveStats.Enabled ? S(PassiveStatBag(), GloryRetained) : 0) is > 0 and var chance && Chance(chance) ? spent * 0.4 : 0;

    // "A random Skill that requires Glory generates {0}% of its maximum Glory when your Marks Activate", times the player's
    // Glory generation and cut to a whole number (0x142825340).
    private void GloryOfMark(double now)
    {
        if (!Poe2PassiveStats.Enabled || PassiveStatBag() is not { } bag || S(bag, "mark_grants_%_max_glory_to_random_skill_on_activate") is not (> 0 and var percent)) return;
        int share = (int)(percent * (100 + S(bag, "glory_generation_+%")) / 100f);
        var skills = GlorySkills().Select(s => (s.Required, Held: _glory.TryGetValue(s.Effect, out var had) ? had : _glory[s.Effect] = new()))
            .Concat(HandRules.Where(r => r.Banner is not null && PersistentOn(r.Reservation)).Select(r => (BannerValues(r).Required, Held: HeldGlory(r)))).ToList();
        if (skills.Count == 0) return;
        var (required, held) = skills[ChargeRandom.Next(skills.Count)];
        (held.Amount, held.At) = (Math.Min(required, held.Amount + required * share / 100.0), now);
    }

    // Its action starts: what it needs is spent (with Whoever Pays Best it can hold that twice).
    private void SpendGlory(uint skillId, double now)
    {
        _gloryPaid = null;
        if (GlorySkillOf(skillId) is not { } s || TakeFurtherUse(skillId, observationTime) || !_glory.TryGetValue(s.Effect, out var held)) return;
        double had = held.Amount;
        ConsumeGlory(held, s.Required, now, s.Stats.GetValueOrDefault(GloryRetained));     // Spear of Solaris' quality
        _gloryPaid = (skillId, s.Effect, had - held.Amount);
    }

    private (uint Skill, string Effect, double Amount)? _gloryPaid;

    // The action was dropped: before its contact the Glory it took comes back ("Glory is not lost if the use is interrupted", patch 0.2.0e, read
    // on the web only; that the contact is the limit is inferred).
    private void ReturnGlory(double now)
    {
        // _playerAction and not _actionTiming: that one is taken by the action's 0x1c8, so it is gone by the time anything can interrupt it.
        if (_gloryPaid is not { } paid || _playerAction is not { } action || action.SkillId != paid.Skill) return;
        _gloryPaid = null;
        if (now >= action.Start + PlayerContact(PlayerEffectId(paid.Skill), paid.Skill, action.Seconds, ContactPoint)) return;
        if (_glory.TryGetValue(paid.Effect, out var held)) 
            (held.Amount, held.At, held.Owed) = (held.Amount + paid.Amount, now, Math.Max(0, held.Owed - paid.Amount));
    }

    // "Skills have a {0}% chance to not consume Glory"; what is consumed can be kept in part (GloryKept).
    private void ConsumeGlory(GloryHeld held, int required, double now, int own = 0)
    {
        _glorySkills.Add(now);
        if (Roll(S(PassiveStatBag(), "chance_to_not_consume_glory_%"))) return;
        _gloryConsumed.Add(now, (int)Math.Min(held.Amount, required));
        ValourOfGlory((int)Math.Min(held.Amount, required), now);
        double had = held.Amount;
        held.Amount = Math.Max(0, held.Amount - required) + GloryKept(required, own);
        (held.Owed, held.OwedLeft) = (held.Owed + had - held.Amount, false);
    }

    // Glory for every skill that holds it, times the player's generation: the gems' own and the banners that are on.
    private void AddGloryToAll(double amount, double now) => GainFlatGlory(PassiveStatBag(), amount, now);

    private double _nextGlory = double.NaN;

    // "Skills gain {0} Glory every 2 seconds for each Rare or Unique monster in your Presence".
    private void PresenceGloryTick(double now)
    {
        if (S(PassiveStatBag(), "gain_X_glory_every_2_seconds_per_rare_unique_monster_in_presence") is not (> 0 and var each)) { _nextGlory = double.NaN; return; }
        if (double.IsNaN(_nextGlory)) _nextGlory = now + 2;
        if (now < _nextGlory) return;
        _nextGlory += 2;
        if (EnemiesInPresence(now).Count(MonsterRareOrUnique) is > 0 and var strong) AddGloryToAll(each * strong, now);
    }

    private void GainGemGlory(string source, int i, double now)
    {
        if (_hitBy is not null) return;
        foreach (var skill in GlorySkills())
        {
            if (skill.Stats.GetValueOrDefault(source) is not (> 0 and var value) || NoGloryFor(skill.Effect, now)) continue;
            var held = _glory.TryGetValue(skill.Effect, out var had) ? had : _glory[skill.Effect] = new();
            if (source is GloryPerAttackHit or GloryPerElementalHit)
            {
                if (held.From.TryGetValue(i, out double again) && now < again) continue;
                held.From[i] = now + GloryPerMonsterSeconds;
            }
            var rarity = _monsters[i].Object.Rarity;
            double gain = value / 100.0 * (source is GloryEachShock or GloryEachIgnite ? 1 : WholePower(i))
                * (rarity == MonsterRarity.Unique ? (100 + skill.Stats.GetValueOrDefault("glory_generated_from_unique_monsters_+%_final")) / 100.0 : 1)
                * (100 + PassiveStatBag().GetValueOrDefault("glory_generation_+%")) / 100.0;
            (held.Amount, held.At) = (Math.Min(GloryMaximum(skill.Required), held.Amount + gain), now);
        }
    }

    // An amount for each of something that has no monster to it (a Shade created).
    private void GainGloryFrom(string source, double times, double now)
    {
        foreach (var skill in GlorySkills())
        {
            if (skill.Stats.GetValueOrDefault(source) is not (> 0 and var each) || NoGloryFor(skill.Effect, now)) continue;
            var held = _glory.TryGetValue(skill.Effect, out var had) ? had : _glory[skill.Effect] = new();
            (held.Amount, held.At) = (Math.Min(GloryMaximum(skill.Required), held.Amount + each * times * (100 + PassiveStatBag().GetValueOrDefault("glory_generation_+%")) / 100.0), now);
        }
    }

    private void GloryOfWard(int spent, double now)
    {
        foreach (var skill in GlorySkills())
        {
            if (skill.Stats.GetValueOrDefault(GloryPerWard) is not (> 0 and var share)) continue;
            var held = _glory.TryGetValue(skill.Effect, out var had) ? had : _glory[skill.Effect] = new();
            (held.Amount, held.At) = (Math.Min(skill.Required, held.Amount + spent * share / 100.0 * (100 + PassiveStatBag().GetValueOrDefault("glory_generation_+%")) / 100.0), now);
        }
    }

    // Zerphi's Infamy: "Glory equal to {0}% of Life spent on other Skills".
    private void GloryOfLife(int spent, uint on, double now)
    {
        foreach (var skill in GlorySkills())
        {
            if (skill.Id == on || skill.Stats.GetValueOrDefault(GloryPerLife) is not (> 0 and var share)) continue;
            var held = _glory.TryGetValue(skill.Effect, out var had) ? had : _glory[skill.Effect] = new();
            (held.Amount, held.At) = (Math.Min(GloryMaximum(skill.Required), held.Amount + spent * share / 100.0 * (100 + PassiveStatBag().GetValueOrDefault("glory_generation_+%")) / 100.0), now);
        }
    }

    // "Generate {0} Glory when you kill an enemy": times the player's Glory generation (the client's 0x142824ed0), for each skill
    // that holds Glory: the gems' own, and the banners that are on.
    private void GloryOnKill(Dictionary<string, int> bag, double now)
    {
        GainFlatGlory(bag, bag.GetValueOrDefault("gain_X_glory_when_an_enemy_is_killed"), now);
    }

    // So do "Generate {0} Glory when Hit by an Enemy" (0x142825100) and "Skills generate {0} Glory when you Warcry".
    private void GainFlatGlory(Dictionary<string, int> bag, double each, double now)
    {
        if (each <= 0 || !Poe2PassiveStats.Enabled) return;
        int generation = 100 + bag.GetValueOrDefault("glory_generation_+%");
        foreach (var skill in GlorySkills())
        {
            if (NoGloryFor(skill.Effect, now)) continue;
            var held = _glory.TryGetValue(skill.Effect, out var had) ? had : _glory[skill.Effect] = new();
            (held.Amount, held.At) = (Math.Min(GloryMaximum(skill.Required), held.Amount + each * generation / 100.0), now);
        }
        foreach (var rule in HandRules)
        {
            if (rule.Banner is null || !PersistentOn(rule.Reservation)) continue;
            var held = HeldGlory(rule);
            (held.Amount, held.At) = (Math.Min(GloryMaximum(BannerValues(rule).Required), held.Amount + each * (generation + bag.GetValueOrDefault("glory_generation_+%_for_banners")) / 100.0), now);
        }
    }

    /// <summary>Fills the Glory of every skill and of every banner that is on (for tests).</summary>
    /// <returns>What is full, by effect, with its amount.</returns>
    public IReadOnlyList<(string Effect, int Required)> FillGlory(double now)
    {
        lock (_lock)
        {
            List<(string Effect, int Required)> full = [.. GlorySkills().Select(s => (s.Effect, s.Required)),
                .. HandRules.Where(r => r.Banner is not null && PersistentOn(r.Reservation)).Select(r => (r.Reservation, BannerValues(r).Required))];
            foreach (var (effect, required) in full) _glory[effect] = new() { Amount = required, At = now };
            return full;
        }
    }
}
