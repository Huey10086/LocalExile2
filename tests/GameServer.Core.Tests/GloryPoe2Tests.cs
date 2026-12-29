using GameServer.Core.Protocol.Instance;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>War Banner's Glory: who gives how much, what the client is told, and the gem's second skill on the bar
/// (InstanceSessionPoe2.Glory.cs).</summary>
[Collection(SharedState.Name)]
public class GloryPoe2Tests(ITestOutputHelper output)
{
    static readonly byte[] Release = Convert.FromHexString("01AC00");
    const int Life = int.MaxValue / 200;

    static uint Reservation => PresetWorldPoe2.Skill("War Banner");
    static uint Banner => Reservation | 1u << 12;
    static bool Ready => PresetWorldPoe2.Ready && PresetWorldPoe2.Gems.Triggered("WarBannerPlayer") is not null;
    static bool Is(byte[] m, ushort id) => m[0] == id >> 8 && m[1] == (byte)id;

    // The amounts of update 0 for the banner.
    static IEnumerable<int> Told(IEnumerable<byte[]> sent, uint player) => sent
        .Where(m => InstanceTasksPoe2.SetGlory(player, Banner, 0, true) is var like && m.Length == like.Length
            && m.AsSpan(0, m.Length - 8).SequenceEqual(like.AsSpan(0, m.Length - 8)))
        .Select(m => BitConverter.ToInt32(m, m.Length - 8));

    static List<byte[]> Shoot(InstanceSessionPoe2 s, int x, double from, double to)
    {
        var sent = new List<byte[]>();
        for (double t = from; t < to; t += 0.55)
        {
            sent.AddRange(s.Handle(PresetWorldPoe2.UseOn(PresetWorldPoe2.Skill("Bow Shot"), s.MonsterId(0), x, 200), t));
            sent.AddRange(s.Handle(Release, t + 0.01));
            for (double u = t + 0.02; u < t + 0.55; u += 0.02) sent.AddRange(s.Tick(u));
        }
        return sent;
    }

    [Fact]
    public void The_messages_are_the_clients_layout()
    {
        // Registry 0x1419442d0 (0xb6a6); update 0x141ac2720: kind, count, then skill, hundredths and how it came, raw.
        Assert.EndsWith("B6A6" + "0011" + "00000000" + "01" + "12110000" + "E8030000" + "00000000", Convert.ToHexString(InstanceTasksPoe2.SetGlory(0x1000, 0x1112, 1000, true)));
        Assert.EndsWith("01000000", Convert.ToHexString(InstanceTasksPoe2.SetGlory(0x1000, 0x1112, 1000, false)));
        Assert.EndsWith("B6A6" + "0009" + "01000000" + "01" + "12110000", Convert.ToHexString(InstanceTasksPoe2.KeepGlory(0x1000, 0x1112)));
        Assert.EndsWith("B6A6" + "0001" + "00", Convert.ToHexString(InstanceTasksPoe2.AddGlory(0x1000)));
    }

