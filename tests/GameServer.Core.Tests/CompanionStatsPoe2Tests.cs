using System.Collections;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The player's stats about a companion's life and damage (InstanceSessionPoe2.Companions.cs).</summary>
[Collection(SharedState.Name)]
public class CompanionStatsPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public CompanionStatsPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const string Wolf = "SummonAzmerianWolfPlayer", Raven = "SummonMistRavenPlayer", Bear = Poe2SkillKinds.WildProtector, Warriors = "SummonSkeletalWarriorsPlayer";

    static bool Ready => SkillsWestWorldPoe2.Ready;

    static InstanceSessionPoe2 With(string effect, params (string, int)[] stats) => Armed(null, effect, stats);

    static InstanceSessionPoe2 Armed(string? weapon, string effect, params (string, int)[] stats)
    {
        var all = stats.ToDictionary(s => s.Item1, s => s.Item2);
        all["base_maximum_life"] = 100_000;
        var s = Bench.World(new("a companion", all, Weapon: weapon, Also: effect, Targets: [new(Armour: 1)], Before: (s, t) => Bench.Play(s, t, 3)));   // a monster with accuracy
        s.MonsterCriticals = false;
        s.CombatRandom = new Lowest();
        return s;
    }

    sealed class Lowest() : Random(1) { public override double NextDouble() => 0; }

    static object Minion(InstanceSessionPoe2 s, int k = 0) => ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[k]!;
    static int Life(InstanceSessionPoe2 s) => s.MinionLife(s.MinionIds[0])!.Value;
    static int Whole(InstanceSessionPoe2 s) => (int)Minion(s).GetType().GetProperty("MaximumLife")!.GetValue(Minion(s))!;
    static void SetLife(InstanceSessionPoe2 s, int life) => Minion(s).GetType().GetField("Life")!.SetValue(Minion(s), life);
    static void Hit(InstanceSessionPoe2 s, int damage, double at = 3) =>
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(damage, damage, 1000, 7, 21391, 26777), at, 0, false);
    static double More(InstanceSessionPoe2 s, double at = 3) => (double)SkillsEastWorldPoe2.Call(s, "MinionDamageMoreOn", Minion(s), 0, at)!;

    // ---- its life before the player's ----

    [Theory]
    [InlineData("companion_takes_%_damage_before_you", Wolf, 0.25)]
    [InlineData("companion_takes_%_damage_before_you", Bear, 0.25)]
    [InlineData("companion_takes_%_damage_before_you", Raven, 0)]       // it cannot be damaged
    [InlineData("companion_takes_%_damage_before_you", Warriors, 0)]    // no companion
    [InlineData("ascendancy_bear_companion_takes_%_damage_before_you", Bear, 0.25)]
    [InlineData("ascendancy_bear_companion_takes_%_damage_before_you", Wolf, 0)]
    [InlineData("companion_takes_%_damage_from_deflected_hits_before_you", Wolf, 0)]   // the hit is not deflected
    public void A_companion_takes_its_share_of_a_hit_before_the_player(string stat, string effect, double share)
    {
        if (!Ready) return;
        var (plain, s) = (With(effect), With(effect, (stat, 25)));
        Hit(plain, 400);
        int taken = plain.Sheet.MaximumLife - plain.PlayerLife, companion = Life(s);
        Assert.True(taken > 300);
        Hit(s, 400);
        Assert.Equal(taken * (1 - share), s.Sheet.MaximumLife - s.PlayerLife, 1.0);
        Assert.Equal(taken * share, companion - Life(s), 1.0);
    }

    [Fact]
    public void It_takes_no_more_than_the_life_it_has_and_dies_of_it()
    {
        if (!Ready) return;
        var (plain, s) = (With(Wolf), With(Wolf, ("companion_takes_%_damage_before_you", 25)));
        Hit(plain, 400);
        SetLife(s, 10);
        Hit(s, 400);
        Assert.Equal(plain.PlayerLife + 10, s.PlayerLife);
        Assert.Empty(s.MinionIds);
    }

    [Fact]
    public void A_deflected_hit_takes_the_share_of_deflected_hits()
    {
        if (!Ready) return;
        (string, int)[] deflects = [("base_evasion_rating", 100_000), ("base_deflection_rating_%_of_evasion_rating", 1000)];
        var (plain, s) = (With(Wolf, deflects), With(Wolf, [.. deflects, ("companion_takes_%_damage_from_deflected_hits_before_you", 25)]));
        Hit(plain, 400);
        int taken = plain.Sheet.MaximumLife - plain.PlayerLife, companion = Life(s);
        Hit(s, 400);
        Assert.True((bool)SkillsEastWorldPoe2.Field(s, "_hitDeflected")!);
        Assert.Equal(taken * 0.25, companion - Life(s), 1.0);
    }

    // ---- its recovery ----

    static int Charges(InstanceSessionPoe2 s) => s.Flasks.First(f => f.X == 0).Item.Charges;

    [Theory]
    [InlineData(1, 0.4, true)]      // from above low life to below it
    [InlineData(1, 0.3, false)]     // there already
    [InlineData(1, 0.9, false)]     // still above
    [InlineData(0, 0.4, false)]
    public void Emergency_Aid_a_companion_drinks_when_it_reaches_low_life(int keystone, double from, bool drinks)
    {
        if (!Ready) return;
        var s = With(Wolf, ("companion_takes_%_damage_before_you", 100), ("keystone_emergency_aid", keystone));
        s.UndamagedHealPercent = 0;   // Measure this source alone beyond the eight-second recovery delay.
        int charges = Charges(s), whole = Whole(s);
        SetLife(s, (int)(whole * from));
        Hit(s, (int)(whole * 0.1));
        int left = Life(s), player = s.PlayerLife;
        Assert.Equal(drinks, Charges(s) < charges);
        Bench.Play(s, 3, 15);
        Assert.Equal(drinks, Life(s) > left);
        Assert.Equal(player, s.PlayerLife);
        int spent = Charges(s);
        Hit(s, 1, 15);
        Assert.Equal(spent, Charges(s));   // only when it gets there
    }

    [Fact]
    public void Emergency_Aid_gives_the_companion_what_the_flask_gives_the_player()
    {
        if (!Ready) return;
        var s = With(Wolf, ("companion_takes_%_damage_before_you", 100), ("keystone_emergency_aid", 1));
        s.UndamagedHealPercent = 0;   // Measure this source alone beyond the eight-second recovery delay.
        var own = With(Wolf);
        own.SetPools(life: 1000);
        own.Handle(Convert.FromHexString("008C0000000000"), 3);
        Bench.Play(own, 3, 20);
        SetLife(s, (int)(Whole(s) * 0.36));
        Hit(s, (int)(Whole(s) * 0.05));
        int left = Life(s);
        Bench.Play(s, 3, 20);
        Assert.True(own.PlayerLife > 1000);
        Assert.Equal(Math.Min(Whole(s), left + own.PlayerLife - 1000), Life(s), 2.0);
    }

    [Theory]
    [InlineData(1, Wolf)]
    [InlineData(0, Wolf)]
    [InlineData(1, Warriors)]
    public void Flasks_give_the_same_life_to_companions(int stat, string effect)
    {
        if (!Ready) return;
        var s = With(effect, ("life_recovery_from_flasks_applies_to_companions", stat));
        s.UndamagedHealPercent = 0;   // Measure this source alone beyond the eight-second recovery delay.
        s.SetPools(life: 1000);
        SetLife(s, 1);
        s.Handle(Convert.FromHexString("008C0000000000"), 3);
        Bench.Play(s, 3, 20);
        int player = s.PlayerLife - 1000;
        Assert.True(player > 0);
        Assert.Equal(stat == 1 && effect == Wolf ? Math.Min(player, Whole(s) - 1) : 0, Life(s) - 1, 2.0);
    }

    [Theory]
    [InlineData(1, 500)]
    [InlineData(0, 0)]
    public void Leeched_life_goes_to_companions_too(int stat, int gained)
    {
        if (!Ready) return;
        var s = With(Wolf, ("life_leeched_from_hits_also_leeches_same_amount_to_companions", stat));
        SetLife(s, 1);
        WornStats.Call(s, "Leech", InstanceCombatPoe2.LifePool, 500.0);   // the player is at full life: the companion's goes on
        Bench.Play(s, 3, 6);
        Assert.Equal(gained, Life(s) - 1, 2.0);
    }

    [Theory]
    [InlineData(Bear, 120)]
    [InlineData(Wolf, 0)]
    public void Sacred_Unity_regenerates_the_Wild_Protector(string effect, int perMinute)
    {
        if (!Ready) return;
        var s = With(effect, ("ascendancy_bear_companion_life_regeneration_rate_per_minute_%", 120));
        s.UndamagedHealPercent = 0;   // Measure this source alone beyond the eight-second recovery delay.
        CompanionMovesPoe2Tests.EverydayOnly(s);     // the bear leeches with its slam: one it has begun is over by 6
        Bench.Play(s, 3, 6);
        SetLife(s, 1);
        Bench.Play(s, 6, 16);
        Assert.Equal(Whole(s) * perMinute / 100.0 / 6, Life(s) - 1, Whole(s) * 0.003 + 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Flasks_and_rapid_recovery_start_at_different_times_after_a_shared_hit(int share)
    {
        if (!Ready) return;
        var s = With(Wolf, ("life_recovery_from_flasks_applies_to_companions", share), ("companion_takes_%_damage_before_you", 100));
        s.UndamagedHealPercent = 10;
        s.SetPools(life: 1000);
        SetLife(s, Whole(s) / 2);
        Hit(s, (int)(Whole(s) * 0.1), 3);
        int left = Life(s);
        s.Handle(Convert.FromHexString("008C0000000000"), 3);
        Bench.Play(s, 3, 10.9);
        int fromFlask = s.PlayerLife - 1000;
        Assert.True(fromFlask > 0);
        Assert.Equal(left + share * fromFlask, Life(s), 2.0);
        Bench.Play(s, 10.9, 12);
        Assert.Equal(left + share * fromFlask + 0.1 * Whole(s), Life(s), Whole(s) * 0.006 + 2);
    }

    [Theory]
    [InlineData(35, 8 / 1.35)]
    [InlineData(0, 8)]
    public void Companions_revive_faster_while_every_minion_is_one(int faster, double seconds)
    {
        if (!Ready) return;
        var s = With(Wolf, ("companion_takes_%_damage_before_you", 100), ("minion_resummon_speed_+%_if_all_active_minions_are_companions", faster));
        Hit(s, 90_000);
        Assert.Empty(s.MinionIds);
        double t = 3;
        for (; t < 20 && s.MinionIds.Count == 0; t += 0.02) s.Tick(t);
        Assert.InRange(t - 3, seconds - 0.1, seconds + 0.3);
    }

    // ---- its damage ----

    [Fact]
    public void Idols_and_immobilised_enemies_add_to_a_companions_increases()
    {
        if (!Ready) return;
        double plain = More(With(Wolf));
        Assert.Equal(1.3, More(With(Wolf, ("companion_damage_+%_per_socketed_idol", 10), (Poe2Spirit.SocketedIdols, 3))) / plain, 6);
        var s = With(Wolf, ("companion_damage_+%", 20), ("companion_damage_+%_vs_immobilised_enemies", 60));
        Assert.Equal(1.2, More(s) / plain, 6);
        SkillsEastWorldPoe2.Freeze(s, 0, 10);
        Assert.Equal(1.8, More(s) / plain, 6);
        Assert.Equal(1, More(With(Warriors, ("companion_damage_+%_per_socketed_idol", 10), (Poe2Spirit.SocketedIdols, 3))) / More(With(Warriors)), 6);
    }

    [Fact]
    public void Marked_enemies_take_more_from_companions()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Marking(int value)
        {
            var s = Bench.World(new("a companion and a mark", new Dictionary<string, int> { ["companions_you_control_gain_damage_+%_against_enemies_marked_by_you"] = value },
                Also: Wolf, Before: (s, t) => Bench.Play(s, t, 3)), gem: "FreezingMarkPlayer");
            return s;
        }
        var s = Marking(40);
        double before = More(s);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 3);
        s.Handle(Convert.FromHexString("01AC00"), 3.02);
        Bench.Play(s, 3.02, 5);
        Assert.Equal(1.4, More(s, 5) / before, 6);
    }

    [Theory]
    [InlineData("companion_%_damage_as_chaos")]
    [InlineData("companion_%_damage_as_cold")]
    [InlineData("companions_in_presence_non_skill_base_all_damage_%_to_gain_as_random_element")]
    public void Extra_damage_of_another_type(string stat)
    {
        if (!Ready) return;
        double Gains(string effect)
        {
            var s = With(effect, (stat, 12));
            return (double)SkillsEastWorldPoe2.Call(s, "CompanionGains", Minion(s), 0, 3.0)!;
        }
        Assert.Equal(1.12, Gains(Wolf), 6);
        Assert.Equal(1, Gains(Warriors), 6);
    }

    [Fact]
    public void Each_type_of_dead_companion_gives_the_living_more_damage()
    {
        if (!Ready) return;
        var s = With(Wolf, ("companion_damage_+%_final_from_idol_per_different_dead_companion", 15));
        double plain = More(s);
        var reviving = (IList)SkillsEastWorldPoe2.Field(s, "_reviving")!;
        reviving.Add((InstanceGemsPoe2.GemSkillId(1), 100));
        reviving.Add((InstanceGemsPoe2.GemSkillId(1), 100));   // of one pack
        Assert.Equal(1.15, More(s) / plain, 6);
    }

    [Theory]
    [InlineData(1, 1.4)]
    [InlineData(0, 1)]
    public void Increased_companion_damage_can_count_for_the_player(int stat, double more)
    {
        if (!Ready) return;
        double Of(int companion) => Bench.Probes["fire spell hit"](Bench.Plain,
            new Dictionary<string, int> { ["companion_damage_+%"] = companion, ["companion_damage_increases_and_reductions_also_affects_you"] = stat });
        Assert.Equal(more, Of(40) / Of(0), 2);
    }

    // ---- after its hit ----

    static void Strikes(InstanceSessionPoe2 s, int damage, double at = 3) => WornStats.Call(s, "MinionDamagesMonster", Minion(s), 0, damage, at);
    static double Speed(InstanceSessionPoe2 s, double at) => (double)SkillsEastWorldPoe2.Call(s, "MinionSpeedMore", Minion(s), at)!;

    // The Mórrigan's Balance: 60 % of the main hand weapon's damage is added to a companion's hit, and to no other minion's.
    [Theory]
    [InlineData(Wolf, true)]
    [InlineData(Warriors, false)]
    public void A_companions_attack_gains_a_share_of_the_main_hand_weapon(string effect, bool gains)
    {
        if (!Ready) return;
        (double Lost, Poe2Items.WeaponValues Weapon) Of(int share)
        {
            var s = Armed(Bench.BaseOf(5), effect, ("weapon_damage_%_granted_to_companions", share));
            var type = (Poe2Items.ItemType)typeof(InstanceSessionPoe2).GetProperty("MainHand", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
            double before = s.MonsterLife(0);
            Strikes(s, 1000);
            return (before - s.MonsterLife(0), type.Weapon!);
        }
        var (plain, weapon) = Of(0);
        double ratio = Of(60).Lost / plain;
        Assert.True(weapon.MinimumDamage > 0);
        if (gains) Assert.InRange(ratio, 1 + weapon.MinimumDamage * 0.6 / 1000 - 0.002, 1 + weapon.MaximumDamage * 0.6 / 1000 + 0.002);
        else Assert.Equal(1, ratio, 6);
        Assert.True(!gains || ratio > 1);
    }

    // ---- Manifest Weapon ----

    // Wieldable classes 5 (a mace) and 6 (a bow): "your main hand Melee Martial Weapon".
    [Theory]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(null, false)]
    public void Manifest_Weapon_copies_a_melee_weapon_in_the_main_hand(int? wieldable, bool there)
    {
        if (!Ready) return;
        var s = Armed(wieldable is int w ? Bench.BaseOf(w) : null, Poe2SkillKinds.ManifestWeapon);
        if (!there) { Assert.Empty(s.MinionIds); return; }
        Assert.Equal("Metadata/Monsters/AnimatedItem/AnimatedWeaponPlayerSummoned", s.MinionVariety(Assert.Single(s.MinionIds)));
        var type = (Poe2Items.ItemType)typeof(InstanceSessionPoe2).GetProperty("MainHand", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
        var monster = (Poe2Monster)Minion(s).GetType().GetField("Monster")!.GetValue(Minion(s))!;
        var held = Assert.Single(monster.Object.Held!.Items);
        Assert.Equal((Poe2MonsterWeapons.MainSlot, (byte)(type.ItemClass!.Value + 1), type.VisualIdentity), (held.Slot, held.Type, held.Art));
        // Immortal: a share of the player's hits does not go to it.
        Assert.True((bool)Minion(s).GetType().GetField("Untargetable")!.GetValue(Minion(s))!);
    }

    // 1 % increased damage per point of Strength, 1 % increased attack speed per three of Dexterity (level 1 and 20 alike).
    [Theory]
    [InlineData(Poe2SkillKinds.ManifestWeapon, 1)]
    [InlineData(Wolf, 0)]
    public void Manifest_Weapon_gains_damage_by_Strength_and_attack_speed_by_Dexterity(string effect, int share)
    {
        if (!Ready) return;
        var (plain, strong, quick) = (Armed(Bench.BaseOf(5), effect), Armed(Bench.BaseOf(5), effect, ("additional_strength", 100)), Armed(Bench.BaseOf(5), effect, ("additional_dexterity", 100)));
        Assert.True(strong.Sheet.Strength >= plain.Sheet.Strength + 100 && quick.Sheet.Dexterity >= plain.Sheet.Dexterity + 100);
        Assert.Equal((1 + share * strong.Sheet.Strength / 100.0) / (1 + share * plain.Sheet.Strength / 100.0), More(strong) / More(plain), 6);
        Assert.Equal((1 + share * (quick.Sheet.Dexterity / 3) / 100.0) / (1 + share * (plain.Sheet.Dexterity / 3) / 100.0), Speed(quick, 3) / Speed(plain, 3), 6);
    }

    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));

    // The clips as from the start: what it can do was asked before them.
    static void Clocked(InstanceSessionPoe2 s)
    {
        s.AnimationClips = Clips.Value;
        Minion(s).GetType().GetField("BeastCasts")!.SetValue(Minion(s), null);
    }

    // Its actions by skill, and what each took from the monster.
    static List<(double At, uint Skill, int Took, double Struck)> Swings(InstanceSessionPoe2 s, double from, double until)
    {
        var swings = new List<(double At, uint Skill, int Took, double Struck)>();
        for (double t = from; t < until; t += 1 / 30.0)
        {
            int had = s.MonsterLife(0);
            var sent = s.Tick(t);
            if (s.MonsterLife(0) < had && swings.Count > 0) swings[^1] = swings[^1] with { Took = swings[^1].Took + had - s.MonsterLife(0), Struck = t };
            foreach (var m in sent)
                if (m is [0x01, 0xc8, ..] && s.MinionIds.Contains(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2))))
                    swings.Add((t, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)), 0, 0));
        }
        return swings;
    }

    // The slam a two-handed mace gives it: every 6 seconds, 80 % more damage than its Strikes; none with a mace in one hand or a sword.
    [Theory]
    [InlineData(Poe2Items.TwoHandMaceWieldable, true)]
    [InlineData(5, false)]
    [InlineData(Poe2Items.TwoHandSwordWieldable, false)]
    public void Manifest_Weapon_slams_with_a_two_handed_mace(int wieldable, bool slams)
    {
        if (!Ready) return;
        var s = Armed(Bench.BaseOf(wieldable), Poe2SkillKinds.ManifestWeapon);
        Clocked(s);
        var swings = Swings(s, 3, 22);
        var strikes = swings.Where(x => x.Skill == ActorSkillsPoe2.FirstSkillId && x.Took > 0).ToList();
        Assert.True(strikes.Count > 3);
        var others = swings.Where(x => x.Skill != ActorSkillsPoe2.FirstSkillId).ToList();
        if (!slams) { Assert.Empty(others); return; }
        Assert.InRange(others.Count, 3, 4);
        Assert.All(others, x => Assert.Equal(ActorSkillsPoe2.FirstSkillId + 1, x.Skill));
        Assert.All(others.Zip(others.Skip(1)), p => Assert.InRange(p.Second.At - p.First.At, 5.99, 8));
        Assert.InRange(others[0].Took / strikes.Average(x => x.Took), 1.7, 1.9);
        // The contact of the clip's timeline (Mace_2h.atl), 1430.6 of its 2000 ms, in an action of its attack's one second at the attack speed its Dexterity gives.
        double speed = Speed(s, 3);
        Assert.InRange(others[0].Struck - others[0].At, 0.7153 / speed - 0.001, 0.7153 / speed + 0.035);
    }

    [Fact]
    public void Another_weapon_changes_the_attack_it_has()
    {
        if (!Ready) return;
        var s = Armed(Bench.BaseOf(Poe2Items.TwoHandMaceWieldable), Poe2SkillKinds.ManifestWeapon);
        Clocked(s);
        Assert.Contains(Swings(s, 3, 10), x => x.Skill == ActorSkillsPoe2.FirstSkillId + 1);      // it may have slammed just before
        s.Arrange("wear", 10, Bench.BaseOf(Poe2Items.TwoHandSwordWieldable));
        var after = Swings(s, 10, 24);
        Assert.Contains(after, x => x.Took > 0);
        Assert.DoesNotContain(after, x => x.Skill == ActorSkillsPoe2.FirstSkillId + 1);
        s.Arrange("wear", 24, Bench.BaseOf(Poe2Items.TwoHandMaceWieldable));
        Assert.Contains(Swings(s, 24, 38), x => x.Skill == ActorSkillsPoe2.FirstSkillId + 1);
    }

    // Onslaught: 20 % increased Skill Speed and 10 % increased movement speed.
    [Theory]
    [InlineData(100, true)]
    [InlineData(0, false)]
    public void A_companion_can_gain_Onslaught_on_a_kill(int chance, bool gains)
    {
        if (!Ready) return;
        var s = With(Wolf, ("companion_onslaught_on_kill_%", chance));
        double plain = Speed(s, 3);
        Strikes(s, 100);
        Assert.Equal(plain, Speed(s, 3), 6);   // it lives
        s.SetMonsterLife(0, 1);
        Strikes(s, 100);
        Assert.Equal(gains ? 1.2 : 1, Speed(s, 6.9) / plain, 6);
        Assert.Equal(plain, Speed(s, 7.1), 6);
    }

    // A coin's "Allies in your Presence ... Cursed Enemies they Kill ... Explode, dealing a quarter of their maximum Life as Chaos Damage".
    [Theory]
    [InlineData(100, true, 0, 0.25)]
    [InlineData(100, false, 0, 0)]       // not cursed
    [InlineData(0, true, 0, 0)]
    [InlineData(100, true, -100, 0)]     // the wolf stands outside the presence
    public void A_cursed_enemy_slain_by_an_ally_in_presence_explodes(int chance, bool cursed, int presence, double share)
    {
        if (!Ready) return;
        const int Many = 1_000_000;
        var s = Bench.World(new("an ally's explosion", new Dictionary<string, int> { ["base_maximum_life"] = 100_000, ["presence_area_+%"] = presence,
            ["allies_in_presence_have_explode_cursed_enemies_for_25%_life_as_chaos_on_kill_chance_%"] = chance }, Also: Wolf,
            Targets: [new(300, 200, Many), new(308, 200, Many), new(340, 200, Many)], Before: (s, t) => Bench.Play(s, t, 3)));
        s.MonsterCriticals = false;
        s.CombatRandom = new Lowest();
        if (cursed)
            WornStats.Call(s, "AddDebuff", 0, Activator.CreateInstance(typeof(InstanceSessionPoe2).GetNestedType("Debuff", BindingFlags.NonPublic)!, "EnfeeblePlayer", Poe2SkillKinds.Kind.Curse, null, 100.0, 1.0, 1.0,
                new Dictionary<Poe2SkillKinds.Element, int>(), 0.0, 1.0));
        int near = s.MonsterLife(1), far = s.MonsterLife(2);
        s.SetMonsterLife(0, 1);
        Strikes(s, 100);
        Assert.Equal(0, s.MonsterLife(0));
        s.Tick(3.05);
        Assert.Equal((share, 0.0), ((near - s.MonsterLife(1)) / (double)Many, (far - s.MonsterLife(2)) / (double)Many));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_companion_gains_Onslaught_on_hitting_a_marked_target(bool marks)
    {
        if (!Ready) return;
        var s = Bench.World(new("a companion and a mark", new Dictionary<string, int> { ["companions_gain_onslaught_on_hitting_enemies_marked_by_you_ms"] = 4000, ["companion_attack_speed_+%"] = -99 },
            Also: Wolf, Before: (s, t) => Bench.Play(s, t, 3)), gem: "FreezingMarkPlayer");
        if (marks)
        {
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 3);
            s.Handle(Convert.FromHexString("01AC00"), 3.02);
        }
        Bench.Play(s, 3.02, 5);
        double before = Speed(s, 5);
        Strikes(s, 100, 5);
        Assert.Equal(marks ? 0.2 : 0, Speed(s, 8.9) - before, 6);
        Assert.Equal(before, Speed(s, 9.1), 6);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public void Companions_have_Onslaught_while_the_player_is_an_animal(int stat, bool animal)
    {
        if (!Ready) return;
        var s = With(Wolf, ("companions_in_presence_have_onslaught_while_you_are_shapeshifted", stat));
        double plain = Speed(s, 3);
        if (animal) typeof(InstanceSessionPoe2).GetField("_form", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, Poe2ShapeShiftForm.Bear);
        Assert.Equal(stat == 1 && animal ? 1.2 : 1, Speed(s, 3) / plain, 6);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(0, false)]
    public void A_companions_hit_can_poison(int chance, bool poisons)
    {
        if (!Ready) return;
        var s = With(Wolf, ("companion_chance_to_poison_on_hit_%", chance), ("companion_attack_speed_+%", -99));
        Bench.Play(s, 3, 4.5);   // the swing under way
        Strikes(s, 10_000, 4.5);
        int left = s.MonsterLife(0);
        Bench.Play(s, 4.5, 4.5 + Poe2AilmentConstants.PoisonSeconds + 0.5);
        // The poison's share a second for its whole time, of 10,000.
        double all = poisons ? 10_000 * More(s) * Poe2AilmentConstants.PoisonPercentPerMinute / 100.0 / 60 * Poe2AilmentConstants.PoisonSeconds : 0;
        Assert.InRange(left - s.MonsterLife(0), all * 0.9 - 1, all * 1.1 + 1);
    }

    [Theory]
    [InlineData(1, true, Wolf, true)]
    [InlineData(0, true, Wolf, false)]
    [InlineData(1, false, Wolf, false)]       // the hit was not parried
    [InlineData(1, true, Warriors, false)]    // no companion
    public void A_parry_gives_companions_Onslaught_for_four_seconds(int stat, bool raise, string effect, bool has)
    {
        if (!Ready) return;
        var s = SkillsEastWorldPoe2.InFight(["DisengagePlayer", effect], 1, 1, SkillsEastWorldPoe2.Still(206, 200));
        SkillsEastWorldPoe2.WearBuckler(s);
        s.BonusPlayerStats["companions_gain_onslaught_when_you_parry"] = stat;
        for (double t = 0.5; t < 3; t += 0.05) s.Tick(t);
        Assert.NotEmpty(s.MinionIds);
        if (raise) SkillsEastWorldPoe2.Raise(s, 206, 200, 3);
        for (double t = 3; t < 3.5; t += 0.05) s.Tick(t);
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(10, 10, 1000, 7, 21391, 26777), 3.5, 0, true);
        Assert.Equal(raise, s.LastParry == 3.5);
        double until = (double)Minion(s).GetType().GetField("OnslaughtUntil")!.GetValue(Minion(s))!;
        if (has) Assert.Equal(3.5 + InstanceSessionPoe2.OnslaughtSeconds, until, 6); else Assert.True(until <= 3.5);
    }

    [Theory]
    [InlineData("companion_area_of_effect_+%", 44, 0, 1.2)]
    [InlineData("companion_area_of_effect_+%", 24, 20, 1.2)]     // one sum with the minions' own (by analogy with the damage)
    public void A_companions_areas_are_larger(string stat, int value, int minions, double farther)
    {
        if (!Ready) return;
        double Reach(params (string, int)[] stats) { var s = With(Wolf, stats); return (double)SkillsEastWorldPoe2.Call(s, "MinionReach", Minion(s))!; }
        Assert.Equal(farther, Reach((stat, value), ("minion_area_of_effect_+%", minions)) / Reach(), 6);
    }

    // KeywordPopups Gigantic: "20% more Maximum Life, 20% more Damage and 20% increased size".
    [Theory]
    [InlineData(Wolf, "companions_are_gigantic", 1.2)]
    [InlineData(Warriors, "companions_are_gigantic", 1)]      // no companion
    [InlineData(Wolf, "minions_are_gigantic", 1.2)]
    public void Gigantic_companions_have_more_life_and_damage(string effect, string stat, double more)
    {
        if (!Ready) return;
        var (plain, s) = (With(effect), With(effect, (stat, 1)));
        Assert.Equal(Whole(plain) * more, Whole(s), 1.0);
        Assert.Equal(more, More(s) / More(plain), 6);
        if (stat[0] == 'c') Assert.Equal(1.2, More(With(Wolf, (stat, 1), ("minions_are_gigantic", 1))) / More(With(Wolf)), 6);   // once
    }

    // KeywordPopups Rage: 1 % more attack damage each, by one hit in half a second, at most 30, lost from 4 seconds on.
    [Theory]
    [InlineData(Wolf, 5)]
    [InlineData(Warriors, 0)]
    public void Companions_gain_Rage_on_hit(string effect, int each)
    {
        if (!Ready) return;
        var s = With(effect, ("companions_in_presence_gain_x_rage_on_hit", 5));
        double At(double t) => More(s, t);
        Minion(s).GetType().GetField("Rage")!.SetValue(Minion(s), 0.0);
        Minion(s).GetType().GetField("RageAt")!.SetValue(Minion(s), double.NegativeInfinity);
        double plain = At(3);
        void Struck(double t) => ((System.Collections.IEnumerable)SkillsEastWorldPoe2.Call(s, "MinionDamagesMonster", Minion(s), 0, 1, t)!).Cast<object>().Count();
        Struck(3);
        Assert.Equal(1 + each / 100.0, At(3) / plain, 6);
        Struck(3.4);
        Assert.Equal(1 + each / 100.0, At(3.4) / plain, 6);
        Struck(3.5);
        Assert.Equal(1 + 2 * each / 100.0, At(3.5) / plain, 6);
        for (int k = 1; k <= 8; k++) Struck(3.5 + k);
        Assert.Equal(1 + Math.Min(30, 10 * each) / 100.0, At(11.5) / plain, 6);
        Assert.Equal(1 + Math.Max(0, Math.Min(30, 10 * each) - 5) / 100.0, At(16.5) / plain, 6);
        Assert.Equal(1, At(22) / plain, 6);
    }

    // "Allies in your Presence Regenerate {0} Rage per second if you have gained Rage Recently": five a second for four seconds after
    // the player's gain, held four more, then lost at five a second.
    [Fact]
    public void Allies_in_the_presence_regenerate_Rage_after_the_player_gained_some()
    {
        if (!Ready) return;
        const string Stat = "allies_in_presence_regenerate_X_rage_per_minute_if_you_gained_rage_recently";
        double[] Rage(int value, bool gains, params (string, int)[] more)
        {
            var s = With(Wolf, [(Stat, value), .. more]);
            double plain = More(s, 3), t = 3;
            if (gains) s.GainRageNow(1, 3);
            return [.. new[] { 5.0, 7, 10.5, 12.1 }.Select(until => { t = Bench.Play(s, t, until); return (More(s, t) / plain - 1) * 100; })];
        }
        var five = Rage(300, true);
        Assert.InRange(five[0], 9, 11);
        Assert.InRange(five[1], 19, 21);
        Assert.Equal(five[1], five[2], 0.01);
        Assert.InRange(five[3], five[2] - 7, five[2] - 3);
        Assert.InRange(Rage(150, true)[1], 9, 11);
        Assert.Equal(new double[4], Rage(300, false));
        Assert.Equal(new double[4], Rage(0, true));
        Assert.Equal(new double[4], Rage(300, true, ("presence_area_+%", -100)));
    }

    // Two life for each of the player's Strength, before the increases; Path of Building's rule.
    [Fact]
    public void A_companion_gains_the_players_Strength()
    {
        if (!Ready) return;
        (int Life, int Strength) Of(string effect, params (string Stat, int Value)[] stats)
        {
            var s = With(effect, stats);
            return (s.MinionLife(s.MinionIds[0])!.Value, s.Sheet.Strength);
        }
        var plain = Of(Wolf);
        foreach (int more in new[] { 0, 100 })
        {
            var strong = Of(Wolf, ("companions_gain_your_strength", 1), ("additional_strength", more));
            Assert.Equal(plain.Strength + more, strong.Strength);
            Assert.Equal(plain.Life + 2 * strong.Strength, strong.Life, 1.0);
        }
        var both = Of(Wolf, ("companions_gain_your_strength", 1), ("companion_maximum_life_+%", 50));
        Assert.Equal(1.5 * (plain.Life + 2 * both.Strength), both.Life, 1.5);
        Assert.Equal(Of("SummonSkeletalWarriorsPlayer").Life, Of("SummonSkeletalWarriorsPlayer", ("companions_gain_your_strength", 1)).Life);
    }
}
