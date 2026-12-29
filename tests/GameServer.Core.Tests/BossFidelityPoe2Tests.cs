using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Wave 89: the boss moves' numbers against the game data (scripts/re/poe2/boss_skill_audit.py), the bosses'
/// basic actions (stance changes and emerges as 0x1c8 with the ActionTypes HASH16 &amp; 0x3fff skill id) and the single
/// boss damage scale (Game_POE2_BOSS_DAMAGE_SCALE).</summary>
public class BossFidelityPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    static readonly Poe2Monsters.LevelStats Level2 = new(2, 20, 10, 10, 0, 0, 0);
    const uint BossId = 0x1001;
    const string Beira = Act1BossScripts.Beira;

    static readonly Poe2Bosses Table = Poe2Bosses.Parse("""
        {"bosses": [
         {"id":"Metadata/Monsters/Hags/UrchinHagBoss","row":237,"name":"Beira of the Rotten Pack","areas":[{"area":"G1_2","level":2}],
          "killFlag":"G1_2UrchinHagBossKilled","bar":true,"lifeMultiplier":98,"damageMultiplier":133,
          "skills":[{"effect":100,"id":"MeleeAtAnimationSpeedUnique","active":"melee","castMs":1000,"levels":[[1,500,600]]}]}
        ]}
        """);

    static readonly Poe2Monsters.Variety BeiraVariety = new(Beira, 237, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
        SharedStates: ["boss_life_bar", "first_aggro", "dead", "raising_wolves"], Name: "Beira of the Rotten Pack", AttackSpeed: 1695,
        MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 100, AttackLevels: [[1, 500, 600]]);

    static InstanceSessionPoe2 InWorld(BossScriptPoe2 script, bool basicActions)
    {
        var attack = Poe2Monsters.AttackOf(BeiraVariety, Level2);
        var beira = new Poe2Monster(Beira, 237, 2, new MonsterObjectPoe2(205, 200, 1000, BeiraVariety.Components,
            SharedStates: BeiraVariety.SharedStates, Skills: Poe2Bosses.SkillsFor(Table.Find(Beira)!, 2, attack)), BeiraVariety, Level2, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Skills: WarriorSkills),
            monsters: [beira], random: new Random(1))
        {
            BossTable = Table, BossBasicActions = basicActions,
            BossTapers = false,     // these count the life each hit leaves within the fight's first seconds; the taper has its own tests (BossSharedPoe2Tests)
        };
        session.OverrideBoss(Beira, script);
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static List<byte[]> Run(InstanceSessionPoe2 s, double from, double to, double step = 0.05)
    {
        var sent = new List<byte[]>();
        for (double t = from; t <= to + 1e-9; t += step) sent.AddRange(s.Tick(t));
        return sent;
    }

    static IEnumerable<byte[]> Damage(InstanceSessionPoe2 s, int amount, double now) =>
        ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(s, [0, amount, now])!).ToList();

    static readonly BossScriptPoe2 TwoPhases = new()
    {
        Phases = [new BossPhasePoe2("one"), new BossPhasePoe2("two", 0.5) { EnterBasicAction = "ChangeToStance2" }],
    };

    static byte[] Basic(uint id) => InstanceSkillsPoe2.ActionStarted(BossId, 205, 200, 205, 200, id, InstanceSessionPoe2.MonsterActionFlags);

    [Fact]
    public void Basic_action_ids_are_the_ActionTypes_HASH16_with_bit_29_and_miss_the_boss_skills()
    {
        // ActionTypes build 26744644: the HASH16 with bit 29 (0x142198dc0), as the client's own Interaction 0x2000C266.
        Assert.Equal(0x200016c7u, BossBasicActionsPoe2.SkillId("ChangeToStance1"));
        Assert.Equal(0x200016c4u, BossBasicActionsPoe2.SkillId("ChangeToStance2"));
        Assert.Equal(0x20004101u, BossBasicActionsPoe2.SkillId("Emerge"));
        Assert.Equal(0x2000239bu, BossBasicActionsPoe2.SkillId("Emerge2"));
        Assert.Null(BossBasicActionsPoe2.SkillId("NoSuchAction"));
        foreach (var name in BossBasicActionsPoe2.Hash16.Keys)
            Assert.False(BossBasicActionsPoe2.SkillId(name) is >= ActorSkillsPoe2.FirstSkillId and < ActorSkillsPoe2.FirstSkillId + 64, name);
    }

    [Fact]
    public void The_ot_table_agrees_with_the_Act_1_list_and_poe2db()
    {
        // poe2db's Beira page: "Actor basic actions: ChangeToStance1, ChangeToStance2".
        Assert.Equal(["ChangeToStance1", "ChangeToStance2"], BossBasicActionsPoe2.For(Beira));
        foreach (var (variety, actions) in Act1BossScripts.BasicActions)
            Assert.Equal(actions, BossBasicActionsPoe2.For(variety));
        Assert.Empty(BossBasicActionsPoe2.For("Metadata/Monsters/NoSuchBoss"));
    }

    [Fact]
    public void A_phase_plays_its_stance_change_and_a_reset_goes_back_to_stance_1()
    {
        var session = InWorld(TwoPhases, basicActions: true);
        Run(session, 0, 0.3);
        Damage(session, 600, 0.4);
        var sent = Run(session, 0.45, 0.8);
        Assert.Equal(1, session.BossPhase(0));
        Assert.Contains(sent, m => m.SequenceEqual(Basic(0x200016c4)));             // ChangeToStance2 in place

        typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(session, 0);
        var reset = session.Handle(Convert.FromHexString("006C0000"), 1);
        Assert.Contains(reset, m => m.SequenceEqual(Basic(0x200016c7)));            // ChangeToStance1 (no Immediate for Beira)
    }

    [Fact]
    public void Basic_actions_are_off_unless_switched_on_and_only_for_declared_actions()
    {
        var off = InWorld(TwoPhases, basicActions: false);
        Run(off, 0, 0.3);
        Damage(off, 600, 0.4);
        Assert.DoesNotContain(Run(off, 0.45, 0.8), m => m.SequenceEqual(Basic(0x200016c4)));

        var phase = new BossPhasePoe2("three", 0.2) { EnterBasicAction = "ChangeToStance3" };   // Beira does not declare it: nothing
        Assert.Null(BossBasicActionsPoe2.ForPhase(Beira, phase));
        // A stance change only where the phase names one: the number of a stance is not a phase's.
        Assert.Equal("ChangeToStance2", BossBasicActionsPoe2.ForPhase(Beira, new BossPhasePoe2("two", 0.5) { EnterBasicAction = "ChangeToStance2" }));
        Assert.Null(BossBasicActionsPoe2.ForPhase(Beira, new BossPhasePoe2("two", 0.5)));
        Assert.Null(BossBasicActionsPoe2.ForPhase(Beira, new BossPhasePoe2("two", 0.5) { EnterBasicAction = "Emerge" }));
    }

    [Fact]
    public void The_Act_1_phases_name_their_stance_change()
    {
        // Beira is created in stance2 (her pre-emerge Idle, Carrion_Crone.act): her phase 2 is no stance change.
        Assert.Null(Act1BossScripts.BeiraByGuides.Phases[1].EnterBasicAction);
        Assert.Null(BossBasicActionsPoe2.ForPhase(Act1BossScripts.Beira, Act1BossScripts.BeiraByGuides.Phases[1], "stance2"));
        Assert.Equal("ChangeToStance1", BossBasicActionsPoe2.ForIntro(Act1BossScripts.Beira, "stance2"));
        Assert.Null(BossBasicActionsPoe2.ForIntro(Act1BossScripts.Beira, null));
        Assert.Equal("ChangeToStance2", BossBasicActionsPoe2.ToStance(Act1BossScripts.Beira, "stance2"));
        Assert.Equal("ChangeToStance2", Act1BossScripts.MillerByGuides.Phases[1].EnterBasicAction);
        // The Executioner's stance2 is his pre-emerge stance (GuillotineExecutioner.act): "impatient" is no stance change,
        // nor his EASExecutionerChangeTo2h, whose clip lets the axe hang beside him. The Crowbell's bell is stance3 (CrowBell.act "with bell").
        Assert.Equal(BossPhasePoe2.NoBasicAction, Act1BossScripts.ExecutionerByGuides.Phases[1].EnterBasicAction);
        Assert.Null(BossBasicActionsPoe2.ForPhase(Act1BossScripts.Executioner, Act1BossScripts.ExecutionerByGuides.Phases[1]));
        Assert.Null(Act1BossScripts.ExecutionerByGuides.Phases[1].EnterEffect);
        Assert.Equal(["ChangeToStance2", "ChangeToStance3"], Act1BossScripts.CrowbellScript.Phases.Skip(1).Select(p => p.EnterBasicAction!));   // the rage, the bell
        foreach (var (keys, script) in Act1BossScripts.All)
            foreach (var p in script.Phases.Where(p => !string.IsNullOrEmpty(p.EnterBasicAction)))
                Assert.True(BossBasicActionsPoe2.Declares(keys[0], p.EnterBasicAction!), $"{keys[0]} {p.EnterBasicAction}");
    }

    [Fact]
    public void The_boss_damage_scale_is_one_number_that_can_be_one_to_one()
    {
        Assert.Equal(1.0, Poe2Bosses.ParseScale("1"));
        Assert.Equal(1.0, Poe2Bosses.ParseScale("1.0"));
        Assert.Equal(0.75, Poe2Bosses.ParseScale("0,75"));
        Assert.Null(Poe2Bosses.ParseScale("0"));
        Assert.Null(Poe2Bosses.ParseScale("much"));
        Assert.Null(Poe2Bosses.ParseScale(null));
        // A hit built at 50 % for the monsters is doubled for 1:1, kept at 0.5.
        Assert.Equal(2.0, Poe2Bosses.Rescale(1.0, 50));
        Assert.Equal(1.0, Poe2Bosses.Rescale(0.5, 50));
        if (Poe2Bosses.DamageScaleOverride is null)
        {
            Assert.Equal(Poe2Monsters.DamageScalePercent / 100.0, Poe2Bosses.DamageScale);
            Assert.Equal(1.0, Poe2Bosses.HitRescale);
        }
        // Act 1 spells: the scale is their last factor.
        var full = Act1BossScripts.SpellDamage(40, 4.25, scale: 1.0);
        var half = Act1BossScripts.SpellDamage(40, 4.25, scale: 0.5);
        Assert.InRange(full.Max / (double)half.Max, 1.98, 2.02);
    }

    [Fact]
    public void Monster_spell_damage_matches_poe2db_for_Beira()
    {
        // poe2db (Beira, level 2): HagBossIceSpear 14.78–22.18 cold (BaseEffectiveness 4.25), GSCarrionCroneSpikeExplode
        // 15.65–23.48 (4.5), HagBossDetonateDead 43.49–65.23 (12.5), GSCarrionCroneWaveDamageShape 3.479–5.218 (1.0).
        foreach (var (effectiveness, min, max) in new[] { (4.25, 14.78, 22.18), (4.5, 15.65, 23.48), (12.5, 43.49, 65.23), (1.0, 3.479, 5.218) })
        {
            // B3's fit, within 0.1 % (poe2db rounds to four figures).
            Assert.InRange(effectiveness * Act1BossScripts.SpellBase(2) * 0.8, min * 0.999, min * 1.001);
            Assert.InRange(effectiveness * Act1BossScripts.SpellBase(2) * 1.2, max * 0.999, max * 1.001);
        }
    }

    static BossMovePoe2 MoveOf(string variety, string effect, int phase = 0) =>
        InstanceSessionPoe2.BossScripts.Find(variety)!.Phases[phase].Moves.First(m => m.Effect == effect);

    [Fact]
    public void The_audit_fixes_hold()
    {
        // Act 1 (GrantedEffectsPerLevel / GESSPL BaseMultiplier of the hit the move fires).
        Assert.Equal(3, MoveOf(Act1BossScripts.RustKing, "RustKingBossSummonSkeletonsGT", RustKingRecordedPoe2.Enabled ? 1 : 0).CooldownSeconds);
        Assert.Equal(1.5, MoveOf(Act1BossScripts.Crowbell, "DTTCrowbellLeapSlam").DamageMore);
        // The enraged leap is stance2's (CrowBell.act "enrage, no bell"); the bell phase is stance3: not among its moves.
        Assert.DoesNotContain(Act1BossScripts.CrowbellScript.Phases[2].Moves, m => m.Effect == "DTTCrowbellLeapSlamEnraged");
        Assert.Equal(2.35, MoveOf(Act1BossScripts.Crowbell, "DTTCrowbellLeapSlamEnraged", 1).DamageMore);
        Assert.Equal(1.4, MoveOf(Act1BossScripts.Crowbell, "CrowbellBellCharge", 2).DamageMore);
        Assert.Equal(3.0, MoveOf(Act1BossScripts.Devourer, "MudBurrowerEpicBurrowNoRetarget").DamageMore);
        Assert.Equal(1.25, MoveOf(Act1BossScripts.Brambleghast, "GTAzmeriCarnivorousPlantVineCascade").DamageMore);
        Assert.Equal(0.75, Act1BossScripts.KingInTheMistsScript.Phases[0].Moves.First(m => m.Effect == "GTVoodooKingVineCascade").DamageMore);   // (his recorded script: KingRecordedPoe2Tests)
        // Act 2/3: attacks are 1 + their BaseMultiplier, not one spell's ratio shared by the boss.
        const string torGul = "Metadata/Monsters/GiantSnakeSkeletonBoss/GiantSkeletonSnakeBoss_";
        Assert.Equal(2.0, MoveOf(torGul, "MAASGiantSnakeBossSweepLeft").DamageMore);
        Assert.Equal(2.5, MoveOf(torGul, "GASkeletonSnakeBossHeadSlam").DamageMore);
        Assert.Equal(2.5, MoveOf("Metadata/Monsters/PerennialKingHumanBoss", "GAPerennialKingSwordSlam").DamageMore);
        Assert.Equal(1.7, MoveOf("Metadata/Monsters/SerpentClanMonster/SerpentClanCasterBoss", "SerpentClanTailWhip").DamageMore);
        Assert.Equal(0.8, MoveOf("Metadata/Monsters/VaalMonsters/ViperNapuatzi/ViperNapuatzi", "MAASViperNapuatziSerpentStrike").DamageMore);
    }

    [Fact]
    public void Monster_base_damage_ignores_attack_time_as_Path_of_Building_says()
    {
        // PoB-PoE2 Spectres.lua: 617 of 619 monsters have baseDamageIgnoresAttackSpeed = true (none false), so their hit is
        // the level's damage × DamageMultiplier, not × the attack time (Poe2Monsters.AttackOf leaves it out). The flag is
        // the client's monster_base_disable_attack_time_scaling: its base damage calculator (0x1423c4810) multiplies by
        // the attack time only without it (Agents/docs/poe2-offence-calc.md, "Monsters").

        var slow = BeiraVariety with { AttackSpeed = 3000 };
        var fast = BeiraVariety with { AttackSpeed = 500 };
        Assert.Equal(Poe2Monsters.AttackOf(slow, Level2)!.MaximumDamage, Poe2Monsters.AttackOf(fast, Level2)!.MaximumDamage);
    }

    [Theory]
    [InlineData(new[] { 800 }, new[] { 750 }, "two")]
    [InlineData(new[] { 260, 290, 300 }, new[] { 750, 500, 250 }, "two three four")]
    [InlineData(new[] { 800, 800, 800 }, new[] { 750, 500, 250 }, "two three four")]
    public void A_blow_through_several_thresholds_stops_at_the_first(int[] hits, int[] left, string entered)
    {
        var order = new List<string>();
        BossPhasePoe2 Phase(string name, double below) => new(name, below) { OnEnter = (_, _) => { order.Add(name); return []; } };
        var s = InWorld(new BossScriptPoe2 { Phases = [new("one"), Phase("two", 0.75), Phase("three", 0.5), Phase("four", 0.25)] }, true);
        Run(s, 0, 0.3);
        double t = 0.4;
        for (int i = 0; i < hits.Length; i++, t += 5)
        {
            Damage(s, hits[i], t);
            Assert.Equal(left[i], s.MonsterLife(0));
            Run(s, t + 0.05, t + 4.95);
            Assert.Equal(i + 1, s.BossPhase(0));
        }
        Run(s, t, t + 5);
        Assert.Equal(entered, string.Join(' ', order));                 // each once, in order, none by itself later
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1.4)]
    public void A_move_under_way_at_a_phase_change_still_lands_and_is_not_picked_again(double at)
    {
        BossMovePoe2 Move(string name, double delay) => new(name) { Effect = "MeleeAtAnimationSpeedUnique", Shape = BossShape.Circle, RadiusCells = 12, DelaySeconds = delay, ActionSeconds = 2 };
        var s = InWorld(new BossScriptPoe2 { Phases = [new("one") { Moves = [Move("Locked", 1)] }, new("two", 0.5) { Moves = [Move("Later", 0.2)] }] }, false);
        var hurt = new List<double>();
        var actions = new List<double>();
        double changed = 0;
        for (int k = 0; k < 130; k++)
        {
            double t = k * 0.05;
            if (Math.Abs(t - at) < 0.01) Damage(s, 600, t);
            int life = s.PlayerLife;
            actions.AddRange(s.Tick(t).Where(m => m[0] == 1 && m[1] == 0xc8).Select(_ => t));
            if (s.PlayerLife != life) hurt.Add(t);
            if (changed == 0 && s.BossPhase(0) == 1) changed = t;
        }
        Assert.Equal(1, hurt[0] - actions[0], 1);                       // the first contact as if nothing had happened
        Assert.InRange(changed - actions[0], 2, 2.5);                   // the phase waits for its end
        Assert.True(hurt.Count > 2);
        Assert.All(actions.Skip(1).Zip(hurt.Skip(1)), p => Assert.Equal(0.2, p.Second - p.First, 1));
    }

    [Fact]
    public void Two_actors_of_one_script_wait_for_their_own_cooldowns()
    {
        List<((int X, int Y) From, double At)> Used(params int[] cells)
        {
            var used = new List<((int, int), double)>();
            var move = new BossMovePoe2("Big") { Effect = "MeleeAtAnimationSpeedUnique", Shape = BossShape.Circle, RadiusCells = 12, DelaySeconds = 0.5, ActionSeconds = 1, CooldownSeconds = 60,
                Use = (_, cast) => { used.Add((cast.From, cast.Start)); return []; } };
            var attack = Poe2Monsters.AttackOf(BeiraVariety, Level2);
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Skills: WarriorSkills), random: new Random(1),
                monsters: [.. cells.Select(x => new Poe2Monster(Beira, 237, 2, new MonsterObjectPoe2(x, 200, 1000, BeiraVariety.Components, SharedStates: BeiraVariety.SharedStates,
                    Skills: Poe2Bosses.SkillsFor(Table.Find(Beira)!, 2, attack)), BeiraVariety, Level2, attack))]) { BossTable = Table };
            s.OverrideBoss(Beira, new BossScriptPoe2 { Phases = [new("one") { Moves = [move] }] });
            s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            Run(s, 0, 70);
            return used;
        }
        var alone = Used(205);
        Assert.Equal(2, alone.Count);
        Assert.InRange(alone[1].At - alone[0].At, 60, 61);
        var both = Used(205, 195);
        Assert.Equal(alone, both.Where(u => u.From.X == 205));
        var other = both.Where(u => u.From.X == 195).ToList();
        Assert.Equal(2, other.Count);
        Assert.True(other[0].At < alone[0].At + 1);                     // the first one's use holds nothing back
        Assert.InRange(other[1].At - other[0].At, 60, 61);
    }
}
