using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The quest flags of an area instance, and the waypoints a boss's death opens (recorded on the official server, 28 Dec, 1.0.1).</summary>
public class InstanceFlagsPoe2Tests
{
    static readonly IReadOnlySet<string> Bound = Poe2InstanceFlags.Of(Poe2ClientTables.Empty);

    [Fact]
    public void The_flags_of_an_instance_stay_there_and_are_back_with_it()
    {
        var kept = new Poe2InstanceFlags();
        string[] saved = ["Visited-G1_4", "TreeOfSoulsRunesTakenFromRenly"];
        Assert.Equal([.. saved, .. Poe2InstanceFlags.Owner], kept.Enter("tree", "Una", false, saved, Bound));
        string[] after = [.. saved, .. Poe2InstanceFlags.Owner, "UnaSummonAllySummoned", "DefeatedBoss", "AchievementCheckWaypoints"];
        kept.Note("tree", "Una", after, Bound);

        // The town: none of them, nor the owner's.
        Assert.Equal(saved, kept.Enter("town", "Una", true, after, Bound));
        // Back in the same instance, whatever was saved: hers, without the two that never come back.
        Assert.Equal([.. saved, .. Poe2InstanceFlags.Owner, "UnaSummonAllySummoned"], kept.Enter("tree", "Una", false, saved, Bound));
        // A new instance of the area begins without, and a guest is no owner.
        Assert.Equal([.. saved, .. Poe2InstanceFlags.Owner], kept.Enter("tree 2", "Una", false, after, Bound));
        Assert.Equal(["Visited-G1_4"], kept.Enter("tree", "Finn", false, ["Visited-G1_4"], Bound));
    }

    static InstanceSessionPoe2 Session(string area, params string[] flags)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), walkSpeed: 10, area: Poe2Areas.ById(area), questFlags: flags,
            quests: new Poe2Quests([.. flags, "DefeatedBoss", "AchievementCheckWaypoints", "ExecutionerSlain", "BitterGuyDestroyed"],
                [.. new[] { "G1_7", "G1_11", "G1_14" }.Select(a => new Poe2Quests.WaypointArea(a, Poe2Areas.ById(a)!.Hash, 1, false))])) { PortalInstance = 7 };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    [Theory]
    [InlineData("BitterGuyDestroyed", "G1_11")]
    [InlineData("ExecutionerSlain", "G1_14")]
    public void An_acts_boss_opens_the_waypoint_behind_him(string kill, string area)
    {
        var s = Session("G1_7");
        var of = typeof(InstanceSessionPoe2).GetMethod("WaypointsOfKill", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Equal(2, ((IEnumerable<byte[]>)of.Invoke(s, [new[] { kill }])!).Count());   // the waypoints, the flag
        Assert.Contains(area, s.Waypoints);
        Assert.Contains(Poe2InstanceFlags.NearWaypoint, s.QuestFlags);
        Assert.Empty((IEnumerable<byte[]>)of.Invoke(s, [new[] { kill }])!);
    }

    [Fact]
    public void A_death_takes_Delwyns_hunt_back()
    {
        var s = Session("G1_11", "TormentNPCSeen", "DelwynHuntBegins", "HuntedMonsterDefeated", "DelwynHuntedMonsterDefeatedTemp", "TormentNPCChaseSucceeded", "MetDelwyn");
        typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s, 0);
        s.Handle(Convert.FromHexString("006C0000"), 1);
        Assert.Contains("MetDelwyn", s.QuestFlags);
        Assert.Empty(s.QuestFlags.Intersect(Poe2InstanceFlags.LostByDeath));
    }
}
