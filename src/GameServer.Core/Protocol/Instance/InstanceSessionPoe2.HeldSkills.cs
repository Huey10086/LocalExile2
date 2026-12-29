using System.Buffers.Binary;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Held skills (wave 84, <see cref="InstanceHeldPoe2"/>): what the client sends while a skill's button is held, and how
/// the hold goes on. In lockstep the client plays an action only from the server's 0x1c8 and does not repeat by itself,
/// so the server starts each next action of the hold when the last one ends (<c>HeldTick</c>), on the hold's target while
/// it lives, else at its latest aim. Here:
/// <list type="bullet">
/// <item>a use the client re-sends while the button stays held (0x1a5 options bit 4: the cursor moved onto a monster or
/// off it, or the target died) changes the hold's target and aim for its next action instead of starting a new one
/// over the action in progress (before, that cut the swing or cast short: its hits were dropped and its cost paid
/// again, and a channel such as Flameblast lost its stages);</item>
/// <item>the re-aims onto an object (0x1aa, 0x1a7) and at an absolute cell (0x1a9, 0x1a6) steer the hold as 0x1a8 does;</item>
/// <item>a held skill's key let go (0x1ad with its id) ends the hold as 0x1ac does;</item>
/// <item>each repeat starts when the last action ended, not at the next frame after it, so a held skill keeps its rate
/// (a frame of 33 ms late on every repeat made a 0.75 s Chaos Bolt about 4 % slower);</item>
/// <item>a heavy stun or a freeze of the player pauses the hold instead of ending it: the client still holds the button
/// (it goes on re-aiming and sends no new press), so the next action starts when the stun ends, at the target a
/// continuation named meanwhile (before, a monster's heavy-stunning hit stopped a held cast for good, live
/// 2026-11-30).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a held continuation (0x1a5 options bit 4) only re-aims the hold (env <c>Game_POE2_HELD_QUEUE</c>;
    /// on unless "0", which brings back the old answer: a new action at once over the one in progress).</summary>
    public static bool QueueHeldContinuations { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HELD_QUEUE") != "0";

    /// <summary>How far back (seconds) a held repeat may be dated to the end of the last action: one frame. A longer gap
    /// (an approach, a refused use) starts the repeat when it is found.</summary>
    public const double HeldCatchUp = FrameMs / 1000.0;

    /// <summary>The skill held now (the next action repeats it), null when none.</summary>
    public uint? HeldSkillId { get { lock (_lock) return _held?.SkillId; } }

    /// <summary>The held skill's target object for its next action, null when it goes at the ground.</summary>
    public uint? HeldTarget { get { lock (_lock) return _held?.Target; } }

    /// <summary>The held skill's aim for its next action, relative to the player.</summary>
    public (int X, int Y)? HeldAim { get { lock (_lock) return _held?.Aim; } }

    // The time a held repeat starts at: the end of the last action when that was within the last frame, so the repeats
    // keep the action's rate rather than the frame's.
    private double HeldStartTime(double now) => now - _attackFreeAt <= HeldCatchUp ? Math.Min(now, _attackFreeAt) : now;

    // The messages of a hold, before the other uses: null when the message is not one of them.
    private IReadOnlyList<byte[]>? HandleHeld(ReadOnlySpan<byte> message, double now)
    {
        if (InstanceSkillsPoe2.ReadUseSkill(message, out _) is { } use)
        {
            if (!InstanceHeldPoe2.IsContinuation(use)) _letGoEarly = null;     // pressed again: it is held
            return HeldContinuation(use, now);
        }
        if (InstanceHeldPoe2.ReadAimObject(message) is { } onObject) return ReAimHeldAtObject(onObject.SkillId, onObject.ObjectId, now);
        if (InstanceHeldPoe2.ReadAimAbsolute(message) is { } absolute)
        {
            var from = Walk.Cell(now);
            return ReAimHeld(absolute.SkillId, (absolute.X - from.X, absolute.Y - from.Y), now);
        }
        if (ReadReleaseSkill(message) is uint letGo) ReleaseQueuedUse(letGo, now);
        if (ReadReleaseSkill(message) is uint key && (_held?.SkillId == key || _heldCast?.SkillId == key || InStance(now) && _stance!.From == key))
        {
            if (LetGoTooEarly(key, now)) return [];
            _held = null;
            return ReleaseRegistered(now);
        }
        return null;
    }

    /// <summary>Whether a channelled spell let go before its base_minimum_channel_time_ms goes on until then (Incinerate 600 ms, Flameblast
    /// 490, Bonestorm 300): env <c>Game_POE2_SHORTEST_SPELL_CHANNEL</c>, on unless "0".</summary>
    public static bool ShortestSpellChannel { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SHORTEST_SPELL_CHANNEL") != "0";

    private uint? _letGoEarly;

    // The key of a channelled spell is up before its shortest time is over: the spell is let go when it is, unless the key is down again.
    private bool LetGoTooEarly(uint key, double now)
    {
        if (!ShortestSpellChannel || _spellChannel is not { } channel || channel.SkillId != key || _held?.SkillId != key) return false;
        double least = channel.Cast.Start + ShortestChannel(key);
        if (now >= least - 1e-6) return false;
        _letGoEarly = key;
        Schedule(least, t =>
        {
            if (_letGoEarly != key || _held?.SkillId != key) return [];
            (_letGoEarly, _held) = (null, null);
            return ReleaseRegistered(t);
        });
        return true;
    }

    // Whether the last press was a click on an object. Only the next press ends it: a button let go is re-sent no more, and
    // the client's own "let go" cannot be trusted here, it comes with the finger still down once the object is gone (live
    // 2026-12-25 16:20:44.713 and 16:20:49.254: an orb taken, Contagion cast 33 and 59 ms later without a press). With it,
    // the skill another key held at that press.
    private bool _objectClickHeld;
    private uint? _heldAtClick;

    // Whether a use is only the client's re-send of a held button that must start nothing. The client re-sends when what
    // is under the cursor changes, and an object near the player is used within a frame of the press, long before a finger
    // is off the button. The re-send then names the next object, the same one again, or the button's skill at the ground.
    // Answered as a new use, one click took two items or took one and cast (live 2026-12-25 14:35:35.111, 15:17:06.052),
    // and opened the stash twice (14:30:10.470, 24 ms after the click). So a re-send never uses an object, and after a
    // click on one the button starts no skill until it is pressed again. Another key's hold goes on; so does a held Move,
    // once the player has reached the object.
    private bool HeldClickRepeats(ReadOnlySpan<byte> message, double now)
    {
        if (InstanceSkillsPoe2.ReadUseSkill(message, out _) is not { } use) return false;
        bool onObject = ClicksObject(use);
        if (InstanceHeldPoe2.IsContinuation(use) || _objectClickHeld && (use.Flags & InstanceHeldPoe2.PressFlag) == 0)
            return onObject || _objectClickHeld && use.SkillId != _heldAtClick && (use.SkillId != ClickMoveSkill || WalksToObject);
        _objectClickHeld = onObject;
        _heldAtClick = _held?.SkillId;
        AdvancePickup(now);
        return false;
    }

    // Whether a use is a click on an object: an interaction, or any skill on what the server then uses instead of casting
    // (a ground item, an NPC or other usable object, a chest, a lift, a town portal). An attack on a breakable is an attack.
    private bool ClicksObject(UseSkillPoe2 use)
    {
        if (use.TargetId is not uint target) return false;
        if (use.SkillId == InstanceNpcsPoe2.InteractSkillId || _groundItems.ContainsKey(target) || IsUsable(target) || target == _portal?.Id) return true;
        if (ChestIndex(target) is int chest) return !_chests[chest].Breakable || use.SkillId == ClickMoveSkill;
        long exit = (long)target - ExitId(0);
        return exit >= 0 && exit < _exits.Count && _exits[(int)exit].Lift is not null;
    }

    // Whether the player is on the way to the object clicked (exits are walked to as a Move without its button).
    private bool WalksToObject => _pickup is not null || _talk is not null || _chestAction is not null || _portalWalk is not null || _exitWalk is not null
        || _clickPath is not null && !_clickHeld;

    // A use re-sent while the button is held, of the skill held: the hold's next action goes at what it names (a live
    // monster, or the ground); the action in progress plays on. Null (the use's usual paths) for a press, another
    // skill, or an object that is not a live monster (an item, an NPC, a chest).
    private IReadOnlyList<byte[]>? HeldContinuation(UseSkillPoe2 use, double now)
    {
        // The key that holds the stance, sent again as the cursor moves: the stance goes on.
        if (InStance(now) && _stance!.From == use.SkillId && InstanceHeldPoe2.IsContinuation(use)) return [];
        if (!QueueHeldContinuations || !InstanceHeldPoe2.IsContinuation(use) || _held is not { } held || held.SkillId != use.SkillId) return null;
        int? monster = use.TargetId is uint t ? MonsterIndex(t) : null;
        if (use.TargetId is not null && monster is null) return null;
        var from = Walk.Cell(now);
        var aim = use.TargetId is null ? (use.X, use.Y) : (use.X - from.X, use.Y - from.Y);
        _held = held with { Target = monster is not null ? use.TargetId : null, Aim = aim };
        if (_heldCast is { } cast && cast.SkillId == use.SkillId)
            _heldCast = cast with { Aim = aim, From = from, Now = now, Target = _held.Target, Monster = monster };
        return SteerRampage(use.SkillId, (from.X + aim.Item1, from.Y + aim.Item2), now) ?? SteerChariot(use.SkillId, (from.X + aim.Item1, from.Y + aim.Item2), now) ?? SteerCharge(use.SkillId, (from.X + aim.Item1, from.Y + aim.Item2), monster, now) ?? [];
    }

    // The next cast of a held curse or mark, null for another skill: the client sends one use for the whole hold and no further press (live
    // 2026-12-26, Despair), as with the attacks and spells. A curse whose target died goes on where it fell; a mark without a target,
    // or either without its mana, ends the hold.
    private IReadOnlyList<byte[]>? HeldCurse(HeldUse held, double now)
    {
        var kind = SkillKind(held.SkillId)?.Info.Kind;
        if (kind is not (Poe2SkillKinds.Kind.Curse or Poe2SkillKinds.Kind.Mark)) return null;
        if (!_skillCooldowns.Ready(held.SkillId, RepeatsCooldown(held.SkillId), now)) return [];     // the hold waits for it
        uint? target = held.Target is uint t && MonsterIndex(t) is not null ? t : null;
        var aim = held.Aim;
        if (held.Target is uint gone && target is null && MonsterSlot(gone) is int i)
        {
            var (fell, player) = (MonsterCell(i, now), Walk.Cell(now));
            aim = (fell.X - player.X, fell.Y - player.Y);
        }
        _held = null;                                                        // the use holds it again when it goes through
        if (target is null && kind == Poe2SkillKinds.Kind.Mark) return [];
        return UseSkillKind(new UseSkillPoe2(held.SkillId, held.Flags, 0, 0, target, aim.X, aim.Y), now) ?? [];
    }

    // Whether only a press uses this skill, not the key held on (one press = one use): what the data marks so
    // (InstantNoRepeatWhenHeld), and what a use of it switches or orders: a persistent buff, a banner, an Invocation,
    // Raging Spirits, persistent minions. No data says the latter; repeated every 67 ms, a switch would go off again
    // before the key is up (live 2026-12-26, 27 of 43 Spirit gems). The other skills go on while the key is held.
    private bool PressOnly(uint skillId)
    {
        if (HandSkillOf(skillId) is { } second) return second.Effect.Effect.Is(InstanceHeldPoe2.NoRepeatWhenHeld);
        return GemOf(skillId)?.Gem.Effect.Is(InstanceHeldPoe2.NoRepeatWhenHeld) == true
            || SkillKind(skillId)?.Info.Kind is Poe2SkillKinds.Kind.Persistent or Poe2SkillKinds.Kind.RagingSpirits or Poe2SkillKinds.Kind.PersistentMinion;
    }

    // A re-aim onto an object (0x1aa, 0x1a7): a live monster becomes the hold's target; anything else is a re-aim at its
    // cell when the server knows it, else ignored.
    private IReadOnlyList<byte[]> ReAimHeldAtObject(uint skillId, uint objectId, double now)
    {
        if (MonsterIndex(objectId) is not int monster) return [];
        var from = Walk.Cell(now);
        var cell = MonsterCell(monster, now);
        var aim = (cell.X - from.X, cell.Y - from.Y);
        var retarget = HeldRetarget(skillId, objectId, cell, now);
        if (_held is { } held && held.SkillId == skillId) _held = held with { Target = objectId, Aim = aim };
        if (BehaviourOf(skillId) is { } found)
        {
            if (found.Behaviour.ReAim is { } reAim && _heldCast is { } cast && cast.SkillId == skillId)
            {
                _heldCast = cast with { Aim = aim, From = from, Now = now, Target = objectId, Monster = monster };
                return [.. retarget, .. reAim(this, _heldCast)];
            }
            return retarget;
        }
        return [.. retarget, .. SteerCharge(skillId, cell, monster, now) ?? SteerApproach(skillId, aim, now)];
    }

    /// <summary>Whether a re-aim onto another monster during the held skill's action answers with S→C 0x1cb (env
    /// <c>Game_POE2_HELD_RETARGET</c>; off unless "1"). Off, and it should stay off: the message reaches the same Actor
    /// function as the client's own re-aim outside lockstep (0x141e69710), which drops the action's target object
    /// (SetTargetEntity 0x141988680 with null) and hands the new cell to the action's vtable +0x128. For an ordinary
    /// attack or spell that slot is the no-op 0x14010c9b0 (1,173 of the 1,213 action vtables, those with 0x14197b260 at
    /// +0x50), and the target-dropped hook +0x580 is the no-op too (1,204 of 1,213; 0x141970f00, which keeps the old
    /// target's position, is in 2). So the cast in progress stops following its monster and aims at its 0x1c8 cell (the
    /// monster's cell when the cast began), and never at the new monster: worse on screen, while the server's own
    /// release still goes at the first monster. The retarget that is real client behaviour is the next action's: the
    /// next 0x1c8 names the new monster (SetTargetEntity from the 0x1c8 case, 0x14215970c), which the hold already
    /// sends (live 2026-12-01: 54 of 54 repeats after a 0x1aa or a 0x1B continuation named the monster the client
    /// named). It cannot move the target highlight either: the outline is drawn from the client's input target selector
    /// (<c>[[+0x1d0]+0x3f0]+0xa8</c>, SetTarget 0x1401a3510 → its vtable +0x168 0x1401a55f0 → Targetable 0x1417e96e0 /
    /// 0x1417e9b00), which no server message sets. No log has ever carried a 0x1cb (the 2026-11-30 "worse" session had
    /// no 0x1aa at all: its stopped hold was the heavy stun, fixed since); see PORTING-POE2.md, "Held retarget".</summary>
    public static bool RetargetHeldActions { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HELD_RETARGET") == "1";

    /// <summary>This session's <see cref="RetargetHeldActions"/> (tests turn it on for one session).</summary>
    public bool RetargetHeld { get; set; } = RetargetHeldActions;

    // The action in progress is of the held skill and was aimed at another object: 0x1cb with the new monster's cell
    // makes it drop the old target object and re-aim there, as the client itself does outside lockstep. The next 0x1c8
    // of the hold names the new monster either way (StartAction 0x141e4d4d0 → SetTargetEntity 0x141988680 on the new
    // action). Nothing for the same monster moving (the client re-sends 0x1aa each cell).
    private IReadOnlyList<byte[]> HeldRetarget(uint skillId, uint objectId, (int X, int Y) cell, double now)
    {
        if (!RetargetHeld || now >= _attackFreeAt) return [];
        uint? before = _held is { } held && held.SkillId == skillId ? held.Target
            : _heldCast is { } cast && cast.SkillId == skillId ? cast.Target : objectId;
        return before == objectId ? [] : [InstanceHeldPoe2.ActionTarget(PlayerId, cell.X, cell.Y, _clientSequence)];
    }

    // A re-aim (0x1a8, 0x1a9, 0x1a6) of the skill held: its behaviour's ReAim, else the hold's aim at the ground and the
    // approach of a melee attack steered (a re-aim gets no answer), or a running charge (InstanceSessionPoe2.WarriorShields.cs), which gets one.
    private IReadOnlyList<byte[]> ReAimHeld(uint skillId, (int X, int Y) aim, double now)
    {
        if (ReAimRegistered(skillId, aim, now) is { } reAimed) return reAimed;
        if (_held is { Target: null } held && held.SkillId == skillId) _held = held with { Aim = aim };
        var from = Walk.Cell(now);
        return SteerCharge(skillId, (from.X + aim.X, from.Y + aim.Y), null, now) ?? SteerApproach(skillId, aim, now);
    }

    private IReadOnlyList<byte[]> SteerApproach(uint skillId, (int X, int Y) aim, double now)
    {
        // An attack that walks into range keeps the place it began with (recorded in the client, 2026-12-27: of a slam's range test while the key was
        // held, and of eight strikes, which stopped at their range from the first aim though the client re-aimed all the way, for the cursor goes
        // ahead with the camera); the new aim is the held skill's next use's.
        if (PlayerClientReach) return [];
        if (_approach is not null && _player.Skills?.FirstOrDefault(s => s.Id == skillId) is { } skill
            && AttackPoe2.Of(skill) is { Projectile: false } attack)
        {
            ApproachTick(now);
            var at = Walk.Cell(now);
            var way = GroundApproach(at, (at.X + aim.X, at.Y + aim.Y), skillId, attack, GemCombat(skillId), now);
            _approach = way.Walks ? way : null;
        }
        return [];
    }

    // ---- The player's own action and the walk (held skill + WASD, live 2026-11-30) ----

    /// <summary>Stats keys (Stats.datc64 row + 1) the client's "may this action go on while walking" test reads
    /// (action vtable +0x50 = 0x14197b260): can_perform_skill_while_moving and not cannot_perform_skills_while_moving.</summary>
    public static uint CanPerformSkillWhileMovingKey => 0x4616u;
    public static uint CannotPerformSkillsWhileMovingKey => 0x4a1fu;

    // The direction the player's action in progress faces (its 0x1c8 aim minus its from-cell), while it plays.
    private (int X, int Y) _actionFacing { get => _facedLast; set => (_facedLast, _walkedSince) = (value, null); }
    private (int X, int Y) _facedLast;
    // The direction walked after that action: she still faces it when she stands (InstanceSessionPoe2.StunFalls.cs).
    private (int X, int Y)? _walkedSince;

    // The direction held when the player's action in progress began (0, 0: he stood), which the client keeps beside it (Actor +0x41c, written
    // at 0x142220683), and until when a direction that has just ended an action ends no other (+0x430, 0.2 s, 0x142210dd0).
    private (double X, double Y) _heldAtStart;
    private double _moveCancelsFrom = double.NegativeInfinity;
    private const double MoveCancelPause = 0.2;

    // 1.0 can also signal walking through the effect type, even when the granted record has no
    // positive movement stat. A skill or player restriction takes priority over either permission.
    private bool ClientWalksDuring(uint skillId)
    {
        var skill = _player.Skills?.FirstOrDefault(s => s.Id == skillId);
        if (skill is null) return false;
        var stats = skill.RecordStats;
        static bool Banned((uint Key, int Value) stat) => stat.Key == CannotPerformSkillsWhileMovingKey && stat.Value != 0;
        if (stats?.Any(Banned) == true || _player.Stats?.Any(Banned) == true) return false;
        if (WalksCharging(skillId) || stats?.Any(st => st.Key == CanPerformSkillWhileMovingKey && st.Value != 0) == true) return true;
        if (GemOf(skillId) is { } gem) return gem.Gem.Effect.Is("UsableWhileMoving");
        return skillId == Poe2StartingSkills.WeaponAttackId && MainHand?.Attack is { Projectile: true };
    }

    // Each 0x1c8 the server starts for the player: in lockstep the client plays it from its from-cell (StartAction
    // 0x141e4d4d0 stores the cell at Actor +0x3bc; when the action is promoted, 0x141e50030 puts the player there whenever
    // it differs, 0x141e5008e-0x141e50144, mode 2) and, for an action it cannot perform while moving, holds the direction
    // walk until the action ends (0x141e5e000). The walk estimate does the same, so the next action's from-cell is where
    // the player stands instead of where a free walk would have taken it (before: a forward jump at each held repeat,
    // then a jump back when the next 0x63 reported the real cell, gateway-stun-session.log 17:09:03.075 / 03.295 and
    // 17:14:45.851 / 45.892).
    private void NotePlayerActions(IReadOnlyList<byte[]> sent, double now)
    {
        Span<int> v = stackalloc int[4];
        foreach (var m in sent)
        {
            if (m.Length < 17 || BinaryPrimitives.ReadUInt16BigEndian(m) != InstanceSkillsPoe2.ActionStartedId
                || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != PlayerId) continue;
            int at = 13;
            ushort flags = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(at));
            at += 2 + ((flags & 0x80) != 0 ? 4 : 0);
            bool ok = true;
            if (!ReferenceEquals(m, _exitWalk?.Started)) _exitWalk = null;
            if (!ReferenceEquals(m, _portalWalk?.Started)) _portalWalk = null;
            for (int i = 0; i < 4 && ok; i++) ok = InstanceMovementPoe2.TryReadCompactInt(m, ref at, out v[i]);
            if (!ok || at + 4 > m.Length) continue;
            uint skillId = AmmoOfShot(PlainSkill(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at))));
            if (IsInstant(skillId)) continue;       // no action on the client (InstanceSessionPoe2.ActionQueue.cs)
            if (_fuelBurn is { } burn && burn.SkillId != skillId) CutFuelChannel(now);   // InstanceSessionPoe2.Fuel.cs
            NoteHeavyStunWindow(skillId, now);   // the action's heavy stun window (InstanceSessionPoe2.Stun.cs)
            // The client's current action now (PlayerProjectileHit; the engine's echoes note it as they go out).
            NoteClientAction(skillId, Math.Max(now, _attackFreeAt));
            NotePlayerAction(skillId, now);   // the action queue's current action (InstanceSessionPoe2.ActionQueue.cs)
            if (_player.Skills?.Any(s => s.Id == skillId) != true) continue;
            // The client stands where the action starts; other per-frame work may have walked the estimate past the
            // last action's end before the next one was dated back to it (HeldStartTime).
            Walk.SetCell(v[0], v[1], now);
            if (ClientWalksDuring(skillId) || _attackFreeAt <= now) continue;
            _actionFacing = (v[2] - v[0], v[3] - v[1]);
            _heldAtStart = Walk.Walking && _clickPath is null ? Walk.Direction : default;
            Walk.PauseUntil(_actionPause = _attackFreeAt);
            if (_ownWay.Until < _attackFreeAt) _ownWay.Until = double.NegativeInfinity;     // the last action's
        }
    }

    /// <summary>Whether a direction held through an action walks on when that action is over (env <c>Game_POE2_HELD_WALK_GOES_ON</c>, on unless "0"): also
    /// when a channel is let go before its longest end, and behind a leap, a dash or a charge. The client keeps the direction and tries it again in
    /// each frame without an action (0x141e516f8).</summary>
    public static bool HeldWalkGoesOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HELD_WALK_GOES_ON") != "0";

    // Until when the last action that stands holds the walk, as it was when it began.
    private double _actionPause = double.NegativeInfinity;

    // That action ends earlier than it could have.
    private void FreeHeldWalk(double now)
    {
        if (!HeldWalkGoesOn || Walk.PausedUntil != _actionPause || _attackFreeAt >= _actionPause) return;
        Walk.PauseUntil(Math.Max(_attackFreeAt, WalkHeldUntil));
    }

    // Where the player's own action has carried or teleported him: a direction held through it goes on from there (through 0x1dd too, seen live at the stairs).
    private void SetDown((int X, int Y) cell, double now)
    {
        if (HeldWalkGoesOn && _clickPath is null) Walk.SetCell(cell.X, cell.Y, now);
        else Walk.Place(cell.X, cell.Y, now);
    }

    // A direction move while the player's action plays: whether the client keeps the action (0x141e5e000 on the 0x64
    // echo; 0x1422210a0 in build 27491293). An action it cannot perform while moving (action vtable +0x50 false) stays unless the skill has
    // active_skill_enable_movement_cancelling (0x4e2e, never in our records) or the move points against the direction held when the
    // action began, or, where he stood then, against the facing (dot product below 0, 0x14222137f-0x1422213f0); then it is cancelled when
    // its own gates allow (0x1422213f6-0x142221470) and the player walks, its clip's glide with it. A stop (0, 0) cancels nothing. A melee attack still walking into reach is left
    // to the older rule (the move ends it where the approach had got).
    // Within the action's lock_cancelling window even a move against it keeps it (0x141e5e3e6, its vtable
    // +0x290; InstanceSessionPoe2.ActionQueue.cs), until the window ends (HeldAgainstTick).
    private bool MoveKeepsAction(double dx, double dy, double now) =>
        // A mobile attack has no walk pause. A turn or stop must still preserve its pending hit and repeat clock.
        (_playerAction is { } active && active.Start <= now && (now < active.End || _paceOpen) && ClientWalksDuring(active.SkillId))
        || now < Walk.PausedUntil && _approach is null && !(_attack is { } a && a.Way.Walks && now < a.Way.Arrive)
        && (WithTheAction(dx, dy) >= (WalkRecords && Walk.ByRecords ? -NearRightAngle : 0) || PlayerActionLocked(now) || now < _moveCancelsFrom);

    // The client compares directions its echoes have bent, by up to 15 degrees: this near to a right angle its records decide (HasLeftTheAction).
    private const double NearRightAngle = 0.26;

    // How far a direction goes with the player's action in progress: the cosine against what the client compares it with.
    private double WithTheAction(double dx, double dy)
    {
        var (x, y) = _heldAtStart == default ? (_actionFacing.X, _actionFacing.Y) : _heldAtStart;
        double lengths = Math.Sqrt((dx * dx + dy * dy) * (x * x + y * y)), cosine = lengths > 0 ? (dx * x + dy * y) / lengths : 0;
        return Math.Abs(cosine) < 1e-6 ? 0 : cosine;
    }

    // The client asks again in every frame while the direction is held (its Actor's tick), so one pressed against an action that could not
    // be cancelled then ends it as soon as it can be: a slam's recovery is cut short by the key.
    private void HeldAgainstTick(double now)
    {
        if (!QueuePlayerActions || now >= Walk.PausedUntil || !Walk.Walking || _clickPath is not null || _playerLife <= 0
            || _roll is not null || PlayerStunBlocks(now) || !PlayerActionInProgress(now) || WalksUp(now)) return;
        var (dx, dy) = Walk.Direction;
        if (!MoveKeepsAction(dx, dy, now)) PrepareMove((int)Math.Round(dx * 180), (int)Math.Round(dy * 180), now);
    }

    // A use while a heavy stun or a freeze holds the player. The client still sends its input (live 2026-11-30
    // gateway.log 18:32:16.453: a fresh press of Chaos Bolt on 0x1086 during the stun of 15.252-17.264, held until the
    // release at 18.464) and in lockstep waits for the server's 0x1c8. A continuation names the hold's next target; a
    // press of a skill the hold can repeat becomes the hold, so its first action starts when the stun ends (HeldTick)
    // and the next ones while the button stays held. Sent at once, the 0x1c8 would wait in the Actor's queued slot
    // (+0x248, StartAction 0x141e4db61-0x141e4dc00) behind the stun, where a queued action older than
    // action_allowed_queue_time_override_ms (0x448f, 400 ms when 0, 0x141e4efc5-0x141e4f02a) is dropped.
    // A crossbow skill used before its load is done waits in the same way (LoadingAmmo).
    private IReadOnlyList<byte[]> UseDuringStun(UseSkillPoe2 use, double now)
    {
        if (HeldContinuation(use, now) is { } continued) return continued;
        if ((use.Flags & InstanceHeldPoe2.PressFlag) == 0 || InstanceHeldPoe2.IsContinuation(use)) return [];
        if (_player.Skills?.FirstOrDefault(s => s.Id == use.SkillId) is not { } skill) return [];
        // (Curses and marks pass too: every gem's record carries the hand's stats, InstanceGemsPoe2.Skill.)
        if (AttackPoe2.Of(skill) is null && BehaviourOf(use.SkillId) is null) return [];
        int? monster = use.TargetId is uint t ? MonsterIndex(t) : null;
        if (use.TargetId is not null && monster is null) return [];
        var from = Walk.Cell(now);
        var aim = use.TargetId is null ? (use.X, use.Y) : (use.X - from.X, use.Y - from.Y);
        _held = new(use.SkillId, use.Flags, monster is not null ? use.TargetId : null, aim);
        return [];
    }
}
