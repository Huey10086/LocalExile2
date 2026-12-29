using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A skill that a unique weapon grants, by its base or a modifier, does through the worn item what its gem of the same level does in a
/// slot: the same loss of two monsters, at the lowest and the highest item level.</summary>
[Collection(SharedState.Name)]
public class GrantedSkillsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    const uint Own = Poe2StartingSkills.WeaponGrantedSkillId, OnMainHand = 0x80C00000;

    static SavedItem Worn(string name, int itemLevel)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var unique = ItemWorldPoe2.Uniques.ByName(name)!;
        var type = ItemWorldPoe2.Types[unique.Base];
        return ItemWorldPoe2.Item(type, unique.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])).ToArray(), unique: true, word: unique.Word)
            with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static InstanceSessionPoe2 World(SavedItem item, params SavedGem[] gems) =>
        ItemWorldPoe2.World([item], CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200), (220, 205)), gems: gems, roll: 0.5);

    static (int First, int Second) Loss(InstanceSessionPoe2 s, uint skill)
    {
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 215, 200), 1);
        for (double t = 1 + 1 / 60.0; t < 9; t += 1 / 60.0)
        {
            if (t is > 3 and < 3 + 1 / 60.0) s.Handle(Convert.FromHexString("01AC00"), t);
            s.Tick(t);
        }
        return (100_000_000 - s.MonsterLife(0), 100_000_000 - s.MonsterLife(1));
    }

    static void SameAsTheGem(string unique, string effect, uint skill, int itemLevel)
    {
        var item = Worn(unique, itemLevel);
        var s = World(item);
        int level = skill == Own ? s.WeaponSkillLevel : InstanceSessionPoe2.GrantedGemLevel(itemLevel);
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
        Assert.Contains(s.PlayerSkills, k => k.Id == skill);
        var socketed = World(item, new SavedGem(gem.Hash, level, 0));
        // An animal's skill needs its form of the talisman, the item's own too: the client's check has no exception for it.
        foreach (var each in new[] { s, socketed }) each.ChooseTalismanFormOf([gem]);
        var own = Loss(s, skill);
        Assert.True(own.First > 0);
        Assert.Equal(Loss(socketed, InstanceGemsPoe2.GemSkillId(0)), own);
    }

    [Theory]
    [InlineData("Cursecarver", "CorpseCloudPlayer")]
    [InlineData("Dusk Vigil", "FireboltPlayer")]
    [InlineData("Earthbound", "LightningBoltPlayer")]
    [InlineData("Enezun's Charge", "VolatileDeadPlayer")]
    [InlineData("Liminal Coil", "CoilingBoltsPlayer")]
    [InlineData("Sanguine Diviner", "BoneBlastPlayer")]
    [InlineData("Shattered Moon", "ShardOfWinterPlayer")]
    [InlineData("Taryn's Shiver", "FreezingShardsPlayer")]
    [InlineData("The Searing Touch", "SolarOrbPlayer")]
    [InlineData("The Wicked Quill", "WeaponGrantedChaosboltPlayer")]
    public void The_skill_of_a_base_does_what_its_gem_does(string unique, string effect)
    {
        if (Off) return;
        foreach (int itemLevel in new[] { 1, 90 }) SameAsTheGem(unique, effect, Own, itemLevel);
    }

    [Theory]
    [InlineData("Ervig's Cane", "FungalTerrainPlayer")]
    [InlineData("Hysseg's Claw", "HyenaCacklePlayer")]
    [InlineData("The Whispering Ice", "IcestormPlayer")]
    public void The_skill_of_a_modifier_does_what_its_gem_does(string unique, string effect)
    {
        if (Off) return;
        foreach (int itemLevel in new[] { 1, 90 }) SameAsTheGem(unique, effect, OnMainHand, itemLevel);
    }

    [Fact]
    public void Power_siphon_kills_what_can_be_culled_for_a_power_charge()
    {
        if (Off) return;
        (int Life, int Charges) After(int percent, int roll = 99)
        {
            var s = World(Worn("Adonia's Ego", 90));
            s.ChargeRandom = new Always(roll);
            s.SetMonsterLife(0, 1_000_000 * percent);
            s.Handle(PresetWorldPoe2.UseOn(Own, s.MonsterId(0), 215, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.02);
            for (double t = 1.03; t < 4; t += 1 / 60.0) s.Tick(t);
            return (s.MonsterLife(0), s.Charges(ChargeTypePoe2.Power, 4));
        }
        Assert.Equal((0, 1), After(34));        // a normal monster's culling range: 35% of its life
        Assert.Equal((0, 2), After(34, 0));     // the gem's own chance of one more
        Assert.Equal((36_000_000, 0), After(36));
    }

    private sealed class Always(int value) : SteadyRandom
    {
        public override int Next(int most) => Math.Min(value, most - 1);
    }

    // The player's own projectile speed reaches the skill of a base: the bolt takes half as long for the same way.
    [Theory]
    [InlineData("Dusk Vigil")]         // Firebolt
    [InlineData("The Wicked Quill")]   // Chaos Bolt
    public void Projectile_speed_counts_for_the_skill_of_a_base(string unique)
    {
        if (Off) return;
        double Hit(int x, int speed)
        {
            var s = ItemWorldPoe2.World([Worn(unique, 90)], CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (x, 200)), roll: 0.5);
            if (speed != 0) s.BonusPlayerStats["base_projectile_speed_+%"] = speed;
            s.Handle(PresetWorldPoe2.UseOn(Own, s.MonsterId(0), x, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.02);
            for (double t = 1.03; t < 6; t += 1 / 480.0) { s.Tick(t); if (s.MonsterLife(0) < 100_000_000) return t; }
            return double.NaN;
        }
        double Seconds(int speed) => Hit(250, speed) - Hit(220, speed);
        Assert.InRange(Seconds(0) / Seconds(100), 1.9, 2.1);
    }

    [Fact]
    public void Echo_grants_nothing_while_its_requirements_are_not_met()
    {
        if (Off) return;
        bool Grants(bool requirements) => ItemWorldPoe2.World([Worn("Echo of Kalandra", 90)], CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200)),
            requirements: requirements).PlayerSkills.Any(k => k.Id == Own);
        Assert.True(Grants(false));
        Assert.False(Grants(true));     // 84 Strength and 84 Dexterity
    }

    [Fact]
    public void Cast_speed_put_on_later_reaches_the_record_of_Reflection()
    {
        if (Off) return;
        SavedItem echo = Worn("Echo of Kalandra", 90), amulet = Worn("Stone of Lazhwar", 90);   // 25% increased Cast Speed
        InstanceSessionPoe2 With(params SavedItem[] items) => ItemWorldPoe2.World(items, CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200)));
        string Record(InstanceSessionPoe2 s) => string.Join(" ", s.PlayerSkills.Single(k => k.Id == Own).RecordStats ?? []);
        var later = With(echo, amulet with { InventoryId = ItemWorldPoe2.Main });
        string before = Record(later);
        Assert.True(ItemWorldPoe2.PutOn(later, amulet.TypeHash, Poe2Equipment.AmuletRow, 1));
        Assert.NotEqual(before, Record(later));
        Assert.Equal(Record(With(echo, amulet)), Record(later));
    }

    // The uses that an actor makes of an attack in the first slot with Echo in hand: when each starts, and when its hits land and what they take.
    // How long Reflection is cast: a second, twelve in client 1.0.1.
    static double Summons => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "ReflectionPlayer").Effect.CastMs / 1000.0;

    static List<(double Start, List<(double At, int Damage)> Hits)> Uses(string effect, bool copy, int level = 10, int armour = 0)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
        int x = copy ? 214 : 203;
        var s = ItemWorldPoe2.World([Worn("Echo of Kalandra", 90)], CharacterClass.Sorceress,
            ItemWorldPoe2.Dummies(new(60, 1000, 0, 0, 0, 0, armour), (x, 200)), gems: [new SavedGem(gem.Hash, level, 0)], roll: 0.5);
        s.Arrange("mana", 0.01, "on");
        s.Handle(PresetWorldPoe2.UseOn(copy ? Own : InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), x, 200), 1);
        if (copy) s.Handle(Convert.FromHexString("01AC00"), 1.02);
        var uses = new List<(double, List<(double, int)>)>();
        if (!copy) uses.Add((1, []));
        for (double t = 1.001, end = copy ? 6 + Summons : 7; t < end; t += 1 / 1000.0)
        {
            int before = s.MonsterLife(0);
            var sent = s.Tick(t);
            if ((copy ? s.ReflectionId : s.PlayerId) is not uint actor) continue;
            if (sent.Any(m => Convert.ToHexString(m).StartsWith($"{InstanceSkillsPoe2.ActionStartedId:X4}{actor:X8}"))) uses.Add((t, []));
            if (s.MonsterLife(0) < before && uses.Count > 0) uses[^1].Item2.Add((t, before - s.MonsterLife(0)));
        }
        return uses;
    }

    // Both have three strikes with a two-handed sword (player-clips.json), each with its own set's speed and contact. Perforate: 150% faster,
    // then 15% slower, contacts at 265 of 500, 106 of 200 and 309 of 583 ms. Haemorrhage: the final one 25% slower, 355 of 667, 247 of 666, and
    // 340 of 666 ms in the clip for a final strike of 0.6 to 0.765 s, which this sword's takes (406 of 917 is a slower one's).
    // The further sets name no share of the damage of their own, so each strike has the main set's (gems.json).
    [Theory]
    [InlineData("PerforatePlayer", 0.4, 1 / 0.85, 265 / 500.0, 106 / 200.0, 309 / 583.0)]
    [InlineData("HaemorrhagePlayer", 1.0, 1 / 0.75, 355 / 667.0, 247 / 666.0, 340 / 666.0)]
    public void The_copy_plays_the_strikes_of_a_sequence_as_the_owner_does(string effect, double second, double final, params double[] contacts)
    {
        if (Off) return;
        var copy = Uses(effect, copy: true);
        Assert.True(copy.Count >= 5, $"{copy.Count} uses");
        double Lasts(int k) => copy[k + 1].Start - copy[k].Start;
        Assert.InRange(Lasts(1) / Lasts(0), second * 0.97, second * 1.03);
        Assert.InRange(Lasts(2) / Lasts(0), final * 0.97, final * 1.03);
        Assert.InRange(Lasts(3) / Lasts(0), 0.97, 1.03);
        for (int k = 0; k < 3; k++)
        {
            var (at, damage) = Assert.Single(copy[k].Hits);
            Assert.InRange((at - copy[k].Start) / Lasts(k), contacts[k] - 0.012, contacts[k] + 0.012);
            Assert.InRange(damage, copy[0].Hits[0].Damage - 1, copy[0].Hits[0].Damage + 1);
        }
    }

    // Charged Slash converts 75% of its physical damage to lightning, which armour does not lower; Engage converts none, so it shows what
    // the armour leaves (its reduction at the cap for both).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_copys_hit_has_the_skills_conversion_and_meets_the_armour(int level)
    {
        if (Off) return;
        double Left(string effect) => (double)Uses(effect, true, level, 1_000_000_000)[0].Hits[0].Damage / Uses(effect, true, level)[0].Hits[0].Damage;
        double physical = Left("EngagePlayer");
        Assert.InRange(physical, 0.2, 0.3);     // at most 75% off (MonsterMaxPhysicalReduction)
        Assert.InRange(Left("ChargedSlashPlayer"), 0.75 + 0.25 * physical - 0.01, 0.75 + 0.25 * physical + 0.01);
    }

    // The amulet that holds the sword's requirements up comes off while the copy stands: the skill and the copy go.
    [Fact]
    public void Reflection_goes_when_its_swords_requirements_are_lost_in_play()
    {
        if (Off) return;
        var s = ItemWorldPoe2.World([Worn("Echo of Kalandra", 90), Worn("Astramentis", 90)], CharacterClass.Sorceress,    // +100 to all Attributes
            ItemWorldPoe2.Dummies(null, (230, 200)), requirements: true);
        s.Handle(PresetWorldPoe2.UseOn(Own, s.MonsterId(0), 230, 200), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.02);
        double up = 2 + Summons;
        for (double t = 1.03; t < up; t += 1 / 60.0) s.Tick(t);
        Assert.NotNull(s.ReflectionId);
        Assert.Contains(s.PlayerSkills, k => k.Id == Own);
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.AmuletRow, up);
        s.Tick(up + 0.1);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == Own);
        Assert.Null(s.ReflectionId);
    }

    // What a weapon triggers and no client has been sent from it: nothing until it is opened.
    [Fact]
    public void A_triggered_skill_no_client_has_seen_is_withheld_until_opened()
    {
        if (Off) return;
        uint embers = InstanceSessionPoe2.ItemSkillId(Array.FindIndex(InstanceSessionPoe2.ItemSkills.All, k => k.Effect == "UniqueDuskVigilTriggeredBlazingClusterPlayer"));
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("-all");
        Assert.DoesNotContain(World(Worn("Dusk Vigil", 90)).PlayerSkills, k => k.Id == embers);
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("all");
        Assert.Contains(World(Worn("Dusk Vigil", 90)).PlayerSkills, k => k.Id == embers);
        Assert.All(InstanceSessionPoe2.ItemSkills.All, k => Assert.Contains(k.Effect, InstanceSessionPoe2.ItemSkillsUnseen));
    }

    // "Strength can satisfy other Attribute Requirements of Melee Weapons and Melee Skills".
    [Fact]
    public void Jarngreipr_lets_strength_carry_a_melee_gem_but_no_other()
    {
        if (Off) return;
        var gloves = Worn("Jarngreipr", 90);
        InstanceSessionPoe2 With(params SavedItem[] items) => ItemWorldPoe2.World(items, CharacterClass.Warrior, requirements: true);
        InstanceSessionPoe2 bare = With(), worn = With(gloves);
        int Levels(InstanceSessionPoe2 s, Poe2Gems.Gem gem) => Enumerable.Range(1, 20).Count(level => (bool)WornStats.Call(s, "MeetsGemRequirements", gem, level)!);
        Poe2Gems.Gem Dexterous(bool melee) => PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SkillKind && g.Dexterity == 100 && g.Effect.Is("Melee") == melee && g.Effect.Is("Attack"));
        Assert.True(Levels(worn, Dexterous(melee: true)) > Levels(bare, Dexterous(melee: true)));
        Assert.Equal(Levels(bare, Dexterous(melee: false)), Levels(worn, Dexterous(melee: false)));
    }

    [Theory]
    [InlineData("Hand of Weeping Black")]
    [InlineData("The Dark Defiler")]
    public void Two_skeletal_warriors_fight_as_long_as_the_sceptre_is_worn(string unique)
    {
        if (Off) return;
        var s = World(Worn(unique, 90));
        s.BonusSpirit = 1000;
        for (double t = 0.1; t < 9; t += 1 / 60.0) s.Tick(t);
        Assert.Equal(2, s.MinionsOf(Own).Count);
        Assert.True(s.MonsterLife(0) + (long)s.MonsterLife(1) < 200_000_000);
        var none = World(Worn("Adonia's Ego", 90));
        for (double t = 0.1; t < 9; t += 1 / 60.0) none.Tick(t);
        Assert.Equal((0, 200_000_000L), (none.MinionsOf(Own).Count, none.MonsterLife(0) + (long)none.MonsterLife(1)));
    }

    [Fact]
    public void Serles_grit_builds_its_runic_plates()
    {
        if (Off) return;
        var item = Worn("Serle's Grit", 90);
        uint skill = InstanceSessionPoe2.ModSkillId(ItemWorldPoe2.RowOf(ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.ByName("Serle's Grit")!.Base]));
        int Plates(double seconds)
        {
            var s = World(item);
            s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 203, 200), 1);
            double at = 1;
            for (; at < 1 + seconds; at += 1 / 60.0) s.Tick(at);
            s.Handle(Convert.FromHexString("01AC00"), at);
            for (double t = at + 0.05; t < at + 2; t += 1 / 30.0) s.Tick(t);
            return s.RunicPlates;
        }
        Assert.Equal([0, 2, 4], new[] { 1.0, 2.3, 4.6 }.Select(Plates));
    }

    // Only the hits: what else these skills' texts say is not all built (InstanceSessionPoe2.ItemAttacks).
    [Theory]
    [InlineData("Agnar", "FangsOfAgnarDividePlayer")]
    [InlineData("Atziri's Contempt", "ShatteringSpitePlayer")]
    [InlineData("Belmund's Bane", "BatwingBrumePlayer")]
    [InlineData("Benevolence", "TearThroughRealityPlayer")]
    [InlineData("Elysium", "SiegeOfSandsPlayer")]
    [InlineData("Fairgraves' Curse", "PhantasmalArrowPlayer")]
    [InlineData("Fury of the King", "MoltenCrashPlayer")]
    [InlineData("Makoto", "PerfectDrawPlayer")]
    [InlineData("Oro's Sacrifice", "InfernalStepPlayer")]
    [InlineData("Riptide", "TasaliosChargePlayer")]
    [InlineData("Shiversting", "ArcticCyclonePlayer")]
    [InlineData("The Flame of Hope", "BlazingVortexPlayer")]
    [InlineData("The Ordained", "RighteousDescentPlayer")]
    [InlineData("Windripper", "PerfectSquallPlayer")]
    [InlineData("Zalatl's Ire", "StormhuntPlayer")]
    public void An_attack_of_a_modifier_hits_as_its_gem_once_it_is_opened(string unique, string effect)
    {
        if (Off) return;
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("-all");
        Assert.DoesNotContain(World(Worn(unique, 90)).PlayerSkills, k => k.Id == OnMainHand);
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(effect);
        foreach (int itemLevel in new[] { 1, 90 }) SameAsTheGem(unique, effect, OnMainHand, itemLevel);
    }
}
