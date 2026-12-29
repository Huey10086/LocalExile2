using System.Buffers.Binary;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>PoE2 instance-connection messages that differ from <see cref="InstanceProtocol"/> (PORTING-POE2.md, waves 8–9).</summary>
public static class InstanceProtocolPoe2
{
    /// <summary>
    /// S→C 0x11 on PoE2: PoE1's encryption switch plus one byte, read in plaintext before the switch. The dispatcher
    /// (0x1421220f0, case at 0x1421221be) does not use it: it builds the Salsa20 pair from the 0x14 key (info +0x38) with
    /// the client flag, as PoE1 and the login connection do, so <see cref="InstanceKeyring.Ciphers"/> stays correct.
    /// </summary>
    public static byte[] StartEncryption(byte u8 = 0) => new LoginWriter().U16(Poe2Build.Opening(InstanceProtocol.StartEncryptionId)).U8(u8).ToArray();

    public const ushort AreaGeneratedId = 0x9a, EnterAreaId = 0x23, LocalPlayerId = 0x24, CreateObjectId = 0x2f7;

    public const ushort FrameEndId = 0x2f4, FrameLengthId = 0x2f5;

    public const ushort ConnectInstanceId = 0x29, ChangeAreaId = 0x2f1, LeavingId = 0x355;

    public const ushort MonsterTypesId = 0x21;

    public const ushort PauseRequestId = 0x1ff, PauseStateId = 0x1fe;

    /// <summary>C→S 0x1ff (4 bytes; sent by 0x142129330 / 0x1421293a0): PoE1's 0x1d4 with the route byte. u8 route, u8 1 =
    /// pause, 0 = resume. The client counts its requests (instance +0x2734) and sends only the first pause and the last
    /// resume, where 0x141003e60 allows a pause (not in towns); live it pauses while it loads an area.</summary>
    public static bool? ReadPauseRequest(ReadOnlySpan<byte> m) =>
        m.Length >= 4 && BinaryPrimitives.ReadUInt16BigEndian(m) == PauseRequestId ? m[3] != 0 : null;

    /// <summary>S→C 0x1fe (world group, class 0x14350c430, read 0x142184420): PoE1's pause state 0x1d3 behind the entity
    /// header. u8 flags: bit 0 → +0x20, bit 1 → +0x21; the world is paused while both are set.</summary>
    public static byte[] PauseState(bool paused) =>
        new LoginWriter().U16(PauseStateId).U32(0).U32(0).U8(0).U16(0).U8(paused ? (byte)0x03 : (byte)0x00).ToArray();

    public const ushort SkillListId = 0x66;

    /// <summary>
    /// S→C 0x66 (read 0x142153f60; game state case 0x142106d28): the skills the player can put on the skill bar. The
    /// client keeps them, sorted by id, at game +0x7640 +0x140 as 0x44-byte entries; the skill picker (SkillsList
    /// 0x140c6b060 → 0x142139640) offers each entry whose id is a skill of the player's Actor
    /// (<see cref="ActorSkillsPoe2"/>), so a granted skill is not selectable without it. u8 route, u8 merge (0 = replace
    /// the list, 0x1421386c0; else update entries, 0x142138af0), u8 count, then per entry: u32 skill id (big-endian),
    /// u8 (+4: the player's choices for the skill, <see cref="KeptSkillFlags"/>), 5 bytes (+5: the skill bar slots holding the skill, bit n = slot n, as the client's own bind 0x142138c90
    /// sets them), u8 a [u8 if a] (+0x3e), u8 b [u8 if b] (+0x40), u8 (+0xa: the weapon sets the skill may
    /// be used with, bit n = set n; <paramref name="setsOf"/>, else <see cref="AllWeaponSets"/>), 3 bytes (+0xb: <see cref="SkillSwitch"/>,
    /// <paramref name="switchOf"/>), 24 bytes (+0x26), 24 bytes (+0xe). The rest is written as 0.
    /// On build 26744644 (case 0x142116218) the full list goes to 0x142148000 and a merge to 0x142148430, which only
    /// overwrites entries it finds by id: a merge cannot add a skill to the list (InstanceSessionPoe2.SkillListUpdate).
    /// </summary>
    public static byte[] SkillList(IReadOnlyList<(uint Id, ulong Slots)> skills, bool merge = false, Func<uint, SkillSwitch>? switchOf = null,
        Func<uint, byte>? setsOf = null, Func<uint, byte>? flagsOf = null)
    {
        var w = new LoginWriter().U16(SkillListId).U8(0).U8(merge ? (byte)1 : (byte)0).U8(checked((byte)skills.Count));
        foreach (var (id, slots) in skills)
        {
            w.U32(id).U8(flagsOf?.Invoke(id) ?? 0);
            for (int i = 0; i < SkillBarSlotBytes; i++) w.U8((byte)(slots >> (8 * i)));
            var on = switchOf?.Invoke(id) ?? default;
            w.U8(0).U8(0).U8(setsOf?.Invoke(id) ?? AllWeaponSets).U8(on.Set1).U8(on.Set2).U8(on.Set3).Bytes(new byte[24]).Bytes(new byte[24]);
        }
        return w.ToArray();
    }

