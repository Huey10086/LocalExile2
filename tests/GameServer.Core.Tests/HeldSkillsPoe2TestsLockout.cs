using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What a stun or a freeze does to the player's action beside the hits it takes back (HeldSkillsPoe2TestsInterrupted): when
/// the hold goes on, how long the walk stands under several of them, and what becomes of a held channel; and that a swing at the
/// ground ends with its action.</summary>
public class HeldSkillsPoe2TestsLockout
{
    const uint Punch = 0x102, DodgeRoll = 0x103;
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));

    static InstanceSessionPoe2 Warrior(bool heavy = false, (int X, int Y)? zombie = null, Func<int, int, bool>? walkable = null)
    {
        Poe2Monster[] monsters = zombie is var (x, y) ? [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(x, y, 1000, MonsterObjectPoe2.BaseComponents))] : [];
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000, Skills: WarriorSkills), monsters: monsters,
            random: new Random(1), walkable: walkable) { StunMessages = true, PlayerHeavyStunnableOverride = heavy };
        s.Handle(WornStats.AreaGenerated, 0);
        return s;
    }

    static void Freeze(InstanceSessionPoe2 s, double now)
    {
        WornStats.Call(s, "FreezePlayer", now);
        Assert.True(s.PlayerFrozen(now + 1.9) && !s.PlayerFrozen(now + 2.01));
    }

    // A hit of more than the whole life: a light stun of 0.5 s, or a heavy one of 3 s where the player can be heavy-stunned.
    static void Stun(InstanceSessionPoe2 s, double now)
    {
        WornStats.Call(s, "StunPlayer", -1, 1100, new Poe2Monsters.Attack(1100, 1100, 2000, 7, 21391, 26777), now);
        Assert.True(s.PlayerStunned(now + 0.4));
    }

    static byte[] PressAt(uint skill, int x, int y) => PresetWorldPoe2.UseAt(skill, x, y);

    static int Starts(InstanceSessionPoe2 s, IEnumerable<byte[]> sent) => sent.Count(m => m[0] == 0x01 && m[1] == 0xc8
        && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId);

    static double Ticks(InstanceSessionPoe2 s, double from, double until, List<double>? starts = null)
    {
        for (; from < until - 1e-9; from = Math.Round(from + 0.01, 2))
            if (Starts(s, s.Tick(from)) > 0) starts?.Add(from);
        return until;
    }

    [Fact]
    public void After_a_light_stun_the_hold_goes_on_at_its_end_not_at_the_lost_swings()
    {
        var s = Warrior();
        List<double> starts = [];
        s.Handle(PressAt(Punch, 2, 0), 0);
        Ticks(s, 0.01, 0.65, starts);
        Assert.InRange(Assert.Single(starts), 0.6, 0.62);   // the second swing, until 1.21
        Stun(s, 0.65);
        starts.Clear();
        Ticks(s, 0.65, 1.3, starts);
        Assert.InRange(Assert.Single(starts), 1.15, 1.17);
    }

    [Theory]
    [InlineData(false, 2.9)]   // frozen from 1 to 3, lightly stunned from 1.5 to 2
    [InlineData(true, 3.9)]    // heavily stunned from 1 to 4, frozen from 1.5 to 3.5
    public void The_walk_stands_until_the_last_of_two_holds_ends(bool stunnedFirst, double still)
    {
        var s = Warrior(heavy: stunnedFirst);
        s.Handle(HeldSkillsPoe2Tests.Move(1, 0), 0.9);
        Ticks(s, 0.91, 1);
        s.Tick(1);
        if (stunnedFirst) Stun(s, 1); else Freeze(s, 1);
        int x = s.PlayerCellAt(1).X;
        Assert.True(x > 200);
        Ticks(s, 1.01, 1.5);
        if (stunnedFirst) Freeze(s, 1.5); else Stun(s, 1.5);
        Ticks(s, 1.51, still);
        Assert.Equal(x, s.PlayerCellAt(still).X);
        Ticks(s, still, still + 0.4);
        Assert.InRange(s.PlayerCellAt(still + 0.4).X, x + 5, x + 15);
    }

    [Fact]
    public void A_freeze_cured_during_a_stun_lets_the_walk_go_on_when_the_stun_ends()
    {
        var s = Warrior();
        s.Handle(HeldSkillsPoe2Tests.Move(1, 0), 0.9);
        Ticks(s, 0.91, 1);
        Freeze(s, 1);
        int x = s.PlayerCellAt(1).X;
        Ticks(s, 1.01, 1.5);
        Stun(s, 1.5);
        WornStats.Call(s, "CleansePlayerAilment", PlayerAilmentPoe2.Freeze, 1.7, new List<byte[]>());
        Ticks(s, 1.71, 1.98);
        Assert.Equal(x, s.PlayerCellAt(1.98).X);
        Ticks(s, 1.99, 2.3);
        Assert.InRange(s.PlayerCellAt(2.3).X, x + 5, x + 15);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]     // turned in the roll's last frame, with no tick until it is over
    public void A_freeze_during_a_dodge_roll_holds_the_walk_after_it(bool turns)
    {
        var s = Warrior();
        s.Handle(HeldSkillsPoe2Tests.Move(1, 0), 0.9);
        Ticks(s, 0.91, 1);
        s.Handle(PressAt(DodgeRoll, 5, 0), 1);
        Ticks(s, 1.01, 1.1);
        Freeze(s, 1.1);
        double t = 1.1;
        for (; s.Rolling(t) && t < 3; t = Math.Round(t + 0.01, 2))
        {
            s.Tick(t);
            if (turns && !s.Rolling(Math.Round(t + 0.01, 2))) s.Handle(HeldSkillsPoe2Tests.Move(1, 1), t);
        }
        Assert.InRange(t, 1.5, 2.5);
        s.Tick(t);
        int x = s.PlayerCellAt(t).X;
        Ticks(s, t, 3.05);
        Assert.Equal(x, s.PlayerCellAt(3.05).X);
        Ticks(s, 3.05, 3.5);
        Assert.True(s.PlayerCellAt(3.5).X > x + 5);
    }

    // ---- the client paused (the Esc menu) meanwhile, for 10 s: no hold and no damage over time runs on ----

    internal static void Pause(InstanceSessionPoe2 s, bool on, double now) => s.Handle(Convert.FromHexString(on ? "01FF0001" : "01FF0000"), now);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_freeze_or_a_stun_goes_on_after_a_pause_for_what_was_left_of_it(bool stunned, bool ticks)
    {
        var s = Warrior(heavy: true);
        s.Buffs = new([new("frozen", 7, false, null, 0, false, [])]);
        double free = (stunned ? 4 : 3) + 10;
        List<double> starts = [];
        s.Handle(PressAt(Punch, 2, 0), 0.9);
        Ticks(s, 0.91, 1);
        if (stunned) Stun(s, 1); else Freeze(s, 1);
        Ticks(s, 1.01, 1.5, starts);
        Pause(s, true, 1.5);
        for (double t = 1.51; ticks && t < 11.5; t = Math.Round(t + 0.01, 2))
        {
            var sent = s.Tick(t);
            Assert.Equal(0, Starts(s, sent));
            Assert.DoesNotContain(sent, m => m[0] == 0x01 && m[1] == 0xec);   // the client keeps the buff
        }
        Assert.Equal(!stunned, s.HasBuff(s.PlayerId, "frozen", s.GameTime(11.49)));
        Pause(s, false, 11.5);
        Assert.Equal(!stunned, s.HasBuff(s.PlayerId, "frozen", s.GameTime(free - 0.05)));
        Assert.Equal(!stunned, s.PlayerFrozen(s.GameTime(free - 0.05)));
        Assert.Equal(stunned, s.PlayerHeavyStunned(s.GameTime(free - 0.05)));
        Ticks(s, 11.5, free - 0.02, starts);
        Assert.Empty(starts);
        Ticks(s, Math.Round(free - 0.02, 2), free + 0.3, starts);
        Assert.InRange(Assert.Single(starts), free - 0.01, free + 0.02);
        Assert.False(s.HasBuff(s.PlayerId, "frozen", s.GameTime(free + 0.3)));
        Assert.Empty(s.BuffInstancesShown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_walk_stands_through_a_pause_and_what_is_left_of_the_freeze(bool ticks)
    {
        var s = Warrior();
        s.Handle(HeldSkillsPoe2Tests.Move(1, 0), 0.9);
        Ticks(s, 0.91, 1);
        s.Tick(1);
        Freeze(s, 1);
        int x = s.PlayerCellAt(1).X;
        Ticks(s, 1.01, 1.5);
        Pause(s, true, 1.5);
        if (ticks) Ticks(s, 1.51, 11.5);
        Pause(s, false, 11.5);
        Ticks(s, 11.5, 12.95);
        Assert.Equal(x, s.PlayerCellAt(s.GameTime(12.95)).X);
        Ticks(s, 12.95, 13.4);
        Assert.InRange(s.PlayerCellAt(s.GameTime(13.4)).X, x + 5, x + 15);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_poison_deals_nothing_for_a_pause_and_the_rest_after_it(bool ticks)
    {
        var s = Warrior();
        s.Tick(1);
        WornStats.Call(s, "AddPlayerDot", "poison", 100.0, 5.0, true, "poison", 1.0);
        Ticks(s, 1.01, 2);
        s.Tick(2);
        int life = s.PlayerLife;
        Assert.InRange(life, 890, 910);
        Pause(s, true, 2);
        if (ticks) Ticks(s, 2.01, 12);
        Assert.Equal(life, s.PlayerLife);
        Pause(s, false, 12);
        Assert.True(s.HasBuff(s.PlayerId, "poison", s.GameTime(15.9)));
        s.Tick(12.01);
        Assert.InRange(s.PlayerLife, life - 15, life);
        Ticks(s, 12.02, 15);
        Assert.InRange(s.PlayerLife, life - 300, life - 275);   // a tick every quarter of a second
        Ticks(s, 15, 18);
        Assert.InRange(s.PlayerLife, 499, 502);
        Assert.False(s.HasBuff(s.PlayerId, "poison", s.GameTime(18)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Withered_and_a_curse_on_the_player_last_as_long_after_a_pause(bool ticks)
    {
        var s = Warrior();
        s.Tick(1);
        WornStats.Call(s, "WitherPlayer", 2.0, 1.0);
        WornStats.Call(s, "WitherPlayer", 3.0, 1.0);
        WornStats.Call(s, "HinderPlayer", 1.0, 4.0);
        Ticks(s, 1.01, 2);
        Pause(s, true, 2);
        if (ticks) Ticks(s, 2.01, 12);
        Assert.Equal(2, s.PlayerWithered(s.GameTime(11.99)));
        Pause(s, false, 12);
        Ticks(s, 12, 12.9);
        Assert.Equal((2, 0.1), (s.PlayerWithered(s.GameTime(12.9)), Math.Round(s.PlayerWitheredTaken(s.GameTime(12.9)), 6)));
        Assert.True(s.PlayerMovementSlow(s.GameTime(12.9)) < 0);
        Ticks(s, 12.9, 13.1);
        Assert.Equal(1, s.PlayerWithered(s.GameTime(13.1)));
        Assert.True(s.HasBuff(s.PlayerId, "withered", s.GameTime(13.1)));
        Ticks(s, 13.1, 14.1);
        Assert.Equal(0, s.PlayerWithered(s.GameTime(14.1)));
        Assert.False(s.HasBuff(s.PlayerId, "withered", s.GameTime(14.1)));
    }

    // Those whose end the server counts beside the buff's: their stats go with it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_players_timed_buffs_last_as_long_after_a_pause(bool ticks)
    {
        const string cold = "non_skill_base_all_damage_%_to_gain_as_cold";
        var s = Warrior();
        s.Tick(1);
        WornStats.Call(s, "GrantSupportBuff", 0u, "ice_bite", 3.0, 1.0, new (string, uint, int)[] { (cold, 17450, 25) });
        WornStats.Call(s, "GainGuard", 50, 3.0, 1.0);
        ((List<(double, int)>)WornStats.Get(s, "_bloodRemnants")!).Add((4, 30));
        (int, int, int) Has(double at) => (s.PassiveStatBag().GetValueOrDefault(cold), s.PassiveStatBag().GetValueOrDefault("life_regeneration_rate_+%"), s.PlayerGuard(s.GameTime(at)));
        Ticks(s, 1.01, 2);
        Assert.Equal((25, 30, 50), Has(2));
        Pause(s, true, 2);
        if (ticks) Ticks(s, 2.01, 12);
        Pause(s, false, 12);
        Ticks(s, 12, 13.95);
        Assert.Equal((25, 30, 50), Has(13.95));
        Ticks(s, 13.95, 14.1);
        Assert.Equal((0, 0, 0), Has(14.1));
    }

    // Its buff and its hold, and the damage over time from both of the server's ways to deal it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_a_monster_has_on_it_stands_through_a_pause(bool ticks)
    {
        var s = Warrior(zombie: (300, 200));
        s.Tick(1);
        uint id = s.MonsterId(0);
        WornStats.Call(s, "SpellFreeze", 0, 3.0);
        WornStats.Call(s, "ApplyBuff", id, "frozen", 2.0, 1.0);
        WornStats.Call(s, "DebilitateMonster", 0, 2.0, 1.0);
        WornStats.Call(s, "Wither", 0, 2.0, 0u, 1.0);
        WornStats.Call(s, "DamageOverTime", 0, 20.0, 4.0, 1.0);
        WornStats.Call(s, "SpellAddDot", 0, "ignite", 20.0, 5.0, 1.0, "ignited");
        Ticks(s, 1.01, 2);
        s.Tick(2);
        int life = s.MonsterLife(0);
        Assert.InRange(life, 930, 990);
        Pause(s, true, 2);
        if (ticks) Ticks(s, 2.01, 12);
        Assert.Equal(life, s.MonsterLife(0));
        Pause(s, false, 12);
        s.Tick(12.01);
        Assert.InRange(s.MonsterLife(0), life - 15, life);
        Ticks(s, 12.02, 12.95);
        Assert.Equal((true, true, 1), (s.IsMonsterFrozen(0, s.GameTime(12.95)), s.HasBuff(id, "frozen", s.GameTime(12.95)), s.MonsterWithered(0, s.GameTime(12.95))));
        Assert.True(s.HasBuff(id, "withered", s.GameTime(12.95)));
        Assert.Equal((true, false), (s.MonsterDebilitated(0, s.GameTime(12.95)), s.MonsterDebilitated(0, s.GameTime(13.1))));
        Ticks(s, 12.95, 13.1);
        Assert.Equal((false, false, 0), (s.IsMonsterFrozen(0, s.GameTime(13.1)), s.HasBuff(id, "frozen", s.GameTime(13.1)), s.MonsterWithered(0, s.GameTime(13.1))));
        Assert.False(s.HasBuff(id, "withered", s.GameTime(13.1)));
        Ticks(s, 13.1, 14.9);
        Assert.True(s.HasBuff(id, "ignited", s.GameTime(14.9)));
        Ticks(s, 14.9, 15.5);
        Assert.InRange(1000 - s.MonsterLife(0), 150, 175);   // both to their end: 160, more while Withered
        Assert.False(s.HasBuff(id, "ignited", s.GameTime(15.5)));
    }

    // "When you Heavy Stun": the bolt of a Living Lightning is not the player's hit, whatever skill it is thrown for.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_heavy_stun_by_an_allys_bolt_gives_the_player_nothing(bool ally)
    {
        var s = HeavilyStunned(ally, ("gain_X_guard_on_stun", 50), ("guard_on_stun_guard_duration_ms", 4000),
            ("chance_%_to_gain_one_stone_skin_stack_on_immobilising", 100), ("stone_skin_maximum_stacks", 10), ("stone_skin_duration_ms", 20_000));
        Assert.Equal(ally ? double.NegativeInfinity : 1.1, WornStats.Get(s, "_stunnedEnemyAt"));
        Assert.Equal(ally ? (0, 0) : (50, 1), (s.PlayerGuard(1.1), s.MountainsTeachings(1.1)));
    }

    // A zombie stunned heavily at 1 by a hit for the punch, the player's own or an ally's bolt, and a tick after it.
    static InstanceSessionPoe2 HeavilyStunned(bool ally, params (string Stat, int Value)[] stats)
    {
        var s = Warrior(zombie: (203, 200));
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.Tick(1);
        var poise = (StunPoe2.Poise)WornStats.Call(s, "PoiseOf", 0)!;
        (poise.Buildup, poise.LastHit) = ((double)WornStats.Call(s, "MonsterStunThreshold", 0)! * 0.99999, 1);
        WornStats.Set(s, "_attackSkillInFlight", Punch);
        WornStats.Call(s, "HitMonsterOnce", 0, 100, 100, 0, (200, 200), true, 1.0, null, 0, ally ? 4711u : null);
        Assert.True(s.MonsterHeavyStunned(0, 1.1));
        s.Tick(1.1);
        return s;
    }

    // The Gateway ticks on past the stun's old end; the player's reward stays the one of 1.1 s, and an ally's stun gives him none later.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_heavy_stun_that_outlasts_a_pause_is_rewarded_once(bool ally)
    {
        var s = HeavilyStunned(ally, ("enemies_intimidated_x_seconds_when_immobilised", 2));
        Ticks(s, 1.11, 2);
        Pause(s, true, 2);
        Ticks(s, 2.01, 12);
        Pause(s, false, 12);
        Ticks(s, 12, 13);
        Assert.Equal((true, false), (s.MonsterHeavyStunned(0, s.GameTime(12.95)), s.MonsterHeavyStunned(0, s.GameTime(13.05))));   // 2 s from 1
        Assert.Equal(ally ? double.NegativeInfinity : 1.1, (double)WornStats.Get(s, "_stunnedEnemyAt")!, 6);
        Assert.Equal((true, false), (s.MonsterIntimidated(0, s.GameTime(13.05)), s.MonsterIntimidated(0, s.GameTime(13.15))));   // 2 s from 1.1
    }

    // A wall behind the player keeps him in reach, so that only the cancelled hit can be missing.
    [Theory]
    [InlineData("nothing", true)]
    [InlineData("roll", false)]
    [InlineData("move", false)]
    [InlineData("stun", false)]
    public void A_swing_at_the_ground_lands_only_when_its_action_is_not_cut(string cut, bool lands)
    {
        var s = Warrior(zombie: (202, 200), walkable: (x, _) => x >= 200);
        Assert.Equal(1, Starts(s, s.Handle(PressAt(Punch, 2, 0), 0)));
        s.Handle(Release, 0.05);
        Ticks(s, 0.06, 0.1);
        if (cut == "roll") s.Handle(PressAt(DodgeRoll, -5, 0), 0.1);
        else if (cut == "move") s.Handle(HeldSkillsPoe2Tests.Move(-1, 0), 0.1);
        else if (cut == "stun") Stun(s, 0.1);
        Ticks(s, 0.1, 2);
        Assert.Equal(200, s.PlayerCellAt(2).X);
        Assert.Equal(lands, s.MonsterLife(0) < 1000);
    }

    // The channels of the real gems, cut by a freeze a tenth of a second in: no burst, shot or strike when the button is let go
    // while frozen; held on, the channel begins again with one action of its own.
    [Theory]
    [InlineData("FlameblastPlayer", CharacterClass.Witch)]
    [InlineData("CyclonePlayer", CharacterClass.Warrior)]
    [InlineData("BladePlungePlayer", CharacterClass.Duelist)]
    [InlineData("SnipePlayer", CharacterClass.Ranger)]
    public void A_freeze_ends_a_held_channel(string effect, CharacterClass @class)
    {
        if (!Ready) return;
        foreach (bool holds in new[] { true, false })
        {
            var s = Fight(effect, 1, [Still(203, 200)], @class);
            Assert.Equal(1, Starts(s, s.Handle(PresetWorldPoe2.UseAt(Slot(), 3, 0), 1)));
            Ticks(s, 1.01, 1.1);
            s.Tick(1.1);
            Freeze(s, 1.1);
            double before = Lost(s, 0);   // a spin's first hit may have landed
            List<double> starts = [];
            Ticks(s, 1.11, 1.6, starts);
            if (!holds) s.Handle(Release, 1.6);
            Ticks(s, 1.6, 3.09, starts);
            Assert.Empty(starts);
            Assert.Equal(before, Lost(s, 0));
            Assert.Equal(1, s.Walk.Pace?.At(3) ?? 1, 3);   // nor does the channel slow the walk any longer

            Ticks(s, 3.09, 3.15, starts);
            if (!holds)
            {
                Ticks(s, 3.15, 6, starts);
                Assert.Empty(starts);
                Assert.Equal(before, Lost(s, 0));
                continue;
            }
            Assert.InRange(Assert.Single(starts), 3.09, 3.13);
            Assert.Equal(0, WornStats.Get(s, "_spellChannelStages"));   // Flameblast's stages begin again too
            before = Lost(s, 0);
            Ticks(s, 3.15, 5, starts);
            Assert.Single(starts);
            s.Handle(Release, 5);
            Ticks(s, 5.01, 7, starts);
            Assert.Single(starts);
            Assert.True(Lost(s, 0) > before);
        }
    }

    [Fact]
    public void A_freeze_stops_Gathering_Storms_dash()
    {
        if (!Ready) return;
        (double Before, double After) At(bool frozen)
        {
            var s = Fight("GatheringStormPlayer", 1, [Still(203, 200)], CharacterClass.Monk);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 110, 0), 1);
            Ticks(s, 1.01, 3);
            s.Handle(Release, 3);
            s.Tick(3.01);
            double before = s.PlayerCellAt(3.01).X;   // the channel's clip has carried him back
            if (frozen) Freeze(s, 3.02);
            Ticks(s, 3.02, 6);
            Assert.Equal(frozen, Lost(s, 0) == 0);
            return (before, s.PlayerCellAt(6).X);
        }
        Assert.True(At(frozen: false).After > 200);
        var (stood, stands) = At(frozen: true);
        Assert.Equal(stood, stands);
    }
}
