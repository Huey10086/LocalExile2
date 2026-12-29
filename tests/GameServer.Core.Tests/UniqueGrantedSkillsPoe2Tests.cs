using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The skills that the base or a modifier of a unique weapon or off-hand item grants, each used in a fight through the worn
/// unique with all its lines at their highest.</summary>
[Collection(SharedState.Name)]
public class UniqueGrantedSkillsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;

    static SavedItem Worn(string name, int itemLevel = 90)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var unique = ItemWorldPoe2.Uniques.ByName(name)!;
        var type = ItemWorldPoe2.Types[unique.Base];
        return ItemWorldPoe2.Item(type, unique.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])).ToArray(), unique: true, word: unique.Word,
                implicits: [.. (type.Implicits ?? []).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]))])
            with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static void Play(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 60.0) s.Tick(t); }
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    // ---- Raise Shield, of the shield's base ----

    static readonly string[] Shields = ["Aegis Aurora", "Alkem Eira", "Chernobog's Pillar", "Crest of Ardura", "Dionadair", "Doomgate", "Lycosidae",
        "Mahuxotl's Machination", "Nightfall", "Oaksworn", "Prism Guardian", "Redblade Banner", "Rise of the Phoenix", "Saffell's Frame", "Svalinn",
        "The Surrender", "Window to Paradise", "Wulfsbane"];
    public static TheoryData<string> EveryShield => [.. Shields];

    [Fact]
    public void Every_unique_shield_that_grants_Raise_Shield_is_here()
    {
        if (Off) return;
        Assert.Equal(Shields, ItemWorldPoe2.Uniques.All.Where(u => u.Word is not null && ItemWorldPoe2.Types.TryGetValue(u.Base, out var t)
            && t.Implicits?.Any(m => m.Id == "ShieldImplicitDisplayRaiseShield1") == true).Select(u => u.Name).Order(StringComparer.Ordinal));
    }

    // "Raise your Shield to Block all incoming Blockable hits": a zombie strikes for some seconds. The rolls never block by the chance, so
    // what is blocked is the raised shield's. Doomgate and Svalinn let a share of a blocked hit through, Saffell's Frame cannot block.
    [Theory]
    [MemberData(nameof(EveryShield))]
    public void A_raised_unique_shield_blocks_what_strikes_from_the_front(string name)
    {
        if (Off) return;
        (int Lost, int Hits, int Blocked) Struck(int? aim)
        {
            var s = ItemWorldPoe2.World([Worn(name)], monsters: [East.Attacker(206, 200)]);
            s.Tick(0.4);
            Assert.Contains(s.PlayerSkills, k => k.Id == Poe2StartingSkills.OffHandGrantedSkillId);
            s.BonusPlayerStats["physical_damage_reduction_rating_+%"] = -100_000;     // a blocked hit's share is taken before the armour, which takes more off a small hit
            s.SetPools(life: 1_000_000);
            if (aim is { } x) s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.OffHandGrantedSkillId, x, 0), 0.5);
            int Pools() => s.PlayerLife + s.PlayerEnergyShield + s.PlayerWard;
            int lost = 0, hits = 0, blocked = 0;
            for (double t = 0.51; t < 8; t += 1 / 60.0)
            {
                int life = Pools();
                WornStats.Set(s, "<LastDefence>k__BackingField", InstanceSessionPoe2.DefenceOutcome.None);
                s.Tick(t);
                lost += Math.Max(0, life - Pools());
                if (s.LastDefence == InstanceSessionPoe2.DefenceOutcome.Hit) hits++;
                if (s.LastDefence == InstanceSessionPoe2.DefenceOutcome.Blocked) blocked++;
            }
            return (lost, hits, blocked);
        }
        var (bare, front, back) = (Struck(null), Struck(20), Struck(-20));
        Assert.True(bare is { Lost: > 0, Hits: > 1, Blocked: 0 }, $"{bare}");
        Assert.True(back is { Lost: > 0, Hits: > 1, Blocked: 0 }, $"{back}");
        if (name == "Saffell's Frame")
        {
            Assert.True(front is { Lost: > 0, Hits: > 1, Blocked: 0 }, $"{front}");
            return;
        }
        Assert.True(front is { Hits: 0, Blocked: > 1 }, $"{front}");
        double share = name switch { "Doomgate" => 0.40, "Svalinn" => 0.20, _ => 0 };
        Assert.InRange((double)front.Lost / front.Blocked / ((double)bare.Lost / bare.Hits), share - 0.02, share + 0.02);
    }

    // ---- Shiversting: Arctic Cyclone ----

    const uint OnMainHand = 0x80C00000;
    const string ArcticCyclone = "ArcticCyclonePlayer", BloodStance = "ChannelledBloodiedBladePlayer", SandStance = "ChannelledSandScourPlayer";

    static InstanceSessionPoe2 With(SavedItem item, CharacterClass @class, string[] gems, IReadOnlyList<Poe2Monster> monsters, double roll = 0.5)
    {
        var s = ItemWorldPoe2.World([item], @class, monsters, roll: roll,
            gems: [.. gems.Select((g, k) => new SavedGem(PresetWorldPoe2.Gems.Gems.First(x => x.Effect.Id == g).Hash, 1, k))]);
        s.Arrange("free", 0.01);
        s.GroundEffectsEnabled = true;
        s.BonusPlayerStats["global_always_hit"] = 1;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    static Poe2Gems.LevelSet SetOf(string effect, int itemLevel, int set) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect)
        .At(InstanceSessionPoe2.GrantedGemLevel(itemLevel))!.Combat!.Sets!.First(x => x.Set == set);

    // What each stroke takes from the first monster while the skill is held.
    static List<(double At, int Life)> Strokes(InstanceSessionPoe2 s, double from, double until)
    {
        var hits = new List<(double, int)>();
        s.Handle(PresetWorldPoe2.UseAt(OnMainHand, 6, 0), from);
        for (double t = from + 1 / 60.0; t < until; t += 1 / 60.0)
        {
            int life = s.MonsterLife(0);
            s.Tick(t);
            if (s.MonsterLife(0) < life) hits.Add((t, life - s.MonsterLife(0)));
        }
        return hits;
    }

    // Its share of the sword's damage (half of the physical turned to cold), and the level's share of all of it gained as cold.
    [Theory]
    [Trait("Confirms", ArcticCyclone)]
    [InlineData(1)]
    [InlineData(90)]
    public void Shiverstings_cyclone_strikes_again_and_again_while_it_is_held(int itemLevel)
    {
        if (Off) return;
        var set = SetOf(ArcticCyclone, itemLevel, 0);
        var blade = ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.ByName("Shiversting")!.Base].Weapon!;
        double weapon = (Math.Round(blade.MinimumDamage * 1.9) + Math.Round(blade.MaximumDamage * 1.9)) / 2 + (20 + 40) / 2.0;
        double expected = weapon * (1 + set.Multiplier / 10_000.0) * (1 + set.Stats["active_skill_base_all_damage_%_to_gain_as_cold"] / 100.0);
        var hits = Strokes(With(Worn("Shiversting", itemLevel), CharacterClass.Duelist, [], ItemWorldPoe2.Dummies(null, (206, 200))), 1, 5);
        // 230 % more attack speed.
        double every = blade.AttackMs / 1000.0 / 3.3;
        Assert.InRange(hits.Count, 4 / every - 3, 4 / every + 1);
        Assert.All(hits, h => Assert.InRange(h.Life, expected * 0.93 - 1, expected * 1.07 + 1));
    }

    // "Overlapping an Elemental Ground Surface takes on that Element": half of its damage more, as fire.
    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Shiverstings_cyclone_takes_on_the_element_of_the_ground(int itemLevel)
    {
        if (Off) return;
        double cold = SetOf(ArcticCyclone, itemLevel, 0).Stats["active_skill_base_all_damage_%_to_gain_as_cold"] / 100.0;
        double First(int away)
        {
            var s = With(Worn("Shiversting", itemLevel), CharacterClass.Duelist, [], ItemWorldPoe2.Dummies(null, (206, 200)));
            s.LayGround(new GroundSpecPoe2("IgnitedGround", 0, (200 - away, 200), 8, 60, Hostile: false, Dot: [], Key: "IgnitedGround"), 0.5);
            return Strokes(s, 1, 3).Average(h => h.Life);
        }
        // twister_gain_%_elemental_damage_of_corresponding_type 50. Whether it is a share of the damage before or after the cold gained is not in
        // the client (nothing there reads the stat); the server takes it after.
        Assert.InRange(First(25) / First(40), (1.5 + cold) / (1 + cold) - 0.05, 1.55);
    }

    // "Using this Skill from Blood or Sand Stances causes blood waves or sand disks to fly out": they reach whom the spin does not, and the
    // waves' cold makes a wound as well.
    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Shiverstings_cyclone_sends_waves_and_disks_from_the_stances(int itemLevel)
    {
        if (Off) return;
        (int Lost, double Bleeds, int Disks) From(string? stance)
        {
            var s = With(Worn("Shiversting", itemLevel), CharacterClass.Duelist, stance is null ? [] : [stance], ItemWorldPoe2.Dummies(null, (231, 200)));
            s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.5);
            s.AllGlides = false;
            if (stance is not null)
            {
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 10, 0), 1);
                Play(s, 1.02, 4);
                Assert.Equal(stance == BloodStance ? "blood_stance" : "sand_stance", s.StanceBuff(4));
            }
            int before = s.MonsterLife(0), disks = 0;
            double bleeds = 0;
            s.Handle(PresetWorldPoe2.UseAt(OnMainHand, 10, 0), 4);
            for (double t = 4 + 1 / 60.0; t < 9; t += 1 / 60.0)
            {
                s.Tick(t);
                disks = Math.Max(disks, s.SandDisks(t).Count(d => d.Until > 5.2));
                if (s.MonsterDots(0).Where(d => d.Key.Contains("bleed", StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } b) bleeds = Math.Max(bleeds, b.Max(d => d.PerSecond));
            }
            return (before - s.MonsterLife(0), bleeds, disks);
        }
        Assert.Equal((0, 0.0, 0), From(null));
        var (sand, blood) = (From(SandStance), From(BloodStance));
        Assert.True(sand is { Lost: > 0, Bleeds: 0, Disks: > 1 }, $"{sand}");
        Assert.True(blood is { Lost: > 0, Bleeds: > 0, Disks: 0 }, $"{blood}");
    }

    // ---- The spells of the bases of unique wands and staves ----

    const uint OfBase = Poe2StartingSkills.WeaponGrantedSkillId;

    static void UseBase(InstanceSessionPoe2 s, double at, double until, int dx)
    {
        s.Handle(PresetWorldPoe2.UseAt(OfBase, dx, 0), at);
        s.Handle(Release, at + 0.05);
        Play(s, at + 0.06, until);
    }

    static int LevelStat(InstanceSessionPoe2 s, string effect, string stat)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
        return gem.At(s.WeaponSkillLevel)!.Combat!.Sets![0].Stats.GetValueOrDefault(stat) + gem.Effect.Sets![0].Stats.GetValueOrDefault(stat);
    }

    static System.Collections.IList Minions(InstanceSessionPoe2 s) => (System.Collections.IList)East.Field(s, "_minions")!;
    static T Get<T>(object of, string field) => (T)of.GetType().GetField(field)!.GetValue(of)!;
    static void Put(object of, string field, object value) => of.GetType().GetField(field)!.SetValue(of, value);

    // "A powerful Spell Damage Buff ... The Buff becomes more powerful the more mana you spend while standing in the Sigil".
    [Theory]
    [Trait("Confirms", "SigilOfPowerPlayer")]
    [InlineData("Sire of Shards")]
    [InlineData("The Burden of Shadows")]
    public void A_sigil_of_a_unique_staff_gives_more_spell_damage_with_each_stage(string unique)
    {
        if (Off) return;
        var s = With(Worn(unique), CharacterClass.Sorceress, ["IceNovaPlayer"], ItemWorldPoe2.Dummies(null, (204, 200)));
        s.BonusPlayerStats["damage_+%"] = 99_900;      // so that whole numbers say enough
        int each = LevelStat(s, "SigilOfPowerPlayer", "circle_of_power_spell_damage_+%_final_per_stage");
        int half = (int)East.Field(s, "_maximumMana")! / 2 + 1;
        Assert.InRange(each, 10, 20);
        double Hit(double at)
        {
            int before = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 4, 0), at);
            s.Handle(Release, at + 0.05);
            Play(s, at + 0.06, at + 1.5);
            return before - s.MonsterLife(0);
        }
        double plain = Hit(1);
        Assert.True(plain > 100, $"{plain}");
        UseBase(s, 3, 4, 5);
        Assert.Equal(1, Assert.Single(s.SigilsOfPower).Stage);
        Assert.InRange(Hit(4) / plain, 1 + each / 100.0 - 0.01, 1 + each / 100.0 + 0.01);
        for (int k = 0; k < 6; k++) East.Call(s, "SpentMana", half, 5.6);
        Assert.Equal(4, s.SigilsOfPower[0].Stage);
        Assert.InRange(Hit(5.7) / plain, 1 + 4 * each / 100.0 - 0.01, 1 + 4 * each / 100.0 + 0.01);
    }

    // "Shocking an enemy consumes the Buff to attach an Orb of electricity to that enemy. The Orb fires bolts of electricity at nearby enemies".
    [Theory]
    [Trait("Confirms", "GalvanicFieldBuffPlayer")]
    [InlineData(true)]
    [InlineData(false)]
    public void The_galvanic_field_of_Grasp_of_Undeath_makes_an_orb_of_a_shock(bool used)
    {
        if (Off) return;
        var s = With(Worn("Grasp of Undeath"), CharacterClass.Witch, ["ArcPlayer"], ItemWorldPoe2.Dummies(null, (220, 200), (228, 208)), roll: 0);
        s.BonusPlayerStats["shock_chance_+%"] = 100_000_000;
        if (used) UseBase(s, 1, 3, 20);
        Assert.Equal(used, (bool)East.Call(s, "HasBuff", s.PlayerId, "galvanic_field_bonus", 3.0)!);
        for (double t = 3; t < 9 && s.GalvanicFields.Count == 0; t += 1.5)
        {
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 220, 200), t);
            s.Handle(Release, t + 0.05);
            Play(s, t + 0.06, t + 1.5);
        }
        Assert.Equal(used ? 1 : 0, s.GalvanicFields.Count);
        if (!used) return;
        Assert.False((bool)East.Call(s, "HasBuff", s.PlayerId, "galvanic_field_bonus", 9.0)!);
        var (first, second) = (s.MonsterLife(0), s.MonsterLife(1));
        Play(s, 9, 13);
        Assert.True(s.MonsterLife(0) < first && s.MonsterLife(1) < second);      // nothing else hits them now
    }

    // "Raise a Totem that bombards Ignited enemies with Molten Effusion".
    [Fact]
    [Trait("Confirms", "FlameEffigyPlayer")]
    public void The_effigy_of_Ashcaller_strikes_the_ignited_only()
    {
        if (Off) return;
        var s = With(Worn("Ashcaller"), CharacterClass.Sorceress, [], ItemWorldPoe2.Dummies(null, (230, 200), (230, 260)));
        UseBase(s, 1, 3, 15);
        Assert.Single(s.MinionsOf(OfBase));
        Assert.Equal((100_000_000, 100_000_000), (s.MonsterLife(0), s.MonsterLife(1)));
        East.Call(s, "ApplyBuff", s.MonsterId(0), "ignited", 100.0, 3.0, 0u);     // the buff alone burns nothing
        Play(s, 3, 7);
        Assert.True(s.MonsterLife(0) < 100_000_000);
        Assert.Equal(100_000_000, s.MonsterLife(1));
    }

    // "Sacrifice some of a damageable Minion's life to deal Physical damage in an area around it".
    [Fact]
    [Trait("Confirms", "AbyssalPactPlayer")]
    public void The_pact_of_the_Watcher_in_the_Dark_deals_a_minions_life()
    {
        if (Off) return;
        var s = With(Worn("The Watcher in the Dark"), CharacterClass.Witch, ["SummonSkeletalWarriorsPlayer"], ItemWorldPoe2.Dummies(null, (215, 200), (300, 200)));
        s.BonusSpirit = 1000;
        Play(s, 0.1, 0.6);
        while (Minions(s).Count > 1) Minions(s).RemoveAt(1);
        object minion = Minions(s)[0]!;
        var kind = Get<Poe2Monster>(minion, "Monster");
        Put(minion, "Monster", kind with { Object = kind.Object with { Life = 20_000 } });
        Put(minion, "Life", 20_000);
        Put(minion, "FreeAt", 100.0);      // it does not strike
        int share = LevelStat(s, "AbyssalPactPlayer", "skeletal_chains_aoe_%_health_dealt_as_physical_damage");
        int before = s.MonsterLife(0);
        UseBase(s, 1, 3, 10);
        int paid = 20_000 - Get<int>(minion, "Life"), dealt = before - s.MonsterLife(0);
        Assert.InRange(paid, 20_000 * share / 100 - 1, 20_000 * share / 100 + 1);
        Assert.True(dealt >= paid, $"{dealt} of {paid}");
        Assert.Equal(100_000_000, s.MonsterLife(1));
    }

    // "A flock of mist ravens circle you, dealing damage over time in an area. Their numbers are bolstered by slain foes ... You can Command
    // some of them to take flight, leaving the flock to assail your enemies".
    [Fact]
    [Trait("Confirms", "SummonSpiralingConspiracyPlayer")]
    public void The_ravens_of_the_Ravens_Flock_circle_grow_and_take_flight()
    {
        if (Off) return;
        InstanceSessionPoe2 Flock(int spirit)
        {
            var w = With(Worn("The Raven's Flock"), CharacterClass.Witch, [], ItemWorldPoe2.Dummies(null, (215, 200), (260, 200), (330, 200)));
            w.BonusSpirit = spirit;
            Play(w, 0.1, 3);
            return w;
        }
        var s = Flock(1000);
        Assert.Single(s.MinionsOf(OfBase));
        Assert.True(s.MonsterLife(0) < 100_000_000);
        Assert.Equal(100_000_000, s.MonsterLife(1));
        int had = s.Ravens;
        s.SetMonsterLife(2, 1);
        _ = s.DamageMonsterQuietly(2, 1, 3).Count();
        Assert.Equal(had + 1, s.Ravens);
        WornStats.Set(s, "_ravens", 12);
        s.Handle(PresetWorldPoe2.UseAt(OfBase | 1u << 12, 60, 0), 3);
        s.Handle(Release, 3.05);
        Play(s, 3.06, 10);
        Assert.Equal(2, s.Ravens);
        Assert.True(s.MonsterLife(1) < 100_000_000);
    }

    // ---- Bows ----

    // "Whips up a fiery Vortex where it lands, dealing Fire damage over time and Hindering enemies standing in it. Arrows ... fired at the Vortex are
    // sucked into it, causing the Vortex to spit out a ring of copied Projectiles ... until they have copied a number".
    [Theory]
    [Trait("Confirms", "BlazingVortexPlayer")]
    [InlineData(1)]
    [InlineData(90)]
    public void The_vortices_of_the_Flame_of_Hope_burn_hinder_and_copy_the_bows_arrows(int itemLevel)
    {
        if (Off) return;
        // One stands at the aim, the others around it for the copies.
        (int X, int Y)[] cells = [(240, 200), .. Enumerable.Range(0, 16).Select(k => (240 + (int)Math.Round(52 * Math.Cos(k * Math.PI / 8)), 200 + (int)Math.Round(52 * Math.Sin(k * Math.PI / 8)))).Where(c => c.Item1 > 230)];
        var s = With(Worn("The Flame of Hope", itemLevel), CharacterClass.Ranger, [], ItemWorldPoe2.Dummies(null, cells));
        s.Handle(PresetWorldPoe2.UseAt(OnMainHand, 40, 0), 1);
        s.Handle(Release, 1.05);
        Play(s, 1.06, 3);
        var set = SetOf("BlazingVortexPlayer", itemLevel, 1);
        Assert.Equal(8, s.Tornados.Count);
        Assert.All(s.Tornados, t => Assert.Equal(3, t.HitsLeft));
        Assert.All(s.Tornados, t => Assert.InRange(t.Until, 16, 18));          // 15 s
        Assert.InRange(s.MonsterSpellDot(0), set.Dot["fire"] / 60.0 * 0.99, set.Dot["fire"] / 60.0 * 1.01);
        Assert.Equal(0.7, s.MonsterHindered(0, 3), 3);
        int left = s.Tornados.Sum(t => t.HitsLeft);
        int[] before = [.. cells.Select((_, i) => (int)s.MonsterLife(i))];
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.WeaponAttackId, 40, 0), 3);
        s.Handle(Release, 3.05);
        Play(s, 3.06, 5);
        Assert.True(s.Tornados.Sum(t => t.HitsLeft) < left);
        Assert.Contains(Enumerable.Range(1, cells.Length - 1), i => s.MonsterLife(i) < before[i] && cells[i].Y != 200);     // off the arrow's own way
    }

    // "Releasing with Perfect Timing causes the arrow to transform into a roaring squall Projectile. On ... reaching the end of its duration the
    // Squall bursts into a set of smaller erratic squalls".
    [Theory]
    [Trait("Confirms", "PerfectSquallPlayer")]
    [InlineData(1)]
    [InlineData(90)]
    public void Windrippers_shot_becomes_squalls_with_Perfect_Timing_alone(int itemLevel)
    {
        if (Off) return;
        (int First, int Second, int Squalls, int Small, bool Blind) Shot(SkillsEastPerfectTimingPoe2Tests.When when)
        {
            var s = With(Worn("Windripper", itemLevel), CharacterClass.Ranger, [], ItemWorldPoe2.Dummies(null, (240, 200), (270, 200)));
            s.Tick(0.5);
            int squalls = 0;
            bool blind = false;
            var (lost, released) = SkillsEastPerfectTimingPoe2Tests.Hold(s, when, 2, target: null, skill: OnMainHand, each: t =>
            {
                squalls = Math.Max(squalls, s.Twisters.Count);
                blind |= s.HasBuff(s.MonsterId(0), "blinded", t);
            });
            Play(s, released + 2, released + 3.4);
            return ((int)lost.Where(l => l.Monster == 0).Sum(l => l.Life), (int)lost.Where(l => l.Monster == 1).Sum(l => l.Life), squalls, s.Twisters.Count, blind);
        }
        var early = Shot(SkillsEastPerfectTimingPoe2Tests.When.Early);
        Assert.True(early is { First: > 0, Squalls: 0, Small: 0, Blind: false }, $"{early}");
        var perfect = Shot(SkillsEastPerfectTimingPoe2Tests.When.Leeway);
        Assert.True(perfect is { First: > 0, Second: > 0, Squalls: 1, Small: 5, Blind: true }, $"{perfect}");
    }

    // "Embeds where it lands for a short duration. At the end of the duration, the arrow explodes in spectral flame ... damaging enemies, with a high
    // chance to Ignite. Igniting any enemy with the Explosion also applies Ignite to enemies within range".
    [Theory]
    [Trait("Confirms", "PhantasmalArrowPlayer")]
    [InlineData(1)]
    [InlineData(90)]
    public void The_phantasmal_arrow_of_Fairgraves_Curse_explodes_later_and_its_ignite_goes_on(int itemLevel)
    {
        if (Off) return;
        int blast = (int)InstanceSessionPoe2.AreaCells(SetOf("PhantasmalArrowPlayer", itemLevel, 1).Stats["active_skill_base_area_of_effect_radius"]), spread = (int)InstanceSessionPoe2.AreaCells(18);
        // At the aim; in the explosion; out of it, but near the one before; out of both.
        var s = With(Worn("Fairgraves' Curse", itemLevel), CharacterClass.Ranger, [],
            ItemWorldPoe2.Dummies(null, (240, 200), (240, 200 + blast - 3), (240, 200 + blast - 3 + spread - 1), (240, 200 - blast - spread - 10)), roll: 0);
        s.BonusPlayerStats["ignite_chance_+%"] = 100_000_000;
        s.Handle(PresetWorldPoe2.UseAt(OnMainHand, 40, 0), 1);
        s.Handle(Release, 1.05);
        double landed = double.NaN, exploded = double.NaN, passed = double.NaN;
        for (double t = 1.06; t < 7; t += 1 / 60.0)
        {
            s.Tick(t);
            if (double.IsNaN(landed) && s.MonsterLife(0) < 100_000_000) landed = t;
            if (double.IsNaN(exploded) && s.MonsterLife(1) < 100_000_000) exploded = t;
            if (double.IsNaN(passed) && s.MonsterDots(2).Any(d => d.Key == "ignite")) passed = t;
        }
        Assert.InRange(exploded - landed, 1.4, 1.65);      // base_skill_effect_duration 1500
        Assert.InRange(passed - exploded, 0.45, 0.6);
        Assert.Equal(100_000_000, s.MonsterLife(3));
    }

    // ---- The Ordained: Righteous Descent ----

    // "If there is a Fragment of Divinity near you or the targeted location, this attack will Consume it ... dealing more damage and granting life and
    // mana recovery. This skill does not use up its Cooldown when empowered". The spear makes the fragments itself.
    [Theory]
    [Trait("Confirms", "RighteousDescentPlayer")]
    [InlineData(1)]
    [InlineData(90)]
    public void The_descent_of_the_Ordained_takes_a_fragment_for_more_damage_and_recovery(int itemLevel)
    {
        if (Off) return;
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("RighteousDescentPlayer");
        (int Damage, int Life, bool Again) Leap(bool fragment)
        {
            var s = With(Worn("The Ordained", itemLevel), CharacterClass.Huntress, [], ItemWorldPoe2.Dummies(null, (215, 200)));
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.01));      // the fragments come near the player
            double t = 0.5;
            for (; t < 30 && !(fragment ? s.DivineFragments(t).Any(f => Math.Abs(f.X - 208) < 12 && Math.Abs(f.Y - 200) < 8) : t > 2); t += 0.05) s.Tick(t);
            Assert.True(t < 30);
            WornStats.Set(s, "_playerLife", 1);
            int damage = ItemWorldPoe2.Attack(s, t, skill: OnMainHand, x: 215).Damage;
            Play(s, t + 3, t + 3.5);
            int life = s.PlayerLife;
            bool again = s.CooldownEnds(OnMainHand) is not { } ends || ends <= t + 3.5;
            return (damage, life, again);
        }
        var (plain, divine) = (Leap(false), Leap(true));
        double more = (1 + SetOf("RighteousDescentPlayer", itemLevel, 1).Multiplier / 10_000.0) / (1 + SetOf("RighteousDescentPlayer", itemLevel, 0).Multiplier / 10_000.0);
        Assert.InRange((double)divine.Damage / plain.Damage, more * 0.98, more * 1.02);
        Assert.True(divine.Life > plain.Life + 50, $"{divine} {plain}");
        Assert.Equal((false, true), (plain.Again, divine.Again));
    }
}
