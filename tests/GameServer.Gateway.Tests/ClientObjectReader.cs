using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Gateway.Tests;

/// <summary>
/// Reads the data of a created object (S→C 0x2f7) as the 1.0 client (build 27491293) does: the object's flags, the base
/// data, each component of the client's type in order through its creation reader (slot 19 of the component's vtable), then
/// the tasks. Every branch of those readers was read in the client's code; the ones the server has no use for are refused,
/// not skipped, so a writer that starts to set such a flag fails here until its data is described.
/// </summary>
sealed class ClientObjectReader(ClientObjectTypes.ClientType type, byte[] data, ClientObjectReader.Tables? tables = null, bool town = false)
{
    int _at;
    int _life = 1;

    /// <summary>The game's tables a layout depends on: how many AdditionalStatSets a GrantedEffectsPerLevel row's effect has
    /// and whether it has a MinionType, how many stats a Mods row has, an item's type by its hash, what a BuffDefinitions
    /// row adds to its message.</summary>
    public sealed class Tables
    {
        readonly ClientTable _levels, _effects, _buffs;
        readonly Dictionary<ushort, int> _mods = [];
        readonly Dictionary<uint, string> _items = [];
        readonly ClientObjectTypes _itemTypes;

        public Tables(Func<string, byte[]?> read)
        {
            ClientTable Table(string name, int stride) => new(read($"Data/Balance/{name}.datc64")!, stride, name);
            (_levels, _effects, _buffs) = (Table("GrantedEffectsPerLevel", 0x78), Table("GrantedEffects", 0x12a), Table("BuffDefinitions", 0x16f));
            // 0x142b4c130 counts Stat1 to Stat8 (0x142b4cad0) up to the first empty one.
            var mods = Table("Mods", 0x2b5);
            int[] stats = [0x1e, 0x2e, 0x3e, 0x4e, 0x12e, 0x196, 0x1df, 0x1ef];
            for (int row = 0; row < mods.Rows; row++)
                _mods.TryAdd((ushort)(mods.Byte(row, 8) | mods.Byte(row, 9) << 8), stats.TakeWhile(at => mods.Byte(row, at) != 0xfe || mods.Byte(row, at + 7) != 0xfe).Count());
            var items = Table("BaseItemTypes", 0x16d);
            for (int row = 0; row < items.Rows; row++) _items.TryAdd((uint)items.Long(row, 0x8c), items.Text(row, 0));
            _itemTypes = new ClientObjectTypes(read, ".it").FileItems();
        }

        int Effect(uint level) => (int)_levels.Long((int)level, 0);
        public int AdditionalSets(uint level) => (int)_effects.Long(Effect(level), 0xb9);
        public bool Minion(uint level) => _effects.Byte(Effect(level), 0x10e) != 0xfe;   // a null row is all 0xfe
        public int? ModStats(ushort hash) => _mods.TryGetValue(hash, out int n) ? n : null;
        public ClientObjectTypes.ClientType? Item(uint hash) => _items.TryGetValue(hash, out var id) ? _itemTypes.Resolve(id) : null;

        /// <summary>What 0x14246e1d0 reads for a row: the u16 its +0xfe asks for, and a u32 per GrantedStats entry
        /// (+0xdc) when its +0x7c is set.</summary>
        public (bool Extra, int Values) Buff(int row) =>
            (_buffs.Byte(row, 0xfe) != 0, _buffs.Byte(row, 0x7c) != 0 ? (int)_buffs.Long(row, 0xdc) : 0);
    }

    /// <summary>What is wrong with the data, or null when the client reads exactly all of it.</summary>
    public string? Fault()
    {
        string where = "the object's flags";
        try
        {
            Zero(U8() & ~0x03, "object flags");
            where = "the base data";
            BaseData();
            foreach (string c in type.Components)
            {
                where = c;
                Component(c);
            }
            where = "the tasks";
            Tasks();
        }
        catch (InvalidDataException e) { return $"{where}, byte {_at} of {data.Length}: {e.Message}"; }
        return _at == data.Length ? null : $"{data.Length - _at} bytes left after the tasks";
    }

    // Only the owner of what a skill or a monster leaves in the world (value: one u32, kind 1).
    void BaseData()
    {
        for (int n = U8(); n > 0; n--)
        {
            if (U32() is not MonsterObjectPoe2.OwnerKey and var key) throw new InvalidDataException($"base data 0x{key:x8} is not described");
            U8();
            if ((U8(), U8()) is not (1, 1) and var form) throw new InvalidDataException($"the owner's value has the form {form}");
            U32();
        }
    }

    // 0x1421a1cb6: a u8 count, then each task's id and its own data; described: the arrow in the ground (0x141aeb000).
    void Tasks()
    {
        for (int n = U8(); n > 0; n--)
        {
            if (U16() is not SkillObjectPoe2.ArrowTask and var task) throw new InvalidDataException($"task 0x{task:x4} is not described");
            U32(); U32(); U8();
        }
    }