    /// <summary>The boxes "Used with weapon set N" of a skill, all ticked (each clears or sets its bit of the entry's +0xa,
    /// 0x142522ae0). The gem panel (0x140be04f0) takes a set out of a gem's when the entry has neither the set's bit nor its
    /// switch; without a set left it says "Not usable with current Weapon Set settings" and disables the icon, so no click on
    /// it binds the skill or switches it on (live 2026-12-25). That a skill starts with every set is inferred from
    /// the gem item's own mask, which the client's constructor sets to 7 (0x1421f67d5); the official value is not known.</summary>
    public const byte AllWeaponSets = 7;

    /// <summary>A persistent skill's switch in a skill list entry, per weapon set (+0xb: the client's 0x140bf90f0 reads the
    /// byte of the set in hand): 0 = off, else on, for a minion skill how many minions. Off, the skill menu offers
    /// "Activate" when the set's pool has the Spirit (0x140bf9170), else nothing; on, "Deactivate".</summary>
    public readonly record struct SkillSwitch(byte Set1, byte Set2, byte Set3)
    {
        public static readonly SkillSwitch On = new(1, 1, 1);
        public byte At(int weaponSet) => weaponSet switch { 0 => Set1, 1 => Set2, _ => Set3 };
        public bool In(int weaponSet) => At(weaponSet) != 0;

        /// <summary>The sets it is on for, bit n = set n.</summary>
        public int Sets => (In(0) ? 1 : 0) | (In(1) ? 2 : 0) | (In(2) ? 4 : 0);
        public static SkillSwitch Of(int sets, byte value = 1) =>
            new((sets & 1) != 0 ? value : (byte)0, (sets & 2) != 0 ? value : (byte)0, (sets & 4) != 0 ? value : (byte)0);
    }

    public const ushort SkillConfigId = 0x67;

    /// <summary>C→S 0x67 (1.0: wire 0x72, write 0x14215fd90; sent by 0x1424f8600 for all three weapon sets and by
    /// 0x1424f87b0 for one, after the client set its own entry): one skill's whole entry as in <see cref="SkillList"/>
    /// behind the route byte. Its weapon sets (+0xa) and its
    /// switch are read here.</summary>
    public static (uint SkillId, byte Sets, SkillSwitch Switch)? ReadSkillConfig(ReadOnlySpan<byte> m)
    {
        if (m.Length < 7 || BinaryPrimitives.ReadUInt16BigEndian(m) != SkillConfigId) return null;
        int at = 3 + 4 + 1 + SkillBarSlotBytes;
        for (int optional = 0; optional < 2; optional++)
        {
            if (at >= m.Length) return null;
            at += m[at] != 0 ? 2 : 1;
        }
        return m.Length == at + 1 + 3 + 48 ? (BinaryPrimitives.ReadUInt32BigEndian(m[3..]), (byte)(m[at] & AllWeaponSets), new(m[at + 1], m[at + 2], m[at + 3])) : null;
    }

