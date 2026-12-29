using System.Buffers.Binary;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>A skill use the client asks for (C→S <see cref="InstanceSkillsPoe2.UseSkillId"/>). X, Y are the target cell:
/// absolute when the use names a target object, else relative to the player (the client subtracts its own cell).</summary>
public sealed record UseSkillPoe2(uint SkillId, ushort Flags, byte Sequence, byte Options, uint? TargetId, int X, int Y);

/// <summary>PoE2 skill use and its echo (PORTING-POE2.md, wave 21).</summary>
public static class InstanceSkillsPoe2
{
    public const ushort UseSkillId = 0x1a5, ActionStartedId = 0x1c8;

    public const ushort WeaponRecordsId = 0x324;

    /// <summary>The hand type of an empty hand: no ItemClasses row (0x141e862c0 refuses it for a weapon requirement).</summary>
    public static byte NoWeaponType => (byte)0x7d;

    /// <summary>The hand type of a bare hand: ItemClasses row 36 "Unarmed" + 1, what the client puts in the player's
    /// records after its creation blob.</summary>
    public const byte UnarmedType = 37;

    internal static bool UsesSwordStance((byte Main, byte Off) pair) =>
        pair == (16, NoWeaponType);

    /// <summary>
    /// S→C 0x324 (world group, vtable 0x14350c450, reader 0x141f6b3a0; the Actor's handler 0x1421497c0, case at
    /// 0x14214b15e): the Actor's three weapon records again, PoE2's "weapons changed". Object header, u8 (passed to the
    /// Actor's vtable +0x3d0 after the copy), then three records of u8 main hand type, u8 off hand type (ItemClasses row
    /// + 1, <see cref="NoWeaponType"/> for none) and a stance name (<see cref="LoginWriter.WStr"/>), copied to the Actor's +0x2c8,
    /// +0x2f0 and +0x318 (stride 0x28; 1.0 +0x2e0, +0x308, +0x330). An actor without weapon sets (a monster) has its hands in the
    /// first record; the client resets them to Unarmed / none after the creation blob
    /// (live 2026-11-04, Frida: 37 and 0x77 whatever the blob held), so the server sends this after the skills.
    /// </summary>
    public static byte[] WeaponRecords(uint objectId, byte mainType, byte? offType = null, bool flag = false) =>
        WeaponRecords(objectId, (mainType, offType ?? NoWeaponType), (mainType, offType ?? NoWeaponType), (NoWeaponType, NoWeaponType), flag);

    /// <summary>
    /// The three records of an actor with weapon sets: one per set, by its number (I, II and the third one that Manifold Master
    /// gives). Build 27491293 reads them so everywhere: with the Stats component's active set as the index (+0x168: 0x141c60993,
    /// 0x141afa824, 0x14221f859), over the sets in turn (0x141c61b80), a skill for one set (0x140bf9270) or for each of the three
    /// (0x140bf92e0, the skill button), and by a skill's source byte (<see cref="Poe2StartingSkills.WeaponSetSource"/>).
    /// Until 2026-12-25 the server sent the hands in use first and the sets after them, so with set II active the client judged
    /// its skills by set I's hands: a mace's and a spear's attack was grey and never requested.
    /// </summary>
    public static byte[] WeaponRecords(uint objectId, (byte Main, byte Off) setOne, (byte Main, byte Off) setTwo,
        (byte Main, byte Off) setThree, bool flag = false, string? activeStance = null, byte active = 0)
    {
        // Class 15 + 1. On 1.0 the active record needs both the stance and the
        // refresh bit at byte 13. Without it even a correct name leaves the actor
        // in "default", where the sword combos cannot be resolved.
        (byte Main, byte Off)[] sets = [setOne, setTwo, setThree];
        string Stance(int set)
        {
            if (UsesSwordStance(sets[set])) return "TwoHandSword";
            return set == active ? activeStance ?? "" : "";
        }
        flag |= Stance(active).Length != 0;
        var w = new LoginWriter().U16(WeaponRecordsId).U32(objectId).U32(0).U8(0).U16(0).U8((byte)(flag ? 1 : 0));
        for (int set = 0; set < sets.Length; set++)
            w.U8(sets[set].Main).U8(sets[set].Off).WStr(Stance(set));
        return w.ToArray();
    }

    // InstanceClientFinishChannellingAction. On 1.0 the reader (0x14246b930) consumes
    // the object header, the action sequence (not the skill id) and one boolean.
    // 0x142533785 matches this against the current channel. The generic action end
    // does not release a held skill in lockstep.
    public const ushort FinishChannelId = 0x1cc; // 1.0 wire 0x1df