    /// <summary>The same for a component update (S→C 0x2f9). StateMachine (<c>0x142109120</c>), Transitionable
    /// (<c>0x14256ad10</c>) and Inventories (<c>0x1421e32a0</c>, both messages) take the creation layout; the Actor
    /// (<c>0x142532400</c>) and the Player (<c>0x1420e71f0</c>) have their own. The Shrine's (<c>0x14198e400</c>) is its creation and one more
    /// u32, the Monolith's (<c>0x1419153a0</c>) its creation without the essences.</summary>
    public string? UpdateFault(string component)
    {
        if (component is not ("StateMachine" or "Transitionable" or "Inventories" or "Actor" or "Player" or "Shrine" or "Monolith")) return $"{component}'s update is not described";
        if (!type.Components.Contains(component)) return $"the type has no {component}";
        return Rest(component, () =>
        {
            if (component == "Actor") ActorUpdate();
            else if (component == "Player") PlayerUpdate();
            else if (component == "Shrine") { Shrine(); U32(); }
            else if (component == "Monolith") { U8(); U16(); U32(); }
            else Component(component);
        });
    }

    /// <summary>What is wrong with an item's data (0x1429191d0), read alone.</summary>
    public string? ItemFault() => Rest("the item", ItemData);

    /// <summary>
    /// What is wrong with a message about an object, as the code numbers and builds it: the object header
    /// (<c>0x1421725b0</c>), then the message's own reader, found through the 1.0 world factory (<c>0x142571b20</c>) by the
    /// wire id. Only the messages whose data belongs to a component are described.
    /// </summary>
    public string? MessageFault(Func<uint, ClientObjectTypes.ClientType?> typeOf) => Rest("the message", () =>
    {
        ushort id = Big16();
        uint about = Big32();
        U32(); U8(); U16();
        switch (id)
        {
            case 0x1c8:                                               // wire 0x1da, 0x14246b1f0
                if ((Big16() & 0x80) != 0) U32();
                for (int n = 0; n < 4; n++) CompactI();
                U32(); U16(); U8();
                break;
            case 0x1ca: break;                                        // wire 0x1dd: the header alone (11 bytes after the number by the client's own message factory, 27643583)
            case 0x1cc: U16(); U8(); break;                           // wire 0x1df, 0x14246b930
            case 0x1cd: ActionHit(); break;                           // wire 0x1e0, 0x14246c5b0 -> 0x141c3b670
            case 0x1dd: U32(); U32(); U32(); U32(); break;            // wire 0x1f2, 0x14246f660
            case 0x1ed: U16(); Block(); break;                        // wire 0x202, 0x14246e7e0
            case 0x1f9: TriggeredAction(); break;                     // wire 0x20e, 0x14246bc40
            case 0x1fb or 0x30e: U16(); U32(); U16(); U8(); Block(); break;        // wire 0x210, 0x14246c530; 0x334, 0x14246cc70
            case 0x2fa: break;                                        // wire 0x31e: the header alone
            case 0x1d0: U8(); U32(); U16(); break;                   // wire 0x1e3, 0x14246f0c0
            case 0x1d3: U8(); StatList(); break;                     // wire 0x1e6, 0x142470300
            case 0x1e4: Zero(U8() & ~7, "0x1e4's flags"); U8(); U32(); break;       // wire 0x1f9, 0x14246e8e0
            case 0x1eb: Buff(); break;                                // wire 0x200, 0x14246e1d0
            case 0x1ec: U16(); break;                                 // wire 0x201, 0x14246b350
            case 0x1f1: if (U8() != 0) for (int n = U8(); n > 0; n--) U8(); break;     // wire 0x206, 0x1424706e0
            case 0x64: for (int n = 0; n < 4; n++) CompactI(); U8(); break;             // wire 0x6f, 0x14246d2d0
            case 0xa3: U8(); U8(); break;                             // wire 0xb0, 0x14246f570
            case 0x1cb: U16(); U32(); U32(); break;                   // wire 0x1de, 0x14246b830
            case 0x1cf:                                               // wire 0x1e2, 0x14246ef50
                int pool = U8();
                U8();
                if ((pool & 0x80) != 0) CompactI();
                if ((pool & 0x40) != 0) U32();
                if ((pool & 0x20) != 0) U32();
                if ((pool & 0x10) != 0) U16();
                break;
            case 0x1d5 or 0x1fe: U8(); break;                         // wire 0x1e8, 0x14246b560; 0x216, 0x14256f2b0
            case 0x1e0: U32(); U32(); U32(); U32(); U8(); U8(); U8(); break;            // wire 0x1f5, 0x14246f9e0
            case 0x1f2: U16(); U16(); U32(); U8(); U8(); U32(); break;                  // wire 0x207, 0x142571030
            case 0x1fc: U32(); U16(); U8(); break;                    // wire 0x214, 0x14246c920
            case 0x2ba: FunctionCall(); break;                        // wire 0x2da, 0x142172a60
            case 0x2f7:                                               // wire 0x31b, 0x14246e9d0; the object itself: Fault
                U32();
                uint size = CompactU();
                if (size != data.Length - _at) throw new InvalidDataException($"an object of {size} bytes, {data.Length - _at} follow");
                Take((int)size);
                break;
            case 0x2fe:                                               // wire 0x322, 0x14246ed00; the variables 0x1421a1f27
                uint variables = CompactU();
                if (variables != data.Length - _at) throw new InvalidDataException($"variables of {variables} bytes, {data.Length - _at} follow");
                for (int n = U8(); n > 0; n--)
                {
                    U32(); U8();
                    if (U8() is not (> 0 and var values)) continue;  // no type after a count of 0
                    if (U8() is not (1 or 0xb) and var value) throw new InvalidDataException($"a variable of type {value} is not described");
                    Take(4 * values);
                }
                break;
            case 0x2ff or 0x300: U16(); Block(); break;               // wire 0x323 and 0x324, 0x14246edc0; the task's own data is not described
            case 0x324: U8(); for (int n = 0; n < 3; n++) { U8(); U8(); Text(); } break;       // wire 0x351, 0x14246d410
            case 0x2f9:
                uint length = CompactU();
                if (length != data.Length - _at) throw new InvalidDataException($"an update of {length} bytes, {data.Length - _at} follow");
                int index = U8();
                if (typeOf(about) is not { } t) throw new InvalidDataException("an update of an unknown object");
                if (index >= t.Components.Count) throw new InvalidDataException($"component {index} of {t.Components.Count}");
                if (new ClientObjectReader(t, Take(data.Length - _at).ToArray(), tables).UpdateFault(t.Components[index]) is { } fault)
                    throw new InvalidDataException(fault);
                break;
            default: throw new InvalidDataException($"message 0x{id:x} is not described");
        }
    });

