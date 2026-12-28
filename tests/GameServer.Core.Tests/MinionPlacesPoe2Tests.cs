using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Where the player's minions appear and stand: outside the bodies of the player and of each other, by the client's rule
/// (Poe2Bodies.Blocks). Nearer they are drawn inside the character (lab, 2026-12-25: the Skeletal Arsonist).</summary>
public class MinionPlacesPoe2Tests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static InstanceSessionPoe2 World(string effect, params string[] others)
    {
        var s = Fight(effect, 1, [], CharacterClass.Witch, [], others);
        s.BonusSpirit = 2000;
        return s;
    }

    static object Of(object from, string field) => from.GetType().GetField(field, Any)!.GetValue(from)!;

    static List<((int X, int Y) Cell, int Size)> Minions(InstanceSessionPoe2 s, double t) =>
        [.. ((IList)Of(s, "_minions")).Cast<object>().Select(m =>
            (((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [m, t])!,
             ((Poe2Monster)Of(m, "Monster")).Variety!.Body.Size))];

    static (int X, int Y) Player(InstanceSessionPoe2 s, double t)
    {
        object walk = typeof(InstanceSessionPoe2).GetProperty("Walk", Any)!.GetValue(s)!;
        return ((int, int))walk.GetType().GetMethod("Cell", [typeof(double)])!.Invoke(walk, [t])!;
    }

    [Theory]
    [InlineData("SummonSkeletalArsonistsPlayer")]
    [InlineData("SummonSkeletalBrutesPlayer")]
    [InlineData("SummonSkeletalSnipersPlayer")]
    public void A_minion_appears_beside_the_player_not_inside(string effect)
    {
        var s = World(effect);
        Run(s, 0.1, 1);
        var minion = Assert.Single(Minions(s, 1));
        var player = Player(s, 1);
        Assert.False(Poe2Bodies.Blocks(minion.Cell, minion.Size, new(player.X, player.Y, Poe2ClientReach.Player.Size)));
        double far = Math.Sqrt(Math.Pow(minion.Cell.X - player.X, 2) + Math.Pow(minion.Cell.Y - player.Y, 2));
        Assert.InRange(far, 0, minion.Size + Poe2ClientReach.Player.Size + 2);
    }

    [Fact]
    public void Minions_that_come_together_do_not_overlap()
    {
        var s = World("SummonSkeletalWarriorsPlayer", "SummonSkeletalArsonistsPlayer", "SummonSkeletalSnipersPlayer", "SummonSkeletalFrostMagesPlayer");
        Run(s, 0.1, 1);
        var minions = Minions(s, 1);
        Assert.True(minions.Count >= 5, $"{minions.Count} minions");
        for (int a = 0; a < minions.Count; a++)
            for (int b = a + 1; b < minions.Count; b++)
                Assert.False(Poe2Bodies.Blocks(minions[a].Cell, minions[a].Size, new(minions[b].Cell.X, minions[b].Cell.Y, minions[b].Size)), $"{minions[a]} in {minions[b]}");
    }

    // It comes back to the player from afar and stops outside his body.
    [Theory]
    [InlineData("SummonSkeletalWarriorsPlayer")]
    [InlineData("SummonSkeletalArsonistsPlayer")]
    public void A_minion_that_follows_stops_beside_the_player(string effect)
    {
        var s = World(effect);
        Run(s, 0.1, 1);
        var first = ((IList)Of(s, "_minions"))[0]!;
        var player = Player(s, 1);
        ((MonsterWalk)Of(first, "Walk")).Place((player.X + 60, player.Y), 1);
        Run(s, 1, 12);
        var minion = Minions(s, 12)[0];
        double far = Math.Sqrt(Math.Pow(minion.Cell.X - player.X, 2) + Math.Pow(minion.Cell.Y - player.Y, 2));
        Assert.InRange(far, minion.Size + Poe2ClientReach.Player.Size, 40);
    }
}
