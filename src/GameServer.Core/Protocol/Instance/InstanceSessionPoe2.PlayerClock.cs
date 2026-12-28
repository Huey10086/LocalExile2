using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's hits timed by the client's animation (PORTING-POE2.md, "Hit timing from animation data", "The player";
/// <see cref="Poe2PlayerClips"/>): an attack or spell lands when the clip the client plays for it reaches its contact.
/// What the data cannot time keeps the earlier share of the action time (<see cref="ContactPoint"/>,
/// <see cref="SpellReleasePoint"/>) and is logged once as a gap (Game_POE2_ANIMATION_CLOCK=0 turns the clock off).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The clips the session times the player's actions with.</summary>
    public Poe2PlayerClips PlayerClips { get; set; } = Poe2PlayerClips.Shared;

    /// <summary>
    /// The seconds after an action's start at which the client's animation of <paramref name="effectId"/> (a
    /// GrantedEffects Id) reaches its contacts, the action lasting <paramref name="seconds"/> (its requested duration);
    /// null when the clock is off or the data has a gap (noted once per class, effect and stance).
    /// </summary>
    private double[]? PlayerContacts(string? effectId, uint skillId, double seconds,
        Func<Poe2AttackTime.HandTag, double>? durationOfHand = null, int? comboPart = null)
    {
        if (!Poe2AnimationClips.Enabled || effectId is null) return null;
        effectId = ReadiedClip(effectId)!;
        string what = $"player {ClassRow.ObjectType} {effectId}";
        // The client asks for the duration its skill's stats give (0x141a48000; InstanceGemsPoe2.CastTimeStats): the
        // records now carry the cast time and speed the server's `seconds` is made of. Before, a record without
        // virtual_base_spell_cast_time_ms made every spell (and the weapon-granted Chaos Bolt) ask for 1.0 s.
        var (t, gap) = PlayerClips.Contact(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, seconds, durationOfHand, comboPart);
        if (t is null)
        {
            Poe2AnimationClips.NoteGap(what, gap!);
            return null;
        }
        return t.Contacts;
    }

    /// <summary>
    /// Where the contact of the clip the client plays for <paramref name="effectId"/> is (the event's model-space x, y:
    /// player-clips.json "contactAt"), or null when the data has none (a file written before it, or clips that may play
    /// put it in different places). The projectiles of a skill with projectile_uses_contact_position start there
    /// (<see cref="Poe2Projectiles.Fire"/>).
    /// </summary>
    private (float X, float Y)? PlayerContactAt(string? effectId, double seconds)
    {
        if (effectId is null) return null;
        var (t, _) = PlayerClips.Contact(ClassRow.ObjectType, ReadiedClip(effectId)!, MainHand?.Stance, OffHand?.Stance, seconds);
        return t?.ContactAt is { } p ? (p.X, p.Y) : null;
    }

    // When the client's action of `effect`, lasting `seconds`, spends the skill's use after its start (Poe2PlayerClips.UseSpentAt); 0: as it
    // starts. `otherwise`: when its effect comes here, for the clips whose time is not known (those of a pool that differ).
    // Channels (8) spend theirs when they finish, and the classes of 9 and 10 (Barrage, traps, grenades) have rules of their own.
    private double UseSpentAfter(Poe2Gems.Effect? effect, double seconds, double otherwise, Func<Poe2AttackTime.HandTag, double>? durationOfHand = null, int? comboPart = null)
    {
        if (!SpendsUseLater(effect) || !Poe2AnimationClips.Enabled || !(seconds > 0)) return 0;
        var (at, known) = PlayerClips.UseSpentAt(ClassRow.ObjectType, ReadiedClip(effect!.Id)!, MainHand?.Stance, OffHand?.Stance, seconds,
            effect.CooldownAt, effect.Is("Strike"), durationOfHand, comboPart);
        return known ? at ?? 0 : otherwise;
    }

    // A channel takes 8 instead of 2 (its vtable's +0x370).
    private static bool SpendsUseLater(Poe2Gems.Effect? effect) => effect?.CooldownAt is 3 or 4 || effect?.CooldownAt == 2 && !effect.Is("Channel");

    // The `then` chain the player's last attack played: how many parts it has, the part that comes next, when that attack began and until
    // when the chain goes on; and the one before it, which still counts while the last one has not begun.
    private readonly record struct PlayerClipChain(int Parts, int Next, double Begins, double Until);
    private PlayerClipChain _clipChain, _clipChainBefore;

    // Which part of its clip's `then` chain an attack plays that begins at `swing`, null without a chain. The actor's own rule, as for a
    // monster (Poe2AnimationClips.ThenNextPart): a chain of as many parts goes on, whatever the skill, until 0.6 s after its last part ended.
    private int? ClipPart(string? effectId, double swing, double now)
    {
        if (!Poe2AnimationClips.Enabled || !Poe2AnimationClips.ThenNextPart || ReadiedClip(effectId) is not { } clip
            || PlayerClips.Parts(ClassRow.ObjectType, clip, MainHand?.Stance, OffHand?.Stance) is not (> 1 and var parts)) return null;
        var last = now < _clipChain.Begins ? _clipChainBefore : _clipChain;
        return last.Parts == parts && swing < last.Until ? last.Next : 0;
    }

    // An attack plays that part from `swing` on, for so long.
    private void PlaysClipPart(string? effectId, int? part, double swing, double seconds, double now)
    {
        if (part is not int played || PlayerClips.Parts(ClassRow.ObjectType, ReadiedClip(effectId)!, MainHand?.Stance, OffHand?.Stance) is not (> 1 and var parts)) return;
        if (now >= _clipChain.Begins) _clipChainBefore = _clipChain;
        _clipChain = new(parts, (played + 1) % parts, swing, swing + seconds + Poe2AnimationClips.ChainSeconds);
    }

    /// <summary>How the clip of a slam carries the player and how far in front of it the contact is (cells), or null when
    /// the data has no such clip.</summary>
    private (Poe2PlayerClips.Travel Travel, double Contact)? PlayerTravel(string effectId, double seconds)
    {
        if (!Poe2AnimationClips.Enabled) return null;
        var (t, _) = PlayerClips.Contact(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, seconds);
        return t is { Travel: { } travel, ContactAt: { } at } ? (travel, Math.Max(0, -at.Y) / UnitsPerCell) : null;
    }

    // The first contact, or the share of the action time the earlier rule used.
    private double PlayerContact(string? effectId, uint skillId, double seconds, double share,
        Func<Poe2AttackTime.HandTag, double>? durationOfHand = null, int? part = null) =>
        PlayerContacts(effectId, skillId, seconds, durationOfHand, part) is [var first, ..] ? first : seconds * share;

    // The GrantedEffects Id of a player skill: a gem's effect, else the basic attack's (Punch: MeleeUnarmedPlayer; with a
    // weapon Default Attack: MeleePlayer, Poe2StartingSkills; the weapon's own: Melee1HMacePlayer, MeleeBowPlayer ...).
    internal string? PlayerEffectId(uint skillId) =>
        skillId != Poe2StartingSkills.PunchId && GemAttackOf(skillId) is { } g ? g.Gem.Effect.Id
        : skillId == Poe2StartingSkills.PunchId ? (MainHand?.Weapon is null ? "MeleeUnarmedPlayer" : "MeleePlayer")
        : skillId == Poe2StartingSkills.WeaponGrantedSkillId ? ReflectionGem?.Effect.Id ?? MainHand?.Grants?.Id
        : skillId == Poe2StartingSkills.BlockingSkillId ? BlockingEffect()
        : skillId == Poe2StartingSkills.WeaponAttackId ? WeaponAttackGem?.Effect.Id
        : null;

    private (uint Row, Poe2Gems.Gem? Gem)? _weaponAttackGem;

    // The gem table's row of the main hand's own basic attack (Mace Strike: Melee1HMacePlayer, with two maces MeleeMaceMacePlayer), as
    // Poe2StartingSkills.For grants its record; null when the table does not have it.
    private Poe2Gems.Gem? WeaponAttackGem
    {
        get
        {
            if (MainHand is not { Attack: { } attack } held) return null;
            if (!attack.Projectile && _gemTable.WeaponAttack(held.Wieldable ?? 0, OffHand?.Wieldable ?? 0) is { } own) return own;
            if (_weaponAttackGem?.Row != attack.EffectsPerLevelRow)
                _weaponAttackGem = (attack.EffectsPerLevelRow, _gemTable.Gems.FirstOrDefault(g => g.Levels.Any(l => l.EffectsPerLevelRow == attack.EffectsPerLevelRow)));
            return _weaponAttackGem?.Gem;
        }
    }

    // The gem of a melee attack without a slot, so that what goes by the skill's types, its own stats and its speed holds for it as for
    // any other strike: the weapon's own attack, and Punch with a bare hand. Default Attack with a weapon is that weapon's attack too
    // (ours: the client's row for it, MeleePlayer, is a bow's shot and a strike in one). Null for the bow and the crossbow.
    private Poe2Gems.Gem? DefaultStrike(uint skillId) =>
        skillId is not (Poe2StartingSkills.WeaponAttackId or Poe2StartingSkills.PunchId) ? null
        : MainHand?.Weapon is null ? skillId == Poe2StartingSkills.PunchId ? _gemTable.WeaponAttack(0, Poe2Gems.AnyWieldable) : null
        : WeaponAttackGem is { } own && own.Is("Melee") ? own : null;

    // What a melee swing covers (Poe2PlayerSwing): its damage patterns, the hand's maximum attack distance and the aim.
    private sealed record PlayerSwing(Poe2AnimationClips.Pattern[] Patterns, int HandMaximum, (int X, int Y) Aim);

    // The swing of a melee attack at the ground for hit k of count, or null (a gap, noted) when the data cannot tell.
    private PlayerSwing? SwingOf(string? effectId, double seconds, (int X, int Y) aim, int handMaximum, int k, int count, int? part = null)
    {
        if (!Poe2AnimationClips.Enabled || effectId is null || aim == (0, 0)) return null;
        effectId = ReadiedClip(effectId)!;
        var (patterns, gap) = PlayerClips.Swing(ClassRow.ObjectType, effectId, MainHand?.Stance, OffHand?.Stance, seconds, part);
        var swings = patterns is null ? null : Poe2PlayerSwing.Hits(patterns);
        if (swings is not null && swings.Length != 1 && swings.Length != count)
        {
            gap = $"{count} hits against {swings.Length} damage patterns";
            swings = null;
        }
        if (swings is null)
        {
            Poe2AnimationClips.NoteGap($"player {ClassRow.ObjectType} {effectId} swing", gap!);
            return null;
        }
        return new(swings.Length == 1 ? swings[0] : swings[k], handMaximum, aim);
    }

    // Whether a swing from the player's cell reaches the i-th monster where it is now.
    private bool Swings(PlayerSwing swing, (int X, int Y) player, int i, double now) => Swings(swing, player, MonsterCell(i, now), MonsterBody(i).TargetingSize);

    // The same for what stands at a cell and is so large.
    private static bool Swings(PlayerSwing? swing, (int X, int Y) player, (int X, int Y) at, double size) =>
        swing?.Patterns.Any(p => Poe2PlayerSwing.Covers(p, swing.Aim, (at.X - player.X, at.Y - player.Y), swing.HandMaximum, (int)size)) == true;

    // The walk while the player acts (Poe2ActionPace), by the stats the skill's record gave the client. The client's slowdown
    // (0x141c21c50) wants can_perform_skill_while_moving in the record (the action's vtable +0x58); Cyclone's class
    // (ActionTypes Cyclone, vtable 0x1437ecc20) always takes it.
    private void PaceWalk(uint skillId, double start, double seconds)
    {
        if (_paceOpen) EndPace(start);
        if (!ClientWalksDuring(skillId)) return;
        var stats = _player.Skills?.FirstOrDefault(s => s.Id == skillId)?.RecordStats;
        int Stat(string name) => Poe2SkillStatKeys.ByName.TryGetValue(name, out uint key)
            ? stats?.FirstOrDefault(s => s.Key == key).Value ?? 0 : 0;
        var effect = GemOf(skillId)?.Gem.Effect;
        bool cyclone = effect?.ActiveSkill is "cyclone" or "arctic_cyclone", channel = effect?.Id is "CyclonePlayer" or RaiseShieldEffect or BladeVortexEffect or HollowFormEffect or ReadyStancePoe2.Effect;
        double change = cyclone || Stat(Poe2SkillRecordStats.WalksWhileActing) != 0
            ? Poe2SkillRecordStats.PaceChangeWith(Stat(Poe2SkillRecordStats.PaceChange), Stat(Poe2SkillRecordStats.PacePenalty)) : 0;
        if (change == 0 && Walk.Pace is null) return;
        _paceAcceleration = change == 0 ? 0 : Stat(Poe2SkillRecordStats.PaceAcceleration);
        _paceOpen = channel;   // one action until its channel is finished, however many spins the server counts
        double contact = PlayerContact(PlayerEffectId(skillId), skillId, seconds, SpellReleasePoint);
        // The clip's own end is the action's: a share of the clip is that share of the time asked for.
        Walk.Pace = Poe2ActionPace.Action(Walk.Pace, start, start + contact, channel ? double.PositiveInfinity : start + seconds,
            change, _paceAcceleration, change == 0 ? 0 : Stat(Poe2SkillRecordStats.PaceLocked));
    }

    // For the tests: a stat of a skill's record as the client has it.
    internal int RecordStat(uint skillId, uint key) =>
        _player.Skills?.FirstOrDefault(s => s.Id == skillId)?.RecordStats?.FirstOrDefault(s => s.Key == key).Value ?? 0;

    private int _paceAcceleration;

    // The pace has no end yet: a channelled action's, ended by EndPace.
    private bool _paceOpen;

    private void EndPace(double now)
    {
        _paceOpen = false;
        Walk.Pace = Walk.Pace?.EndedAt(now, _paceAcceleration);
    }

    // The times of an attack's hits: the clip's contacts when there is one per hit, else the earlier rule's even shares
    // of the action (a count that differs is a gap).
    private double HitTime(double[]? contacts, int k, int count, double swing, double seconds, string? effectId)
    {
        if (contacts is { } c && c.Length == count) return swing + c[k];
        // Rolling Slam's quick clip (rolling_slam_..._03, under 1.35 s) has a contact more, 56 ms after the first. The client's class strikes at every
        // contact event, first with the first slam's set, from then on with the second's (0x141e94fe0, its byte +0x5a1). Ours: the second slam
        // is one blow, at the clip's last contact, where the other clips have it.
        if (effectId == "RollingSlamPlayer" && contacts is { } more && more.Length > count) return swing + (k < count - 1 ? more[k] : more[^1]);
        if (contacts is { Length: > 0 } && effectId is not null)
            Poe2AnimationClips.NoteGap($"player {ClassRow.ObjectType} {effectId} hits",
                $"{count} hits against {contacts.Length} contact events (which contact each hit is is not known)");
        return swing + seconds * (k + 1) / (count + 1);
    }
}