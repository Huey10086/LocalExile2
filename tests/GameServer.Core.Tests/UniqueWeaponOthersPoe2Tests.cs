using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What unique weapons do to the things the player has out (bells, spirits, minions) and to how far a shot flies.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponOthersPoe2Tests : SharedState
{
    // What the weapons trigger is off until a client has shown it.
    public UniqueWeaponOthersPoe2Tests() => InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(',', InstanceSessionPoe2.ItemSkillsUnseen));

    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static void Play(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 60.0) s.Tick(t); }
    static uint Slot(int k) => InstanceGemsPoe2.GemSkillId(k);

    static InstanceSessionPoe2 With(string unique, string[] gems, CharacterClass @class, IReadOnlyList<Poe2Monster> monsters, params (string Stat, int Value)[] local)
    {
        string id = ItemWorldPoe2.Uniques.All.First(u => u.Name == unique).Base;
        var type = ItemWorldPoe2.Types.Values.First(t => t.Id == id);
        var s = ItemWorldPoe2.World([Low.Worn(type, local) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }], @class, monsters,
            [.. gems.Select((g, k) => new SavedGem(Bench.GemOf(g).Hash, 1, k))]);
        s.BonusSpirit = 1000;       // for persistent minions, which come with the first tick
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.5);
        return s;
    }

    static InstanceSessionPoe2 Rung(params (string Stat, int Value)[] local)
    {
        var s = With("Ako's Answer", ["TempestBellPlayer"], CharacterClass.Monk, ItemWorldPoe2.Dummies(null, (206, 200)), local);
        East.GiveCombo(s, Slot(0), 4, 1);
        s.Handle(PresetWorldPoe2.UseAt(Slot(0), 6, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.02);
        Play(s, 1.03, 2.5);
        return s;
    }

    [Fact]
    public void A_boosted_bell_comes_with_two_more()
    {
        if (Off) return;
        const string Boosted = "your_bell_skills_are_ancestrally_boosted", Limit = "bell_limit_+";
        int Bells(int boosted, int limit) => Rung((Boosted, boosted), (Limit, limit)).StandingObjects.Count(o => o.Bell);
        Assert.Equal((1, 1, 1, 3), (Bells(0, 0), Bells(0, 2), Bells(1, 0), Bells(1, 2)));
        // The spirits' own blows deal half the damage each.
        double Impact(int boosted) => 100_000_000 - Rung((Boosted, boosted), (Limit, 2)).MonsterLife(0);
        Assert.Equal(2, Impact(1) / Impact(0), 0.02);
    }

    [Fact]
    public void The_weapons_hits_do_not_wear_the_bell_out()
    {
        if (Off) return;
        const string Keeps = "local_weapon_hits_do_not_decrement_bell_hit_count_and_cannot_kill_bells";
        double Left(int keeps)
        {
            var s = Rung((Keeps, keeps));
            var bell = ((System.Collections.IEnumerable)East.Field(s, "_standing")!).Cast<object>().Single();
            Assert.Equal(10, s.StandingObjects[0].Left);
            for (int k = 0; k < 3; k++) East.Call(s, "StrikeStanding", bell, 1, 1, 2.5 + 0.4 * k);
            return s.StandingObjects[0].Left;
        }
        Assert.Equal((10.0, 7.0), (Left(1), Left(0)));
    }

    [Theory]
    [InlineData("projectile_attack_range_+%", 20)]
    [InlineData("projectile_attack_range_+%", 30)]
    public void A_shot_flies_further(string stat, int percent)
    {
        if (Off) return;
        // A flight of 150 cells without it.
        bool Reaches(int more, int cells)
        {
            var bow = ItemWorldPoe2.Base(ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.All.First(u => u.Name == "Windripper").Base].Name!);
            var own = bow.Implicits!.First(m => m.Stats.Any(x => x.Id == stat));
            var item = ItemWorldPoe2.Item(bow, implicits: [new SavedMod(own.Hash, [.. own.Stats.Select(x => x.Id == stat ? more : 0)])]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
            var s = ItemWorldPoe2.World([item], CharacterClass.Ranger, ItemWorldPoe2.Dummies(null, (200 + cells, 200)));
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 200 + cells, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.01);
            Play(s, 1.02, 6);
            return s.MonsterLife(0) < 100_000_000;
        }
        // The farthest cell a shot reaches: its flight, and where it leaves and the bodies' sizes, which the stat does not change.
        int Farthest(int more)
        {
            int reached = 140, missed = 260;
            Assert.Equal((true, false), (Reaches(more, reached), Reaches(more, missed)));
            while (missed - reached > 1) if (Reaches(more, (reached + missed) / 2)) reached = (reached + missed) / 2; else missed = (reached + missed) / 2;
            return reached;
        }
        Assert.InRange(Farthest(percent) - Farthest(0), 150 * percent / 100 - 1, 150 * percent / 100 + 1);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(25)]
    public void Each_spirit_of_ngamahu_strengthens_the_boost(int percent)
    {
        if (Off) return;
        const string Next = "next_X_fire_spells_are_ancestrally_boosted_after_gaining_a_fire_infusion", Per = "ancestral_boost_effect_+%_per_summoned_raging_ancestral_spirit";
        (double More, double Area) Boost(int per, int spirits)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"] with { Also = "RagingSpiritsPlayer" }, new Dictionary<string, int> { [Next] = 1, [Per] = per }, "FireballPlayer");
            WornStats.Call(s, "TogglePersistent", (byte)1, t);
            for (int k = 0; k < spirits; k++) WornStats.Call(s, "SummonRagingSpirits", (ushort)(100 + k), 1, t);
            Assert.Equal(spirits, s.MinionIds.Count);
            WornStats.Call(s, "GainInfusion", InfusionPoe2.Fire, 1, t);
            return ((double, double))WornStats.Call(s, "TakeSpellBoost", Slot(0), 0, t)!;
        }
        Assert.Equal(1.3, Boost(percent, 0).More, 6);
        Assert.Equal(1.3, Boost(0, 2).More, 6);
        double effect = 1 + 2 * percent / 100.0;
        Assert.Equal(1 + 0.3 * effect, Boost(percent, 2).More, 6);
        Assert.Equal(Math.Sqrt(1 + 0.25 * effect), Boost(percent, 2).Area, 6);
    }

    // The persistent minions come once there is Spirit for them.
    static void Called(InstanceSessionPoe2 s)
    {
        s.BonusSpirit = 1000;
        for (double t = 0.55; t < 0.98; t += 1 / 30.0) s.Tick(t);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    public void A_spell_takes_a_minions_life_for_more_damage(int percent)
    {
        if (Off) return;
        const string Takes = "spells_remove_%_of_maximum_life_from_a_nearby_minion", More = "spells_deal_%_more_damage_when_life_removed_from_a_nearby_minion";
        (double Hit, int Minions, int Life) Cast(int takes, bool minion)
        {
            var s = With("Grasp of Undeath", ["FireballPlayer", "SummonSkeletalSnipersPlayer"], CharacterClass.Witch, ItemWorldPoe2.Dummies(null, (215, 200)), (Takes, takes), (More, takes == 0 ? 0 : percent));
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            if (minion) Called(s);
            if (!minion) foreach (uint id in s.MinionIds.ToList()) WornStats.Call(s, "Unsummon", 0, 0.6);
            int had = s.MinionIds.Count;
            Assert.True(minion == had > 0, $"{had} minions, {s.SpiritReserved} of {s.SpiritMaximum}");
            // The minions' own hits are not counted: only the first loss after the cast.
            foreach (var m in ((System.Collections.IEnumerable)East.Field(s, "_minions")!).Cast<object>()) m.GetType().GetField("FreeAt")!.SetValue(m, 1000.0);
            foreach (var m in ((System.Collections.IEnumerable)East.Field(s, "_minions")!).Cast<object>()) m.GetType().GetField("Hit")!.SetValue(m, null);
            int Lives() => s.MinionIds.Sum(id => s.MinionLife(id) ?? 0);
            int lives = Lives();
            double hit = ItemWorldPoe2.Attack(s, 1, skill: Slot(0), x: 215).Damage;
            return (hit, had - s.MinionIds.Count, (int)Math.Round((lives - Lives()) * 100.0 / (int)East.Field(s, "_maximumLife")!));
        }
        var plain = Cast(0, true);
        Assert.Equal(0, plain.Minions);
        var with = Cast(100, true);
        Assert.Equal(1, with.Minions);      // the player's whole life is more than a sniper has
        Assert.Equal(1 + percent / 100.0, with.Hit / plain.Hit, 0.03);
        var (one, three) = (Cast(1, true), Cast(3, true));   // of the player's maximum life: the sniper, who has 4 % of it, survives it
        Assert.Equal((0, 1), (one.Minions, one.Life));
        Assert.Equal((0, 3), (three.Minions, three.Life));
        Assert.Equal(plain.Hit, Cast(100, false).Hit);
    }

    // The husk of the minion that the spell killed: it loses 6, 9, 13.5, 20.25 and then 30.375 percent of its life a second, so it dies in
    // its sixth second, and its ground poisons as a hit with a tenth of that life does.
    [Theory]
    [InlineData(1)]
    [InlineData(82)]
    public void A_husk_rises_from_the_minion_and_leaves_poisoned_ground(int itemLevel)
    {
        if (Off) return;
        const string Takes = "spells_remove_%_of_maximum_life_from_a_nearby_minion", Raises = "spells_trigger_raise_husk_when_they_kill_a_nearby_minion";
        (InstanceSessionPoe2 S, object? Husk) Cast(int raises, int takes)
        {
            var type = ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.All.First(u => u.Name == "Grasp of Undeath").Base];
            var wand = Low.Worn(type, (Takes, takes), (Raises, raises)) with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
            var s = ItemWorldPoe2.World([wand], CharacterClass.Witch, ItemWorldPoe2.Dummies(null, (215, 200)),
                [new SavedGem(Bench.GemOf("FireballPlayer").Hash, 1, 0), new SavedGem(Bench.GemOf("SummonSkeletalSnipersPlayer").Hash, 1, 1)], roll: 0.5);
            s.Arrange("mana", 0.01, "on");
            Called(s);
            WornStats.Call(s, "SpellDrains", Slot(0), 1.0);
            var husk = ((System.Collections.IEnumerable)East.Field(s, "_minions")!).Cast<object>().SingleOrDefault(m => s.MinionVariety((uint)Of(m, "Id")!)!.EndsWith("PlayerSummonedHusk"));
            return (s, husk);
        }
        static object? Of(object m, string field) => m.GetType().GetField(field)!.GetValue(m);

        Assert.Null(Cast(0, 100).Husk);
        Assert.Null(Cast(1, 1).Husk);       // the sniper lives
        var (s, husk) = Cast(1, 100);
        Assert.NotNull(husk);
        husk.GetType().GetField("FreeAt")!.SetValue(husk, 1000.0);
        uint id = (uint)Of(husk, "Id")!;
        int most = s.MinionLife(id)!.Value, level = InstanceSessionPoe2.GrantedGemLevel(itemLevel);
        Assert.Equal(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "RaiseHuskPlayer").At(level)!.Combat!.MinionLevel, s.MinionLevel(id));
        var left = new List<double>();
        double died = 0;
        for (double t = 1; t < 11 && died == 0; t += 1 / 60.0)
        {
            s.Tick(t);
            if (s.MinionLife(id) is not { } life) died = t;
            else if (t >= 2 + left.Count) left.Add(100.0 * life / most);
        }
        // 6 % in the first second, each later one half more; a quarter more in 1.0.1, so it lives two seconds longer.
        double[] shares = [94, 86.5, 77.125, 65.406, 50.758, 32.447, 9.559];
        Assert.Equal(shares.Length, left.Count);
        foreach (var (expected, k) in shares.Select((v, k) => (v, k))) Assert.InRange(left[k], expected - Rounded(k), expected + Rounded(k));
        // The life is whole: a small husk's loss is rounded each second.
        double Rounded(int k) => Math.Max(1.5, 50.0 * (k + 1) / most);
        Assert.InRange(died, shares.Length + 1.95, shares.Length + 2.05);
        s.Tick(died + 0.1);
        var cloud = Assert.Single(s.MinionGasClouds(died + 0.1));
        double small = cloud.Radius;
        s.Tick(died + 3.9);
        Assert.Equal((1 + 3.9 * 0.2) / (1 + 0.1 * 0.2), Assert.Single(s.MinionGasClouds(died + 3.9)).Radius / small, 0.02);
        s.Tick(died + 4.1);
        Assert.Empty(s.MinionGasClouds(died + 4.1));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(12)]
    public void A_rally_gives_minions_a_share_of_the_weapons_damage(int percent)
    {
        if (Off) return;
        const string Rallies = "local_aura_grant_%_base_attack_damage_to_nearby_allies";
        int Added(int share, double distance)
        {
            var blade = ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.All.First(u => u.Name == "Benevolence").Base];
            var own = blade.Implicits!.First(m => m.Stats.Any(x => x.Id == Rallies));
            var item = ItemWorldPoe2.Item(blade, implicits: [new SavedMod(own.Hash, [share])]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
            var s = ItemWorldPoe2.World([item], CharacterClass.Witch, ItemWorldPoe2.Dummies(null, (230, 200)), [new SavedGem(Bench.GemOf("SummonSkeletalSnipersPlayer").Hash, 1, 0)], roll: 0);
            Called(s);
            var minion = ((System.Collections.IEnumerable)East.Field(s, "_minions")!).Cast<object>().First();
            var walk = (MonsterWalk)minion.GetType().GetField("Walk")!.GetValue(minion)!;
            walk.Place((200 + (int)distance, 200), 1);
            return (int)Math.Round(Convert.ToDouble(WornStats.Call(s, "PresenceAddedDamage", minion, 1.0)), MidpointRounding.AwayFromZero);
        }
        var weapon = ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.All.First(u => u.Name == "Benevolence").Base].Weapon!;
        Assert.Equal((int)Math.Round(weapon.MinimumDamage * percent / 100.0, MidpointRounding.AwayFromZero), Added(percent, 5));
        Assert.Equal((0, 0), (Added(0, 5), Added(percent, 150)));
    }

    [Fact]
    public void Engage_parries_from_the_off_hand_and_does_not_end_it_from_the_main_hand()
    {
        if (Off) return;
        const string Stat = "local_unique_greentusk";
        (int Charges, bool Parried) Fight(int main, int off, bool parried)
        {
            var type = ItemWorldPoe2.Plain("One Hand Sword");
            var s = ItemWorldPoe2.World([Low.Worn(type, (Stat, main)) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) },
                Low.Worn(type, (Stat, off)) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Offhand1Row) }], monsters: ItemWorldPoe2.Dummies(null, (203, 200)), gems: [new SavedGem(Bench.GemOf("EngagePlayer").Hash, 1, 0)]);
            s.Arrange("mana", 0.01, "on");
            s.Tick(0.5);
            if (parried) East.Parry(s, 0, 1, 10);
            Assert.True(ItemWorldPoe2.Attack(s, 1, skill: Slot(0), x: 203).Damage > 0);
            return (s.Charges(ChargeTypePoe2.Frenzy, 3), s.MonsterParried(0, 2.5));
        }
        Assert.Equal((0, false), Fight(0, 0, false));
        Assert.Equal((1, false), Fight(0, 0, true));        // it consumes what it finds
        // It strikes with both hands; in the main hand both hits count as consuming, and neither ends it.
        Assert.Equal((2, true), Fight(1, 0, true));
        // In the off hand the first hit applies it, so the second one finds it.
        Assert.Equal(1, Fight(0, 1, false).Charges);
        Assert.Equal((0, false), Fight(1, 0, false));
        // One in each: Parried from the first hit on, never ended, so every further use gives a charge for each hit.
        Assert.Equal((1, true), Fight(1, 1, false));
        Assert.Equal((2, true), Fight(1, 1, true));
    }

    [Fact]
    public void Four_mimics_finish_their_spells_for_half_the_damage()
    {
        if (Off) return;
        const string Stat = "trigger_suspend_in_time_on_spell_cast";
        (List<int> Lost, List<int> Mimics) Cast(int on, int casts, double every)
        {
            var s = With("The Sands of Time", ["FireballPlayer"], CharacterClass.Witch, ItemWorldPoe2.Dummies(null, (215, 200)), (Stat, on));
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            List<int> lost = [], mimics = [];
            double at = 1;
            for (int k = 0; k < casts; k++, at += every)
            {
                int before = s.MonsterLife(0);
                ItemWorldPoe2.Attacks(s, at, 1, Slot(0), 215, every: every);
                lost.Add(before - s.MonsterLife(0));
                mimics.Add(s.SandMimics(at + every - 0.02).Count);
            }
            return (lost, mimics);
        }
        var (plain, none) = Cast(0, 4, 1.2);
        Assert.True(plain[0] > 0);
        Assert.All(none, n => Assert.Equal(0, n));
        var (with, mimics) = Cast(1, 5, 1.2);
        Assert.Equal([1, 2, 3, 0, 1], mimics);
        Assert.Equal([plain[0], plain[0], plain[0]], with.Take(3));
        Assert.Equal(3.0 * plain[0], with[3], plain[0] * 0.03 + 4);     // its own, and four halves
        // Each stands for five seconds.
        Assert.Equal([0, 0], Cast(1, 2, 6).Mimics);
    }

    [Fact]
    public void A_crossbow_without_ammunition_throws_grenades_and_fires_no_bolts()
    {
        if (Off) return;
        const string Stat = "local_crossbow_no_ammo_skills_and_give_alternate_grenade_default_attack";
        var cannon = ItemWorldPoe2.Types.Values.First(t => t.Implicits?.Any(m => m.Stats.Any(x => x.Id == Stat)) == true);
        InstanceSessionPoe2 Armed(Poe2Items.ItemType type)
        {
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) }],
                CharacterClass.Mercenary, ItemWorldPoe2.Dummies(null, (215, 200)), [new SavedGem(Bench.GemOf("HighVelocityRoundsAmmoPlayer").Hash, 1, 0)]);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            s.Arrange("mana", 0.01, "on");
            return s;
        }
        int Lost(InstanceSessionPoe2 s, uint skill, int times, double every)
        {
            int before = s.MonsterLife(0);
            ItemWorldPoe2.Attacks(s, 1, times, skill, 215, every: every);
            return before - s.MonsterLife(0);
        }
        var other = ItemWorldPoe2.Plain("Crossbow");
        Assert.True(Lost(Armed(other), Slot(0), 3, 1.5) > 0);
        Assert.Equal(0, Lost(Armed(cannon), Slot(0), 3, 1.5));
        // The grenade: 65 % of the weapon's damage at its first level, here what the character's level gives it, a second and a half after it is thrown.
        var w = cannon.Weapon!;
        int one = Lost(Armed(cannon), Poe2StartingSkills.WeaponAttackId, 1, 4);
        double part = PlainAttackPoe2.Share("MeleeGrenadeLauncherPlayer", 100);
        Assert.InRange(one, w.MinimumDamage * part - 1, w.MaximumDamage * part + 1);
        Assert.Equal(0, Lost(Armed(cannon), Poe2StartingSkills.WeaponAttackId, 1, 1.4));
        // As it is delivered: refused until the real client was seen to survive the throw (InstanceSessionPoe2.ChargeNeeds.cs).
        var delivered = Armed(cannon);
        delivered.RefusesClientEnders = true;
        Assert.Equal(0, Lost(delivered, Poe2StartingSkills.WeaponAttackId, 1, 4));
        Assert.DoesNotContain(delivered.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, delivered.MonsterId(0), 215, 200), 9), m => m is [0x01, 0xc8, ..]);
    }

    // Holds Runic Tempering from a second on; the time after it.
    static double Temper(InstanceSessionPoe2 s, double seconds)
    {
        s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 203, 200), 1);
        double at = 1;
        for (; at < 1 + seconds; at += 1 / 60.0) s.Tick(at);
        s.Handle(Convert.FromHexString("01AC00"), at);
        return at + 0.05;
    }

    [Fact]
    public void Channelling_runic_tempering_builds_up_to_four_plates()
    {
        if (Off) return;
        int Plates(double seconds)
        {
            var s = With("Serle's Grit", ["RunicTemperingPlayer"], CharacterClass.Warrior, ItemWorldPoe2.Dummies(null, (230, 200)));
            double at = Temper(s, seconds);
            for (double t = at; t < at + 2; t += 1 / 30.0) s.Tick(t);
            return s.RunicPlates;
        }
        Assert.Equal([0, 1, 2, 4, 4], new[] { 1.0, 1.2, 2.3, 4.6, 7.0 }.Select(Plates));
    }

    [Theory]
    [InlineData(40, 80)]
    [InlineData(50, 100)]
    public void Runic_plates_prevent_damage_and_backlash_with_their_thorns(int low, int high)
    {
        if (Off) return;
        const string Low = "gain_min_physical_thorns_damage_equal_to_x_times_your_runic_tempering_stacks", High = "gain_max_physical_thorns_damage_equal_to_x_times_your_runic_tempering_stacks";
        // A blow of 1000 each half second at a player with this many plates: the first one's loss of life, what the attacker and one
        // 15 cells beside it lost by the first backlash, and the plates left.
        (int Taken, int Struck, int Beside, int Far, int Plates) Blows(double channel, bool grit, int blows, double roll = 0.5)
        {
            var s = With("Serle's Grit", ["RunicTemperingPlayer"], CharacterClass.Warrior, ItemWorldPoe2.Dummies(Hits.Level, (203, 200), (203, 210), (203, 260)),
                grit ? [(Low, low), (High, high)] : []);
            s.BonusPlayerStats["base_maximum_life"] = 100_000;
            double at = channel > 0 ? Temper(s, channel) : 1;
            s.SetPools(life: 100_000);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
            int life = s.PlayerLife, first = 0;
            int[] had = [s.MonsterLife(0), s.MonsterLife(1), s.MonsterLife(2)], lost = [0, 0, 0];
            for (int k = 0; k < blows; k++, at += 0.5)
            {
                WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1000, 1000, 1000, 7, 21391, 26777), at, 0, false);
                if (k == 0) first = life - s.PlayerLife;
                s.Tick(at + 0.02);
                if (k == 0) lost = [.. had.Select((h, i) => h - s.MonsterLife(i))];
            }
            return (first, lost[0], lost[1], lost[2], s.RunicPlates);
        }
        var bare = Blows(0, true, 1);
        Assert.Equal((0, 0), (bare.Struck, bare.Plates));
        var two = Blows(2.3, true, 1);
        Assert.Equal(2, two.Plates);
        Assert.Equal(0.9, (double)two.Taken / bare.Taken, 0.01);
        Assert.InRange(two.Struck, 2 * low, 2 * high);
        Assert.InRange(two.Beside, 2 * low, 2 * high);
        Assert.Equal(0, two.Far);
        Assert.Equal((2 * low, 2 * high), (Blows(2.3, true, 1, 0).Struck, Blows(2.3, true, 1, 0.999999).Struck));
        var four = Blows(4.6, true, 1);
        Assert.InRange(four.Struck, 4 * low, 4 * high);
        Assert.Equal(0, Blows(4.6, false, 1).Struck);           // no Thorns of its own
        Assert.Equal((2, 1), (Blows(2.3, true, 4).Plates, Blows(2.3, true, 5).Plates));
    }

    // "Grants Skill: Parry" of a sword in the off hand (ParrySwordPlayer: at level 1 60% less of that sword's damage, its own lines included; the level is the item's).
    [Theory]
    [InlineData("Redbeak")]
    [InlineData("Greentusk")]
    [InlineData("Elysium")]
    [InlineData("Benevolence")]
    public void A_sword_in_the_off_hand_parries_with_its_own_damage(string unique)
    {
        if (Off) return;
        var parry = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "ParrySwordPlayer");
        double Share = 0;
        var blade = ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.All.First(u => u.Name == unique).Base];
        SavedItem In(byte row, int added) => Low.Worn(blade, ("local_minimum_added_physical_damage", added), ("local_maximum_added_physical_damage", added))
            with { InventoryId = ItemWorldPoe2.Inventory(row) };
        InstanceSessionPoe2 World(bool off, int added, Poe2Monster monster)
        {
            var s = ItemWorldPoe2.World(off ? [In(Poe2Equipment.Weapon1Row, 0), In(Poe2Equipment.Offhand1Row, added)] : [In(Poe2Equipment.Weapon1Row, added)], monsters: [monster]);
            s.Tick(0.4);
            Assert.Equal(off, s.PlayerSkills.Any(k => k.Id == Poe2StartingSkills.BlockingSkillId));
            if (off) Share = 1 + parry.At((int)WornStats.Call(s, "get_BlockingSkillLevel")!)!.Combat!.Hits[0].Multiplier / 10_000.0;
            East.Raise(s, 206, 200, 0.5);
            return s;
        }
        int Back(bool off, int added)
        {
            var s = World(off, added, ItemWorldPoe2.Dummies(null, (206, 200))[0]);
            WornStats.Call(s, "StrikeBackFromParry", 0, true, 0.6);
            Play(s, 0.61, 0.8);
            return 100_000_000 - s.MonsterLife(0);
        }
        int own = Back(true, 0), more = Back(true, 1000);
        Assert.InRange(own, Math.Floor(Share * blade.Weapon!.MinimumDamage), Math.Ceiling(Share * blade.Weapon.MaximumDamage));
        Assert.InRange(more, Math.Floor(Share * (1000 + blade.Weapon.MinimumDamage)), Math.Ceiling(Share * (1000 + blade.Weapon.MaximumDamage)));
        Assert.Equal(0, Back(false, 1000));     // in the main hand it gives none

        // A zombie's blow is blocked and leaves it Parried.
        (int Lost, bool Parried) Struck(bool off)
        {
            var s = World(off, 0, East.Attacker(206, 200));
            int life = s.PlayerLife;
            for (double t = 0.5; t < 6; t += 0.01)
            {
                s.Tick(t);
                if (s.MonsterParried(0, t) || s.PlayerLife < life) return (life - s.PlayerLife, s.MonsterParried(0, t));
            }
            return (0, false);
        }
        Assert.Equal((0, true), Struck(true));
        Assert.True(Struck(false) is { Lost: > 0, Parried: false });
    }
}