    public static byte[] FinishChannel(uint actor, ushort sequence = 0xffff) =>
        new LoginWriter().U16(FinishChannelId).U32(actor).U32(0).U8(0).U16(0).U16(sequence).U8(0).ToArray();

    public const ushort TriggeredActionId = 0x1f9;

    /// <summary>
    /// S→C 0x1f9, "instant / triggered action" (reader 0x141f78d50, class vtable 0x1434fe708; Actor handler case
    /// 0x142159f0e → 0x14215b000, whose failure logs "Instant/Triggered actionwas serialized to the client, but the client
    /// failed to execute the action." with skill_instance_id, action_id, object_id, target_id and flags): the server makes
    /// the actor run one of its skills at once, as a triggered part. Object header (0x141f5a300), u32 the Actor's skill
    /// id (+0x20, looked up in its skill list +0xb08), u16 the action's sequence (+0x24 → action +0x122), u16 flags
    /// (+0x3c → action +0x142); flags 0x20: a u32 target object (+0x28, else the location is the target, action +0x150);
    /// 0x2000: two compact ints (+0x34, a start position, action +0x158); 0x200: a structure 0x141a4fa40 reads (not
    /// decoded on that build); then two compact ints, the target location (+0x2c). Bit 4 goes to +0x3e (the handler
    /// then skips the actor's "can start" check) and the reader clears 0x10, 0x20 and 0x200. The handler creates the
    /// action (0x141e97b30, or 0x141e97870 with bit 8), detaches it and starts it (0x141e5d780). Decoded statically on
    /// Steam build 26744644; not sent yet: the parts built so far (SpawnObject) are the server's to create
    /// (<see cref="SpawnObjectData"/>), so the client's action would draw nothing.
    /// </summary>
    /// <param name="data">Flag 0x200 on 1.0.0 (reader 0x14246bc40, its block 0x141d87d50, writer 0x141d87a20, build
    /// 27491293): two flag bytes, then what they name; 0x80 of the first is a list of ints (a compact count, each
    /// little-endian) that the action's class reads (+0x68 of the block): Gale Force's first one is Wind Dancer's stages
    /// (0x141fe1250). The block's other fields are not sent.</param>
    /// <param name="start">Flag 0x2000: where the action starts, which the .geal scripts' GetOriginLocation gives (0x14239dc30: action
    /// +0x180 with the flag, else the place of its actor).</param>
    /// <param name="height">How high its projectiles start (<see cref="ProjectileHeight"/>): 0x20 of flag 0x200's first byte, an i32 before
    /// the list (+0x2c of the block, reader 0x141d98f30 of build 27643583, → action +0x18c). A triggered action has no contact event, so the
    /// client makes one at the actor's own place, 138 units up (0x141c27b90), which this height replaces (0x141d06470).</param>
    /// <param name="block">Flag 0x200 with its two bytes 0 and nothing after them, as the official server sends it with a boss's parts (recorded, 28 Dec, 1.0.1).</param>
    public static byte[] TriggeredAction(uint objectId, uint skillId, ushort sequence, int x, int y, ushort flags = 0,
        uint? targetObjectId = null, IReadOnlyList<int>? data = null, (int X, int Y)? start = null, int? height = null, bool block = false)
    {
        flags = (ushort)(flags & ~(0x20 | 0x200 | 0x2000));
        if (start is not null) flags |= 0x2000;
        if (targetObjectId is not null) flags |= 0x20;
        if (data is { Count: 0 or > 0x7f }) data = null;
        block = (block || data is not null || height is not null);
        if (block) flags |= 0x200;
        var w = new LoginWriter().U16(TriggeredActionId).U32(objectId).U32(0).U8(0).U16(0).U32(skillId).U16(sequence).U16(flags);
        // 1.0.0 (reader 0x142462da0): a u32 (+0x28) before the target object; not known, 0 works.
        w.U32(0);
        if (targetObjectId is { } t) w.U32(t);
        if (start is { } s)
        {
            InstanceProtocol.CompactInt(w, s.X); InstanceProtocol.CompactInt(w, s.Y);
        }
        if (block)
        {
            w.U8((byte)((data is null ? 0 : 0x80) | (height is null ? 0 : 0x20))).U8(0);
            if (height is { } up) w.U32(unchecked((uint)up));
            if (data is not null) w.U8((byte)data.Count);
            foreach (int v in data ?? []) w.RawU32(unchecked((uint)v));
        }
        InstanceProtocol.CompactInt(w, x); InstanceProtocol.CompactInt(w, y);
        return w.ToArray();
    }

