using System.Text.Json;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// What the PoE2 monsters hold (PORTING-POE2.md, "Monster weapons"; data/poe2/monster-weapons.json,
/// scripts/re/poe2/monster_weapons.py). On build 26744644 a monster's Inventories component (vtable
/// <c>0x1434def40</c>, builder <c>0x141d8ffb0</c>) fills its slots from the creation data alone, with the reader of the
/// player's 0x2f9 update (<c>0x141d90280</c>); the Monster component's type only preloads the art of the variety's
/// weapon columns (<c>0x141d9f780</c>). So the server names what a monster holds, and an empty component (what was sent
/// before) is a monster with bare hands: a Risen Rattler drew its bow's string without a bow.
/// <para>The slots are the ones the client's own routine gives a variety, <c>0x141da1630</c> (it runs when a replicated
/// event changes an object's variety): <see cref="Holds"/>.</para>
/// </summary>
public sealed class Poe2MonsterWeapons
{
    /// <summary>A variety's MonsterVarieties weapon columns (row size 1030).</summary>
    /// <param name="Weapon1">Weapon1_ItemVisualIdentity (+0x124): the ItemVisualIdentity HASH16 of each row.</param>
    /// <param name="Weapon2">Weapon2_ItemVisualIdentity (+0x134), likewise.</param>
    /// <param name="Back">Back_ItemVisualIdentity (+0x144).</param>
    /// <param name="Helmet">Helmet_ItemVisualIdentity (+0x174).</param>
    /// <param name="MainClass">MainHand_ItemClass (+0x154): the ItemClasses row.</param>
    /// <param name="OffClass">OffHand_ItemClass (+0x164).</param>
    /// <param name="MainWieldable">The WieldableClasses row of the main hand's class (the value of the stat
    /// main_hand_weapon_type), when it has one.</param>
    public sealed record Entry(string Id, ushort[]? Weapon1 = null, ushort[]? Weapon2 = null, ushort? Back = null,
        ushort? Helmet = null, int? MainClass = null, int? OffClass = null, int? MainWieldable = null);

    sealed record Table(int[]? ItemClassStances, Entry[]? Monsters);

    public const string DefaultPath = "data/poe2/monster-weapons.json";

    /// <summary>Monsters hold their variety's weapons (default on; env <c>Game_POE2_MONSTER_WEAPONS=0</c> sends the empty
    /// Inventories component and the Unarmed hand of before).</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_WEAPONS") != "0";

    /// <summary>The hand types of a bow and a crossbow: ItemClasses rows 13 "Bow" and 80 "Crossbow" + 1. With either in
    /// the main hand the client builds the projectile class of an action type that has two (<c>0x141e97d90</c>).</summary>
    public const byte BowType = 14, CrossbowType = 0x51;

    /// <summary>The Inventories slots of the main hand, the off hand, the helmet and the back, as <c>0x141da1630</c>
    /// passes them (<c>0</c>, <c>1</c>, <c>8</c>, <c>0xb</c>).</summary>
    public const byte MainSlot = 0, OffSlot = 1, HelmetSlot = 8, BackSlot = 0xb;

    /// <summary>The stance byte of a record without a stance: the reader (<c>0x1426d7770</c>) takes the byte as an
    /// ItemStances row and gives none for one past the table (20 rows).</summary>
    public const byte NoStance = 0xff;

    readonly Dictionary<string, Entry> _byId;
    readonly int[] _stances;

    Poe2MonsterWeapons(Dictionary<string, Entry> byId, int[] stances) => (_byId, _stances) = (byId, stances);

    public int Count => _byId.Count;

    public Entry? Find(string varietyId) => _byId.GetValueOrDefault(varietyId);

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The table, or an empty one without the file (every monster then holds nothing, as before).</summary>
    public static Poe2MonsterWeapons Load(string path = DefaultPath) =>
        File.Exists(path) ? Parse(File.ReadAllText(path)) : new(new(StringComparer.OrdinalIgnoreCase), []);

