using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class CampaignArrivalFallbackTests
{
    const ushort Source = 6;
    const string Marker = "Metadata/MiscellaneousObjects/AreaTransition_Auto";

    [Fact]
    public void An_offshore_entry_does_not_mask_another_gate_from_the_same_area()
    {
        var spawn = Poe2Areas.Arrival(Source, [new(50, 50, Source), new(150, 150, Source)],
            [], (x, y) => x >= 140 && y >= 140);
        Assert.NotNull(spawn);
        Assert.InRange(spawn.Value.X, 140, 170);
        Assert.InRange(spawn.Value.Y, 140, 170);
    }

    [Fact]
    public void A_blocked_or_too_close_marker_does_not_hide_a_valid_one()
    {
        var spawn = Poe2Areas.Arrival(Source, [new(50, 50, Source)],
            [new(Marker, null, null, 51, 50, 0), new(Marker, null, null, 65, 50, 0), new(Marker, null, null, 75, 50, 0)],
            (x, y) => (x, y) != (65, 50));
        Assert.Equal((75, 50), spawn);
    }

    [Fact]
    public void A_usable_named_entrance_stays_ahead_of_an_unnamed_or_disabled_one()
    {
        var spawn = Poe2Areas.Arrival(Source,
            [new(35, 35, Source, Way: "entrance1disabled"), new(110, 110, Source), new(205, 205, Source, Way: "entrance2")],
            [new(Marker, null, null, 230, 205, 0)], (_, _) => true);
        Assert.Equal((230, 205), spawn);
    }
}