    /// <summary>The bits of a skill entry's flags byte (+4) that the client sets for the whole skill (build 27643583: 0x142536f80): 5
    /// from the gamepad targeting page (0x14036ed1e), 7 from the skill panel (0x140bc6c5d). Its bits 1, 4 and 6 come with the 24
    /// bytes at +0xe, which are not kept.</summary>
    public const byte KeptSkillFlags = 0xa0;

    /// <summary>The <see cref="KeptSkillFlags"/> of a skill's C→S <see cref="SkillConfigId"/>; null for any other message.</summary>
    public static (uint SkillId, byte Flags)? ReadSkillFlags(ReadOnlySpan<byte> m) =>
        ReadSkillConfig(m) is { } config ? (config.SkillId, (byte)(m[7] & KeptSkillFlags)) : null;

    /// <summary>The skill entry's slot mask is 5 bytes: 40 skill bar slots.</summary>
    public const int SkillBarSlotBytes = 5, SkillBarSlots = 8 * SkillBarSlotBytes;

    public const ushort SetSkillSlotId = 0x5c;

    /// <summary>C→S 0x5c (8 bytes, sent by 0x142112ea4 after the client bound the slot itself): PoE1's 0x4e with a u32
    /// id. u8 route, u8 slot, u32 skill id (big-endian; 0 clears the slot). Slot 0 is the left mouse button.</summary>
    public static (byte Slot, uint SkillId)? ReadSetSkillSlot(ReadOnlySpan<byte> m) =>
        m.Length >= 8 && BinaryPrimitives.ReadUInt16BigEndian(m) == SetSkillSlotId
            ? (m[3], BinaryPrimitives.ReadUInt32BigEndian(m[4..])) : null;

    /// <summary>S→C 0x21 (read 0x14215aac0, write 0x14215a9e0): PoE1's 0x20 with the route byte. u16 count and u16
    /// preload (big-endian), then count × raw u16 MonsterVarieties row and count × u8 level; the client registers
    /// "&lt;variety Id&gt;@&lt;level&gt;" per pair (<see cref="MonsterObjectPoe2.TypePath"/>).</summary>
    public static byte[] MonsterTypes(IReadOnlyList<(ushort Row, byte Level)> types)
    {
        var w = new LoginWriter().U16(MonsterTypesId).U8(0).U16((ushort)types.Count).U16((ushort)types.Count);
        foreach (var (row, _) in types) w.U8((byte)row).U8((byte)(row >> 8));
        foreach (var (_, level) in types) w.U8(level);
        return w.ToArray();
    }

    /// <summary>S→C 0x134 (1.0 wire 0x146, class 0x143ac7148, read 0x142545cc0, instance dispatcher case 0x14250bec8): u8
    /// route, u8 bool (+0x2305), u32 (+0x2970, or a callback once in the world), u8 MiniQuestStates row (+0x2328), the scene
    /// a town stands in from its next change on. What the first two are was not found: both are sent as the 0 they start at,
    /// before the world is entered, so only the scene changes. The client reads this row when a quest flag changes in the
    /// town (0x141815470), not on entering: that scene is 0x1e's (<see cref="AreaInstancePoe2"/>), and both must agree.</summary>
    public const ushort TownSceneId = 0x134;

    public static byte[] TownScene(byte miniQuestState) =>
        new LoginWriter().U16(TownSceneId).U8(0).U8(0).U32(0).U8(miniQuestState).ToArray();

    /// <summary>
    /// S→C 0x2f1 (instance dispatcher, third switch case 2 at 0x1421250c0): PoE1's change area 0x2b2. u8 route, u16
    /// destination WorldAreas HASH16 (+0x18, looked up by 0x1423e3f10), u8 (+0x1a; PoE1 had a u16 loading screen
    /// row). The handler shows the loading screen and calls 0x14211fc50(this, 1), which sends C→S
    /// <see cref="LeavingId"/> once.
    /// </summary>
    public static byte[] ChangeArea(ushort destinationHash16, byte u8 = 0) =>
        new LoginWriter().U16(ChangeAreaId).U8(0).U16(destinationHash16).U8(u8).ToArray();