    public const ushort SetStanceId = 0x1da;

    /// <summary>
    /// S→C 0x1da: the object stands in another stance of its ACT from now on, without an action. Read in the 1.0.1 client (handler 0x142232390): the number is
    /// held against the ACT's count of stances and written to the actor's +0x2d6. Recorded on the official server, 28 Dec, 1.0.1: all 45 axe helpers of the
    /// Executioner get it as they leap in, he himself three times; no ChangeToStance action was sent in that fight.
    /// </summary>
    /// <param name="stance">The stance as the ACT names it, from 1 (its top level).</param>
    public static byte[] SetStance(uint objectId, int stance) =>
        new LoginWriter().U16(SetStanceId).U32(objectId).U32(0).U8(0).U16(0).U8((byte)(stance - 1)).ToArray();

    public const ushort TriggeredAtEventId = 0x1fa;

    /// <summary>
    /// S→C 0x1fa (reader 0x141f791b0): a triggered action (0x1f9) that carries the event of the clip that set it off, so that the client places its shape where the clip
    /// has that event. Read off the official server's messages, 28 Dec, 1.0.1 (the Executioner's 15 parts): after the flags a u32 that varies and is not
    /// known (0x7df6, 0; 0 here), the target object with flag 0x20, the clip's number in the .ao's list, the event's time, 16 bits of its name's hash, its place
    /// and its contact_ref (three floats each), the two bytes of flag 0x200, the cell.
    /// </summary>
    public static byte[] TriggeredAtEvent(uint objectId, uint skillId, ushort sequence, ClipEventPoe2 on, int x, int y, uint? targetObjectId = null)
    {
        var w = new LoginWriter().U16(TriggeredAtEventId).U32(objectId).U32(0).U8(0).U16(0).U32(skillId).U16(sequence)
            .U16((ushort)(targetObjectId is null ? 0x281 : 0x2a1)).U32(0);
        if (targetObjectId is { } t) w.U32(t);
        w.U32(on.Clip).U32(BitConverter.SingleToUInt32Bits(on.Seconds)).U16(on.Name);
        foreach (float f in (float[])[on.Place.X, on.Place.Y, on.Place.Z, on.Reference.X, on.Reference.Y, on.Reference.Z]) w.U32(BitConverter.SingleToUInt32Bits(f));
        w.U16(0);
        InstanceProtocol.CompactInt(w, x); InstanceProtocol.CompactInt(w, y);
        return w.ToArray();
    }

    /// <summary>World units above the ground as the client's height steps (7.8125 units each, its constant 0x143bf2adc).</summary>
    public static int ProjectileHeight(double units) => (int)Math.Round(units / 7.8125);

    public const ushort ActionDataId = 0x30e;

    /// <summary>
    /// S→C 0x30e (wire 0x334 on 1.0, reader 0x14246cc70, case 0x1425346da of the Actor's handler): bytes for an action in progress. Object header,
    /// u16 action type (action +0x120), u32 skill id, u16 sequence (+0x124), u8 detach index (+0x126), u16 length and the bytes, which the action's
    /// class reads itself (table slot 0x500): Blade Vortex a new blade.
    /// </summary>
    public static byte[] ActionData(uint objectId, ushort action, uint skillId, ushort sequence, ReadOnlySpan<byte> data, byte index = 0)
    {
        var w = new LoginWriter().U16(ActionDataId).U32(objectId).U32(0).U8(0).U16(0).U16(action).U32(skillId).U16(sequence).U8(index).U16((ushort)data.Length);
        foreach (byte b in data) w.U8(b);
        return w.ToArray();
    }

    public const ushort ActionHitId = 0x1cd;

    /// <summary>Action hit flags: a hit that dealt damage (0x4000, with bit 0), from the main hand (0x0200), a spell
    /// (0x0080), chaos damage (0x0010, a guess: bits 0-4 look like the damage types).</summary>
    public const ushort MeleeHitFlags = 0x4201, SpellChaosHitFlags = 0x4090, KnockbackFlag = 0x800;

