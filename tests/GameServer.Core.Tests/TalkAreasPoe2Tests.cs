using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>NPCTalk's WorldArea1 (141 rows): a dialogue row of some areas only.</summary>
public class TalkAreasPoe2Tests
{
    [Fact]
    public void A_dialogue_row_of_one_area_is_offered_there_only()
    {
        var row = JsonSerializer.Deserialize<NpcTalk>("""{"index":1,"category":"Quests","areas":["G4_3_2"]}""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var none = new HashSet<string>();
        Assert.True(row.Available(none, "G4_3_2"));
        Assert.False(row.Available(none, "G4_7"));
        Assert.True((row with { Areas = null }).Available(none, "G4_7"));
    }
}