    /// <summary>S→C 0x28 (1.0: wire 0x2d, reader 0x14253b8b0): why the server ends the connection. Its handler (0x14250967e →
    /// 0x142506c50) stores the code and the text and closes the socket itself.</summary>
    public const ushort DisconnectId = 0x28;

    /// <summary>The reason without a message. When the connection ends the client logs and shows "Abnormal disconnect: " with the
    /// reason's text (0x1411d3150): the message's own, else the BackendErrors row of code - 1 (0x1411ce070). Only this code,
    /// the one after the table's last (738 rows in 1.0, 742 in 1.0.1: 0x140148513), has no text, and then nothing is shown. A connection that just closes gets code 0xf,
    /// "An unexpected disconnection occurred." (0x142509557). 0.5.5 compares with 0x2d2 (0x14101d6aa).</summary>
    public static ushort NoDisconnectReason => (ushort)0x2e7;

    /// <summary>S→C <see cref="DisconnectId"/>: u8 route, u16 code (a BackendErrors row + 1), the text to show in its place.</summary>
    public static byte[] Disconnect(ushort code, string text = "") =>
        new LoginWriter().U16(DisconnectId).U8(0).U16(code).WStr(text).ToArray();

    /// <summary>
    /// S→C 0x29 (reader 0x142152020, class size 0x98; handled by the in-game state's slot 0xf8, 0x14100b2a0, "Got
    /// Instance Details"): PoE1's connect to instance 0x27 (<see cref="InstanceTransfer.ConnectInstance"/>) with the
    /// route byte first and one more u8 last. In 0.5.5e: u8 route, str host, u16 port, u32 IPv4 (big-endian), u32, u16
    /// area HASH16 (+0x8c), u32 ticket (+0x40), u8, u8, 64-byte instance key, 8 bytes, u8. The client then opens a new
    /// instance connection with the ticket and keeps the old one until the new one is up.
    /// <para>0.5.5f, found live (PORTING-POE2.md, wave 36): the u32 before the area is gone and the area is followed by
    /// the length-prefixed field the login's 0x14 gained (<see cref="Login.InstanceInfoPoe2"/>), sent empty: u8 route, str
    /// host, u16 port, u32 IPv4, u16 area HASH16, u16 length + bytes, u32 ticket, u8, u8, key, 8 bytes, u8.</para>
    /// </summary>
    public static byte[] ConnectInstance(string host, ushort port, uint ticket, ushort areaHash16, byte[] key64)
    {
        uint ip = BinaryPrimitives.ReadUInt32BigEndian(System.Net.IPAddress.Parse(host).GetAddressBytes());
        return new LoginWriter().U16(ConnectInstanceId).U8(0).Str(host).U16(port).U32(ip).U16(areaHash16).Blob([]).U32(ticket)
            .U8(0).U8(0).Fixed(key64, 64).Fixed(new byte[8], 8).U8(0).ToArray();
    }

    /// <summary>
    /// S→C 0x2f4 (id only; built by the world-group factory 0x142186c20, class 0x143506450): PoE1's frame end 0x2b5. The
    /// PoE2 client runs in lockstep on localhost (Network Mode "auto"): until frames arrive the world neither runs nor is
    /// drawn (the screen stays the fog colour behind the HUD, mana does not regenerate). Live 2026-11-03: 0x2f5 then one
    /// 0x2f4 every 33 ms draws the area and the player.
    /// </summary>
    /// <remarks>1.0.0 (wire 0x318, reader 0x142169f80) has a compact number after the id; Game_POE2_FRAME_VALUE sets it.</remarks>
    public static byte[] FrameEnd() => [FrameEndId >> 8, FrameEndId & 0xff, FrameValue];

