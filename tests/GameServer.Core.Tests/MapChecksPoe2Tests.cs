using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The explored map belongs to one character and one instance (<see cref="Poe2MapChecks"/>). The client keeps one
/// file per area, holding the number of the last visit, and takes it back when the next visit has the same number.</summary>
public sealed class MapChecksPoe2Tests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("map-checks").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    static Poe2Areas.Area Area(int act, bool town = false) => new($"T{act}{(town ? "_town" : "")}", (ushort)act, 1, [], town, act);

    public static TheoryData<int> Acts => [1, 2, 3, 4, 5, 6, 10];

    [Theory]
    [MemberData(nameof(Acts))]
    public void A_new_instance_or_another_character_starts_unexplored_and_a_rejoin_does_not(int act)
    {
        var checks = new Poe2MapChecks();
        uint file = 0;   // saved before the numbers existed
        bool Explored(string who, ulong instance, long created)
        {
            uint sent = checks.For(Area(act), who, instance, created);
            Assert.Contains(sent, Poe2MapChecks.Pool(act));
            bool kept = sent == file;
            file = sent;
            return kept;
        }
        Assert.False(Explored("a", 1, 100));
        Assert.True(Explored("a", 1, 100));
        Assert.False(Explored("b", 1, 100));
        Assert.False(Explored("a", 1, 200));   // Auth restarted: the id again, another instance
        // More instances than any act has numbers: never the previous visit's.
        for (ulong i = 2; i < 700; i++)
        {
            Assert.False(Explored("a", i, 300));
            Assert.True(Explored("a", i, 300));
        }
    }

    [Fact]
    public void Returning_to_an_instance_after_its_number_went_to_another_starts_unexplored()
    {
        var checks = new Poe2MapChecks();
        uint last = 0;
        checks.For(Area(4), "a", 1, 1);
        for (ulong i = 2; i <= 4; i++) last = checks.For(Area(4), "a", i, 1);
        Assert.NotEqual(last, checks.For(Area(4), "a", 1, 1));
    }

    [Fact]
    public void A_town_stays_explored_for_its_character_only()
    {
        var checks = new Poe2MapChecks();
        uint mine = checks.For(Area(1, town: true), "a", 1, 1);
        Assert.Equal(mine, checks.For(Area(1, town: true), "a", 9, 2));
        Assert.NotEqual(mine, checks.For(Area(1, town: true), "b", 9, 2));
    }

    [Fact]
    public void The_numbers_survive_a_restart_and_a_damaged_file()
    {
        string path = Path.Combine(_folder, "data", "numbers.json");
        uint first = new Poe2MapChecks(path).For(Area(1), "a", 1, 1);
        Assert.Equal(first, new Poe2MapChecks(path).For(Area(1), "a", 1, 1));
        Assert.NotEqual(first, new Poe2MapChecks(path).For(Area(1), "a", 1, 2));
        File.WriteAllText(path, "{");
        var logged = new List<string>();
        Assert.NotEqual(0u, new Poe2MapChecks(path, logged.Add).For(Area(1), "a", 1, 3));
        Assert.Single(logged);
    }

    [Fact]
    public void An_act_without_a_world_map_keeps_0() => Assert.Equal(0u, new Poe2MapChecks().For(Area(7), "a", 1, 1));
}
