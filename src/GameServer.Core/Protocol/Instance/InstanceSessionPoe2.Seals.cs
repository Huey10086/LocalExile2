using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Seals (Unleash; the skills with seals of their own, Freezing Salvo): a sealed skill gains one every so often up to its most, and
// its next use breaks them all for something each. The client's rules: the most and the interval 0x1427ca2d0 and 0x1427ca350, the
// breaking when the action starts 0x141d81b90 (it takes the count from the buff skill_seals whose source and skill are the
// action's, at most skill_maximum_seals), the repeats 0x141d82f60 (skill_rapid_fire_repeats_per_broken_seal each).
public sealed partial class InstanceSessionPoe2
{
    private const string SealBuff = "skill_seals";

    private sealed class SealState { public int Count, Blocks; public double Next; public ushort? Instance; }

    private readonly Dictionary<uint, SealState> _seals = [];

    // What the last use of a skill broke (its volley's additional projectiles, Salvo).
    private readonly Dictionary<uint, int> _sealsBroken = [];

    /// <summary>1.0 stats of a sealed skill's record: skill_maximum_seals, skill_seal_gain_interval_ms, skill_is_sealed_skill and what
    /// each broken seal gives.</summary>
    internal static uint MaximumSealsStat => Poe2Build.Stat(0x24ea);
    internal static uint SealIntervalStat => Poe2Build.Stat(0x29ba);
    internal static uint IsSealedStat => Poe2Build.Stat(0x5fc9);
    internal static uint RepeatsPerSealStat => Poe2Build.Stat(0x67ca);
    internal static uint ProjectilesPerSealStat => Poe2Build.Stat(0x5046);
    internal static uint CountIsRepeatsStat => Poe2Build.Stat(0x67cc);

    internal const string SealFrequency = "seal_gain_frequency_+%", MaximumSeals = "base_maximum_seals_for_skill";

    /// <summary>The most seals of a skill and the time it takes to gain one (ms), from its own and its supports' stats; (0, 0) for one
    /// that is not sealed. The interval is the base one and the support's percent of the base cast time (not the cast speed's),
    /// over the seal gain frequency. <paramref name="own"/>: the skill's type is HasSeals (Freezing Salvo), whose data has the seals
    /// but not the stat that says so (inferred).</summary>
    internal static (int Most, int IntervalMs) SealsOf(Func<string, int> stat, int baseCastMs, bool own = false)
    {
        int most = Math.Max(0, stat(MaximumSeals));
        if (!own && stat("base_skill_is_sealed_skill") == 0 || most == 0) return (0, 0);
        int interval = stat("base_skill_seal_gain_interval_ms")
            + stat("support_%_of_total_cast_time_as_base_skill_seal_gain_interval") * (baseCastMs + stat("total_cast_time_+_ms")) / 100;
        int frequency = stat(SealFrequency);
        return (most, frequency <= -100 ? 0 : (int)Math.Round(interval * 100.0 / (100 + frequency)));
    }

    /// <summary>The seals a skill has now.</summary>
    public int Seals(uint skillId) { lock (_lock) return _seals.GetValueOrDefault(skillId)?.Count ?? 0; }

    private (int Most, int IntervalMs) SealsOf(uint skillId)
    {
        if (GemOf(skillId) is not { } g) return (0, 0);
        var bag = SkillStatBag(skillId);
        // The player's join the skill's own (0x1427ca2d0, 0x1427ca4ca).
        var mine = Poe2PassiveStats.Enabled ? PassiveStatBag() : [];
        return SealsOf(n => bag.GetValueOrDefault(n) + (n is SealFrequency or MaximumSeals ? mine.GetValueOrDefault(n) : 0), BaseCastMs(g.Gem.Effect, g.Gem.At(g.Level)?.Combat), g.Gem.Is("HasSeals"));
    }

    // The seals gained since the last tick, one after the other, while the player lives.
    private void SealTick(double now)
    {
        if (_playerLife <= 0) return;
        foreach (byte slot in _gems.Keys.ToList())
        {
            uint skillId = InstanceGemsPoe2.GemSkillId(slot);
            var (most, interval) = SealsOf(skillId);
            int blocks = most > 0 ? SkillStatBag(skillId).GetValueOrDefault(SealPerBlocks) : 0;
            if (most <= 0 || interval <= 0 && blocks <= 0)
            {
                if (_seals.Remove(skillId, out var gone)) _stormMessages.AddRange(HideSeals(gone));
                continue;
            }
            if (!_seals.TryGetValue(skillId, out var state)) _seals[skillId] = state = new() { Next = now + interval / 1000.0 };
            if (state.Count > most) { state.Count = most; _stormMessages.AddRange(ShowSeals(skillId, state)); }
            if (state.Count >= most || interval <= 0 || now < state.Next) continue;
            state.Count++;
            state.Next += interval / 1000.0;
            _stormMessages.AddRange(ShowSeals(skillId, state));
        }
    }

    /// <summary>"Supported Skills gain a Seal every {0} times you Block", and "Supported Spells Echo {0} times per Seal broken" (Tul's
    /// Avalanche): the seals broken times this are added to the echoes (0x141dafb2e).</summary>
    internal const string SealPerBlocks = "skill_gain_seal_every_x_hits_blocked", EchoesPerSeal = "skill_echoes_per_seal_broken";