    /// <summary>The same for the messages that are about no object: a u8 route comes first.</summary>
    public string? RouteFault() => Rest("the message", () =>
    {
        ushort id = Big16();
        if (id == 0x2f4) { CompactU(); return; }                      // wire 0x318, 0x1421726a0: no route
        U8();
        switch (id)
        {
            // Read through the instance factory (0x14255a816) by the wire id; 0x142164710 reads the route alone.
            case 0x2f5 or 0xff or 0x12b or 0x169: break;              // wire 0x319, 0x10d, 0x13d, 0x17b, all 0x142164710
            case 0x18:                                                // wire 0x1d, 0x14253a830 -> 0x14259ab20
                Text(); Text(); Text();
                Zero(U16(), "a chat line's flags"); U8(); U8(); Take(8); U8();
                Zero(U8(), "a chat line's items");
                break;
            case 0x21:                                                // wire 0x26, 0x1425448b0
                int types = Big16(), loaded = Big16();
                if (loaded > types) throw new InvalidDataException($"{loaded} types to load of {types}");
                Take(3 * types);
                break;
            case 0x23:                                                // wire 0x28, 0x142541e50
                CompactU(); U8();
                for (int n = U8(); n > 0; n--)
                {
                    Tabs(); Tabs();
                    for (int k = U8(); k > 0; k--) { U32(); U32(); }
                    Text(); Take(3);
                }
                for (int n = U8(); n > 0; n--) { U32(); U8(); U8(); U8(); Take(3); for (int k = Big16(); k > 0; k--) U16(); }
                break;
            case 0x24: U8(); U32(); break;                            // wire 0x29, 0x142163b80
            case 0x28: U16(); Text(); break;                          // wire 0x2d, 0x14253b8b0
            case 0x29: Block(); U16(); U32(); U16(); Block(); U32(); U8(); U8(); Take(64); Take(8); U8(); break;     // wire 0x2e, 0x14253bc30
            case 0x3a:                                                // wire 0x3f, 0x14253c420
                U16(); U16(); U16(); U8(); U8();
                for (int n = Big16(); n > 0; n--) { U8(); Take(8); }
                Zero(U8() & 2, "the tree's flag 1, which leaves the lists out");
                for (int n = Big16(); n > 0; n--) { U16(); U8(); }
                Take(2 * Big16()); Take(2 * Big16()); Take(4 * Big16()); Take(4 * U8());
                break;
            case 0x5a: U32(); Take(22); break;                        // wire 0x65, 0x14253d890
            case 0x66:                                                // wire 0x71, 0x14253dbf0
                U8();
                for (int n = U8(); n > 0; n--)
                {
                    U32(); U8(); Take(5);
                    if (U8() != 0) U8();
                    if (U8() != 0) U8();
                    U8(); Take(3 + 24 + 24);
                }
                break;
            case 0x6a: U8(); break;                                   // wire 0x75, 1.0.1's 0x1424ffce4: the button to interact with
            case 0x6b or 0x2db: U32(); break;                         // wire 0x76 and 0x2fc, 0x1409b8f60
            case 0x6d: U8(); break;                                   // wire 0x78, 0x14253e220
            case 0x98: U8(); Take(16); break;                         // wire 0xa4, 0x14253ef90
            case 0xa8: U32(); U16(); break;                           // wire 0xb5, 0x142540420
            case 0xaf:                                                // wire 0xbc, 0x142540670
                U32(); U16(); U8(); U8();
                Take(4 * Big16());
                for (int n = Big16(); n > 0; n--) { CompactU(); U32(); Text(); U8(); }
                break;
            case 0xb2:                                                // wire 0xbf, 0x14253f4b0
                U8(); U8(); U8(); U32(); U16(); U8(); U8();
                for (int n = U8(); n > 0; n--)
                {
                    U32();
                    if (U16() == 0) continue;
                    U16(); U8(); U8(); U8(); Text(); Block();
                }
                break;
            case 0xd9: U32(); U32(); U32(); U8(); Text(); U32(); U16(); break;          // wire 0xe6, 0x1425411d0
            case 0xda: U32(); U8(); break;                            // wire 0xe7, 0x14215f1e0
            case 0xde:                                                // wire 0xeb, 0x1425426f0 -> 0x142b9baa0
                U8(); U32(); U32();
                uint removed = Big32();
                if (removed == uint.MaxValue) throw new InvalidDataException("an inventory emptied at once is not described");
                for (; removed > 0; removed--) U32();
                for (uint n = Big32(); n > 0; n--) { U32(); U8(); U8(); ItemBlock(); }
                if (U8() != 0) Take(16);
                break;
            case 0xdf:                                                // wire 0xec, 0x140e3aed0 -> 0x1429210a0; the entry sends all in one buffer
                while (true)
                {
                    U8(); U32(); U8(); U8(); U8(); U8();
                    int kind = U8();
                    if ((kind & 0x08) != 0) Take(8);
                    if ((kind & 0x10) != 0) Take(16);
                    for (uint n = CompactU(); n > 0; n--) { U32(); U8(); U8(); ItemBlock(); }
                    if (_at == data.Length) return;
                    if (Big16() is not 0xdf and var next) throw new InvalidDataException($"message 0x{next:x} behind an inventory");
                    U8();
                }
            case 0xe4: for (int n = U8(); n > 0; n--) { U8(); U16(); } break;           // wire 0xf1, 0x142543620
            case 0xe8: U8(); U16(); U32(); break;                     // wire 0xf5, 0x142167010
            case 0x141: U16(); break;                                 // wire 0x153, 0x14215f900
            case 0x14a: Take(16); break;                              // wire 0x15c, 0x14216d6d0
            case 0x14e: U8(); Tabs(); break;                          // wire 0x160, 0x1425424e0
            case 0x168: Guild(); for (int n = Big16(); n > 0; n--) GuildMember(); break;                             // wire 0x17a, 0x142547850
            case 0x16a: GuildMember(); break;                         // wire 0x17c, 0x142547aa0
            case 0x16b: Text(); break;                                // wire 0x17d, 0x14215e290
            case 0x16c: Guild(); break;                               // wire 0x17e, 0x142547d50
            case 0x226:                                               // wire 0x241, 0x14254bab0
                for (int n = U8(); n > 0; n--) Cosmetic();
                for (int n = U8(); n > 0; n--) { U8(); U32(); U32(); Take(8); U8(); }
                Zero(U8(), "the worn cosmetics' third list"); Zero(U8(), "the worn cosmetics' fourth list");
                U8();
                break;
            case 0x227: for (uint n = Big32(); n > 0; n--) Cosmetic(); U8(); break;     // wire 0x242, 0x14254bed0
            case 0x228: U8(); Take((int)CompactU()); break;           // wire 0x243, 0x14254c160
            case 0x229: Take(16); break;                              // wire 0x244, 0x14254af80
            case 0x238: U8(); U8(); Cosmetic(); U8(); break;          // wire 0x254, 0x1424cdb80
            case 0x239: U8(); U8(); U32(); break;                     // wire 0x255, 0x142167990
            case 0x242: U32(); Take(8); break;                        // wire 0x25f, 0x140a0ecb0
            case 0x27a: for (int n = U8(); n > 0; n--) MessageMod(); break;             // wire 0x29a, 0x14254e7f0 -> 0x142b4be70
            case 0x2d1: U16(); U32(); for (ulong n = BinaryPrimitives.ReadUInt64LittleEndian(Take(8)); n > 0; n--) ItemBlock(); break;     // wire 0x2f2, 0x1421710e0
            case 0x2e1: for (uint n = CompactU(); n > 0; n--) { Take(8); U32(); U32(); U8(); ItemBlock(); } U8(); break;                   // wire 0x302, 0x1425565f0
            case 0x2e2: for (uint n = CompactU(); n > 0; n--) { U32(); U32(); } break;  // wire 0x303, 0x14216c480
            case 0x2e5: U16(); U32(); break;                          // wire 0x306, 0x1425551f0
            case 0x2f1: U16(); U8(); break;                           // wire 0x315, 0x14253f100
            case 0x352: for (int n = U8(); n > 0; n--) { U8(); U16(); U16(); } break;   // wire 0x381, 0x142555430
            case 0x20: U8(); U32(); break;                            // wire 0x25, 0x14253b710
            case 0x134: U8(); U32(); U8(); break;                     // wire 0x146, 0x142545cc0
            case 0x30f: U8(); Block(); break;                         // wire 0x336, 0x142170710
            default: throw new InvalidDataException($"message 0x{id:x} is not described");
        }
    });