    [Fact]
    public void A_saved_bar_keeps_a_gems_second_skill()
    {
        uint id = InstanceGemsPoe2.FurtherSkillId(9);
        Assert.True(InstanceGemsPoe2.IsFurtherSkill(id));
        Assert.False(InstanceGemsPoe2.IsFurtherSkill(InstanceGemsPoe2.GemSkillId(9)));
        Assert.Equal(id, InstanceSessionPoe2.LoadedSkillId(InstanceSessionPoe2.SavedSkillId(id)));
        Assert.NotEqual(InstanceSessionPoe2.SavedSkillId(id), InstanceSessionPoe2.SavedSkillId(InstanceGemsPoe2.GemSkillId(9)));
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 1)]
    [InlineData(MonsterRarity.Magic, 2)]
    [InlineData(MonsterRarity.Rare, 5)]
    [InlineData(MonsterRarity.Unique, 10)]    // Power 20, half from uniques
    public void A_hit_gives_the_monsters_power_once_every_half_second(MonsterRarity rarity, int each)
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, rarity, (225, 200));
        var told = Told(Shoot(s, 225, 1, 4), s.PlayerId).ToList();
        output.WriteLine($"{rarity}: {s.Glory} after 3 s; told {string.Join(" ", told)}");
        Assert.InRange(s.Glory, each * 3, each * 7);
        Assert.Equal(s.Glory * 100, told[^1]);
        // The same amount goes out again after a change of the skills, which may set the client's to 0.
        var amounts = told.Distinct().ToList();
        Assert.All(amounts.Zip(amounts.Skip(1)), p => Assert.Equal(each * 100, p.Second - p.First));
    }

    // "Banner Skills have {0}% increased Glory generation": ten a hit from a unique.
    [Fact]
    public void Banners_generate_more_glory_by_the_players_increase()
    {
        if (!Ready) return;
        double First(int value)
        {
            var s = PresetWorldPoe2.InWorld(Life, MonsterRarity.Unique, (225, 200));
            s.BonusPlayerStats["glory_generation_+%_for_banners"] = value;
            s.Tick(0.5);
            WornStats.Call(s, "GainGlory", 0, 1.0);
            return s.Glory;
        }
        Assert.Equal(10, First(0), 6);
        Assert.Equal(11.5, First(15), 6);
    }

    [Fact]
    public void The_client_gets_the_skill_with_its_need_and_the_amount_again_after_it()
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, MonsterRarity.Unique, (225, 200));
        var record = s.PlayerSkills.Single(k => k.Id == Banner);
        // The client drops the use of a skill whose own record reserves Spirit (0x141c156a0): only the switched one says so.
        Assert.DoesNotContain(record.RecordStats!, x => x.Key == InstanceSessionPoe2.SpiritReservationKey);
        Assert.Contains(s.PlayerSkills.Single(k => k.Id == Reservation).RecordStats!, x => x.Key == InstanceSessionPoe2.SpiritReservationKey && x.Value >= 30);
        Assert.Contains((InstanceGemsPoe2.GloryRequiredStat, 100), record.SkillStats!);
        Assert.Contains((InstanceGemsPoe2.GloryMaximumStat, 100), record.SkillStats!);
        // The bar of a save that has the reservation on it gets the skill that is used by hand.
        Assert.Contains(Banner, s.SkillBar.Values);
        Assert.DoesNotContain(Reservation, s.SkillBar.Values);

        var first = s.Tick(0.5);
        Assert.Single(first, m => m.AsSpan().SequenceEqual(InstanceTasksPoe2.AddGlory(s.PlayerId)));
        Assert.Equal([0], Told(first, s.PlayerId));
        Assert.Empty(s.Handle(PresetWorldPoe2.UseAt(Banner, 0, 0), 0.6));      // refused, as in the client

        Shoot(s, 225, 1, 9);
        Assert.Equal(100, s.Glory);
        Assert.Contains(s.Handle(PresetWorldPoe2.UseAt(Banner, 0, 0), 9.6), m => Is(m, InstanceSkillsPoe2.ActionStartedId));
        Assert.NotNull(s.WarBanner);
        Assert.Contains(0, Told(s.Tick(9.7), s.PlayerId));
    }

    [Fact]
    public void Full_Glory_readies_a_banner()
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, MonsterRarity.Unique, (225, 200));
        s.Tick(0.5);
        Assert.Empty(s.Handle(PresetWorldPoe2.UseAt(Banner, 0, 0), 0.6));
        s.FillGlory(0.7);
        Assert.Equal(100, s.Glory);
        s.Handle(PresetWorldPoe2.UseAt(Banner, 0, 0), 0.8);
        Assert.NotNull(s.WarBanner);
        Assert.Equal(0, s.Glory);
    }

    // What the client holds of the banner's Glory: SetGlory tells it, and the skill's record in an update makes its entry anew, at 0.
    static int HeldAfter(IEnumerable<byte[]> sent, uint player, int held)
    {
        byte[] id = BitConverter.GetBytes(Banner);
        foreach (var m in sent)
            if (Is(m, InstanceProgressionPoe2.ComponentUpdateId) && m.AsSpan().IndexOf(id) >= 0) held = 0;
            else held = Told([m], player).Append(held).First();
        return held;
    }

    // The client asks for the Glory when it has read the whole frame of the action, and drops the action without a word when it is short: no
    // banner had an animation in the lab on 2026-12-28 but it stood. The banner's own aura changes the skills' records in that frame.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]      // its record did change, and goes out with it
    public void The_frame_that_plants_a_banner_leaves_the_client_its_glory(bool changed)
    {
        if (!Ready) return;
        bool before = InstanceSessionPoe2.PanelTotalsDefault;
        InstanceSessionPoe2.PanelTotalsDefault = true;
        InstanceSessionPoe2 s;
        try { s = PresetWorldPoe2.InWorld(Life, MonsterRarity.Unique, (225, 200)); }
        finally { InstanceSessionPoe2.PanelTotalsDefault = before; }
        s.CombatRules = s.OffenceCalc = true;
        int held = HeldAfter(s.Tick(0.5), s.PlayerId, 0);
        s.FillGlory(0.7);
        held = HeldAfter(s.Tick(0.75), s.PlayerId, held);
        for (double t = 0.76; t < 0.8; t += 0.01) held = HeldAfter(s.Tick(t), s.PlayerId, held);
        Assert.Equal(100_00, held);
        if (changed)      // another damage per second than now: the renewal in the frame, for the banner's aura, finds the difference
        {
            var field = typeof(InstanceSessionPoe2).GetField("_player", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var player = (PlayerObjectPoe2)field.GetValue(s)!;
            field.SetValue(s, player with { Skills = [.. player.Skills!.Select(k => k.Id == Banner ? k with { Panel = [[(Poe2StartingSkills.HundredTimesDamagePerSecond, 900)]] } : k)] });
        }
        var frame = s.Handle(PresetWorldPoe2.UseAt(Banner, 0, 0), 0.8);
        Assert.Contains(frame, m => Is(m, InstanceSkillsPoe2.ActionStartedId));
        Assert.Equal(changed ? 1 : 0, frame.Count(m => Is(m, InstanceProgressionPoe2.ComponentUpdateId) && m.AsSpan().IndexOf(BitConverter.GetBytes(Banner)) >= 0));
        Assert.Equal(100_00, HeldAfter(frame, s.PlayerId, held));
        Assert.Equal(0, HeldAfter(s.Tick(0.82), s.PlayerId, held));
    }

    // The client's PlaceBanner action makes the standard itself (its type is no_serialise) and keeps it until 0x30e ends the action: the
    // server sends no object, and ends the action when the banner's time is over (lab, 2026-12-26: the standard stayed for good).
    [Fact]
    public void The_clients_own_standard_is_taken_down_when_the_banner_ends()
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, MonsterRarity.Unique, (225, 200));
        Shoot(s, 225, 1, 9);
        var first = s.Handle(PresetWorldPoe2.UseAt(Banner, 0, 0), 9.6);
        Assert.NotNull(s.WarBanner);
        Assert.DoesNotContain(first, m => Is(m, InstanceProtocolPoe2.CreateObjectId));
        var start = Assert.Single(first, m => Is(m, InstanceSkillsPoe2.ActionStartedId));
        double until = s.WarBanner.Value.Until;
        var events = new List<(double At, byte[] Message)>();
        for (double t = 9.7; t < until + 1; t += 0.1)
            events.AddRange(s.Tick(t).Where(m => Is(m, InstanceSkillsPoe2.DetachedActionEventId)).Select(m => (t, m)));
        var (at, message) = Assert.Single(events);
        Assert.InRange(at, until - 0.001, until + 0.11);
        Assert.Equal(InstanceSkillsPoe2.DetachedActionEvent(s.PlayerId, InstanceSessionPoe2.PlaceBannerAction, Banner,
            (ushort)(start[^3] << 8 | start[^2]), InstanceSkillsPoe2.FirstDetachedClone, []), message);
    }

    // How far this build comes with a pack: the scenario deadeye-showcase waits for the same.
    [Fact]
    public void A_pack_that_dies_gives_its_powers()
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.InWorld(1, [.. Enumerable.Range(0, 15).Select(i => (230 + i / 5 * 7, 200 + (i % 5 - 2) * 7))]);
        for (double t = 1; t < 15; t += 0.55)
        {
            int left = Enumerable.Range(0, 15).FirstOrDefault(i => s.MonsterLife(i) > 0, -1);
            if (left < 0) break;
            s.Handle(PresetWorldPoe2.UseOn(PresetWorldPoe2.Skill("Lightning Arrow"), s.MonsterId(left), 230 + left / 5 * 7, 200 + (left % 5 - 2) * 7), t);
            s.Handle(Release, t + 0.01);
            for (double u = t + 0.02; u < t + 0.55; u += 0.02) s.Tick(u);
        }
        output.WriteLine($"15 normal monsters that die at once: {s.Glory} Glory");
        Assert.InRange(s.Glory, 1, 15);
    }

    [Fact]
    public void Without_the_switch_the_reservation_plants_the_banner()
    {
        if (!Ready) return;
        bool before = InstanceSessionPoe2.GloryEnabled;
        InstanceSessionPoe2.GloryEnabled = false;
        try
        {
            var s = PresetWorldPoe2.InWorld(Life, MonsterRarity.Unique, (225, 200));
            Assert.DoesNotContain(s.PlayerSkills, k => k.Id == Banner);
            Shoot(s, 225, 1, 9);
            s.Handle(PresetWorldPoe2.UseAt(Reservation, 0, 0), 9.6);
            Assert.NotNull(s.WarBanner);
        }
        finally { InstanceSessionPoe2.GloryEnabled = before; }
    }
}
