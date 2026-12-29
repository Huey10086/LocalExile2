using System.Buffers.Binary;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the client is told about its own skill keys (<see cref="InstanceInputAnswersPoe2"/>; Agents/docs/poe2-client-messages.md, "The answers to
/// the skill keys"): 0x1ae for every use, 0x1af or 0x1b0 for every aim, 0x1b1 for every key let go. The client keeps the skill of the last 0x1ae as
/// the one held (Player +0x21c) until 0x1b1. While one is held the slowdown of its action lasts to the action's end; with none it goes from
/// movement_speed_while_performing_action_locked_duration_% on (0x142222ab1). So the walk here (<see cref="NoteHeldKey"/>) goes by the same key.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether <see cref="Answer"/> tells the client of its keys, and the walk goes by what it was told (env
    /// <c>Game_POE2_INPUT_ANSWERS</c>; on unless "0": neither).</summary>
    public static bool InputAnswersDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_INPUT_ANSWERS") != "0";

    /// <summary>This session's <see cref="InputAnswersDefault"/>.</summary>
    public bool InputAnswers { get; set; } = InputAnswersDefault;

    // The skill the client has as held (its Player +0x21c), by what it was told. A held Move has a place of its own there (+0x234).
    private uint? _toldHeld;

    // Whether this client is told of its keys at all.
    private bool _tellsKeys;

    // A key let go whose channel goes on here for a while.
    private (byte[] Message, uint Skill, uint? Only)? _letGoOwed;

    /// <summary>The skill the client has as held, null when none.</summary>
    public uint? ToldHeldSkill { get { lock (_lock) return _toldHeld; } }

    /// <summary>What goes to the client for one of its messages: <see cref="Handle"/>'s answers, and for a skill key the confirmation of the key
    /// itself, in the order the official server has them in a frame (recorded 28 Dec, 1.0.1).</summary>
    public IReadOnlyList<byte[]> Answer(ReadOnlySpan<byte> message, double now)
    {
        lock (_lock)
        {
            if (!InputAnswers || !InWorld || LeavingTo is not null) return Handle(message, now);
            _tellsKeys = true;
            double at = GameTime(now);
            if (InstanceSkillsPoe2.ReadUseSkill(message, out _) is { } use)
            {
                if (_playerLife <= 0) return Handle(message, now);
                var cell = Absolute(use.TargetId is null, use.X, use.Y, at);
                byte[] told = InstanceInputAnswersPoe2.Used(PlayerId, use, cell.X, cell.Y);
                if (use.SkillId != ClickMoveSkill)
                {
                    _letGoOwed = null;
                    NoteHeldKey(use.SkillId, at);
                }
                var answers = Handle(message, now);
                // An action that waits in the client is dropped by a confirmation with this option, so that one goes first.
                return (use.Options & InstanceInputAnswersPoe2.DropsWaiting) != 0 ? [told, .. answers] : [.. answers, told];
            }
            if (AimAnswer(message, at) is { } aim) return [aim, .. Handle(message, now)];
            bool release = IsHeldUseReleased(message);
            if (!release && ReadReleaseSkill(message) is null) return Handle(message, now);
            uint? only = release ? null : ReadReleaseSkill(message);
            byte[] up = only is uint key ? InstanceInputAnswersPoe2.LetGo(PlayerId, key, message[7]) : InstanceInputAnswersPoe2.LetGo(PlayerId);
            uint? channel = ChannelInProgress(at);
            var sent = Handle(message, now);
            if (channel is uint skill && _toldHeld is not null && (only is null || only == _toldHeld) && !sent.Any(FinishesPlayerChannel) && ChannelInProgress(at) == skill)
            {
                _letGoOwed = (up, skill, only);
                return sent;
            }
            KeyLetGo(only, at);
            return [.. sent, up];
        }
    }

    private (int X, int Y) Absolute(bool relative, int x, int y, double now)
    {
        if (!relative) return (x, y);
        var from = Walk.Cell(now);
        return (from.X + x, from.Y + y);
    }

    private byte[]? AimAnswer(ReadOnlySpan<byte> message, double now)
    {
        if (InstanceSkillsPoe2.ReadAim(message) is { } relative)
        {
            var (x, y) = Absolute(true, relative.X, relative.Y, now);
            SteerAction(relative.SkillId, (x, y), now);
            return InstanceInputAnswersPoe2.Aimed(PlayerId, relative.SkillId, x, y);
        }
        if (InstanceHeldPoe2.ReadAimAbsolute(message) is { } absolute)
        {
            SteerAction(absolute.SkillId, (absolute.X, absolute.Y), now);
            return InstanceInputAnswersPoe2.Aimed(PlayerId, absolute.SkillId, absolute.X, absolute.Y);
        }
        // With the object's own cell (232 of 236 to the cell). One whose place is not known here gets no answer.
        if (InstanceHeldPoe2.ReadAimObject(message) is not { } on || (TargetCell(on.ObjectId, now) ?? StandingCell(on.ObjectId)) is not { } place) return null;
        SteerAction(on.SkillId, place, now);
        return InstanceInputAnswersPoe2.Aimed(PlayerId, on.SkillId, place.X, place.Y, on.ObjectId);
    }

    private void KeyLetGo(uint? only, double now)
    {
        if (_toldHeld is uint held && (only is null || only == held)) NoteHeldKey(null, now);
    }

    // The channel the client plays for the player. At 0x1b1 it ends a channel of its own accord, as at 0x1cc (Player vtable +0x130), after the
    // channel's shortest time only. Some go on here after the key (to a last beat, a shot, an attack), so the client is told when they end.
    private uint? ChannelInProgress(double now) =>
        _timed is { } t ? t.Skill
        : _playerAction is { } a && (now < a.End || _paceOpen) && GemOf(a.SkillId)?.Gem.Effect.Is("Channel") == true ? a.SkillId : null;

    private bool FinishesPlayerChannel(byte[] m) => m.Length > 6 && BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.FinishChannelId
        && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == PlayerId;

    // The let go that waited for its channel's end.
    private IReadOnlyList<byte[]> WithOwedLetGo(IReadOnlyList<byte[]> sent, double now)
    {
        if (_letGoOwed is not { } owed || !sent.Any(FinishesPlayerChannel) && ChannelInProgress(now) == owed.Skill) return sent;
        _letGoOwed = null;
        KeyLetGo(owed.Only, now);
        return [.. sent, owed.Message];
    }
}
