using System.Buffers.Binary;
using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Every skill gem of the extracted data that reserves Spirit (heralds, banners, minions, auras, meta gems), switched
/// on in turn. Build 27491293 drops each action of a player whose own stats hold a skill's cost: its cost check 0x141c156a0
/// reads the reservations there and finds no Spirit pool for the skill.</summary>
[Collection("Private campaign")]
public sealed class SpiritReservationPoe2Tests(ITestOutputHelper output)
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    // What the cost check reads.
    static readonly string[] SkillCosts = ["mana_reservation", "mana_reservation_permyriad", "life_reservation", "life_reservation_permyriad",
        "spirit_reservation", "spirit_reservation_permyriad", "additional_spirit_reservation"];

    static string Stage(string path) => LocalStage.Of(path);

    static Dictionary<string, uint> StatKeys()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Stage("data/poe2/client-tables/Stats.json")));
        return doc.RootElement.EnumerateArray().ToDictionary(r => r.GetProperty("Id").GetString()!, r => r.GetProperty("_row").GetUInt32() + 1);
    }

    // The player's stats among the messages (InstanceCombatPoe2.StatsUpdate); a key's compact form reads as a signed one of its length.
    static IEnumerable<(uint Key, int Value)> PlayerStats(InstanceSessionPoe2 s, IEnumerable<byte[]> messages)
    {
        foreach (var m in messages)
        {
            if (BinaryPrimitives.ReadUInt16BigEndian(m) != InstanceCombatPoe2.StatsUpdateId || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != s.PlayerId) continue;
            int at = 14;
            int Next(bool signed)
            {
                int bits = m[at] switch { < 0x80 => 7, < 0xc0 => 14, < 0xe0 => 21, < 0xf0 => 28, _ => 32 };
                Assert.True(InstanceMovementPoe2.TryReadCompactInt(m, ref at, out int v));
                return signed || bits == 32 ? v : v & (1 << bits) - 1;
            }
            for (int n = Next(false); n > 0; n--) yield return ((uint)Next(false), Next(true));
            Assert.Equal(m.Length, at);
        }
    }

    [LocalWorldFact]
    public void No_skill_that_reserves_Spirit_puts_a_skills_cost_on_the_player()
    {
        var keys = StatKeys();
        Assert.Equal(keys["spirit"], InstanceSessionPoe2.SpiritKey);
        Assert.Equal(keys["spirit_reserved"], InstanceSessionPoe2.SpiritReservedKey);
        Assert.Equal(keys["spirit_reservation"], InstanceSessionPoe2.SpiritReservationKey);
        var costs = SkillCosts.ToDictionary(n => keys[n]);
        var table = Poe2Gems.Load(Stage(Poe2Gems.DefaultPath));
        var buffs = Poe2Buffs.Load(Stage(Poe2Buffs.DefaultPath));
        var reserving = table.Gems.Where(g => g.Levels.Any(l => l.Combat?.Reservation > 0)).ToList();
        var on = new List<string>();
        foreach (var gem in reserving)
        {
            int level = gem.Levels.First(l => l.Combat?.Reservation > 0).GemLevel;
            int[] gems = [Poe2Gems.Encode(gem.Row, level, 0)];
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, Skills: [.. InstanceGemsPoe2.Skills(table, gems)],
                Stats: [(InstanceSessionPoe2.SpiritKey, 1000)]), gems: gems, gemTable: table, random: new Random(1)) { Buffs = buffs };
            s.Handle(Convert.FromHexString("009A000000000000000000"), -InstanceSessionPoe2.ArrivalSeconds);
            var sent = PlayerStats(s, s.Tick(0.1).Concat(s.Tick(0.7))).ToList();
            Assert.True(sent.All(x => !costs.ContainsKey(x.Key)), $"{gem.Name}: " + string.Join(", ", sent.Where(x => costs.ContainsKey(x.Key)).Select(x => $"{costs[x.Key]} {x.Value}")));
            if (s.ActivePersistent.Count == 0) continue;     // not handled by the server
            on.Add(gem.Effect.Id);
            Assert.Contains((keys["spirit_reserved"], s.SpiritReserved), sent);
        }
        output.WriteLine($"{reserving.Count} gems reserve Spirit, {on.Count} switched on: {string.Join(", ", on)}");
        Assert.Contains("HeraldOfThunderPlayer", on);
    }
}
