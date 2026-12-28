using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>How long a lit checkpoint stays lit. The source is a tester's own play of the official game (reported 2026-12-25):
/// for a while, as they think until the instance resets; closing the game and starting it again resets all of them.</summary>
public class LitCheckpointsPoe2Tests
{
    const ushort Clearfell = 0x9875, Grelwood = 0xcf6a, Camp = 0x3f70;

    [Fact]
    public void They_stay_lit_in_the_live_instance_and_a_new_one_starts_unlit()
    {
        var memory = new Poe2LitCheckpoints();
        var first = memory.Enter("Lighter", Clearfell, 7, login: false);
        Assert.Null(first.Before);
        first.Keep([0]);
        first.Keep([0, 2]);

        Assert.Null(memory.Enter("Lighter", Camp, 1, login: false).Before);
        Assert.Equal([0, 2], memory.Enter("Lighter", Clearfell, 7, login: false).Before);   // back, also after a death
        Assert.Null(memory.Enter("Lighter", Clearfell, 8, login: false).Before);
        Assert.Null(memory.Enter("Other", Clearfell, 7, login: false).Before);
    }

    [Fact]
    public void A_login_forgets_all_of_them_even_in_a_live_instance()
    {
        var memory = new Poe2LitCheckpoints();
        memory.Enter("Lighter", Clearfell, 7, login: false).Keep([0, 2]);
        memory.Enter("Lighter", Grelwood, 9, login: false).Keep([1]);
        var other = memory.Enter("Other", Clearfell, 7, login: false);
        other.Keep([3]);

        Assert.Null(memory.Enter("lighter", Clearfell, 7, login: true).Before);
        Assert.Null(memory.Enter("Lighter", Grelwood, 9, login: false).Before);
        Assert.Equal([3], memory.Enter("Other", Clearfell, 7, login: false).Before);
    }

    [Fact]
    public void A_session_from_before_the_login_lights_nothing_after_it()
    {
        var memory = new Poe2LitCheckpoints();
        var old = memory.Enter("Lighter", Clearfell, 7, login: true);
        var now = memory.Enter("Lighter", Clearfell, 7, login: true);
        now.Keep([1]);
        old.Keep([0, 2]);
        Assert.Equal([1], memory.Enter("Lighter", Clearfell, 7, login: false).Before);
    }
}
