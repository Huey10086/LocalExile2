using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a dodge roll avoids (PORTING-POE2.md, "What a dodge roll avoids"): the client's
/// skill_can_be_avoided_by_dodge_roll in the roll's dodge window.</summary>
[Collection(SharedState.Name)]
public class RollAvoidsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
    const int Life = 1000, Blow = 10;
    const double Began = 1;

    static Poe2HitTypes.Hit Kind(bool dodged) => Poe2HitTypes.Physical with { Dodged = dodged };

    // The zombie's own swing can be avoided; Slam and Flagged are skills of its kit, only the second with the flag.
    static InstanceSessionPoe2 World(bool swing = true, IReadOnlyList<(uint Key, int Value)>? stats = null)
    {
        var monster = new Poe2Monster(Zombie, 1736, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents))
            { LevelStats = new(2, 0, 0, 0, 1000, 0, 0) };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: Life, Stats: stats,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1));
        s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { [Zombie] = new(Kind(swing), Kind(true)) },
            new Dictionary<string, Poe2HitTypes.Hit> { ["Slam"] = Kind(false), ["Flagged"] = Kind(true) });
        s.Handle(AreaGenerated, 0);
        return s;
    }

    static InstanceSessionPoe2 Rolling(bool swing = true)
    {
        var s = World(swing);
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 230, 200), Began);
        Assert.True(s.Rolling(Began));
        return s;
    }

    static int Taken(InstanceSessionPoe2 s, double at, string? effect = null, bool avoidable = true, double? strikeAt = null)
    {
        int before = s.PlayerLife;
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(Blow, Blow, 1000, 7, 21391, 26777) { Effect = effect }, at, 0, avoidable, strikeAt);
        return before - s.PlayerLife;
    }

    [Fact]
    public void A_strike_misses_in_the_first_half_of_the_roll_and_hits_after_it()
    {
        Assert.Equal(Blow, Taken(World(), Began));
        foreach (double at in (double[])[0, 0.3, 0.52])
        {
            var s = Rolling();
            Assert.Equal(0, Taken(s, Began + at));
            Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Rolled, s.LastDefence);
        }
        Assert.Equal(Blow, Taken(Rolling(), Began + 0.54));
        Assert.True(Rolling().Rolling(Began + 0.54));
    }

    [Fact]
    public void A_faster_roll_has_a_shorter_window()
    {
        var s = World(stats: [(Poe2CharacterStats.MovementVelocityPermyriad, 10000)]);
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 230, 200), Began);
        double end = Enumerable.Range(1, 200).Select(k => Began + k * 0.01).First(t => !s.Rolling(t));
        double closes = Enumerable.Range(1, 200).Select(k => Began + k * 0.01).First(t => !s.InDodgeWindow(t));
        Assert.Equal(1 / Math.Sqrt(2), end - Began, 0.02);
        Assert.Equal(InstanceSessionPoe2.DodgeWindow * (end - Began), closes - Began, 0.02);
    }

    // The melee hit is decided two frames before its contact: the contact counts.
    [Fact]
    public void The_moment_of_the_strike_decides()
    {
        Assert.Equal(0, Taken(Rolling(), Began + 0.50, strikeAt: Began + 0.52));
        Assert.Equal(Blow, Taken(Rolling(), Began + 0.50, strikeAt: Began + 0.54));
    }

    [Theory]
    [InlineData("Flagged", false, 0)]
    [InlineData("Slam", false, Blow)]
    [InlineData("Slam", true, Blow)]
    [InlineData("Unknown", true, Blow)]      // no data: not taken for the variety's own strike
    [InlineData(null, false, Blow)]          // an area without a skill
    public void An_area_is_avoided_only_with_the_flag(string? effect, bool avoidable, int taken) =>
        Assert.Equal(taken, Taken(Rolling(), Began + 0.2, effect, avoidable));

    [Fact]
    public void A_strike_that_forbids_it_hits() => Assert.Equal(Blow, Taken(Rolling(swing: false), Began + 0.2));

    [Fact]
    public void Avoid_all_damage_avoids_the_slam_too_but_only_in_the_window()
    {
        var s = Rolling();
        s.BonusPlayerStats["dodge_roll_can_avoid_all_damage"] = 1;
        Assert.Equal(0, Taken(s, Began + 0.2, "Slam", false));
        Assert.Equal(Blow, Taken(s, Began + 0.6, "Slam", false));
        s = Rolling();
        s.BonusPlayerStats["dodge_roll_can_avoid_all_damage"] = 1;
        s.BonusPlayerStats["base_dodge_roll_cannot_avoid_damage"] = 1;
        Assert.Equal(Blow, Taken(s, Began + 0.2, "Slam", false));
    }

    [Fact]
    public void An_avoided_hit_sends_nothing_at_all()
    {
        byte[] hit = [1, 2, 3];
        List<byte[]> Sent(InstanceSessionPoe2 s) => [.. (IEnumerable<byte[]>)WornStats.Call(s, "HitOnPlayer", hit,
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(Blow, Blow, 1000, 7, 21391, 26777), Began + 0.2, 0, true))!];
        Assert.Empty(Sent(Rolling()));
        Assert.Contains(hit, Sent(World()));
    }

    [Fact]
    public void Switched_off_the_roll_avoids_nothing()
    {
        InstanceSessionPoe2.RollAvoidsHits = false;
        try { Assert.Equal(Blow, Taken(Rolling(), Began + 0.2)); }
        finally { InstanceSessionPoe2.RollAvoidsHits = true; }
    }

    // The client's rule over the real skills: a strike, a flagged slam, a mortar with the flag; a plain slam not.
    [Fact]
    public void The_data_has_what_a_roll_avoids()
    {
        string path = PresetWorldPoe2.Table("monster-hit-types.json");
        if (!File.Exists(path)) return;
        var hits = Poe2HitTypes.Load(path);
        bool Dodged(string effect) { Assert.True(hits.Knows(effect), effect); return hits.HitOf(Zombie, false, effect).Dodged; }
        Assert.True(Dodged("MeleeAtAnimationSpeedFire"));
        Assert.True(Dodged("GAForsakenSonLacerate"));
        Assert.False(Dodged("GAForsakenSonDoubleSlam"));
        // A plain physical strike of a monster of 1.0, and none of those served is without an entry (its hit would count as
        // one no roll avoids).
        Assert.True(hits.Of("Metadata/Monsters/Zombies/Farmer/FarmerZombieGoodScythe_")!.Melee!.Dodged);
        foreach (string file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
        {
            string table = PresetWorldPoe2.Table(file);
            if (!File.Exists(table)) continue;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(table));
            Assert.All(doc.RootElement.EnumerateArray(), v => Assert.NotNull(hits.Of(v.GetProperty("id").GetString()!)));
        }
    }
}
