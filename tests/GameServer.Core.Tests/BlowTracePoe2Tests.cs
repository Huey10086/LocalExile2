using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The lab's line for every blow of a monster at the player (InstanceSessionPoe2.BlowTrace.cs): what became of it.</summary>
[Collection(SharedState.Name)]
public class BlowTracePoe2Tests : SharedState
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static List<string> Told(InstanceSessionPoe2 s)
    {
        var lines = new List<string>();
        s.MonsterTrace = l => { if (l.StartsWith("blow ", StringComparison.Ordinal)) lines.Add(l); };
        return lines;
    }

    // A monster beside the player that swings every two seconds, until one of its blows has this result.
    static void Swings(string result, string? offHand = null, int accuracy = 0, params (string Id, int Value)[] stats)
    {
        if (!Ready) return;
        var (s, t) = Bench.Enter(new Bench.Scene("blow", OffHand: offHand, Foe: new(100, Accuracy: accuracy)), stats.Append(("base_maximum_life", 100_000)).ToDictionary(x => x.Item1, x => x.Item2));
        var lines = Told(s);
        for (double end = t + 30; t < end && !lines.Exists(l => l.EndsWith(result, StringComparison.Ordinal));) t = Bench.Play(s, t, t + 1 / 30.0);
        Assert.Contains(lines, l => l.Contains(" kind=melee at=195,200 shape=reach ", StringComparison.Ordinal) && l.EndsWith("her=200,200 inside=1 result=" + result, StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("inside=0", StringComparison.Ordinal));
    }

    [Fact] public void A_hit() => Swings("hit");
    [Fact] public void An_evaded_blow() => Swings("evaded", accuracy: 1, stats: [("base_evasion_rating", 1_000_000)]);

    [Fact]
    public void A_blocked_blow()
    {
        if (!Ready) return;
        Swings("blocked", offHand: PresetWorldPoe2.Items.Values.First(t => t.ClassName == "TowerShield" && Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components)).Id,
            stats: [("maximum_block_chance_override", 100), ("global_no_attribute_requirements", 1), ("block_chance_+%", 100_000)]);
    }

    static (InstanceSessionPoe2 Session, List<string> Lines) World()
    {
        const string zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        var monster = new Poe2Monster(zombie, 1736, 2, new MonsterObjectPoe2(202, 200, 20, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(2, 0, 0, 0, 1000, 0, 0) };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1));
        s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { [zombie] = new(Poe2HitTypes.Physical with { Dodged = true }, Poe2HitTypes.Physical) }, new Dictionary<string, Poe2HitTypes.Hit>());
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        // Its swing began where it stands (a blow is measured from there; without one that is the cell 0, 0).
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        object state = ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_monsterStates", any)!.GetValue(s)!).Cast<object>().First();
        state.GetType().GetField("SwingFrom", any)!.SetValue(state, (202, 200));
        return (s, Told(s));
    }

    static object? Strike(InstanceSessionPoe2 s, (int X, int Y) player, double at) =>
        WornStats.Call(s, "MonsterHit", 0, new Poe2Monsters.Attack(10, 10, 1000, 7, 21391, 26777), player, at, at);

    [Fact]
    public void A_blow_a_roll_avoids_and_one_out_of_reach()
    {
        var (s, lines) = World();
        Strike(s, (240, 200), 0.5);
        Assert.Contains(" at=202,200 ", Assert.Single(lines));
        Assert.EndsWith("inside=0 result=out", lines[0]);
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 230, 200), 1);
        Strike(s, (200, 200), 1);
        Assert.EndsWith("inside=1 result=rolled", lines[^1]);
        Assert.Equal(1000, s.PlayerLife);
    }

    [Fact]
    public void It_changes_nothing_that_is_sent()
    {
        var (told, _) = World();
        var (silent, _) = World();
        silent.MonsterTrace = null;
        var sent = ((IEnumerable<byte[]>)Strike(silent, (200, 200), 0.5)!).ToList();
        Assert.NotEmpty(sent);
        Assert.Equal(sent, ((IEnumerable<byte[]>)Strike(told, (200, 200), 0.5)!).ToList());
        Assert.True(told.PlayerLife < 1000);
        Assert.Equal(silent.PlayerLife, told.PlayerLife);
    }
}