    /// <summary>What is wrong with any message the server sends in the world, by its id: the world factory's are about an object.</summary>
    public string? SentFault(Func<uint, ClientObjectTypes.ClientType?> typeOf) =>
        BinaryPrimitives.ReadUInt16BigEndian(data) is 0x64 or 0xa3 or (>= 0x1c0 and <= 0x1ff) or 0x2ba or (>= 0x2f7 and <= 0x300) or 0x30e or 0x324
            ? MessageFault(typeOf) : RouteFault();

    void Block() => Take(Big16());

    // 0x142142f20: a u16 count of code points, each a byte, 0x80 and its u16, or 0xc0 and its u32.
    void Text()
    {
        for (int n = Big16(); n > 0; n--)
            switch (U8())
            {
                case < 0x80: break;
                case 0x80: U16(); break;
                case 0xc0: U32(); break;
                case var mark: throw new InvalidDataException($"a letter marked 0x{mark:x}");
            }
    }

    // 0x142919100: a u16 length and the item.
    void ItemBlock()
    {
        if (new ClientObjectReader(type, Take(Big16()).ToArray(), tables).ItemFault() is { } fault) throw new InvalidDataException(fault);
    }

    // 0x142560990, each 0x14212ae50.
    void Tabs()
    {
        for (int n = Big16(); n > 0; n--)
        {
            U32(); U32(); Text(); Block(); U16();
            int flags = U8();
            U8(); U16(); U8(); U8(); U8(); U8();
            if ((flags & 0x20) != 0) Take(8);
            if ((flags & 0x10) != 0) U8();
            if ((flags & 0x40) != 0) U32();
        }
    }

