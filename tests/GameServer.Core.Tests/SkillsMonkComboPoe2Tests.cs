using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;
using static GameServer.Core.Tests.SkillsMonkWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Combo as the client counts it (InstanceSessionPoe2.ComboCount.cs), what the client is shown of a bell's ailments and of Charged
/// Staff's wave, and the strike at the end of Gathering Storm's dash.</summary>
[Collection(SharedState.Name)]
public class SkillsMonkComboPoe2Tests
{
    const string Bell = "TempestBellPlayer", Strike = "IceStrikePlayer", Storm = "GatheringStormPlayer", Frost = "WaveOfFrostPlayer", Practiced = "SupportPracticedComboPlayer", Flow = "SupportFlowPlayer";

    static bool Has(string support) => PresetWorldPoe2.Gems.Gems.Any(g => g.Effect.Id == support);

    // The Combo each of so many strikes with the skill of a slot gives the skill of the other.
    static List<int> Gains(string[] gems, string support, int strikes, int by)
    {
        var s = Supported(gems, support, 20, 1, Still(203, 200));
        var gains = new List<int>();
        for (double at = 1; gains.Count < strikes; at += 7)   // the last one's is gone by then
        {
            Use(s, at, at + 1.5, target: 0, skill: SkillAt(by));
            gains.Add(s.Combo(SkillAt(1 - by), at + 1.5));
        }
        return gains;
    }

    [Fact]
    public void The_chance_of_more_Combo_is_the_striking_skills()
    {
        if (!Ready || !Has(Practiced)) return;
        var own = Gains([Strike, Bell], Practiced, 12, by: 0);
        Assert.All(own, g => Assert.InRange(g, 1, 2));
        Assert.Contains(2, own);
        Assert.Contains(1, own);
        Assert.All(Gains([Bell, Strike], Practiced, 12, by: 1), g => Assert.Equal(1, g));
    }

    [Fact]
    public void An_action_rolls_once_as_the_client_does()
    {
        double Share(int chance) => Enumerable.Range(1, 5000).Count(q => InstanceSessionPoe2.ComboChance(chance, (ushort)q, 77)) / 5000.0;
        Assert.Equal(0, Share(0));
        Assert.Equal(1, Share(100));
        Assert.InRange(Share(50), 0.47, 0.53);
        Assert.Equal(InstanceSessionPoe2.ComboChance(50, 9, 77), InstanceSessionPoe2.ComboChance(50, 9, 77));
    }

