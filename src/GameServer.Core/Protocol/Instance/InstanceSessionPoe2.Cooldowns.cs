using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skills' cooldowns and stored uses (PORTING-POE2.md, wave 83), as the client keeps them: a use of a skill with a
/// cooldown spends one of its uses, which comes back after its base time at its recovery rate, one at a time
/// (<see cref="SkillCooldownsPoe2"/>). The cooldown of a cast is its gem level's (GEPL Cooldown, StoredUses) with the
/// supports (recovery, Hourglass's own cooldown, added time and uses) and the player's base_cooldown_speed_+%
/// (<see cref="SkillCooldownPoe2.Of"/>). K0's engine (<c>UseRegistered</c>) refuses a use with no use left, without the
/// echo, the cost or the behaviour; the client greys the skill on its own from the record's cooldown and stats.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal readonly SkillCooldownsPoe2 _skillCooldowns = new();

    /// <summary>The player's own cooldown recovery: base_cooldown_speed_+% of the sheet (passives, items, quest
    /// rewards). A worn item's stats have no key in the sheet, so it is read by its name.</summary>
    internal int PlayerCooldownRecovery() => Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "base_cooldown_speed_+%") :
        (CurrentSheet().Extra?.Where(s => s.Key == SkillCooldownPoe2.BaseCooldownSpeedStat).Sum(s => s.Value) ?? 0)
        + BonusPlayerStats.GetValueOrDefault("base_cooldown_speed_+%");

    /// <summary>The cooldown of a cast: its level's, with its supports and the player's recovery.</summary>
    internal SkillCooldownPoe2 CooldownOf(SkillCastPoe2 cast) =>
        SkillCooldownPoe2.Of(cast.Combat, ModifiersOf(cast), PlayerCooldownRecovery() + (cast.Gem?.Is("ThrowsTrap") == true ? PlannedTrapRecovery(cast.Start) + WeaverRecovery(cast.SkillId) : 0),
            cast.Gem is { } gem ? SkillCooldownPoe2.SkillStats(gem, cast.Level) : null, SkillCooldownPoe2.PlayerAddedUses(SkillPlayerStats(), cast.Gem), S(PassiveStatBag(), SkillCooldownPoe2.PlayerModifierMs));

    /// <summary>Whether a cast's skill has a use left at <paramref name="now"/>.</summary>
    internal bool CooldownReady(SkillCastPoe2 cast, double now)
    {
        if (!MovedEnough(cast.SkillId, now) || !cast.Triggered && WeaponIsThrown(cast.SkillId)) return false;
        var cooldown = CooldownOf(cast);
        return _skillCooldowns.Ready(cast.SkillId, cooldown, now) ? UseFree(cast.SkillId, cooldown, now) : OrdnancePays(cast.SkillId, now);
    }

    // The cooldown of a gem's attack played by the older path (BeginSkillAttack), which knows no cast.
    // A crossbow's shot and the skill that loads its ammunition are two skills with an id each, so each has its own cooldown (Hourglass
    // fits both, Expanse the shot of an area only). That the loading waits for its own is inferred from its record: the client's
    // CrossbowAmmo action asks the base class whether it can be used (0x141c7e859 calls 0x141c19db0).
    internal SkillCastPoe2? AttackCast(uint skillId, double now)
    {
        uint own = AmmoOfShot(skillId);
        if (GemOf(own) is not { } g || RecordOf(own) is not { } skill) return null;
        var cast = CastOf(skill, g.Gem.Effect.Id, 0, null, (0, 0), now, false, null);
        bool shoots = own != skillId || IsAmmunition(own) && _shoots && !Loads(own);
        return shoots && g.Gem.At(g.Level)?.Combat?.Shot is { } shot && BoltOf(own, shot) is { } bolt
            ? cast with { SkillId = own | FurtherSkill, Gem = bolt.Gem, Effect = bolt.Gem.Effect, Combat = InstanceGemsPoe2.Supported(bolt.Combat, GemModifiers(own)) } : cast;
    }

    private bool AttackCoolsDown(uint skillId, double now) => GloryRefused(skillId) || ChargesRefused(skillId, now) || WeaponIsThrown(skillId)
        || !RecallsHammer(skillId, now) && AttackCast(skillId, now) is { } cast && !CooldownReady(cast, now);

    // Spends a use at cast.Start: when the client's action does (SpendUseAt).
    // With none left an Ordnance pays (InstanceSessionPoe2.Ordnance.cs).
    private void StartCooldown(SkillCastPoe2 cast)
    {
        var cooldown = CooldownOf(cast);
        if (cooldown.HasCooldown && AvoidsCooldown(cast.SkillId, cast.Sequence)) return;
        if (_skillCooldowns.TrySpend(cast.SkillId, cooldown, cast.Start))
        {
            if (cooldown.HasCooldown && !cast.Triggered) RestoreOnCooldown(cast.SkillId, cooldown);
            return;
        }
        if (!OrdnancePays(cast.SkillId, cast.Start)) return;
        _skillCooldowns.Restart(cast.SkillId, cooldown, cast.Start);
        SpendOrdnance(cast.Start);
    }

    // "Skills have {0}% chance to not expend their Cooldowns when used" (chance_to_avoid_cooldown_%): the client rolls it itself where it
    // records the use (0x14222ea58), 0 to 99 from the player's id, the action's sequence and the skill's id.
    private bool AvoidsCooldown(uint skillId, ushort sequence) => Poe2PassiveStats.Enabled
        && S(PassiveStatBag(), "base_chance_to_avoid_cooldown_%") is > 0 and var chance && chance > Poe2Lcg.Below(100, unchecked(PlayerId + sequence + skillId));

    // Second Wind III: "When a Supported Skill is used and goes on cooldown, recover {0}% of maximum Life per second of cooldown", of
    // the skill's cooldown time before its recovery rate (inferred: the client does not read the stat).
    private void RestoreOnCooldown(uint skillId, SkillCooldownPoe2 cooldown)
    {
        if (GemModifiers(skillId).Stat("restore_%_life_on_skill_use_per_1000_ms_cooldown") is > 0 and var share && Poe2PassiveStats.LifeRecoveryAllowed(PlayerStatBag()))
            _stormMessages.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, (int)(_maximumLife * share * cooldown.BaseSeconds / 100)));
    }

    // The skill of the action in progress whose use is not spent yet.
    private uint? _useToSpend;

    // Whether a use of the skill is free, the one the action in progress will spend being taken.
    private bool UseFree(uint skillId, SkillCooldownPoe2 cooldown, double now) => _skillCooldowns.Ready(skillId, cooldown, now)
        && (_useToSpend != skillId || !cooldown.HasCooldown || _skillCooldowns.UsesLeft(skillId, cooldown, now) > 1);

    /// <summary>
    /// The use of an action that begins at <paramref name="start"/>. The client's action spends it when its ActiveSkills row says (the
    /// exported <c>_40</c>, <see cref="Poe2Gems.Effect.CooldownAt"/>; 0x141c25860): most at the first of their clip's markers, so a
    /// use cancelled before it (a roll, a stun, another action) costs none, and Frost Bomb is ready 6 s after its contact. What a use
    /// past the cooldown costs is paid with it (0x14222e9b0).
    /// </summary>
    private void SpendUseAt(uint skillId, double start, double after, Func<double, IEnumerable<byte[]>> spend)
    {
        if (after <= 0)
        {
            _stormMessages.AddRange(spend(start));
            return;
        }
        _useToSpend = skillId;
        Schedule(start + after, t =>
        {
            _useToSpend = null;
            return spend(t);
        }, cancellable: true);
    }

    // The use of a cast that is not a channel. `contact`: when the server lets its effect go, for a clip that is not known.
    private void StartUseCooldown(SkillCastPoe2 cast, double? contact = null)
    {
        if (cast.Key == UnleashEffect) return;     // from the spell it readies on (InstanceSessionPoe2.Unleash.cs)
        double after = CooldownOf(cast).HasCooldown
            ? UseSpentAfter(cast.Effect, cast.Seconds, contact ?? PlayerContact(cast.Effect?.Id, cast.SkillId, cast.Seconds, SpellReleasePoint)) : 0;
        SpendUseAt(cast.SkillId, cast.Start, after, t => cast.Effect?.Id == IceTipped ? SpendTippedUse(cast with { Start = t }) : Spend(cast with { Start = t }));
        IEnumerable<byte[]> Spend(SkillCastPoe2 at)
        {
            StartCooldown(at);
            return [];
        }
    }

    // The 1.0.1 client keeps the cooldowns itself and drops an action while its own runs (0x141c29a1e), so it is told of every use given back.
    private IEnumerable<byte[]> UsesGivenBack()
    {
        if (_skillCooldowns.GivenBack is not { Count: > 0 } back) return [];
        uint[] skills = [.. back];
        back.Clear();
        return SkillCooldownPoe2.TellsTheTime ? [SkillCooldownsPoe2.UsesGivenBack(PlayerId, skills)] : [];
    }

    /// <summary>When a skill's next use is free again (null: one is free now).</summary>
    public double? CooldownEnds(uint skillId)
    {
        lock (_lock) return _skillCooldowns.NextReady(skillId, double.NegativeInfinity);
    }

    /// <summary>How many uses a skill has left at <paramref name="now"/> (int.MaxValue without a cooldown; null for a
    /// skill that nothing plays).</summary>
    public int? SkillUsesLeft(uint skillId, double now)
    {
        lock (_lock)
        {
            if (_player.Skills?.FirstOrDefault(s => s.Id == skillId) is not { } skill) return null;
            if (BehaviourOf(skillId) is not { } found)
                return AttackPoe2.Of(skill) is not null && AttackCast(skillId, now) is { } attack ? _skillCooldowns.UsesLeft(attack.SkillId, CooldownOf(attack), now)
                    : SkillKind(skillId) is not null ? _skillCooldowns.UsesLeft(skillId, RepeatsCooldown(skillId), now) : null;
            var cast = CastOf(skill, found.Key, 0, null, (0, 0), now, false, found.Behaviour);
            return _skillCooldowns.UsesLeft(skillId, CooldownOf(cast), now);
        }
    }
}
