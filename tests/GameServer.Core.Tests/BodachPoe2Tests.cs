using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class BodachPoe2Tests : SharedState
{
    private static bool Ready => Poe2Build.Is101 && PresetWorldPoe2.Ready && ItemWorldPoe2.Ready;

    private static InstanceSessionPoe2 Wear(int action, params (int, int)[] at)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var u = ItemWorldPoe2.Uniques.ByName("Vestige of Darkness")!;
        var mods = u.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]));
        var item = ItemWorldPoe2.Item(ItemWorldPoe2.Types[u.Base], mods, unique: true, word: u.Word)
            with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.HelmRow), ItemLevel = 90 };
        var s = ItemWorldPoe2.World([item], CharacterClass.Witch, ItemWorldPoe2.Dummies(null, at));
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always((action + 0.5) / 6));
        return s;
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 10)]
    [InlineData(2, 10)]
    [InlineData(3, 20)]
    [InlineData(4, 15)]
    [InlineData(5, 25)]
    public void The_six_manifestations_hit_once_inside_their_shape(int action, int basis)
    {
        if (!Ready) return;
        var s = Wear(action, (214, 200), (200, 330));
        int life = s.MonsterLife(0);
        Run(s, 0.1, 2);
        Assert.Equal(life, s.MonsterLife(0));
        Run(s, 2, 5);
        var damage = Poe2MonsterSkills.SpellHit(new(basis, 0.06, 0.8, 1.2), 0, 100, scale: 1);
        Assert.InRange(life - s.MonsterLife(0), damage.Min, damage.Max);
        Assert.Equal(life, s.MonsterLife(1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_wall_or_removing_the_helm_during_expansion_prevents_the_hit(bool wall)
    {
        if (!Ready) return;
        var s = Wear(3, (214, 200));
        int life = s.MonsterLife(0);
        Run(s, 0.1, 3.6);
        Assert.Equal(life, s.MonsterLife(0));
        if (wall)
            s.ShotGrid = ([.. Enumerable.Range(0, 460 * 460).Select(k => (byte)(k % 460 == 210 ? 0 : 255))], 460, 460);
        else ItemWorldPoe2.TakeOff(s, Poe2Equipment.HelmRow, 3.61);
        Run(s, 3.62, 9);
        Assert.Equal(life, s.MonsterLife(0));
    }

    [Fact]
    public void Nearby_enemy_power_accelerates_a_manifestation()
    {
        if (!Ready) return;
        var few = Wear(0, (214, 200));
        var many = Wear(0, [.. Enumerable.Range(0, 15).Select(y => (214, 200 + y))]);
        Run(few, 0.1, 2.25);
        Run(many, 0.1, 2.25);
        Assert.True(many.MonsterLife(0) < few.MonsterLife(0));
    }
}
