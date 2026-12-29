using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Ready Stance (InstanceSessionPoe2.ReadyStance.cs) with the real game data: a sword's Duelist with a gem that enters it,
/// Earthrend beside it.</summary>
public class ReadyStancePoe2Tests
{
    static InstanceSessionPoe2 Duelist(string effect, int level, params Poe2Monster[] monsters) =>
        Fight(effect, level, monsters, CharacterClass.Duelist, others: ["EarthrendPlayer", "SeismicCryPlayer"]);

    static uint Stance => InstanceGemsPoe2.FurtherSkillId(0);

    static List<uint> Actions(IEnumerable<(double At, byte[] Message)> sent) => [.. sent.Select(m => m.Message)
        .Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId).Select(m => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)))];

    static byte[] Move(int dx, int dy)
    {
        var w = new GameServer.Core.Protocol.Login.LoginWriter().U16(0x63).U8(0);
        InstanceProtocol.CompactInt(w, dx);
        InstanceProtocol.CompactInt(w, dy);
        InstanceProtocol.CompactInt(w, 0);
        InstanceProtocol.CompactInt(w, 0);
        return w.U8(0).ToArray();
    }

    [Theory]
    [InlineData("ChannelledBloodiedBladePlayer", 1)]
    [InlineData("ChannelledBloodiedBladePlayer", 20)]
    [InlineData("ChannelledSandScourPlayer", 1)]
    [InlineData("ChannelledSandScourPlayer", 20)]
    public void The_key_held_past_the_attack_puts_the_player_in_the_stance_until_it_is_let_go(string effect, int level)
    {
        if (!Ready) return;
        var s = Duelist(effect, level);
        var sent = Use(s, 1, 4, 10, hold: 9);
        Assert.Equal([Slot(), Stance], Actions(sent));      // one attack, then the stance: no second swing
        Assert.Equal("readied_stance", s.StanceBuff(4));
        Assert.True(s.HasBuff(s.PlayerId, "readied_stance", 4));
        var end = s.Handle(Release, 4).ToList();
        Assert.Contains(end, m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.FinishChannelId);
        Run(s, 4, 4.5);
        Assert.Null(s.StanceBuff(4.5));
        Assert.False(s.HasBuff(s.PlayerId, "readied_stance", 4.5));
    }

    [Fact]
    public void A_short_press_leaves_the_player_out_of_it()
    {
        if (!Ready) return;
        var s = Duelist("ChannelledBloodiedBladePlayer", 1);
        Assert.Equal([Slot()], Actions(Use(s, 1, 4, 10)));
        Assert.Null(s.StanceBuff(4));
    }

    [Theory]
    [InlineData("ChannelledBloodiedBladePlayer", "blood_stance")]
    [InlineData("ChannelledSandScourPlayer", "sand_stance")]
    public void A_frenzy_charge_makes_it_the_blood_or_sand_stance(string effect, string buff)
    {
        if (!Ready) return;
        var s = Duelist(effect, 1);
        s.GainCharges(ChargeTypePoe2.Frenzy, 2, 0.9);
        Use(s, 1, 4, 10, hold: 9);
        Assert.Equal(buff, s.StanceBuff(4));
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Frenzy, 4));
    }

    // "Blood Stance if it Consumed Parried", "Sand Stance instead if an enemy was Heavy Stunned": by its own hit, with no charge spent.
    [Theory]
    [InlineData("ChannelledBloodiedBladePlayer", true, false, "blood_stance")]
    [InlineData("ChannelledBloodiedBladePlayer", false, false, "readied_stance")]
    [InlineData("ChannelledBloodiedBladePlayer", false, true, "readied_stance")]
    [InlineData("ChannelledSandScourPlayer", false, true, "sand_stance")]
    [InlineData("ChannelledSandScourPlayer", true, false, "readied_stance")]
    public void A_consumed_parry_or_a_heavy_stun_makes_it_the_blood_or_sand_stance(string effect, bool parried, bool primed, string buff)
    {
        if (!Ready) return;
        var s = Duelist(effect, 1, Still(207, 200, 1_000_000_000));
        if (parried) _ = s.ParryMonster(0, 0.9).Count();
        if (primed) SkillsMonkWorldPoe2.Prime(s, 0, 0.9);
        Use(s, 1, 4, 7, hold: 9, target: 0);
        Assert.True(s.MonsterLife(0) < 1_000_000_000);
        Assert.Equal(buff, s.StanceBuff(4));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 4));
    }

    // "A series of blades along the length of the fissure": 60 cells, from 50 world units on every 115.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Earthrend_from_the_stance_leaves_a_row_of_blades(int level)
    {
        if (!Ready) return;
        var s = Fight("EarthrendPlayer", level, [], CharacterClass.Duelist, others: ["ChannelledBloodiedBladePlayer"]);
        s.AllGlides = false;     // the blades' cells are counted from the place he starts at, over three uses
        Use(s, 1, 4, 10, hold: 9, slot: 1);
        Assert.NotNull(s.StanceBuff(4));
        Use(s, 4, 7, 40);
        Assert.True(s.UsedFromReadied);
        Assert.Null(s.StanceBuff(4.2));                     // the skill broke it
        Assert.False(s.HasBuff(s.PlayerId, "readied_stance", 7));
        Assert.Equal([205, 215, 226, 236, 247, 258], s.BuriedBlades.Select(b => b.X));
        Assert.All(s.BuriedBlades, b => Assert.Equal(200, b.Y));
        // The next one is not from it: one blade at the end.
        Use(s, 8, 10, 0, 40);
        Assert.False(s.UsedFromReadied);
        Assert.Equal((200, 260), s.BuriedBlades[^1]);
        Assert.Equal(7, s.BuriedBlades.Count);
    }

    [Fact]
    public void A_warcry_leaves_the_stance()
    {
        if (!Ready) return;
        var s = Duelist("ChannelledBloodiedBladePlayer", 1);
        Use(s, 1, 4, 10, hold: 9);
        var sent = s.Handle(PresetWorldPoe2.UseAt(Slot(2), 10, 0), 4).Select(m => (4.0, m)).ToList();
        sent.AddRange(Run(s, 4, 8));
        Assert.Equal([Slot(2), Stance], Actions(sent));
        Assert.Equal("readied_stance", s.StanceBuff(8));
    }

    // Half as fast while it lasts (movement_speed_+%_final_while_performing_action -50).
    [Fact]
    public void The_player_walks_at_half_speed_in_it()
    {
        if (!Ready) return;
        double Way(bool stance)
        {
            var s = Duelist("ChannelledBloodiedBladePlayer", 1);
            Use(s, 1, 4, 10, hold: stance ? 9 : 0.05);
            var from = s.PlayerCellAt(4);
            s.Handle(Move(1, 0), 4);
            Run(s, 4, 6);
            Assert.Equal(stance ? "readied_stance" : null, s.StanceBuff(6));
            return s.PlayerCellAt(6).X - from.X;
        }
        Assert.InRange(Way(true) / Way(false), 0.45, 0.6);
    }

    static InstanceSessionPoe2 InStance(string effect, int level, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Duelist, others: ["ChannelledBloodiedBladePlayer"]);
        s.AllGlides = false;     // the set-up's own clip would carry him away from the scene
        Use(s, 1, 4, 10, hold: 9, slot: 1);
        s.AllGlides = true;
        Assert.NotNull(s.StanceBuff(4));
        return s;
    }

    // The times at which a monster loses life in one use of the skill in slot 0 towards +x.
    static List<double> Losses(InstanceSessionPoe2 s, double at, double until, int monster = 0)
    {
        var times = new List<double>();
        double life = s.MonsterLife(monster);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), at);
        s.Handle(Release, at + 0.02);
        for (double t = at + 1 / 60.0; t < until; t += 1 / 60.0)
        {
            s.Tick(t).ToList();
            if (s.MonsterLife(monster) < life) { times.Add(t - at); life = s.MonsterLife(monster); }
        }
        return times;
    }

    // "Instead perform a spinning slash": the clip's three hits all round, also behind the player, where the plain slash hits nothing.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Charged_Slash_from_the_stance_spins(int level)
    {
        if (!Ready) return;
        Assert.Equal(3, Losses(InStance("ChargedSlashPlayer", level, Still(190, 200)), 4, 7).Count);
        var plain = Fight("ChargedSlashPlayer", level, [Still(190, 200)], CharacterClass.Duelist);
        Assert.Empty(Losses(plain, 4, 7));
    }

    // "Creates Chaining Projectiles of electricity": five, a fifth of the turn apart, one after the other.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Its_five_projectiles_leave_one_after_the_other_round_the_turn(int level)
    {
        if (!Ready) return;
        var first = new List<double>();
        for (int k = 0; k < 5; k++)
        {
            double turn = -2 * Math.PI * k / 5;
            var hits = Losses(InStance("ChargedSlashPlayer", level, Still(200 + (int)Math.Round(45 * Math.Cos(turn)), 200 + (int)Math.Round(45 * Math.Sin(turn)))), 4, 8);
            first.Add(Assert.Single(hits));
        }
        Assert.Equal(first.Order(), first);
        Assert.True(first[4] - first[0] > 0.2, string.Join(" ", first));
        double between = Math.PI / 5;
        Assert.Empty(Losses(InStance("ChargedSlashPlayer", level, Still(200 + (int)(45 * Math.Cos(between)), 200 + (int)(45 * Math.Sin(between)))), 4, 8));
    }

    // The final strike's own reach and speed (its damage is the first strikes': UseSetAttackMulti is off): Haemorrhage's melee
    // range is 48 instead of 25 (its set ignores the main one's), Perforate's the main set's 5, on the sword's 13 and the player's 2.
    [Theory]
    [InlineData("HaemorrhagePlayer", 1, 63)]
    [InlineData("HaemorrhagePlayer", 20, 63)]
    [InlineData("PerforatePlayer", 1, 20)]
    [InlineData("PerforatePlayer", 20, 20)]
    public void A_skill_with_a_final_strike_begins_with_it(string effect, int level, int reach)
    {
        if (!Ready) return;
        int size = 3;                                       // the zombie's targeting size
        // Perforate's drill, which starts with the strike, hits both.
        int drill = effect == "PerforatePlayer" ? 1 : 0;
        Assert.Equal(1 + drill, HitsAtContact(InStance(effect, level, Still(200 + reach, 200))));
        Assert.Equal(drill, HitsAtContact(InStance(effect, level, Still(200 + reach + size + 1, 200))));
    }

    // The hits on the first monster within 0.05 seconds of the first one.
    static int HitsAtContact(InstanceSessionPoe2 s)
    {
        byte[] target = InstanceSkillsPoe2.ActionHit(s.PlayerId, s.MonsterId(0), 0, 0, sequence: null)[16..^7];
        List<double> hits = [];
        s.AllGlides = false;     // the reach is measured from the place he stands at, not from where the clip takes him
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 4);
        s.Handle(Release, 4.02);
        for (double t = 4 + 1 / 60.0; t < 7; t += 1 / 60.0)
            hits.AddRange(s.Tick(t).ToList().Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionHitId && m.AsSpan(0, m.Length - 7).EndsWith(target)).Select(_ => t));
        return hits.Count(t => t < hits[0] + 0.05);
    }

    // Used again and again, the stance's own speed holds for the use that came from it only.
    [Fact]
    public void Only_the_first_use_is_the_readied_one()
    {
        if (!Ready) return;
        var s = InStance("ChargedSlashPlayer", 1, Still(190, 200));
        Assert.Equal(3, Losses(s, 4, 7).Count);
        Assert.Empty(Losses(s, 7, 10));
    }

    // Without the stance the final strike is the last of the sequence (Haemorrhage and Perforate: the third or fourth).
    [Theory]
    [InlineData("HaemorrhagePlayer", 1)]
    [InlineData("HaemorrhagePlayer", 20)]
    public void The_final_strike_ends_the_sequence(string effect, int level)
    {
        if (!Ready) return;
        var s = Fight(effect, level, [Still(260, 200), Still(204, 200)], CharacterClass.Duelist);
        double far = s.MonsterLife(0), near = s.MonsterLife(1);
        List<bool> reached = [];
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1);
        for (double t = 1 + 1 / 60.0; t < 7; t += 1 / 60.0)
        {
            s.Tick(t).ToList();
            if (s.MonsterLife(1) < near) { reached.Add(s.MonsterLife(0) < far); (far, near) = (s.MonsterLife(0), s.MonsterLife(1)); }
        }
        int first = reached.IndexOf(true);
        Assert.InRange(first, 1, 4);
        Assert.Equal([.. Enumerable.Range(0, reached.Count).Select(k => k % (first + 1) == first)], reached);
    }
}
