using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Draven's Blazing Lance (Act1BossScripts.FireWake): the wall its first spear leaves and the second one that sets it off.</summary>
public class DravenFireWakePoe2Tests
{
    const string Ao = "Metadata/Monsters/HusbandMonster/HusbandMonster.ao";
    const string Lance = "{\"effect\":8911,\"id\":\"HusbandMonsterBlazingLance\",\"active\":\"fire_wake_spear\",\"castMs\":1000,\"levels\":[[1,41527,49411]],"
        + "\"animation\":\"SpellAreaOfEffectFire\",\"cooldownMs\":13500,\"stats\":{\"active_skill_base_area_of_effect_radius\":8,"
        + "\"active_skill_base_secondary_area_of_effect_radius\":50,\"base_skill_effect_duration\":LASTS,\"fire_wake_spear_wall_speed\":1000},\"flags\":[\"base_is_projectile\"]}";

    // Draven at x, the player at (200, 200) with no defences: his one move is the lance.
    static InstanceSessionPoe2 Fight(int x, int lasts = 4000, Func<int, int, bool>? walkable = null)
    {
        const string id = Act1BossScripts.Draven;
        string[] states = ["boss_life_bar", "first_aggro", "dead"];
        var table = Poe2Bosses.Parse("{\"bosses\":[{\"id\":\"" + id + "\",\"row\":1,\"name\":\"B\",\"areas\":[{\"area\":\"G1_8\",\"level\":8}],\"killFlag\":null,\"bar\":true,\"skills\":["
            + Lance.Replace("LASTS", lasts.ToString()) + "]}]}");
        var level = new Poe2Monsters.LevelStats(8, 134, 30, 10, 0, 0, 0);
        var v = new Poe2Monsters.Variety(id, 1, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states, AttackSpeed: 1500,
            MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 1, AttackLevels: [[1, 500, 600]]);
        var attack = Poe2Monsters.AttackOf(v, level);
        var monster = new Poe2Monster(id, 1, 8, new MonsterObjectPoe2(x, 200, 100000, v.Components, SharedStates: states,
            Skills: Poe2Bosses.SkillsFor(table.Find(id)!, 8, attack)), v, level, attack);
        var clips = new Poe2AnimationClips(
            new() { [id] = new([Ao], false, true, new Dictionary<string, Poe2AnimationClips.Key> { ["SpellAreaOfEffectFire"] = new([new Poe2AnimationClips.Entry("overhead_01")]) }) },
            new() { [Ao] = new(null, new() { ["overhead_01"] = new(3733, new() { ["contact"] = [849, 2703] }) }) }, []);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 500000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [monster], random: new Random(3), walkable: walkable) { BossTable = table, AnimationClips = clips, GroundEffectsEnabled = true };
        var lance = Act1BossScripts.DravenScript.Phases[0].Moves.First(m => m.Effect == Act1BossScripts.BlazingLance);
        session.OverrideBoss(id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [lance with { CooldownSeconds = 1000, MinCells = 0 }] }] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    sealed record Seen(double Start, List<double> Hits, List<(double T, int Pieces, int Life)> At);

    static Seen Watch(InstanceSessionPoe2 s, double seconds)
    {
        double start = double.NaN;
        var hits = new List<double>();
        var at = new List<(double, int, int)>();
        for (double t = 0; double.IsNaN(start) ? t < 5 : t <= start + seconds; t += 0.01)
        {
            foreach (var m in s.Tick(t))
            {
                ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
                if (id == InstanceSkillsPoe2.ActionStartedId && double.IsNaN(start)) start = t;
                if (id == InstanceSkillsPoe2.ActionHitId) hits.Add(t);
            }
            at.Add((t, s.GroundEffectsNow.Count(g => g.Type == Act1BossScripts.FireWakeGround), s.PlayerLife));
        }
        Assert.False(double.IsNaN(start), "the lance was not used");
        return new(start, hits, at);
    }

    [Fact]
    public void The_first_spear_leaves_eight_pieces_that_stand_until_the_second_sets_them_off()
    {
        var seen = Watch(Fight(230), 4.5);
        int Pieces(double after) => seen.At.Last(x => x.T <= seen.Start + after).Pieces;
        Assert.Equal((0, 8, 8, 0), (Pieces(0.83), Pieces(1.15), Pieces(2.69), Pieces(3.0)));
    }

    // 85 units and then each 170 of the spear's way: the player's 30 cells are in the second piece.
    [Fact]
    public void Standing_in_the_wall_burns_once_for_what_the_skill_says_a_second()
    {
        var seen = Watch(Fight(230), 4.5);
        int Life(double after) => seen.At.Last(x => x.T <= seen.Start + after).Life;
        Assert.Equal(Act1BossScripts.FireWakePerSecond(8), Life(1.2) - Life(2.2), 1.5);
        Assert.Equal(Life(3.5), Life(4.4));   // the wall is gone
        Assert.True(Act1BossScripts.FireWakePerSecond(20) > Act1BossScripts.FireWakePerSecond(1) * 1.5);
    }

    // Three hits: the first spear at 0.85 s, the second and the wall it sets off at 2.70 s.
    [Fact]
    public void Each_spear_hits_and_the_wall_set_off_hits_once()
    {
        var seen = Watch(Fight(230), 4.5);
        Assert.Equal(3, seen.Hits.Count);
        Assert.InRange(seen.Hits[0] - seen.Start, 0.84, 1.0);
        Assert.All(seen.Hits.Skip(1), t => Assert.InRange(t - seen.Start, 2.69, 2.85));
    }

    // A wall that lasts 1 s is out before the second spear comes: nothing is set off.
    [Fact]
    public void A_wall_that_burns_out_first_is_not_set_off()
    {
        var seen = Watch(Fight(230, lasts: 1000), 4.5);
        Assert.Equal(2, seen.Hits.Count);
        Assert.Equal(0, seen.At.Last(x => x.T <= seen.Start + 2.3).Pieces);
    }

    [Fact]
    public void A_piece_is_a_box_that_runs_to_both_sides()
    {
        var piece = new FireWakePiece((100, 100), (1, 0));
        double half = FireWakePiece.HalfLongCells, slack = InstanceSessionPoe2.AreaToPlayer;
        Assert.Equal(7.82, half, 2);
        Assert.Equal((85.0, 1275.0), (FireWakePiece.UnitsAt(0), FireWakePiece.UnitsAt(FireWakePiece.Most - 1)));
        foreach (int side in new[] { 1, -1 })
        {
            Assert.True(piece.Covers((100, 100 + side * (7 + slack)), 7.36, 7.36));
            Assert.False(piece.Covers((100, 100 + side * (8 + slack)), 7.36, 7.36));
            Assert.True(piece.Covers((100, 100 + side * 30), 32, 7.36));
            Assert.False(piece.Covers((100, 100 + side * 15), 32, 7.36));   // it has passed
        }
        Assert.False(piece.Covers((100 + half + slack + 0.1, 100), 7.36, 7.36));
    }

    // Closed ground between him and the player's far side: the spear leaves its pieces up to there.
    [Fact]
    public void A_wall_of_the_level_ends_the_flames()
    {
        var seen = Watch(Fight(230, walkable: (x, _) => x > 190), 2);
        Assert.InRange(seen.At.Max(x => x.Pieces), 1, 3);
    }
}
