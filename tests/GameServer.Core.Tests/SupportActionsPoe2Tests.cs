using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the client is told of the skills that supports trigger, and of the state it keeps in a buff.</summary>
public class SupportActionsPoe2Tests : SkillSurveyKitPoe2
{
    static ushort IdOf(byte[] m) => m.Length < 2 ? (ushort)0 : BinaryPrimitives.ReadUInt16BigEndian(m);

    // A leap of 25 cells with the support: everything sent until four seconds.
    static (InstanceSessionPoe2 Session, List<byte[]> Sent) LeapWith(string? support, bool shown = true, params Poe2Monster[] monsters)
    {
        var s = Equipped("Leap Slam:20", support, [], monsters.Length > 0 ? monsters : [Still(400, 200, Many)]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.SupportActions = shown;
        List<byte[]> sent = [.. s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 25, 0), 1), .. s.Handle(Release, 1.02)];
        for (double t = 1.03; t < 4; t += Frame) sent.AddRange(s.Tick(t));
        return (s, sent);
    }

    // The first stats list of a skill's record with no support and no further stat set (ActorSkillsPoe2.WriteRecord).
    static Dictionary<uint, int> StatsOfRecord(byte[] m, uint skill)
    {
        int at = m.AsSpan().IndexOf(BitConverter.GetBytes(skill)) + 30;
        var stats = new Dictionary<uint, int>();
        for (uint left = Compact(); left > 0; left--) { uint key = Compact(); stats.Add(key, (int)Compact()); }
        return stats;
        // InstanceProtocol.CompactUInt read back; a negative value comes out without its sign.
        uint Compact()
        {
            byte first = m[at++];
            int more = first < 0x80 ? 0 : first < 0xc0 ? 1 : first < 0xe0 ? 2 : first < 0xf0 ? 3 : 4;
            uint v = more == 4 ? 0 : first & (0xffu >> (more == 0 ? 0 : more + 1));
            for (; more > 0; more--) v = v << 8 | m[at++];
            return v;
        }
    }

    // The skill, the sequence and the integers of the triggered actions sent.
    static List<(uint Skill, ushort Sequence, int[] Data, int At)> ActionsIn(List<byte[]> sent) => [.. sent.Select((m, at) => (m, at)).Where(x => IdOf(x.m) == InstanceSkillsPoe2.TriggeredActionId).Select(x =>
    {
        ushort flags = BinaryPrimitives.ReadUInt16BigEndian(x.m.AsSpan(19));
        int[] data = (flags & 0x200) == 0 ? [] : [.. Enumerable.Range(0, x.m[27]).Select(k => BinaryPrimitives.ReadInt32LittleEndian(x.m.AsSpan(28 + 4 * k)))];
        return (BinaryPrimitives.ReadUInt32BigEndian(x.m.AsSpan(13)), BinaryPrimitives.ReadUInt16BigEndian(x.m.AsSpan(17)), data, x.at);
    })];

    [Theory]
    [InlineData("Crater", 2)]
    [InlineData("Brambleslam", 3)]
    [InlineData("Stomping Ground", 4)]
    public void The_client_runs_what_a_support_triggers(string support, int further)
    {
        if (!HitSupports || !HasSteps) return;
        uint skill = InstanceGemsPoe2.GemSkillId(0) | (uint)further << 12;
        var (_, sent) = LeapWith(support);
        var actions = ActionsIn(sent);
        Assert.NotEmpty(actions);
        Assert.All(actions, a => Assert.Equal(skill, a.Skill));
        Assert.Equal(actions.Count, actions.Select(a => a.Sequence).Distinct().Count());
        // Its record goes once, before the first.
        string id = Convert.ToHexString(BitConverter.GetBytes(skill));   // little-endian in a record
        int record = Assert.Single(Enumerable.Range(0, sent.Count), k => IdOf(sent[k]) != InstanceSkillsPoe2.TriggeredActionId && Convert.ToHexString(sent[k]).Contains(id));
        Assert.True(record < actions[0].At);
        // No repeats of the action: the record says so, and has none of the stats that the client adds up for their number (base_attack_,
        // skill_, base_melee_attack_, base_spell_ and non_travel_attack_skill_repeat_count).
        var stats = StatsOfRecord(sent[record], skill);
        Assert.Equal(1, stats[Protocol.Poe2Build.Stat(0x37b8)]);
        Assert.DoesNotContain(stats.Keys, k => k is 0xdb or 0xd5 || k == Protocol.Poe2Build.Stat(0x4d8) || k == Protocol.Poe2Build.Stat(0x8a2) || k == Protocol.Poe2Build.Stat(0x3a73));
        Assert.Empty(ActionsIn(LeapWith(null).Sent));
        Assert.Empty(ActionsIn(LeapWith(support, shown: false).Sent));
    }

    // The client places the brambles itself, from the sequence and the radius it is told: the server's stand in the same cells.
    [Fact]
    public void The_brambles_stand_where_the_client_rolls_them()
    {
        if (!HitSupports || !HasSteps) return;
        var (s, sent) = LeapWith("Brambleslam");
        var places = new List<(int X, int Y)>();
        foreach (var a in ActionsIn(sent))
            places.AddRange(InstanceSessionPoe2.BramblePlaces(new Poe2TinyMt(a.Sequence, 0, s.PlayerId, 0, 0, a.Sequence, 0, 0), (225, 200), Assert.Single(a.Data), 3, _ => true, _ => true));
        Assert.Equal(places, s.Brambles);
        int radius = ActionsIn(sent)[0].Data[0];
        Assert.All(places, p => Assert.InRange(Math.Sqrt((p.X - 225) * (p.X - 225) + (p.Y - 200) * (p.Y - 200)), radius * 33 / 100 - 1, radius + 1));
    }

    // One closed cell ends the asking for room, and after eight tries for each a bramble stands anywhere.
    [Fact]
    public void A_bramble_without_room_stands_anywhere_after_its_tries()
    {
        int asked = 0;
        var places = InstanceSessionPoe2.BramblePlaces(new Poe2TinyMt(1, 0, 2, 0, 0, 1, 0, 0), (0, 0), 20, 3, _ => { asked++; return false; }, _ => true);
        Assert.Equal((3, 27), (places.Count, asked));
        int first = 0;
        var crowded = InstanceSessionPoe2.BramblePlaces(new Poe2TinyMt(1, 0, 2, 0, 0, 1, 0, 0), (0, 0), 20, 3, _ => first++ > 0, _ => true);
        Assert.Equal((3, 4), (crowded.Count, first));   // the refused one, then three at once
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Delayed_Gratification_shows_its_further_use(bool opened)
    {
        if (!HitSupports) return;
        var s = Armed("Hammer of the Gods", "Delayed Gratification", Many);
        s.Untried = InstanceSessionPoe2.UntriedFrom(opened ? null : "-skill_additional_usage_condition_usages");
        var def = s.Buffs.Find("skill_additional_usage_condition_usages")!;
        string start = Convert.ToHexString(InstanceBuffsPoe2.AddBuff(s.PlayerId, 0, 0))[..26], row = def.Row.ToString("X4");
        string ends = InstanceGemsPoe2.GemSkillId(0).ToString("X8"), action = GemNamed("Hammer of the Gods").Effect.Action.ToString("X4");
        List<string> Added(double from, double until, bool use)
        {
            s.FillGlory(from - 0.1);
            var sent = new List<byte[]>();
            if (use) sent.AddRange(s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 5, 0), from));
            sent.AddRange(s.Handle(Release, from + 0.02));
            for (double t = from + 0.03; t < until; t += Frame) sent.AddRange(s.Tick(t));
            return [.. sent.Where(m => IdOf(m) is InstanceBuffsPoe2.AddBuffId or InstanceBuffsPoe2.RemoveBuffId).Select(Convert.ToHexString)];
        }
        var first = Added(1, 4.9, true);
        if (!opened)
        {
            Assert.DoesNotContain(first.Concat(Added(5, 8.9, true)), m => m.StartsWith(start) && m[30..34] == row);
            return;
        }
        string buff = Assert.Single(first, m => m.StartsWith(start) && m[30..34] == row);
        Assert.Contains(action + ends, buff);
        string removal = Convert.ToHexString(InstanceBuffsPoe2.RemoveBuff(s.PlayerId, Convert.ToUInt16(buff[26..30], 16)));
        Assert.DoesNotContain(removal, first);
        var second = Added(5, 8.9, true);
        Assert.Contains(removal, second);
        Assert.DoesNotContain(second, m => m.StartsWith(start) && m[30..34] == row);   // none left, and the further use gives none
    }

    // Game_POE2_UNTRIED decides about the buff alone: the monster's Corrupted Blood is the same either way.
    [Theory]
    [InlineData("corrupted_blood", true)]
    [InlineData("all", true)]
    [InlineData(null, false)]
    [InlineData("skill_additional_usage_condition_usages", false)]
    public void The_client_is_told_a_monsters_corrupted_blood_once_the_name_is_opened(string? names, bool told)
    {
        if (!HitSupports) return;
        var s = Armed("Infernal Cry", "Corrupting Cry I", Many);
        s.Untried = InstanceSessionPoe2.UntriedFrom(names);
        var def = s.Buffs.Find("corrupted_blood")!;
        List<byte[]> sent = [.. s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 5, 0), 1), .. s.Handle(Release, 1.02)];
        for (double t = 1.03; t < 2.5; t += Frame) sent.AddRange(s.Tick(t));
        double held = s.MonsterCorruptedBlood(0);
        Assert.True(held > 0);
        if (!told)
        {
            Assert.DoesNotContain(sent, m => IdOf(m) == InstanceBuffsPoe2.AddBuffId && BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(15)) == def.Row);
            return;
        }
        var buff = sent.Last(m => IdOf(m) == InstanceBuffsPoe2.AddBuffId && BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(15)) == def.Row);
        Assert.Equal([3u, (uint)held, 0u, (uint)((held - (int)held) * 100)], Enumerable.Range(0, 4).Select(k => BinaryPrimitives.ReadUInt32BigEndian(buff.AsSpan(buff.Length - 16 + 4 * k))));
    }
}
