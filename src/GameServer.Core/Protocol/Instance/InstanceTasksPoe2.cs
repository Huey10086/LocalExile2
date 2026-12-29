using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The client's object tasks (build 27491293): what the server attaches to an object under a 16-bit class id, beside the
/// components (the object's container at +0x58, the u8-counted list at the end of a creation blob). The world handler
/// <c>0x14251d9a0</c> has three messages for them, all with the object header, then the class id:
/// add (code 0x2ff, client 0x323, case <c>0x14251f0b0</c> → <c>0x1421b2a40</c>, the class's factory on the data),
/// update (0x300 / 0x324, case <c>0x14251f31c</c> → <c>0x1421b2b00</c>, the task's vtable +0x38 on the data) and
/// remove (0x302 / 0x326, case <c>0x14251f37e</c>). The reader of the first two (<c>0x14246edc0</c>): the header,
/// u16, then a u16 length and that many bytes (<c>0x142174880</c>).
/// </summary>
public static class InstanceTasksPoe2
{
    public const ushort AddId = 0x2ff, UpdateId = 0x300;

    /// <summary>The task that holds a skill's fuel (Incinerate): registered with the factories <c>0x142127270</c> and
    /// <c>0x142127200</c>; found under this id by the skill's check (<c>0x141c1a150</c>) and its drain
    /// (<c>0x141e2c580</c>).</summary>
    public const ushort Fuel = 0x4ead;

    /// <summary>The fuel holder, without entries: a u8 count (<c>0x14227aad0</c>). The client then makes an entry at 0 for
    /// every skill of the object with a minimum fuel (<c>0x14227aee0</c>), and later for each one it gets.</summary>
    public static byte[] AddFuel(uint objectId) => Message(AddId, objectId, Fuel, [0]);

    /// <summary>The fuel the skills hold: update 3 (<c>0x141ac92e0</c>), a u8 count, then per skill its id and its fuel,
    /// everything u32 read raw. It also clears what the client has burned ahead of the server (the entry's +0x18, which
    /// the skill's check adds back); update 1 (<c>0x14227ba00</c>) does not.</summary>
    public static byte[] SetFuel(uint objectId, params (uint SkillId, int Amount)[] fuel)
    {
        var w = new LoginWriter().RawU32(3).U8(checked((byte)fuel.Length));
        foreach (var (skill, amount) in fuel) w.RawU32(skill).RawU32((uint)amount);
        return Message(UpdateId, objectId, Fuel, w.ToArray());
    }

    /// <summary>The task that holds the Glory of the object's skills, registered with the factories <c>0x141941a40</c> and
    /// <c>0x1419419b0</c> (constructor <c>0x1422766d0</c>). It has an entry for each skill whose record has
    /// virtual_amount_of_glory_required, at 0 when the record is added (<c>0x142276e90</c>, <c>0x1422775d0</c>); the client
    /// changes no amount by itself. The skill's check finds it under this id (<c>0x141c1a080</c>).</summary>
    public const ushort Glory = 0xb6a6;

    /// <summary>The Glory holder: a u8 count of entries, which the client makes itself.</summary>
    public static byte[] AddGlory(uint objectId) => Message(AddId, objectId, Glory, [0]);

    /// <summary>A skill's Glory: update 0 (<c>0x141ac2790</c>), a u8 count, then u32 skill id, u32 amount in hundredths and
    /// u32 how it came (0: gained, which the client tells its listeners, <c>0x1421122e0</c>; it uses 2 itself for a new
    /// entry), everything read raw. The amount is cut at the record's maximum (<c>0x1422777b0</c>).</summary>
    public static byte[] SetGlory(uint objectId, uint skillId, int hundredths, bool gained) => Message(UpdateId, objectId, Glory,
        new LoginWriter().RawU32(0).U8(1).RawU32(skillId).RawU32((uint)hundredths).RawU32(gained ? 0u : 1u).ToArray());

    /// <summary>Update 1 (<c>0x141ac2930</c>): a u8 count of skill ids whose time without a gain starts anew (15.5 s,
    /// <c>0x142277530</c>).</summary>
    public static byte[] KeepGlory(uint objectId, uint skillId) => Message(UpdateId, objectId, Glory,
        new LoginWriter().RawU32(1).U8(1).RawU32(skillId).ToArray());