    /// <summary>
    /// S→C 0x1cd "action hit", PoE1's 0x1af (reader 0x141f785e0 → 0x1419a3de0; Actor handler case 0x14215a7c3 →
    /// 0x141e56ae0 → the attacker's ProcessDamagePackageInternal, vtable +0x318 = 0x141e58fa0): the client plays the hit
    /// on the target (its flinch, and the hit's effects). Object header (the attacker), u16 flags, u8 kind (bit 0: apply
    /// now, else it waits for an action of that sequence; 0x10: a u16 action sequence follows; 0x20: a u8 detach index
    /// follows, <see cref="FirstDetachedClone"/>; 0x40: a u8 (its top 3 bits the skill part, 0x141980eb0); 0x80: a u32;
    /// 0x02: a miss byte, left out), the target as a compact uint, then u16 0, u8 hit angle (0..255 a full turn) and the four build-up bytes
    /// (heavy stun, freeze, electrocute, pin: <see cref="HitBuildupPoe2"/>, wave 92; sent 0, filled in place). With a
    /// sequence the hit is matched to the attacker's current action (0xffff, as the server's 0x1c8 sends), which runs the
    /// action's own hit events. Decoded statically on Steam build 26744644 (2026-11-29); 0x1fb, noted as the hit before,
    /// is "clone detached action". With <paramref name="applyNow"/> false (a sequence required) bit 0 is clear: the
    /// client keeps the hit in the attacker's Actor +0x288 (0x141e56ccb) and plays it when that action reaches its own
    /// hit (0x14197d780, from the contact event's 0x141a487a0 or the damage pattern's step 0x141a20110), else when the
    /// action ends (0x141e53890) or its detached clone goes (0x141e5a7c0).
    /// </summary>
    /// <param name="knockback">The hit knocks back (flag 0x800, handler 0x14221ca64) with this distance percent: kind bit
    /// 0x08, a u16 after the build-up bytes (reader 0x141c3b80b; bit 0x04 before it is the speed percent).</param>
    public static byte[] ActionHit(uint attacker, uint target, ushort flags, byte angle, ushort? sequence = 0xffff,
        byte detachedClone = 0, bool applyNow = true, short? knockback = null)
    {
        if (sequence is null && !applyNow) throw new ArgumentException("a queued hit names its action's sequence", nameof(applyNow));
        byte kind = (byte)((sequence is null ? 0x01 : detachedClone != 0 ? 0x31 : 0x11) & (applyNow ? 0xff : 0xfe));
        if (knockback is not null) (flags, kind) = ((ushort)(flags | KnockbackFlag), (byte)(kind | 0x08));
        var w = new LoginWriter().U16(ActionHitId).U32(attacker).U32(0).U8(0).U16(0).U16(flags).U8(kind);
        if (sequence is { } s) w.U16(s);
        if ((kind & 0x20) != 0) w.U8(detachedClone);
        CompactUInt(w, target);
        w.U16(0).U8(angle).U32(0);
        if (knockback is { } percent) w.U16(unchecked((ushort)percent));
        return w.ToArray();
    }

    // Where an action hit's target begins: behind what its kind byte announces.
    private static int TargetAt(byte[] hit)
    {
        byte kind = hit[HitBuildupPoe2.KindAt];
        return HitBuildupPoe2.KindAt + 1 + ((kind & 0x10) != 0 ? 2 : 0) + ((kind & 0x20) != 0 ? 1 : 0) + ((kind & 0x40) != 0 ? 1 : 0)
            + ((kind & 0x80) != 0 ? 4 : 0) + ((kind & 0x02) != 0 ? 1 : 0);
    }

    private static int CompactLength(byte first) => first < 0x80 ? 1 : first < 0xc0 ? 2 : first < 0xe0 ? 3 : first < 0xf0 ? 4 : 5;

    /// <summary>The object an action hit strikes when it arrives; null for any other message and for a hit that waits for its swing's contact.</summary>
    internal static uint? PlayedNowOn(byte[] message)
    {
        if (message.Length <= HitBuildupPoe2.KindAt + 1 || (message[0] << 8 | message[1]) != ActionHitId || (message[HitBuildupPoe2.KindAt] & 1) == 0) return null;
        int at = TargetAt(message), length = CompactLength(message[at]);
        uint value = length switch { 1 => message[at], 2 => message[at] & 0x3fu, 3 => message[at] & 0x1fu, 4 => message[at] & 0x0fu, _ => 0 };
        for (int i = 1; i < length; i++) value = value << 8 | message[at + i];
        return value;
    }

    /// <summary>Whether an action hit is one of a detached clone, a projectile's: kind bit 0x20 without a skill part (0x40), whose misses are told.</summary>
    internal static bool OfDetachedClone(byte[] hit) =>
        hit.Length > HitBuildupPoe2.KindAt && (hit[0] << 8 | hit[1]) == ActionHitId && (hit[HitBuildupPoe2.KindAt] & 0x60) == 0x20;

