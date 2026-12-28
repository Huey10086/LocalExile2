using System.Buffers.Binary;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// WASD play. The client sends its input mode (C→S 0x62: mode 1 WASD, 0 click-to-move) and, while the Player component is
/// in combat stance, the cursor's cell (mode 2) or the object under it (mode 3). It turns the player only when the server
/// answers: the stance as a Player update and each aim as S→C 0x1dc. Without them the player faces where it walks, and an
/// attack aimed far away walks it there first.
/// Layouts from the WaystoneWorks 0.5.5h notes (docs/protocol/movement.md), readers compared with the 1.0.1 client: the
/// Player update's 0x0400 / 0x1000 (0x1420f67e8), 0x1dc (wire 0x1f1), 0x2a6 (wire 0x2c6). Not looked up on 1.0.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>S→C: turn an object to a cell; and the seconds its turn takes, sent before a stance change.</summary>
    public const ushort SetAimTargetId = 0x1dc, OrientationLerpId = 0x2a6;

    /// <summary>The Player update's flags: the combat stance byte and the input mode byte after it.</summary>
    public const ushort HasCombatStance = 0x0400, HasInputMode = 0x1000;

    // The input mode in use: with WASD the client is in combat stance, where an attack never walks the player.
    // A gamepad has no cursor to face, whatever input mode the client named last.
    private bool _wasd => _wasdNamed && PlayerInputPoe2.Mode(_clientDevice) == 0;
    private bool _wasdNamed;

    // Click-to-move: the opening names the mouse (1; live 2026-12-28), and no 0x62 comes unless the mode changes. Its sprint is the same
    // as WASD's, but goes to the cursor (InstanceSessionPoe2.WasdSprint.cs).
    private bool ClicksToMove => Poe2Build.Is101 && !_wasdNamed && !_gamepad && (_clicksNamed || _clientDevice == PlayerInputPoe2.Mouse);
    private bool _clicksNamed;

    // The mode and the cursor's cell still to be answered.
    private bool? _modeToAnswer;
    private (int X, int Y)? _aimToAnswer;

    /// <summary>S→C 0x1dc: object header, u8 kind (0: a cell), i32 x, i32 y; big-endian.</summary>
    public static byte[] SetAimTarget(uint objectId, int x, int y) =>
        new LoginWriter().U16(SetAimTargetId).U32(objectId).U32(0).U8(0).U16(0).U8(0).U32((uint)x).U32((uint)y).ToArray();

    /// <summary>The turn time (S→C 0x2a6: header, f32, u8), then the Player update with the stance and the input mode.</summary>
    public static byte[][] StanceChange(uint objectId, bool wasd, byte device = 0)
    {
        const ushort flags = HasCombatStance | HasInputMode;
        return
        [
            new LoginWriter().U16(OrientationLerpId).U32(objectId).U32(0).U8(0).U16(0)
                .U32(BitConverter.SingleToUInt32Bits(wasd ? 0.05f : 0.2f)).U8(0).ToArray(),
            InstanceProgressionPoe2.ComponentUpdate(objectId, InstanceProgressionPoe2.PlayerComponent,
                [flags & 0xff, flags >> 8, wasd ? (byte)1 : (byte)0, device != 0 ? device : wasd ? (byte)4 : (byte)1]),
        ];
    }

    // C→S 0x62: kept for the next frame, also before the player is in the world (the mode comes on entering).
    private bool NoteAim(ReadOnlySpan<byte> message, double now)
    {
        if (message.Length < 4 || BinaryPrimitives.ReadUInt16BigEndian(message) != Poe2ClientMessages.InputModeId) return false;
        switch (message[3])
        {
            case 0 or 1:
                _modeToAnswer = _wasdNamed = message[3] == 1;
                _clicksNamed = !_wasdNamed;
                _aimToAnswer = null;
                break;
            case 2 when message.Length >= 12:
                _aimToAnswer = (BinaryPrimitives.ReadInt32BigEndian(message[4..]), BinaryPrimitives.ReadInt32BigEndian(message[8..]));
                break;
            case 3 when message.Length >= 8:
                if (MonsterIndex(BinaryPrimitives.ReadUInt32BigEndian(message[4..])) is int monster) _aimToAnswer = MonsterCell(monster, now);
                break;
        }
        return true;
    }

    // One answer a frame, with the latest aim; none during a dodge roll or a sprint, which face the way they go.
    private IReadOnlyList<byte[]> AimTick(double now)
    {
        var sent = new List<byte[]>();
        if (_modeToAnswer is not null)
        {
            _modeToAnswer = null;
            sent.AddRange(StanceChange(PlayerId, _wasd, Poe2Build.Is101 ? PlayerInputPoe2.Mode(_clientDevice) : (byte)0));
        }
        if (_aimToAnswer is { } aim)
        {
            _aimToAnswer = null;
            if (PlayerInputPoe2.Mode(_clientDevice) == 0 && _playerLife > 0 && !_sprinting && !RollKeepsMove(now)) sent.Add(SetAimTarget(PlayerId, aim.X, aim.Y));
        }
        return sent;
    }

    // WASD and a gamepad: whether a melee attack on a monster is out of its reach, a strike's dash included, so that it goes at the ground
    // towards it from where the player stands. With the monster as the action's target the client walks up to it.
    private bool SwingsShortOf(int monster, uint skillId, AttackPoe2 attack, double now)
    {
        if (!AttacksWhereItStands || attack.Projectile) return false;
        int dash = 0;
        if (GemAttackOf(skillId) is { } g)
        {
            if (g.Gem.Effect.Id == FlickerStrike || NeverWalks(g.Gem.Effect)) return false;     // Flicker Strike looks for its own target
            if (AttacksPoe2.ShapeOf(g.Gem, g.Combat) == AttackShapePoe2.Strike) dash = StrikeDash(g.Gem, skillId);
        }
        return WalkUp(Walk.Cell(now), monster, skillId, attack, GemCombat(skillId), now, dash).Way.Walks;
    }
}