    void Guild() { Text(); Text(); Text(); Take(8); U16(); }          // 0x14215c440
    void GuildMember() { Text(); Take(8); U8(); U8(); }

    // 0x142157d60.
    void Cosmetic()
    {
        int flags = U8();
        U32(); U32(); Take(8); Text(); Text(); U8();
        Zero(U8(), "a cosmetic's first variant"); Zero(U8(), "a cosmetic's second variant");
        if ((flags & 2) != 0) U32();
    }

    // As Mod, its hash big-endian.
    void MessageMod()
    {
        ushort hash = Big16();
        U8();
        for (int n = (tables ?? throw new InvalidDataException("a mod, without the Mods table to read it by")).ModStats(hash)
            ?? throw new InvalidDataException($"no mod has the hash 0x{hash:x}"); n > 0; n--) CompactI();
    }

    void FunctionCall()
    {
        if (U8() is not 1 and var kind) throw new InvalidDataException($"a function's target of kind {kind} is not described");
        CompactU(); U32();
        for (int mask = U8(); mask != 0; mask >>= 1)
        {
            if ((mask & 1) == 0 || U8() is not (> 0 and var count)) continue;       // no type after a count of 0
            if (U8() is not (1 or 0xb) and var value) throw new InvalidDataException($"an argument of type {value} is not described");
            Take(4 * count);
        }
    }

    void ActionHit()
    {
        int flags = Big16(), kind = U8();
        if ((kind & 0x10) != 0) U16();
        if ((kind & 0x20) != 0) U8();
        if ((kind & 0x40) != 0) U8();
        if ((kind & 0x80) != 0) U32();
        if ((kind & 0x02) != 0) U8();
        CompactU();
        if ((kind & 0x02) == 0) { U16(); U8(); U32(); }
        if ((kind & 0x04) != 0) U16();
        if ((kind & 0x08) != 0) U16();
        if ((flags & 0x400) != 0) U16();
    }

    void TriggeredAction()
    {
        U32(); U16();
        int flags = Big16();
        U32();
        if ((flags & 0x20) != 0) U32();
        if ((flags & 0x2000) != 0) { CompactI(); CompactI(); }
        if ((flags & 0x200) != 0)                                     // 0x141d87d50: only its list of ints is described
        {
            Zero(U8() & ~0x80, "the action data's other parts");
            Zero(U8(), "the action data's second flags");
            for (uint n = CompactU(); n > 0; n--) U32();
        }
        CompactI(); CompactI();
    }

    string? Rest(string where, Action read)
    {
        try { read(); }
        catch (InvalidDataException e) { return $"{where}, byte {_at} of {data.Length}: {e.Message}"; }
        return _at == data.Length ? null : $"{data.Length - _at} bytes left";
    }

    void Component(string name)
    {
        switch (name)
        {
            // Slot 19 is ret 0 (0x140132d40).
            case "BaseEvents" or "Pathfinding" or "Monster" or "Functions" or "ControlZone" or "SectorEvents" or "Brackets"
                or "LimitedLifespan" or "DiesAfterTime" or "Preload" or "Projectile" or "PlayerClass" or "StatTracking": break;
            case "HideoutDoodad": break;             // 0x1421df5c0: nothing outside a hideout (the server serves none)
            case "Positioned": Positioned(); break;
            case "Stats": Stats(); break;
            case "ObjectMagicProperties": MagicProperties(); break;
            case "Buffs": Zero(U16(), "buffs"); break;    // 0x1420cbf00: u16 count
            case "Life": Life(); break;
            case "Animated": Animated(); break;
            case "Inventories": Inventories(); break;
            case "Actor": Actor(); break;
            case "PetAi": U32(); U32(); break;       // 0x1420e4d70: the owner, u32
            case "Transitionable": U8(); break;      // 0x14256aef0
            case "StateMachine": StateMachine(); break;
            case "MinimapIcon":                       // 0x1421f3f50: bit 0 an icon row, bit 3 a variant
                Zero(U8() & 0x09, "MinimapIcon flags 0 and 3");
                break;
            case "InteractionAction": Zero(U8() & 0x08, "InteractionAction flag 3"); break;     // 0x1421e18e0
            case "NPC": U8(); U8(); break;           // 0x1421f8f60
            case "TriggerableBlockage":              // 0x142236b30
                if (U8() != 0) for (int n = U8(); n > 0; n--) U8();
                break;
            case "Chest": U8(); U8(); U8(); break;   // 0x1420ce710
            case "Portal": U8(); break;              // 0x1420ecc60
            case "AreaTransition":                    // 0x1421d5f90, the destination 0x1421d79b0
                int state = U8() & 0x7f;
                if (U8() is not 2 and var variant) throw new InvalidDataException($"destination kind {variant} is not described");
                U16();
                if (town && state == 0) CompactU();
                break;
            case "Monolith":                          // 0x141914fd0, the client's own class (vtable 0x143932a30); its base's is ret 0
                U8(); U16();
                for (int n = U8(); n > 0; n--) U32();
                U32();
                break;
            case "Shrine": Shrine(); break;
            case "GroundEffect": GroundEffect(); break;
            case "Player": Player(); break;
            case "WorldItem":                         // 0x142237930
                if (U32() != 0) U32();
                U8(); U32();
                ItemData();
                break;
            default: throw new InvalidDataException("this component's reader is not described");
        }
    }