    /// <summary>An action hit's angle byte (<see cref="HitAngle"/>).</summary>
    internal static byte? AngleOf(byte[] hit) =>
        hit.Length > HitBuildupPoe2.KindAt + 4 && TargetAt(hit) is var at && at + CompactLength(hit[at]) + 2 is var angle && angle < hit.Length ? hit[angle] : null;

    /// <summary>The action hit made to knock back by this distance percent (<see cref="ActionHit"/>'s knockback), before a light stun is added.</summary>
    public static byte[] WithKnockback(byte[] actionHit, short percent)
    {
        var hit = new byte[actionHit.Length + 2];
        actionHit.CopyTo(hit, 0);
        hit[StunPoe2.ActionHitFlagsAt] |= KnockbackFlag >> 8;
        hit[HitBuildupPoe2.KindAt] |= 0x08;
        hit[^2] = (byte)(percent >> 8);
        hit[^1] = unchecked((byte)percent);
        return hit;
    }

    /// <summary>An action hit that the client plays when it arrives, not at its swing's contact (kind bit 0).</summary>
    public static byte[] PlayedNow(byte[] actionHit)
    {
        var hit = (byte[])actionHit.Clone();
        hit[StunPoe2.ActionHitFlagsAt + 2] |= 1;
        return hit;
    }

    /// <summary>
    /// The detach index of the first detached clone of an action: what a projectile's hit names (kind bit 0x20). A
    /// projectile skill's action, at its release, clones itself (vtable +0x7a0; the base copy constructor 0x14197a7b0
    /// copies the action id +0x120 and the sequence +0x122 and shares the counter at +0x188) and detaches the clone
    /// (0x141987cd0: +0x124 = the index, pushed on the owner Actor's list +0x270) with the index from the counter
    /// (0x14142b780 → 0x141987ee0: created at {1, 0}, it returns its byte + 1, so 2 for the first clone, then 3 …).
    /// The clone owns the projectiles and outlives the cast. A 0x1cd with kind 0x20 is matched against that list by
    /// (+0x122, +0x124) (handler 0x141e56b2d, ProcessDamagePackageInternal 0x141e59bb3), with 0x20 clear only against
    /// the current action +0x238. GGG's own server names index 2 on a bow shot's hit (PoE1 live capture 2026-10-29).
    /// </summary>
    public const byte FirstDetachedClone = 2;

    /// <summary>The flag of a 0x1c8 with which the client's queue test lets the action start at once (1.0.1: 0x14221e469; without it the
    /// action waits for the one in progress). Build 27491293 set it itself for every 0x1c8; 1.0.1 takes the message's flags as they
    /// are (0x142547247), so it is the server's to send.</summary>
    public const ushort StartAtOnce = 0x8000;

    /// <summary>The sequence of an action the server started (0x1c8 with 0xffff, <see cref="ActionStarted"/>): the
    /// client keeps it at the action's +0x122 (live, poe2-hit-timing.js: the player's casts carry 65535).</summary>
    public const ushort ServerActionSequence = 0xffff;

    /// <summary>
    /// The action hit of a projectile (a spell's or an attack's): applied now, bound to the cast's first detached clone
    /// (<see cref="FirstDetachedClone"/>), the action that owns the client's projectiles, so the client plays the hit
    /// with that action (its skill's stats, the action's hit events and listeners) whether or not the cast is still
    /// the player's current action. Without the binding (kind 0x01, no sequence) the client plays it with no action at
    /// all (live: every player spell hit reached ProcessDamagePackageInternal with a null action).
    /// </summary>
    public static byte[] ProjectileHit(uint attacker, uint target, ushort flags, byte angle, short? knockback = null, ushort sequence = ServerActionSequence, byte? clone = null) =>
        ActionHit(attacker, target, flags, angle, sequence, clone ?? FirstDetachedClone, knockback: knockback);

    // The client's compact unsigned int (0x1408746f0): 7 bits in one byte, then 0x80 + 14 bits, 0xC0 + 21, 0xE0 + 28,
    // else 0xF0 and the four bytes.
    static void CompactUInt(LoginWriter w, uint v)
    {
        if (v < 0x80) w.U8((byte)v);
        else if (v < 0x4000) w.U8((byte)(0x80 | v >> 8)).U8((byte)v);
        else if (v < 0x200000) w.U8((byte)(0xC0 | v >> 16)).U8((byte)(v >> 8)).U8((byte)v);
        else if (v < 0x10000000) w.U8((byte)(0xE0 | v >> 24)).U8((byte)(v >> 16)).U8((byte)(v >> 8)).U8((byte)v);
        else w.U8(0xF0).U32(v);
    }

