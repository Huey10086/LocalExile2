using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Storage;

namespace GameServer.Core.Tests;

/// <summary>Live reports of 2026-11-29: chests gave far too much loot, the Grelwood's waypoint was never activated, and
/// lit checkpoints were lost between sessions.</summary>
public class LiveFixesPoe2Tests
{
    static ChestObjectPoe2 Chest(bool breakable = false, byte rarity = 0) =>
        new("Metadata/Chests/X", 0, 0, ["Positioned", "Chest"]) { Breakable = breakable, Rarity = rarity, Drops = 10 };

    [Fact]
    public void Chests_drop_a_few_items_and_breakables_mostly_nothing()
    {
        var random = new Random(7);
        var normal = Enumerable.Range(0, 2000).Select(_ => InstanceSessionPoe2.ChestItemCount(Chest(), random)).ToList();
        var magic = Enumerable.Range(0, 2000).Select(_ => InstanceSessionPoe2.ChestItemCount(Chest(rarity: 1), random)).ToList();
        var rare = Enumerable.Range(0, 2000).Select(_ => InstanceSessionPoe2.ChestItemCount(Chest(rarity: 2), random)).ToList();
        var urns = Enumerable.Range(0, 2000).Select(_ => InstanceSessionPoe2.ChestItemCount(Chest(breakable: true), random)).ToList();

        Assert.All(normal, n => Assert.InRange(n, 1, 2));
        Assert.All(magic, n => Assert.InRange(n, 2, 3));
        Assert.All(rare, n => Assert.InRange(n, 2, 4));
        Assert.All(urns, n => Assert.InRange(n, 0, 1));
        Assert.InRange(urns.Average(), 0.06, 0.14);   // about 10 %, whatever Chests.dat's count says
    }

    [Theory]
    [InlineData("Metadata/MiscellaneousObjects/Waypoint", true)]
    [InlineData("Metadata/MiscellaneousObjects/Waypoint_LongActivationRadius", true)]
    [InlineData("Metadata/Terrain/Gallows/Act4/4_town/Objects/WaypointBoat", true)]
    [InlineData("Metadata/MiscellaneousObjects/WaypointMarker", false)]
    [InlineData("Metadata/MiscellaneousObjects/Checkpoint", false)]
    public void Waypoint_variants_are_waypoints(string type, bool waypoint) =>
        Assert.Equal(waypoint, new ServerObjectPoe2(type, 0, 0, ["Positioned"]).IsWaypoint);

    /// <summary>What older builds saved of the lit checkpoints lights nothing, and a save of something else leaves it in the
    /// file as it was.</summary>
    [Fact]
    public void Checkpoints_an_older_build_saved_stay_in_the_save()
    {
        string folder = Directory.CreateTempSubdirectory("poe2checkpoints").FullName;
        try
        {
            string file = Path.Combine(folder, "accounts.json");
            var store = new JsonAccountStore(file);
            var accounts = new AccountService(store);
            accounts.CreateCharacter(accounts.Register("checkpointer", "hunter2").Value!.Id, "Lighter", CharacterClass.Witch);
            store.UpdateCharacter(store.FindCharacter("Lighter")! with
            {
                Poe2Checkpoints = [new(16240, [-1]), new(39029, [0, 3], 2), new(53098, [1, 0], 2, 3157105881)],
            });
            string Saved() => System.Text.Json.JsonSerializer.Serialize(
                new AccountService(new JsonAccountStore(file)).FindCharacter("Lighter")!.Poe2Checkpoints);
            string before = Saved();

            new AccountService(new JsonAccountStore(file)).SetLastArea("Lighter", new SavedAreaPoe2(39029, 2));

            Assert.Equal(before, Saved());
            Assert.Contains("3157105881", before);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
