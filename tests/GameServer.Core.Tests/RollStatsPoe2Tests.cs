using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The player's own stats on the dodge roll's length and speed (PORTING-POE2.md, "The player's own roll
/// stats").</summary>
public sealed class RollStatsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    static InstanceSessionPoe2 World(int monsters = 0, int permyriad = 0, params (string Stat, int Value)[] stats)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100,
            Stats: permyriad == 0 ? null : [(Poe2CharacterStats.MovementVelocityPermyriad, permyriad)],
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [.. Enumerable.Range(0, monsters).Select(i => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(200, 194 + 3 * i, 20, MonsterObjectPoe2.BaseComponents)))]) { RollStats = true };
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.Handle(AreaGenerated, 0);
        return s;
    }

    static List<byte[]> Roll(InstanceSessionPoe2 s, double at) => [.. s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 230, 0), at)];
    static int Cells(InstanceSessionPoe2 s, double at) { int from = s.Walk.Cell(at).X; Roll(s, at); return s.RollEnd!.Value.X - from; }
    static void Settle(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 0.05) s.Tick(t); }
    static IReadOnlyList<(uint Key, int Value)> Record(InstanceSessionPoe2 s) =>
        ((PlayerObjectPoe2)typeof(InstanceSessionPoe2).GetField("_player", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)
        .Skills!.First(k => k.Id == Poe2StartingSkills.DodgeRollId).Stats!;
    static int Of(InstanceSessionPoe2 s, uint key) => Record(s).FirstOrDefault(r => r.Key == key).Value;

    [Fact]
    public void They_count_unless_the_switch_says_0() =>
        Assert.Equal(Environment.GetEnvironmentVariable("Game_POE2_ROLL_STATS") != "0", new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100)).RollStats);

    [Fact]
    public void Without_such_stats_nothing_is_sent_but_the_roll()
    {
        var s = World();
        Assert.Single(Roll(s, 1));
        Assert.Equal(InstanceSessionPoe2.DodgeRollRecordStats, Record(s));
        Assert.Equal(46, Of(s, InstanceSessionPoe2.DodgeRollTravelDistanceStat));
    }

    [Fact]
    public void Flat_distance_is_added_and_the_record_goes_out_before_the_roll_once()
    {
        var s = World(stats: ("dodge_roll_base_travel_distance", 10));
        var sent = Roll(s, 1);
        Assert.Equal(2, sent.Count);
        Assert.Equal(InstanceGemsPoe2.ActorSkills(s.PlayerId, [new(Poe2StartingSkills.DodgeRollId, Poe2StartingSkills.DodgeRollEffectsPerLevelRow,
            Poe2StartingSkills.DodgeRollStatSetsPerLevelRow, Record(s))]), sent[0]);
        Assert.Equal(56, s.RollEnd!.Value.X - 200);
        Assert.Equal((56, 56), (Of(s, InstanceSessionPoe2.DodgeRollBaseTravelDistanceStat), Of(s, InstanceSessionPoe2.DodgeRollTravelDistanceStat)));
        Settle(s, 1, 6);
        Assert.Single(Roll(s, 6));
    }

    [Fact]
    public void The_first_roll_is_long_and_the_next_within_four_seconds_short()
    {
        var s = World(stats: [("dodge_roll_travel_distance_+_if_not_dodge_rolled_recently", 20), ("dodge_roll_travel_distance_+_if_dodge_rolled_recently", -10)]);
        Assert.Equal(66, Cells(s, 1));
        Settle(s, 1, 2.5);
        Assert.Equal(36, Cells(s, 2.5));
        Settle(s, 2.5, 7);
        Assert.Equal(66, Cells(s, 7));
    }

    [Fact]
    public void A_roll_chained_to_another_gets_its_own_record_before_it()
    {
        var s = World(stats: ("dodge_roll_travel_distance_+_if_not_dodge_rolled_recently", 20));
        Roll(s, 1);
        Settle(s, 1, 1.95);
        // The one in progress keeps its stats on the client, so the record goes out again (InstanceSessionPoe2.Dodge.cs, RollRecordChanged).
        var sent = Roll(s, 1.95);
        Assert.Equal(2, sent.Count);
        Assert.Equal(InstanceGemsPoe2.ActorSkills(s.PlayerId, [new(Poe2StartingSkills.DodgeRollId, Poe2StartingSkills.DodgeRollEffectsPerLevelRow,
            Poe2StartingSkills.DodgeRollStatSetsPerLevelRow, Record(s))]), sent[0]);
        Assert.Equal(46, Of(s, InstanceSessionPoe2.DodgeRollTravelDistanceStat));
    }

    [Theory]
    [InlineData(0, 46)]
    [InlineData(5, 51)]
    public void Surrounded_counts_only_when_surrounded(int monsters, int distance)
    {
        var s = World(monsters, stats: ("dodge_roll_travel_distance_+_while_surrounded", 5));
        Roll(s, 1);
        Assert.Equal(distance, Of(s, InstanceSessionPoe2.DodgeRollTravelDistanceStat));
    }

    [Theory]
    [InlineData(-40, 10)]
    [InlineData(-46, 0)]
    public void The_shortest_roll_is_ten_cells_and_none_moves_not_at_all(int less, int cells) =>
        Assert.Equal(cells, Cells(World(stats: ("dodge_roll_base_travel_distance", less)), 1));

    [Theory]
    [InlineData(30, 0)]
    [InlineData(30, 4400)]
    public void A_faster_roll_goes_as_far_in_less_time(int faster, int permyriad)
    {
        var s = World(permyriad: permyriad, stats: ("dodge_roll_speed_+%", faster));
        int far = (int)(46 * Math.Sqrt(1 + permyriad / 10000.0));
        Assert.Equal(far, Cells(s, 1));
        double seconds = 1 / Math.Sqrt((1 + faster / 100.0) * (1 + permyriad / 10000.0));
        Assert.True(s.Rolling(1 + seconds - 0.005));
        Assert.False(s.Rolling(1 + seconds + 0.005));
        Assert.Equal((InstanceSessionPoe2.DodgeRollSpeedStat, faster), Record(s)[^1]);
        Assert.Equal(Record(s).Select(r => r.Key).Order(), Record(s).Select(r => r.Key));
    }

    [Fact]
    public void Switched_off_the_roll_and_its_record_stay_as_they_were()
    {
        var s = World(stats: [("dodge_roll_base_travel_distance", 10), ("dodge_roll_speed_+%", 30)]);
        s.RollStats = false;
        Assert.Single(Roll(s, 1));
        Assert.Equal(46, s.RollEnd!.Value.X - 200);
        Assert.True(s.Rolling(1.95));
        Assert.Equal(InstanceSessionPoe2.DodgeRollRecordStats, Record(s));
    }
}
