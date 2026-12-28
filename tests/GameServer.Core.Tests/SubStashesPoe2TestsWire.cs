using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the stash puts on the wire, read to the last byte with models of client 1.0.1's own readers (build 27643583;
/// the addresses are at each).</summary>
public partial class SubStashesPoe2Tests
{
    static readonly Poe2WireIds Wire = Poe2WireIds.Client101;

    static uint MainId(InstanceSessionPoe2 s, Poe2Items.ItemType t) => s.MainInventory.Single(e => e.Item.TypeHash == t.Hash).Id;
    static Accounts.SavedItem In(Poe2Items.ItemType t, byte x) => new(Main, x, 0, t.Hash, 1);

    /// <summary>The client's side of the stash: its inventory manager and its tab lists.</summary>
    sealed partial class Client
    {
        public sealed record Inventory(byte Kind, byte Row, byte Width, byte Height, ulong? Key)
        {
            public Dictionary<uint, (byte X, byte Y)> Items { get; } = [];
        }

        public sealed class Tab
        {
            public uint Inventory;
            public ulong? Key;
            public ushort Parent;
            public byte Type;
            public bool Loaded;
            public string Name = "";
            public uint Colour, Affinities;
            public ushort Position;
            public bool Public;
        }

        public readonly Dictionary<uint, Inventory> Inventories = [];
        public List<Tab> Tabs = [];
        int _last;

        /// <summary>Reads one sent buffer whole; false for a message of no concern here.</summary>
        public bool Read(byte[] wire)
        {
            // Every read is checked: past the end the client waits for more bytes, and never gets them.
            int at = 0;
            byte U8() => at < wire.Length ? wire[at++] : throw new InvalidDataException($"pid {_last} is cut short");
            ushort U16() => (ushort)(U8() << 8 | U8());
            uint U32() => (uint)(U16() << 16 | U16());
            ulong Raw64() { ulong v = 0; for (int i = 0; i < 8; i++) v |= (ulong)U8() << (8 * i); return v; }
            uint Compact()   // 0x1409fbb70, its first two forms
            {
                byte b = U8();
                Assert.True(b < 0xc0);
                return b < 0x80 ? b : (uint)((b & 0x3f) << 8 | U8());
            }
            void Skip(int bytes) { for (; bytes > 0; bytes--) U8(); }
            string Text() { var r = new LoginReader(wire.AsSpan(at)); string s = r.WStr(); Skip(r.Position); return s; }

            List<Tab> List()   // 0x142574fd0, each record 0x1421375d0
            {
                var tabs = new List<Tab>();
                for (int n = U16(); n > 0; n--)
                {
                    var tab = new Tab { Inventory = U32() };
                    tab.Colour = U32();
                    tab.Name = Text();
                    Skip(U16());
                    tab.Position = U16();
                    byte flags = U8();
                    tab.Public = (flags & 8) != 0;
                    tab.Loaded = (U8() & 2) != 0;
                    tab.Parent = U16();
                    U8(); U8(); U8();
                    tab.Type = U8();
                    if ((flags & 0x20) != 0) tab.Key = Raw64();
                    if ((flags & 0x10) != 0) U8();
                    if ((flags & 0x40) != 0) tab.Affinities = BinaryPrimitives.ReverseEndianness(U32());   // raw
                    tabs.Add(tab);
                }
                return tabs;
            }

            while (at < wire.Length)
            {
                ushort pid = U16();
                switch (pid)
                {
                    case 0xec:   // 0x140e43660 → 0x1429364a0; the manager 0x142145c00
                    {
                        U8();
                        Assert.Equal(0, U8());
                        uint id = U32();
                        byte kind = U8(), row = U8(), width = U8(), height = U8(), flags = U8();
                        ulong? key = (flags & 8) != 0 ? Raw64() : null;
                        if ((flags & 0x10) != 0) { U32(); U32(); U32(); U32(); }
                        Assert.Equal(0u, Compact());
                        Assert.True(Inventories.TryAdd(id, new(kind, row, width, height, key)), $"inventory 0x{id:x} twice");
                        break;
                    }
                    case 0xeb:   // 0x142556d30 → 0x142bb31c0, an item 0x142936b30; the manager 0x142145b60 stops on an unknown inventory
                    {
                        U8(); U8();
                        var into = Inventories[U32()];
                        U32();
                        uint removed = U32();
                        if (removed == uint.MaxValue) into.Items.Clear();
                        else for (; removed > 0; removed--) into.Items.Remove(U32());
                        for (uint added = U32(); added > 0; added--)
                        {
                            uint id = U32();
                            byte x = U8(), y = U8();
                            Assert.True(x < into.Width && y < into.Height);
                            into.Items[id] = (x, y);
                            Skip(U16());
                        }
                        if (U8() != 0) { U32(); U32(); U32(); U32(); }
                        break;
                    }
                    case 0x28:   // 0x142556490, up to the first local player's tabs; the rest is the fixed tail of EnterArea
                        U8();
                        Compact();
                        U8();
                        Assert.Equal(1, U8());
                        Tabs = List();
                        Assert.Empty(List());
                        for (int n = U8(); n > 0; n--) { U32(); U32(); }
                        Text();
                        Skip(3);
                        Assert.Equal(1, U8());
                        Skip(12);
                        break;
                    case 0x160:   // 0x142556b20
                        U8();
                        Assert.Equal(0, U8());
                        Tabs = List();
                        break;
                    case 0xf5:   // 0x1421737a0; the handler 0x1424e588e
                    {
                        U8();
                        Assert.Equal(0, U8());
                        var tab = Tabs[U16()];
                        tab.Inventory = U32();
                        tab.Loaded = true;
                        break;
                    }
                    default:
                        if (at == 2) return false;
                        throw new InvalidDataException($"Unable to deserialise packet with pid {pid}. Last PID was {_last}");
                }
                _last = pid;
            }
            Assert.Equal(wire.Length, at);
            return true;
        }

        /// <summary>Every tab shows an inventory the client has; a sub-stash's has its record's key and its tab's kind.</summary>
        public void Check()
        {
            foreach (var tab in Tabs.Where(t => t.Type != InstanceStashPoe2.Folder))   // a folder has none
            {
                var inventory = Inventories[tab.Inventory];
                Assert.True(tab.Loaded);
                Assert.Equal(tab.Key, inventory.Key);
                Assert.Equal(InstanceStashPoe2.TabRow, inventory.Row);
                if (tab.Key is null) continue;
                var parent = Tabs[tab.Parent];
                Assert.Null(parent.Key);
                Assert.Equal(parent.Type, tab.Type);
                Assert.Equal(Inventories[parent.Inventory].Kind, inventory.Kind);
            }
            var inventories = Tabs.Where(t => t.Type != InstanceStashPoe2.Folder).Select(t => t.Inventory).ToList();
            Assert.Equal(inventories.Count, inventories.Distinct().Count());
        }
    }

    static Client Entered(InstanceSessionPoe2 session)
    {
        var client = new Client();
        foreach (byte[] message in session.Handle(AreaGenerated, 0)) client.Read(Wire.ToWire(message));
        client.Check();
        return client;
    }
}
