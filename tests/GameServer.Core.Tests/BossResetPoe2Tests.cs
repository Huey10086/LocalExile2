using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The boss framework's start and reset as the client needs them (live 2026-12-01, Beira): the intro stance
/// change of a boss created in its pre-emerge stance (BossBase.ot introsequence, CTS1BossFightStart), the big bar hidden
/// by disable_life_bar after the player's death, the fight's states, adds and pending hits cleared, and a barrage hit at
/// each contact of its clip.</summary>
// (BossTapers = false: these scenes count the life each hit leaves, or kill in one blow, within a fight's first six seconds; the taper has its own tests, BossSharedPoe2Tests.)
public class BossResetPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] Resurrect = Convert.FromHexString("006C0000");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    static readonly Poe2Monsters.LevelStats Level2 = new(2, 20, 10, 10, 0, 0, 0);
    const string Beira = Act1BossScripts.Beira;
    const string Wolf = Act1BossScripts.BeiraWolf;
    const uint BossId = 0x1001;

    // Beira's melee, her wolf summon, her ice spear barrage and BossBase's starting effect, as bosses.py writes them.
    const string Json = """
        {"bosses": [
         {"id":"Metadata/Monsters/Hags/UrchinHagBoss","row":237,"name":"Beira of the Rotten Pack","areas":[{"area":"G1_2","level":2}],
          "killFlag":"G1_2UrchinHagBossKilled","bar":true,
          "skills":[
           {"effect":1198,"id":"MeleeAtAnimationSpeedUnique","active":"melee","castMs":1000,"levels":[[1,500,600]]},
           {"effect":6225,"id":"GTCarrionCroneWolfSummon","active":"geometry_trigger","castMs":1000,"levels":[[1,510,610]],"animation":"RaiseSpectre"},
           {"effect":6969,"id":"HagBossIceSpearBarrage","active":"empty_action_spell","castMs":3500,"levels":[[1,520,620]],"animation":"SpellProjectileCold"},
           {"effect":2735,"id":"CTS1BossFightStart","active":"change_to_stance1","castMs":1000,"levels":[[1,22701,28137]],"starting":true}
          ]}
        ]}
        """;

    static readonly Poe2Bosses Table = Poe2Bosses.Parse(Json);
    static readonly string[] States = ["boss_life_bar", "disable_life_bar", "first_aggro", "dead", "intro", "raising_wolves"];

    // Carrion_Crone.act: created in stance2 (her pre-emerge Idle), the barrage's clip ice_spear_combo_01 with five contacts.
    static readonly Poe2AnimationClips Clips = new(
        new Dictionary<string, Poe2AnimationClips.Variety>
        {
            [Beira] = new(["Metadata/Monsters/Hags/Carrion_Crone.ao"], false, true,
                new Dictionary<string, Poe2AnimationClips.Key>
                {
                    ["SpellProjectileCold"] = new([new Poe2AnimationClips.Entry("ice_spear_combo_01")]),
                    ["RaiseSpectre"] = new([new Poe2AnimationClips.Entry("raise_freeze_01")]),
                }, Stance: "stance2"),
        },
        new Dictionary<string, Poe2AnimationClips.Rig>
        {
            ["Metadata/Monsters/Hags/Carrion_Crone.ao"] = new("Art/Models/MONSTERS/Hags/rig.amd", new()
            {
                ["ice_spear_combo_01"] = new(3333, new() { ["contact"] = [502, 950, 1400, 1704, 2171] }),
                ["raise_freeze_01"] = new(4200, new() { ["contact"] = [400, 500, 600, 700, 800] }),
            }),
        },
        []);

    static Poe2Monster Monster(string id, ushort row, string[]? states, int x, uint life, bool dormant = false)
    {
        var v = new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states,
            AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 1,
            AttackLevels: [[1, 500, 600]]);
        var attack = Poe2Monsters.AttackOf(v, Level2);
        IReadOnlyList<GrantedSkillPoe2> skills = Table.Find(id) is { } boss ? Poe2Bosses.SkillsFor(boss, 2, attack) : [Poe2Monsters.Skill(attack!)];
        return new Poe2Monster(id, row, 2, new MonsterObjectPoe2(x, 200, life, v.Components, SharedStates: states, Skills: skills),
            v, Level2, attack) { Dormant = dormant };
    }

    static InstanceSessionPoe2 InWorld(BossScriptPoe2 script, int wolves = 0)
    {
        var monsters = new List<Poe2Monster> { Monster(Beira, 237, States, 215, 1000) };
        for (int n = 0; n < wolves; n++) monsters.Add(Monster(Wolf, 300, null, 215, 50, dormant: true));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Skills: WarriorSkills),
            monsters: monsters, random: new Random(1)) { BossTapers = false, BossTable = Table, AnimationClips = Clips };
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

    static bool IsPlayerLife(byte[] m) => m[0] == 0x01 && m[1] == 0xcf && m[2] == 0 && m[3] == 0 && m[4] == 0x10 && m[5] == 0;

    static void KillPlayer(InstanceSessionPoe2 s) =>
        typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(s, 0);

    // The StateMachine data of the update (0x2f9, component 12): state k's (value, flags).
    static (int Value, int Flags) StateIn(byte[] update, int k)
    {
        int at = update.Length - States.Length * 2 + 2 * k;
        return (update[at], update[at + 1]);
    }

    [Fact]
    public void A_boss_created_in_its_pre_emerge_stance_starts_with_its_change_to_stance_1()
    {
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one")] });
        var start = Run(session, 0, 0.1);
        Assert.True(session.BossFighting(0));
        // BossBase.ot's starting effect, after her own three skills (0x102 + 3), in place.
        Assert.Contains(start, m => m.SequenceEqual(InstanceSkillsPoe2.ActionStarted(BossId, 215, 200, 215, 200, 0x105,
            InstanceSessionPoe2.MonsterActionFlags)));
        Assert.Equal(0x105u, Table.Find(Beira)!.SkillId(InstanceSessionPoe2.IntroStanceEffect));
    }

    [Fact]
    public void The_barrage_hits_at_each_contact_of_its_clip()
    {
        var timing = Clips.Swing(Beira, "SpellProjectileCold", 0x8001, null, (1, 0), (1, 0), 3.5, melee: false).Timing!;
        Assert.Equal([0.502, 0.950, 1.400, 1.704, 2.171], timing.ContactsSeconds.Select(c => Math.Round(c, 3)));
        Assert.Equal(3.333, timing.DurationSeconds, 3);
    }

    [Fact]
    public void Dying_to_the_boss_hides_its_bar_and_clears_its_fight()
    {
        // A pending area hit far ahead, the wolves woken, the phase's state set: all of it must go with the reset.
        var late = BossMovePoe2.Custom("GTCarrionCroneWolfSummon", (b, cast) =>
        {
            b.Schedule(cast.Start + 30, t => b.HitCircle(b.PlayerCell(t), 50, (100, 100), t));
            return [.. b.Summon(Wolf, 2, b.Cell(cast.Start), 5, cast.Start), .. b.SetState("raising_wolves", 1)];
        }, cooldown: 100);
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [late] }] }, wolves: 2);
        Run(session, 0, 3);
        Assert.Equal(1, session.BossStateValue(0, "raising_wolves"));
        Assert.False(session.IsDormant(1));
        Assert.False(session.IsDormant(2));

        KillPlayer(session);
        var reset = session.Handle(Resurrect, 3.1);
        Assert.False(session.BossFighting(0));
        // The adds go: removed from the client, kept back for the next attempt.
        Assert.Contains(reset, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(BossId + 1)));
        Assert.Contains(reset, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(BossId + 2)));
        Assert.True(session.IsDormant(1));
        Assert.True(session.IsDormant(2));
        // One StateMachine update: disable_life_bar 1 (BossBase.ot on_state_disable_life_bar_1 hides the bar; boss_life_bar
        // 0 has no handler), every other state back to the type's default (flag 0).
        var update = reset.Last(m => m[0] == 0x02 && m[1] == 0xf9 && m[2] == 0 && m[3] == 0 && m[4] == 0x10 && m[5] == 0x01);
        Assert.Equal((1, 2), StateIn(update, 1));            // disable_life_bar
        Assert.Equal((0, 0), StateIn(update, 0));            // boss_life_bar
        Assert.Equal((0, 0), StateIn(update, 5));            // raising_wolves
        Assert.Equal(0, session.BossStateValue(0, "raising_wolves"));
        // Back to her pre-emerge stance: the ChangeToStance2 basic action HagBoss.ot declares.
        Assert.Contains(reset, m => m.SequenceEqual(BossBasicActionsPoe2.Message(BossId, (215, 200), "ChangeToStance2")!));
    }

    // Those that aggro with a step of their Transitionable (monster-emerge.json via "aggro": the Miller's Drowned) are new
    // objects at each call.
    [Fact]
    public void Adds_called_again_after_a_reset_step_their_transitionable_again()
    {
        var call = BossMovePoe2.Custom("GTCarrionCroneWolfSummon", (b, cast) => b.Summon(Wolf, 2, b.Cell(cast.Start), 5, cast.Start), cooldown: 100);
        string[] components = [.. MonsterObjectPoe2.BaseComponents, "StateMachine", "Transitionable"];
        Poe2Monster Add() => Monster(Wolf, 300, null, 215, 50, dormant: true) is var m
            ? m with { Object = m.Object with { Components = components }, Emerge = new(Via: Poe2MonsterEmerge.ViaAggro, OnTransition: true) } : null!;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Skills: WarriorSkills),
            monsters: [Monster(Beira, 237, States, 215, 1000), Add(), Add()], random: new Random(1)) { BossTable = Table, AnimationClips = Clips };
        session.OverrideBoss(Beira, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [call] }] });
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        int[] Steps(List<byte[]> sent) => [.. new uint[] { 1, 2 }.Select(k => sent.Count(m => m.SequenceEqual(
            InstanceProgressionPoe2.ComponentUpdate(BossId + k, (byte)Add().Object.ComponentIndex("Transitionable"), [InstanceSessionPoe2.RisenTransitionState]))))];

        Assert.Equal([1, 1], Steps(Run(session, 0, 3)));
        KillPlayer(session);
        session.Handle(Resurrect, 3.1);
        Assert.True(session.IsDormant(1) && session.IsDormant(2));
        Assert.Equal([1, 1], Steps(Run(session, 3.15, 9)));
    }

    [Fact]
    public void A_hit_the_first_attempt_scheduled_does_not_land_after_the_reset()
    {
        // A telegraph 30 s long: the player dies in between; the second attempt schedules its own 30 s after its start.
        var late = BossMovePoe2.Custom("GTCarrionCroneWolfSummon", (b, cast) =>
        {
            b.Schedule(cast.Start + 30, t => b.HitCircle(b.PlayerCell(t), 50, (100, 100), t));
            return [];
        }, cooldown: 1000);
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [late] }] });
        Run(session, 0, 3);
        KillPlayer(session);
        session.Handle(Resurrect, 3.1);
        int life = session.PlayerLife;
        Run(session, 3.2, 33.5, 0.5);                       // past the first attempt's 30 s, before the second's
        Assert.Equal(life, session.PlayerLife);
    }

    // Inevitable Agony (InstanceSessionPoe2.InevitableAgony.cs): 400 tracked in one attempt are not lost in the next, whichever way it ended.
    [Theory]
    [InlineData("", 600)]
    [InlineData("resurrect", 1000)]
    [InlineData("arena", 1000)]
    public void What_Inevitable_Agony_tracked_ends_with_the_attempt(string reset, int lowest)
    {
        var script = new BossScriptPoe2 { Phases = [new BossPhasePoe2("one")] };
        if (reset == "arena") script = script with { Arena = new BossArenaPoe2 { RadiusCells = 5, ResetAfterSeconds = 1 } };   // the player stands out of it
        var session = InWorld(script);
        Run(session, 0, 3);
        Assert.True(session.BossFighting(0));
        ((Dictionary<int, (double Until, int Percent, double Tracked)>)WornStats.Get(session, "_agonies")!)[0] = (6, 25, 400);
        if (reset == "resurrect")
        {
            KillPlayer(session);
            session.Handle(Resurrect, 3.1);
        }
        int least = 1000;
        for (double t = 3.15; t < 7; t += 0.05)
        {
            session.Tick(t);
            least = Math.Min(least, session.MonsterLife(0));
        }
        Assert.Equal(lowest, least);
    }

    // What the lost attempt put on her for a time goes with it: she is whole again and stays so.
    [Theory]
    [InlineData(false)]   // the player died
    [InlineData(true)]    // the player was out of the arena for the reset's time
    public void A_reset_leaves_nothing_of_the_fight_on_the_boss(bool left)
    {
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }], Arena = new() { RadiusCells = 60, ResetAfterSeconds = 2 } });
        Run(session, 0, 1);
        Assert.True(session.BossFighting(0));
        WornStats.Call(session, "SpellAddDot", 0, "poison:0", 50.0, 60.0, 1.0, "poison", null, null);
        WornStats.Call(session, "AddDebuff", 0, Activator.CreateInstance(typeof(InstanceSessionPoe2).GetNestedType("Debuff", System.Reflection.BindingFlags.NonPublic)!,
            "FlammabilityPlayer", Poe2SkillKinds.Kind.Curse, null, 60.0, 1.0, 1.0, new Dictionary<Poe2SkillKinds.Element, int> { [Poe2SkillKinds.Element.Fire] = 30 }, 0.0, 1.0));
        SkillsEastWorldPoe2.Freeze(session, 0, 4);   // a frozen boss does not count the time out of its arena
        session.HinderMonster(0, 0, 1).ToList();
        session.IntimidateMonster(0, 60, 1).ToList();
        bool Poisoned(double t) => session.HasBuff(BossId, "poison", t);
        Run(session, 1.05, 2);
        Assert.InRange(session.MonsterLife(0), 900, 990);
        Assert.Equal((true, true, true, 1), (Poisoned(2), session.IsMonsterFrozen(0, 2), session.MonsterIntimidated(0, 2), session.MonsterDebuffs(0, 2).Count));

        double t = 3;
        if (left)
        {
            session.Walk.Place(400, 200, 2);
            for (t = 2.05; t < 10 && session.BossFighting(0); t += 0.05) session.Tick(t);
        }
        else { KillPlayer(session); session.Handle(Resurrect, t); }
        Assert.False(session.BossFighting(0));

        Assert.Equal((1000, 0.0), (session.MonsterLife(0), session.MonsterSpellDot(0)));
        Assert.Equal((false, false, false, 0), (Poisoned(t), session.IsMonsterFrozen(0, t), session.MonsterIntimidated(0, t), session.MonsterDebuffs(0, t).Count));
        Assert.Equal(1, session.MonsterHindered(0, t));
        Run(session, t + 0.05, t + 4);
        Assert.Equal(1000, session.MonsterLife(0));
    }

    [Fact]
    public void A_new_attempt_shows_the_bar_again()
    {
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one")] });
        Run(session, 0, 0.2);
        KillPlayer(session);
        session.Handle(Resurrect, 0.3);
        Assert.Equal(1, session.BossStateValue(0, "disable_life_bar"));
        Run(session, 0.4, 4);                                 // the player is back in range: the fight starts again
        Assert.True(session.BossFighting(0));
        Assert.Equal(0, session.BossStateValue(0, "disable_life_bar"));
        Assert.Equal(1, session.BossStateValue(0, "boss_life_bar"));
    }

    // Seen on 2026-12-27: the bar of Jamanra, the Risen King, who has no arena in his script, stayed with the player 1300 cells away.
    [Fact]
    public void The_bar_of_a_boss_without_an_arena_goes_with_the_player_and_comes_back()
    {
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one")], Immobile = true });
        Run(session, 0, 1);
        (int?, int?) Bar() => (session.BossStateValue(0, "boss_life_bar"), session.BossStateValue(0, "disable_life_bar"));
        Assert.Equal((1, 0), Bar());
        WornStats.Call(session, "DamageMonsterQuietly", 0, 300, 1.0);
        int life = (int)session.MonsterLife(0);

        session.Walk.Place(1500, 200, 1);
        Run(session, 1.05, 1 + InstanceSessionPoe2.BarSeconds - 0.5);
        Assert.Equal((1, 0), Bar());
        Run(session, 1.05 + InstanceSessionPoe2.BarSeconds - 0.5, 1 + InstanceSessionPoe2.BarSeconds + 2);
        Assert.Equal((1, 1), Bar());
        Assert.True(session.BossFighting(0));                 // only the bar goes: no healing, no new fight
        Assert.Equal(life, (int)session.MonsterLife(0));

        session.Walk.Place(200, 200, 12);
        Run(session, 12.05, 14);
        Assert.Equal((1, 0), Bar());
    }

    static readonly byte[] Pause = Convert.FromHexString("01FF0001"), Resume = Convert.FromHexString("01FF0000");

    // The Esc menu from one time to another; the frames of the server go on.
    static void Paused(InstanceSessionPoe2 s, double from, double to)
    {
        s.Handle(Pause, from);
        Run(s, from + 0.05, to - 0.05);
        s.Handle(Resume, to);
    }

    [Fact]
    public void An_announced_hit_and_the_adds_wait_for_the_end_of_a_pause_and_come_once()
    {
        double due = double.NaN;
        int hits = 0;
        var late = BossMovePoe2.Custom("GTCarrionCroneWolfSummon", (b, cast) =>
        {
            due = cast.Start + 2;
            b.Schedule(due, t => { hits++; return b.HitCircle(b.PlayerCell(t), 50, (100, 100), t); });
            b.Schedule(due + 0.5, t => b.Summon(Wolf, 2, b.Cell(t), 5, t));
            return [];
        }, cooldown: 1000);
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [late] }] }, wolves: 2);
        double now = 0;
        for (; double.IsNaN(due) && now < 10; now += 0.05) session.Tick(now);
        int life = session.PlayerLife;

        Paused(session, due - 1, due + 9);
        Run(session, due + 9.05, due + 9.9);
        Assert.Equal((0, life, true), (hits, session.PlayerLife, session.IsDormant(1)));
        Run(session, due + 9.95, due + 10.1);
        Assert.Equal((1, true), (hits, session.IsDormant(1)));
        Assert.True(session.PlayerLife < life);
        Run(session, due + 10.15, due + 11);
        Assert.Equal((1, false, false), (hits, session.IsDormant(1), session.IsDormant(2)));
    }

    [Fact]
    public void A_pause_takes_nothing_from_the_time_a_boss_takes_no_damage()
    {
        bool gone = false;
        var away = BossMovePoe2.Custom("GTCarrionCroneWolfSummon", (b, cast) => { gone = true; b.Untargetable(2, cast.Start); return []; }, cooldown: 1000);
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [away] }] });
        int Hurt(double t) { int before = session.MonsterLife(0); session.DamageMonsterQuietly(0, 10, session.GameTime(t)).ToList(); return before - session.MonsterLife(0); }
        double now = 0;
        for (; now < 10 && !gone; now += 0.05) session.Tick(now + 0.05);       // (his entrance first)
        Assert.InRange(now, 0, 9);

        Paused(session, now + 0.5, now + 10.5);
        Assert.Equal(0, Hurt(now + 10.55));
        Run(session, now + 10.6, now + 11.8);
        Assert.Equal(0, Hurt(now + 11.8));
        Run(session, now + 11.85, now + 12.2);
        Assert.Equal(10, Hurt(now + 12.2));
    }

    [Fact]
    public void A_pause_takes_nothing_from_a_moves_cooldown()
    {
        List<double> casts = [];
        var move = BossMovePoe2.Custom("GTCarrionCroneWolfSummon", (b, cast) => { casts.Add(cast.Start); return []; }, cooldown: 8);
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [move] }] });
        double now = 0;
        for (; casts.Count == 0 && now < 10; now += 0.05) session.Tick(now);
        Paused(session, now + 1, now + 21);
        Run(session, now + 21.05, now + 45);
        Assert.InRange(casts[1] - casts[0], 7.9, 15);      // of the game: the 20 s of the pause are none
    }

    [Fact]
    public void A_pause_does_not_count_as_time_out_of_the_arena()
    {
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }], Arena = new() { RadiusCells = 60, ResetAfterSeconds = 8 } });
        Run(session, 0, 1);
        session.Walk.Place(400, 200, 1);
        Run(session, 1.05, 2);
        Paused(session, 2.05, 22);
        Run(session, 22.05, 27);
        Assert.True(session.BossFighting(0));
        Run(session, 27.05, 31);
        Assert.False(session.BossFighting(0));
    }

    // The boss's stun build-up, his heavy stun of 2 s and the player's of 3 s, whose walk it holds.
    [Fact]
    public void A_stun_keeps_its_rest_and_the_bar_its_build_up_over_a_pause()
    {
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }] });
        (session.StunMessages, session.PlayerHeavyStunnableOverride) = (true, true);
        WornStats.Set(session, "_hitPhysicalShare", 1.0);
        bool Over(List<byte[]> sent) => sent.Any(m => m.SequenceEqual(InstanceCombatPoe2.StatsUpdate(BossId, [(StunPoe2.IsHeavyStunnedKey, 0)])));
        Run(session, 0, 1);
        WornStats.Call(session, "StunMonster", 0, 100, 0, 1.0);
        double built = session.MonsterStunShare(0);
        Assert.True(built > 0);
        Paused(session, 1.5, 21.5);
        WornStats.Call(session, "StunMonster", 0, 100, 0, session.GameTime(21.5));
        Assert.Equal(2 * built, session.MonsterStunShare(0), 6);

        WornStats.Call(session, "StunMonster", 0, 5000, 0, session.GameTime(21.6));
        WornStats.Call(session, "StunPlayer", 0, 50000, new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777), session.GameTime(21.6));
        Assert.True(session.MonsterHeavyStunned(0, session.GameTime(21.7)) && session.PlayerHeavyStunned(session.GameTime(21.7)));
        Paused(session, 22, 42);
        Assert.False(Over(Run(session, 42.05, 43.5)));
        Assert.True(session.MonsterHeavyStunned(0, session.GameTime(43.5)));
        Assert.True(Over(Run(session, 43.55, 43.8)));
        Assert.Equal((true, false), (session.PlayerHeavyStunned(session.GameTime(44.5)), session.PlayerHeavyStunned(session.GameTime(44.7))));
        Assert.Equal(4.6, session.Walk.PausedUntil, 6);
    }

    [Fact]
    public void Slows_and_broken_armour_keep_their_rest_over_a_pause()
    {
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }] });
        session.Buffs = new Poe2Buffs([new Poe2Buffs.Buff("withered", 100, false, null, 1, false, [])]);
        Run(session, 0, 1);
        session.HinderMonster(0, 0, 1).ToList();   // for 4 s
        session.WitherPlayer(2, 1).ToList();
        session.WitherPlayer(4, 1).ToList();
        foreach (string until in new[] { "_maimedUntil", "_debilitated", "_armourFullyBrokenUntil" })
            ((Dictionary<int, double>)WornStats.Get(session, until)!)[0] = 5;
        WornStats.Set(session, "_playerBrokenUntil", 5.0);

        Paused(session, 2, 12);
        // The first Withered ends at 13 s: the buff is shown again with the one that is left.
        Assert.Equal(2, session.PlayerWithered(session.GameTime(12.05)));
        Assert.Contains(Run(session, 12.05, 13.05), m => m[0] == 0x01 && m[1] == 0xeb);
        Assert.Equal(1, session.PlayerWithered(session.GameTime(13.05)));
        Run(session, 13.1, 14.9);
        Assert.True(session.MonsterHindered(0, session.GameTime(14.9)) < 1 && (bool)WornStats.Call(session, "Maimed", 0, session.GameTime(14.9))!);
        Assert.True(session.MonsterDebilitated(0, session.GameTime(14.9)) && session.MonsterArmourFullyBroken(0, session.GameTime(14.9)));
        Assert.True(double.IsPositiveInfinity(session.PlayerArmourBroken(session.GameTime(14.9))));
        Run(session, 14.95, 15.1);
        Assert.Equal((1.0, 0, 0.0), (session.MonsterHindered(0, session.GameTime(15.1)), session.PlayerWithered(session.GameTime(15.1)), session.PlayerArmourBroken(session.GameTime(15.1))));
        Assert.False(session.MonsterDebilitated(0, session.GameTime(15.1)) || session.MonsterArmourFullyBroken(0, session.GameTime(15.1)));
    }

    [Fact]
    public void Damage_over_time_waits_while_the_client_is_paused()
    {
        var session = InWorld(new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }] });
        Run(session, 0, 1);
        WornStats.Call(session, "SpellAddDot", 0, "poison:0", 50.0, 5.0, 1.0, "poison", null, null);
        WornStats.Call(session, "AddPlayerDot", "bleeding", 100.0, 4.0, false, "bleeding", 1.0);
        int life = session.PlayerLife;
        Run(session, 1.05, 2);
        var (boss, player) = (session.MonsterLife(0), session.PlayerLife);
        Assert.InRange(life - player, 80, 110);

        Paused(session, 2.05, 22);
        Run(session, 22.05, 22.1);
        Assert.InRange(boss - session.MonsterLife(0), 0, 15);
        Assert.InRange(player - session.PlayerLife, 0, 25);
        Run(session, 22.15, 30);
        Assert.InRange(1000 - session.MonsterLife(0), 190, 210);
        Assert.InRange(life - session.PlayerLife, 380, 410);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 100)]
    public void An_arena_reset_cancels_a_shot_already_in_flight(bool reset, int loss)
    {
        var s = InWorld(new BossScriptPoe2
        {
            Immobile = true, Arena = new() { RadiusCells = reset ? 30 : 120, ResetAfterSeconds = .5 }
        });
        Run(s, 0, 1);
        Assert.True(s.BossFighting(0));
        int life = s.PlayerLife;
        s.BossShoot(0, "test", (300, 200), 20, 1, 100, (100, 100), 1);
        s.Walk.Place(300, 200, 1);
        Run(s, 1.05, 6);
        Assert.Equal(!reset, s.BossFighting(0));
        Assert.Equal(loss, life - s.PlayerLife);
    }
}