    // 0x1420efb00. A type with a Sector component has two more u32 in front (+0x2a, set by 0x1420ef0a0).
    void Positioned()
    {
        if (type.Components.Contains("Sector")) { U32(); U32(); }
        U32(); U32(); U32(); U16();
        int flags0 = U8(), flags1 = U8(), flags2 = U8();
        Zero(flags0 & ~0x04, "Positioned's first flags"); Zero(flags1, "Positioned's second flags"); Zero(flags2, "Positioned's third flags");
        if ((flags0 & 0x04) != 0) { U32(); U32(); }     // the fixed height
    }

    // 0x14256b9d0.
    void Stats()
    {
        StatList();
        if (type.WeaponSets)
        {
            U8(); Zero(U8(), "Stats' second byte");
            for (int i = 0; i < 3; i++) Zero(U8(), "Stats' stance bytes");
            for (int n = U8(); n > 0; n--) { U8(); StatList(); }
        }
        U32(); U8(); U8();
    }

    void StatList() { for (uint n = CompactU(); n > 0; n--) { CompactU(); CompactI(); } }

    // 0x1421fb6f0: the base magic properties, then a u8 whose bit 1 adds a u16.
    void MagicProperties() { BaseMagicProperties(); if ((U8() & 0x02) != 0) U16(); }

    // 0x1429289a0. Returns whether the object is identified.
    bool BaseMagicProperties()
    {
        int flags = U16(); U8();
        bool identified = (flags & 0x08) != 0;
        void Mods(int bit) { if ((flags & 1 << bit) != 0) for (int n = U8(); n > 0; n--) Mod(); }
        if ((flags & 0x200) != 0) { U8(); U8(); }
        Mods(4); Mods(6); Mods(10);
        if (identified)
        {
            if ((flags & 0x80) != 0) WStr();
            else if ((flags & 0x100) != 0) for (int n = U8(); n > 0; n--) U32();
            Mods(5);
        }
        if ((flags & 0x800) != 0) U32();
        return identified;
    }

    // 0x142b4c130: a mod the Mods table does not have ends the client too.
    void Mod()
    {
        ushort hash = U16();
        U8();
        int stats = (tables ?? throw new InvalidDataException("a mod, without the Mods table to read it by")).ModStats(hash)
            ?? throw new InvalidDataException($"no mod has the hash 0x{hash:x}");
        for (; stats > 0; stats--) CompactI();
    }

    static readonly uint[] TrailingU16 = [0x192c7aab, 0x365f206a, 0x503da850, 0x9aff2df6];

    // 0x1429191d0, then each component's reader: slot 5 of the vtable the component's type creates it with (its own slot 1).
    void ItemData()
    {
        uint hash = U32();
        var item = (tables ?? throw new InvalidDataException("an item, without the tables to read it by")).Item(hash)
            ?? throw new InvalidDataException($"no item type has the hash 0x{hash:x}");
        Zero(U16() & 0x200, "the item's flag 9");
        foreach (string c in item.Components)
            switch (c)
            {
                // Slot 5 is ret 0 (0x140132d40). Armour's (vtable 0x143b53408) and Map's (0x143b52508) too: an armour's
                // roll and a waystone's bytes of the earlier game are not read.
                case "LocalStats" or "AttributeRequirements" or "Weapon" or "Usable" or "Flask" or "Quest" or "Shield" or "Wieldable"
                    or "Spirit" or "Belt" or "SoulCore" or "Armour" or "Map": break;
                case "Base": ItemBase(); break;
                case "Mods": ItemMods(); break;
                case "Quality" or "Toggleable": U8(); break;     // 0x142b5b030, 0x142b5fc20
                case "UltimatumKey": U8(); break;                // 0x142b6eda0
                case "Charges": CompactI(); break;               // 0x142b3e600
                case "Stack": U16(); break;                      // 0x142aa2420
                case "SkillGem": U32(); U32(); U32(); U8(); U8(); U16(); break;     // 0x14290a780
                case "Sockets": Sockets(); break;
                case "TamedMonster": BaseMagicProperties(); break;               // 0x142b77c80, a jump to 0x1429289a0
                default: throw new InvalidDataException($"the item component {c}'s reader is not described");
            }
        if (TrailingU16.Contains(hash)) U16();                   // 0x142918cf0
    }

    // 0x142914230.
    void ItemBase()
    {
        U16(); U8(); U8();
        int flags = U8(), high = U8();
        U8();
        if ((flags & 0x01) != 0) U8();
        if ((high & 0x10) != 0) { U32(); U32(); }
        if ((flags & 0x04) != 0) WStr();
        else if ((flags & 0x02) != 0) U16();
        if ((flags & 0x08) != 0) U32();
        if ((flags & 0x10) != 0) WStr();
        if ((flags & 0x20) != 0) for (int n = U8(); n > 0; n--) { U32(); U32(); }
        if ((flags & 0x40) != 0) ItemData();
        if ((flags & 0x80) == 0) return;
        U8(); U32();
        for (int n = U8(); n > 0; n--) { U32(); CompactU(); }
    }

    // 0x1429070d0.
    void ItemMods()
    {
        U8(); U8(); U8();
        int flags = U8();
        if ((flags & 0x20) != 0) { U16(); U16(); U8(); }
        if ((flags & 0x08) != 0) U8();
        for (int n = U8(); n > 0; n--) ItemData();
        for (int n = U8(); n > 0; n--) ItemData();
        if (!BaseMagicProperties()) U8();
    }

