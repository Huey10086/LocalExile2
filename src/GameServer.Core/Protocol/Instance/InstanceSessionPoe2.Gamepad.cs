using System.Buffers.Binary;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skill bar a character starts with, and the gamepad's part of it (decoded statically on client 1.0.1, built
/// 2026-12-23). The bar has 37 slots: 0-12 are the keyboard's use_bound_skill1-13, 13-36 the gamepad's
/// use_gamepad_bound_skill1-24 (0x1401dd400), its twelve buttons (<see cref="PadButton"/>, table 0x14404d170) in the
/// primary and then in the secondary set. The other things a button can do (drink a flask, dodge ...: rows of
/// GamepadButtonBindAction) are entries of the same skill list, with the ids <see cref="PadActionId"/> makes; the
/// client only binds ids the list has (0x142536cf0). Interact is the exception: its button is a field of its own,
/// asked for with C→S 0x5d and set with S→C 0x6a. A client without any of this cannot attack, dodge or talk with a gamepad.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>A gamepad button's place in each of the two sets.</summary>
    public enum PadButton : byte { RB, RT, LB, LT, X, Y, B, A, Left, Up, Right, Down }

    /// <summary>GamepadButtonBindAction rows + 1.</summary>
    public enum PadAction : byte { LifeFlask = 2, ManaFlask = 3, DodgeRoll = 4, ToggleMap = 5, TownPortal = 6, Interact = 12, Last = 27 }

    public const byte FirstPadSlot = 13, PadSlotCount = 24;

    // Whether the last skill used came from a gamepad: the use's u8 after the flags is the button (live 2026-12-24 on 1.0.1:
    // 1 for RT, 5 for Y), 0xff with a mouse and for the dodge roll and the interaction.
    private bool _gamepadUse;

    /// <summary>The input device the client named last (<see cref="PlayerInputPoe2"/>): the opening's at first.</summary>
    public byte ClientDevice
    {
        get { lock (_lock) return _clientDevice; }
        init => _clientDevice = value;
    }

    private byte _clientDevice;

    // The client names a new device (C→S 0x200): the Player component follows once per change of its mode. Before the player is
    // in the world its creation holds it.
    private IReadOnlyList<byte[]> ChangeDevice(byte device)
    {
        byte before = PlayerInputPoe2.Mode(_clientDevice), mode = PlayerInputPoe2.Mode(device);
        _clientDevice = device;
        if (_wasdNamed && mode != before) _modeToAnswer = true;   // the stance goes and comes with it (InstanceSessionPoe2.WasdAim.cs)
        return InWorld && mode != before ? [PlayerInputPoe2.Update(PlayerId, mode)] : [];
    }

    private bool _gamepad => PlayerInputPoe2.Mode(_clientDevice) != 0;

    // Whether the player rolls and sprints by a direction held, the keys' or the stick's: the client turns the roll to it and has a
    // sprint of its own (InstanceSessionPoe2.Dodge.cs, .WasdSprint.cs).
    private bool MovesByDirection => _wasd || _gamepad;

    private void NoteGamepad(ReadOnlySpan<byte> message)
    {
        if (InstanceSkillsPoe2.ReadUseSkill(message, out _) is { SkillId: not (Poe2StartingSkills.DodgeRollId or InstanceNpcsPoe2.InteractSkillId or ClickMoveSkill) } use)
            _gamepadUse = use.Sequence < PadSlotCount;
    }

    // The 0x1c8 flags of an action at the ground. A gamepad has no cursor: it aims 30 to 80 cells away along the stick, and
    // the client ran there before it attacked (live 2026-12-24: 66 cells at walking speed, the stick turning all the
    // while). Its own rule for a gamepad is to stand without an enemy as the target, once its Player component says that a gamepad
    // is used (PlayerInputPoe2). The flag stays, for the server's own walk goes by it: the one that leaves a melee swing its step
    // (without it the player stood frozen, live 2026-12-28).
    private ushort GroundFlags(ushort flags) => _gamepadUse ? (ushort)(flags | StandsFlag) : flags;

    /// <summary>How far (cells) a gamepad's swing at the ground is aimed at least: beyond every weapon's reach. Ours; the client itself
    /// aims 30 to 80 cells away with the stick pushed.</summary>
    public const int GamepadSwingCells = 30;

    // With the stick at rest a gamepad aims next to the player. The client gives a swing its step when the player was walking, or when
    // its place is out of the weapon's reach (0x142220f60, 0x141c20aa0), so one from standing had none; in the real game it has (seen
    // there 2026-12-28). It goes the same way, only farther: a strike hits by its direction. A slam or a gem's area lands at its place.
    private (int X, int Y) GamepadSwingAim(uint skillId, AttackPoe2 attack, (int X, int Y) aim)
    {
        if (!_gamepadUse || attack.Projectile) return aim;
        if (GemAttackOf(skillId) is { } g ? AttacksPoe2.ShapeOf(g.Gem, g.Combat) != AttackShapePoe2.Strike : GemCombat(skillId) is not null) return aim;
        (double X, double Y) way = aim != (0, 0) ? aim : _walkedSince ?? _actionFacing;
        double length = Math.Sqrt(way.X * way.X + way.Y * way.Y);
        if (length == 0 || aim != (0, 0) && length >= GamepadSwingCells) return aim;
        return ((int)Math.Round(way.X / length * GamepadSwingCells), (int)Math.Round(way.Y / length * GamepadSwingCells));
    }

    private static ushort StandsFlag => InstanceSkillsPoe2.StandFlag;

    // Whether the player attacks from where it stands, as with WASD: nothing walks it into reach.
    private bool AttacksWhereItStands => _wasd || _gamepadUse;

    /// <summary>C→S 0x5d (wire 0x68, built at 0x140338ce4): u8 route, u8 the button to interact with (0-23). The client
    /// waits for the answer <see cref="SetInteractButtonId"/>.</summary>
    public const ushort BindInteractId = 0x5d;

    /// <summary>S→C 0x6a (wire 0x75; the local player's case at 0x1424ffce4 stores the byte at +0x7cb0): u8 route, u8 button.</summary>
    public const ushort SetInteractButtonId = 0x6a;

    /// <summary>The skill list id of a gamepad action, as the client makes it (0x14250c930).</summary>
    public static uint PadActionId(PadAction action) => 0x80080000u | (uint)action << 8;

    /// <summary>
    /// C→S and S→C 0x5e (wire 0x69 on 1.0.1): u8 route, u16 the gamepad targeting options. The client sends them after each change
    /// (0x14250cfd0, from the options pages 0x1403995a1 and 0x140399671 and the targeting button 0x1401b694a) and takes the server's
    /// (0x1425014c6) without an answer. It starts each session at 0 (0x1424fea19), so they last only when the server keeps them.
    /// <list type="bullet">
    /// <item>bit 0: targeting is on (the button);</item>
    /// <item>bits 1-3: the page in use, 1 automatic, 2 melee, 3 ranged. The client puts its own there; it sends 0;</item>
    /// <item>bits 4-7 melee, 8-11 ranged: a large selection area, distance weighting, aim overrides the soft lock, combat direction first;</item>
    /// <item>bits 12-13 melee, 14-15 ranged: the threat bias, 0 off, 1 low, 2 medium, 3 high.</item>
    /// </list>
    /// Only the client's input and interface code reads them: it picks the target and names it in the skill use, which the server goes by.
    /// </summary>
    public const ushort GamepadTargetingId = 0x5e;

    private ushort _gamepadTargeting;

    public static byte[] GamepadTargeting(ushort options) => new LoginWriter().U16(GamepadTargetingId).U8(0).U16(options).ToArray();

    /// <summary>The options of a C→S <see cref="GamepadTargetingId"/>; null for any other message.</summary>
    public static ushort? ReadGamepadTargeting(ReadOnlySpan<byte> m) =>
        m.Length >= 5 && BinaryPrimitives.ReadUInt16BigEndian(m) == GamepadTargetingId ? BinaryPrimitives.ReadUInt16BigEndian(m[3..]) : null;

    // UseBoundSkill (1) is a slot with a skill, and Interact has its own field.
    // A keyboard edit on an older profile must preserve any controller bindings in the save.
    private static readonly uint[] SavedPadActionIds =
        [.. Enumerable.Range(2, (int)PadAction.Last - 1).Where(a => a != (int)PadAction.Interact).Select(a => PadActionId((PadAction)a))];
    private static readonly uint[] PadActionIds = SavedPadActionIds;

    // Saved like the other slots (slot << 24 | 24 bits): an action under a code of its own, the interact button in a slot
    // the bar does not have.
    private const uint SavedPadAction = 0xfd0000;
    private const byte SavedInteractSlot = 0x3f;
    // The targeting options likewise.
    private const byte SavedTargetingSlot = 0x3e;
    // The forms of the weapon sets' talismans likewise: two bits for each set (.Forms.cs).
    private const byte SavedTalismanForms = 0x3d;
    // Bit n of a skill's own flags, under 0x40 + n: the skill.
    private const byte SavedSkillFlag = 0x40;

    // What the player chose for one skill (InstanceProtocolPoe2.KeptSkillFlags), by skill. The client puts it in its own list and
    // takes the server's in each skill list, so without it every list, and each area, took the choice back.
    private readonly Dictionary<uint, byte> _skillFlags = [];

    private byte SkillFlagsOf(uint skill) => _skillFlags.GetValueOrDefault(skill);

    private void KeepSkillFlags(uint skill, byte flags)
    {
        if (!_skillListIds.Contains(skill) || SkillFlagsOf(skill) == flags) return;
        if (flags == 0) _skillFlags.Remove(skill);
        else _skillFlags[skill] = flags;
        SaveSkillBar();
    }

    private byte? _interactButton;

    private static uint SavedSkill(uint id) =>
        id == ClickMoveSkill ? SavedMove : SavedPadActionIds.Contains(id) ? SavedPadAction | id >> 8 & 0xff : SavedSkillId(id);

    private static uint RestoredSkill(uint saved) =>
        saved == SavedMove ? ClickMoveSkill : (saved & 0xffff00) == SavedPadAction ? PadActionId((PadAction)(saved & 0xff)) : LoadedSkillId(saved);

    private void SaveSkillBar() => _onSkillSlots?.Invoke([.. _slots.Select(s => (int)((uint)s.Key << 24 | SavedSkill(s.Value)))
        .Concat(_interactButton is { } button ? [SavedInteractSlot << 24 | button] : [])
        .Concat(_gamepadTargeting != 0 ? [SavedTargetingSlot << 24 | _gamepadTargeting] : [])
        .Concat(!_talismanForms.SequenceEqual(FirstTalismanForms) ? [SavedTalismanForms << 24 | _talismanForms[0] | _talismanForms[1] << 2 | _talismanForms[2] << 4] : [])
        .Concat(_skillFlags.SelectMany(s => Enumerable.Range(0, 8).Where(bit => (s.Value >> bit & 1) != 0)
            .Select(bit => (int)((uint)(SavedSkillFlag + bit) << 24 | SavedSkill(s.Key))))).Order()]);

    private static byte PadSlot(PadButton button) => (byte)(FirstPadSlot + (byte)button);

    // Ours: a character without a saved bar gets its attack, first gem skill, dodge roll and flasks on buttons.
    private void DefaultSkillBar()
    {
        if (_interactButton is not null) return;
        _interactButton = (byte)PadButton.A;
        if (_slots.Keys.Any(slot => slot >= FirstPadSlot)) return;
        var skills = (_player.Skills ?? []).Select(s => s.Id).ToHashSet();
        uint attack = WeaponSkillOf(_player.Skills ?? []) ?? Poe2StartingSkills.PunchId;
        uint gem = skills.Where(InstanceGemsPoe2.IsGemSkill).Order().FirstOrDefault();
        void Bind(byte slot, uint id) { if (id != 0) _slots[slot] = id; }
        // Left mouse button, right mouse button and Q.
        if (_slots.Count == 0)
        {
            Bind(0, ClickMoveSkill);
            Bind(2, attack);
            Bind(3, gem);
        }
        Bind(PadSlot(PadButton.X), attack);
        Bind(PadSlot(PadButton.RT), attack);
        Bind(PadSlot(PadButton.Y), gem);
        Bind(PadSlot(PadButton.B), PadActionId(PadAction.DodgeRoll));
        Bind(PadSlot(PadButton.Left), PadActionId(PadAction.LifeFlask));
        Bind(PadSlot(PadButton.Right), PadActionId(PadAction.ManaFlask));
        Bind(PadSlot(PadButton.Up), PadActionId(PadAction.ToggleMap));
        Bind(PadSlot(PadButton.Down), PadActionId(PadAction.TownPortal));
    }

    // The whole bar, on entering.
    private IEnumerable<byte[]> SkillBarMessages()
    {
        DefaultSkillBar();
        yield return FullSkillList(SkillIds);
        if (_interactButton is { } button) yield return SetInteractButton(button);
        if (_gamepadTargeting != 0) yield return GamepadTargeting(_gamepadTargeting);
    }

    public static byte[] SetInteractButton(byte button) =>
        new LoginWriter().U16(SetInteractButtonId).U8(0).U8(button).ToArray();

    /// <summary>The button of a C→S <see cref="BindInteractId"/>; null for any other message.</summary>
    public static byte? ReadBindInteract(ReadOnlySpan<byte> m) =>
        m.Length >= 4 && BinaryPrimitives.ReadUInt16BigEndian(m) == BindInteractId && m[3] < PadSlotCount ? m[3] : null;

    private IReadOnlyList<byte[]> KeepGamepadTargeting(ushort options)
    {
        if (options != _gamepadTargeting)
        {
            _gamepadTargeting = options;
            SaveSkillBar();
        }
        return [];
    }

    private IReadOnlyList<byte[]> BindInteract(byte button)
    {
        _interactButton = button;
        SaveSkillBar();
        return [SetInteractButton(button)];
    }
}