    public static Poe2MonsterWeapons Parse(string json)
    {
        var table = JsonSerializer.Deserialize<Table>(json, JsonOptions);
        var byId = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in table?.Monsters ?? []) byId[e.Id] = e;
        return new(byId, table?.ItemClassStances ?? []);
    }

    /// <summary>The varieties with what they hold attached (<see cref="Poe2Monsters.Variety.Weapons"/>;
    /// <see cref="Holds"/> at each monster's creation); unchanged while <see cref="Enabled"/> is off or the table is
    /// empty.</summary>
    public IReadOnlyDictionary<string, Poe2Monsters.Variety> Attach(IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties)
    {
        if (!Enabled || Count == 0) return varieties;
        var result = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, v) in varieties)
            result[id] = Find(id) is { } e ? v with { Weapons = e, WeaponTable = this } : v;
        return result;
    }

    /// <summary>The stance of an item of a hand type: the ItemStance (+0x5e) of ItemClasses row type − 1, none past the
    /// table (<c>0x1425c0ac0</c> in <c>0x141d912c0</c>; the helmet's and the back's type 0x77 is past its 118 rows).</summary>
    public byte StanceOf(byte type) =>
        type >= 1 && type - 1 < _stances.Length && _stances[type - 1] is >= 0 and < NoStance ? (byte)_stances[type - 1] : NoStance;

    /// <summary>
    /// What a monster of the variety holds, as <c>0x141da1630</c> equips it:
    /// <list type="bullet">
    /// <item>the main hand's type is MainHand_ItemClass + 1 (<c>0x1425c0b80</c>), without a class the Actor type's
    /// <c>main_hand_unarmed_type</c> (<c>+0xa0</c>: 0x25 Unarmed unless the .ot sets it, <c>0x141e4bb47</c>; an .ot's own
    /// value is not read here); the off hand's likewise from OffHand_ItemClass, without one 0x77 (<c>+0xa4</c>);</item>
    /// <item>a bow (type 0xe) with both a Weapon1 and a Weapon2: slot 0 is {0xe, art (+0x18) the Weapon1 (its arrow), no
    /// stance, +0x68 the Weapon2 (the bow)} and slot 1 {the off hand's type, art the Weapon2, no stance}
    /// (<c>0x141da1917</c>, <c>0x141da1a5b</c>); a bow without both holds nothing in its hands;</item>
    /// <item>otherwise a Weapon1 goes to slot 0 with the main hand's type and a Weapon2 to slot 1 with the off hand's,
    /// each with its class's stance and nothing at +0x68 (<c>0x141d912c0</c>, its general branch <c>0x141d917ae</c>);</item>
    /// <item>the Back goes to slot 0xb and the Helmet to slot 8, both with type 0x77.</item>
    /// </list>
    /// Of several Weapon1 or Weapon2 rows the client takes one by <c>rand() % n</c> on its own generator
    /// (<c>0x14102ec20</c>), which no message seeds: here <paramref name="pick1"/> and <paramref name="pick2"/> choose
    /// (the caller's, any value).
    /// <para>1.0 (<c>0x1421f6cc0</c>, <c>0x1421e4660</c>) has no layout of its own for a bow or a crossbow: the third rule
    /// holds for every class, and the no-weapon type is 0x7d. Its table fits: most archers have the bow in Weapon1 and
    /// the arrow (off-hand class 120 VisualBowArrow) in Weapon2, crossbowmen are class 80 with 121 VisualCrossbowBolt.</para>
    /// Before 1.0, null when the variety would need the crossbow layout of <c>0x141d912c0</c> (type 0x51
    /// in a hand, or a bow in the off hand), which is not ported; no served variety has one.
    /// </summary>
    public MonsterHeld? Holds(Entry e, int pick1, int pick2)
    {
        byte main = e.MainClass is int m ? (byte)(m + 1) : InstanceSkillsPoe2.UnarmedType;
        byte off = e.OffClass is int o ? (byte)(o + 1) : InstanceSkillsPoe2.NoWeaponType;
        if (!Poe2Build.Is100 && (main == CrossbowType || off is BowType or CrossbowType)) return null;
        ushort? first = e.Weapon1 is { Length: > 0 } w1 ? w1[(int)((uint)pick1 % (uint)w1.Length)] : null;
        ushort? second = e.Weapon2 is { Length: > 0 } w2 ? w2[(int)((uint)pick2 % (uint)w2.Length)] : null;
        var items = new List<HeldItem>();
        if (main == BowType && !Poe2Build.Is100)
        {
            if (first is ushort arrow && second is ushort bow)
            {
                items.Add(new(MainSlot, BowType, arrow, NoStance, bow));
                items.Add(new(OffSlot, off, bow, NoStance, 0));
            }
        }
        else
        {
            if (first is ushort held) items.Add(new(MainSlot, main, held, StanceOf(main), 0));
            if (second is ushort other) items.Add(new(OffSlot, off, other, StanceOf(off), 0));
        }
        if (e.Back is ushort back) items.Add(new(BackSlot, InstanceSkillsPoe2.NoWeaponType, back, StanceOf(InstanceSkillsPoe2.NoWeaponType), 0));
        if (e.Helmet is ushort helmet) items.Add(new(HelmetSlot, InstanceSkillsPoe2.NoWeaponType, helmet, StanceOf(InstanceSkillsPoe2.NoWeaponType), 0));
        return new MonsterHeld(items, e.MainWieldable);
    }
}

