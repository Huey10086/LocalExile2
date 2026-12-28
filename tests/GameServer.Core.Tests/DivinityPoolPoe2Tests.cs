using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Divinity pool as its maximum moves with the weapon set, by the rule of energy shield and ward (InstanceSessionPoe2.MovedPool).</summary>
public class DivinityPoolPoe2Tests
{
    const byte WarriorRow = 6;
    const ushort Root = 47175, A = 100, B = 101;

    static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>
    {
        [Root] = new(Root, [A]),
        [A] = new(A, [Root, B]),
        [B] = new(B, [A]),
    }, new Dictionary<ushort, IReadOnlyList<int>> { [Root] = [WarriorRow] });

    static byte[] Swap(byte set) => new LoginWriter().U16(InstanceEquipmentPoe2.SwapWeaponSetId).U8(0).U8(set).ToArray();

    // Node B, for weapon set I alone, has 100 of the maximum; `always` is there with both sets.
    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    public void Swapping_the_weapon_sets_fills_no_Divinity(int always)
    {
        var nodes = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
        {
            [A] = new(A, "a", "A", [("convert_100%_energy_shield_to_divinity", 0x7003, 1), ("base_maximum_energy_shield", 0x7001, always)]),
            [B] = new(B, "b", "B", [("base_maximum_energy_shield", 0x7001, 100)]),
        });
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: WarriorRow),
            passives: [A, B, Poe2Passives.EncodeWeaponSet(B, 1)], passiveNodes: nodes);
        s.SetUpPassiveRules(Tree, true);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Handle(Swap(1), 0);
        int least = s.MaximumDivinity;
        s.Handle(Swap(0), 0);
        int most = s.MaximumDivinity;
        Assert.True(most >= least + 100, $"{least} to {most}");

        WornStats.Set(s, "_playerDivinity", 20);
        for (int k = 0; k < 3; k++)
        {
            s.Handle(Swap(1), 0);
            Assert.True(s.PlayerDivinity <= Math.Min(20, least), $"{s.PlayerDivinity} of {least}");
            s.Handle(Swap(0), 0);
            Assert.Equal((20, most), (s.PlayerDivinity, s.MaximumDivinity));
        }
        // A full pool stays full, there and back.
        WornStats.Set(s, "_playerDivinity", most);
        s.Handle(Swap(1), 0);
        Assert.Equal(least, s.PlayerDivinity);
        s.Handle(Swap(0), 0);
        Assert.Equal(most, s.PlayerDivinity);
    }
}
