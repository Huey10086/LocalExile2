using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Lachlann's surge (BitterGuyWifeSurge), with the real data: her one action flies away in a line of circles and ends her.</summary>
[Collection(SharedState.Name)]
public sealed class GhostPassPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public GhostPassPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const string Surge = "Metadata/Monsters/BitterGuy/BitterGuyWifeSurge";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Poe2Monsters.LevelStats Level = new(7, 100_000, 100, 10, 1000, 10, 10);

    static Poe2Monster Ghost()
    {
        var v = Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json"))[Surge];
        return Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")).Equip(new Poe2Monster(Surge, v.Row, 7,
            new MonsterObjectPoe2(200, 200, 500, v.Components), v, Level, Poe2Monsters.AttackOf(v, Level)))!;
    }

    static int Life(InstanceSessionPoe2 s) => (int)typeof(InstanceSessionPoe2).GetField("_playerLife", Any)!.GetValue(s)!;

    // The times of the hits on a player 32 cells off, who steps aside at the given time, and when the ghost is gone.
    static (List<double> Hits, double? Gone) Pass(double? aside)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 232, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [Ghost()], random: new Random(1))
        {
            HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")),
            AnimationClips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")), MonsterSkillsEnabled = true,
        };
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (_, _) => 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        var state = ((IList)typeof(InstanceSessionPoe2).GetField("_monsterStates", Any)!.GetValue(s)!)[0]!;
        state.GetType().GetField("NextDecision", Any)!.SetValue(state, 0.1);
        var hits = new List<double>();
        double? gone = null;
        for (double t = 0.1; t < 12; t += 1 / 60.0)
        {
            if (aside is { } at && t >= at) { SkillSurveyKitPoe2.PutPlayer(s, 232, 230, t); aside = null; }
            int before = Life(s);
            _ = s.Tick(t).Count();
            if (Life(s) < before) hits.Add(t);
            if (gone is null && s.MonsterLife(0) <= 0) gone = t;
        }
        return (hits, gone);
    }

    [Fact]
    public void Her_only_move_is_the_swim_that_ends_her()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var ghost = Ghost();
        Assert.Null(ghost.Attack);
        var swim = Assert.Single(ghost.Kit!.Moves);
        Assert.Equal(("BitterGuyWifeSwim", "BitterGuyWifeDamage", "Dance", true), (swim.Effect, swim.HitEffect, swim.Animation, swim.EndsIt));
    }

    [Fact]
    public void She_passes_a_standing_player_once_and_is_gone()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var (hits, gone) = Pass(aside: null);
        // The circles are 11 cells and 120 ms apart and take in who is within 9 cells and the player's targeting size, 3 (the client's circle test,
        // Poe2GeometryAttack). The third contact is 347.9 units ahead, just where the player stands: the ones before and after it, 11 cells
        // off, reach there too and no others do.
        Assert.True(hits.Count == 3, string.Join(", ", hits));
        Assert.All(hits.Zip(hits.Skip(1)), h => Assert.InRange(h.Second - h.First, 0.1, 0.14));
        Assert.NotNull(gone);
        Assert.True(gone > hits[^1] && gone < hits[0] + 1.8, $"{gone}");
    }

    [Fact]
    public void Who_steps_out_of_her_line_is_not_hit()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        Assert.Empty(Pass(aside: 0.15).Hits);
    }
}
