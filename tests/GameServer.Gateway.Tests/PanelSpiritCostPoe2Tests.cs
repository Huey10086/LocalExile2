using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Which skill records carry spirit_reservation, over every gem of the extracted data. The skill panel needs it to say
/// "Not enough Spirit"; on a skill that is used by hand it makes the client drop the action (0x141c156a0).</summary>
[Collection("Private campaign")]
public sealed class PanelSpiritCostPoe2Tests(ITestOutputHelper output)
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    static string Stage(string path) => LocalStage.Of(path);

    static int? Cost(GrantedSkillPoe2? record) =>
        record?.RecordStats?.Where(s => s.Key == InstanceSessionPoe2.SpiritReservationKey).Select(s => (int?)s.Value).SingleOrDefault();

    // ActiveSkills IsManuallyCasted: the client's own word for what a player uses by hand.
    static HashSet<string> UsedByHand()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Stage("data/poe2/client-tables/ActiveSkills.json")));
        return [.. doc.RootElement.EnumerateArray().Where(r => r.GetProperty("IsManuallyCasted").GetBoolean()).Select(r => r.GetProperty("Id").GetString()!)];
    }

    [LocalWorldFact]
    public void No_skill_used_by_hand_carries_a_Spirit_cost()
    {
        var byHand = UsedByHand();
        var table = Poe2Gems.Load(Stage(Poe2Gems.DefaultPath));
        // War Banner first: the reservation is switched in the panel, the banner is placed with a record of its own.
        var reservation = table.Gems.Single(g => g.Effect.Id == "WarBannerReservationPlayer");
        var placed = table.Triggered("WarBannerPlayer")!;
        Assert.DoesNotContain(reservation.Effect.ActiveSkill!, byHand);
        Assert.Contains(placed.Effect.ActiveSkill!, byHand);
        Assert.Equal(30, Cost(InstanceGemsPoe2.Skill(reservation, 20, 0)));
        Assert.Null(Cost(InstanceGemsPoe2.Skill(placed, 20, 0)));

        var with = new List<string>();
        int hand = 0;
        foreach (var gem in table.Gems.Where(g => g.Kind != Poe2Gems.SupportKind))
            foreach (var level in gem.Levels)
            {
                if (InstanceGemsPoe2.Skill(gem, level.GemLevel, 0) is not { } record) continue;
                bool used = byHand.Contains(gem.Effect.ActiveSkill ?? "");
                if (used) hand++;
                if (Cost(record) is not int cost) continue;
                Assert.False(used, $"{gem.Name} is used by hand and reserves {cost}");
                Assert.True(cost > 0, gem.Name);
                Assert.Equal(level.Combat!.Reservation, cost);
                if (!with.Contains(gem.Effect.Id)) with.Add(gem.Effect.Id);
            }
        output.WriteLine($"{hand} records of skills used by hand without a cost; with one: {string.Join(", ", with)}");
        Assert.True(hand > 1000);
        Assert.Contains("HeraldOfAshPlayer", with);
        Assert.Contains("WindDancerPlayer", with);
        Assert.DoesNotContain(table.Gems.Where(g => g.Effect.Is("Invocation")).Select(g => g.Effect.Id), with.Contains);
    }

    // A Spirit gem without server code reserves nothing and does nothing: its record names no cost, so the panel promises none.
    [LocalWorldFact]
    public void A_Spirit_gem_the_server_does_not_play_shows_no_cost()
    {
        var table = Poe2Gems.Load(Stage(Poe2Gems.DefaultPath));
        var without = table.Gems.Where(g => g.Kind == Poe2Gems.SpiritKind && Poe2SkillKinds.Of(g.Effect.Id) is null).ToList();
        output.WriteLine($"{without.Count}: {string.Join(", ", without.Select(g => g.Name))}");
        Assert.All(without, g => Assert.All(g.Levels, l => Assert.Null(Cost(InstanceGemsPoe2.Skill(g, l.GemLevel, 0)))));
    }

    [LocalWorldFact]
    public void The_cost_in_the_record_is_what_the_server_takes()
    {
        var table = Poe2Gems.Load(Stage(Poe2Gems.DefaultPath));
        var buffs = Poe2Buffs.Load(Stage(Poe2Buffs.DefaultPath));
        foreach (var gem in table.Gems.Where(g => Cost(InstanceGemsPoe2.Skill(g, 20, 0)) is > 0))
        {
            int[] gems = [Poe2Gems.Encode(gem.Row, 20, 0)];
            var skills = InstanceGemsPoe2.Skills(table, gems);
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, Skills: [.. skills], Stats: [(InstanceSessionPoe2.SpiritKey, 1000)]),
                gems: gems, gemTable: table, random: new Random(1), levelStarts: [.. Enumerable.Repeat(0u, 90)]) { Buffs = buffs };
            s.BonusPlayerStats["global_no_attribute_requirements"] = 1;   // a gem goes on only for one who meets its requirements
            s.Handle(Convert.FromHexString("009A000000000000000000"), -InstanceSessionPoe2.ArrivalSeconds);
            _ = s.Tick(0.1).Concat(s.Tick(0.7)).ToList();
            Assert.Equal((gem.Name, (int?)s.SpiritReserved), (gem.Name, Cost(skills[0])));
        }
    }
}