    /// <summary>The same with the frame's number, which on the official server grows by one with every frame of an area (28 Dec, 1.0.1, 194,971 frames). The
    /// client keeps it for the frame it plays (0x14252e190, world +0x6d8) and some fifteen of its places ask whether it has grown since they last ran.</summary>
    public static byte[] FrameEnd(uint number)
    {
        var w = new LoginWriter().U16(FrameEndId);
        InstanceProtocol.CompactUInt(w, number);
        return w.ToArray();
    }

    private static readonly byte FrameValue = byte.TryParse(Environment.GetEnvironmentVariable("Game_POE2_FRAME_VALUE"), out byte v) ? v : (byte)1;

    /// <summary>S→C 0x2f5 (same factory, class 0x14350c330: u8 at +0x10): PoE1's frame length 0x2b6, the length in ms of
    /// the server frames that follow.</summary>
    public static byte[] FrameLength(byte ms) => [FrameLengthId >> 8, FrameLengthId & 0xff, ms];

    /// <summary>
    /// C→S 0x9a (11 bytes): PoE1's 0x7d with the route byte. u8 (0), u32 BE tile hash, u32 BE doodad hash, sent once the
    /// client has generated the area; the values match its "Tile hash" / "Doodad hash" log lines (live 2026-11-03).
    /// </summary>
    public static (uint Tile, uint Doodad)? ReadAreaGenerated(ReadOnlySpan<byte> m)
    {
        if (m.Length < 11 || BinaryPrimitives.ReadUInt16BigEndian(m) != AreaGeneratedId) return null;
        return (BinaryPrimitives.ReadUInt32BigEndian(m[3..]), BinaryPrimitives.ReadUInt32BigEndian(m[7..]));
    }

    /// <summary>
    /// S→C 0x24 (class 0x1434e6210, write 0x141f3ce30; dispatcher case 0x142123014): PoE1's 0x22. u8 route, u8 slot, u32
    /// entity id. The handler finds the local player whose slot (+0x181) is the byte, sets its +0x184 to the id and has
    /// 0x142133390 store the id in the world's per-slot arrays (+0x608 / +0x630), where create object 0x2f7 looks it up
    /// to pick the local player. The client creates one local player per connection, slot 0 (ctor 0x142103a60).
    /// </summary>
    public static byte[] SetLocalPlayer(uint entityId, byte slot = 0) =>
        new LoginWriter().U16(LocalPlayerId).U8(0).U8(slot).U32(entityId).ToArray();

    /// <summary>
    /// S→C 0x23 (class 0x14350b338, write 0x142157e80, read 0x1421582b0; dispatcher case 0x14212306d): PoE1's enter
    /// area 0x21, with its fields moved into one entry per local player. u8 route, compact u32 (+0x1f8), u8 bits (+0x1fc,
    /// +0x1fd, +0x1fe), u8 count of entries: two stash tab lists (0x142176240, u16 count first), u8 count of u32 pairs,
    /// wstr, bytes[3] (PoE1's flag bits); then u8 count of player records (+0x110, 0x68 bytes each).
    /// <para>The handler gives the message to every local player (0x14210c170), which takes the record whose entity id is
    /// its own (+0x184, set by 0x24) and returns early without one. A record: u32 entity id; u8 bits 0–5 = index of its
    /// entry above, bit 6 → +7, bit 7 → +6 (+6 set: look up a skill); u8 flags (bit 0 → +8, bit 1 → +9, bit 2 → +0xa;
    /// the reader's default is +8 = 1); u8 +5; three rows of Data/Balance/CharacterShapeshiftBasicSkills.dat (0x141f4d170,
    /// 0xff = none), one per weapon set, copied to the local player's +0x7980; u16 count of u16 (at most three kept).
    /// Each weapon inventory panel (rows 2/3, 14/15, 79/80 → set 0, 1, 2; 0x142606af0) reads its set's row without a
    /// null check (0x14049849b), so all three must be valid; the table has exactly three rows.</para>
    /// </summary>
    public static byte[] EnterArea(params uint[] localPlayerIds) => EnterArea([], localPlayerIds);

