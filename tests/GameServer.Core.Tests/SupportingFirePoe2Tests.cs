using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Supporting Fire, the Tactician's artillery (InstanceSessionPoe2.SupportingFire.cs): the numbers of the client's action DeathFromAbove
/// and of the squad's row in monster-skills.json.</summary>
public class SupportingFirePoe2Tests
{
    const int Big = 100_000_000;
    static readonly byte[] Release = Convert.FromHexString("01AC00");
    static readonly uint Command = InstanceGemsPoe2.FurtherSkillId(0);
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static object Of(object from, string field) => from.GetType().GetField(field, Any)!.GetValue(from)!;
    static object Squad(InstanceSessionPoe2 s) => Assert.Single(((IList)Of(s, "_minions")).Cast<object>());
    static MinionCommand Order(InstanceSessionPoe2 s) => ((Poe2Monster)Of(Squad(s), "Monster")).Kit!.Command!;
    static int Lost(InstanceSessionPoe2 s, int i) => Big - s.MonsterLife(i);

    static InstanceSessionPoe2 World(int level, (string, int)[] stats, params (int X, int Y)[] foes)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Mercenary, [new(Gem(Poe2SkillKinds.SupportingFire).Hash, level, 0)],
            [.. foes.Select(f => Still(f.X, f.Y, Big, level: 1))], random: new Random(1), made: stats.Length == 0 ? null : stats.ToDictionary(x => x.Item1, x => x.Item2));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("mana", 0.01, "on");
        (s.BonusSpirit, s.CombatRules, s.CombatRandom) = (2000, true, new ItemWorldPoe2.Always(0.9999));
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        Run(s, 0.1, 2);
        return s;
    }

    // The moments each foe was hit at, by the change of its life.
    static List<double>[] Shell(InstanceSessionPoe2 s, int foes, (int X, int Y) aim, uint? target = null, double until = 10, Action<double>? each = null)
    {
        s.Handle(target is uint t ? PresetWorldPoe2.UseOn(Command, t, aim.X, aim.Y) : PresetWorldPoe2.UseAt(Command, aim.X - 200, aim.Y - 200), 2);
        s.Handle(Release, 2.05);
        var at = Enumerable.Range(0, foes).Select(_ => new List<double>()).ToArray();
        var had = Enumerable.Range(0, foes).Select(i => Lost(s, i)).ToArray();
        for (double now = 2.05; now < until; now += 0.01)
        {
            each?.Invoke(now);
            _ = s.Tick(now).Count();
            for (int i = 0; i < foes; i++)
                if (Lost(s, i) != had[i]) { at[i].Add(now); had[i] = Lost(s, i); }
        }
        return at;
    }

    [Fact]
    public void One_squad_stands_still_and_cannot_be_hurt()
    {
        if (!Ready) return;
        var s = World(1, [], (215, 200));
        var squad = Squad(s);
        Assert.Equal(Poe2SkillKinds.ArtillerySquad, ((Poe2Monster)Of(squad, "Monster")).VarietyId);
        Assert.True((bool)Of(squad, "Untargetable"));
        Run(s, 2, 8);
        Assert.Equal(0, Lost(s, 0));        // without a Command nothing
        Assert.Equal((663, 10.0), (Order(s).Skill.Multiplier / 100, Order(s).CooldownSeconds));
    }

    // Six volleys, 0.75 s apart, each once on every enemy in the 14 by 14 metres round the aim (140 cells), the near end 0.5 s before the far one.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Six_volleys_pass_over_the_place(int level)
    {
        if (!Ready) return;
        // The aim's own, near the near end, near the far end; past the far end, past the side.
        var s = World(level, [], (300, 200), (240, 200), (360, 250), (372, 200), (300, 272));
        var at = Shell(s, 5, (300, 200));
        Assert.Equal([6, 6, 6, 0, 0], at.Select(a => a.Count));
        foreach (var a in at.Take(3))
            for (int k = 1; k < 6; k++) Assert.Equal(0.75, a[k] - a[k - 1], 0.021);
        double length = Order(s).Skill.Stat("active_skill_base_area_of_effect_radius");
        Assert.Equal(140, length);
        Assert.Equal(60 / length * 0.5, at[0][0] - at[1][0], 0.021);
        Assert.Equal(60 / length * 0.5, at[2][0] - at[0][0], 0.021);

        var (min, max) = Order(s).Damage;
        double more = 1 + s.Sheet.Strength / 100.0;
        for (int i = 0; i < 3; i++) Assert.InRange(Lost(s, i), 6 * min * more * 0.8, 6 * max * more * 1.02 + 6);     // less the armour of a monster of level 1
        Assert.InRange(at[0][0], 2 + 0.5 + 0.3 + 0.25, 2 + 1 + 0.5 + 0.3 + 0.25);
    }

    // "1% increased damage per 1 Strength", "1% increased area per 3 Dexterity".
    [Fact]
    public void Strength_is_damage_and_dexterity_is_area()
    {
        if (!Ready) return;
        (int X, int Y)[] foes = [(300, 200), (300, 272)];       // the second 72 cells aside: 70 are too few
        InstanceSessionPoe2 With(params (string, int)[] stats) { var s = World(1, stats, foes); Shell(s, 2, (300, 200)); return s; }
        var (plain, strong, quick) = (With(), With(("additional_strength", 400)), With(("additional_dexterity", 300)));
        int had = plain.Sheet.Strength, has = strong.Sheet.Strength;
        Assert.Equal(400, has - had);
        Assert.InRange(Lost(strong, 0) / (double)Lost(plain, 0), (1 + has / 100.0) / (1 + had / 100.0) * 0.85, (1 + has / 100.0) / (1 + had / 100.0) * 1.15);
        Assert.Equal(0, Lost(plain, 1));
        Assert.True(Lost(quick, 1) > 0);
        Assert.InRange(Lost(quick, 0) / (double)Lost(plain, 0), 0.85, 1.15);
    }

    // "attaching to an enemy if it lands on one": the volleys go where that enemy goes, and leave the place it was at.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_flare_goes_with_its_enemy(bool attached)
    {
        if (!Ready) return;
        var s = World(1, [], (300, 200), (300, 210), (300, 400));
        SceneSetup.SeesAll(s, 2);       // the flare is carried farther than she sees
        bool moved = false;
        var at = Shell(s, 3, (300, 200), attached ? s.MonsterId(0) : null, each: now =>
        {
            if (moved || now < 4.5) return;
            moved = true;
            s.PlaceMonster(0, (300, 390), now);
        });
        int there = at[1].Count;
        if (attached)
        {
            Assert.Equal(6, at[0].Count);
            Assert.InRange(there, 1, 5);
            Assert.Equal(6 - there, at[2].Count);
        }
        else Assert.Equal((6, 0), (there, at[2].Count));
    }

    // One Command each 10 s, for the mana of its level.
    [Fact]
    public void The_command_waits_for_its_cooldown()
    {
        if (!Ready) return;
        var s = World(1, [], (300, 200));
        Assert.Equal(6, Shell(s, 1, (300, 200), until: 9)[0].Count);
        int once = Lost(s, 0);
        s.Handle(PresetWorldPoe2.UseAt(Command, 100, 0), 9);
        s.Handle(Release, 9.05);
        Run(s, 9.05, 14);
        Assert.Equal(once, Lost(s, 0));
        s.Handle(PresetWorldPoe2.UseAt(Command, 100, 0), 14);
        s.Handle(Release, 14.05);
        Run(s, 14.05, 22);
        Assert.InRange(Lost(s, 0), once * 1.7, once * 2.3);
    }
}
