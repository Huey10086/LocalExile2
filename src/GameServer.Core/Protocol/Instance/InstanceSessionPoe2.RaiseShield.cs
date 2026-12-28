using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the client needs to know of the way a raised shield faces (PORTING-POE2.md, "Raise Shield"). The skill itself, its hold and
/// its end are the blocking skills' (InstanceSessionPoe2.HandSkills.cs), which hits it blocks InstanceSessionPoe2.ActiveBlock.cs, its
/// bash InstanceSessionPoe2.WarriorShields.cs, the walk's penalty the record's (InstanceSessionPoe2.PlayerClock.cs).
/// <para>The player walks with it at half speed, facing the cursor. The client walks during the action only when the skill's
/// record has can_perform_skill_while_moving (ShieldBlock's vtable +0x50) and takes the penalty from the record too. In
/// lockstep it does not turn by itself: it sends the held skill's re-aims and waits. S→C 0x1cb is refused for an action
/// performed while walking (0x14223b860), so each re-aim is answered with the player's orientation, locked, or the walk
/// would turn him where he goes (<see cref="ShieldUpkeep(List{byte[]}, double)"/>). Read on the 1.0.1 exe only.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const uint RaiseShieldGemHash = 3564806899;

    // Where the client was last told to face with the shield up; null when its orientation is not locked.
    private (int X, int Y)? _shieldFacing;

    // The shield let go within its shortest time: the client holds it until `Until`, unless another action takes its place.
    private (SkillCastPoe2 Up, ushort Sequence, double Until)? _shieldLowers;

    /// <summary>The smallest turn (radians) told to the client while a monster aimed at walks by; the cursor's own steps
    /// are larger.</summary>
    private const double ShieldTurnStep = 0.01;

    /// <summary>What the raised shield needs after each message and frame: the client told to face the aim, and that undone however
    /// the shield went down (let go, a stun, a roll, another skill, the shield taken off, death). An area change makes a new session
    /// and a new client object.</summary>
    private void ShieldUpkeep(List<byte[]> sent, double now)
    {
        if (!RaiseShieldHeld && _shieldLowers is null && _shieldFacing is null) return;
        // The end goes before the frame's other messages: a locked player ignores the facing of his next action.
        sent.InsertRange(0, ShieldEnded(now));
        sent.AddRange(ShieldTurned(now));
    }

    private IReadOnlyList<byte[]> ShieldUpkeep(IReadOnlyList<byte[]> answers, double now)
    {
        if (!RaiseShieldHeld && _shieldLowers is null && _shieldFacing is null) return answers;
        var sent = new List<byte[]>(answers);
        ShieldUpkeep(sent, now);
        return sent;
    }

    private List<byte[]> ShieldEnded(double now)
    {
        var sent = new List<byte[]>();
        if (RaiseShieldHeld) sent.AddRange(BlockTick(now));   // taken off while up: at once, not with the next frame
        if (RaisedShieldAt(now) is not null) return sent;
        _shieldLowers = null;
        if (_shieldFacing is not { } facing) return sent;
        _shieldFacing = null;
        sent.Insert(0, InstanceMovementPoe2.Orientation(PlayerId, facing.X, facing.Y, locked: false));
        return sent;
    }

    private List<byte[]> ShieldTurned(double now)
    {
        var sent = new List<byte[]>();
        if (!Poe2Build.Is101 || RaisedShieldAt(now) is not { } up) return sent;
        var aim = ShieldAim(up, now);
        if (aim == (0, 0)) return sent;
        if (_shieldFacing is { } facing)
        {
            double turn = Math.Atan2((double)facing.X * aim.Y - (double)facing.Y * aim.X, (double)facing.X * aim.X + (double)facing.Y * aim.Y);
            if (Math.Abs(turn) < ShieldTurnStep) return sent;
            sent.Add(InstanceMovementPoe2.Orientation(PlayerId, aim.X, aim.Y, locked: false));
        }
        _shieldFacing = aim;
        sent.Add(InstanceMovementPoe2.Orientation(PlayerId, aim.X, aim.Y, locked: true));
        return sent;
    }

    // Where the shield points, from the player's cell: at the monster the cursor is on, else where the button's last aim
    // was. After the button is let go the shield stays as it was.
    private (int X, int Y) ShieldAim(SkillCastPoe2 up, double now)
    {
        if (_held is not { } held || held.SkillId != up.SkillId) return _shieldFacing ?? up.Aim;
        if (held.Target is not uint target || MonsterIndex(target) is not int monster) return held.Aim;
        var from = Walk.Cell(now);
        var at = MonsterCell(monster, now);
        return at == from ? _shieldFacing ?? held.Aim : (at.X - from.X, at.Y - from.Y);
    }

    /// <summary>Whether the player holds the shield up at <paramref name="now"/>.</summary>
    public bool ShieldRaised(double now) { lock (_lock) return RaisedShieldAt(now) is not null; }

    // Raise Shield as the client has it: held, or let go within its shortest time.
    private SkillCastPoe2? RaisedShieldAt(double now)
    {
        if (_playerLife <= 0) return null;
        if (_block is { } up) return RaiseShieldHeld && _clientActionSkill == up.SkillId && BlockStands(up, now) ? up : null;
        return _shieldLowers is { } lowers && now < lowers.Until && _clientSequence == lowers.Sequence && _clientActionSkill == lowers.Up.SkillId
            && !PlayerStunBlocks(now) ? lowers.Up : null;
    }
}