    /// <summary>Enter area with the personal stash's tabs in each entry's first list (<see cref="InstanceStashPoe2"/>;
    /// PoE1 sends its personal tabs in 0x21's first list, its trade tabs in the second).</summary>
    public static byte[] EnterArea(IReadOnlyList<InstanceStash.Tab> stash, params uint[] localPlayerIds) =>
        EnterArea(stash, [], localPlayerIds);

    /// <summary>Enter area with the personal stash's tabs in each entry's first list and the Merchant's tabs in its second
    /// (<see cref="InstanceStashPoe2.TradeTabs"/>): the entry's handler 0x1420fd140 copies the first list to the stash
    /// manager's kind-0 list (+0x3b10) and the second to its kind-2 list (+0x3b40), then runs 0x1420fb8c0 on the latter.</summary>
    public static byte[] EnterArea(IReadOnlyList<InstanceStash.Tab> stash, IReadOnlyList<InstanceStash.Tab> trade, params uint[] localPlayerIds) =>
        EnterArea(stash, trade, InstanceSessionPoe2.FirstTalismanForms, localPlayerIds);

    /// <summary>The same with the form chosen for each weapon set's talisman.</summary>
    public static byte[] EnterArea(IReadOnlyList<InstanceStash.Tab> stash, IReadOnlyList<InstanceStash.Tab> trade, byte[] forms, params uint[] localPlayerIds)
    {
        var w = new LoginWriter().U16(EnterAreaId).U8(0);
        InstanceProtocol.CompactUInt(w, 0);
        w.U8(0).U8(checked((byte)localPlayerIds.Length));
        foreach (var _ in localPlayerIds)
        {
            InstanceStash.WriteTabs(w, stash);
            InstanceStash.WriteTabs(w, trade);
            w.U8(0).WStr("").Bytes([0, 0, 0]);
        }
        w.U8((byte)localPlayerIds.Length);
        for (int i = 0; i < localPlayerIds.Length; i++)
            w.U32(localPlayerIds[i]).U8(checked((byte)i)).U8(1).U8(0).Bytes(forms).U16(0);
        return w.ToArray();
    }

    /// <summary>
    /// S→C 0x2f7 (class 0x14350c4f0, write 0x141f6c540, read 0x141f6c5a0; handler 0x1421343c0): PoE1's create object
    /// 0x2b9. The entity header (0x141f4b740) gained a u8: u32 entity id, u32, u8, u16; then u32 object type and the
    /// component blob behind a compact length (PoE1: u16). When the id is in the world's local player array (set by
    /// 0x24) the object becomes the local player (event 0xe794fcda). The handler only runs while the world is active
    /// (+0x84a); before that the client queues the message (+0x6b0).
    /// </summary>
    public const ushort RemoveObjectId = 0x2fa;

    /// <summary>S→C 0x2fa (world group, read 0x141f4b800: the object header only): PoE1's remove object 0x2bb.</summary>
    /// <summary>Objects are made and removed after the client's frame has updated all others (cause 0xffffffff in the object header). Recorded on the official
    /// server, 28 Dec 2026, 1.0.1: 4,415 of 4,415 creations and 15,930 of 15,930 removals. Off (Game_POE2_OBJECTS_AT_END=0): before the frame's first update (0).
    /// What is said of a new object has to wait like it: InstanceSessionPoe2.NewObjects.cs.</summary>
    public static bool ObjectsAtEnd { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_OBJECTS_AT_END") != "0";

    private static uint ObjectCause => ObjectsAtEnd ? uint.MaxValue : 0;

    public static byte[] RemoveObject(uint entityId) => new LoginWriter().U16(RemoveObjectId).U32(entityId).U32(ObjectCause).U8(0).U16(0).ToArray();

    public static byte[] CreateObject(uint entityId, uint objectType, ReadOnlySpan<byte> blob)
    {
        var w = new LoginWriter().U16(CreateObjectId).U32(entityId).U32(ObjectCause).U8(0).U16(0).U32(objectType);
        InstanceProtocol.CompactUInt(w, (uint)blob.Length);
        return w.Bytes(blob).ToArray();
    }
}
