using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>PoE2 experience from kills and level-ups (PORTING-POE2.md, wave 24).</summary>
public class ExperiencePoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    static readonly byte[] PunchZombie = Convert.FromHexString("01A500000001020400FF08000010010000" + "00D2" + "000000C8");
    static readonly uint[] LevelStarts = [0, 30, 100];
    const uint Player = InstanceSessionPoe2.DefaultPlayerId;

    // A level 1 Warrior at (200, 200) with some experience, one zombie (life 1, level 2, 18 experience × 150 %) at
    // (210, 200) that does not fight back.
    static InstanceSessionPoe2 InWorld(uint experience, List<int>? levels = null, List<(uint Experience, uint Gold)>? progress = null)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], ExperienceMultiplier: 150);
        var stats = new Poe2Monsters.LevelStats(2, 1, 0, 18, 0, 0, 0);
        var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(210, 200, 1, MonsterObjectPoe2.BaseComponents),
            variety, stats);
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 46, ClassRow: 6, Experience: experience,
            Skills: WarriorSkills);
        var session = new InstanceSessionPoe2(player, monsters: [zombie], random: new Random(1), levelStarts: LevelStarts,
            onLevel: levels is null ? null : levels.Add, gold: 12,
            onProgress: progress is null ? null : (e, g) => progress.Add((e, g)));
        session.Handle(AreaGenerated, 0);
        return session;
    }

    [Fact]
    public void A_kill_reports_the_experience_and_the_gold_to_save()
    {
        var progress = new List<(uint Experience, uint Gold)>();
        var session = InWorld(0, progress: progress);

        session.Handle(PunchZombie, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);   // the client lets go at once
        session.Tick(1);

        Assert.Equal([(27u, 12u)], progress);
    }

    [Fact]
    public void The_experience_is_a_player_component_update()
    {
        Assert.Equal("02F9" + "00001000" + "00000000" + "00" + "0000" + "07" + "06" + "0100" + "1B000000",
            Convert.ToHexString(InstanceProgressionPoe2.PlayerExperience(0x1000, 27)));
    }

    [Fact]
    public void A_kill_gives_the_monsters_experience()
    {
        var session = InWorld(0);

        session.Handle(PunchZombie, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);   // the client lets go at once
        var kill = session.Tick(1);

        Assert.Equal(InstanceProgressionPoe2.PlayerExperience(Player, 27), kill[^1]);
        Assert.Equal(27u, session.Experience);
        Assert.Equal(1, session.Level);
    }

    [Fact]
    public void A_new_level_raises_and_refills_life_and_mana()
    {
        var levels = new List<int>();
        var session = InWorld(10, levels);

        session.Handle(PunchZombie, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);   // the client lets go at once
        var kill = session.Tick(1);

        // Level 2 Warrior: 16 + 12 × 2 + 2 × 15 strength life, 30 + 4 × 2 + 2 × 7 intelligence mana.
        Assert.Equal([InstanceProgressionPoe2.PlayerExperience(Player, 37),
            .. InstanceCombatPoe2.PlayerStatsUpdate(Player, [.. Poe2CharacterStats.For(Poe2Classes.Of(CharacterClass.Warrior), 2).Stats, .. QuiverPoe2Tests.EmptyHands]),
            InstanceCombatPoe2.LifeUpdate(Player, 70), InstanceCombatPoe2.LifeUpdate(Player, 52, InstanceCombatPoe2.ManaPool)],
            kill.TakeLast(9).Take(6));
        Assert.Equal("003A", Convert.ToHexString(kill[^3], 0, 2));   // the passive tree with the new level (wave 28)
        // The attacks' records again, with the new level's accuracy, and their entries of the skill bar.
        Assert.Equal(["02F9", "0066"], kill.TakeLast(2).Select(m => Convert.ToHexString(m, 0, 2)));
        Assert.Equal(2, session.Level);
        Assert.Equal(70, session.PlayerLife);
        Assert.Equal([2], levels);
    }

    [Fact]
    public void Experience_stops_at_the_last_levels_start()
    {
        var session = InWorld(95);

        session.Handle(PunchZombie, 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);   // the client lets go at once
        var kill = session.Tick(1);

        Assert.Equal(100u, session.Experience);
        Assert.Contains(InstanceProgressionPoe2.PlayerExperience(Player, 100), kill);
    }

    static (InstanceSessionPoe2 Session, List<(uint Experience, uint Gold)> Progress) Field(uint experience, params (int Life, int Worth)[] monsters)
    {
        var progress = new List<(uint, uint)>();
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents], ExperienceMultiplier: 100);
        var list = monsters.Select((m, i) => new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(210 + i, 200, (uint)m.Life, MonsterObjectPoe2.BaseComponents),
            variety, new Poe2Monsters.LevelStats(2, m.Life, 0, m.Worth, 0, 0, 0))).ToList();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 46, ClassRow: 6, Experience: experience, Skills: WarriorSkills),
            monsters: list, random: new Random(1), levelStarts: LevelStarts, gold: 12, onProgress: (e, g) => progress.Add((e, g)));
        session.Handle(AreaGenerated, 0);
        return (session, progress);
    }

    [Fact]
    public void One_kill_over_two_levels_ends_where_small_kills_end()
    {
        (int Level, uint Experience, int Life, int Mana, uint Saved) Kill(params int[] worth)
        {
            var (s, progress) = Field(5, [.. worth.Select(w => (10, w))]);
            for (int i = 0; i < worth.Length; i++) _ = s.DamageMonsterQuietly(i, 10, 0.5).Count();
            s.Tick(0.6);
            Assert.Equal(worth.Length, progress.Count);
            var (again, _) = Field(progress[^1].Experience, (10, 1));
            Assert.Equal((s.Level, s.Experience), (again.Level, again.Experience));
            return (s.Level, s.Experience, s.PlayerLife, s.PlayerMana, progress[^1].Experience);
        }
        var big = Kill(120);
        Assert.Equal((3, 100u, 100u), (big.Level, big.Experience, big.Saved));
        Assert.Equal(big, Kill(30, 40, 50));
        Assert.Equal(82, big.Life);                                        // 58 + 2 x 12: the pools of level 3, filled
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_blow_on_its_way_when_a_cull_kills_wins_nothing_more(bool inOneTick)
    {
        var (s, progress) = Field(5, (1000, 20));
        s.BonusPlayerStats["culling_strike"] = 1;
        _ = s.DamageMonsterQuietly(0, 950, 0).Count();
        s.Schedule(0.9, t => s.DamageMonsterQuietly(0, 500, t));          // after the punch's contact
        s.Handle(PunchZombie, 0);
        s.Handle(InstanceCombatPoe2Tests.Release, 0);
        var sent = new List<byte[]>();
        if (inOneTick) sent.AddRange(s.Tick(2));
        else for (double t = 0.02; t < 2; t += 0.02) sent.AddRange(s.Tick(t));
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Single(sent, m => m.SequenceEqual(InstanceCombatPoe2.LifeUpdate(s.MonsterId(0), 0)));
        Assert.Equal(25u, s.Experience);
        Assert.Single(progress);
        s.Tick(5);
        Assert.Single(progress);
    }
}