    // 0x142910130.
    void Sockets()
    {
        int counts = U8();
        if ((counts & 3) != 0) return;
        for (int n = counts >> 2 & 7; n > 0; n--) if ((U8() & 1) != 0) ItemData();
        for (int n = counts >> 5; n > 0; n--) U8();
    }

    // 0x14246e1d0.
    void Buff()
    {
        U16();
        int row = Big16();
        U32(); U16(); U16();
        int flags = Big16();
        if ((flags & 0x01) != 0) { CompactU(); U32(); U8(); U16(); }
        if ((flags & 0x02) != 0) U32();
        if ((flags & 0x80) != 0) U32();
        if ((flags & 0x04) != 0) U16();
        if ((flags & 0x08) != 0) { U16(); U32(); U8(); }
        if ((flags & 0x10) != 0) U16();
        if ((flags & 0x20) != 0) U8();
        var (extra, values) = (tables ?? throw new InvalidDataException("a buff, without the BuffDefinitions table to read it by")).Buff(row);
        if (extra) U16();
        for (; values > 0; values--) U32();
        for (uint n = Big32(); n > 0; n--) U32();
    }

    // 0x142532410 on an existing Actor: bit 1 her facing stays off the walk (+0x91e), bit 2 the skills' change (0x142576980), bit 3 what the skills have out (0x14252bdb0).
    void ActorUpdate()
    {
        int flags = U8();
        Zero(flags & ~0x0e, "the Actor update's flags beyond the skills");
        if ((flags & 0x04) != 0) SkillChange();
        if ((flags & 0x08) == 0) return;
        U32(); U32();
        for (int n = U16(); n > 0; n--) { U32(); U32(); U16(); U32(); U8(); U32(); U8(); }
    }

    void SkillChange()
    {
        int added = U8(), removed = U8();
        for (; added > 0; added--) SkillRecord();
        for (; removed > 0; removed--) U32();
        for (int n = U8(); n > 0; n--) { U32(); U32(); }
        for (int n = U8(); n > 0; n--) { U32(); U32(); U32(); }
        if (U8() != 0) for (int n = U8(); n > 0; n--) U8();
    }

    // 0x1420e71f0: the quest flags (bit 1) and the second set (bit 3) come before the experience (bit 0).
    void PlayerUpdate()
    {
        int flags = U16();
        Zero(flags & ~0x0f, "the Player update's flags beyond the fourth");
        if ((flags & 0x02) != 0) FlagSet();
        if ((flags & 0x08) != 0) FlagSet();
        if ((flags & 0x01) != 0) U32();
        if ((flags & 0x04) != 0) U16();
    }

    void FlagSet() { for (int n = U16(); n > 0; n--) { U8(); U32(); U32(); } }      // 0x142111e70

    // 0x1421edba0: seven pools (0x1421ed7f0 with, 0x1421ea1a0 without a last u32), a (u32, i16) for each entry of the
    // list at +0x3d0 and one more, the flags. The constructor 0x1421e74f0 makes that list's three entries only when the
    // type's Stats has enable_weapon_sets (0x1421e7b43), as a player's.
    void Life()
    {
        void Pair() { U32(); U16(); }
        uint Pool(bool full) { uint current = U32(); Pair(); U32(); if (full) U32(); return current; }
        _life = (int)Pool(true); Pool(false); Pool(true); Pool(false); Pool(false); Pool(true); Pool(true);
        for (int i = type.WeaponSets ? 3 : 0; i >= 0; i--) Pair();
        U8();
    }

    // 0x1421d1c30: bit 0 the .ao, bit 1 as a row instead of a path.
    void Animated()
    {
        int flags = U8();
        Zero(flags & ~0x01, "Animated flags beyond the first");
        if ((flags & 1) != 0) WStr();
    }

    // 0x1421e32a0, a slot's record 0x142b8a950 (two (u16, u32, u8) references 0x142b8a490 / 0x142b8a6b0 ... as the
    // character screen's).
    void Inventories()
    {
        for (int n = U8(); n > 0; n--)
        {
            U8();
            if (U8() == 0) continue;
            for (int i = 0; i < 2; i++) { U16(); U32(); Zero(U8(), "a worn item's extra colours"); }
            U8(); U16(); U8(); U8(); U8();
        }
        for (int n = U8(); n > 0; n--) U32();
    }

    // 0x14252fc30.
    void Actor()
    {
        for (int i = 0; i < 3; i++) { U8(); U8(); WStr(); }        // the hands' weapon types
        Zero(U8() & ~0x02, "Actor's skill flags");                          // 0x142532410
        SkillList();
        int first = U8(), second = U8(), third = U8();
        Zero(first & ~0x04, "Actor's flags"); Zero(second, "Actor's flags"); Zero(third & ~0x10, "Actor's flags");
        U16(); Zero(U8(), "Actor's flag byte");
        for (int i = 0; i < 4; i++) Zero(U8(), "Actor's four entries");
        U32();
        if (_life <= 0) throw new InvalidDataException("a dead object's Actor has a death's data after this");
        if ((first & 0x04) != 0) { U8(); U8(); U32(); U32(); }      // the stance, its weapon state and that one's two timers
        if ((third & 0x10) != 0) Acting();
    }

    /// <summary>The id the tests give a skill of the class walk_emerge (0x3c9): the class is the skill's record's, which the message does not name.</summary>
    public const uint WalkEmergeSkill = 0x40000001;