    [Fact]
    public void Combo_lasts_longer_with_a_slower_falloff_and_a_longer_duration()
    {
        // 0x1427c0570: 6 s x (1 + (duration - falloff) / 100) x the duration's multipliers.
        var m = new SkillModifiers();
        Assert.Equal(6000, InstanceSessionPoe2.ComboDecayMs(m, null));
        Assert.Equal(7200, InstanceSessionPoe2.ComboDecayMs(m, new Dictionary<string, int> { ["combo_falloff_speed_+%"] = -20 }));
        m.DurationIncrease = 30;
        m.DurationMore = 1.5;
        Assert.Equal(13500, InstanceSessionPoe2.ComboDecayMs(m, new Dictionary<string, int> { ["combo_falloff_speed_+%"] = -20 }));
        if (!Ready || !Has(Flow)) return;
        var s = Supported([Bell, Strike], Flow, 20, 1, Still(203, 200));
        double gained = double.NaN;
        Use(s, 1, 2.5, target: 0, skill: SkillAt(1), each: t => { if (double.IsNaN(gained) && s.Combo(SkillAt(0), t) > 0) gained = t; });
        Assert.Equal((1, 0), (s.Combo(SkillAt(0), gained + 9.5), s.Combo(SkillAt(0), gained + 9.7)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_bells_skill_gains_no_Combo_while_all_its_bells_stand(int level)
    {
        if (!Ready) return;
        int allowed = Data(Bell, level, 0, "base_number_of_tempest_bells_allowed");
        var s = InFight([Bell, Strike], level, 1, Still(203, 200));
        double at = 1;
        for (int k = 0; k < allowed; k++, at += 1.2)
        {
            if (k > 0)
            {
                Use(s, at, at + 1.2, target: 0, skill: SkillAt(1));
                at += 1.2;
                Assert.Equal(1, s.Combo(SkillAt(0), at));
            }
            GiveCombo(s, SkillAt(0), 4, at);
            Use(s, at, at + 1.2, y: 12, x: 0);
        }
        Assert.Equal(allowed, s.StandingObjects.Count);
        Use(s, at, at + 1.4, target: 0, skill: SkillAt(1));
        Assert.Equal(0, s.Combo(SkillAt(0), at + 1.4));
    }

    static Dictionary<uint, int> Record(InstanceSessionPoe2 s, int slot) =>
        s.PlayerSkills.First(k => k.Id == SkillAt(slot)).RecordStats!.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Single().Value);

    static T Counted<T>(Func<T> run, bool on = true)
    {
        bool was = InstanceSessionPoe2.ComboCountEnabled;
        InstanceSessionPoe2.ComboCountEnabled = on;
        try { return run(); }
        finally { InstanceSessionPoe2.ComboCountEnabled = was; }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_records_carry_what_the_client_counts_Combo_by(int level)
    {
        if (!Ready) return;
        Counted(() =>
        {
            var s = Supported([Bell, Strike], Has(Flow) ? Flow : null, level, 1, Still(203, 200));
            var bell = Record(s, 0);
            Assert.Equal((4, 1, Has(Flow) ? 9600 : 6000, Data(Bell, level, 0, "base_number_of_tempest_bells_allowed")), (bell[InstanceSessionPoe2.ComboNeededStat],
                bell[InstanceSessionPoe2.ComboStackingStat], bell[InstanceSessionPoe2.ComboDecayStat], bell[InstanceSessionPoe2.BellsAllowedStat]));
            Assert.DoesNotContain(InstanceSessionPoe2.ComboStackingStat, Record(s, 1).Keys);
            return 0;
        });
        if (Has(Practiced)) Assert.Equal(50, Counted(() => Record(Supported([Strike, Bell], Practiced, level, 1, Still(203, 200)), 0)[GameServer.Core.Protocol.Poe2Build.Stat(0x4e49)]));
        // Off, the client is given nothing to count by.
        Assert.DoesNotContain(Counted(() => Record(InFight([Bell, Strike], level, 1, Still(203, 200)), 0), on: false).Keys, k => k == InstanceSessionPoe2.ComboNeededStat || k == InstanceSessionPoe2.ComboStackingStat);
    }

    // To the client a record sent again is a new skill, whose counter begins at 0: Tailwind changes every record with each use.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_skill_with_Combo_gets_its_new_record_when_the_Combo_is_gone(bool counted)
    {
        if (!Ready || !Protocol.Poe2Build.Is100) return;
        int Strikes()
        {
            var s = InFight([Bell, Strike], 20, 1, Still(203, 200));
            s.BonusPlayerStats["gain_tailwind_stack_on_skill_use"] = 1;
            var id = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(id, SkillAt(0));   // the records' own order
            bool Record(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m) == 0x2f9 && m.AsSpan().IndexOf(id) >= 0;
            int whileCombo = 0, after = 0, most = 0;
            void Look(IEnumerable<byte[]> sent, double t)
            {
                int combo = s.Combo(SkillAt(0), t), records = sent.Count(Record);
                most = Math.Max(most, combo);
                if (combo > 0) whileCombo += records; else if (most > 0) after += records;
            }
            for (double at = 1; at < 5; at += 1)
            {
                Look(s.Handle(PresetWorldPoe2.UseOn(SkillAt(1), s.MonsterId(0), 203, 200), at), at);
                Look(s.Handle(Release, at + 0.005), at + 0.005);
                for (double t = at + 0.01; t < at + 1; t += 0.01) Look(s.Tick(t), t);
            }
            Assert.True(most >= 2, $"most {most}, tailwind {s.Tailwind}, records while {whileCombo}, after {after}");
            for (double t = 5; t < 14; t += 0.01) Look(s.Tick(t), t);
            Assert.Equal(0, s.Combo(SkillAt(0), 14));
            if (counted) Assert.True(after >= 1, $"most {most}, tailwind {s.Tailwind}, records while {whileCombo}, after {after}");
            return whileCombo;
        }
        int sentWhile = Counted(Strikes, on: counted);
        if (counted) Assert.Equal(0, sentWhile); else Assert.True(sentWhile > 0, "no record while it had Combo");
    }

    [Fact]
    public void The_client_hears_how_many_bells_stand()
    {
        if (!Ready) return;
        byte[] Told(uint player, int bells) => InstanceCombatPoe2.PlayerStatsUpdate(player, [(InstanceSessionPoe2.ActiveBellsStat, bells)]).First();
        Counted(() =>
        {
            var s = InFight([Bell, Strike], 1, 1, Still(203, 200));
            GiveCombo(s, SkillAt(0), 4, 1);
            var sent = s.Handle(PresetWorldPoe2.UseAt(SkillAt(0), 6, 0), 1).ToList();
            for (double t = 1.02; t < 30; t += 0.02) sent.AddRange(s.Tick(t));
            Assert.Empty(s.StandingObjects);
            Assert.Single(sent, m => m.SequenceEqual(Told(s.PlayerId, 1)));
            Assert.Single(sent, m => m.SequenceEqual(Told(s.PlayerId, 0)));
            return 0;
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_frozen_bell_shows_it_until_it_is_gone(int level)
    {
        if (!Ready) return;
        Assert.True(FrozenBellShows(level));
        InstanceSessionPoe2.BellAilmentsShown = false;
        try { Assert.False(FrozenBellShows(level)); }
        finally { InstanceSessionPoe2.BellAilmentsShown = true; }
    }

    // Whether the bell has the buff while it is frozen; none is left on it when it is gone.
    static bool FrozenBellShows(int level)
    {
        var s = Monk([Bell, Frost], level, 1, 0, Still(212, 200));
        s.StunBar = true;
        GiveCombo(s, SkillAt(0), 4, 1);
        Use(s, 1, 2.5, x: 6);
        object bell = ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>().Single();
        uint id = (uint)bell.GetType().GetProperty("Id")!.GetValue(bell)!;
        Assert.DoesNotContain("frozen", s.BuffsOn(id));
        bool shown = false, frozen = false;
        for (double at = 2.5; at < 8 && !frozen; at += 1.5)
            Use(s, at, at + 1.45, x: 10, skill: SkillAt(1), each: t =>
            {
                if (!s.BellAilmentsAt((218, 200), t).Frozen) return;
                frozen = true;
                shown |= s.BuffsOn(id).Contains("frozen");
            });
        Assert.True(frozen);
        for (double t = 8; t < 40; t += 0.02) s.Tick(t);
        Assert.Empty(s.StandingObjects);
        Assert.Empty(s.BuffsOn(id));
        return shown;
    }

    [Fact]
    public void Siphoning_Strikes_shockwave_is_told_for_the_enemy_whose_Shock_it_takes()
    {
        if (!Ready) return;
        const string id = "SiphoningStrikePlayer";
        (List<byte[]> Told, uint Struck, uint Player) Of(bool shocked)
        {
            var s = Monk([id], 1, 1, 0, Still(203, 200), Still(203, 212));
            if (shocked) Shock(s, 0, 100);
            var sent = s.Handle(PresetWorldPoe2.UseOn(SkillAt(0), s.MonsterId(0), 203, 200), 1).ToList();
            sent.AddRange(s.Handle(Release, 1.005));
            for (double t = 1.01; t < 2.5; t += 0.01) sent.AddRange(s.Tick(t));
            return (sent.Where(m => m.Length > 2 && BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionDataId).ToList(), s.MonsterId(0), s.PlayerId);
        }
        try
        {
            InstanceSessionPoe2.ShockWaveShown = false;
            Assert.Empty(Of(true).Told);
            InstanceSessionPoe2.ShockWaveShown = true;
            Assert.Empty(Of(false).Told);
            var (told, struck, player) = Of(true);
            byte[] message = Assert.Single(told);
            // The gem's action, its skill, and the enemy's id as it lies in memory.
            Assert.Equal(InstanceSkillsPoe2.ActionData(player, (ushort)Gem(id).Effect.Action, SkillAt(0), BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(19)), BitConverter.GetBytes(struck)), message);
        }
        finally { InstanceSessionPoe2.ShockWaveShown = true; }
    }

    [Fact]
    public void Charged_Staffs_wave_goes_along_the_ground()
    {
        if (!Ready) return;
        var s = Monk(["ChargedStaffPlayer", Strike], 1, 1, 0, Still(203, 200));
        Charge(s, 1, 0.5);
        Use(s, 1, 1.9, skill: SkillAt(0));
        Assert.Equal(1, s.ChargedStaff(1.9).Stacks);
        var sent = s.Handle(PresetWorldPoe2.UseOn(SkillAt(1), s.MonsterId(0), 203, 200), 2).ToList();
        sent.AddRange(s.Handle(Release, 2.01));
        for (double t = 2.02; t < 3; t += 0.01) sent.AddRange(s.Tick(t));
        // The cell it starts at, then the height: on the ground.
        var wave = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(wave, 200);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), 200);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(8), 0x7fffffff);
        Assert.Single(sent, m => m.AsSpan().IndexOf(wave) >= 0);
    }
}