    /// <summary>The hit angle byte from the attacker towards the target: atan2(dx, −dy) as a share of a full turn.</summary>
    public static byte HitAngle(int dx, int dy) =>
        (byte)((int)Math.Round((Math.Atan2(dx, -dy) / Math.Tau * 256 % 256 + 256) % 256) & 0xff);

    public const ushort DetachedActionId = 0x1fb, DetachedActionEventId = 0x30e;

    /// <summary>
    /// S→C 0x1fb (wire 0x210, reader 0x14246c530, Actor handler 0x142533d20): the client makes an action of a skill the object has, detached
    /// from the start, unless it has one of this sequence and clone. Object header, u16 the action's id (ActionTypes HASH16), u32 the skill,
    /// u16 the sequence, u8 the clone, then a u16 length and what the action's class reads (vtable +0x498).
    /// </summary>
    public static byte[] DetachedAction(uint actor, ushort action, uint skillId, ushort sequence, byte clone, byte[] data) =>
        Detached(DetachedActionId, actor, action, skillId, sequence, clone, data);

    /// <summary>S→C 0x30e (wire 0x334, reader 0x14246cc70, Actor handler 0x1425346da): something happens to such an action, or to the current
    /// one; the same fields, the data read by the class's vtable +0x500.</summary>
    public static byte[] DetachedActionEvent(uint actor, ushort action, uint skillId, ushort sequence, byte clone, byte[] data) =>
        Detached(DetachedActionEventId, actor, action, skillId, sequence, clone, data);

    /// <summary>Mana Tempest's data (0x1416d0e90): the centre's cell, two raw u32, and a byte (non-zero: its target is the owner).</summary>
    public static byte[] StormData(int x, int y) => new LoginWriter().RawU32((uint)x).RawU32((uint)y).U8(0).ToArray();

    /// <summary>A direction for one of Soulrend's projectiles (0x141767ef0): how many casts (u16), the cast's sequence (u16), how many of its
    /// projectiles (a byte), and the clone index and the direction of each.</summary>
    public static byte[] SoulrendDirection(ushort sequence, byte clone, byte direction) => new LoginWriter().Bytes([1, 0, (byte)sequence, (byte)(sequence >> 8)]).U8(1).U8(clone).U8(direction).ToArray();

    /// <summary>Data of Galvanic Field's orb (0x141e489d0): a byte 1 and the monster that carries it, raw.</summary>
    public static byte[] FieldData(uint carrier) => new LoginWriter().U8(1).RawU32(carrier).ToArray();

    /// <summary>Data of Dark Pact's and Abyssal Pact's events (0x1417113b0): a byte 1 and whom the chain goes to, raw.</summary>
    public static byte[] LifePactChain(uint target) => new LoginWriter().U8(1).RawU32(target).ToArray();

    /// <summary>A byte 0, whom the blast is at, raw, and a byte that picks its effect.</summary>
    public static byte[] LifePactBlast(uint target) => new LoginWriter().U8(0).RawU32(target).U8(0).ToArray();

    /// <summary>Data of Aegis' event (0x14174c3f0): a byte 1, which of its AegisVariations row's effects (impact_physical, _cold, _fire,
    /// _lightning, _chaos), and the angle about the up axis, a float the client adds pi to. A byte 0 alone ends the action.</summary>
    public static byte[] WardImpact(World.Poe2DamageType type, float angle) => new LoginWriter().U8(1).U8(type switch
    {
        World.Poe2DamageType.Physical => 0, World.Poe2DamageType.Cold => 1, World.Poe2DamageType.Fire => 2, World.Poe2DamageType.Lightning => 3, _ => 4,
    }).RawU32(BitConverter.SingleToUInt32Bits(angle)).ToArray();

    /// <summary>Data of the orb's event (0x141715e90): the cell it stands on, raw.</summary>
    public static byte[] FieldCell(int x, int y) => new LoginWriter().RawU32((uint)x).RawU32((uint)y).ToArray();

    /// <summary>Data of a class that draws at a place on a target (Boneshatter's shockwave, 0x141c9a9a0): the cell and the target, raw, and one
    /// u32 (+0x768) that nothing in the class reads.</summary>
    public static byte[] WaveData(int x, int y, uint target) =>
        new LoginWriter().RawU32((uint)x).RawU32((uint)y).RawU32(target).RawU32(0).ToArray();

