using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using S = GameServer.Core.Tests.SkillsWestWorldPoe2;
using W = GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The warcry Intimidate with the real gem data (InstanceSessionPoe2.Intimidate.cs).</summary>
public class IntimidatePoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && PresetWorldPoe2.Gems.Triggered("TriggeredIntimidateShockwavePlayer") is not null;
    const int Life = 1_000_000;

    // Intimidate in the first slot, `skill` in the second, monsters at these places.
    static InstanceSessionPoe2 World(string skill, int wieldable, params (int X, int Y)[] at)
    {
        SavedGem Gem(string name, int slot) => new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SkillKind).Hash, 1, slot);
        List<Poe2Monster> monsters = [.. at.Select(c => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(c.X, c.Y, Life, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique }))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [Gem("Intimidate", 0), Gem(skill, 1)], monsters);
        s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == wieldable && Poe2Items.IsGearBase(t) && Item.CanSerialize(t.Components))
            .OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static List<byte[]> Use(InstanceSessionPoe2 s, byte slot, double at, uint? target = null)
    {
        uint skill = InstanceGemsPoe2.GemSkillId(slot);
        var sent = new List<byte[]>();
        sent.AddRange(s.Handle(target is uint id ? PresetWorldPoe2.UseOn(skill, id, 205, 200) : PresetWorldPoe2.UseAt(skill, 5, 0), at));
        sent.AddRange(s.Handle(Convert.FromHexString("01AC00"), at + 0.05));
        for (double t = at + 0.05; t < at + 1.95; t += 1 / 30.0) sent.AddRange(s.Tick(t));
        return sent;
    }

    [Fact]
    public void The_warcry_intimidates_the_monsters_within_its_radius_for_eight_seconds()
    {
        if (!Ready) return;
        var s = World("Rolling Slam", 5, (205, 200), (290, 200));
        Use(s, 0, 1);
        Assert.True(s.MonsterIntimidated(0, 3));
        Assert.False(s.MonsterIntimidated(1, 3));
        Assert.Equal(0.9, s.MonsterDamageMore(0, 3), 9);
        Assert.Equal(1, s.MonsterDamageMore(1, 3), 9);
        Assert.Single(s.BuffsOn(s.MonsterId(0)));
        double first = Enumerable.Range(0, 1000).Select(k => 1 + k * 0.01).First(t => s.MonsterIntimidated(0, t)), end = first;
        while (s.MonsterIntimidated(0, end)) end += 0.01;
        Assert.InRange(end, 8.9, 10.9);     // 8 s from the shout, which is within the second of its action
    }

    [Fact]
    public void The_warcry_passes_over_a_boss_that_is_away()
    {
        if (!Ready) return;
        var s = World("Rolling Slam", 5, (205, 200));
        s.OverrideBoss("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", new() { Immobile = true, Phases = [new("one") { Moves = [] }] });
        WornStats.Call(s, "ArriveBosses");
        s.MakeUntargetable(0, 3, 1);
        Use(s, 0, 1);
        Assert.Equal((false, 0), (s.MonsterIntimidated(0, 3), s.EmpoweredAttacks));
        Use(s, 0, 30);
        Assert.True(s.MonsterIntimidated(0, 32));
        Assert.True(s.EmpoweredAttacks > 0);
    }

    [Fact]
    public void An_empowered_melee_attack_sets_off_a_shockwave_that_wounds_those_beside_the_one_struck()
    {
        if (!Ready) return;
        // The second monster stands outside the strike and inside the shockwave's radius.
        (double Struck, double Beside, int Shown) Strike(bool shout)
        {
            var s = World("Armour Breaker", 5, (205, 200), (205, 206));
            if (shout) Use(s, 0, 1);
            var (struck, beside) = (s.MonsterLife(0), s.MonsterLife(1));
            uint further = InstanceGemsPoe2.FurtherSkillId(0);
            byte[] id = [(byte)(further >> 24), (byte)(further >> 16), (byte)(further >> 8), (byte)further];
            var sent = Use(s, 1, 4, s.MonsterId(0));
            return (struck - s.MonsterLife(0), beside - s.MonsterLife(1), sent.Count(m => m[0] == 0x01 && m[1] != 0xcd && m.AsSpan().IndexOf(id) > 0));
        }
        var (plain, none, silent) = Strike(false);
        Assert.True(plain > 0);
        Assert.Equal(0, none);
        Assert.Equal(0, silent);
        var (struck, wave, shown) = Strike(true);
        Assert.True(struck > plain, $"{struck} {plain}");
        Assert.True(wave > 0 && wave < struck, $"{wave} {struck}");
        Assert.Equal(1, shown);
    }

    const string Shout = "IntimidatePlayer", Wave = "TriggeredIntimidateShockwavePlayer", Rolling = "RollingSlamPlayer", Boneshatter = "BoneshatterPlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    static double WaveShare(int level) => 1 + PresetWorldPoe2.Gems.Triggered(Wave)!.At(level)!.Combat!.Sets![0].Multiplier / 10_000.0;

    // The buff's row carries no values in its message (buffs.json).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_client_is_shown_it_for_the_eight_seconds(int level)
    {
        if (!Ready) return;
        var s = W.Fight(Shout, level, 0, [S.Still(230, 200), S.Still(250, 200)], wear: [S.Base(5)]);
        var sent = S.Use(s, 1, 3, 1);
        Assert.True(s.MonsterIntimidated(0, 3));            // a unit of radius is a cell
        Assert.False(s.MonsterIntimidated(1, 3));
        ushort row = (ushort)PresetWorldPoe2.BuffRows.Find("intimidated")!.Row;
        Assert.Contains(sent, m => Enumerable.Range(1, 60).Any(n => m.Message.AsSpan().SequenceEqual(
            InstanceBuffsPoe2.AddBuff(s.MonsterId(0), (ushort)n, row, s.PlayerId, 0, seconds: 8))));
        Assert.Equal((0.9, 1), (Math.Round(s.MonsterDamageMore(0, 3), 9), s.MonsterDamageMore(1, 3)));
    }

    // "Empowers an Attack for every 10 Power (max 50)", one at least when any enemy is near.
    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(1, 1, 1)]
    [InlineData(20, 29, 2)]
    [InlineData(20, 30, 3)]
    [InlineData(1, 60, 5)]
    public void It_empowers_an_attack_for_each_ten_power(int level, int power, int attacks)
    {
        if (!Ready) return;
        var s = W.Fight(Shout, level, 0, [.. Enumerable.Range(0, power).Select(k => S.Still(205 + k % 5, 200 + k / 5)), S.Still(300, 200)], wear: [S.Base(5)]);
        S.Use(s, 1, 3, 1);
        Assert.Equal(attacks, s.EmpoweredAttacks);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(1, 20)]
    [InlineData(20, 20)]
    public void The_shockwave_deals_its_share_as_far_as_its_radius(int level, int quality)
    {
        if (!Ready) return;
        // The first alone is in the swing: each enemy struck sends out a wave of its own. From the tenth on they stand a cell apart beside it.
        List<(double At, int Monster, double Life)> Strike(int quality, bool shout)
        {
            var s = W.Fight(Shout, level, quality, [.. Enumerable.Range(0, 30).Select(k => S.Still(k is > 0 and < 10 ? 300 : 206, 200 + k))], wear: [S.Base(5)], others: [(Boneshatter, 1)]);
            if (shout) S.Use(s, 1, 3, 1);
            return W.Hits(s, 3, 4.5, 30, target: 0, slot: 1);
        }
        double plain = Assert.Single(Strike(0, false)).Life, wave = plain * 1.1 * WaveShare(level) / W.Share(Boneshatter, 1, 0);
        var hits = Strike(quality, true);
        Near(plain * 1.1 + wave, hits.Where(h => h.Monster == 0).Sum(h => h.Life));
        Near(wave, hits.Where(h => h.Monster == 12).Sum(h => h.Life));
        int far = hits.Max(h => h.Monster);
        Assert.Equal((int)(14 + quality * 0.15), far);      // whole cells; these enemies have no size
        Assert.InRange(far - Strike(0, true).Max(h => h.Monster), quality == 0 ? 0 : 2, quality == 0 ? 0 : 4);
    }

    // "on up to the first 5 enemies Hit"; client 1.0.1 has the number by level, 7 at the 20th.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 1)]
    [InlineData(1, 3)]
    [InlineData(20, 9)]
    public void Each_of_the_first_five_enemies_an_attack_hits_gives_one(int level, int enemies)
    {
        if (!Ready) return;
        double Lost(bool shout)
        {
            var s = W.Fight(Shout, level, 0, [.. Enumerable.Range(0, enemies).Select(k => S.Still(212, 200))], wear: [S.Base(5)], others: [(Rolling, 1)]);
            if (shout) S.Use(s, 1, 3, 1);
            var hits = W.Hits(s, 3, 6, enemies, aim: (12, 0), slot: 1).Where(h => h.Monster == 0).ToList();
            Assert.Equal(2, hits.Count);
            return hits.Sum(h => h.Life);
        }
        double plain = Lost(false), weapon = plain / (W.Share(Rolling, 1, 1) + W.Share(Rolling, 1, 2));
        Near((plain + Math.Min(level == 20 ? 7 : 5, enemies) * weapon * WaveShare(level)) * 1.1, Lost(true));
    }

    [Fact]
    public void An_attack_with_a_bow_is_not_empowered()
    {
        if (!Ready) return;
        var bow = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Lightning Arrow").Weapons![0];
        var s = World("Lightning Arrow", bow, (205, 200));
        Use(s, 0, 1);
        int before = s.EmpoweredAttacks;
        Assert.True(before > 0);
        Use(s, 1, 4, s.MonsterId(0));
        Assert.Equal(before, s.EmpoweredAttacks);
    }
}