    // The action it is in: 0x14254583a, 0x141c20ba0, then the action class's own reader (vtable +0x4b0).
    void Acting()
    {
        const uint emerge = 0x20004101;
        uint skill = U32();
        U16(); U32(); U32(); U32(); U32(); U16();                   // number, stamp, target, cell, flags
        U32(); U32(); U32(); U8(); U8(); U8(); U32();               // three answers, three flags, seconds
        Zero(U8(), "an action's further fields");
        U8();
        if (skill == WalkEmergeSkill) U32();                        // 0x141c78db0: the seconds it has walked
        int clip = U8();                                            // 0x14223a330
        if ((clip & 1) == 0) throw new InvalidDataException("an action without a clip");
        U16();
        if ((clip & 0x02) != 0) U8();
        if ((clip & 0x04) != 0) U8();
        if ((clip & 0x08) != 0) U8();
        if ((clip & 0x10) != 0) U32();
        if ((clip & 0x20) != 0) U32();
        Zero(U8(), "an additive track");
        U32();
        if (skill == emerge) U32();                                 // 0x141f60f50
    }

    // 0x142575bf0.
    void SkillList()
    {
        for (int n = U8(); n > 0; n--) SkillRecord();
        for (int n = U8(); n > 0; n--) { U32(); U32(); U32(); }
        for (int n = U8(); n > 0; n--) U8();
        for (uint n = U32(); n > 0; n--) { U32(); for (uint c = U32(); c > 0; c--) { U32(); U32(); U32(); U32(); } }
    }

    // 0x142573e20.
    void SkillRecord()
    {
        U32(); U8();
        uint level = EffectReference();
        if ((U8() & 1) != 0) { U32(); U32(); }
        for (int n = U8(); n > 0; n--) { EffectReference(); U32(); }
        U32(); U32(); U32(); U8();
        StatList();
        for (int n = tables!.AdditionalSets(level); n > 0; n--) StatList();
        if (tables.Minion(level)) Zero(U8(), "a skill's minions");
        if (U8() != 0) StatList();
    }

    // 0x142b4b4e0: the GrantedEffectsPerLevel row, its stat set's row and one per additional stat set.
    uint EffectReference()
    {
        if (tables is null) throw new InvalidDataException("a skill, without the GrantedEffects tables to read it by");
        void StatSet() { if (U8() != 0) U8(); U32(); }
        Zero(U8(), "a skill's reference kind");
        uint level = U32();
        StatSet();
        for (int n = tables.AdditionalSets(level); n > 0; n--) StatSet();
        return level;
    }

    // 0x142108b10: the client throws unless the counts are its type's.
    void StateMachine()
    {
        int states = U8(), timers = U8();
        if (states != type.SharedStates.Count || timers != type.SharedTimers.Count)
            throw new InvalidDataException($"{states} shared states and {timers} timers, the client's type has " +
                $"{type.SharedStates.Count} ({string.Join(", ", type.SharedStates)}) and {type.SharedTimers.Count} ({string.Join(", ", type.SharedTimers)})");
        for (; states > 0; states--) { CompactI(); U8(); }
        for (; timers > 0; timers--) { U32(); U8(); }
    }

    // 0x14198e960 -> 0x1421047e0. Row 0xff ends it after the second byte.
    void Shrine()
    {
        int row = U8();
        U8();
        if (row == 0xff) return;
        for (int n = U8(); n > 0; n--) U8();
        U32();
    }

    // 0x1420d6e40, 0x1420d6990.
    void GroundEffect()
    {
        U16();
        int flags = U16();
        Zero(flags & 0x3e, "GroundEffect flags 1 to 5");
        U32(); U32();
        if ((flags & 1) != 0) U8();
        if (type.Components.Contains("Animated")) { U8(); U32(); }
    }

    // 0x1420e5840.
    void Player()
    {
        WStr(); U8(); U32(); U32(); U32(); U16(); U16(); U32(); U32();
        FlagSet(); FlagSet();
        for (int i = 0; i < 6; i++) U8();
        U16(); U16(); U8(); U8(); U8();
        for (uint n = CompactU(); n > 0; n--) U32();
        for (int n = U8(); n > 0; n--) U32();
    }

    static void Zero(int value, string what)
    {
        if (value != 0) throw new InvalidDataException($"{what} (0x{value:x}): what follows them is not described");
    }

    ReadOnlySpan<byte> Take(int n)
    {
        if (n > data.Length - _at) throw new InvalidDataException("Buffer Underflow");
        _at += n;
        return data.AsSpan(_at - n, n);
    }

    byte U8() => Take(1)[0];
    ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    ushort Big16() => BinaryPrimitives.ReverseEndianness(U16());      // messages' own fields: 0x142584b20, then ntohs, ntohl
    uint Big32() => BinaryPrimitives.ReverseEndianness(U32());
    void WStr() => Take(checked((int)Math.Min(U32(), int.MaxValue / 2) * 2));

    // 0x1418e8aa0 and 0x142115bd0: the first byte's leading ones are the bytes after it.
    uint CompactU()
    {
        byte first = U8();
        int more = first < 0x80 ? 0 : first < 0xc0 ? 1 : first < 0xe0 ? 2 : first < 0xf0 ? 3 : 4;
        uint value = more == 4 ? 0u : (uint)(first & (0x7f >> more));
        foreach (byte b in Take(more)) value = value << 8 | b;
        return value;
    }

    void CompactI() => CompactU();
}