/// <summary>One Inventories slot of a monster: the record the client keeps for it (0x80 bytes, built by
/// <c>0x141d88a00</c>).</summary>
/// <param name="Slot">The slot (0 main hand, 1 off hand, 8 helmet, 0xb back).</param>
/// <param name="Type">The record's type (+0): the hand type, ItemClasses row + 1, or 0x77.</param>
/// <param name="Art">The ItemVisualIdentity HASH16 at +0x18: the art the slot draws.</param>
/// <param name="Stance">The ItemStances row at +8, <see cref="Poe2MonsterWeapons.NoStance"/> for none.</param>
/// <param name="Base">The ItemVisualIdentity HASH16 at +0x68 (a bow's main hand names the bow there), 0 for none.</param>
public readonly record struct HeldItem(byte Slot, byte Type, ushort Art, byte Stance, ushort Base);

/// <summary>What one monster holds: its Inventories slots, and the WieldableClasses row of its main hand's class.</summary>
public sealed record MonsterHeld(IReadOnlyList<HeldItem> Items, int? MainWieldable = null)
{
    /// <summary>
    /// The Actor's hand types, sent in S→C 0x324 after the object: the type of the record in slot 0 and in slot 1, and
    /// for an empty slot the Actor's unarmed type (0x25 / 0x77). That is what the Actor's Inventories listener
    /// (<c>0x141e695f0</c> → <c>0x141e61af0</c>: defaults at <c>0x141e61bd0</c>, the records' types at
    /// <c>0x141e61f9e</c> / <c>0x141e61fa6</c>) derives from the slots; for an object of the server it returns before
    /// that (<c>0x141e61b1e</c>), so the server sends them.
    /// </summary>
    public byte MainType => TypeIn(Poe2MonsterWeapons.MainSlot) ?? InstanceSkillsPoe2.UnarmedType;
    public byte OffType => TypeIn(Poe2MonsterWeapons.OffSlot) ?? InstanceSkillsPoe2.NoWeaponType;

    byte? TypeIn(byte slot)
    {
        foreach (var i in Items) if (i.Slot == slot) return i.Type;
        return null;
    }

    /// <summary>Whether the main hand is a bow: the client then builds the projectile class for the monster's default
    /// attack (ActionTypes Melee has two classes, <c>0x1413d40d0</c> and <c>0x1413d4230</c>; the action factory
    /// <c>0x141e97d90</c> takes the second when the Actor's main hand type is 0xe or 0x51).</summary>
    public bool Bow => MainType == Poe2MonsterWeapons.BowType;

    /// <summary>Whether the main hand is a bow or a crossbow, the two types the action factory builds that projectile class
    /// for: the monster's default attack is a shot.</summary>
    public bool Shoots => MainType is Poe2MonsterWeapons.BowType or Poe2MonsterWeapons.CrossbowType;

    /// <summary>
    /// The stat main_hand_weapon_type (key 3) of a monster with a bow: the WieldableClasses row of the bow's class, 6.
    /// It is the input of the client's calculator of skill_projectiles_are_arrows (<c>0x14230aaf0</c>, registered at
    /// <c>0x1400ad9f0</c> for stat 0x5743: 1 when the owner's key 3 is 6 and the skill has skill_can_fire_arrows), on
    /// which skill_fires_projectiles and the volley's count rest (empty at <c>0x141b19c93</c> without one). The client
    /// takes a skill's stats from its record (<see cref="Poe2SkillRecordStats"/>), so the bow attack's record carries
    /// those results itself (<see cref="Poe2MonsterSkills.Skill.ArrowRecordStats"/>); this is the owner's value they
    /// follow from, which a lookup that misses the record finds on the owner (<c>0x1426bf120</c>). Whether the real
    /// server sends it for a monster is not known (no capture of one), nor its value for the other classes, so only a
    /// bow's is sent. Null: none.
    /// </summary>
    public (uint Key, int Value)? WeaponTypeStat =>
        Bow && MainWieldable is int row ? (Poe2StartingSkills.MainHandWeaponType, row) : null;

    /// <summary>
    /// The Inventories component's data, in the creation blob as in the 0x2f9 update (reader <c>0x141d90280</c>): u8 n,
    /// then per slot u8 slot and the record as <c>0x1426d6940</c> reads it (u8 type; skin u16 ItemVisualIdentity HASH16,
    /// u32, u8 → +0x18; effect u16, u32, u8 → +0x40; u8 ItemStances row → +8; u16 ItemVisualIdentity HASH16 → +0x68;
    /// u8 → +0x78, +0x79, +0x7a), then u8 m skill ids (none).
    /// </summary>
    public void Write(BlobWriter w)
    {
        w.U8(checked((byte)Items.Count));
        foreach (var i in Items)
            w.U8(i.Slot).U8(i.Type)
                .U16(i.Art).U32(0).U8(0)
                .U16(0).U32(0).U8(0)
                .U8(i.Stance).U16(i.Base).U8(0).U8(0).U8(0);
        w.U8(0);
    }
}