    /// <summary>Ancestral Warrior Totem's data (0x141780e00): the totem's object id, raw, which the client waits a second for, and the row of
    /// SkillTotemVariations whose look it fades in there (u16, raw).</summary>
    public static byte[] TotemLookData(uint totem, ushort look) =>
        new LoginWriter().RawU32(totem).U8((byte)look).U8((byte)(look >> 8)).ToArray();

    /// <summary>Tempest Bell's data (0x1417bd3b0, then 0x141db50d0): the bell's object id, the hits it has left, a u32 and two bytes, all raw.
    /// What reads the u32 is not found (0 sent); nor the first byte; the second refills something of the object when it is set.</summary>
    public static byte[] BellData(uint bell, int hits) => new LoginWriter().RawU32(bell).RawU32((uint)hits).RawU32(0).U8(0).U8(0).ToArray();

    /// <summary>An offering's data (BoneOffering's 0x14173b450), raw: the skeleton's object id, a byte (1: it is impaled now, 0x14173bb50; 0: it was
    /// before, 0x14173be90), and the object the effect of Guatelitzi's Ablation (MiscAnimated GuatelitziSpikeEffect) goes on: the spike, by that name.</summary>
    public static byte[] OfferingData(uint skeleton, uint spike) => new LoginWriter().RawU32(skeleton).U8(1).RawU32(spike).ToArray();

    /// <summary>A command's data (0x30e, CommandMinion's 0x141775ee0), raw: a count, then for each minion that obeys its entry in the deployed list
    /// (0x324's number), its own skill, and a byte (0: the client marks it once more as the command ends, 0x14177701d).</summary>
    public static byte[] CommandData(uint entry, uint minionSkill) => new LoginWriter().U8(1).RawU32(entry).RawU32(minionSkill).U8(0).ToArray();

    /// <summary>What ends an offering's action (0x14173b830, 0x30e): its first byte 0. 1 and 2 are not sent: Ring of Bone's part and a beam to the skeleton.</summary>
    public const byte OfferingEnds = 0;

    /// <summary>The end of a Ball Lightning (0x14176dba0): a byte it skips, then the cell as two raw u32.</summary>
    public static byte[] BallEndData(int x, int y) => new LoginWriter().U8(0).RawU32((uint)x).RawU32((uint)y).ToArray();

    /// <summary>A further bolt of Lightning Conduit (0x14170faf0): the target's object id, a raw u32.</summary>
    public static byte[] TargetData(uint target) => new LoginWriter().RawU32(target).ToArray();

    private static byte[] Detached(ushort id, uint actor, ushort action, uint skillId, ushort sequence, byte clone, byte[] data) =>
        new LoginWriter().U16(id).U32(actor).U32(0).U8(0).U16(0).U16(action).U32(skillId).U16(sequence).U8(clone).Blob(data).ToArray();

    public const ushort AimId = 0x1a8;
    public const int AimLength = 15;

    /// <summary>
    /// C→S 0x1a8 (15 bytes), sent every ~70 ms while the button of an action in progress is held (live 2026-11-05,
    /// Rolling Slam): u8 route, i32 BE x, i32 BE y (relative to the player, as 0x1a5's without a target), u32 BE the
    /// skill id. The client's re-aim of the action. Null for any other message.
    /// </summary>
    public static (uint SkillId, int X, int Y)? ReadAim(ReadOnlySpan<byte> m) =>
        m.Length == AimLength && BinaryPrimitives.ReadUInt16BigEndian(m) == AimId
            ? (BinaryPrimitives.ReadUInt32BigEndian(m[11..]), BinaryPrimitives.ReadInt32BigEndian(m[3..]), BinaryPrimitives.ReadInt32BigEndian(m[7..]))
            : null;

    /// <summary>The S→C 0x1c8 flag of an action that starts where the player stands. On 1.0.1 the client copies the
    /// message's flags to the action (+0x158, 0x142546cf0) and asks it whether it may start there (vtable +0x48,
    /// 0x141c20110): yes with bit 0 or 6. Without it, it first walks until the target is in range.</summary>
    public const ushort InPlaceFlag = 0x0001;

    /// <summary>The same with bit 6, and the swing keeps its step: with bit 0 the client also takes out the step forward that a melee
    /// clip makes (build 27643583: 0x141c20aa6, 0x141f357a9, 0x141fdf53f), and only the start asks for bit 6 (0x141c20148, 0x141c36cb5).</summary>
    public const ushort StandFlag = 0x0040;

