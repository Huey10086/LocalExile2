using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the client draws only when it is told of it (InstanceSessionPoe2.DjinnLooks.cs), read as its code reads it, to the last byte.</summary>
public class DjinnLooksPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    const int Kelari = 13289, Ruzhan = 34207, Gambit = 64591;
    const string Knives = "CommandSandDjinnKnifeThrowPlayer", Runes = "CommandFireDjinnFireRunesPlayer";

    /// <summary>A message as the client's readers take it: the numbers of the message big-endian, an action's own data raw and little-endian.
    /// A read past the end throws there too, and what is left over is a field we have and it has not.</summary>
    sealed class Reader(byte[] message)
    {
        int _at = 2;
        ReadOnlySpan<byte> Next(int n)
        {
            Assert.True(_at + n <= message.Length, $"{n} bytes at {_at} of {Convert.ToHexString(message)}");
            return message.AsSpan((_at += n) - n, n);
        }
        public byte U8() => Next(1)[0];
        public ushort U16() => BinaryPrimitives.ReadUInt16BigEndian(Next(2));
        public uint U32() => BinaryPrimitives.ReadUInt32BigEndian(Next(4));
        public uint Raw() => BinaryPrimitives.ReadUInt32LittleEndian(Next(4));
        // 0x1408746f0, for numbers of up to 14 bits.
        public int CompactInt()
        {
            uint first = U8(), v = first < 0x80 ? first : first < 0xc0 ? (first & 0x3f) << 8 | U8() : throw new InvalidOperationException("a larger compact number");
            return (int)v;
        }
        public int Left => message.Length - _at;
        public void End() => Assert.Equal(0, Left);
    }

    static int Id(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);

    // S→C 0x1fb (0x14246c530): who, the action, the skill, the sequence, the clone, and the length of its data.
    static (uint Actor, uint Skill, ushort Sequence, byte Clone, Reader Data) Detached(byte[] m, ushort action)
    {
        var r = new Reader(m);
        uint actor = r.U32();
        r.U32(); r.U8(); r.U16();
        Assert.Equal(action, r.U16());
        var (skill, sequence, clone) = (r.U32(), r.U16(), r.U8());
        Assert.Equal(r.U16(), r.Left);
        return (actor, skill, sequence, clone, r);
    }

    sealed class Half() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    static InstanceSessionPoe2 World(int[] nodes, params (int X, int Y)[] monsters) => World(true, nodes, monsters);

    static InstanceSessionPoe2 World(bool shown, int[] nodes, params (int X, int Y)[] monsters)
    {
        var s = PresetWorldPoe2.WithTree(CharacterClass.Sorceress, [Poe2Passives.EncodeAscendancy(3), .. nodes], 90, monsters:
            [.. monsters.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
                new MonsterObjectPoe2(m.X, m.Y, 100_000_000, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) })]);
        (s.CombatRules, s.CombatRandom, s.BonusSpirit) = (true, new Half(), 2000);
        s.FireRunesShown = s.DjinnKnivesShown = s.FloatingSwordsShown = s.DjinnCoinsShown = shown;
        s.Arrange("mana", 0.01, "on");
        Play(s, 0.1, 2);
        return s;
    }

    static List<(double At, byte[] Message)> Play(InstanceSessionPoe2 s, double from, double to)
    {
        var sent = new List<(double, byte[])>();
        for (double t = from; t < to; t += 0.01) sent.AddRange(s.Tick(t).Select(m => (t, m)));
        return sent;
    }

    static List<(double At, byte[] Message)> Command(InstanceSessionPoe2 s, string effect, int dx, double seconds)
    {
        s.Handle(PresetWorldPoe2.UseAt((uint)WornStats.Call(s, "SocketedSkill", effect)!, dx, 0), 2);
        s.Handle(Convert.FromHexString("01AC00"), 2.001);
        return Play(s, 2.01, 2 + seconds);
    }

    static uint SecondSkill(InstanceSessionPoe2 s, string effect)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        object Of(object from, string name) => from.GetType().GetField(name, Any)?.GetValue(from) ?? from.GetType().GetProperty(name, Any)!.GetValue(from)!;
        foreach (object hand in (System.Collections.IEnumerable)WornStats.Call(s, "SecondSkills")!)
            if ((string)Of(Of(hand, "Rule"), "Effect") == effect) return (uint)Of(hand, "Id");
        throw new InvalidOperationException(effect);
    }

    static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    [Fact]
    public void The_client_is_told_of_none_of_them_with_the_switches_off()
    {
        if (!Ready) return;
        var s = World(false, [Ruzhan, Gambit]);
        var sent = Command(s, Runes, 40, 4);
        Assert.Equal(8, s.FireRunes.Count);
        Assert.DoesNotContain(sent, m => Id(m.Message) is InstanceSkillsPoe2.DetachedActionId);
        Assert.Empty(Coins(s, sent));
    }

    // The coin manager's messages as the client reads them: 0x141ad4ea0 as the task comes, 0x141ad5190 for an update; every number raw.
    static List<(double At, uint Op, uint Key, uint Art, uint Djinn, bool Whole)> Coins(InstanceSessionPoe2 s, IEnumerable<(double At, byte[] Message)> sent)
    {
        var told = new List<(double, uint, uint, uint, uint, bool)>();
        foreach (var (at, m) in sent.Where(m => Id(m.Message) is 0x2ff or 0x300))
        {
            var r = new Reader(m);
            uint who = r.U32();
            r.U32(); r.U8(); r.U16();
            if (r.U16() != 0x8d78) continue;
            Assert.Equal(s.PlayerId, who);
            Assert.Equal(r.U16(), r.Left);
            if (Id(m) == 0x2ff) { Assert.Equal(0, r.U8()); r.End(); told.Add((at, uint.MaxValue, 0, 0, 0, false)); continue; }
            uint op = r.Raw(), key = r.Raw();
            Assert.Contains(op, new uint[] { 0, 2, 3 });
            var coin = op == 0 ? (r.Raw(), r.Raw(), r.U8() == 1) : (0u, 0u, false);
            r.End();
            told.Add((at, op, key, coin.Item1, coin.Item2, coin.Item3));
        }
        return told;
    }

    [Fact]
    public void Each_djinn_is_a_coin_of_its_own_until_it_acts_and_again_after()
    {
        if (!Ready) return;
        // The heads' HASH32 (0x141ad4460: a row of Data/Balance/MiscAnimated).
        foreach (var (node, order, art) in new[] { (Ruzhan, "CommandFireDjinnLivingBombPlayer", 2151751219u), (Kelari, Knives, 2953339458u) })
        {
            var s = World(false, [node], (220, 200));
            Assert.Empty(Coins(s, Play(s, 0.2, 0.4)));
            s.DjinnCoinsShown = true;
            var first = Coins(s, Play(s, 0.4, 2));
            Assert.Equal(2, first.Count);
            Assert.Equal(uint.MaxValue, first[0].Op);
            var coin = first[1];
            Assert.Equal((0u, art, true), (coin.Op, coin.Art, coin.Whole));

            // Nothing as it acts, which the client sees itself; whole again as the action ends.
            s.Handle(PresetWorldPoe2.UseAt(SecondSkill(s, order), 20, 0), 2);
            s.Handle(Convert.FromHexString("01AC00"), 2.001);
            var sent = Play(s, 2.01, 6);
            double begun = sent.First(m => Id(m.Message) == 0x1c8 && BinaryPrimitives.ReadUInt32BigEndian(m.Message.AsSpan(2)) == coin.Djinn).At;
            var back = Assert.Single(Coins(s, sent));
            Assert.Equal((3u, coin.Key), (back.Op, back.Key));
            Assert.InRange(back.At - begun, 0.2, 3);

            // In its coin it comes along without a walk.
            Assert.True(s.Arrange("tp", 6, "230", "200").Result.Ok);
            var after = Play(s, 6.01, 8);
            Assert.DoesNotContain(after, m => Id(m.Message) == Id(InstanceMovementPoe2.DirectionMoveEcho(1, 0, 0, 0, 0)) && BinaryPrimitives.ReadUInt32BigEndian(m.Message.AsSpan(2)) == coin.Djinn);
            Assert.Contains(after, m => Id(m.Message) == Id(InstanceMovementPoe2.Teleport(1, 0, 0)) && BinaryPrimitives.ReadUInt32BigEndian(m.Message.AsSpan(2)) == coin.Djinn);
            Assert.Empty(Coins(s, after));

            s.DjinnCoinsShown = false;
            var gone = Assert.Single(Coins(s, Play(s, 8, 8.2)));
            Assert.Equal((2u, coin.Key), (gone.Op, gone.Key));
        }
    }

    [Fact]
    public void The_messages_of_the_coins_are_what_the_client_reads()
    {
        string Tail(byte[] m) => Convert.ToHexString(m.AsSpan(17));
        Assert.Equal("00", Tail(InstanceTasksPoe2.AddDjinnCoins(7)));
        Assert.Equal("00000000" + "05000000" + "1060D3EA" + "09000000" + "01", Tail(InstanceTasksPoe2.AddDjinnCoin(7, 5, 3939721232, 9, true)));
        Assert.Equal("02000000" + "05000000", Tail(InstanceTasksPoe2.DropDjinnCoin(7, 5)));
        Assert.Equal("03000000" + "05000000", Tail(InstanceTasksPoe2.FormDjinnCoin(7, 5)));
    }

    [Fact]
    public void The_wave_of_runes_is_told_once_and_they_lie_where_the_client_rolls_them()
    {
        if (!Ready) return;
        var s = World([Ruzhan, Gambit]);
        s.FireRunesShown = true;
        var sent = Command(s, Runes, 40, 4);
        var (_, wave) = Assert.Single(sent, m => Id(m.Message) == InstanceSkillsPoe2.DetachedActionId);
        var (actor, skill, sequence, clone, data) = Detached(wave, 52117);
        // 0x141771d90
        (int X, int Y) at = ((int)data.Raw(), (int)data.Raw());
        uint projectile = data.Raw(), each = data.Raw(), over = data.Raw(), projectiles = data.Raw();
        data.End();
        Assert.Equal((240, 200), at);
        Assert.Equal((0u, 8u, 0u, 1u), (projectile, each, over, projectiles));
        // It is the action the client has: the djinn's, of that skill and that sequence.
        Assert.Contains(sent, m => Id(m.Message) == 0x1c8 && BinaryPrimitives.ReadUInt32BigEndian(m.Message.AsSpan(2)) == actor);
        Assert.Equal(InstanceSkillsPoe2.FirstDetachedClone, clone);
        var places = InstanceSessionPoe2.RunePlaces(new(sequence, clone, actor, 0, 0, 0, 0, 0), at, 8, 8, 50, (_, _) => 255, (_, _) => 255);
        Assert.Equal(places.Select(p => p.At), s.FireRunes);
        Assert.NotEqual(0u, skill);
    }

    [Fact]
    public void A_rune_arms_before_an_enemy_sets_it_off()
    {
        if (!Ready) return;
        var s = World([Ruzhan, Gambit], (240, 200));     // where the sword lands, the first rune's place
        s.FireRunesShown = true;
        var sent = new List<(double At, byte[] Message)>();
        s.Handle(PresetWorldPoe2.UseAt((uint)WornStats.Call(s, "SocketedSkill", Runes)!, 40, 0), 2);
        double landed = 0, off = 0;
        for (double t = 2.01; t < 6 && off == 0; t += 0.01)
        {
            if (s.Tick(t).Any(m => Id(m) == InstanceSkillsPoe2.DetachedActionId)) landed = t;
            if (landed > 0 && !s.FireRunes.Contains((240, 200))) off = t;
        }
        Assert.NotEqual(0, landed);
        Assert.InRange(off - landed, 0.24, 0.3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(77)]
    [InlineData(4000)]
    public void Runes_keep_apart_and_stay_where_there_is_room(int sequence)
    {
        Poe2TinyMt Roll() => new((uint)sequence, 2, 5, 0, 0, 0, 0, 0);
        (int X, int Y) aim = (300, 300);
        var open = InstanceSessionPoe2.RunePlaces(Roll(), aim, 8, 8, 50, (_, _) => 255, (_, _) => 255);
        Assert.Equal((aim, 0d), open[0]);
        Assert.InRange(open.Count, 6, 8);
        for (int i = 0; i < open.Count; i++)
        {
            Assert.InRange(Far(aim, open[i].At), 0, 51);
            Assert.Equal(Far(aim, open[i].At) * 0.5 / 50, open[i].Delay, 9);
            for (int j = 0; j < i; j++) Assert.True(Far(open[i].At, open[j].At) >= 8);
        }
        // A wall that is narrow already ten cells off: a way that meets it ends before it.
        int Wide(int x, int y) => x < 310 ? 255 : 4;
        Assert.All(InstanceSessionPoe2.RunePlaces(Roll(), aim, 8, 8, 50, Wide, Wide), p => Assert.True(p.At.X < 310));
        // No room anywhere: only the first.
        Assert.Single(InstanceSessionPoe2.RunePlaces(Roll(), aim, 8, 8, 50, (_, _) => 255, (_, _) => 4));
    }

    [Fact]
    public void Kelaris_knives_are_told_with_their_cells_and_burst_when_they_say()
    {
        if (!Ready) return;
        var s = World([Kelari], (220, 200));
        s.DjinnKnivesShown = true;
        s.Handle(PresetWorldPoe2.UseAt(SecondSkill(s, Knives), 20, 0), 2);
        s.Handle(Convert.FromHexString("01AC00"), 2.001);
        var sent = Play(s, 2.01, 5);
        var (told, volley) = Assert.Single(sent, m => Id(m.Message) == InstanceSkillsPoe2.DetachedActionId);
        var (_, _, _, clone, data) = Detached(volley, 59265);
        Assert.Equal(InstanceSkillsPoe2.FirstDetachedClone, clone);
        // 0x141f62c20, and each knife 0x1417722a0
        Assert.InRange(Far(((int)data.Raw(), (int)data.Raw()), (200, 200)), 0, 40);
        Assert.Equal(12u, data.Raw());
        for (int k = 0; k < 12; k++)
        {
            Assert.InRange(Far(((int)data.Raw(), (int)data.Raw()), (220, 200)), 0, InstanceSessionPoe2.AreaCells(30) + 1);
            Assert.Equal((float)InstanceSessionPoe2.KnifeEruptSeconds, BitConverter.UInt32BitsToSingle(data.Raw()));
        }
        data.End();
        Assert.InRange(told, 2.1, 4);
        Assert.True(s.MonsterLife(0) < 100_000_000);
    }

    [Fact]
    public void Each_new_sword_is_told_with_the_clone_that_keeps_them()
    {
        if (!Ready) return;
        List<SavedGem> gems = [new(Gem("EarthrendPlayer"), 1, 0), new(Gem("ChannelledBloodiedBladePlayer"), 1, 1), new(Gem("SeethingMetalReservationPlayer"), 1, 2)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Duelist, gems, []);
        s.FloatingSwordsShown = true;
        s.Arrange("mana", 0.01, "on");
        void Blade(double t) => WornStats.Call(s, "TriggerBlade", InstanceGemsPoe2.GemSkillId(0), "EarthrendPlayer", (230, 200), t);
        List<(double At, ushort Sequence, uint Keeper, uint Clone, uint More)> Told(IEnumerable<(double At, byte[] Message)> sent)
        {
            var told = new List<(double, ushort, uint, uint, uint)>();
            foreach (var (at, m) in sent.Where(m => Id(m.Message) == InstanceSkillsPoe2.TriggeredActionId))
            {
                // 0x142462da0, and the block of flag 0x200 0x141d87d50
                var r = new Reader(m);
                Assert.Equal(s.PlayerId, r.U32());
                r.U32(); r.U8(); r.U16();
                r.U32();
                var (sequence, flags) = (r.U16(), r.U16());
                r.U32();
                if ((flags & 0x200) == 0) continue;       // another skill's
                Assert.Equal(0, flags & (0x20 | 0x2000));
                Assert.Equal((0x80, 0, 4), ((int)r.U8(), (int)r.U8(), (int)r.U8()));
                var (keeper, clone, more, ring) = (r.Raw(), r.Raw(), r.Raw(), r.Raw());
                Assert.Equal(0u, ring);
                Assert.Equal((200, 200), (r.CompactInt(), r.CompactInt()));
                r.End();
                told.Add((at, sequence, keeper, clone, more));
            }
            return told;
        }
        Blade(1);
        var first = Assert.Single(Told(Play(s, 1, 3.5)));
        Assert.Equal((0u, 0u, 1u), (first.Keeper, first.Clone, first.More));
        Blade(3.5);
        var second = Assert.Single(Told(Play(s, 3.5, 6)));
        Assert.Equal((first.Sequence, 2u, 1u), (second.Keeper, second.Clone, second.More));
        Assert.Equal(2, s.FloatingSwords);

        // Each goes after its own twelve seconds; with the last one goes the clone that kept them.
        Play(s, 6, first.At + 12.1);
        Assert.Equal(1, s.FloatingSwords);
        Play(s, first.At + 12.1, second.At + 12.1);
        Assert.Equal(0, s.FloatingSwords);
        Blade(second.At + 12.1);
        var third = Assert.Single(Told(Play(s, second.At + 12.1, second.At + 15)));
        Assert.Equal((0u, 0u, 1u), (third.Keeper, third.Clone, third.More));
    }

    static uint Gem(string effect) => PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect).Hash;
}
