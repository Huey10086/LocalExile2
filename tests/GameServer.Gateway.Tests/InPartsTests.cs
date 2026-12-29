namespace GameServer.Gateway.Tests;

public class InPartsTests
{
    [Fact]
    public void The_parts_of_every_divided_test_are_the_whole_list() => InPartsAttribute.Check(typeof(InPartsTests).Assembly);

    [Fact]
    public void The_last_part_gets_the_sums_of_all()
    {
        string name = $"{nameof(InPartsTests)}-{Guid.NewGuid():N}";
        Assert.Null(InPartsAttribute.Together(name, 2, 3, 1, 10));
        Assert.Null(InPartsAttribute.Together(name, 0, 3, 2, 20.5));
        Assert.Equal([7, 60.5], InPartsAttribute.Together(name, 1, 3, 4, 30)!);
    }
}
