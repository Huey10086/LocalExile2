using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The skill of a class's first weapon on the skill bar, with the extracted item and gem tables: the client binds
/// nothing itself, so without the server's slot the left mouse button does nothing.</summary>
[Collection("Private campaign")]
public sealed class WeaponSkillBarPoe2Tests
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    const uint Main = 1, MainHand = 3;

    static string Stage(string path) => LocalStage.Of(path);

    sealed class Character(byte classRow)
    {
        readonly IReadOnlyDictionary<string, Poe2Items.ItemType> _items = Poe2Items.Load(Stage(Poe2Items.DefaultPath));
        readonly Poe2Gems _gems = Poe2Gems.Load(Stage(Poe2Gems.DefaultPath));
        public List<SavedItem> Items = [];
        public List<int> Bar = [];

        public Poe2Items.ItemType WeaponOf(int row) => Poe2Items.StartingWeapon(_items, row)!;

        public InstanceSessionPoe2 Enter(out Dictionary<uint, ulong> masks)
        {
            var player = new PlayerObjectPoe2(200, 200, 100, ClassRow: classRow, Skills: Poe2StartingSkills.For(Poe2Classes.Rows.First(r => r.Index == classRow), null));
            var s = new InstanceSessionPoe2(player, itemTypes: _items, gemTable: _gems, items: [.. Items], onItems: i => Items = [.. i],
                skillSlots: [.. Bar], onSkillSlots: b => Bar = [.. b]);
            masks = Masks(s.Handle(Convert.FromHexString("009A000000000000000000"), 0));
            return s;
        }
    }

    // The slot masks of the skill lists among the messages.
    static Dictionary<uint, ulong> Masks(IEnumerable<byte[]> messages)
    {
        var masks = new Dictionary<uint, ulong>();
        foreach (var m in messages.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceProtocolPoe2.SkillListId))
            for (int i = 0; i < m[4]; i++)
            {
                var entry = m.AsSpan(5 + i * 64, 64);
                ulong mask = 0;
                for (int b = 0; b < InstanceProtocolPoe2.SkillBarSlotBytes; b++) mask |= (ulong)entry[5 + b] << 8 * b;
                masks[BinaryPrimitives.ReadUInt32BigEndian(entry)] = mask;
            }
        return masks;
    }

    static IReadOnlyList<byte[]> Take(InstanceSessionPoe2 s, uint inventory, uint item) => s.Handle(Convert.FromHexString($"002A00{inventory:X8}{item:X8}000000"), 1);
    static IReadOnlyList<byte[]> Put(InstanceSessionPoe2 s, uint inventory, uint x = 0) => s.Handle(Convert.FromHexString($"002C00{inventory:X8}{x:X8}{0:X8}000000"), 1);
    static uint InBag(InstanceSessionPoe2 s, Poe2Items.ItemType type) => s.MainInventory.Single(e => e.Item.TypeHash == type.Hash).Id;
    static uint SkillOf(Poe2Items.ItemType weapon) => weapon.Attack is not null ? Poe2StartingSkills.WeaponAttackId : Poe2StartingSkills.WeaponGrantedSkillId;

    // Where the hands' skill is without the player choosing it: the left button; on client 1.0.1 the first bar's keys, the right
    // button and the gamepad's RT and X, of which a saved bar of the keyboard gets the gamepad's (DefaultSkillBar).
    const ulong Pad = 1ul << 14 | 1ul << 17;
    static readonly ulong OnPad = Poe2Build.Is101 ? Pad : 0, HandKeys = Poe2Build.Is101 ? 1ul << 2 | Pad : 1;

    // A saved bar: the keyboard's entries, and on 1.0.1 the gamepad's with the hands' skill, the pad's own actions and the interact button.
    static int[] Bar(uint hands, params uint[] keyboard) => [.. keyboard.Select(k => (int)k), .. !Poe2Build.Is101 ? [] : new[]
        { (int)(14u << 24 | hands), (int)(17u << 24 | hands), 0x13fd0004, 0x15fd0002, 0x16fd0005, 0x17fd0003, 0x18fd0006, 0x3f000007 }];

    // The bar of a character that had none.
    static int[] FirstBar(uint hands) => Poe2Build.Is101 ? Bar(hands, 0xff0000u | InstanceSessionPoe2.MoveActionId, 2u << 24 | hands) : [(int)hands];

    public static TheoryData<byte> Classes => [.. Enumerable.Range(0, 12).Select(i => (byte)i)];

    [LocalWorldTheory]
    [MemberData(nameof(Classes))]
    public void The_first_weapon_puts_its_skill_on_the_left_button(byte classRow)
    {
        var c = new Character(classRow);
        var weapon = c.WeaponOf(classRow);
        c.Items = [new(Main, 0, 0, weapon.Hash, 1)];
        uint skill = SkillOf(weapon);
        var s = c.Enter(out var masks);
        Assert.Equal(HandKeys, masks[Poe2StartingSkills.PunchId]);   // bare hands: Punch

        Take(s, Main, InBag(s, weapon));
        masks = Masks(Put(s, MainHand));
        Assert.Equal(HandKeys, masks[skill]);
        Assert.Equal(0ul, masks[Poe2StartingSkills.PunchId]);
        Assert.Equal(FirstBar(skill), c.Bar);

        // After a relog, taken off and put on again.
        s = c.Enter(out masks);
        Assert.Equal(HandKeys, masks[skill]);
        masks = Masks(Take(s, MainHand, Assert.Single(s.Weapon1).Id));
        Assert.Equal(HandKeys, masks[Poe2StartingSkills.PunchId]);
        Assert.Equal(0ul, masks[skill]);
        Assert.Equal(FirstBar(Poe2StartingSkills.PunchId), c.Bar);
        Assert.Equal(HandKeys, Masks(Put(s, MainHand))[skill]);
        Assert.Equal(FirstBar(skill), c.Bar);

        // An armed character whose bar was saved empty, as every one before.
        c.Bar = [];
        c.Enter(out masks);
        Assert.Equal(HandKeys, masks[skill]);
    }

    [LocalWorldTheory]
    [InlineData(6, 1)]   // a mace for a wand and back
    [InlineData(1, 6)]
    [InlineData(6, 2)]   // two weapons with an attack of their own: the same skill id
    public void Another_weapon_takes_the_slot_the_player_chose(byte first, byte second)
    {
        var c = new Character(first);
        var (a, b) = (c.WeaponOf(first), c.WeaponOf(second));
        c.Items = [new(MainHand, 0, 0, a.Hash, 1), new(Main, 4, 0, b.Hash, 1)];
        c.Bar = [(int)(7u << 24 | SkillOf(a))];
        var s = c.Enter(out var masks);
        Assert.Equal(1ul << 7 | OnPad, masks[SkillOf(a)]);

        Take(s, Main, InBag(s, b));
        Assert.Equal(1ul << 7 | OnPad, Masks(Put(s, MainHand))[SkillOf(b)]);
        Assert.Equal(1ul << 7 | OnPad, Masks(Put(s, MainHand))[SkillOf(a)]);   // and back
        // The same skill on the same keys is not saved again.
        Assert.Equal(SkillOf(a) == SkillOf(b) ? [(int)(7u << 24 | SkillOf(a))] : Bar(SkillOf(a), 7u << 24 | SkillOf(a)), c.Bar);
    }

    [LocalWorldTheory]
    [MemberData(nameof(Classes))]
    public void Bare_hands_with_a_lost_weapons_skill_on_the_left_button_get_punch(byte classRow)
    {
        // A save from before Punch had the button: the weapon in the bag, its skill still on slots 0 and 7.
        var c = new Character(classRow);
        var weapon = c.WeaponOf(classRow);
        int skill = (int)SkillOf(weapon);
        c.Items = [new(Main, 0, 0, weapon.Hash, 1)];
        c.Bar = [skill, 7 << 24 | skill];
        var s = c.Enter(out var masks);
        Assert.Equal(1ul | OnPad, masks[Poe2StartingSkills.PunchId]);

        Take(s, Main, InBag(s, weapon));
        Assert.Equal(1ul | 1ul << 7 | OnPad, Masks(Put(s, MainHand))[(uint)skill]);   // both keys again
        Assert.Equal(Bar((uint)skill, (uint)skill, 7u << 24 | (uint)skill), c.Bar);
    }

    [LocalWorldTheory]
    [InlineData(6)]
    public void A_left_button_in_use_is_left_alone(byte classRow)
    {
        var c = new Character(classRow);
        var weapon = c.WeaponOf(classRow);
        c.Items = [new(Main, 0, 0, weapon.Hash, 1)];
        c.Bar = [(int)Poe2StartingSkills.DodgeRollId];
        var s = c.Enter(out _);
        Take(s, Main, InBag(s, weapon));
        Put(s, MainHand);
        Assert.Equal(Bar(SkillOf(weapon), Poe2StartingSkills.DodgeRollId), c.Bar);
        Take(s, MainHand, Assert.Single(s.Weapon1).Id);
        Assert.Equal(Bar(Poe2StartingSkills.PunchId, Poe2StartingSkills.DodgeRollId), c.Bar);
    }
}