    // The player blocked: the blocks of a skill count while it has room for a seal (that they do not count beyond is ours).
    private IEnumerable<byte[]> SealsOnBlock()
    {
        foreach (var (skillId, state) in _seals.ToList())
        {
            int every = SkillStatBag(skillId).GetValueOrDefault(SealPerBlocks);
            if (every <= 0 || state.Count >= SealsOf(skillId).Most || ++state.Blocks < every) continue;
            (state.Blocks, state.Count) = (0, state.Count + 1);
            foreach (var m in ShowSeals(skillId, state)) yield return m;
        }
    }

    // A use breaks every seal of its skill: how many. The gain starts anew (inferred; the client empties its own count).
    internal int BreakSeals(uint skillId, double now)
    {
        _sealsBroken.Remove(skillId);
        if (!_seals.TryGetValue(skillId, out var state) || state.Count == 0) return 0;
        int broken = Math.Min(state.Count, SealsOf(skillId).Most);
        state.Count = 0;
        state.Next = now + SealsOf(skillId).IntervalMs / 1000.0;
        return _sealsBroken[skillId] = broken;
    }

    // The projectiles the seals broken by the skill's last use add to its volley.
    private int SealProjectiles(uint skillId) =>
        _sealsBroken.TryGetValue(skillId, out int broken) ? broken * SkillStatBag(skillId).GetValueOrDefault("skill_additional_projectiles_per_seal_broken") : 0;

    // An attack's repeats from its broken seals, and from its additional projectiles where the skill says that these count for
    // its repeats. The client's action adds them twice (0x141d82f60 calls 0x141d78980 on its own result), its tooltip once
    // (0x1427ca0e0); this is the action's.
    private int SealRepeats(uint skillId, int repeats, double now)
    {
        var bag = SkillStatBag(skillId);
        repeats += BreakSeals(skillId, now) * bag.GetValueOrDefault("skill_rapid_fire_repeats_per_broken_seal");
        if (bag.GetValueOrDefault("base_modifiers_to_number_of_projectiles_instead_apply_to_repeats") == 0
            || bag.GetValueOrDefault("modifiers_to_projectile_count_do_not_apply") != 0) return repeats;
        int additional = GemModifiers(skillId).AdditionalProjectiles + (GemOf(skillId) is { } g ? SkillCooldownPoe2.SkillStats(g.Gem, g.Level).GetValueOrDefault("number_of_additional_projectiles") : 0);
        return Math.Max(0, repeats + 2 * additional);
    }

    // The player's buff with the count: one for each sealed skill, so not by its name alone (ApplyBuff).
    private List<byte[]> ShowSeals(uint skillId, SealState state)
    {
        var sent = HideSeals(state);
        if (Buffs.Find(SealBuff) is not { } def) return sent;
        if (!def.Sendable(0)) { BuffsWithheld++; return sent; }
        state.Instance = NextBuffInstance(PlayerId);
        sent.Add(InstanceBuffsPoe2.AddBuff(PlayerId, state.Instance.Value, (ushort)def.Row, PlayerId, 0, stacks: (ushort)state.Count, skillId: skillId,
            values: new int[def.Values], extra: def.Extra ? (ushort)0 : null));
        return sent;
    }

    private List<byte[]> HideSeals(SealState state)
    {
        if (state.Instance is not { } instance) return [];
        state.Instance = null;
        return [InstanceBuffsPoe2.RemoveBuff(PlayerId, instance)];
    }

    internal const string ExtraSpellRepeat = "ascendancy_spell_deja_vu_spell_%_chance_to_reoccur_an_additional_time";

    // Now and Again rolls once for the action, separate from the echo roll and from the number of seals.
    // Reuse the server's attack-repeat seed until a separate seed for spells is established.
    private int ExtraSpellRepeats(SkillCastPoe2 cast)
    {
        if (cast.Triggered || cast.Effect is not { } effect || !effect.Is("Spell") || !effect.Is("Unleashable")
            || NotUnleashed.Any(effect.Is) || SkillStatBag(cast.SkillId).GetValueOrDefault("skill_not_used_yourself") != 0) return 0;
        return Poe2ProjectileCount.Rolled(Math.Clamp(BagStat(ExtraSpellRepeat), 0, 100), cast.Sequence, PlayerId, RepeatChanceSalt);
    }

    // When a spell whose use broke seals or that Unleash readied leaves: once, and again for each repeat; `longer` is how much longer its action takes.
    // `own` are the repeats the skill has by itself (active_skill_base_number_of_rapid_fire_repeats: Soulrend's two) with those that Unleash
    // readied; the client adds both (0x141d8305b).
    private double[] SpellReleases(SkillCastPoe2 cast, string effectId, double release, int broken, int own, out double longer)
    {
        longer = 0;
        int repeats = own + ExtraSpellRepeats(cast) + broken * SkillStatBag(cast.SkillId).GetValueOrDefault("skill_rapid_fire_repeats_per_broken_seal");
        if (repeats <= 0) return [release];
        // The clip's unleashed_slow_zone, slowed for the repeats (the rapid-fire action's +0x3a8, on unless its class takes it away).
        var (timing, gap) = PlayerClips.Repeats(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, cast.Seconds, repeats, slowed: true);
        if (timing is null)
        {
            Poe2AnimationClips.NoteGap($"player {ClassRow.ObjectType} {effectId} repeats", gap!);
            return [release];
        }
        longer = timing.Longer;
        return [.. timing.Shots.Select(s => cast.Start + s)];
    }
}
