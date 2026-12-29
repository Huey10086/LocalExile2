using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Thrown traps with the real gem data (InstanceSessionPoe2.Traps.cs).</summary>
[Collection(SharedState.Name)]
public class TrapsPoe2Tests : SharedState
{
    static bool Ready => PresetWorldPoe2.Ready && PresetWorldPoe2.Gems.Triggered("FreezingTrapPlayer") is not null;
    const int Life = 1_000_000;
    const string Tool = "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1";

    // The skill in the first slot, monsters that stand at these places.
    static InstanceSessionPoe2 World(string skill, params (int X, int Y)[] at) => World(skill, 1, Life, null, at);

    static InstanceSessionPoe2 World(string skill, int level, int life, string? second, params (int X, int Y)[] at) => World(60, skill, level, life, second, at);

    static InstanceSessionPoe2 World(int monsterLevel, string skill, int level, int life, string? second, params (int X, int Y)[] at)
    {
        List<Poe2Monster> monsters = [.. at.Select(c => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, (byte)monsterLevel,
            new MonsterObjectPoe2(c.X, c.Y, (uint)life, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique }))];
        static uint Hash(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SkillKind).Hash;
        List<SavedGem> gems = [new(Hash(skill), level, 0)];
        if (second is not null) gems.Add(new(Hash(second), level, 1));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, gems, monsters);
        s.Arrange("wear", 0.01, Tool);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static List<(double At, byte[] Message)> Throw(InstanceSessionPoe2 s, double at, double until, int dx, int dy = 0, int slot = 0)
    {
        var sent = s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), dx, dy), at).Select(m => (at, m)).ToList();
        s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
        for (double t = at + 0.05; t < until; t += 1 / 30.0) sent.AddRange(s.Tick(t).Select(m => (t, m)));
        return sent;
    }

    [Fact]
    public void The_trap_tool_is_a_weapon()
    {
        if (!Ready) return;
        var trap = PresetWorldPoe2.Items[Tool];
        Assert.True(Poe2Equipment.Fits(trap, Poe2Equipment.Weapon1Row));
        Assert.True(Poe2Items.IsGearBase(trap));
    }

    // The client's CharacterMeleeSkills has the throw for the class (row 22, 30), and every trap tool the implicit
    // TrapImplicitDisplayShrapnelTrap1; the item table names no attack for it.
    [Fact]
    public void A_trap_tool_gives_the_throw_of_shrapnel_traps()
    {
        if (!Ready) return;
        var s = World("Fireball", (225, 200));
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "ShrapnelTrapThrowPlayer");
        Assert.Equal("ShrapnelTrapThrowPlayer", s.PlayerEffectId(Poe2StartingSkills.WeaponAttackId));
        Assert.Equal(Poe2StartingSkills.PlainLevel(gem, s.Level).EffectsPerLevelRow, s.PlayerSkills.Single(k => k.Id == Poe2StartingSkills.WeaponAttackId).EffectsPerLevelRow);
        var sent = s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.WeaponAttackId, 20, 0), 1).ToList();
        for (double t = 1.05; t < 4; t += 1 / 30.0) sent.AddRange(s.Tick(t));
        Assert.True(s.MonsterLife(0) < Life);
    }

    // Without the task the client reads through a null pointer at the first throw (0x1423e35d3, live 2026-12-25).
    [Theory]
    [InlineData("Freezing Trap", 1)]
    [InlineData("Shrapnel Trap", 1)]
    [InlineData("Fireball", 0)]
    public void The_client_gets_its_list_of_traps_once_and_before_the_first_throw(string skill, int times)
    {
        if (!Ready) return;
        var s = World(skill, (225, 200));
        if (times == 0) s.Arrange("wear", 0.01, "Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1");       // the trap tool itself gives a throw
        byte[] task = InstanceTasksPoe2.AddTraps(s.PlayerId);
        Assert.EndsWith("C9AA" + "0000", Convert.ToHexString(task));
        var before = new List<byte[]>();
        for (double t = 0.02; t < 1; t += 1 / 30.0) before.AddRange(s.Tick(t));
        Assert.Equal(times, before.Count(m => m.AsSpan().SequenceEqual(task)));
        Assert.DoesNotContain(Throw(s, 1, 4, 20), m => m.Message.AsSpan().SequenceEqual(task));
    }

    [Theory]
    [InlineData("Shrapnel Trap")]
    [InlineData("Freezing Trap")]
    [InlineData("Concussive Trap")]
    [InlineData("Fire Trap")]
    [InlineData("Poison Trap")]
    [InlineData("Electrocution Trap")]
    [InlineData("Null Trap")]
    [InlineData("Cluster Trap")]
    [InlineData("Shrapnel Trap", 20)]
    [InlineData("Freezing Trap", 20)]
    [InlineData("Concussive Trap", 20)]
    [InlineData("Fire Trap", 20)]
    [InlineData("Poison Trap", 20)]
    [InlineData("Electrocution Trap", 20)]
    [InlineData("Null Trap", 20)]
    [InlineData("Cluster Trap", 20)]
    public void A_trap_with_a_monster_near_it_goes_off_and_wounds_it(string skill, int level = 1)
    {
        if (!Ready) return;
        var s = World(skill, level, Life, null, (225, 200), (300, 200));
        Throw(s, 1, 4, 20);
        Assert.True(s.MonsterLife(0) < Life, "not wounded");
        Assert.Equal(Life, s.MonsterLife(1));
        Assert.Empty(s.Traps);
    }

    [Fact]
    public void The_trainers_effects_list_a_lying_trap_until_it_goes_off()
    {
        if (!Ready) return;
        static int Lying(InstanceSessionPoe2 s, double at) => System.Text.Json.JsonSerializer.SerializeToElement(s.Arrange("effects", at).Result.Data)
            .EnumerateArray().Count(e => e.GetProperty("kind").GetString() == "trap");
        var far = World("Fire Trap", 1, Life, null, (300, 200));
        Assert.Equal(0, Lying(far, 0.5));
        Throw(far, 1, 3, 20);
        Assert.Equal((far.Traps.Count(), true), (Lying(far, 3), Lying(far, 3) > 0));
        var near = World("Fire Trap", 1, Life, null, (225, 200));
        Throw(near, 1, 4, 20);
        Assert.Equal(0, Lying(near, 4));
    }

    // Thrown at 1 s, it goes off before 2 s.
    static double LostBy(InstanceSessionPoe2 s, int i, double from, double until, int life = Life)
    {
        for (double t = from; t < until; t += 1 / 30.0) _ = s.Tick(t).Count();
        return life - s.MonsterLife(i);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_bombs_of_a_cluster_trap_burst_after_their_fuse(int level)
    {
        if (!Ready) return;
        var s = World("Cluster Trap", level, Life, null, (220, 200));
        Throw(s, 1, 3, 20);
        double first = LostBy(s, 0, 3, 3.4), all = LostBy(s, 0, 3.4, 7);
        Assert.True(first > 0);
        Assert.True(all > first, $"{first} {all}");
        Assert.Equal(all, LostBy(s, 0, 7, 9));
    }

    // "Impales": three of the explosion with three times the magnitude (30 % of the physical hit), one of each bomb.
    [Theory]
    [Trait("Confirms", "ClusterTrapThrowPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void A_cluster_traps_explosion_impales_three_times_and_each_bomb_once(int level)
    {
        if (!Ready) return;
        var s = World("Cluster Trap", level, Life, null, (220, 200));
        s.CombatRules = false;
        var on = new List<double>();
        int life = Life;
        double hit = 0;
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.05);
        double t = 1.05;
        for (; t < 4 && on.Count == 0; t += 1 / 30.0)
        {
            _ = s.Tick(t).Count();
            on = [.. s.MonsterImpales(0, t)];
            hit = life - s.MonsterLife(0);
        }
        Assert.Equal(3, on.Count);
        Assert.All(on, x => Assert.InRange(x, hit * 0.9 * 0.97, hit * 0.9 * 1.03));
        int after = 0;
        for (; t < 7; t += 1 / 30.0)
        {
            int before = s.MonsterLife(0), count = s.MonsterImpales(0, t).Count;
            _ = s.Tick(t).Count();
            if (s.MonsterLife(0) != before) after++;
        }
        Assert.True(after > 0, "no bomb hit it");
        Assert.True(s.MonsterImpales(0, t).Count > 3);
    }

    [Fact]
    public void Each_bomb_has_a_fuse_of_its_own_a_quarter_more_or_less()
    {
        double[] fuses = [.. Enumerable.Range(0, 15).Select(k => TrapsPoe2.BombFuse(3, k, 0x8001, 100))];
        Assert.All(fuses, f => Assert.InRange(f, 2.25, 3.75));
        Assert.True(fuses.Distinct().Count() > 10);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_gas_of_a_poison_trap_poisons_and_a_fire_trap_sets_it_off(int level)
    {
        if (!Ready) return;
        // The second monster stands in the gas (16 units at first), but not in the fire (24 units round a trap 30 cells off).
        static double Lost(int level, bool fire)
        {
            var s = World("Poison Trap", level, Life, "Fire Trap", (225, 200), (190, 200));
            Throw(s, 1, 2, 25);
            Assert.True(s.HasBuff(s.MonsterId(0), InstanceSessionPoe2.GasPoisonBuff, 2));
            if (fire) Throw(s, 2, 4, -5, slot: 1);
            return LostBy(s, 0, fire ? 4 : 2, 4.1);
        }
        Assert.True(Lost(level, true) > Lost(level, false), $"{Lost(level, true)} {Lost(level, false)}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gas_that_a_traps_wave_reaches_explodes_once_and_is_gone(int level)
    {
        if (!Ready) return;
        // The gas (16 units) lies 30 cells from the fire's trap, whose monster stands at 190.
        var s = World("Poison Trap", level, Life, "Fire Trap", (225, 200), (190, 200));
        Throw(s, 1, 2.5, 25);
        Assert.Single(s.GasClouds(2.5));
        Throw(s, 2, 4, -5, slot: 1);
        Assert.Empty(s.GasClouds(4));
        for (double t = 4; t < 15; t += 1 / 30.0) _ = s.Tick(t).Count();   // until its poison has ended
        int left = s.MonsterLife(0);
        for (double t = 15; t < 17; t += 1 / 30.0) _ = s.Tick(t).Count();
        Assert.Equal(left, s.MonsterLife(0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_monster_that_dies_in_the_grasp_of_darkness_explodes(int level)
    {
        if (!Ready) return;
        // The trap (32 units) reaches the first alone, the explosion (18 units) the second.
        double Lost(bool kill)
        {
            var s = World("Null Trap", level, Life, null, (236, 200), (253, 200));
            Throw(s, 1, 2.5, 20);
            Assert.True(s.HasBuff(s.MonsterId(0), InstanceSessionPoe2.EngulfedBuff, 2.5));
            Assert.True(s.MonsterBlinded(0, 2.5));
            Assert.Equal(Life, s.MonsterLife(1));
            if (kill) s.Arrange("killall", 2.5, "0", s.MonsterId(1).ToString());
            return LostBy(s, 1, 2.5, 3);
        }
        Assert.Equal(0, Lost(false));
        Assert.True(Lost(true) > 0);
    }

    // "leaving behind a Darkness Remnant": BaseDarknessFromRemnants, 3.
    [Theory]
    [Trait("Confirms", "NullTrapThrowPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_exploded_grasp_of_darkness_leaves_a_remnant_that_gives_Darkness(int level)
    {
        if (!Ready) return;
        // A character has Darkness with a skill of Shades.
        var s = World("Null Trap", level, Life, "Shadow Extraction", (236, 200), (253, 200));
        Throw(s, 1, 2.5, 20);
        Assert.Empty(s.Remnants);
        s.Arrange("killall", 2.5, "0", s.MonsterId(1).ToString());
        for (double t = 2.5; t < 2.7; t += 1 / 30.0) _ = s.Tick(t).Count();
        Assert.Single(s.Remnants);
        int before = s.CurrentDarkness;
        s.Arrange("tp", 2.7, "236", "200");
        for (double t = 2.7; t < 3.7; t += 1 / 30.0) _ = s.Tick(t).Count();
        Assert.Empty(s.Remnants);
        Assert.Equal(before + 3, s.CurrentDarkness);
    }

    // The client's action on the enemy: a float above 0 when it explodes, 0 when the time is over.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_client_is_told_how_the_grasp_of_darkness_ends(bool kill)
    {
        if (!Ready) return;
        ushort action = (ushort)PresetWorldPoe2.Gems.Triggered("EngulfedInDarknessPlayer")!.Effect.Action;
        List<byte[]> Of(ushort id, bool shown)
        {
            InstanceSessionPoe2.EngulfShown = shown;
            try
            {
                var s = World("Null Trap", 1, Life, null, (236, 200));
                var sent = Throw(s, 1, 2.5, 20).Select(m => m.Message).ToList();
                if (kill) sent.AddRange(s.Arrange("killall", 2.5, "0").Sent);
                for (double t = 2.5; t < 9.5; t += 1 / 30.0) sent.AddRange(s.Tick(t));
                return [.. sent.Where(m => m.Length > 20 && System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m) == id)];
            }
            finally { InstanceSessionPoe2.EngulfShown = true; }
        }
        Assert.Empty(Of(InstanceSkillsPoe2.ActionDataId, shown: false));
        byte[] end = Assert.Single(Of(InstanceSkillsPoe2.ActionDataId, shown: true));
        uint skill = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(end.AsSpan(15));
        ushort sequence = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(end.AsSpan(19));
        Assert.Equal(InstanceGemsPoe2.GemSkillId(0) | 2u << 12, skill);
        Assert.Equal(InstanceSkillsPoe2.ActionData(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(end.AsSpan(2)), action, skill, sequence, BitConverter.GetBytes(kill ? 1f : 0f), 1), end);
        // It names the action that was started on the enemy.
        Assert.Contains(Of(InstanceSkillsPoe2.TriggeredActionId, shown: true), m =>
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13)) == skill && System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(17)) == sequence);
    }

    // It explodes at the freeze that begins; the freeze, over by the server's clock during the pause, is the same one after it.
    [Fact]
    public void The_grasp_of_darkness_explodes_once_for_a_freeze_and_outlasts_a_pause()
    {
        if (!Ready) return;
        var s = World("Null Trap", (236, 200), (253, 200));
        Throw(s, 1, 2.5, 20);
        WornStats.Call(s, "SpellFreeze", 0, 2.9);
        Assert.True(LostBy(s, 1, 2.5, 2.7) > 0);
        int left = s.MonsterLife(1);
        HeldSkillsPoe2TestsLockout.Pause(s, true, 2.7);
        LostBy(s, 1, 2.7, 3.2);
        HeldSkillsPoe2TestsLockout.Pause(s, false, 3.2);
        LostBy(s, 1, 3.2, 3.35);
        Assert.True(s.IsMonsterFrozen(0, s.GameTime(3.35)));
        Assert.Equal(left, s.MonsterLife(1));

        var held = World("Null Trap", (236, 200), (253, 200));
        Throw(held, 1, 2.5, 20);
        HeldSkillsPoe2TestsLockout.Pause(held, true, 2.5);
        Assert.Equal(0, LostBy(held, 1, 2.5, 12.5));
        HeldSkillsPoe2TestsLockout.Pause(held, false, 12.5);
        held.Arrange("killall", 12.5, "0", held.MonsterId(1).ToString());
        Assert.True(LostBy(held, 1, 12.5, 13) > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_grasp_of_darkness_that_beats_a_boss_does_not_engulf_him(bool beaten)
    {
        if (!Ready) return;
        var s = BossBeatenPoe2Tests.Boss(World("Null Trap", (236, 200)), beaten);
        Throw(s, 1, 2.5, 20);
        Assert.Equal((beaten, !beaten, !beaten), (s.MonsterLife(0) == 1, s.HasBuff(s.MonsterId(0), InstanceSessionPoe2.EngulfedBuff, 2.5), s.MonsterBlinded(0, 2.5)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void An_electrocution_trap_electrocutes_a_weak_monster(int level)
    {
        if (!Ready) return;
        var s = World(1, "Electrocution Trap", level, Life, null, (225, 200));
        (s.StunBar, s.HitTypes) = (true, Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));
        // As if it dealt 150 % more, and 1.7 times that as electrocution, against the threshold of the level (Poe2AilmentConstants).
        double threshold = s.HitTypes.PoiseThreshold(1) * (s.HitTypes.Of("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed")?.PoisePercent ?? 100) / 100.0;
        Throw(s, 1, 2.2, 20);
        double built = (Life - s.MonsterLife(0)) * 2.5 * 1.7;
        Assert.InRange(built, 1, double.MaxValue);
        Assert.Equal(built >= threshold, s.MonsterElectrocuted(0, 2.2));
        for (int k = 1; k < 3 && !s.MonsterElectrocuted(0, 1.2 + k); k++) Throw(s, 1.2 + k, 2.2 + k, 20);
        Assert.True(s.MonsterElectrocuted(0, 4.2));
    }

    [Fact]
    public void A_trap_waits_until_a_monster_is_near_it()
    {
        if (!Ready) return;
        var s = World("Freezing Trap", (300, 200));
        Throw(s, 1, 10, 20);
        Assert.Equal((220, 200), Assert.Single(s.Traps));
        Assert.Equal(Life, s.MonsterLife(0));
    }

    [Fact]
    public void Only_the_newest_five_traps_lie()
    {
        if (!Ready) return;
        var s = World("Shrapnel Trap", (400, 200));
        for (int k = 0; k < 7; k++) Throw(s, 1 + 3 * k, 4 + 3 * k, 10 + 2 * k);
        Assert.Equal(TrapsPoe2.Limit, s.Traps.Count);
        Assert.Equal((222, 200), s.Traps[^1]);
        Assert.Equal((214, 200), s.Traps[0]);
    }

    [Fact]
    public void A_higher_trap_limit_lets_more_lie()
    {
        if (!Ready) return;
        var s = World("Shrapnel Trap", (400, 200));
        s.BonusPlayerStats["base_number_of_traps_allowed"] = 2;
        for (int k = 0; k < 9; k++) Throw(s, 1 + 3 * k, 4 + 3 * k, 10 + 2 * k);
        Assert.Equal(TrapsPoe2.Limit + 2, s.Traps.Count);
    }

    [Fact]
    public void A_concussive_trap_shatters_a_frozen_monster_and_ends_its_freeze()
    {
        if (!Ready) return;
        // The life the trap takes, and whether the monster, frozen until 9 s, still is at 4 s. It is a unique one: its freeze can be consumed
        // three times (KeywordPopups Freeze); `consumed`: how often it was before the trap comes.
        static (double Struck, bool Frozen) Second(bool freeze, int consumed = 0)
        {
            var s = World("Concussive Trap", (220, 200));
            if (freeze) typeof(InstanceSessionPoe2).GetMethod("SpellFreeze", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [0, 9.0]);
            for (int k = 0; k < consumed; k++) WornStats.Call(s, "ConsumeFreeze", 0, 0.5);
            Throw(s, 1, 4, 20);
            return (Life - s.MonsterLife(0), s.IsMonsterFrozen(0, 4));
        }
        var (plain, _) = Second(false);
        Assert.True(plain > 0);
        foreach (var (consumed, stays) in new[] { (0, true), (1, true), (2, false) })
        {
            var (shattered, frozen) = Second(true, consumed);
            Assert.Equal(stays, frozen);
            Assert.True(shattered > 2 * plain, $"{consumed}: {shattered} {plain}");   // its own hit has 70 % of the weapon's damage, the explosion 250 %
        }
    }

    // "Ignited targets release a cone of embers that Spread the Ignite as Ignited Ground": 60 degrees wide, away from the trap, 1.5 metres; its
    // damage is 80 % and 290 % of the weapon's against the wave's 70 % and 254 %. The ground lies four seconds.
    [Theory]
    [Trait("Confirms", "ConcussiveTrapThrowPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void A_concussive_trap_blows_embers_from_an_ignited_monster(int level)
    {
        if (!Ready) return;
        (double Behind, double Beside, int Cones, int Grounds, int Later) Fight(bool ignited, string open = "")
        {
            const int life = 1_000_000_000;
            var s = World("Concussive Trap", level, life, null, (224, 200), (232, 200), (224, 212));
            s.GroundEffectsEnabled = true;
            s.Untried = InstanceSessionPoe2.UntriedFrom(open);
            if (ignited) foreach (var _ in s.ApplyBuff(s.MonsterId(0), "ignited", 30, 0.5)) { }
            var sent = Throw(s, 1, 4, 20);
            int grounds = s.GroundEffectsNow.Count(g => g.Type == "IgnitedGround");
            for (double t = 4; t < 7; t += 1 / 30.0) _ = s.Tick(t).Count();
            return (life - s.MonsterLife(1), life - s.MonsterLife(2), sent.Count(m => m.Message is [0x03, 0x0e, ..] && m.Message[^20] == 2),
                grounds, s.GroundEffectsNow.Count(g => g.Type == "IgnitedGround"));
        }
        var (plain, off, none, no, _) = Fight(false);
        var (behind, beside, cones, grounds, later) = Fight(true);
        Assert.True(plain > 0 && off > 0);
        Assert.InRange(behind / plain, 1.6, 2.8);
        Assert.InRange(beside / off, 0.6, 1.5);
        Assert.Equal((0, 0), (none, no));
        Assert.Equal((1, 1, 0), (cones, grounds, later));
        // What the client is told of it can be closed; the embers strike the same.
        Assert.Equal((behind, beside, 0, grounds, later), Fight(true, "-concussive_trap_events"));
    }

    // "any gas clouds in the area are expanded": by half, over a second.
    [Fact]
    [Trait("Confirms", "ConcussiveTrapThrowPlayer")]
    public void A_concussive_trap_blows_gas_clouds_up()
    {
        if (!Ready) return;
        double Radius(bool blown, double at)
        {
            var s = World("Concussive Trap", 1, 1_000_000_000, "Poison Trap", (220, 200));
            Throw(s, 1, 3, 20, slot: 1);
            Assert.Single(s.GasClouds(3));
            if (blown) Throw(s, 3, at, 20); else Run(s, 3, at);
            return s.GasClouds(at).Single().Radius;
        }
        double still = Radius(false, 5.9), grown = Radius(true, 5.9);
        Assert.Equal(1.5, grown / still, 2);
    }

    static void Run(InstanceSessionPoe2 s, double from, double until)
    {
        for (double t = from; t < until; t += 1 / 30.0) _ = s.Tick(t).Count();
    }

    [Fact]
    public void The_detonation_is_shown_once_where_the_trap_lies()
    {
        if (!Ready) return;
        var s = World("Fire Trap", (222, 200));
        uint further = InstanceGemsPoe2.FurtherSkillId(0);
        byte[] id = [(byte)(further >> 24), (byte)(further >> 16), (byte)(further >> 8), (byte)further];
        var shown = Throw(s, 1, 4, 20).Where(m => m.Message[0] == 0x01 && m.Message[1] != 0xcd && m.Message.AsSpan().IndexOf(id) > 0).ToList();
        Assert.Single(shown);
        Assert.InRange(shown[0].At, 1 + TrapsPoe2.ArmingSeconds + TrapsPoe2.FlightSeconds(20), 3);
    }

    [Fact]
    public void The_throw_and_the_wave_follow_the_clients_numbers()
    {
        Assert.InRange(TrapsPoe2.FlightSeconds(20), 20 / 120.0, 20 / 120.0 * 1.02);
        Assert.Equal(0, TrapsPoe2.WaveShare(0, 0.8));
        Assert.Equal(0.875, TrapsPoe2.WaveShare(0.4, 0.8), 9);
        Assert.Equal(1, TrapsPoe2.WaveShare(0.8, 0.8));
        Assert.Equal(1, TrapsPoe2.WaveShare(0, 0));
    }

    [Fact]
    public void The_small_explosions_lie_within_the_radius_and_the_last_of_the_spread_on_it()
    {
        var cells = TrapsPoe2.SecondaryCells((200, 200), 18.4, 6, 0x8001, 100);
        Assert.Equal(6, cells.Count);
        double[] far = [.. cells.Select(c => Math.Sqrt((c.X - 200) * (c.X - 200) + (c.Y - 200) * (c.Y - 200)))];
        Assert.InRange(far[^1], 17.4, 19.4);
        Assert.All(far, d => Assert.InRange(d, 0, 19.4));
        Assert.NotEqual(cells, TrapsPoe2.SecondaryCells((200, 200), 18.4, 6, 0x8002, 100));
    }

    static void Use(InstanceSessionPoe2 s, double at, double until, int slot)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), 1, 0), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
        for (double t = at + 0.05; t < until; t += 1 / 30.0) _ = s.Tick(t).Count();
    }

    // Detonate's area is 70 % more at its last level: the fire's 24 or so units reach a monster just outside the trap's own radius.
    [Theory]
    [InlineData(1, false)]
    [InlineData(40, true)]
    public void Detonate_sets_off_every_trap_at_once_with_its_area(int level, bool reaches)
    {
        if (!Ready) return;
        var fire = PresetWorldPoe2.Gems.Triggered("FireTrapPlayer")!.Effect;
        int radius = fire.Sets![0].Stats["active_skill_base_area_of_effect_radius"], cells = (int)(radius * 10 / 10.87);
        // Beyond the plain radius and its slack, within 1.3 times that; no monster is within the 16 cells that set a trap off.
        var s = World(60, "Fire Trap", level, Life, "Detonate", (220 + cells + 5, 200), (220, 200 + cells - 1));
        Throw(s, 1, 2, 20);
        Throw(s, 2, 4, 20, -1);
        Assert.Equal(2, s.Traps.Count);
        Use(s, 4, 5.5, 1);
        Assert.Empty(s.Traps);
        Assert.True(s.MonsterLife(1) < Life);
        Assert.Equal(reaches, s.MonsterLife(0) < Life);
    }

    // "If you use this Skill from Stealth, all of the detonations count as Ambushing, and gain damage from your Darkness": 2 % more for each.
    [Theory]
    [Trait("Confirms", "DetonatePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Detonate_from_stealth_ambushes_with_the_darkness_it_uses(int level)
    {
        if (!Ready) return;
        (double Lost, int Left, bool Hidden) Go(bool hidden, int darkness, bool again = false)
        {
            var s = World(60, "Fire Trap", level, Life, "Detonate", (238, 200));
            s.BonusPlayerStats["damage_+%"] = 900;       // so that whole numbers say enough
            s.CombatRandom = new Random(5);
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            s.BonusPlayerStats["base_darkness_regeneration_per_minute"] = 1;      // it gives the player Darkness
            Throw(s, 1, 2, 20);
            if (again) Throw(s, 2, 4, 20, 3);
            for (double t = 2; !again && t < 4; t += 1 / 30.0) _ = s.Tick(t).Count();
            Assert.Equal(again ? 2 : 1, s.Traps.Count);
            foreach (var _ in s.GainDarkness(darkness, 4)) { }
            if (hidden) foreach (var _ in s.EnterStealth(4)) { }
            int had = s.CurrentDarkness;
            Use(s, 4.05, 6, 1);
            Assert.Equal(darkness, had);
            return (Life - s.MonsterLife(0), s.CurrentDarkness, s.InStealth);
        }
        var plain = Go(false, 30);
        var ambush = Go(true, 0);
        var dark = Go(true, 30);
        Assert.True(plain.Lost > 0);
        Assert.Equal((false, false), (ambush.Hidden, dark.Hidden));
        Assert.True(plain.Left >= 30);
        Assert.True(dark.Left < 15, $"{dark.Left}");
        Assert.Equal(1.6, dark.Lost / ambush.Lost, 0.1);
        Assert.Equal(1.6, Go(true, 30, again: true).Lost / Go(true, 0, again: true).Lost, 0.1);      // every one of them
    }

    [Fact]
    [Trait("Confirms", "DetonatePlayer")]
    public void Detonate_without_a_trap_leaves_stealth_alone()
    {
        if (!Ready) return;
        var s = World("Fire Trap", 1, Life, "Detonate");
        foreach (var _ in s.EnterStealth(1)) { }
        Use(s, 1.1, 1.5, 1);
        Assert.True(s.InStealth);
    }

    // Weaver's Trap with a fire and a freezing trap in it.
    static InstanceSessionPoe2 Weaving(int level, int x = 400, int y = 400)
    {
        static uint Hash(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SkillKind).Hash;
        List<SavedGem> gems = [new(Hash("Weaver's Trap"), level, 0), new(Hash("Fire Trap"), level, 0, Socket: 0), new(Hash("Freezing Trap"), level, 0, Socket: 1)];
        List<Poe2Monster> monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(x, y, Life, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique })];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, gems, monsters);
        s.Arrange("wear", 0.01, Tool);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.05);       // the socketed skills get their records with the first tick
        return s;
    }

    [Theory]
    [Trait("Confirms", "WeaverTrapThrowPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Weavers_trap_throws_one_of_each_trap_in_it_and_spends_their_uses(int level)
    {
        if (!Ready) return;
        var s = Weaving(level);
        uint fire = InstanceGemsPoe2.SocketedSkillId(0, 0), ice = InstanceGemsPoe2.SocketedSkillId(0, 1);
        int fires = s.TrapUses(fire, 1).Left, ices = s.TrapUses(ice, 1).Left;
        Assert.True(fires > 0 && ices > 0);
        Throw(s, 1, 2.4, 20);
        Assert.Equal(2, s.Traps.Count);
        Assert.All(s.Traps, t => Assert.InRange(Math.Sqrt(Math.Pow(t.X - 220, 2) + Math.Pow(t.Y - 200, 2)), 7, 13));
        Assert.Equal((fires - 1, ices - 1), (s.TrapUses(fire, 2).Left, s.TrapUses(ice, 2).Left));
    }

    // The client's action does not start when no trap in it has a use left (1.0.1: 0x141ca3eb0).
    [Fact]
    public void Weavers_trap_is_not_thrown_without_a_trap_in_it()
    {
        if (!Ready) return;
        static bool Starts(InstanceSessionPoe2 s) =>
            Throw(s, 1, 1.2, 20).Any(m => Convert.ToHexString(m.Message).StartsWith("01C8" + s.PlayerId.ToString("X8")));
        var full = Weaving(1);
        if (SkillCooldownPoe2.TellsTheTime)      // the client counts only the traps whose record has a cooldown (0x141ca3030)
            Assert.All([0, 1], socket => Assert.Contains((SkillCooldownPoe2.HasCooldownStat, 1), ((GrantedSkillPoe2)WornStats.Call(full, "RecordOf", InstanceGemsPoe2.SocketedSkillId(0, socket))!).Stats!));
        Assert.True(Starts(full));
        var s = World("Weaver's Trap", (400, 400));
        s.Tick(0.05);
        Assert.False(Starts(s));
        Assert.Empty(s.Traps);
    }

    // Her ACT has no blow with a trap tool in hand: the client's action had no clip, never ended, and she could start nothing more (live 2026-12-28).
    [Fact]
    public void A_trap_tool_strikes_no_blow()
    {
        if (!Ready) return;
        var s = World("Fire Trap", (205, 200));
        s.Tick(0.05);
        byte[] punch = PresetWorldPoe2.UseOn(Poe2StartingSkills.PunchId, s.MonsterId(0), 205, 200);
        Assert.DoesNotContain(s.Handle(punch, 1), m => Convert.ToHexString(m).StartsWith("01C8"));
        s.Arrange("wear", 1.1, "Metadata/Items/Weapons/OneHandWeapons/OneHandSwords/FourOneHandSword1");
        Assert.Contains(s.Handle(punch, 1.2), m => Convert.ToHexString(m).StartsWith("01C8"));
    }

    [Fact]
    [Trait("Confirms", "WeaverTrapThrowPlayer")]
    public void Weavers_trap_hastens_the_cooldown_of_the_traps_in_it_as_its_level_says()
    {
        if (!Ready) return;
        double Rate(int level) => Weaving(level).TrapUses(InstanceGemsPoe2.SocketedSkillId(0, 0), 1).Rate;
        var weaver = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Weaver's Trap" && g.Kind == Poe2Gems.SkillKind);
        double Of(int level) => (weaver.At(level)!.Combat!.Meta!["base_cooldown_speed_+%"]) / 100.0;
        Assert.True(Of(20) > Of(1));
        Assert.Equal(Of(20) - Of(1), Rate(20) - Rate(1), 6);
    }

    static List<byte[]> Bursts(IEnumerable<(double At, byte[] Message)> sent) => [.. sent.Select(m => m.Message).Where(m => m is [0x01, 0xf9, ..])];

    // The lab's films: the client drew none of the bursts, as none was sent.
    [Fact]
    public void The_traps_of_a_weavers_trap_burst_on_the_client_too()
    {
        if (!Ready) return;
        var bursts = Bursts(Throw(Weaving(1, 220, 200), 1, 5, 20));
        Assert.Equal([InstanceGemsPoe2.SocketedSkillId(0, 0) | 1u << 12, InstanceGemsPoe2.SocketedSkillId(0, 1) | 1u << 12],
            bursts.Select(m => (uint)(m[13] << 24 | m[14] << 16 | m[15] << 8 | m[16])).Order());
    }

    // The client draws this burst where the action starts, by the player without it (the lab's film).
    [Theory]
    [InlineData("Cluster Trap", true)]
    [InlineData("Fire Trap", false)]
    public void A_cluster_trap_bursts_where_it_lies(string trap, bool starts)
    {
        if (!Ready) return;
        var burst = Assert.Single(Bursts(Throw(World(trap, (220, 200)), 1, 4, 20)));
        Assert.Equal(starts, (burst[19] & 0x20) != 0);
        string cell = "80DC" + "80C8";
        Assert.EndsWith(starts ? cell + cell : cell, Convert.ToHexString(burst));
    }

    [Fact]
    public void An_empty_weavers_trap_throws_nothing()
    {
        if (!Ready) return;
        var s = World("Weaver's Trap", (400, 400));
        Throw(s, 1, 3, 20);
        Assert.Empty(s.Traps);
    }

    [Fact]
    public void Detonate_does_nothing_without_an_armed_trap()
    {
        if (!Ready) return;
        var s = World("Fire Trap", 1, Life, "Detonate");
        Assert.Empty(s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 1, 0), 1));
    }

    [Theory]
    [InlineData(1, -36)]
    [InlineData(40, 80)]
    public void Contingency_Plan_throws_two_traps_a_use_each_lets_nine_lie_and_hastens_their_cooldown(int level, int recovery)
    {
        if (!Ready) return;
        var s = World("Fire Trap", level, Life, "Contingency Plan");
        uint trap = InstanceGemsPoe2.GemSkillId(0);
        int uses = s.TrapUses(trap, 0.5).Left;
        double plain = s.TrapUses(trap, 0.5).Rate;
        Use(s, 1, 2, 1);
        Assert.True(s.HasBuff(s.PlayerId, "contingency_plan", 2));
        Assert.Equal(plain + recovery / 100.0, s.TrapUses(trap, 2).Rate, 6);
        // The record of the trap says so while it lasts, for the client throws by it.
        int Told() => s.PlayerSkills.First(k => k.Id == trap).RecordStats!.Where(r => r.Key == 0x722eu).Select(r => r.Value).SingleOrDefault();
        Assert.Equal(SkillSurveyKitPoe2.GemNamed("Contingency Plan").Effect.Sets![0].Stats["contingency_plan_additional_traps_to_attempt_to_throw"], Told());
        Throw(s, 2, 3.4, 20);
        Assert.Equal(2, s.Traps.Count);
        Assert.Equal(uses - 2, s.TrapUses(trap, 3.4).Left);
        Assert.All(s.Traps, c => Assert.InRange(Math.Sqrt((c.X - 220) * (c.X - 220) + (c.Y - 200) * (c.Y - 200)), 6.5, 12.1));
        if (uses == 3)
        {
            // The last use: a plain throw at the aim.
            Throw(s, 3.5, 4.8, 20);
            Assert.Equal(3, s.Traps.Count);
            Assert.Equal((220, 200), s.Traps[2]);
        }
        // The buff lasts 6 s, and only then its 50 s begin.
        for (double t = 5; t < 9; t += 1 / 30.0) _ = s.Tick(t).Count();
        Assert.False(s.HasBuff(s.PlayerId, "contingency_plan", 9));
        Assert.InRange(s.CooldownEnds(InstanceGemsPoe2.GemSkillId(1)) ?? 0, 57, 58.5);
        Assert.Equal(plain, s.TrapUses(trap, 9).Rate, 6);
        Assert.Equal(0, Told());
    }

    [Fact]
    public void Several_traps_lie_on_a_ring_round_the_aim_as_the_client_rolls_it()
    {
        // tinymt32_init(1) with the client's matrix; the angles are a third of a circle apart.
        var ring = TrapsPoe2.Ring((500, 500), 3, 0x8001);
        Assert.Equal(ring, TrapsPoe2.Ring((500, 500), 3, 0x8001));
        Assert.NotEqual(ring, TrapsPoe2.Ring((500, 500), 3, 0x8002));
        Assert.All(ring, c => Assert.InRange(Math.Sqrt((c.X - 500) * (c.X - 500) + (c.Y - 500) * (c.Y - 500)), 6.5, 12.1));
    }

    // The trap tool can be used, and its hits are large enough for a percentage to show.
    static void Strong(InstanceSessionPoe2 s, string type)
    {
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats[$"attack_minimum_added_{type}_damage"] = s.BonusPlayerStats[$"attack_maximum_added_{type}_damage"] = 1000;
    }

    // The life one trap takes from the monster beside it.
    static int Struck(string skill, int until, params (string Stat, int Value)[] stats)
    {
        var s = World(skill, (225, 200));
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        s.CombatRules = true;
        Strong(s, "physical");
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        Throw(s, 1, until, 20);
        return Life - s.MonsterLife(0);
    }

    [Theory]
    [InlineData("hazard_rearm_surpassing_%_chance", 100, 2)]
    [InlineData("hazard_rearm_surpassing_%_chance", 300, 4)]
    [InlineData("trap_rearm_surpassing_%_chance", 200, 3)]
    public void A_hazard_that_rearms_is_set_off_again(string stat, int chance, int times)
    {
        if (!Ready) return;
        double once = Struck("Shrapnel Trap", 8);
        Assert.True(once > 0);
        Assert.InRange(Struck("Shrapnel Trap", 8, (stat, chance)) / once, times - 0.1, times + 0.1);
    }

    [Fact]
    public void Trap_arming_duration_changes_the_delay_after_flight_but_not_the_flight()
    {
        if (!Ready) return;
        static double Delay(int percent)
        {
            var s = World("Shrapnel Trap", (260, 200));
            s.BonusPlayerStats["trap_arming_duration_+%"] = percent;
            Throw(s, 1, 2.1, 20);
            var traps = (System.Collections.IEnumerable)typeof(InstanceSessionPoe2)
                .GetField("_traps", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;
            var trap = Assert.Single(traps.Cast<object>());
            double Read(string name) => (double)trap.GetType().GetProperty(name)!.GetValue(trap)!;
            return Read("ArmedAt") - Read("LandsAt");
        }
        Assert.Equal(0.4, Delay(0), 6);
        Assert.Equal(0.34, Delay(-15), 6);
        Assert.Equal(0.26, Delay(-35), 6);
        Assert.Equal(0, Delay(-120), 6);
    }

    [Fact]
    public void Explosives_Expert_adds_critical_damage_only_to_traps()
    {
        if (!Ready) return;
        var s = World("Shrapnel Trap", (225, 200));
        s.CombatRules = true;
        uint id = InstanceGemsPoe2.GemSkillId(0);
        int Bonus(uint skill, double at) => s.PlayerAttackCriticalBonus(at, skill);
        int plain = Bonus(0, 1), trap = Bonus(id, 1);
        s.BonusPlayerStats["trap_critical_strike_multiplier_+"] = 40;
        Assert.Equal(trap + 40, Bonus(id, 2));
        Assert.Equal(plain, Bonus(0, 2));
    }

    // The Lead Trap's "Trap Rearm time is 4 seconds": it lands and arms within two seconds, and is set off once more four later.
    [Fact]
    public void A_trap_rearms_after_its_own_time()
    {
        if (!Ready) return;
        (string, int)[] lead = [("trap_rearm_surpassing_%_chance", 100), ("trap_implicit_trap_rearm_time_override_ms", 4000)];
        double once = Struck("Shrapnel Trap", 4);
        Assert.True(once > 0);
        Assert.InRange(Struck("Shrapnel Trap", 4, lead[0]) / once, 1.9, 2.1);
        Assert.InRange(Struck("Shrapnel Trap", 5, lead) / once, 0.9, 1.1);
        Assert.InRange(Struck("Shrapnel Trap", 8, lead) / once, 1.9, 2.1);
    }

    [Fact]
    public void Hazard_Damage_counts_for_a_trap()
    {
        if (!Ready) return;
        double plain = Struck("Shrapnel Trap", 4);
        Assert.InRange(Struck("Shrapnel Trap", 4, ("hazard_damage_+%", 100)) / plain, 1.9, 2.1);
    }

    [Fact]
    public void A_hazards_own_critical_stats_count_for_a_trap()
    {
        if (!Ready) return;
        double plain = Struck("Shrapnel Trap", 4), critical = Struck("Shrapnel Trap", 4, ("hazard_critical_strike_chance_+%", 1000));
        Assert.InRange(critical / plain, 1.9, 2.1);
        Assert.InRange(Struck("Shrapnel Trap", 4, ("hazard_critical_strike_chance_+%", 1000), ("hazard_critical_strike_multiplier_+", 100)) / plain, 2.85, 3.15);
    }

    [Fact]
    public void Hazard_Area_widens_a_traps_blast()
    {
        if (!Ready) return;
        // In reach of the trap that the first monster sets off, only with four times the area.
        int Far(int area, int at)
        {
            var s = World("Shrapnel Trap", (225, 200), (at, 200));
            s.BonusPlayerStats["hazard_area_of_effect_+%"] = area;
            Throw(s, 1, 4, 20);
            return Life - s.MonsterLife(1);
        }
        int reach = Enumerable.Range(226, 80).TakeWhile(x => Far(0, x) > 0).Last() - 220, wide = Enumerable.Range(226, 150).TakeWhile(x => Far(300, x) > 0).Last() - 220;
        Assert.InRange(wide, 2 * reach - 6, 2 * reach + 2);   // the reach has the monster's own size in it once
    }

    [Fact]
    public void Hazard_Immobilisation_buildup_counts_for_a_traps_freeze_and_stun()
    {
        if (!Ready) return;
        (double Freeze, double Stun) Bars(string skill, int more)
        {
            var s = World(skill, (225, 200));
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
            s.StunBar = true;
            Strong(s, "cold");
            s.BonusPlayerStats["attack_minimum_added_cold_damage"] = s.BonusPlayerStats["attack_maximum_added_cold_damage"] = 100;
            s.BonusPlayerStats["attack_minimum_added_lightning_damage"] = s.BonusPlayerStats["attack_maximum_added_lightning_damage"] = 100;     // cold builds up no stun
            s.BonusPlayerStats["hazard_hit_damage_immobilisation_multiplier_+%"] = more;
            Throw(s, 1, 3, 20);
            return (s.MonsterBars(0).Freeze, s.MonsterStunShare(0));
        }
        var (freeze, stun) = Bars("Freezing Trap", 0);
        var (frozen, stunned) = Bars("Freezing Trap", 100);
        Assert.True(freeze > 0 && stun > 0, $"{freeze} {stun}");
        Assert.InRange(frozen / freeze, 1.97, 2.03);
        Assert.InRange(stunned / stun, 1.97, 2.03);
    }

    // Engineering Enigma: a throw more before the trap has to come back.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_node_gives_traps_a_further_use_of_their_cooldown(int more)
    {
        if (!Ready) return;
        var plain = World("Freezing Trap", (400, 200));
        int uses = plain.SkillUsesLeft(InstanceGemsPoe2.GemSkillId(0), 0.9)!.Value;
        var s = World("Freezing Trap", (400, 200));
        s.BonusPlayerStats["trap_skill_added_cooldown_count"] = more;
        double t = 1;
        int Left() => s.SkillUsesLeft(InstanceGemsPoe2.GemSkillId(0), t)!.Value;
        Assert.Equal(uses + more, Left());
        for (int k = 1; k <= uses + more; k++)
        {
            Throw(s, t, t + 1, 20);
            t += 1;
            Assert.Equal(uses + more - k, Left());
        }
    }

    [Theory]
    [InlineData(20)]
    [InlineData(50)]
    public void Hazard_Slow_Magnitude_counts_for_a_traps_chill(int more)
    {
        if (!Ready) return;
        double Chill(int value, int cold)
        {
            var s = World("Freezing Trap", (225, 200));
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
            s.CombatRules = true;
            s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
            s.BonusPlayerStats["attack_minimum_added_cold_damage"] = s.BonusPlayerStats["attack_maximum_added_cold_damage"] = cold;
            s.BonusPlayerStats["hazard_base_debuff_slow_magnitude_+%"] = value;
            Throw(s, 1, 2.2, 20);
            double most = 0;
            for (double t = 2.2; t < 4; t += 1 / 30.0) { s.Tick(t); most = Math.Max(most, s.MonsterChillSlow(0, t)); }
            return most;
        }
        // A hit cold enough to chill, and not so cold that the most a chill can be cuts it.
        int cold = 100;
        while (cold < 1_000_000 && Chill(0, cold) < 0.05) cold = cold * 21 / 20;
        double plain = Chill(0, cold);
        Assert.InRange(plain, 0.05, 0.33);      // a chill is half at the most
        Assert.Equal(1 + more / 100.0, Chill(more, cold) / plain, 0.02);
    }

    // "{0}% increased Slow Magnitude of Debuffs inflicted by Hazards" on a trap's chill, well inside a chill's 30 to 50 %.
    [Fact]
    public void Hazard_Slow_magnitude_counts_for_a_traps_chill()
    {
        if (!Ready) return;
        double Slow(int added, params (string Id, int Value)[] stats)
        {
            var s = World("Freezing Trap", (225, 200));
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
            s.BonusPlayerStats["attack_minimum_added_cold_damage"] = s.BonusPlayerStats["attack_maximum_added_cold_damage"] = added;
            foreach (var (id, value) in stats) s.BonusPlayerStats[id] = value;
            Throw(s, 1, 3, 20);
            return s.MonsterChillSlow(0, 3);
        }
        int cold = 1;
        while (Slow(cold) < 0.31 && cold < 100_000_000) cold += 1 + cold / 12;
        double plain = Slow(cold);
        Assert.InRange(plain, 0.31, 0.38);
        Assert.InRange(Slow(cold, ("hazard_base_debuff_slow_magnitude_+%", 30)) / plain, 1.295, 1.305);
        Assert.InRange(Slow(cold, ("hazard_base_debuff_slow_magnitude_+%", 20), ("debuff_slow_magnitude_+%", 10)) / plain, 1.295, 1.305);
    }

    // The client's own places (0x1423e3590): floor(2 sin + 0.5) and floor(-2 cos + 0.5) from the aim, the angle seeded with the player's id.
    [Theory]
    [InlineData(1u)]
    [InlineData(777u)]
    [InlineData(0x80000005u)]
    public void A_trap_thrown_onto_another_goes_two_cells_off_and_a_quarter_turn_on_when_that_is_taken_too(uint player)
    {
        var aim = (X: 500, Y: 500);
        double turn = Poe2TinyMt.Seeded(player).Uniform(0f, 360f) * Math.PI / 180;
        (int X, int Y) Off(int quarter) => (aim.X + (int)Math.Floor(2 * Math.Sin(turn + quarter * Math.PI / 2) + 0.5), aim.Y + (int)Math.Floor(-2 * Math.Cos(turn + quarter * Math.PI / 2) + 0.5));
        Assert.Equal(aim, TrapsPoe2.Beside(aim, [], player));
        Assert.Equal(aim, TrapsPoe2.Beside(aim, [(502, 500)], player));
        Assert.Equal(Off(0), TrapsPoe2.Beside(aim, [aim], player));
        Assert.Equal(Off(1), TrapsPoe2.Beside(aim, [aim, Off(0)], player));
    }

    [Fact]
    public void Two_traps_thrown_to_one_place_lie_apart()
    {
        if (!Ready) return;
        var s = World("Shrapnel Trap", (400, 200));
        Throw(s, 1, 4, 20);
        Throw(s, 4, 7, 20);
        Assert.Equal([(220, 200), TrapsPoe2.Beside((220, 200), [(220, 200)], s.PlayerId)], s.Traps);
        Assert.NotEqual(s.Traps[0], s.Traps[1]);
    }
}
