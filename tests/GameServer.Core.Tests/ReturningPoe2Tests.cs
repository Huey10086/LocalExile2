using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Breachlord's Amalgam's returning projectiles, and the cooldowns that supports give a skill.</summary>
public class ReturningPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    // One use at the first of three: on its line at 215 and 230, and beside it at (215, 210). After `turn` seconds the player stands at `home`.
    double[] Flight(string skill, string[] with, (int X, int Y)? home = null)
    {
        var s = WithMana(EquippedWith(skill, with, 1, Still(215, 200, Many), Still(230, 200, Many), Still(215, 211, Many)));
        s.Handle(PresetWorldPoe2.UseAt(First, 15, 0), 0.5);
        s.Handle(Release, 0.52);
        bool moved = home is null;
        for (double t = 0.53; t < 6; t += 0.01)
        {
            if (!moved && s.MonsterLife(0) < Many) { s.Arrange("tp", t, $"{home!.Value.X}", $"{home.Value.Y}"); moved = true; }
            s.Tick(t);
        }
        double[] lost = [.. Enumerable.Range(0, 3).Select(i => (double)Many - s.MonsterLife(i))];
        output.WriteLine($"{skill} {string.Join("+", with)} {home}: {string.Join(" ", lost)}");
        return lost;
    }

    [Theory]
    [InlineData("Snipe")]
    [InlineData("Ice Shot")]
    [InlineData("Frostbolt")]
    public void A_projectile_returns_through_all_to_where_the_player_is(string skill)
    {
        if (!HitSupports) return;
        const string support = "Breachlord's Amalgam";
        Assert.Empty(SupportsPoe2.Compatible(GemNamed("Bow Shot"), [(GemNamed(support), 1)]));      // only what is Cold or Lightning
        var (plain, with, moved) = (Flight(skill, ["Pierce II"]), Flight(skill, ["Pierce II", support]), Flight(skill, ["Pierce II", support], (200, 222)));
        Assert.True(with[0] > 1.5 * plain[0]);            // pierced on the way out, struck again on the way back
        if (skill == "Snipe")      // let go at once: a single arrow
        {
            Assert.Equal([2 * plain[0], plain[1], 0], with);          // the one it turned at not again
            Assert.Equal([plain[0], plain[1], plain[0]], moved);      // to where the player is as it turns
        }
        SupportProof.Of(support, "projectiles_return", "returning_projectiles_always_pierce");
    }

    // A spark wanders: where it ends is read from its flight, and a monster stands half way from there to the player.
    [Fact]
    public void A_spark_returns_from_where_its_way_ends()
    {
        if (!HitSupports) return;
        (double Lost, (double X, double Y) End) Cast(string[] with, int x, int y)
        {
            var s = WithMana(EquippedWith("Spark", with, 1, Still(x, y, Many)));
            s.Handle(PresetWorldPoe2.UseAt(First, 15, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 8);
            var flight = s.LastSparks[0].Flight;
            return (Many - s.MonsterLife(0), Poe2SparkPath.At(flight, flight.End));
        }
        var end = Cast([], 100, 100).End;
        var (x, y) = ((int)Math.Round((200 + end.X) / 2), (int)Math.Round((200 + end.Y) / 2));
        var (plain, with) = (Cast([], x, y).Lost, Cast(["Breachlord's Amalgam"], x, y).Lost);
        output.WriteLine($"ends at {end}, monster {x} {y}: {plain} {with}");
        Assert.True(with > plain);
    }

    [Fact]
    public void A_returning_projectile_turns_once_with_a_hit_list_of_its_volley_and_pierces_only_by_its_stat()
    {
        if (!HitSupports) return;
        var arrow = GemNamed("Lightning Arrow");
        var modifiers = SupportsPoe2.Modifiers(arrow, [(GemNamed("Breachlord's Amalgam"), 1)]);
        ProjectileContinuationPoe2 Of(string flag = "") => ProjectileContinuationPoe2.Of(modifiers, _ => 0, n => n == flag, () => 0);
        var volley = new VolleyHitsPoe2();
        var (a, b) = (Of().Join(volley), Of().Join(volley));
        a.Struck.Add(1);
        Assert.Equal(ProjectileContinuationPoe2.Step.Stop, a.Next(false));
        Assert.True(a.TurnBack(1));
        Assert.True(b.TurnBack(null));
        Assert.Equal([1], b.Struck);                       // the volley's second list, with the one the first turned at
        Assert.Equal(ProjectileContinuationPoe2.Step.Pierce, a.Next(false));
        Assert.Equal(ProjectileContinuationPoe2.Step.Pierce, a.Next(true));
        Assert.False(a.TurnBack(null));
        Assert.False(Of("projectiles_cannot_return").TurnBack(null));
        modifiers.Stats.Remove("returning_projectiles_always_pierce");
        var c = Of();
        Assert.True(c.TurnBack(null));
        Assert.Equal(ProjectileContinuationPoe2.Step.Stop, c.Next(false));
    }

    [Theory]
    [InlineData("Zarokh's Revolt", "Fireball", 10, 1)]
    [InlineData("Prolonged Duration III", "Flame Wall", 16, 1)]
    [InlineData("Hayoxi's Fulmination", "Enfeeble", 2, 1)]
    [InlineData("Zarokh's Refrain", "Ice Nova", 5, 1)]
    [InlineData("Burst Nova", "Fireball", 4, 1)]
    [InlineData("Breachlord's Amalgam", "Spark", 6, 3)]
    [InlineData("Hourglass", "Ice Nova", 10, 1)]
    [InlineData("Expanse", "Ice Nova", 8, 1)]
    [InlineData("Excise", "Ice Nova", 8, 1)]
    [InlineData("Execrate", "Ice Nova", 8, 1)]
    public void A_supports_own_cooldown_and_uses_hold_the_skill(string support, string skill, double seconds, int uses)
    {
        if (!HitSupports) return;
        Assert.Contains(GemNamed(support).Row, SupportsPoe2.Modifiers(GemNamed(skill), [(GemNamed(support), 1)]).Applied);
        var s = WithMana(Leveled(skill, support, 1, Still(215, 200, Many)));
        Assert.Equal(uses, s.SkillUsesLeft(First, 0.5));
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), 0.5);
        s.Handle(Release, 0.52);
        To(s, 0.53, 1.8);
        Assert.Equal(uses - 1, s.SkillUsesLeft(First, 1.8));
        Assert.Equal(uses - 1, s.SkillUsesLeft(First, 0.5 + seconds - 0.2));
        Assert.Equal(uses, s.SkillUsesLeft(First, 0.5 + seconds + 1.2));
        Assert.Null(Leveled(skill, null, 1, Still(215, 200, Many)).CooldownEnds(First));
    }

    [Fact]
    public void Tuls_Avalanche_gains_a_seal_for_two_blocks_and_echoes_for_each()
    {
        if (!HitSupports) return;
        const string support = "Tul's Avalanche";
        (int Seals, double Lost) Fight(string? with, int blocks)
        {
            var s = WithMana(Equipped("Comet", with, [], Still(215, 200, Many)));
            To(s, 0.5, 30);                                    // no seal comes with the time
            for (int n = 0; n < blocks; n++) Run(WornStats.Call(s, "Blocked", 0, 10, 30.0));
            int seals = s.Seals(First);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), 30);
            s.Handle(Release, 30.02);
            To(s, 30.03, 36);
            Assert.Equal(0, s.Seals(First));
            return (seals, Many - s.MonsterLife(0));
        }
        double one = Fight(null, 8).Lost;
        Assert.True(one > 100);
        var at = new[] { 0, 1, 2, 3, 6, 8, 11 }.Select(n => Fight(support, n)).ToList();
        output.WriteLine($"{one}: {string.Join(" ", at)}");
        Assert.Equal([0, 0, 1, 1, 3, 4, 4], at.Select(a => a.Seals));
        Assert.Equal([1, 1, 2, 2, 4, 5, 5], at.Select(a => (int)Math.Round(a.Lost / one, 1)));
        SupportProof.Of(support, "base_skill_is_sealed_skill", "base_maximum_seals_for_skill", "skill_gain_seal_every_x_hits_blocked", "skill_echoes_per_seal_broken");
    }

    [Theory]
    [InlineData("Pain Offering")]
    [InlineData("Bone Offering")]
    [InlineData("Soul Offering")]
    public void Kulemaks_Dominion_lands_a_spell_at_the_offering_too(string offering)
    {
        if (!HitSupports) return;
        const string support = "Kulemak's Dominion";
        (double At, double There) Fight(string? with, string spell, bool stands = true, bool cast = true)
        {
            var s = Equipped(offering, with, ["Skeletal Warrior", spell], Still(230, 200, Many), Still(150, 200, Many));
            To(s, 0.1, 0.5);
            s.Handle(PresetWorldPoe2.UseAt(First, 0, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 2.5);
            var offerings = (System.Collections.IList)Hidden(s, "_offerings")!;
            Assert.Single(offerings);
            offerings[0]!.GetType().GetProperty("Centre")!.SetValue(offerings[0], (150, 200));
            if (!stands) offerings.Clear();
            var (a, b) = (s.MonsterLife(0), s.MonsterLife(1));
            uint second = InstanceGemsPoe2.GemSkillId(2);
            if (cast) s.Handle(PresetWorldPoe2.UseOn(second, s.MonsterId(0), 230, 200), 2.5);
            if (cast) s.Handle(Release, 2.52);
            To(s, 2.53, 5.5);
            return (a - s.MonsterLife(0), b - s.MonsterLife(1));
        }
        double warrior = Fight(null, "Comet", cast: false).At;      // what the offered skeleton strikes meanwhile
        var (plain, with, gone, bolt) = (Fight(null, "Comet"), Fight(support, "Comet"), Fight(support, "Comet", false), Fight(support, "Fireball"));
        output.WriteLine($"{plain} {with} {gone} {bolt} warrior {warrior}");
        Assert.True(plain.At - warrior > 100);
        Assert.Equal(0, plain.There);
        Assert.Equal(plain.At, with.At);
        Assert.Equal(0.5, with.There / (with.At - warrior), 2);
        Assert.Equal(0, gone.There);                           // it stands no more
        Assert.True(bolt.At > warrior);
        Assert.Equal(0, bolt.There);                           // no area spell of the kind that echoes
        SupportProof.Of(support, "cascadeable_spells_occur_from_offering", "cascadeable_offering_support_offering_casted_spell_damage_+%_final");
    }
}
