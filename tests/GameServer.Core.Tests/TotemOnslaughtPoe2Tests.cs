using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using Body = GameServer.Core.Protocol.Instance.InstanceSessionPoe2.Minion;

namespace GameServer.Core.Tests;

public class TotemOnslaughtPoe2Tests
{
    const string Solstice = "totems_grant_onslaught_to_allies_in_presence_after_X_ms";
    static List<Body> Allies(InstanceSessionPoe2 s) => (List<Body>)SkillsEastWorldPoe2.Field(s, "_minions")!;

    [Theory]
    [InlineData(0)]
    [InlineData(4000)]
    public void A_placed_totem_grants_one_Onslaught_from_its_own_summon_time(int delay)
    {
        if (!Ready) return;
        var s = WarriorWorldPoe2.Fight("ShockwaveTotemPlayer", 1, 0, [Still(212, 200)], wear: [Base(5)], rules: true);
        s.BonusPlayerStats[Solstice] = delay;
        Use(s, 1, 2.5, 10);
        var totem = Assert.Single(Allies(s), m => m.IsTotem);
        double at = totem.SummonedAt + 4;
        Assert.True(at < totem.Expires);
        int Stat(string name, double t) => s.CombatStats(t).GetValueOrDefault(name);
        s.Tick(at - 0.01);
        int speed = Stat("skill_speed_+%", at - 0.01), move = Stat("base_movement_velocity_+%", at - 0.01);
        Assert.Equal(0, s.PlayerState("currently_has_onslaught", at - 0.01));
        s.Tick(at);
        Assert.Equal(delay > 0 ? 1 : 0, s.PlayerState("currently_has_onslaught", at));
        Assert.Equal(speed + (delay > 0 ? 20 : 0), Stat("skill_speed_+%", at));
        Assert.Equal(move + (delay > 0 ? 10 : 0), Stat("base_movement_velocity_+%", at));
        // A timed grant remains when the player leaves. Its expiry must still be honoured.
        WornStats.Call(s, "GrantOnslaught", 1d, at);
        Assert.Equal(speed + 20, Stat("skill_speed_+%", at));
        totem.Walk.Place((400, 200), at + 0.1);
        s.Tick(at + 0.2);
        Assert.Equal(speed + 20, Stat("skill_speed_+%", at + 0.2));
        s.Tick(at + 1.1);
        Assert.Equal(speed, Stat("skill_speed_+%", at + 1.1));
        Assert.Equal(0, s.PlayerState("currently_has_onslaught", at + 1.1));
        totem.Walk.Place((210, 200), at + 1.2);
        s.Tick(at + 1.3);
        Assert.Equal(speed + (delay > 0 ? 20 : 0), Stat("skill_speed_+%", at + 1.3));
        s.Tick(totem.Expires);
        Assert.Equal(speed, Stat("skill_speed_+%", totem.Expires));
        Assert.Equal(0, s.PlayerState("currently_has_onslaught", totem.Expires));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Allies_receive_speed_once_only_in_a_live_mature_totems_presence(bool companion)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 100)) { CombatRules = true };
        s.BonusPlayerStats[Solstice] = 4000;
        s.BonusPlayerStats["presence_area_+%"] = 1600; // the player's own Presence does not enlarge a totem's
        Body Add(int x, double born, bool totem)
        {
            var m = new Body
            {
                Monster = Still(x, 200), Walk = new(x, 200, 5), Life = 100, SummonedAt = born,
                Expires = 10, TotemRadius = totem ? 2 : 0, Companion = !totem && companion,
            };
            Allies(s).Add(m);
            return m;
        }
        var source = Add(200, 1, true);
        var other = Add(201, 2, true);
        var ally = Add(230, 1, false);
        double Speed(double t) => (double)WornStats.Call(s, "MinionSpeedMore", ally, t)!;
        double Move(double t) => (double)WornStats.Call(s, "AllyMoveSpeed", ally, t)!;
        double plain = Speed(4.9), walk = Move(4.9);
        Assert.False((bool)WornStats.Call(s, "HasOnslaught", source, 5d)!);
        Assert.Equal(plain + 0.2, Speed(5), 6);
        Assert.Equal(walk + 0.1, Move(5), 6);
        if (companion) ally.OnslaughtUntil = 7;
        Assert.Equal(plain + 0.2, Speed(6), 6);
        source.Life = 0;
        Assert.Equal(plain + 0.2, Speed(7), 6);
        ally.Walk.Place((250, 200), 8);
        Assert.Equal(plain, Speed(8), 6);
        ally.Walk.Place((230, 200), 9);
        Assert.Equal(walk + 0.1, Move(9), 6);
        other.Expires = 9.5;
        Assert.Equal(plain, Speed(9.5), 6);
    }
}