    /// <summary>The CrossbowManager: the bolts of each ammunition and the active one of each weapon set (1.0.1: factory <c>0x141950350</c>, writer
    /// <c>0x1422877f0</c>). The client finds it under this id and makes none of its own. It takes the bolts of its shots by itself, but no reload fills
    /// its clip: the action ends before (<c>0x141c8f1c9</c>) and the filling asks not to be a client (<c>0x142287320</c>). The updates tell it.
    /// Without it every shot of an ammunition gem is dropped before it starts (code 7, <c>0x141cf23a0</c>), while the loading action, which asks
    /// the same task whether the clip is full, always passes (<c>0x141c8e6f0</c>).</summary>
    public const ushort Crossbow = 0x873;

    /// <summary>The manager with nothing loaded: u64 count of entries (u32 ammunition, u32 shot, u32 bolts), u64 count of weapon sets, and for each
    /// the u32 id of its active shot, 0 for none. An active one without an entry would end the client (<c>0x1419513d0</c> reads it unasked).</summary>
    public static byte[] AddCrossbow(uint objectId)
    {
        var w = new LoginWriter().RawU32(0).RawU32(0).RawU32(3).RawU32(0);
        for (int set = 0; set < 3; set++) w.RawU32(0);
        return Message(AddId, objectId, Crossbow, w.ToArray());
    }

    /// <summary>Update 10 (<c>0x141950ef0</c>): the bolts a shot has now, as they are. The client makes the entry when it has none yet, and does
    /// nothing without the shot's record.</summary>
    public static byte[] SetBolts(uint objectId, uint shotId, int bolts) => Message(UpdateId, objectId, Crossbow,
        new LoginWriter().RawU32(10).RawU32(shotId).RawU32((uint)bolts).ToArray());

    /// <summary>Update 2 (<c>0x141950672</c>): takes the entries of shots away, a u16 count and their ids; one it does not have changes nothing.</summary>
    public static byte[] DropBolts(uint objectId, params uint[] shotIds)
    {
        var w = new LoginWriter().RawU32(2).U8(checked((byte)shotIds.Length)).U8(0);
        foreach (uint id in shotIds) w.RawU32(id);
        return Message(UpdateId, objectId, Crossbow, w.ToArray());
    }

    /// <summary>GameObjectTasks "LightningRodRainManager" on a rod in the ground (<see cref="SkillObjectPoe2.ArrowTask"/>): one byte, whether the area
    /// lists the rod under its name (1.0.1: <c>0x142343ab0</c>, "SetVisibility"). The beams of chaining lightning look for it there, so a rod
    /// that charges is taken off the list and put back as it bursts.</summary>
    public static byte[] ListRod(uint rodId, bool listed) => Message(UpdateId, rodId, SkillObjectPoe2.ArrowTask, [(byte)(listed ? 1 : 0)]);

    /// <summary>The task with the Weaknesses of an enemy (factory <c>0x1421256f0</c>). The life bars look it up on the monster (<c>0x140435625</c>,
    /// <c>0x1404843aa</c>) and draw its first list for a player whose sheet has reveal_weakness_for_%_of_max_health, its second one always.</summary>
    public const ushort Weaknesses = 0x15c8;

    /// <summary>The Weaknesses there are to reveal, the first list: a compact count, then for each where it begins and ends as two floats
    /// (<c>0x1423dd3f0</c>), shares of the bar's width (<c>0x140439904</c>). An update (<c>0x1423d9d30</c>, the same data) sets the second
    /// list, the inflicted ones.</summary>
    public static byte[] AddWeaknesses(uint objectId, IReadOnlyList<(float From, float To)> segments)
    {
        var w = new LoginWriter().U8(checked((byte)segments.Count));     // below 0x80 the compact form is the byte itself
        foreach (var (from, to) in segments) w.RawU32(BitConverter.SingleToUInt32Bits(from)).RawU32(BitConverter.SingleToUInt32Bits(to));
        return Message(AddId, objectId, Weaknesses, w.ToArray());
    }

