using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Ravenous Swarm (InstanceSessionPoe2.RavenousSwarm.cs) with the real gem and monster data.</summary>
public class RavenousSwarmPoe2Tests
{
    const double Frame = 1 / 30.0;
    const string Variety = "Metadata/Monsters/Daemon/RavenousSwarmPlayer/RavenousSwarmPlayerSummoned";
    static Poe2Gems.Gem Gem => PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == "RavenousSwarmPlayer");
    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));   // the session's own come from the working directory
    static bool Ready => PresetWorldPoe2.Ready && PresetWorldPoe2.Minion(Variety, 40) is not null;

    static Poe2Monster Still(int x, int armour = 0) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
        new MonsterObjectPoe2(x, 200, 100_000_000, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, armour) };

    static InstanceSessionPoe2 World(int level, bool switchedOn, params Poe2Monster[] monsters)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [new SavedGem(Gem.Hash, level, 0)], monsters);
        (s.CombatRules, s.RavenousSwarm, s.HitTypes) = (true, switchedOn, HitTypes.Value);
        return s;
    }

    // The first time each number of swarms was there, from the start to `to`.
    static List<(double At, int Count)> Watch(InstanceSessionPoe2 s, double from, double to)
    {
        var steps = new List<(double, int)>();
        int had = s.MinionIds.Count;
        for (double t = from; t < to; t += Frame)
        {
            s.Tick(t);
            if (s.MinionIds.Count != had) steps.Add((t, had = s.MinionIds.Count));
        }
        return steps;
    }

    [Fact]
    public void It_plays_unless_it_is_turned_off() =>
        Assert.Equal(Environment.GetEnvironmentVariable("Game_POE2_RAVENOUS_SWARM") != "0", InstanceSessionPoe2.RavenousSwarmDefault);

    [Theory]
    [InlineData(1, 3)]
    [InlineData(20, 5)]
    public void A_swarm_comes_every_half_second_up_to_the_gems_number_and_stays(int level, int most)
    {
        if (!Ready) return;
        var s = World(level, true, Still(220));
        var steps = Watch(s, 0.1, 12);
        Assert.Equal(Enumerable.Range(1, most), steps.Select(x => x.Count));
        for (int k = 1; k < steps.Count; k++) Assert.InRange(steps[k].At - steps[k - 1].At, 0.5 - 2 * Frame, 0.5 + 2 * Frame);
        Assert.All(s.MinionIds, id => Assert.Equal(Variety, s.MinionVariety(id)));
    }

    // virtual_ravenous_swarm_maximum_swarm_count (1.0.1: 0x14280fa90): the gem's number, the supports' limit and the temporary minions', twice with
    // skill_has_double_limit.
    [Theory]
    [InlineData(20, "Overabundance I", 0, 6)]
    [InlineData(1, "Overabundance II", 0, 4)]
    [InlineData(20, null, 2, 7)]
    [InlineData(20, "Overabundance I", 1, 7)]
    public void Its_limit_grows_with_a_support_and_the_temporary_minions(int level, string? support, int temporary, int most)
    {
        if (!Ready) return;
        List<SavedGem> gems = [new(Gem.Hash, level, 0)];
        if (support is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(220)]);
        (s.CombatRules, s.RavenousSwarm, s.HitTypes) = (true, true, HitTypes.Value);
        if (temporary > 0) s.BonusPlayerStats["temporary_minion_limit_+"] = temporary;
        Assert.Equal(Enumerable.Range(1, most), Watch(s, 0.1, 12).Select(x => x.Count));
    }

    // The client's manager of the swarms (0x141afb770), fed with what the server sends: an entry whose object was not looked up before
    // the next one comes is dropped, and an entry's speed is 0 until it is told.
    private sealed class SwarmClient(uint player)
    {
        public uint? Skill;
        public readonly Dictionary<uint, (float Speed, bool Attacks, bool Found)> Swarms = [];
        public int Lost;
        public void Frame(IEnumerable<byte[]> messages)
        {
            foreach (var m in messages)
            {
                if (m.Length < 17 || BinaryPrimitives.ReadUInt16BigEndian(m) is not (0x2ff or 0x300) || BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13)) != 0xebc4) continue;
                Assert.Equal(player, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)));
                Assert.Equal(m.Length - 17, BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(15)));
                var d = m.AsSpan(17);
                if (BinaryPrimitives.ReadUInt16BigEndian(m) == 0x2ff)
                {
                    Assert.Null(Skill);
                    Skill = BinaryPrimitives.ReadUInt32LittleEndian(d);
                    Assert.Equal([0, 0], d[4..].ToArray());
                    continue;
                }
                Assert.NotNull(Skill);
                uint id = BinaryPrimitives.ReadUInt32LittleEndian(d[2..]);
                int what = BinaryPrimitives.ReadUInt16LittleEndian(d);
                Assert.Equal(what == 4 ? 10 : 6, d.Length);
                if (what == 0) Skill = id;
                else if (what == 1)
                {
                    foreach (uint gone in Swarms.Where(s => !s.Value.Found).Select(s => s.Key).ToList()) { Swarms.Remove(gone); Lost++; }
                    Swarms.Add(id, default);
                }
                else if (what == 4) Swarms[id] = Swarms[id] with { Speed = BinaryPrimitives.ReadSingleLittleEndian(d[6..]) };
                else Swarms[id] = Swarms[id] with { Attacks = what == 3 };
            }
            foreach (uint id in Swarms.Keys.ToList()) Swarms[id] = Swarms[id] with { Found = true };
        }
    }

    [Fact]
    public void The_clients_manager_draws_each_swarm_at_its_walking_speed()
    {
        if (!Ready) return;
        var s = World(20, true, Still(215));
        s.SwarmClouds = true;
        var client = new SwarmClient(s.PlayerId);
        for (double t = 0.1; t < 6; t += Frame) client.Frame(s.Tick(t));
        Assert.Equal(InstanceGemsPoe2.GemSkillId(0), client.Skill);
        Assert.Equal(s.MinionIds.Order(), client.Swarms.Keys.Order());
        Assert.Equal((5, 0), (client.Swarms.Count, client.Lost));
        Assert.All(client.Swarms.Values, x => Assert.Equal((24f, true, true), x));
        // Off and on again: other objects, the same manager.
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 1, 0), 6);
        for (double t = 6; t < 7; t += Frame) client.Frame(s.Tick(t));
        Assert.Empty(s.MinionIds);
        client.Swarms.Clear();          // they go with their objects
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 1, 0), 7);
        for (double t = 7; t < 12; t += Frame) client.Frame(s.Tick(t));
        Assert.Equal(5, client.Swarms.Count);
        Assert.Equal(s.MinionIds.Order(), client.Swarms.Keys.Order());
    }

    [Fact]
    public void Without_its_switch_the_client_hears_of_no_swarm_manager()
    {
        if (!Ready) return;
        var s = World(20, true, Still(215));
        s.SwarmClouds = false;
        var client = new SwarmClient(s.PlayerId);
        for (double t = 0.1; t < 4; t += Frame) client.Frame(s.Tick(t));
        Assert.Equal(5, s.MinionIds.Count);
        Assert.Null(client.Skill);
    }

    // 40 units are about 37 cells.
    [Fact]
    public void Without_an_enemy_within_four_metres_none_comes()
    {
        if (!Ready) return;
        Assert.Empty(Watch(World(20, true, Still(260)), 0.1, 5));
        Assert.NotEmpty(Watch(World(20, true, Still(225)), 0.1, 5));
    }

    [Fact]
    public void Switched_off_the_skill_does_nothing()
    {
        if (!Ready) return;
        var s = World(20, false, Still(220));
        int life = s.MonsterLife(0);
        Assert.Empty(Watch(s, 0.1, 5));
        Assert.Equal(life, s.MonsterLife(0));
    }

    // A normal monster's armour breaks three times as fast (InstanceSessionPoe2.ArmourBreak.cs).
    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 127)]
    public void Their_hits_poison_and_break_armour_and_reach_no_enemy_farther_away(int level, int broken)
    {
        if (!Ready) return;
        var s = World(level, true, Still(215, 1_000_000), Still(262, 1_000_000));
        int life = s.MonsterLife(0), far = s.MonsterLife(1), armour = s.MonsterArmour(0, 0);
        bool poisoned = false;
        double t = 0.1;
        for (; t < 8 && s.MonsterArmour(0, t) == armour; t += Frame) { s.Tick(t); }
        Assert.Equal(3 * broken, armour - s.MonsterArmour(0, t));
        for (double end = t + 3; t < end; t += Frame) { s.Tick(t); poisoned |= s.HasBuff(s.MonsterId(0), "poison", t); }
        Assert.True(poisoned && s.MonsterLife(0) < life);
        Assert.Equal(far, s.MonsterLife(1));
        Assert.Equal(1_000_000, s.MonsterArmour(1, t));
    }

    // One Impale a hit, its stored damage added to that hit (InstanceSessionPoe2.Impale.cs); it is not one the player has extracted.
    [Fact]
    public void Each_hit_extracts_one_impale()
    {
        if (!Ready) return;
        const int most = 4;
        (List<int> Left, int Lost, int Yours) Fight(double each)
        {
            var s = World(20, true, Still(215));
            for (int k = 0; each > 0 && k < most; k++)
                _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ImpaleMonster", 0, each, 1, Poe2StartingSkills.WeaponAttackId, 0.05, false)!).Count();
            int Count() => ((System.Collections.IDictionary)WornStats.Get(s, "_impales")!)[0] is System.Collections.ICollection on ? on.Count : 0;
            int life = s.MonsterLife(0);
            List<int> left = [Count()];
            for (double t = 0.1; t < 8; t += Frame)
            {
                s.Tick(t);
                if (Count() != left[^1]) left.Add(Count());
            }
            Assert.False(s.HasBuff(s.MonsterId(0), "impaled_debuff", 8));
            object had = WornStats.Get(s, "_impalesExtracted")!;
            return (left, life - s.MonsterLife(0), (int)had.GetType().GetMethod("Within")!.Invoke(had, [20.0, 8.0])!);
        }
        var plain = Fight(0);
        var with = Fight(1_000_000);
        Assert.Equal([4, 3, 2, 1, 0], with.Left);
        Assert.Equal(0, with.Yours);
        double stored = 1_000_000 * InstanceSessionPoe2.ImpalePercent / 100.0;
        Assert.True(with.Lost - plain.Lost >= most * stored * 0.95, $"{with.Lost} against {plain.Lost}");
    }

    // Its MinionType is Invulnerable and its monster cannot be targeted: what it hits goes on for the player, and a swing at it takes
    // nothing, stuns nothing and sends nothing (the client logged "InterruptActionsForDuration ... doesn't have the animation" for it).
    [Fact]
    public void No_monster_turns_on_a_swarm_or_harms_it()
    {
        if (!Ready) return;
        var s = World(20, true, Still(210));
        (s.StunMessages, s.StunRandom, s.CombatRandom) = (true, new ItemWorldPoe2.Always(0), new ItemWorldPoe2.Always(0));
        Watch(s, 0.1, 3);
        uint id = s.MinionIds[0];
        object state = ((Array)WornStats.Get(s, "_monsterStates")!).GetValue(0)!;
        state.GetType().GetField("Grudge")!.SetValue(state, id);
        WornStats.Call(s, "MonsterTarget", 0, (210, 200), (200, 200), 3.0);
        Assert.Null(state.GetType().GetField("Target")!.GetValue(state));
        Assert.Null(state.GetType().GetField("Grudge")!.GetValue(state));
        var swing = new Poe2Monsters.Attack(5_000, 5_000, 1000, 7, 21391, 26777);
        Assert.Empty((IEnumerable<byte[]>)WornStats.Call(s, "MonsterHitMinion", 0, swing, id, 3.0)!);
        Assert.Contains(id, s.MinionIds);
    }

    [Fact]
    public void They_go_with_the_skill_and_come_back_with_it()
    {
        if (!Ready) return;
        var s = World(20, true, Still(220));
        Watch(s, 0.1, 5);
        Assert.Equal(5, s.MinionIds.Count);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 1, 0), 5);
        Watch(s, 5, 5.2);
        Assert.Empty(s.MinionIds);
        Watch(s, 5.2, 8);
        Assert.Empty(s.MinionIds);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 1, 0), 8);
        Watch(s, 8, 12);
        Assert.Equal(5, s.MinionIds.Count);
    }
}