    /// <summary>The C→S 0x1a5 option bit for a target object id.</summary>
    public const byte TargetOption = 0x08;

    /// <summary>
    /// C→S 0x1a5 (class 0x1434e5ae8, built by 0x14210faa0): PoE1's 0x24/0x25 in one message. u8 route, u32 skill id
    /// (0 = the Melee action 0xb188's skill), u16 flags (0x0400 live, PoE1's +0x122), u8 sequence (0xff live), u8 options
    /// (bit 3: a u32 target object id follows; bit 2 outside lockstep), i32 x, i32 y; all big-endian. 19 bytes, 23 with a
    /// target. Live: Space (dodge roll) sends 0103 0400 ff 00 and a cell relative to the player; a left click on a
    /// monster with Punch bound sends 0102 0400 ff 08, the monster's id and its absolute cell.
    /// </summary>
    public static UseSkillPoe2? ReadUseSkill(ReadOnlySpan<byte> m, out int length)
    {
        length = 0;
        if (m.Length < 19 || BinaryPrimitives.ReadUInt16BigEndian(m) != UseSkillId) return null;
        byte options = m[10];
        int at = 11;
        uint? target = null;
        if ((options & TargetOption) != 0)
        {
            if (m.Length < 23) return null;
            target = BinaryPrimitives.ReadUInt32BigEndian(m[at..]);
            at += 4;
        }
        int x = BinaryPrimitives.ReadInt32BigEndian(m[at..]), y = BinaryPrimitives.ReadInt32BigEndian(m[(at + 4)..]);
        length = at + 8;
        return new(BinaryPrimitives.ReadUInt32BigEndian(m[3..]), BinaryPrimitives.ReadUInt16BigEndian(m[7..]), m[9], options,
            target, x, y);
    }

    /// <summary>
    /// S→C 0x1c8 (world group, read 0x141f69830): PoE1's action started 0x1ab. The object header (u32 object id, u32, u8,
    /// u16), u16 flags (bit 0x80: a u32 target object id follows), compact x, y of the actor when the action starts
    /// (+0x2c/+0x30), compact target x, y (+0x24/+0x28), u32 skill id, u16 sequence (0xffff: not a predicted action, the
    /// client starts it), u8 (+0x3c).
    /// </summary>
    public static byte[] ActionStarted(uint objectId, int posX, int posY, int targetX, int targetY, uint skillId,
        ushort flags, uint? targetObjectId = null, ushort sequence = 0xffff, byte last = 0)
    {
        var w = new LoginWriter().U16(ActionStartedId).U32(objectId).U32(0).U8(0).U16(0)
            .U16((ushort)(targetObjectId is null ? flags & 0xff7f : flags | 0x80));
        if (targetObjectId is { } t) w.U32(t);
        InstanceProtocol.CompactInt(w, posX); InstanceProtocol.CompactInt(w, posY);
        InstanceProtocol.CompactInt(w, targetX); InstanceProtocol.CompactInt(w, targetY);
        return w.U32(skillId).U16(sequence).U8(last).ToArray();
    }

    /// <summary>S→C 0x1ca: the object's waiting action begins now. The object header alone. A client in lockstep begins it by itself.</summary>
    public static byte[] ActionBegins(uint objectId) => new LoginWriter().U16(ActionBeginsId).U32(objectId).U32(0).U8(0).U16(0).ToArray();
    public const ushort ActionBeginsId = 0x1ca;

    /// <summary>
    /// The same message, applied during an object's own update of the frame. The object header is u32 object, u32 cause, u8 phase, u16 step, and says when in the frame the client
    /// applies the message (read in 1.0.1: 0x14252e190 and 0x14252dcf0): cause 0 before any object is updated, an object's id while that one is updated and as soon as it is at the
    /// phase and step, 0xffffffff after all of them.
    /// </summary>
    public static byte[] During(byte[] message, uint cause, byte phase, ushort step)
    {
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(6), cause);
        message[10] = phase;
        BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(11), step);
        return message;
    }
}

/// <summary>An event of a clip as S→C 0x1fa names it: the clip's number in its .ao, when it comes, 16 bits of its name's hash (as recorded), where it is on the model.</summary>
public sealed record ClipEventPoe2(uint Clip, float Seconds, ushort Name, (float X, float Y, float Z) Place = default, (float X, float Y, float Z) Reference = default)
{
    public const ushort Contact = 0x9b8d;
}
