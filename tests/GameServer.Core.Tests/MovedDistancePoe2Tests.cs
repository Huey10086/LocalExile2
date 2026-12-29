using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Momentum and Hit and Run (InstanceSessionPoe2.MovedDistance.cs), and the way they count (DirectionWalk.Moved).
public class MovedDistancePoe2Tests : SkillSurveyKitPoe2
{
    [Fact]
    public void The_way_moved_is_counted_from_cell_to_cell()
    {
        var walk = new DirectionWalk(100, 100, 40);
        walk.Turn(1, 0, 0);
        walk.Cell(0.5);
        Assert.Equal(20, walk.Moved, 6);
        walk.Peek(5);
        walk.Turn(0, 0, 0.5);
        walk.Cell(9);
        Assert.Equal(20, walk.Moved, 6);
        walk.Place(123, 104, 9);   // 3 and 4 cells
        Assert.Equal(25, walk.Moved, 6);
        walk.SetCell(123, 104, 9);
        Assert.Equal(25, walk.Moved, 6);
    }

    // Leap Slam onto the monster from 28 cells (2.8 m) and from 15 (1.5 m).
    [Fact]
    public void Momentum_counts_the_way_of_the_use_itself_from_two_metres()
    {
        if (!HitSupports) return;
        int Leap(int cells, string? support)
        {
            var s = Armed("Leap Slam", support);
            double at = WalkBy(s, 5 - cells, 0.5);
            Assert.Equal(205 - cells, s.PlayerCellAt(at).X);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), cells, 0), at);
            s.Handle(Release, at + 0.02);
            for (double t = at + 0.03; t < at + 4; t += Frame) s.Tick(t);
            Assert.True(s.MonsterLife(0) < Many, $"no hit from {cells}");
            return Many - s.MonsterLife(0);
        }
        Assert.Equal(1.4, Leap(28, "Momentum") / (double)Leap(28, null), 2);
        Assert.Equal(1.0, Leap(15, "Momentum") / (double)Leap(15, null), 2);   // the walk before the use does not count
        SupportProof.Of("Momentum", "support_momentum_distance_travelled_to_gain_momentum", "support_momnetum_damage_+%_final_with_momentum");
    }

    // Shield Charge runs up to the monster and strikes it at the end of that one use, from 40 cells (4 m) and from 15. It is a channel, which
    // begins before its attack is made.
    [Fact]
    public void Momentum_counts_the_run_of_a_shield_charge()
    {
        if (!HitSupports) return;
        int Charge(int cells, string? support)
        {
            var s = Armed("Shield Charge", support);
            double at = WalkBy(s, 5 - cells, 0.5);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), cells, 0), at);
            s.Handle(Release, at + 0.02);
            for (double t = at + 0.03; t < at + 4; t += Frame) s.Tick(t);
            Assert.True(s.MonsterLife(0) < Many, $"no hit from {cells}");
            return Many - s.MonsterLife(0);
        }
        Assert.Equal(1.4, Charge(40, "Momentum") / (double)Charge(40, null), 2);
        Assert.Equal(1.0, Charge(15, "Momentum") / (double)Charge(15, null), 2);
    }

    // "Teleportation does not count towards the distance travelled" (the gem's text): Flicker Strike "teleports to an enemy", here over 40 cells.
    [Fact]
    public void Momentum_does_not_count_a_teleport()
    {
        if (!HitSupports) return;
        int Flicker(string? support)
        {
            var s = Armed("Flicker Strike", support);
            double at = WalkBy(s, 5 - 40, 0.5);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 40, 0), at);
            s.Handle(Release, at + 0.02);
            for (double t = at + 0.03; t < at + 4; t += Frame) s.Tick(t);
            Assert.InRange(s.PlayerCellAt(at + 4).X, 185, 205);   // it was there
            Assert.True(s.MonsterLife(0) < Many);
            return Many - s.MonsterLife(0);
        }
        Assert.Equal(1.0, Flicker("Momentum") / (double)Flicker(null), 2);
    }

    // Cyclone past the monster: one use, of which the hits after 20 cells deal more.
    [Fact]
    public void Momentum_gives_the_rest_of_a_channel_more_damage()
    {
        if (!HitSupports) return;
        List<(double Way, int Damage)> Spin(string? support)
        {
            var s = Armed("Cyclone", support);
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            s.Handle(PresetWorldPoe2.UseAt(skill, 5, 0), 0.5);
            List<(double, int)> hits = [];
            double way = 0;
            int life = s.MonsterLife(0), last = s.PlayerCellAt(0.5).X;
            for (double t = 0.5 + Frame, turn = 0.6; t < 6; t += Frame)
            {
                // To and fro, never far from it.
                if (t >= turn) { s.Handle(HeldSkillsPoe2Tests.Move((int)(turn * 10 + 0.5) / 2 % 2 == 0 ? 1 : -1, 0), t); turn += 0.2; }
                s.Tick(t);
                int x = s.PlayerCellAt(t).X;
                way += Math.Abs(x - last);
                last = x;
                if (s.MonsterLife(0) < life) { hits.Add((way, life - s.MonsterLife(0))); life = s.MonsterLife(0); }
            }
            return hits;
        }
        double plain = Spin(null)[0].Damage;
        var with = Spin("Momentum");
        Assert.Contains(with, h => h.Way < 18);
        Assert.Contains(with, h => h.Way > 22);
        Assert.All(with, h => { if (Math.Abs(h.Way - 20) > 2) Assert.Equal((h.Way < 20 ? 1 : 1.4) * plain, h.Damage, 1.0); });
    }

    [Fact]
    public void Hit_and_Run_waits_for_ten_metres_after_each_use()
    {
        if (!HitSupports) return;
        var armed = Armed("Boneshatter", "Hit and Run");
        // Armed, but not moved yet: no use.
        Assert.True(double.IsNaN(Strike(armed, 0.5, 2)));
        Assert.True(armed.HasBuff(armed.PlayerId, "skill_instance_unusable_until_moved_X_distance", 2));
        double at = WalkBy(armed, 50, 2);
        at = WalkBy(armed, -49, at);
        Assert.True(double.IsNaN(Strike(armed, at, at + 2)), "used after 99 cells");
        at = WalkBy(armed, -1, at + 2);
        Assert.False(double.IsNaN(Strike(armed, at, at + 3)), "not usable after 100 cells");
        // Used: again nothing before the next 100.
        Assert.True(double.IsNaN(Strike(armed, at + 3, at + 5)), "used twice");
        at = WalkBy(armed, 50, at + 5);
        at = WalkBy(armed, -50, at);
        Assert.False(double.IsNaN(Strike(armed, at, at + 3)));

        // 40 % more speed: the action takes that much less time, the skill's added 0.45 s too, and its blow lands sooner.
        (double Seconds, double Contact) Blow(string? support)
        {
            var one = Armed("Boneshatter", support);
            double from = WalkBy(one, 60, 0.5);
            from = WalkBy(one, -60, from);
            double hit = Strike(one, from, from + 4) - from;
            return (one.LastPlayerAction!.Value.Seconds, hit);
        }
        var (plain, fast) = (Blow(null), Blow("Hit and Run"));
        Assert.Equal(1.4, plain.Seconds / fast.Seconds, 2);
        Assert.True(fast.Contact < plain.Contact, $"{plain} {fast}");
        SupportProof.Of("Hit and Run", "skill_unusable_until_moved_X_distance", "support_mobile_assault_skill_speed_+%_final");
    }
}
