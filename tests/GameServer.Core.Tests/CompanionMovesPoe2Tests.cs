using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The companions' own skills and Commands (InstanceSessionPoe2.CompanionMoves.cs), against their rows in monster-skills.json.</summary>
[Collection(SharedState.Name)]
public class CompanionMovesPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public CompanionMovesPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const string Wolf = "SummonAzmerianWolfPlayer", Raven = "SummonMistRavenPlayer", Bear = Poe2SkillKinds.WildProtector, Pack = "WolfPackPlayer", Hyenas = "HyenaCacklePlayer",
        Werewolves = "WerewolfPackPlayer";
    const int Big = 100_000_000;
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));

    static object Of(object from, string field) => from.GetType().GetField(field, Any)!.GetValue(from)!;
    static void Put(object to, string field, object? value) => to.GetType().GetField(field, Any)!.SetValue(to, value);
    static List<object> Minions(InstanceSessionPoe2 s) => [.. ((IList)Of(s, "_minions")).Cast<object>()];
    static object Call(InstanceSessionPoe2 s, string method, params object?[] given) =>
        typeof(InstanceSessionPoe2).GetMethods(Any).First(m => m.Name == method && m.GetParameters().Length == given.Length).Invoke(s, given)!;
    static MonsterKit Kit(object minion) => ((Poe2Monster)Of(minion, "Monster")).Kit!;
    static Poe2Monsters.Attack Attack(object minion) => ((Poe2Monster)Of(minion, "Monster")).Attack!;
    static int Lost(InstanceSessionPoe2 s, int i) => Big - s.MonsterLife(i);
    static Poe2Monster Foe(int x, int y = 200, int life = Big) => SkillsWestWorldPoe2.Still(x, y, life, level: 1);

    // Every companion holds still: only what a test asks for happens.
    static InstanceSessionPoe2 World(string effect, params Poe2Monster[] monsters) => World(effect, null, monsters);

    static InstanceSessionPoe2 World(string effect, int? weapon, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, 20, monsters, CharacterClass.Witch, [], []);
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        if (weapon is int wieldable) Assert.True(s.Arrange("wear", 0.01, PlayerStatBenchPoe2.BaseOf(wieldable)).Result.Ok);
        (s.BonusSpirit, s.CombatRules, s.CombatRandom, s.HitTypes) = (2000, true, new ItemWorldPoe2.Always(0.9999), HitTypes.Value);
        s.AilmentRandom = new ItemWorldPoe2.Always(0.9999);     // only what is certain
        Run(s, 0.1, 0.2);
        for (double t = 0.2; t < 4; t += 1 / 30.0) { Hold(s); Run(s, t, t + 1 / 30.0); }
        Hold(s);
        return s;
    }

    /// <summary>The companions there are now keep to their everyday attack.</summary>
    internal static void EverydayOnly(InstanceSessionPoe2 s)
    {
        foreach (var m in Minions(s)) foreach (var o in Kit(m).CompanionMoves) ((Dictionary<uint, double>)Of(m, "MovesReady"))[o.SkillId] = 1000;
    }

    static void Hold(InstanceSessionPoe2 s) { foreach (var m in Minions(s)) { Put(m, "FreeAt", 1000.0); Put(m, "Hit", null); } }

    // One use of a skill at monster 0, and what comes of it.
    static object Use(InstanceSessionPoe2 s, string skill, double now = 4, double until = 7)
    {
        var m = Minions(s)[0];
        var move = Kit(m).CompanionMoves.First(o => o.Skill.Id == skill);
        Call(s, "CompanionUses", m, move, Attack(m), 0, Call(s, "MinionCell", m, now), now);
        Hold(s);
        for (double t = now; t < until; t += 1 / 30.0) { Hold(s); Run(s, t, Math.Min(until, t + 1 / 30.0)); }
        return m;
    }

    static (int Min, int Max) Plain(object minion)
    {
        var m = (Poe2Monster)Of(minion, "Monster");
        var a = Poe2Monsters.AttackOf(m.Variety!, m.LevelStats, minion: true)!;
        return (a.MinimumDamage, a.MaximumDamage);
    }

    // GrantedEffectStatSetsPerLevel's BaseMultiplier: 15000, 20000 and none.
    [Theory]
    [InlineData(Wolf, 2.5)]
    [InlineData(Raven, 3)]
    [InlineData(Bear, 1)]
    [InlineData("SummonSkeletalWarriorsPlayer", 1)]
    public void The_everyday_attack_has_its_own_multiplier(string effect, double times)
    {
        if (!Ready) return;
        var m = Minions(World(effect))[0];
        Assert.Equal(((int)Math.Round(Plain(m).Min * times), (int)Math.Round(Plain(m).Max * times)), (Attack(m).MinimumDamage, Attack(m).MaximumDamage));
    }

    [Theory]
    [InlineData(Wolf, "WolfPackleaderDashAttack", 7, false)]
    [InlineData(Wolf, "WolfPackleaderLungeBite", 3.5, true)]
    [InlineData(Werewolves, "MAASBaronEndgameBasic", 1, false)]
    public void A_strike_of_its_own_hits_its_target_alone(string effect, string skill, double times, bool bleeds)
    {
        if (!Ready) return;
        var s = World(effect, Foe(203), Foe(206));
        var m = Use(s, skill);
        var (min, max) = Plain(m);
        double hit = Lost(s, 0);
        if (bleeds) Assert.True(hit > max * times);     // and the bleeding, 100 %
        else Assert.InRange(hit, Math.Floor(min * times), Math.Ceiling(max * times));
        Assert.Equal(0, Lost(s, 1));
        Assert.Equal(bleeds, (bool)Call(s, "HasBuff", s.MonsterId(0), "bleeding", 7.0));
    }

    [Fact]
    public void The_wolfs_everyday_attack_maims()
    {
        if (!Ready) return;
        var s = World(Wolf, Foe(203));
        Assert.Equal(1, s.MonsterMaimed(0, 4));
        Put(Minions(s)[0], "FreeAt", 0.0);
        Put(Minions(s)[0], "NextDecision", 0.0);
        EverydayOnly(s);
        Run(s, 4, 6);
        Assert.True(Lost(s, 0) > 0);
        Assert.Equal(0.7, s.MonsterMaimed(0, 6), 6);
    }

    // The hit by type of each skill, as ActiveSkills and its stat set convert it.
    [Theory]
    [InlineData(Raven, "MistRavenDriveByAttack", 30, 0, 70)]
    [InlineData(Raven, "MistRavenCommandDiveBomb", 30, 0, 70)]
    [InlineData(Werewolves, "GSBaronWolfSummonDeathExplodeMinion", 0, 100, 0)]
    [InlineData(Wolf, "WolfPackleaderLungeBite", 100, 0, 0)]
    public void Each_skill_has_its_damage_types(string effect, string skill, double physical, double cold, double chaos)
    {
        if (!Ready) return;
        var s = World(effect);
        var m = Minions(s)[0];
        Assert.True((bool)Of(m, "OwnTypes"));
        Put(m, "HitEffect", skill);
        var parts = (DamagePoe2)Call(s, "MinionParts", m, 100.0, 4.0);
        Assert.Equal((physical, cold, chaos, 100.0), (parts.Physical, parts.Cold, parts.Chaos, parts.Total));
    }

    // armour_break_damage_%_dealt_as_armour_break 5: of its everyday attack alone.
    [Theory]
    [InlineData("CompanionBearMaul", true)]
    [InlineData("CompanionBearSlam", false)]
    public void The_bears_maul_breaks_armour(string skill, bool breaks)
    {
        if (!Ready) return;
        var s = World(Bear, Foe(203) with { LevelStats = new(60, 1000, 0, 0, 0, 0, 5000) });
        Call(s, "MoveHits", Minions(s)[0], skill, new[] { 0 }, (10_000, 10_000), 4.0, false, false);
        int lost = Lost(s, 0), broken = ((Dictionary<int, int>)Of(s, "_armourBroken")).GetValueOrDefault(0);
        Assert.True(lost > 0);
        if (breaks) Assert.InRange(broken, lost * 0.05 * 3 - 3, lost * 0.05 * 3 + 3);     // three times on a Normal monster
        else Assert.Equal(0, broken);
    }

    // By itself it uses each of them, and none before its time.
    [Theory]
    [InlineData(Wolf, new[] { "WolfPackleaderDashAttack", "WolfPackleaderLungeBite", "EGPackleaderPrimalInspiration" })]
    [InlineData(Bear, new[] { "CompanionBearSlam", "CompanionBearWarcry", "CompanionBearLeap" })]    // it leaps after what its slam knocked back
    [InlineData(Hyenas, new[] { "HyenaStandaloneWhoop" })]
    public void It_uses_its_skills_by_itself(string effect, string[] skills)
    {
        if (!Ready) return;
        var s = World(effect, Foe(204));
        var m = Minions(s)[0];
        Put(m, "FreeAt", 0.0);
        Put(m, "NextDecision", 0.0);
        var ready = (Dictionary<uint, double>)Of(m, "MovesReady");
        var seen = new Dictionary<uint, double>();
        for (double t = 4; t < 14; t += 1 / 30.0)
        {
            Run(s, t, t + 1 / 30.0);
            foreach (var (id, at) in ready)
                if (seen.GetValueOrDefault(id) != at) { Assert.True(t + 0.05 >= seen.GetValueOrDefault(id)); seen[id] = at; }
        }
        Assert.Equal(skills.Order(), Kit(m).CompanionMoves.Where(o => seen.ContainsKey(o.SkillId)).Select(o => o.Skill.Id).Order());
    }

    // Manifest Weapon (the node Living Weapon): "the Manifested Weapon gains an additional Attack depending on its weapon type". Each has only
    // its own, with GrantedEffectStatSetsPerLevel's BaseMultiplier, hits what its shape covers and uses it by itself.
    [Theory]
    [InlineData(10, "GAAnimateWeaponMaceSlam", null, 1.8)]
    [InlineData(17, "DTTAnimateWeaponSpearDashStab", "DTTAnimateWeaponSpearDashStabImpact", 1.8)]
    [InlineData(16, "GAAnimateWeaponQuarterstaffSweep", null, 0.9)]
    [InlineData(26, "GAManifestWeaponTalismanRake", null, 1.6)]
    [InlineData(1, "GAManifestWeaponDaggerCorruptionStab", null, 1.2)]
    [InlineData(5, null, null, 1)]       // the client has the slam in the two-hand mace's stance only
    [InlineData(4, null, null, 1)]       // an axe has none in the data; a sword's sets clones, below
    public void A_manifested_weapon_has_the_attack_of_its_type(int wieldable, string? skill, string? part, double times)
    {
        if (!Ready) return;
        bool dash = part is not null;
        InstanceSessionPoe2 Fresh() => World(Poe2SkillKinds.ManifestWeapon, wieldable, Foe(dash ? 230 : 206), Foe(200, 300));
        var s = Fresh();
        var own = Kit(Assert.Single(Minions(s))).CompanionMoves.Select(o => o.Skill.Id).ToList();
        Assert.Equal(skill is null ? [] : [skill], own);
        if (skill is null) return;
        var m = Use(s, skill);
        var (min, max) = Plain(m);
        times *= 1 + (int)Call(s, "PerAttribute", m, "minion_1%_damage_+%_per_X_player_strength", (Func<Poe2CharacterStats.Sheet, int>)(x => x.Strength)) / 100.0;      // "1% increased damage per Strength" of the skill
        Assert.InRange(Lost(s, 0), (int)(min * times) - 1, (int)Math.Ceiling(max * times) + 1);
        Assert.Equal(0, Lost(s, 1));
        Assert.Equal(wieldable == 1 ? Lost(s, 0) * 1.5 : 0, s.MonsterCorruptedBlood(0), 1.0);

        var free = Fresh();
        var by = Minions(free)[0];
        Put(by, "FreeAt", 0.0);
        Put(by, "NextDecision", 0.0);
        Run(free, 4, 14);
        Assert.NotEmpty((Dictionary<uint, double>)Of(by, "MovesReady"));
    }

    // A manifested sword's additional attack: three clones round the target a second later, each swinging through it 1.3 s after that with
    // 20 % more damage (EDAManifestWeaponSwordSwing1H and 2H), while the sword itself goes on with its attack.
    [Theory]
    [InlineData(3, "GTManifestWeaponSwordEchoSwipe1H")]
    [InlineData(8, "GTManifestWeaponSwordEchoSwipe2H")]
    public void A_manifested_swords_three_clones_swing_at_its_target(int wieldable, string skill)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Fresh() => World(Poe2SkillKinds.ManifestWeapon, wieldable, Foe(206), Foe(206, 290));
        var s = Fresh();
        Assert.Equal([skill], Kit(Assert.Single(Minions(s))).CompanionMoves.Select(o => o.Skill.Id));
        var m = Use(s, skill, 4, 6.28);
        Assert.Equal(0, Lost(s, 0));                    // 1 s until the clones, 1.3 s until they swing
        Run(s, 6.28, 7);
        var (min, max) = Plain(m);
        double times = 3 * 1.2 * (1 + (int)Call(s, "PerAttribute", m, "minion_1%_damage_+%_per_X_player_strength", (Func<Poe2CharacterStats.Sheet, int>)(x => x.Strength)) / 100.0);
        Assert.InRange(Lost(s, 0), (int)(min * times) - 3, (int)Math.Ceiling(max * times) + 3);
        Assert.Equal(0, Lost(s, 1));                    // 90 cells away: past every rectangle of 54 from the ring

        var free = Fresh();
        var by = Minions(free)[0];
        Put(by, "FreeAt", 0.0);
        Put(by, "NextDecision", 0.0);
        Run(free, 4, 5);
        Assert.InRange(((Dictionary<uint, double>)Of(by, "MovesReady")).Values.Single(), 10, 11);      // every 6 s
        Assert.True((double)Of(by, "FreeAt") > 4);      // and its own attack beside it
    }

    // The clones' apply_ruptured_bleeding_as_%_of_physical_damage_dealt (140): a bleeding pays that much of the hit out at once.
    // Beside it the bleeding itself has dealt up to 100 a second for the four seconds.
    [Fact]
    public void A_manifested_swords_clones_rupture_a_bleeding()
    {
        if (!Ready) return;
        int Of(bool bleeds)
        {
            var s = World(Poe2SkillKinds.ManifestWeapon, 3, Foe(206));
            if (bleeds) Assert.NotNull(((IEnumerable<byte[]>)Call(s, "SpellAddDot", 0, "bleeding", 100.0, 1000.0, 4.0, "bleeding", null, null, false, false)).ToList());
            Use(s, "GTManifestWeaponSwordEchoSwipe1H", 4, 8);
            return Lost(s, 0);
        }
        int plain = Of(false);
        Assert.InRange(Of(true), plain * 2.4 + 350, plain * 2.4 + 400);
    }

    // "Leeches Life with its slam": half the damage of the largest hit, within 25 units.
    [Theory]
    [InlineData(0)]
    [InlineData(6000)]      // the monster resists 60 % of it
    public void The_bears_slam_hits_an_area_and_leeches(int resistance)
    {
        if (!Ready) return;
        var s = World(Bear, [.. new[] { Foe(203), Foe(203, 215), Foe(203, 240) }.Select(f => f with { LevelStats = new(60, 1000, 0, 0, 0, 0, 0, resistance, resistance) })]);
        var bear = Minions(s)[0];
        Put(bear, "Life", 1);
        var (min, max) = Plain(bear);
        Use(s, "CompanionBearSlam");
        Assert.InRange(Lost(s, 0), min, max);
        Assert.InRange(Lost(s, 1), min, max);
        Assert.Equal(0, Lost(s, 2));
        double leeched = Poe2CombatRules.LeechDamage(Math.Max(Lost(s, 0), Lost(s, 1))) * Poe2CombatRules.LeechFactor(resistance) / 2;
        Assert.InRange((int)Of(bear, "Life"), 1 + leeched - 2, 1 + leeched + 2);
        Assert.True(leeched > 10);
    }

    // "periodically roars to Intimidate enemies": 8 seconds within 60 units.
    [Fact]
    public void The_bears_roar_intimidates()
    {
        if (!Ready) return;
        var s = World(Bear, Foe(203), Foe(203, 280));
        Use(s, "CompanionBearWarcry", until: 6);
        Assert.True(s.MonsterIntimidated(0, 6));
        Assert.True(s.MonsterIntimidated(0, 11.9));
        Assert.False(s.MonsterIntimidated(0, 13.5));
        Assert.False(s.MonsterIntimidated(1, 6));
        Assert.Equal(0, Lost(s, 0));
    }

    [Theory]
    [InlineData(Pack, "WolfLeapAttackMinion", false)]
    [InlineData(Bear, "CompanionBearLeap", true)]       // "leaps at enemies to Maim them"
    public void A_leap_lands_at_its_target_and_hits_there(string effect, string skill, bool maims)
    {
        if (!Ready) return;
        // The bear's sector begins 9 cells ahead of where it lands and reaches 51 more.
        var s = World(effect, Foe(225), Foe(300));
        var m = Use(s, skill);
        Assert.InRange(((ValueTuple<int, int>)Call(s, "MinionCell", m, 7.0)).Item1, 215, 235);
        Assert.True(Lost(s, 0) >= Plain(m).Min);
        Assert.Equal(0, Lost(s, 1));
        Assert.Equal(maims ? 0.7 : 1, s.MonsterMaimed(0, 7), 6);
    }

    // "Hyenas whoop when they first appear, Hindering nearby enemies": 15 % for 4 seconds, within 40 units.
    [Fact]
    public void Hyenas_whoop_when_they_appear()
    {
        if (!Ready) return;
        var s = Fight(Hyenas, 20, [Foe(215), Foe(300)], CharacterClass.Witch, [], []);
        (s.BonusSpirit, s.HitTypes) = (2000, HitTypes.Value);
        double? from = null;
        for (double t = 0.1; t < 6 && from is null; t += 1 / 30.0)
        {
            Run(s, t, t + 1 / 30.0);
            if (s.MonsterHindered(0, t) < 1) from = t;
        }
        Assert.NotNull(from);
        Assert.Equal(0.85, s.MonsterHindered(0, from.Value), 6);
        Assert.Equal(1, s.MonsterHindered(1, from.Value));
    }

    // "granting you 20% Damage as Extra Physical Damage", for 8 seconds, to the player and the allies in its reach.
    [Fact]
    public void The_wolfs_howl_inspires_the_player_and_allies()
    {
        if (!Ready) return;
        double Hit(bool howl)
        {
            var s = World(Wolf, Foe(203));
            if (howl) Use(s, "EGPackleaderPrimalInspiration", until: 6);
            Assert.Equal(howl ? 20 : 0, ((IReadOnlyDictionary<string, int>)Call(s, "PlayerStatBag")).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_physical"));
            int before = Lost(s, 0);
            Call(s, "MoveHits", Minions(s)[0], "WolfPackleaderDashAttack", new[] { 0 }, (100_000, 100_000), 6.0, false, false);
            double hit = Lost(s, 0) - before;
            if (howl)
            {
                Run(s, 6, 15);
                Assert.Equal(0, ((IReadOnlyDictionary<string, int>)Call(s, "PlayerStatBag")).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_physical"));
            }
            return hit;
        }
        Assert.Equal(1.2, Hit(true) / Hit(false), 3);
    }

    // "Werewolves explode dealing Cold Damage on death", 15 units.
    [Theory]
    [InlineData(Werewolves, true)]
    [InlineData(Pack, false)]
    public void Werewolves_explode_when_they_die(string effect, bool explodes)
    {
        if (!Ready) return;
        var s = World(effect, Foe(203), Foe(260));
        var m = Minions(s)[0];
        var at = (ValueTuple<int, int>)Call(s, "MinionCell", m, 4.0);
        object Walk(object state) => state.GetType().GetField("Walk", Any)?.GetValue(state) ?? state.GetType().GetProperty("Walk", Any)!.GetValue(state)!;
        ((MonsterWalk)Walk(((IList)Of(s, "_monsterStates"))[0]!)).Place((at.Item1 + 3, at.Item2), 4);
        Put(m, "Life", 0);
        Run(s, 4, 4.5);
        if (!explodes) { Assert.Equal(0, Lost(s, 0)); return; }
        var burst = Kit(m).OnDeath.Single();
        Assert.InRange(Lost(s, 0), burst.Damage.Min, burst.Damage.Max);
        Assert.Equal(0, Lost(s, 1));
    }

    // "The raven grants you a Frenzy Charge for each enemy it Culls."
    [Theory]
    [InlineData(Raven, 0.05, 1)]
    [InlineData(Raven, 0.9, 0)]
    [InlineData(Wolf, 0.05, 0)]
    public void The_raven_culls_and_gives_frenzy_charges(string effect, double life, int charges)
    {
        if (!Ready) return;
        var s = World(effect, Foe(203));
        ((int[])Of(s, "_monsterLife"))[0] = (int)(Big * life);
        Call(s, "MoveHits", Minions(s)[0], Kit(Minions(s)[0]).Rows![0].Id, new[] { 0 }, (10, 10), 4.0, false, false);
        Assert.Equal(charges, s.Charges(ChargeTypePoe2.Frenzy, 4));
        Assert.Equal(charges > 0, s.MonsterLife(0) == 0);
    }

    static void Order(InstanceSessionPoe2 s, double at, double until)
    {
        var cell = s.MonsterCell(0, at);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.FurtherSkillId(0), s.MonsterId(0), cell.X, cell.Y), at);
        s.Handle(Release, at + 0.05);
        for (double t = at + 0.05; t < until; t += 1 / 30.0) { Hold(s); Run(s, t, Math.Min(until, t + 1 / 30.0)); }
    }

    // Mirror Breaker: 10 times its hit within 25 units, 70 % of it chaos. The monsters have no resistance.
    [Fact]
    public void The_ravens_command_dives_at_the_aim()
    {
        if (!Ready) return;
        var s = World(Raven, Foe(230), Foe(230, 215), Foe(230, 260));
        Order(s, 4, 8);
        var m = Minions(s)[0];
        var (min, max) = Plain(m);
        Assert.InRange(Lost(s, 0), min * 10 - 5, max * 10 + 5);
        Assert.InRange(Lost(s, 1), min * 10 - 5, max * 10 + 5);
        Assert.Equal(0, Lost(s, 2));
        Assert.Equal((230, 200), Call(s, "MinionCell", m, 8.0));
    }

    // Eternal Hunt: seven spirits in 8 seconds, each 10 times its hit once, and Maim.
    [Fact]
    public void The_wolfs_command_sends_spirits_at_enemies()
    {
        if (!Ready) return;
        var s = World(Wolf, Foe(205));
        Order(s, 4, 20);
        var (min, max) = Plain(Minions(s)[0]);
        Assert.InRange(Lost(s, 0), min * 10 * 4, max * 10 * 7 + 70);
        Assert.Equal(0.7, s.MonsterMaimed(0, 15), 6);
        double cooldown = Kit(Minions(s)[0]).Command!.CooldownSeconds;
        Assert.Equal(15, cooldown);
        Assert.InRange((double)Of(Minions(s)[0], "CommandAt"), 4 + cooldown, 6 + cooldown);
    }
}
