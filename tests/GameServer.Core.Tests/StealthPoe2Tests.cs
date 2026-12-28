using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Stealth and Ambushing (InstanceSessionPoe2.Stealth.cs), and the Assassin's nodes on them.</summary>
public class StealthPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static readonly (string, int) NoCrit = ("critical_strike_chance_+%", -1000);

    static Bench.Scene Of(Bench.Target? target = null, params (string Stat, int Value)[] stats) =>
        new("made", stats.ToDictionary(s => s.Stat, s => s.Value), Targets: [target ?? new Bench.Target(205, 200)], Weapon: Bench.BaseOf(5));

    static (InstanceSessionPoe2 Session, double At) Enter(Bench.Scene scene, string? gem, params int[] nodes)
    {
        var (s, t) = Bench.Enter(scene, null, gem, [.. nodes.Select(n => (ushort)n)]);
        return (s, Bench.Play(s, t, t + 0.1));
    }

    static void Hide(InstanceSessionPoe2 s, double t, double seconds = double.PositiveInfinity) => s.EnterStealth(t, seconds).Count();

    // The first hit of the weapon's own attack or a gem's, from Stealth or not.
    static double Hit(bool hidden, string? gem, Bench.Scene scene, params int[] nodes)
    {
        var (s, t) = Enter(scene, gem, nodes);
        if (hidden) Hide(s, t);
        int life = s.MonsterLife(0);
        var c = s.MonsterCell(0, t);
        s.Handle(PresetWorldPoe2.UseOn(gem is null ? Poe2StartingSkills.WeaponAttackId : InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), c.X, c.Y), t);
        Assert.False(s.InStealth);
        for (double end = t + 4; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 1 / 30.0);
        return life - s.MonsterLife(0);
    }

    [Fact]
    public void An_attack_from_stealth_is_ambushing()
    {
        if (!Ready) return;
        var scene = Of(null, NoCrit, ("ambushing_skill_damage_+%", 100));
        double plain = Hit(false, null, scene), ambush = Hit(true, null, scene);
        Assert.True(plain > 0);
        Assert.Equal(2, ambush / plain, 0.05);
        Assert.Equal(1, Hit(true, null, Of(null, NoCrit)) / plain, 0.05);
    }

    static readonly byte[] LetGo = Convert.FromHexString("01AC00");

    // Snipe held for 0.4 s: whether Stealth stood while it was held, what Darkness was left then and after it, and what the arrow took.
    static (bool Kept, int Held, int Left, double Lost) Channel(bool hidden, int darkness, bool found = false)
    {
        var scene = Of(new Bench.Target(208, 200), NoCrit, ("attack_minimum_added_physical_damage", 5000), ("attack_maximum_added_physical_damage", 5000), ("base_darkness_regeneration_per_minute", 1))
            with { Weapon = Bench.BaseOf(Poe2Items.BowWieldable), Class = CharacterClass.Ranger };
        var (s, t) = Enter(scene, "SnipePlayer");
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.GainDarkness(darkness, t).Count();
        if (hidden) Hide(s, t);
        var c = s.MonsterCell(0, t);
        int life = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), c.X, c.Y), t);
        Assert.NotNull(s.PerfectWindow);
        t = Bench.Play(s, t, t + 0.4);
        Assert.Equal(life, s.MonsterLife(0));
        var (kept, held) = (s.InStealth, s.CurrentDarkness);
        if (found) s.BreakStealth(t).Count();
        s.Handle(LetGo, t);
        t = Bench.Play(s, t, t + 2);
        Assert.False(s.InStealth);
        return (kept, held, s.CurrentDarkness, life - s.MonsterLife(0));
    }

    [Fact]
    public void A_channel_keeps_Stealth_until_it_is_let_go_and_then_ambushes_once()
    {
        if (!Ready) return;
        var plain = Channel(false, 30);
        Assert.Equal((false, 30, 30), (plain.Kept, plain.Held, plain.Left));
        Assert.True(plain.Lost > 0);
        var hidden = Channel(true, 30);
        Assert.Equal((true, 30, 0), (hidden.Kept, hidden.Held, hidden.Left));
        Assert.Equal(1.6, hidden.Lost / plain.Lost, 0.02);
        Assert.Equal(1, Channel(true, 0).Lost / plain.Lost, 0.02);
        // Found while it channels: the arrow is no ambush, and the Darkness stays.
        var found = Channel(true, 30, found: true);
        Assert.Equal((true, 30), (found.Kept, found.Left));
        Assert.Equal(1, found.Lost / plain.Lost, 0.02);
    }

    [Fact]
    public void Ambush_Damage_of_the_Assassin_adds_a_fifth()
    {
        if (!Ready) return;
        var scene = Of(null, NoCrit, ("attack_minimum_added_physical_damage", 5000), ("attack_maximum_added_physical_damage", 5000));
        Assert.Equal(1.2, Hit(true, null, scene, 30998) / Hit(true, null, scene), 0.02);
        Assert.Equal(1, Hit(false, null, scene, 30998) / Hit(false, null, scene), 0.001);
    }

    // The time until a monster so far away (in cells) finds the player who stands still; null: not in ten seconds.
    static double? Found(double cells, MonsterRarity rarity, bool blind, params int[] nodes)
    {
        var (s, t) = Enter(Of(new Bench.Target(200 + (int)cells, 200, Rarity: rarity)), null, nodes);
        if (blind) s.BlindMonster(0, t).Count();
        Hide(s, t);
        double from = t;
        while (t < from + 3) { t = Bench.Play(s, t, t + 1 / 30.0); if (!s.InStealth) return t - from; }
        return null;
    }

    [Fact]
    public void An_enemy_in_its_detection_range_finds_the_player()
    {
        if (!Ready) return;
        // High Alert: 30 % more of the 45 units. The grace, then 0.9 of the 1.25 s.
        double edge = InstanceSessionPoe2.AreaCells(InstanceSessionPoe2.DetectionRadius * 1.3);
        Assert.Equal(0.5 + 0.9 * 1.25, Found(Math.Floor(edge) - 1, MonsterRarity.Normal, false)!.Value, 0.1);
        Assert.Null(Found(Math.Ceiling(edge) + 1, MonsterRarity.Normal, false));
        Assert.NotNull(Found(Math.Ceiling(edge) + 1, MonsterRarity.Unique, false));
        Assert.Null(Found(Math.Floor(edge) - 1, MonsterRarity.Normal, true));
    }

    [Fact]
    public void Reduced_Enemy_Detection_Range_takes_fifteen_off()
    {
        if (!Ready) return;
        double Radius(params int[] nodes)
        {
            var (s, t) = Enter(Of(new Bench.Target(220, 200)), null, nodes);
            return s.DetectionRadiusOf(0, t);
        }
        Assert.Equal(45, Radius(), 0.001);
        Assert.Equal(45 * 0.85, Radius(25344), 0.001);
    }

    [Fact]
    public void Movement_Speed_while_Stealthed_holds_in_stealth_alone()
    {
        if (!Ready) return;
        double Speed(bool hidden, params int[] nodes)
        {
            var (s, t) = Enter(Of(new Bench.Target(400, 200)), null, nodes);
            if (hidden) Hide(s, t);
            Bench.Play(s, t, t + 0.2);
            return s.Walk.Speed;
        }
        double plain = Speed(false);
        Assert.Equal(plain, Speed(true), 0.001);
        Assert.Equal(plain, Speed(false, 40007), 0.001);
        Assert.Equal(1.04, Speed(true, 40007) / plain, 0.001);
    }

    static Bench.Scene Struck => new("struck", new Dictionary<string, int> { ["base_maximum_life"] = 100_000 }, Targets: [new Bench.Target(400, 200)], Foe: new(100));

    // A hit of 100 on the hidden player: whether Stealth holds, and the damage left of it.
    static (bool Hidden, int Left) Taken(params int[] nodes)
    {
        var (s, t) = Enter(Struck, null, nodes);
        Hide(s, t);
        int left = (int)WornStats.Call(s, "DeflectHit", 0, 100, t)!;
        ((IEnumerable<byte[]>)WornStats.Call(s, "HitBreaksStealth", left, t)!).Count();
        return (s.InStealth, left);
    }

    [Fact]
    public void Veil_of_Night_and_Elusive_Shade_keep_the_hit_player_hidden()
    {
        if (!Ready) return;
        Assert.Equal((false, 100), Taken());
        Assert.Equal((false, 100), Taken(176));      // nothing deflects it
        Assert.Equal((false, 60), Taken(7897));      // deflected, and found all the same
        Assert.Equal((true, 60), Taken(176, 7897));
    }

    [Fact]
    public void Stealth_ends_with_its_time_and_the_monsters_forget_the_player()
    {
        if (!Ready) return;
        var (s, t) = Enter(Of(new Bench.Target(400, 200)), null);
        Hide(s, t, 2);
        t = Bench.Play(s, t, t + 1.9);
        Assert.True(s.InStealth);
        t = Bench.Play(s, t, t + 0.2);
        Assert.False(s.InStealth);

        // Beside a foe out of whose radius nothing leads: it strikes the seen player, not the hidden one, until it finds him.
        var (p, at) = Enter(Struck with { Stats = new Dictionary<string, int> { ["base_maximum_life"] = 100_000, ["stealth_undetectable"] = 1 } }, null);
        int life = p.PlayerLife;
        Hide(p, at);
        at = Bench.Play(p, at, at + 4);
        Assert.Equal(life, p.PlayerLife);
        p.BreakStealth(at).Count();
        Bench.Play(p, at, at + 4);
        Assert.True(p.PlayerLife < life);
    }
}
