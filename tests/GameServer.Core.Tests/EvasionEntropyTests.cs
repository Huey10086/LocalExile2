using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class EvasionEntropyTests
{
    sealed class Draws(params int[] values) : SteadyRandom
    {
        public int Calls;
        public override int Next(int maxValue)
        {
            Assert.Equal(100, maxValue);
            Assert.True(Calls < values.Length, "Unexpected accuracy draw");
            return values[Calls++];
        }
    }

    [Fact]
    public void Attacks_share_the_defenders_sequence_without_a_random_draw_per_attack()
    {
        var random = new Draws(0);
        var state = new EvasionEntropy();
        Assert.False(state.Hits(40, 0, random));
        Assert.True(state.Hits(70, 1, random));
        Assert.Equal(10, state.Value);
        Assert.False(state.Hits(40, 2, random));
        Assert.True(state.Hits(70, 3, random));
        Assert.Equal(20, state.Value);
        Assert.Equal(1, random.Calls);
    }

    [Theory]
    [InlineData(3.33, false, 1)]
    [InlineData(3.331, true, 2)]
    [InlineData(-1, true, 2)]
    public void Only_inactivity_or_a_restarted_clock_resets_the_sequence(double later, bool hit, int calls)
    {
        var random = new Draws(0, 99);
        var state = new EvasionEntropy();
        Assert.False(state.Hits(5, 0, random));
        Assert.Equal(hit, state.Hits(5, later, random));
        Assert.Equal(calls, random.Calls);
    }

    // Recorded on the official server, 28 Dec, 1.0.1: monsters' attacks on a player more than 3.4 s after the one before (object id of the player, sequence of
    // the action, chance by the client's formula). 134 of all 147 come out as recorded, 14 of the 21 evaded ones among them; with starts drawn at random
    // 101 to 112 and 3 to 6. The others, not explained: 6 evaded ones far above 100, 6 landed ones and 1 evaded one near it.
    [Theory]
    [InlineData(548, 33129, 81, false)] [InlineData(1036, 33370, 72, false)] [InlineData(452, 33235, 76, false)] [InlineData(803, 33064, 76, false)]
    [InlineData(457, 32914, 76, false)] [InlineData(1280, 34619, 63, false)] [InlineData(2156, 33305, 63, false)]
    [InlineData(220, 32903, 86, true)] [InlineData(687, 33099, 78, true)] [InlineData(879, 33695, 72, true)] [InlineData(752, 33446, 71, true)]
    [InlineData(337, 34335, 78, true)] [InlineData(1280, 33338, 63, true)] [InlineData(1135, 33544, 65, true)]
    public void A_new_count_starts_with_the_client_s_number(int target, int sequence, int chance, bool lands) =>
        Assert.Equal(lands, new EvasionEntropy().Hits(chance, 0, new Draws(), EvasionEntropy.ClientStart((uint)target, (ushort)sequence)));

    [Fact]
    public void Critical_confirmation_uses_an_independent_draw_and_never_advances_entropy()
    {
        var random = new Draws(99, 49, 50);
        var state = new EvasionEntropy();
        Assert.True(state.Hits(50, 0, random));
        Assert.Equal(49, state.Value);
        Assert.True(EvasionEntropy.ConfirmsCritical(50, random));
        Assert.False(EvasionEntropy.ConfirmsCritical(50, random));
        Assert.Equal(49, state.Value);
        Assert.Equal(0, state.LastAt);
        Assert.True(EvasionEntropy.ConfirmsCritical(100, random));
        Assert.Equal(3, random.Calls);
    }

    [Fact]
    public void Separate_defenders_have_separate_sequences()
    {
        var random = new Draws(99, 0);
        var first = new EvasionEntropy();
        var second = new EvasionEntropy();
        Assert.True(first.Hits(50, 0, random));
        Assert.False(second.Hits(50, 0, random));
        Assert.False(first.Hits(50, 1, random));
        Assert.True(second.Hits(50, 1, random));
        Assert.Equal(2, random.Calls);
    }

    [Fact]
    public void A_certain_hit_between_two_unlikely_ones_changes_nothing_for_them()
    {
        for (int start = 0; start < 100; start++)
        {
            var (with, without) = (new Draws(start), new Draws(start));
            var (a, b) = (new EvasionEntropy(), new EvasionEntropy());
            bool[] hits = [a.Hits(40, 0, with), a.Hits(100, 1, with), a.Hits(40, 2, with)];
            bool[] plain = [b.Hits(40, 0, without), b.Hits(40, 2, without)];
            Assert.Equal([plain[0], true, plain[1]], hits);
            Assert.Equal(b.Value, a.Value);
            Assert.Equal((1, 1), (with.Calls, without.Calls));
        }
    }
}