    /// <summary>The task that lists the object's traps on the ground, registered with the factories <c>0x142127ac0</c> and
    /// <c>0x142127a60</c> (constructor <c>0x1423e2aa0</c>, which reads no data). A throw looks it up at its start
    /// (<c>0x141c93220</c>) and asks it for a free place (<c>0x1423e3590</c>) without a check: without the task the client
    /// ends there at the first throw. The client only makes it itself when a trap has landed, or for DetonateTraps.</summary>
    public const ushort Traps = 0xc9aa;

    /// <summary>The list of traps, empty; the client enters its own traps.</summary>
    public static byte[] AddTraps(uint objectId) => Message(AddId, objectId, Traps, []);

    /// <summary>The list of the remnants of a kind that the object has left, empty. Every kind is a task of its own and has the
    /// same data: attached with a u32 count and the entries (<c>0x14193cef0</c>, <c>0x14193d660</c>, <c>0x141acd840</c>), which
    /// come later with <see cref="AddRemnant"/>. The task has no clock and no distance: a remnant is shown until the server
    /// says it was collected or is gone.</summary>
    public static byte[] AddRemnants(uint objectId, RemnantKindPoe2 kind, uint reveal = 0) => Message(AddId, objectId, (ushort)kind,
        // The flames' task has one more u32, the cells within which they are revealed (0x1419553ef; "RevealBreachFlame", 0x141afab40).
        kind == RemnantKindPoe2.Flame ? new LoginWriter().RawU32(0).RawU32(reveal).ToArray() : [0, 0, 0, 0]);

    /// <summary>A remnant that appears: update 0 (<c>0x14193caf0</c>, <c>0x14193d260</c>, <c>0x141acd410</c>), the grid cell as two
    /// u32 (the client adds half a cell, <c>0x1422ef6d0</c>), a u16 art variation (0: the default art; it picks the row's
    /// Variant, <c>0x1422f2b60</c>), then what the kind's own reader takes (vtable +0x58), everything read raw. The client puts
    /// it at the end of its list.</summary>
    public static byte[] AddRemnant(uint objectId, RemnantLookPoe2 look, (int X, int Y) cell)
    {
        var w = new LoginWriter().U8(0).RawU32((uint)cell.X).RawU32((uint)cell.Y).U8(0).U8(0);
        if (look.Kind is RemnantKindPoe2.Infusion or RemnantKindPoe2.Charge) w.U8(checked((byte)look.Extra));
        else if (look.Kind == RemnantKindPoe2.GrimFeast) w.RawU32(look.Extra);
        // Which flame, and who collects it (0: the one whose task it is), 0x141afa9d0 and 0x141aface0.
        else if (look.Kind == RemnantKindPoe2.Flame) w.RawU32(look.Extra).RawU32(0);
        return Message(UpdateId, objectId, (ushort)look.Kind, w.ToArray());
    }

    /// <summary>The remnant at an index of the client's list goes: update 2, collected (the kind's beam to the player, vtable
    /// +0x78), or 3, gone (+0x80); a raw u16 index. The client then moves the last entry to the index. It does not check the
    /// index. The readers' jump tables (<c>0x14193ced0</c>, <c>0x14193d648</c>, <c>0x141acd828</c>) have six cases: 1 is a second name
    /// of 0, so sent for a collected one it reads a cell past the end, and the client stops (27 December 2026); 4 is an index, a
    /// cell and a variation; 5 reads nothing for these kinds.</summary>
    public static byte[] EndRemnant(uint objectId, RemnantKindPoe2 kind, int index, bool collected) => Message(UpdateId, objectId, (ushort)kind,
        [(byte)(collected ? 2 : 3), (byte)index, checked((byte)(index >> 8))]);

    /// <summary>GameObjectTasks "RavenousSwarmManager": what draws the player's swarms, whose own model (Daemon.ao) is empty. Registered with the
    /// factories <c>0x14193ef90</c> and <c>0x14193efe0</c> (class <c>0x143958e70</c>). It hangs the first AnimatedArt of the player's skill
    /// (ravenous_swarm: locust_Minion.ao) on each object it lists (<c>0x141afbfb0</c>, every frame; tried again until the object is there).</summary>
    public const ushort Swarms = 0xebc4;

    /// <summary>The manager, without a swarm: u32 skill id, u16 count of object ids (<c>0x141944850</c>). Its reader drops at each entry all
    /// those whose object it has not looked up yet (<c>0x141afbbb0</c>), so of several at once only the last stays: they come one by one
    /// with <see cref="AddSwarm"/>, some frames apart.</summary>
    public static byte[] AddSwarms(uint objectId, uint skillId) => Message(AddId, objectId, Swarms, new LoginWriter().RawU32(skillId).U8(0).U8(0).ToArray());

