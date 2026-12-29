using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What the stats of low-level uniques do at a hit, dealt or taken, at a flask's or charm's use and over time.</summary>
[Collection(SharedState.Name)]
public class ItemStatUniqueHitsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    internal static Bench.Scene Scene(string name, params (string, int)[] more)
    {
        var s = Bench.Scenes[name];
        var d = new Dictionary<string, int>(s.Stats ?? new Dictionary<string, int>());
        foreach (var (id, v) in more) d[id] = v;
        return s with { Stats = d };
    }

    // The item with the mods of uniques that have these stats alone, with these values.
    internal static Accounts.SavedItem Worn(Poe2Items.ItemType type, params (string Stat, int Value)[] local)
    {
        if (local.Length == 0) return ItemWorldPoe2.Item(type);
        // A unique that this client has no name for (Splinter of Lorrata) gets one, so that its mods can be worn here.
        var uniques = Poe2Uniques.Current = new Poe2Uniques(ItemWorldPoe2.Uniques.All.Select((u, k) => u.Word is null ? u with { Word = (uint)(k + 1) } : u));
        // A mod of that stat alone, or else one that has others beside it (at 0).
        bool alone = uniques.All.Any(u => u.Word is not null && u.Mods.Any(m => m.Stats is [{ } only] && only.Id == local[0].Stat));
        bool Is(Poe2Uniques.UniqueMod m, string stat) => alone ? m.Stats is [{ } only] && only.Id == stat : m.Stats.Any(x => x.Id == stat);
        bool Has(Poe2Uniques.Unique u, string stat) => u.Word is not null && u.Mods.Any(m => Is(m, stat));
        // What only a base has as its implicit: that base with it.
        if (!uniques.All.Any(u => Has(u, local[0].Stat)))
        {
            var (of, own) = (from t in ItemWorldPoe2.Types.Values where t.ClassName?.EndsWith("Mace") == true from m in t.Implicits ?? [] where m.Stats is [{ } only] && only.Id == local[0].Stat select (t, m)).First();
            return ItemWorldPoe2.Item(of, implicits: [new Accounts.SavedMod(own.Hash, [local[0].Value])]);
        }
        // The unique that has the most of them; a mod of another unique does not count on it, one of the general table does.
        var unique = uniques.All.Where(u => Has(u, local[0].Stat)).MaxBy(u => local.Count(l => u.Mods.Any(m => m.Stats.Any(x => x.Id == l.Stat))))!;
        var mods = new List<Accounts.SavedMod>();
        foreach (var (stat, value) in local)
        {
            if ((unique.Mods.FirstOrDefault(m => Is(m, stat)) ?? unique.Mods.FirstOrDefault(m => m.Stats.Any(x => x.Id == stat))) is not { } mod) { mods.Add(ItemWorldPoe2.With((stat, value))); continue; }
            // Two stats of one mod: one mod with both.
            int k = mods.FindIndex(m => m.Hash == mod.Hash);
            if (k < 0) { k = mods.Count; mods.Add(new(mod.Hash, [.. mod.Stats.Select(_ => 0)])); }
            mods[k] = mods[k] with { Values = [.. mods[k].Values.Select((v, n) => mod.Stats[n].Id == stat ? value : v)] };
        }
        return ItemWorldPoe2.Item(type, mods, unique: true, word: unique.Word);
    }

    static Accounts.SavedItem Amulet(string stat, int value)
    {
        var type = ItemWorldPoe2.Plain("Amulet");
        return ItemWorldPoe2.Item(type, [ItemWorldPoe2.With((stat, value))]) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    // A mace with these mods of its own strikes the first monster once; every chance is rolled `chance`.
    internal static (InstanceSessionPoe2 S, double At, int Damage) Swing((string, int)[] local, (string, int)[]? player = null, double chance = 0.5, Action<InstanceSessionPoe2>? before = null)
    {
        var type = ItemWorldPoe2.Plain("One Hand Mace");
        var s = Hits.World([Worn(type, local) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }], Hits.Level, chance: chance);
        foreach (var (id, v) in player ?? []) s.BonusPlayerStats[id] = v;
        s.StunBar = true;
        before?.Invoke(s);
        var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
        Assert.True(damage > 0);
        return (s, 1 + seconds, damage);
    }

    // The monster stands nearer than the bodies allow, out of which no push leads (Poe2Bodies.WalkUntilBlocked).
    static void Apart(InstanceSessionPoe2 s) => s.MonsterBodiesEnabled = false;

    static (InstanceSessionPoe2 S, double At) Spell((string, int)[] player, double roll, string gem = "SparkPlayer", bool critical = false)
    {
        var use = Bench.Strike(Scene(critical ? "always critical, bare" : "plain") with { Roll = roll }, Stats(player), gem, after: 0.05);
        Assert.True(use.Hit > 0);
        return (use.Session, use.At);
    }

    [Fact]
    public void Hits_intimidate_by_the_chance_for_four_seconds()
    {
        if (Off) return;
        const string Stat = "chance_to_intimidate_on_hit_%";
        bool On(double roll, params (string, int)[] stats) => Swing([], stats, roll) is var (s, t, _) && s.MonsterIntimidated(0, t);
        Assert.False(On(0));
        Assert.True(On(0.245, (Stat, 25)));
        Assert.False(On(0.255, (Stat, 25)));
        var (s, t) = Spell([(Stat, 100)], 0.5);
        Assert.True(s.MonsterIntimidated(0, t) && !s.MonsterIntimidated(0, t + 4.1));
    }

    [Fact]
    public void The_weapon_maims_on_a_critical_hit_alone()
    {
        if (Off) return;
        bool Maims(int critical, params (string, int)[] local) => Swing(local, [("critical_strike_chance_+%", critical)]) is var (s, t, _) && s.MonsterMaimed(0, t) < 1;
        Assert.True(Maims(1_000_000, ("local_always_maim_on_crit", 1)));
        Assert.False(Maims(-100, ("local_always_maim_on_crit", 1)));
        Assert.False(Maims(1_000_000));
    }

    // It stands nearer to the player than bodies do in play, and none steps from inside another (Poe2Bodies).
    static void NoBodies(InstanceSessionPoe2 s) => s.MonsterBodiesEnabled = false;

    // The farthest the monster is from the player in the second after the hit: it walks back once the push is over.
    static int Farthest(InstanceSessionPoe2 s, double t)
    {
        int most = s.MonsterCell(0, t).X;
        for (double end = t + 1; t < end;) most = Math.Max(most, s.MonsterCell(0, t = Bench.Play(s, t, t + 1 / 30.0)).X);
        return most;
    }

    [Fact]
    public void The_weapon_knocks_back()
    {
        if (Off) return;
        int At(params (string, int)[] local) => Swing(local, before: NoBodies) is var (s, t, _) ? Farthest(s, t) : 0;
        Assert.Equal(205, At());
        Assert.True(At(("local_knockback", 1)) > 206);
    }

    [Fact]
    public void Hits_knock_bleeding_monsters_back_by_the_chance()
    {
        if (Off) return;
        int At(bool bleeding, double roll) => Swing([], [("knockback_chance_%_against_bleeding_enemies_with_hits", 50)], roll,
            s => { NoBodies(s); s.ChargeRandom = new ItemWorldPoe2.Always(roll); if (bleeding) s.BleedMonster(0, 1, 20, 0.9); }) is var (s, t, _) ? Farthest(s, t) : 0;
        Assert.True(At(true, 0.49) > 206);
        Assert.Equal(205, At(true, 0.51));
        Assert.Equal(205, At(false, 0.49));
    }

    [Fact]
    public void Hits_daze_monsters_on_full_life_alone()
    {
        if (Off) return;
        const string Stat = "daze_on_hit_vs_enemies_at_full_life";
        Assert.True(Swing([], [(Stat, 1)]) is var (a, t, _) && a.MonsterDazed(0, t));
        Assert.False(Swing([]) is var (b, u, _) && b.MonsterDazed(0, u));
        Assert.False(Swing([], [(Stat, 1)], before: s => s.SetMonsterLife(0, s.MonsterLife(0) - 1)) is var (c, v, _) && c.MonsterDazed(0, v));
    }

    [Fact]
    public void Spells_wither_by_the_chance_for_four_seconds_and_attacks_do_not()
    {
        if (Off) return;
        const string Stat = "spells_have_x%_chance_inflict_withered_on_hit";
        int On(double roll, params (string, int)[] stats) => Spell(stats, roll) is var (s, t) ? s.MonsterWithered(0, t) : 0;
        Assert.Equal((0, 1, 0), (On(0), On(0.245, (Stat, 25)), On(0.255, (Stat, 25))));
        var (s, t) = Spell([(Stat, 100)], 0.5);
        Assert.Equal((1, 0), (s.MonsterWithered(0, t), s.MonsterWithered(0, t + 4.1)));
        Assert.Equal(0, Swing([], [(Stat, 100)]) is var (a, u, _) ? a.MonsterWithered(0, u) : -1);
    }

    [Fact]
    public void Critical_spell_hits_leave_the_stacks_of_critical_weakness()
    {
        if (Off) return;
        const string Stat = "apply_X_stacks_of_critical_weakness_on_critical_hit_with_spells";
        double On(bool critical, params (string, int)[] stats) => Spell(stats, 0.5, critical: critical) is var (s, t) ? s.MonsterCriticalWeakness(0, t) : 0;
        Assert.Equal((3, 0, 0), (On(true, (Stat, 3)), On(false, (Stat, 3), ("critical_strike_chance_+%", -100)), On(true)));
    }

    [Fact]
    public void A_critical_killing_blow_gives_the_mana()
    {
        if (Off) return;
        int Gained(int critical, int life, int value)
        {
            var r = Swing([], [("critical_strike_chance_+%", critical), ("recover_X_mana_on_killing_blows_which_are_critical_hits", value), ("mana_regeneration_rate_+%", -100)],
                before: s => { s.SetPools(mana: 50); s.SetMonsterLife(0, life); });
            return r.S.PlayerMana - 50;
        }
        Assert.Equal((25, 0, 0), (Gained(1_000_000, 1, 25) - Gained(1_000_000, 1, 0), Gained(-100, 1, 25) - Gained(-100, 1, 0), Gained(1_000_000, 100_000, 25) - Gained(1_000_000, 100_000, 0)));
    }

    [Fact]
    public void The_weapon_culls_frozen_monsters_alone()
    {
        if (Off) return;
        // Cull range of a normal monster is 30 %.
        int Left(bool frozen, params (string, int)[] local) => Swing(local, before: s =>
        {
            s.SetMonsterLife(0, 25_000);
            if (frozen) SkillsEastWorldPoe2.Freeze(s, 0, 20);
        }).S.MonsterLife(0);
        Assert.Equal(0, Left(true, ("local_cull_frozen_enemies_on_hit", 1)));
        Assert.True(Left(false, ("local_cull_frozen_enemies_on_hit", 1)) > 0);
        Assert.True(Left(true) > 0);
    }

    static readonly (string, int)[] Large = [("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)];

    [Fact]
    public void Frozen_and_ailing_monsters_take_the_increase()
    {
        if (Off) return;
        double Hit(Action<InstanceSessionPoe2>? before, params (string, int)[] stats) => Swing([], [.. Large, .. stats], before: before).Damage;
        Action<InstanceSessionPoe2> frozen = s => SkillsEastWorldPoe2.Freeze(s, 0, 20);
        double plain = Hit(null), cold = Hit(frozen);
        Assert.Equal(cold * 1.5, Hit(frozen, ("frozen_monsters_take_increased_damage", 50)), 1.01);
        Assert.Equal(plain, Hit(null, ("frozen_monsters_take_increased_damage", 50)), 0.01);
        // Frozen and ignited: two types of elemental ailment; bleeding is none.
        Action<InstanceSessionPoe2> two = s =>
        {
            WornStats.Call(s, "ApplyBuff", s.MonsterId(0), "frozen", 20.0, 0.9, 0u);
            WornStats.Call(s, "ApplyBuff", s.MonsterId(0), "ignited", 20.0, 0.9, 0u);
        };
        const string Each = "elemental_ailment_types_apply_damage_taken_+%";
        Assert.Equal(Hit(two) * 1.4, Hit(two, (Each, 20)), 1.01);
        Assert.Equal(plain, Hit(null, (Each, 20)), 0.01);
        Action<InstanceSessionPoe2> bleeds = s => s.BleedMonster(0, 1, 20, 0.9);
        Assert.Equal(Hit(bleeds), Hit(bleeds, (Each, 20)), 0.01);
    }

    [Fact]
    public void A_chilled_monster_takes_more_by_its_chill()
    {
        if (Off) return;
        const string Stat = "enemies_chilled_by_hits_take_damage_increased_by_chill_effect";
        (double Hit, double Chill) Of(params (string, int)[] stats)
        {
            double chill = 0;
            var scene = Scene("chilled an enemy", Large) with { Weapon = Bench.BaseOf(5) };
            var before = scene.Before!;
            var use = Bench.Strike(scene with { Before = (s, t) => { t = before(s, t); chill = s.MonsterChillSlow(0, t); return t; } }, Stats(stats), null);
            return (use.Hit, chill);
        }
        var (plain, chill) = Of();
        Assert.InRange(chill, 0.05, 0.5);
        Assert.Equal(plain * (1 + chill), Of((Stat, 1)).Hit, 1.01);
    }

    // ---- Ailments and build-up ----

    [Fact]
    public void The_weapon_bleeds()
    {
        if (Off) return;
        double Dot(double roll, params (string, int)[] local) => Swing(local, chance: roll).S.MonsterSpellDot(0);
        Assert.Equal(0, Dot(0));
        Assert.Equal(Swing([]).Damage * 0.3, Dot(0.9999, ("local_bleed_on_hit", 1)), 3);
    }

    [Fact]
    public void All_damage_poisons_and_fire_bleeds()
    {
        if (Off) return;
        // 1000 fire beside the mace's own physical damage.
        double Dot(string chance, params (string, int)[] stats) =>
            Swing([], [("attack_minimum_added_fire_damage", 1000), ("attack_maximum_added_fire_damage", 1000), ("never_ignite", 1), (chance, 100), .. stats]).S.MonsterSpellDot(0);
        int physical = Swing([]).Damage;
        const string Poison = "base_chance_to_poison_on_hit_%", Bleed = "base_chance_to_inflict_bleeding_%";
        double perPoint = Dot(Poison) / physical;
        Assert.Equal(perPoint * (physical + Math.Round(1000 * PlainAttackPoe2.Grown)), Dot(Poison, ("all_damage_can_poison", 1)), 0.5);
        Assert.Equal(physical * 0.3, Dot(Bleed), 0.01);
        Assert.Equal((physical + Math.Round(1000 * PlainAttackPoe2.Grown)) * 0.3, Dot(Bleed, ("fire_damage_can_inflict_bleeding", 1)), 0.5);
    }

    [Fact]
    public void Aggravated_bleeding_counts_as_moving()
    {
        if (Off) return;
        // What a standing monster loses in five seconds after the blow.
        double Lost(double roll, params (string, int)[] stats)
        {
            var (s, t, _) = Swing([], [.. Large, ("base_chance_to_inflict_bleeding_%", 100), .. stats], roll);
            int before = s.MonsterLife(0);
            Bench.Play(s, t, t + 4);
            return before - s.MonsterLife(0);
        }
        double still = Lost(0.5);
        Assert.True(still > 1000);
        Assert.Equal(2 * still, Lost(0.5, ("aggravate_inflicted_bleeding", 1)), 3.0);
        Assert.Equal(2 * still, Lost(0.29, ("base_aggravate_bleeding_when_inflicted_chance_%", 30)), 3.0);
        Assert.Equal(still, Lost(0.31, ("base_aggravate_bleeding_when_inflicted_chance_%", 30)), 3.0);
    }

    [Fact]
    public void All_damage_of_the_weapon_freezes_electrocutes_and_pins()
    {
        if (Off) return;
        (string, int)[] cold = [("attack_minimum_added_cold_damage", 10), ("attack_maximum_added_cold_damage", 10)];
        (string, int)[] fire = [("attack_minimum_added_fire_damage", 90), ("attack_maximum_added_fire_damage", 90)];
        double physical = Swing([]).Damage;
        double Freeze(params (string, int)[] local) => Swing(local, [.. cold, .. fire]).S.MonsterBars(0).Freeze;
        Assert.Equal((physical + Math.Round(90 * PlainAttackPoe2.Grown) + Math.Round(10 * PlainAttackPoe2.Grown)) / Math.Round(10 * PlainAttackPoe2.Grown), Freeze(("local_all_damage_can_freeze", 1)) / Freeze(), 0.01);
        double Electrocute(params (string, int)[] local) => Swing(local, [.. fire]).S.MonsterBars(0).Electrocute;
        Assert.Equal(0, Electrocute());
        Assert.Equal(Freeze(("local_all_damage_can_freeze", 1)) > 0, Electrocute(("local_all_damage_can_electrocute", 1)) > 0);
        double Pin((string, int)[] player, params (string, int)[] local) => Swing(local, player).S.MonsterPinShare(0);
        Assert.Equal(0, Pin(fire));
        Assert.Equal((physical + Math.Round(90 * PlainAttackPoe2.Grown)) / physical, Pin(fire, ("local_all_damage_can_pin", 1)) / Pin([], ("local_all_damage_can_pin", 1)), 0.01);
    }

    [Fact]
    public void Physical_damage_shocks_and_the_chance_to_ignite_doubles()
    {
        if (Off) return;
        bool Shocks(double roll, params (string, int)[] stats) => Swing([], [("shock_chance_+%", 1_000_000), .. stats], roll) is var (s, t, _) && s.MonsterShockFactor(0, t) > 1;
        Assert.False(Shocks(0));
        Assert.True(Shocks(0.5, ("physical_damage_can_shock", 1)));
        double Flammable(params (string, int)[] stats) => Bench.Strike(Scene("plain"), Stats(stats), "FireballPlayer", after: 0.05) is var use ? use.Session.MonsterFlammability(0, use.At) : 0;
        Assert.Equal(2 * Flammable(), Flammable(("chance_to_ignite_is_doubled", 1)), 1e-6);
    }

    [Fact]
    public void The_weapon_doubles_the_stun_buildup()
    {
        if (Off) return;
        double Stun(params (string, int)[] local) => Swing(local, [("hit_damage_stun_multiplier_+%", 50)]).S.MonsterStunShare(0);
        Assert.True(Stun() > 0);
        Assert.Equal(2 * Stun(), Stun(("local_double_hit_damage_stun_build_up", 1)), 1e-6);
    }

    // ---- What the player takes ----

    static Poe2HitTypes AsAttack(Bench.Foe foe, int critical = 0) => new([.. Enumerable.Repeat((1_000_000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>
    {
        ["Metadata/Monsters/Test/Brute"] = new(new Poe2HitTypes.Hit("blow", new Dictionary<Poe2DamageType, int> { [foe.Type] = 100 }, new Dictionary<string, int>()) { Attack = true }, null, Critical: critical),
    });

    // The first blow of the monster beside the player: what it took, and what the monster lost.
    static (InstanceSessionPoe2 S, double At, int Taken, int Back) Struck(Bench.Foe foe, double roll = 0.5, params (string, int)[] stats)
    {
        var (s, t) = Bench.Enter(Scene("plain", ("base_maximum_life", 100_000)) with { Foe = foe, Roll = roll }, Stats(stats));
        s.CombatRandom = s.AilmentRandom = new ItemWorldPoe2.Always(roll);
        s.HitTypes = AsAttack(foe);
        int before = s.PlayerLife;
        for (double end = t + 30; t < end && s.PlayerLife >= before;) t = Bench.Play(s, t, t + 1 / 30.0);
        return (s, t, before - s.PlayerLife, 100_000_000 - s.MonsterLife(1));
    }

    [Fact]
    public void A_hit_makes_the_player_bleed_by_the_chance()
    {
        if (Off) return;
        const string Stat = "receive_bleeding_chance_%_when_hit";
        bool Bleeds(double roll, int value) => Struck(new(1000), roll, (Stat, value)) is var (s, t, _, _) && s.PlayerDots(t).ContainsKey("bleeding");
        Assert.Equal((true, false, false), (Bleeds(0.24, 25), Bleeds(0.26, 25), Bleeds(0.01, 0)));
    }

    [Fact]
    public void Flat_physical_damage_of_attacks_and_the_reflected_share()
    {
        if (Off) return;
        int plain = Struck(new(1000)).Taken;
        Assert.Equal(plain - 15, Struck(new(1000), 0.5, ("physical_attack_damage_taken_+", -15)).Taken);
        Assert.Equal(plain, Struck(new(1000), 0.5, ("physical_ranged_attack_damage_taken_+", -15)).Taken);    // the blow is melee
        int fire = Struck(new(1000, Poe2DamageType.Fire)).Taken;
        Assert.Equal(fire, Struck(new(1000, Poe2DamageType.Fire), 0.5, ("physical_attack_damage_taken_+", -15)).Taken);
        const string Reflect = "melee_physical_damage_taken_%_to_deal_to_attacker";
        Assert.Equal((0, plain / 2.0), (Struck(new(1000)).Back, Struck(new(1000), 0.5, (Reflect, 50)).Back));
        Assert.Equal(0, Struck(new(1000, Poe2DamageType.Fire), 0.5, (Reflect, 50)).Back);
    }

    [Fact]
    public void Evasion_does_nothing_when_the_player_cannot_evade()
    {
        if (Off) return;
        InstanceSessionPoe2.DefenceOutcome Of(params (string, int)[] stats)
        {
            var s = Hits.World([Amulet("base_evasion_rating", 1_000_000)], Hits.Level);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            return (InstanceSessionPoe2.DefenceOutcome)WornStats.Call(s, "AvoidHit", 0, 1.0)!;
        }
        Assert.Equal((InstanceSessionPoe2.DefenceOutcome.Evaded, InstanceSessionPoe2.DefenceOutcome.Hit), (Of(), Of(("base_cannot_evade", 1))));
    }

    [Fact]
    public void Thorns_strike_critically_by_their_chance()
    {
        if (Off) return;
        int Back(double roll, params (string, int)[] stats) => Struck(new(1000), roll, [("thorns_minimum_base_physical_damage", 100), ("thorns_maximum_base_physical_damage", 100), .. stats]).Back;
        const string Stat = "base_thorns_critical_strike_chance";
        Assert.Equal((100, 200, 100, 200), (Back(0.2), Back(0.249, (Stat, 2500)), Back(0.251, (Stat, 2500)), Back(0.49, (Stat, 2500), ("critical_strike_chance_+%", 100))));
        Assert.Equal((230, 100), (Back(0.2, (Stat, 2500), ("base_thorns_critical_strike_multiplier_+", 30)), Back(0.3, (Stat, 2500), ("base_thorns_critical_strike_multiplier_+", 30))));
    }

    [Fact]
    public void Each_elemental_ailment_is_kept_off_for_a_time_after_it()
    {
        if (Off) return;
        foreach (var (scene, ailment, stat) in new[] { ("chilled", PlayerAilmentPoe2.Chill, "chill_prevention_ms_when_chilled"), ("ignited", PlayerAilmentPoe2.Ignite, "ignite_prevention_ms_when_ignited"),
            ("shocked", PlayerAilmentPoe2.Shock, "shock_prevention_ms_when_shocked") })
        {
            var (without, at) = Bench.Enter(Scene(scene, ("base_maximum_life", 20_000), ("base_cannot_be_frozen", 1), ("stun_threshold_+%", 100_000)));
            Assert.False(without.PlayerAilmentImmune(ailment, at));
            var (s, t) = Bench.Enter(Scene(scene, ("base_maximum_life", 20_000), ("base_cannot_be_frozen", 1), ("stun_threshold_+%", 100_000)), Stats((stat, 6000)));
            Assert.True(s.PlayerAilmentImmune(ailment, t), $"{stat} {s.HasBuff(s.PlayerId, "chilled", t)} {s.PlayerFrozen(t)}");
            Assert.True(s.PlayerAilmentImmune(ailment, t + 5.9), stat);
            Assert.False(s.PlayerAilmentImmune(ailment, t + 6.01), stat);
        }
        var (f, now) = Bench.Enter(Scene("plain"), Stats(("freeze_prevention_ms_when_frozen", 6000)));
        WornStats.Call(f, "FreezePlayer", now);
        Assert.Equal((true, false), (f.PlayerAilmentImmune(PlayerAilmentPoe2.Freeze, now + 5.9), f.PlayerAilmentImmune(PlayerAilmentPoe2.Freeze, now + 6.1)));
    }

    [Fact]
    public void Rage_comes_of_a_critical_hit_taken()
    {
        if (Off) return;
        int Rage(bool critical)
        {
            var (s, t) = Bench.Enter(Scene("plain", ("base_maximum_life", 100_000)) with { Foe = new(1000) }, Stats(("gain_x_rage_when_taken_crit", 5)));
            (s.CombatRandom, s.MonsterCriticals, s.HitTypes) = (new ItemWorldPoe2.Always(0.5), true, AsAttack(new(1000), critical ? 10_000 : 0));
            for (double end = t + 30; t < end && s.PlayerLife >= s.Sheet.MaximumLife;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.Equal(critical, s.LastMonsterCritical);
            return s.CurrentRage;
        }
        Assert.Equal((5, 0), (Rage(true), Rage(false)));
    }

    [Fact]
    public void A_raised_shield_doubles_the_stun_threshold()
    {
        if (Off) return;
        var type = ItemWorldPoe2.Plain("TowerShield");
        double Threshold(bool raised, params (string, int)[] local)
        {
            var s = ItemWorldPoe2.World([Worn(type, local) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }]);
            s.Tick(0.5);
            if (raised) SkillsEastWorldPoe2.Raise(s, 206, 200, 1);
            s.Tick(1.1);
            return s.PlayerStunThreshold(1.1);
        }
        const string Stat = "local_shield_double_stun_threshold_while_active_blocking";
        double plain = Threshold(false);
        Assert.Equal((plain, plain, 2 * plain), (Threshold(true), Threshold(false, (Stat, 1)), Threshold(true, (Stat, 1))));
        var (s, t) = Bench.Enter(Scene("plain"));
        var (doubled, u) = Bench.Enter(Scene("plain"), Stats(("stun_threshold_is_doubled", 1)));
        Assert.Equal(2 * s.PlayerStunThreshold(t), doubled.PlayerStunThreshold(u), 1e-6);
    }

    // ---- Use, flasks and time ----

    [Fact]
    public void Each_use_of_a_skill_takes_the_life_but_never_the_last_point()
    {
        if (Off) return;
        int Left(int life, int value)
        {
            var (s, t) = Bench.Enter(Scene("plain"), Stats(("lose_x_life_when_you_use_skill", value)), "FireballPlayer");
            s.SetPools(life: life);
            s.Arrange("mana", t, "off");
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            return s.PlayerLife;
        }
        Assert.Equal((100, 90, 1), (Left(100, 0), Left(100, 10), Left(5, 10)));
    }

    [Fact]
    public void Energy_shield_is_lost_and_does_not_recharge()
    {
        if (Off) return;
        int After(double seconds, int start, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Scene("plain", ("base_maximum_energy_shield", 10_000)), Stats(stats));
            Bench.Play(s, t, t);
            int full = s.Sheet.MaximumEnergyShield;
            s.SetPools(shield: full * start / 100, lostAt: t - 20);
            Bench.Play(s, t, t + seconds);
            return (int)Math.Round(100.0 * s.PlayerEnergyShield / full);
        }
        Assert.Equal((50, 0), (After(10, 100, ("energy_shield_lost_per_minute_%", 300)), After(10, 40, ("energy_shield_lost_per_minute_%", 300))));
        Assert.Equal(100, After(10, 40));
    }

    [Fact]
    public void An_additional_curse_stays_beside_the_first()
    {
        if (Off) return;
        int Curses(int value)
        {
            var (s, t) = Bench.Enter(Scene("plain") with { Also = "DespairPlayer" }, value == 0 ? null : Stats(("number_of_additional_curses_allowed", value)), "EnfeeblePlayer");
            foreach (uint k in new[] { 0u, 1u })
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId((int)k), s.MonsterId(0), 205, 200), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
                t = Bench.Play(s, t + 0.05, t + 2.5);
            }
            return s.MonsterDebuffs(0, t).Count;
        }
        Assert.Equal((1, 2, 1), (Curses(0), Curses(1), Curses(-1)));
    }

    [Fact]
    public void Every_five_rage_recoups_the_share()
    {
        if (Off) return;
        int Back(int rage, int value)
        {
            var (s, t) = Bench.Enter(Scene("plain", ("base_maximum_life", 10_000)), value == 0 ? null : Stats(("x%_damage_taken_recouped_as_life_per_5_rage", value)));
            Bench.Play(s, t, t);
            s.SetPools(life: 2000);
            if (rage > 0) s.GainRageNow(rage, t);
            WornStats.Call(s, "NoteRecoup", 1000, t);
            Bench.Play(s, t, t + 9);
            return s.PlayerLife;
        }
        Assert.InRange(Back(20, 5) - Back(20, 0), 199, 201);
        Assert.InRange(Back(14, 5) - Back(14, 0), 99, 101);
        Assert.Equal(Back(0, 0), Back(0, 5));
    }

    [Fact]
    public void Life_does_not_regenerate_when_it_cannot()
    {
        if (Off) return;
        double In(params (string, int)[] stats) => Bench.Probes["life in a second"](Bench.Plain, Stats(stats));
        Assert.True(In(("light_radius_+%", 1)) > 10);
        Assert.Equal(0, In(("no_life_regeneration", 1)));
    }

    [Fact]
    public void A_mana_flask_brings_arcane_surge_and_guard()
    {
        if (Off) return;
        (InstanceSessionPoe2 S, double At) Drunk(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Scene("plain"), Stats(stats));
            s.SetPools(mana: 1);
            s.Handle(Convert.FromHexString("008C0000000001"), t);
            return (s, t);
        }
        var (surged, at) = Drunk(("gain_arcane_surge_on_mana_flask_use", 1));
        Assert.True(surged.HasBuff(surged.PlayerId, "arcane_surge", at + 7.9));
        Assert.False(surged.HasBuff(surged.PlayerId, "arcane_surge", at + 8.1));
        double recovers = Bench.Probes["mana from a flask"](Bench.Plain with { Stats = Stats(("mana_regeneration_rate_+%", -100)) }, null);
        var (guarded, t) = Drunk(("using_mana_flask_grants_%_recovery_amount_as_guard_for_4s", 100));
        Assert.InRange(guarded.PlayerGuard(t), 1, 100_000);
        Assert.Equal(0, guarded.PlayerGuard(t + 4.1));
        var (half, u) = Drunk(("using_mana_flask_grants_%_recovery_amount_as_guard_for_4s", 50));
        Assert.Equal(guarded.PlayerGuard(t) / 2.0, half.PlayerGuard(u), 0.51);
        Assert.InRange(guarded.PlayerGuard(t), recovers - 2, recovers + 2);
    }

    // A Thawing Charm with the mod that a freeze sets off at 1 s; its effect lasts 3 seconds.
    static InstanceSessionPoe2 Charmed(string stat, int value, Action<InstanceSessionPoe2>? before = null, params string[] flasks)
    {
        static Poe2Items.ItemType Type(string name) => ItemWorldPoe2.Types.Values.First(t => t.Name == name && t.Flask is not null);
        var charm = (value == 0 ? Worn(Type("Thawing Charm")) : Worn(Type("Thawing Charm"), (stat, value))) with { InventoryId = 12, X = 2 };
        var s = ItemWorldPoe2.World([charm, Amulet("base_maximum_energy_shield", 1000), .. flasks.Select(f => ItemWorldPoe2.Item(Type(f)) with { InventoryId = 12, X = (byte)(f.Contains("Mana") ? 1 : 0) })]);
        s.CharmTriggers = true;
        s.Tick(0.5);
        before?.Invoke(s);
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        return s;
    }

    [Fact]
    public void Unique_charms_do_what_they_say_at_their_use()
    {
        if (Off) return;
        Assert.Equal((Charmed("", 0).MaximumRage, 0), (Charmed("charm_grants_up_to_your_maximum_rage_when_used", 1).CurrentRage, Charmed("", 0).CurrentRage));
        int Charges(ChargeTypePoe2 type, string stat, int value) => Charmed(stat, value).Charges(type, 1);
        Assert.Equal((1, 0), (Charges(ChargeTypePoe2.Power, "charm_grants_power_charge_when_used", 1), Charges(ChargeTypePoe2.Power, "", 0)));
        Assert.Equal((1, 0), (Charges(ChargeTypePoe2.Frenzy, "charm_grants_frenzy_charge_when_used", 1), Charges(ChargeTypePoe2.Frenzy, "", 0)));

        var fast = Charmed("charm_gain_onslaught_during_effect", 1);
        IReadOnlyDictionary<string, int> At(InstanceSessionPoe2 s, double t) => (IReadOnlyDictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", t)!;
        int Of(InstanceSessionPoe2 s, string id, double t) { s.Tick(t); return At(s, t).GetValueOrDefault(id); }
        int speed = Of(Charmed("", 0), "skill_speed_+%", 1.1), walk = Of(Charmed("", 0), "base_movement_velocity_+%", 1.1);
        Assert.Equal((speed + 20, walk + 10), (Of(fast, "skill_speed_+%", 1.1), Of(fast, "base_movement_velocity_+%", 1.1)));
        Assert.Equal((speed, walk), (Of(fast, "skill_speed_+%", 4.1), Of(fast, "base_movement_velocity_+%", 4.1)));
    }

    [Fact]
    public void Unique_charms_double_the_armour_start_the_recharge_and_share_the_flasks()
    {
        if (Off) return;
        var armoured = Charmed("charm_defend_with_double_armour_during_effect", 1);
        Assert.Equal(1, ((IReadOnlyDictionary<string, int>)WornStats.Call(armoured, "PassiveStatBag")!).GetValueOrDefault("double_armour_effect"));
        armoured.Tick(4.1);
        Assert.Equal(0, ((IReadOnlyDictionary<string, int>)WornStats.Call(armoured, "PassiveStatBag")!).GetValueOrDefault("double_armour_effect"));

        // The shield was lost just now: it would wait four seconds.
        int Shield(int value)
        {
            var s = Charmed("charm_energy_shield_recharge_starts_when_used", value, w =>
            {
                w.Tick(0.6);
                w.SetPools(shield: 0, lostAt: 0.9);
            });
            Bench.Play(s, 1, 2);
            return s.PlayerEnergyShield;
        }
        Assert.Equal(0, Shield(0));
        Assert.True(Shield(1) > 50);

        // Greater Life Flask 150, Greater Mana Flask 90 (ItemStatFlaskPoe2Tests).
        (int Life, int Mana) Pools(string stat, int value)
        {
            var s = Charmed(stat, value, w => w.SetPools(life: 100, mana: 20), "Greater Life Flask", "Greater Mana Flask");
            return (s.PlayerLife, s.PlayerMana);
        }
        var none = Pools("", 0);
        Assert.Equal((none.Life + 45, none.Mana), Pools("charm_recover_life_equal_to_x%_of_mana_flask_recovery_amount", 50));
        Assert.Equal((none.Life, none.Mana + 30), Pools("charm_recover_mana_equal_to_x%_of_life_flask_recovery_amount", 20));
    }
}
