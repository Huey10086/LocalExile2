using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>One press of a key is one switch, with the real gem data. The 1.0 client repeats the use of every key still down
/// at most every 67 ms, with options bit 4 (0x1401de159, <see cref="InstanceHeldPoe2"/>); the messages are the lab's of
/// 2026-12-26 (a key down for 0.1 s).</summary>
public class HeldPressPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    static readonly uint Slot0 = InstanceGemsPoe2.GemSkillId(0);
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static byte[] Press(uint skill) => PresetWorldPoe2.UseAt(skill, 2, 1);
    static byte[] Held(uint skill) => Convert.FromHexString("01A500" + skill.ToString("X8") + "0000FF10" + "00000002" + "00000001");
    // The gem panel's own switch (C→S 0x67), off for all three weapon sets and on again.
    static byte[] Panel(uint skill, bool on) => Convert.FromHexString($"006700{skill:X8}000000000000000007" + (on ? "010101" : "000000") + new string('0', 96));

    static InstanceSessionPoe2 With(string effect)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect).Hash, 1, 0)], []);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        Assert.Equal([Slot0], s.ActivePersistent);
        return s;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    // The key down at `at` for `seconds`, the client's repeats every 67 ms, and the key up.
    static List<byte[]> Key(InstanceSessionPoe2 s, uint skill, double at, double seconds)
    {
        List<byte[]> sent = [.. s.Handle(Press(skill), at)];
        for (double t = at + 0.067; t < at + seconds; t += 0.067) { sent.AddRange(s.Tick(t)); sent.AddRange(s.Handle(Held(skill), t)); }
        sent.AddRange(s.Handle(Release, at + seconds));
        return sent;
    }

    [Theory]
    [InlineData("HeraldOfThunderPlayer")]
    [InlineData("HeraldOfAshPlayer")]
    [InlineData("WarBannerReservationPlayer")]
    [InlineData("WindDancerPlayer")]
    [InlineData("TrinityPlayer")]
    [InlineData("ArchmagePlayer")]
    [InlineData("MetaCastOnCritPlayer")]
    [InlineData("BlasphemyPlayer")]
    [InlineData("RagingSpiritsPlayer")]
    public void One_press_is_one_switch_however_long_the_key_is_down(string effect)
    {
        if (!Ready) return;
        foreach (double seconds in new[] { 0.05, 0.1, 0.15, 1.0 })
        {
            var s = With(effect);
            Key(s, Slot0, 1, seconds);
            Assert.Empty(s.ActivePersistent);
            Run(s, 1 + seconds, 3);
            Assert.Empty(s.ActivePersistent);
            Key(s, Slot0, 3, seconds);
            Assert.Equal([Slot0], s.ActivePersistent);
        }
    }

    // Two presses 0.12 s apart, each with its repeat, are two switches; so are two clicks in the gem panel.
    [Fact]
    public void Two_quick_presses_are_two_switches_on_the_bar_and_in_the_panel()
    {
        if (!Ready) return;
        var s = With("HeraldOfThunderPlayer");
        Key(s, Slot0, 1, 0.08);
        Assert.Empty(s.ActivePersistent);
        Key(s, Slot0, 1.12, 0.08);
        Assert.Equal([Slot0], s.ActivePersistent);
        s.Handle(Panel(Slot0, on: false), 1.3);
        Assert.Empty(s.ActivePersistent);
        s.Handle(Panel(Slot0, on: true), 1.35);
        Assert.Equal([Slot0], s.ActivePersistent);
    }

    // The energy gained while the key stays down is not spent by it.
    [Fact]
    public void A_held_key_invokes_once()
    {
        if (!Ready) return;
        List<SavedGem> gems = [new(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == "MetaElementalInvocationPlayer").Hash, 1, 0),
            new(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == "SparkPlayer").Hash, 1, 0, 0)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, []);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        Energy(s, 15, 1);
        double full = s.EnergyOf(Slot0);
        Assert.True(full > 0);
        s.Handle(Press(Slot0), 1);
        Assert.True(s.EnergyOf(Slot0) < full);
        Energy(s, 15, 1.05);
        double held = s.EnergyOf(Slot0);
        for (double t = 1.067; t < 3; t += 0.067) { s.Tick(t); Assert.Empty(s.Handle(Held(Slot0), t)); }
        Assert.Equal(held, s.EnergyOf(Slot0));
        s.Handle(Release, 3);
        s.Handle(Press(Slot0), 3.1);
        Assert.True(s.EnergyOf(Slot0) < held);
    }

    static void Energy(InstanceSessionPoe2 s, double units, double at) => WornStats.Call(s, "GainEnergy",
        (string)typeof(InstanceSessionPoe2).GetField("EnergyOnFreeze", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!, units, 0u, 0, at, null);

    // ---- a curse held: the client sends one use for the whole hold (live 2026-12-26, Despair: one cast in 3 s) ----

    static InstanceSessionPoe2 Curser(string effect, bool mana = true)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [new(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect).Hash, 1, 0)],
            [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2, new MonsterObjectPoe2(215, 200, 1_000_000, MonsterObjectPoe2.BaseComponents))]);
        if (mana) s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        return s;
    }

    // The player's actions (0x1c8) of the skill in one hold: when each starts.
    static List<double> Casts(InstanceSessionPoe2 s, byte[] press, uint skill, double at, double seconds)
    {
        bool Starts(byte[] m) => m[0] == 0x01 && m[1] == 0xc8 && Convert.ToHexString(m).Contains(skill.ToString("X8"))
            && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId;
        List<double> casts = [.. s.Handle(press, at).Where(Starts).Select(_ => at)];
        double t = at + 1 / 30.0;
        for (; t < at + seconds; t += 1 / 30.0) casts.AddRange(s.Tick(t).Where(Starts).Select(_ => t));
        s.Handle(Release, at + seconds);
        for (; t < at + seconds + 3; t += 1 / 30.0) casts.AddRange(s.Tick(t).Where(Starts).Select(_ => t));
        return casts;
    }

    [Theory]
    [InlineData("DespairPlayer", false)]
    [InlineData("DespairPlayer", true)]
    [InlineData("EnfeeblePlayer", false)]
    [InlineData("VoltaicMarkPlayer", true)]
    public void A_held_curse_or_mark_is_cast_again_when_the_last_cast_ends(string effect, bool atMonster)
    {
        if (!Ready) return;
        var s = Curser(effect);
        byte[] press = atMonster ? PresetWorldPoe2.UseOn(Slot0, s.MonsterId(0), 215, 200) : PresetWorldPoe2.UseAt(Slot0, 15, 0);
        double each = PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect).Effect.CastMs / 1000.0;
        Assert.InRange(each, 0.1, 1.5);
        var casts = Casts(s, press, Slot0, 1, 4 * each + 0.1);
        Assert.Equal(5, casts.Count);                                        // and none after the key is up
        for (int k = 1; k < casts.Count; k++) Assert.InRange(casts[k] - casts[k - 1], each - 0.04, each + 0.04);
        Assert.Equal([effect], s.MonsterDebuffs(0, 1 + 4 * each + 3));
        Assert.Single(Casts(s, press, Slot0, 20, 0.1));                      // a short press is one
    }

    [Theory]
    [InlineData("DespairPlayer", false)]
    [InlineData("VoltaicMarkPlayer", true)]
    public void A_curse_or_mark_pressed_during_a_freeze_is_cast_at_its_end_if_still_held(string effect, bool atMonster)
    {
        if (!Ready) return;
        var s = Curser(effect);
        byte[] press = atMonster ? PresetWorldPoe2.UseOn(Slot0, s.MonsterId(0), 215, 200) : PresetWorldPoe2.UseAt(Slot0, 15, 0);
        WornStats.Call(s, "FreezePlayer", 2.0);                               // until 4
        Assert.InRange(Assert.Single(Casts(s, press, Slot0, 3, 1.15)), 3.99, 4.07);
        Assert.Equal([effect], s.MonsterDebuffs(0, 6));
        WornStats.Call(s, "FreezePlayer", 20.0);
        Assert.Empty(Casts(s, press, Slot0, 20.5, 1));                       // let go before its end
    }

    [Fact]
    public void A_held_curse_ends_when_its_mana_does()
    {
        if (!Ready) return;
        var s = Curser("DespairPlayer", mana: false);
        int cost = PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == "DespairPlayer").At(1)!.Combat!.Mana;
        Assert.True(cost > 1);
        WornStats.Set(s, "_playerMana", 2 * cost);
        Assert.Equal(2, Casts(s, PresetWorldPoe2.UseAt(Slot0, 15, 0), Slot0, 1, 2.2).Count);
        Assert.Null(s.HeldSkillId);
    }

    [Fact]
    public void A_held_mark_ends_with_its_target()
    {
        if (!Ready) return;
        var s = Curser("VoltaicMarkPlayer");
        s.Handle(PresetWorldPoe2.UseOn(Slot0, s.MonsterId(0), 215, 200), 1);
        Assert.Equal(Slot0, s.HeldSkillId);
        s.LeaveMonsterLife(0, 0);
        Run(s, 1, 3);
        Assert.Null(s.HeldSkillId);
    }
}
