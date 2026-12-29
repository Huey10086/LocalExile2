using System.Buffers.Binary;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Sprinting (PORTING-POE2.md, wave 43; static work on Steam build 26744644, not yet seen live). Holding the dodge roll's
/// key sprints once the roll reaches its sprint_start event. PoE2 has no sprint skill or message: the server gives the
/// player the invisible buff post_dodge_roll_sprint (BuffDefinitions row 2737), which grants the flag is_sprinting and
/// base_move_speed_+%_from_sprint (Character.ot sprint_movement_speed_+% = 50). The client takes both from the player's
/// Stats: it walks at movement_velocity_+permyriad (key 0xec, 0x141dda660), plays the Sprint animations, and its 0x63
/// carries is_sprinting as its last byte (sender 0x142123030). So the server sends the stats, and its walk estimate goes
/// as much faster. The sprint ends when the key is let go (C→S 0x1ad with the dodge roll's id, or 0x1ac while sprinting),
/// when the player stops, uses another skill or dies, and when a hit knocks it down (InstanceSessionPoe2.SprintFall.cs).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Client stat keys (Stats.datc64 row + 1, build 26744644): is_sprinting (row 22341, read by the 0x63
    /// sender and the Actor), base_move_speed_+%_from_sprint (row 173, the buff's stat).</summary>
    public static uint IsSprintingStat => 0x564eu;
    public const uint MoveSpeedFromSprintStat = 0xae;

    /// <summary>The sprint's movement speed increase in percent: Metadata/Characters/Character.ot
    /// sprint_movement_speed_+% = 50 (the buff's base_move_speed_+%_from_sprint).</summary>
    public const int SprintMovementPercent = 50;

    /// <summary>When the sprint starts after the dodge roll's use, in seconds: the roll's sprint_start event
    /// (Metadata/Characters/Timelines/base_dodge_roll/base_dodge_roll.atl, GP_dodge_roll_base_01, time 0.5), for a roll of
    /// <see cref="DodgeRollSeconds"/>: a faster roll reaches it sooner.</summary>
    public const double SprintStartDelay = 0.5;

    /// <summary>How fast a sprint turns, in degrees a second: Character.ot dodge_roll_sprint_turn_rate, applied by the
    /// client's direction walk (0x1421ff900) while the player has <see cref="SprintTurnLimitStat"/>.</summary>
    public const int SprintTurnRate = 150;

    /// <summary>The stat keys of the turn: virtual_has_sprint_like_turn_rate_limit (row 29084), which the client would
    /// calculate from is_sprinting (0x14263d440) but does not for the player's list from the server, and
    /// dodge_roll_sprint_turn_rate (row 22170). Without the first the client turned at once (live 2026-12-24, two of two),
    /// 20 cells away from the server's arc.</summary>
    public static uint SprintTurnLimitStat => 0x719du;
    public static uint SprintTurnRateStat => 0x569eu;

    /// <summary>C→S 0x1ad (8 bytes, built by 0x14211f3e0 from the input manager 0x14017f270 when a skill's key is let go):
    /// u8 route, u32 skill id, u8.</summary>
    public const ushort ReleaseSkillId = 0x1ad;
    public const int ReleaseSkillLength = 8;

    /// <summary>Reads a 0x1ad: the skill whose key was let go, else null.</summary>
    public static uint? ReadReleaseSkill(ReadOnlySpan<byte> m) =>
        m.Length >= ReleaseSkillLength && BinaryPrimitives.ReadUInt16BigEndian(m) == ReleaseSkillId
            ? BinaryPrimitives.ReadUInt32BigEndian(m[3..]) : null;

    /// <summary>The sprint tutorial's QuestFlagComplete (Tutorial.datc64 row 98, <see cref="TutorialFlags"/> 99).</summary>
    public const string SprintTutorialFlag = "CompletedSprintTutorial";

    /// <summary>C→S 0x2e6 (4 bytes: u16 id, u16 state): the dodge roll's key, 1 when pressed (just before the roll's
    /// 0x1a5) and 0 when let go (just after its 0x1ac), live 2026-11-30. Build 26744644 sends no 0x1ad for the roll, and
    /// its 0x1ac also follows plain clicks, so without this a tap shorter than the sprint's start left the roll "held":
    /// the next walk started a sprint nothing ended, and the client ran towards the cursor.</summary>
    public const ushort RollKeyId = 0x2e6;

    /// <summary>Reads a 0x2e6: whether the roll's key is down, else null.</summary>
    public static bool? ReadRollKey(ReadOnlySpan<byte> m) =>
        m.Length >= 4 && BinaryPrimitives.ReadUInt16BigEndian(m) == RollKeyId ? BinaryPrimitives.ReadUInt16BigEndian(m[2..]) != 0 : null;

    // When the dodge roll whose key is still held was used (null: let go, or no roll), and whether the player sprints.
    private double? _rollHeldSince;
    private bool _sprinting;

    /// <summary>Whether the player is sprinting (the server sent is_sprinting).</summary>
    public bool Sprinting { get { lock (_lock) return _sprinting; } }

    // What a client message does to the sprint, before the message's own answer: a dodge roll holds the key (a roll while
    // sprinting goes on sprinting); a release, a stop, another skill or death ends it.
    private List<byte[]> SprintInput(ReadOnlySpan<byte> message, double now)
    {
        var sent = new List<byte[]>();
        if (!InWorld) return sent;
        // Told before the roll's own answer (.WasdSprint.cs). A sprint the option below keeps after the release keeps the key too.
        // Not with click-to-move: there the client runs to the cursor for as long as it takes the key for held.
        if (RealSprint && ReadRollKey(message) is bool down && _playerLife > 0 && (down || !SprintKeepsOnRelease || ClicksToMove)) sent.AddRange(down ? ShowSprintKey(true) : SprintKeyUp(now));
        // The mouse button of click-to-move is not the roll's key: held, it sends its use again every 80 ms (live 2026-12-28), and neither
        // that nor a click on the ground or its release takes the key back.
        // The same with WASD for the button of an attack held all along: it waits until the sprint is over; a new press ends the sprint.
        if ((ClicksToMove || _wasd) && (_sprinting || _rollHeldSince is not null) && (IsMoveButton(message) || IsHeldUseReleased(message))) return sent;
        if (InstanceSkillsPoe2.ReadUseSkill(message, out _) is { } use)
        {
            sent.AddRange(EndCoast(now));
            // The key was let go and only its least time held the sprint on: a new press is a new sprint, which the client starts by its stats
            // coming anew at the new roll's sprint_start. Not when the press starts no roll: the sprint then goes on.
            if (_sprintLetGo && !RollsOn(now) && use.SkillId == Poe2StartingSkills.DodgeRollId && (use.Flags & InstanceHeldPoe2.PressFlag) != 0) sent.AddRange(EndSprint(now, keyDown: true));
            _sprintLetGo = false;   // the key is down again: this roll decides
            if (use.SkillId == Poe2StartingSkills.DodgeRollId && _playerLife > 0)
            {
                _rollHeldSince = PlayerStunBlocks(now) ? null : RollOfThePress(now);   // a stunned player does not roll, so nothing starts a sprint
                // Whether a gamepad's button sends the 0x2e6 too was not seen: the press itself tells of it, once.
                if (_gamepad && !PlayerStunBlocks(now)) sent.AddRange(ShowSprintKey(true));
            }
            else if (SprintHolds(use, now) is null || !QueuePlayerActions) { _rollHeldSince = null; sent.AddRange(EndSprint(now)); }
        }
        else if (ReadReleaseSkill(message) is uint released && released == Poe2StartingSkills.DodgeRollId
                 || ReadRollKey(message) == false)
        {
            _rollHeldSince = null;
            // The option "sprint continues with move input" (C→S 0x2e8, wave 87) keeps a sprint while the player walks.
            if (!SprintKeepsOnRelease)
            {
                if (_gamepad) sent.AddRange(SprintKeyUp(now));
                sent.AddRange(ReleaseSprint(now));
            }
        }
        // 0x1ac (a held use let go) also follows a plain click (live 2026-11-29), so it ends a sprint under way but does
        // not take back a roll's hold before the sprint starts.
        else if (_sprinting && IsHeldUseReleased(message))
        {
            _rollHeldSince = null;
            if (!SprintKeepsOnRelease) sent.AddRange(ReleaseSprint(now));
        }
        else if (InstanceMovementPoe2.ReadDirectionMove(message, out _) is { IsStop: true })
        {
            _rollHeldSince = null;
            sent.AddRange(ReleaseSprint(now));
        }
        return sent;
    }

    /// <summary>For how long a sprint lets no attack start: 20 frames from its beginning. An attack pressed then waits, the sprint goes on, and both
    /// change at the end of them; an older sprint ends at the press. Recorded on the official server, 28 Dec, 1.0.1: 6 of 6 and 14 of 14, with
    /// one bow and one roll speed; whether other uses wait too was not seen.</summary>
    public const double SprintHoldsAttackSeconds = 20 * FrameMs / 1000.0;

    /// <summary>Whether a young sprint makes an attack wait (env <c>Game_POE2_SPRINT_HOLDS_ATTACK</c>; on unless "0").</summary>
    public static bool SprintHoldsAttackDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPRINT_HOLDS_ATTACK") != "0";

    private bool IsAttackUse(UseSkillPoe2 use) => _player.Skills?.FirstOrDefault(s => s.Id == use.SkillId) is { } skill && AttackPoe2.Of(skill) is not null;

    // Until when the sprint in progress makes a use pressed at `now` wait; null when it does not.
    private double? SprintHolds(UseSkillPoe2 use, double now) =>
        SprintHoldsAttackDefault && _sprinting && now < _sprintingSince + SprintHoldsAttackSeconds && (use.Flags & InstanceHeldPoe2.PressFlag) != 0 && IsAttackUse(use)
            ? _sprintingSince + SprintHoldsAttackSeconds : null;

    private static bool IsHeldUseReleased(ReadOnlySpan<byte> message) => message.Length >= 2 && BinaryPrimitives.ReadUInt16BigEndian(message) == ReleaseId;

    // A click on the ground, or a button held: over a monster the use sent again is the button's attack. Only a press starts another skill.
    private static bool IsMoveButton(ReadOnlySpan<byte> message) => InstanceSkillsPoe2.ReadUseSkill(message, out _) is { } use
        && (use is { SkillId: ClickMoveSkill, TargetId: null } || use.SkillId != Poe2StartingSkills.DodgeRollId && InstanceHeldPoe2.IsContinuation(use));

    /// <summary>
    /// When a hit fells the sprinting player (KeywordPopups Sprint: "If you are Hit while Sprinting you will be Heavily
    /// Stunned, causing you to fall over"): all_hits_stun_you, which lifts the player's immunity in the client
    /// (0x14221a963) and which only the server's buff sprint_heavy_stunnable grants. It holds from the end of the least
    /// sprint (Character.ot dodge_roll_sprint_minimum_time_ms = 100, the buff minimum_sprint_period with must_sprint, under
    /// which the client does not count it) to sprint_end_stun_linger_duration_ms = 200 after the sprint. must_sprint
    /// itself is not sent: the flag starts after it.
    /// </summary>
    public const double SprintMinimumSeconds = 0.1, SprintStunLingerSeconds = 0.2;

    /// <summary>Unwavering Stance: "Hits taken while Sprinting only cause 35% Heavy Stun buildup", of the whole bar a hit
    /// fills otherwise.</summary>
    public const double UnwaveringSprintBuildup = 0.35;

    /// <summary>"Cannot be Heavy Stunned while Sprinting" (the Deadeye's Running Assault, a unique): the client reads no
    /// such stat, so the server does not give the flag.</summary>
    public const string SprintStunImmuneStat = "cannot_be_heavy_stunned_while_sprinting";

    private double _sprintStunFrom = double.PositiveInfinity, _sprintStunUntil = double.NegativeInfinity;
    private bool _allHitsStunShown;   // whether the client has all_hits_stun_you

    private bool SprintStunnable(double now) =>
        now >= _sprintStunFrom && SprintCanFell(now)
        // A roll begun while sprinting has its dodge window, and its own sprint_start and least sprint.
        && now >= _rolledAt + SprintStartDelay * RollSeconds() / DodgeRollSeconds + SprintMinimumSeconds;

    // Without its least time, under which the client itself does not count the flag (must_sprint).
    private bool SprintCanFell(double now) =>
        now < _sprintStunUntil
        && PassiveStatBag().GetValueOrDefault(SprintStunImmuneStat) == 0
        // "Cannot be Heavy Stunned while Sprinting if you've been Hit Recently" (0x142642f40): by a hit before this one.
        && !(BagStat("cannot_be_heavy_stunned_while_sprinting_if_hit_recently") != 0 && _hitsTaken.Before(RecentlySeconds, now));

    // The client's flag follows it, and stays while the player lies there: a hit it plays late needs it still.
    private IEnumerable<byte[]> SprintStunFlag(double now)
    {
        bool shows = SprintStunnable(now) || _sprinting && _sprintToldWhole && SprintCanFell(now) || _allHitsStunShown && _playerPoise.HeavyStunned(now);
        if (_allHitsStunShown == shows) return [];
        _allHitsStunShown = shows;
        var buff = !_sprintToldWhole ? [] : shows ? TellBuff(SprintFallBuff, now) : HideBuff(PlayerId, SprintFallBuff, now);
        return [.. buff, .. InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(StunPoe2.AllHitsStunYouKey, _allHitsStunShown ? 1 : 0)])];
    }

    private IEnumerable<byte[]> SprintTick(double now) => [.. SprintKeyTick(now), .. SprintStep(now), .. SprintStunFlag(now), .. AgilityTick(now)];

    // Whether a roll plays that a press now does not replace.
    private bool RollsOn(double now) => _roll is { Motion: null } r && now < r.End - DodgeRollQueueSeconds;

    private static double SprintStartOf(DodgeRollMove r) => r.Began + (r.End - r.Began) * SprintStartDelay / DodgeRollSeconds;

    // When the roll that a press now can sprint out of began. A press during a roll starts none (InstanceSessionPoe2.Dodge.cs), and the
    // client sprints only at a roll's sprint_start: before that it is the roll in progress, after it none, until the key still held starts
    // the next one. Counted from the press, the sprint began without a roll: the stats alone, the old faster walk (live 2026-12-28).
    private double? RollOfThePress(double now)
    {
        if (!RealSprint || _sprinting || !RollsOn(now)) return now;
        var r = _roll!;
        return _sprintKeyToldUp < r.Began && now < SprintStartOf(r) ? r.Began : null;
    }

    // The roll's button held on through a sprint: a gamepad's client asks for the roll again, without the press flag, once
    // its own roll action has ended (live 2026-12-24, 2.2 and 2.6 s after the press). Only a new press rolls.
    private bool RepeatsRollWhileSprinting(ReadOnlySpan<byte> message) =>
        _sprinting && InstanceSkillsPoe2.ReadUseSkill(message, out _) is { SkillId: Poe2StartingSkills.DodgeRollId } use
        && (use.Flags & InstanceHeldPoe2.PressFlag) == 0;

    // The sprint starts at the roll's sprint_start while the key is held and the player walks; it ends at death. With click-to-move it
    // starts out of any roll: the client names its way to the cursor (0x63) only once it has is_sprinting.
    private IEnumerable<byte[]> SprintStep(double now)
    {
        if (_playerLife <= 0)
        {
            _rollHeldSince = null;
            return EndSprint(now);
        }
        if (_sprinting && (_rollHeldSince is not null || _sprintHeldOn)) RollIntoSprint(now);   // a roll while sprinting
        if (_sprinting) return WasdSprintStep(now);
        if (_rollHeldSince is not double since || now < since + SprintStartDelay * RollSeconds() / DodgeRollSeconds - (RealSprint ? WasdSprintLead : 0) || !(Walk.Walking || ClicksToMove && RollKeepsMove(now)) || PlayerStunBlocks(now)) return [];
        if (PassiveStatBag().GetValueOrDefault("cannot_sprint") != 0) return [];
        double rollSeconds = RollSeconds();
        (_sprinting, _sprintingSince) = (true, now);
        if (ClicksToMove && _queuedUse?.Use.SkillId == ClickMoveSkill || (ClicksToMove || _wasd) && _queuedUse is { Pressed: false }) _queuedUse = null;   // a held button's: sent again when the sprint is over
        if (ClicksToMove || _wasd) _held = null;   // nor does the server go on with the attack by itself; the button's next use after the sprint begins it anew
        _sprintMinions = ActiveMinions(now).Count(m => m.Persistent);
        List<byte[]> wolf = [.. WolfSprintChanged(now)];
        (_sprintStunFrom, _sprintStunUntil) = (now + SprintMinimumSeconds, double.PositiveInfinity);
        List<byte[]> buffs = [.. TellSprintBuffs(now)];
        BeginWasdSprint(since, rollSeconds);
        RollIntoSprint(now);   // the roll goes on to its end (InstanceSessionPoe2.Dodge.cs)
        Walk.SetSpeed(SprintSpeed(), now);
        Walk.LimitTurn(SprintTurn, now);
        // The sprint tutorial is done once the player sprints: the client never sent its 0x23d 0x63 (live 2026-11-30), so
        // without its flag the hint came back on every load and after each sprint.
        // What slows him counts with the sprint's own stats from its start ("slows have no potency while sprinting").
        return [.. wolf, .. PlayerDebuffsChanged(now), .. buffs, .. SheetUpdate(SprintStats(true)), .. CureRandomAilment("remove_random_ailment_when_you_start_sprinting", now),
            .. _questFlags.Contains(SprintTutorialFlag) ? [] : SetQuestFlags([SprintTutorialFlag])];
    }

    // Told whole, a hit fells no longer once the sprint is over: the flag and its buff go with it (46 of 46), and stay SprintStunLingerSeconds
    // more only when the sprint bumps into something (11 of 11; the client's clip SprintEndBonk). Recorded on the official server, 28 Dec, 1.0.1.
    private IEnumerable<byte[]> EndSprint(double now, bool keyDown = false, bool lingers = false)
    {
        if (!_sprinting) return [];
        _sprinting = _sprintHeldOn = _sprintLetGo = false;
        List<byte[]> wolf = [.. WolfSprintChanged(now)];
        _sprintStunUntil = now >= _sprintStunFrom ? now + (lingers || !_sprintToldWhole ? SprintStunLingerSeconds : 0) : double.NegativeInfinity;   // not out of its first moments
        Walk.SetSpeed(_walkSpeed, now);
        Walk.LimitTurn(null, now);
        List<byte[]> buffs = _sprintToldWhole ? [.. HideBuff(PlayerId, SprintBuff, now), .. EndMustSprint(now)] : [];
        return [.. keyDown ? [] : ShowSprintKey(false), .. wolf, .. PlayerDebuffsChanged(now), .. buffs, .. _sprintToldWhole ? SprintStunFlag(now) : [], .. SheetUpdate(SprintStats(false)), .. GuardAfterSprint(now), .. ReleaseVenom(now), .. SwarmAfterSprint(now)];
    }

    // The final movement_velocity_+permyriad the player has without the sprint (its stat list's, as last sent).
    private int MovementPermyriad => 100 * (_sekhemas?.LastSpeed ?? 0) +
        (_player.Stats ?? []).Where(s => s.Key == Poe2CharacterStats.MovementVelocityPermyriad).Select(s => s.Value).FirstOrDefault();

    /// <summary>The movement speed increase the sprint gives now: <see cref="SprintMovementPercent"/>, halved by 1.0's
    /// Unwavering Stance (the client's virtual_effective_sprint_movement_speed_+%, 0x14263d370, halves the higher of the
    /// sprint's own stat and Agility's, so <see cref="MoveSpeedFromSprintStat"/> is sent whole).</summary>
    private int SprintBonusPercent() => World.Poe2PassiveStats.SprintBonus(PassiveStatBag(),
        SprintMovementPercent + (World.Poe2PassiveStats.Enabled ? _sprintMinions * S(PassiveStatBag(), "sprint_movement_speed_+%_per_active_persistent_minion") : 0));

    // "... increased Movement Speed while Sprinting per Persistent Minion": those there are as the sprint begins (ours: the client
    // moves by the speed it was sent then).
    private int _sprintMinions;

    // The walk speed without any movement speed stat, and with what the player's stats give now: worn boots, a passive and
    // the weight of armour move it while the session runs.
    private readonly double _baseWalkSpeed;
    private double _walkSpeed => _baseWalkSpeed * Math.Max(1000, 10000 + MovementPermyriad) / 10000 * PlayerActionSpeed;

    // The walk estimate at the speed the player has now; after a message or a tick, which may have changed the stats.
    private void SyncWalkSpeed(double now)
    {
        double speed = SprintBenefits ? SprintSpeed() : _walkSpeed;
        if (Math.Abs(speed - Walk.Speed) > 1e-9) Walk.SetSpeed(speed, now);
    }

    // The player's stat list with the sheet's values, every key a movement speed change can take away included.
    internal void KeepSheetStats(Poe2CharacterStats.Sheet sheet, IEnumerable<uint>? gone = null)
    {
        var keys = sheet.Stats.Select(s => s.Key).Append(Poe2CharacterStats.MovementVelocityPermyriad).Concat(gone ?? []).ToHashSet();
        _player = _player with { Stats = [.. (_player.Stats ?? []).Where(s => !keys.Contains(s.Key)), .. sheet.Stats] };
    }

    // A stats update sends the walk speed without the sprint: while sprinting, the sprint's stats go out after it.
    internal IEnumerable<byte[]> SprintStatsAgain() => SprintBenefits ? InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, WithSheetDefences(SprintStats(_sprinting)), _player.WeaponSetStats, _weaponSet) : [];

    // The final movement_velocity_+permyriad while sprinting: the sprint's increase is one of the increases (the client
    // reads virtual_effective_sprint_movement_speed_+% into their sum, 0x142640c83), so the worn armour slows it too.
    private int SprintPermyriad() => 100 * (_sekhemas?.LastSpeed ?? 0) + CurrentSheet().MovementPermyriadWith(SprintBonusPercent());

    // The walk speed while sprinting.
    private double SprintSpeed() => _baseWalkSpeed * Math.Max(1000, 10000 + SprintPermyriad()) / 10000 * PlayerActionSpeed;

    // The player's whole stat list (the update replaces the list, as for the equipment) with the sprint's stats on or off:
    // the final movement_velocity_+permyriad with or without the sprint's increase, and with what slows the player.
    private IReadOnlyList<(uint Key, int Value)> SprintStats(bool on)
    {
        int permyriad = on && _sprintFast || _agilityLeft > 0 ? SprintPermyriad() : MovementPermyriad;
        uint[] keys = [IsSprintingStat, MoveSpeedFromSprintStat, Poe2CharacterStats.MovementVelocityPermyriad,
            SprintTurnRateStat, SprintTurnLimitStat, SprintBenefitsStat, MoveSpeedFromAgilityStat,
            .. _sprintToldWhole ? [.. SprintFlags, EffectiveSprintSpeedStat, StunPoe2.MustSprintKey, StunPoe2.AllHitsStunYouKey] : Array.Empty<uint>()];
        return
        [
            .. (_player.Stats ?? []).Where(s => !keys.Contains(s.Key)),
            (IsSprintingStat, on ? 1 : 0),
            (MoveSpeedFromSprintStat, on && _sprintFast ? SprintMovementPercent : 0),
            (Poe2CharacterStats.MovementVelocityPermyriad, permyriad),
            .. _agilityLeft > 0 ? [(SprintBenefitsStat, 1), (MoveSpeedFromAgilityStat, SprintMovementPercent)] : _agilityShown ? [(SprintBenefitsStat, 0), (MoveSpeedFromAgilityStat, 0)] : Array.Empty<(uint, int)>(),
            // The client's getter (0x142b74a70) takes the player's own value over Character.ot's: 150, not 300.
            (SprintTurnRateStat, SprintTurn * (RealSprint ? WasdSprintTurnRateSent / SprintTurnRate : 1)), (SprintTurnLimitStat, on && _sprintTurns ? 1 : 0),
            .. !_sprintToldWhole ? Array.Empty<(uint, int)>() :
            [
                .. SprintFlags.Select(k => (k, on ? 1 : 0)), (EffectiveSprintSpeedStat, on && _sprintFast ? SprintMovementPercent : 0),
                (StunPoe2.MustSprintKey, _mustSprint ? 1 : 0), (StunPoe2.AllHitsStunYouKey, _allHitsStunShown ? 1 : 0),
            ],
        ];
    }
}