    /// <summary>Update 0 (<c>0x141afb770</c>: a raw u16, then raw u32s): the skill whose art they have.</summary>
    public static byte[] SetSwarmSkill(uint objectId, uint skillId) => Swarm(objectId, 0, skillId);

    /// <summary>Update 1: a swarm more.</summary>
    public static byte[] AddSwarm(uint objectId, uint swarmId) => Swarm(objectId, 1, swarmId);

    /// <summary>Update 2, the clip idle_01, or 3, aggro_01_grp, for a swarm.</summary>
    public static byte[] SwarmClip(uint objectId, uint swarmId, bool attacks) => Swarm(objectId, attacks ? 3 : 2, swarmId);

    /// <summary>Update 4: a swarm's base speed, a raw float in the unit of MonsterVarieties MovementSpeed. The manager writes it to the
    /// swarm's Pathfinding (<c>+0x550</c>) whenever that differs, and it is 0 until this comes: the swarm stands.</summary>
    public static byte[] SwarmSpeed(uint objectId, uint swarmId, float speed) => Swarm(objectId, 4, swarmId, BitConverter.SingleToUInt32Bits(speed));

    /// <summary>GameObjectTasks "DjinnCoinManager": the coins of the Disciple's djinns that turn round the player (class <c>0x143956928</c>,
    /// constructor <c>0x141ad4ea0</c>). While a coin is whole its djinn is faded out (<c>0x141ad4900</c>, the parameter djinnFade_CTRLs of its model);
    /// as the djinn begins an action the client breaks the coin itself and lets the djinn appear (<c>0x1421220c0</c>, <c>0x141ad4b10</c>).</summary>
    public const ushort DjinnCoins = 0x8d78;

    /// <summary>The manager without a coin: a u8 count.</summary>
    public static byte[] AddDjinnCoins(uint objectId) => Message(AddId, objectId, DjinnCoins, [0]);

    /// <summary>A coin more (<c>0x141ad5190</c>, u32 0): its key, by which the later messages name it, then what <c>0x141ad4460</c> reads: the
    /// HASH32 of its MiscAnimated, the djinn's object id and whether it is whole. All raw.</summary>
    public static byte[] AddDjinnCoin(uint objectId, uint key, uint art, uint djinnId, bool whole) => Message(UpdateId, objectId, DjinnCoins,
        new LoginWriter().RawU32(0).RawU32(key).RawU32(art).RawU32(djinnId).U8((byte)(whole ? 1 : 0)).ToArray());

    /// <summary>u32 2: the coin falls and is gone (<c>0x141ad58b0</c>, clip dropCoin_01).</summary>
    public static byte[] DropDjinnCoin(uint objectId, uint key) => Message(UpdateId, objectId, DjinnCoins, new LoginWriter().RawU32(2).RawU32(key).ToArray());

    /// <summary>u32 3: the coin is whole again and the djinn in it (<c>0x141ad4960</c>, clip formCoin_01). The client never does this itself.</summary>
    public static byte[] FormDjinnCoin(uint objectId, uint key) => Message(UpdateId, objectId, DjinnCoins, new LoginWriter().RawU32(3).RawU32(key).ToArray());

    private static byte[] Swarm(uint objectId, int what, params uint[] values)
    {
        var w = new LoginWriter().U8((byte)what).U8(0);
        foreach (uint v in values) w.RawU32(v);
        return Message(UpdateId, objectId, Swarms, w.ToArray());
    }

    /// <summary>SkillRequirementIcon: a task without data that a monster gets once (<see cref="InstanceSessionPoe2.FightTask"/>). The client's class does nothing.</summary>
    public const ushort RequirementIcon = 0x090e;

    public static byte[] AddRequirementIcon(uint objectId) => Message(AddId, objectId, RequirementIcon, []);

    private static byte[] Message(ushort id, uint objectId, ushort task, byte[] data) =>
        new LoginWriter().U16(id).U32(objectId).U32(0).U8(0).U16(0).U16(task).Blob(data).ToArray();
}
