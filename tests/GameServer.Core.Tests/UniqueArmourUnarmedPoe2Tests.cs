using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.UniqueArmourHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>Bare hands with Facebreaker's and Thunderfist's lines, and those of the hand wraps made of them
/// (InstanceSessionPoe2.UniqueArmourUnarmed.cs). The amounts are those of the client's calculators (scripts/re/poe2/client_calc.py).</summary>
[Collection(SharedState.Name)]
public class UniqueArmourUnarmedPoe2Tests : SharedState
{
    const uint Punch = Poe2StartingSkills.PunchId;
    const string Mace = "RollingSlamPlayer", Bow = "LightningArrowPlayer";

    internal static InstanceSessionPoe2 World(SavedItem? gloves = null, string? gem = null, ushort? node = null, string? weapon = null, params (string, int)[] stats)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var s = ItemWorldPoe2.World(gloves is null ? [] : [gloves with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.GlovesRow) }],
            monsters: ItemWorldPoe2.Dummies(null, (205, 200)), gems: gem is null ? null : [new SavedGem(PlayerStatBenchPoe2.GemOf(gem).Hash, 1, 0)], node: node);
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        if (weapon is not null) s.Arrange("wear", 0.01, weapon);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.9);
        return s;
    }

    // The life the first hit of one use takes, every roll at its highest and none critical.
    internal static double Now;   // when Hit saw it
    internal static int Hit(InstanceSessionPoe2 s, uint skill)
    {
        int life = s.MonsterLife(0);
        var c = s.MonsterCell(0, 1);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), c.X, c.Y), 1);
        for (double t = 1; t < 5 && s.MonsterLife(0) == life; t += 1 / 30.0) s.Tick(Now = t);
        return life - s.MonsterLife(0);
    }

    static int Attribute(InstanceSessionPoe2 s, string name) => s.CombatStats(1) is var _ ? (int)typeof(Poe2CharacterStats.Sheet).GetProperty(name)!.GetValue(WornStats.Call(s, "CurrentSheet"))! : 0;
    internal static int Of(InstanceSessionPoe2 s, uint skill, uint key) => s.PlayerSkills.Single(r => r.Id == skill).Stats!.FirstOrDefault(x => x.Key == key).Value;

    static SavedItem Facebreaker()
    {
        var unique = ItemWorldPoe2.Uniques.All.Single(u => u.Name == "Facebreaker");
        return UniquesArmourPoe2Tests.Made(unique, ItemWorldPoe2.Types[unique.Base], 0);
    }

    static void Break(InstanceSessionPoe2 s, params string[] flags)
    {
        WornStats.Set(s, "_quests", new Poe2Quests([], []) { BrokenFaceFlags = new HashSet<string> { "One", "Two" } });
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "SetQuestFlags", (IEnumerable<string>)flags)!).ToList();
    }

    [Fact]
    public void Lightning_and_cold_damage_is_added_to_unarmed_melee_hits()
    {
        if (Off) return;
        int plain = Hit(World(), Punch);
        Assert.Equal(PlainAttackPoe2.Of(8), plain);   // the Warrior's fists: 2 to 8, times what Punch deals of it
        foreach (string type in new[] { "lightning", "cold" })
        {
            (string, int)[] stats = [($"attack_minimum_added_melee_{type}_damage_while_unarmed", 1), ($"attack_maximum_added_melee_{type}_damage_while_unarmed", 100)];
            Assert.Equal(PlainAttackPoe2.Of(8) + PlainAttackPoe2.Of(100), Hit(World(stats: stats), Punch));
            string mace = PlayerStatBenchPoe2.BaseOf(5);
            Assert.Equal(Hit(World(weapon: mace), Poe2StartingSkills.WeaponAttackId), Hit(World(weapon: mace, stats: stats), Poe2StartingSkills.WeaponAttackId));
        }
    }

    [Fact]
    public void Critical_chance_is_added_to_unarmed_melee_attacks_before_the_increases()
    {
        if (Off) return;
        const string stat = "base_melee_critical_strike_chance_while_unarmed_%";
        double Chance(string? weapon, params (string, int)[] stats) => World(weapon: weapon, stats: stats).PlayerAttackCriticalChance(weapon is null ? Punch : Poe2StartingSkills.WeaponAttackId, 1);
        Assert.Equal(5, Chance(null), 6);
        Assert.Equal(6.1, Chance(null, (stat, 110)), 6);
        Assert.Equal(12.2, Chance(null, (stat, 110), ("critical_strike_chance_+%", 100)), 6);
        string mace = PlayerStatBenchPoe2.BaseOf(5);
        Assert.Equal(Chance(mace), Chance(mace, (stat, 110)), 6);
    }

    // 9992 added: 10000 with the fists' 8, so that a percent is a hundred.
    static readonly (string, int)[] Even = [("attack_minimum_added_physical_damage", 9992), ("attack_maximum_added_physical_damage", 9992)];

    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    public void Unarmed_damage_grows_with_strength(int per)
    {
        if (Off) return;
        const string stat = "unique_facebreaker_unarmed_attack_damage_+1%_final_per_X_strength";
        var s = World(stats: [.. Even, (stat, per)]);
        int strength = Attribute(s, "Strength");
        Assert.True(strength >= 2 * per);
        Assert.Equal(PlainAttackPoe2.Of(10000), Hit(World(stats: Even), Punch));
        Assert.Equal(PlainAttackPoe2.Of(10000 + 100 * (strength / per)), Hit(s, Punch));
        string mace = PlayerStatBenchPoe2.BaseOf(5);
        Assert.Equal(Hit(World(weapon: mace, stats: Even), Poe2StartingSkills.WeaponAttackId), Hit(World(weapon: mace, stats: [.. Even, (stat, per)]), Poe2StartingSkills.WeaponAttackId));
    }

    [Fact]
    public void Unarmed_damage_is_gained_as_fire_by_intelligence()
    {
        if (Off) return;
        const string stat = "non_skill_unarmed_damage_to_gain_as_fire_1%_per_X_intelligence";
        var mod = ItemWorldPoe2.Mods.ById("Intelligence8")!;
        var s = World(ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Gloves"), [new(mod.Hash, [mod.Stats[0].Max])]), stats: [.. Even, (stat, 5)]);
        int intelligence = Attribute(s, "Intelligence");
        Assert.True(intelligence > 30);
        Assert.Equal(PlainAttackPoe2.Of(10000) + PlainAttackPoe2.Of(100 * (intelligence / 5)), Hit(s, Punch));
        string mace = PlayerStatBenchPoe2.BaseOf(5);
        Assert.Equal(Hit(World(weapon: mace, stats: Even), Poe2StartingSkills.WeaponAttackId), Hit(World(weapon: mace, stats: [.. Even, (stat, 5)]), Poe2StartingSkills.WeaponAttackId));
    }

    [Fact]
    public void Facebreaker_has_its_own_damage_and_more_for_each_broken_face()
    {
        if (Off) return;
        var s = World(Facebreaker());
        (int, int) Range() => (Of(s, Punch, Poe2StartingSkills.MainHandMinimumTotalDamage), Of(s, Punch, Poe2StartingSkills.MainHandMaximumTotalDamage));
        double more = 1 + Attribute(s, "Strength") / 5 / 100.0;
        Assert.Equal((8, 12), Range());
        Assert.Equal(PlainAttackPoe2.Of(12 * more), Hit(s, Punch), 1.0);
        Break(s, "One", "Other");
        Assert.Equal((11, 16), Range());
        Break(s, "Two");
        Assert.Equal((14, 20), Range());
        // Taken off, the fists again.
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.GlovesRow, 2);
        Assert.Equal((2, 8), Range());
    }

    [Fact]
    public void Facebreaker_lets_bare_hands_use_mace_attacks_with_its_damage()
    {
        if (Off) return;
        uint slam = InstanceGemsPoe2.GemSkillId(0);
        Assert.Equal(0, Hit(World(gem: Mace), slam));
        var s = World(Facebreaker(), Mace);
        Assert.True(Hit(s, slam) > 0);
        // The same skill with the same damage as Punch's hand, twice as much with twice the range's end.
        double one = Hit(World(Facebreaker(), Mace), slam);
        var two = World(Facebreaker(), Mace);
        WornStats.Set(two, "_quests", new Poe2Quests([], []) { BrokenFaceFlags = new HashSet<string> { "One", "Two", "Three" } });
        _ = ((IEnumerable<byte[]>)WornStats.Call(two, "SetQuestFlags", (IEnumerable<string>)["One", "Two", "Three"])!).ToList();
        Assert.InRange(Hit(two, slam), 2 * one - 2, 2 * one + 2);   // 12 and 12 + 3 x 4
        // A bow's attack is still refused, and so is a mace's with a shield in hand.
        Assert.Equal(0, Hit(World(Facebreaker(), Bow), slam));
        var shield = World(Facebreaker(), Mace);
        Assert.NotNull(WornStats.Call(shield, "FacebreakerDamage"));
        shield.Arrange("wear", 1, PlayerStatBenchPoe2.BaseOf("TowerShield"));
        Assert.Null(WornStats.Call(shield, "FacebreakerDamage"));
        // The client greys the skill by this stat of the player's (0x14229cab0).
        Assert.Contains(((PlayerObjectPoe2)SkillsEastWorldPoe2.Field(s, "_player")!).Stats!, x => x.Key == 0x6277u && x.Value == 1);
    }

    [Fact]
    public void Unarmed_strikes_reach_further()
    {
        if (Off) return;

        var s = World(Facebreaker());
        Assert.Equal(8 + 3, Of(s, Punch, Poe2StartingSkills.MainHandMaximumAttackDistance));
        Assert.Equal(8, Of(World(), Punch, Poe2StartingSkills.MainHandMaximumAttackDistance));
        Assert.Equal(8 + 3, Of(World(Facebreaker(), Mace), InstanceGemsPoe2.GemSkillId(0), Poe2StartingSkills.MainHandMaximumAttackDistance));
    }

    [Fact]
    public void Facebreaker_as_hand_wraps_deals_fire_damage()
    {
        if (Off) return;
        var s = World(Facebreaker(), node: ItemWorldPoe2.WayOfTheStonefist);
        var fire = InstanceGemsPoe2.DamageKeys[DamageType.Fire];
        Assert.Equal((9, 14, 0), (Of(s, Punch, fire.Min), Of(s, Punch, fire.Max), Of(s, Punch, Poe2StartingSkills.MainHandMaximumPhysicalDamage)));
        Break(s, "One");
        Assert.Equal((12, 19), (Of(s, Punch, fire.Min), Of(s, Punch, fire.Max)));
        Assert.True(Hit(s, Punch) >= 19);
    }

    [Fact]
    public void Broken_faces_are_the_bosses_flags_of_the_quest_table()
    {
        if (Off) return;
        var quests = Poe2Quests.Load(ItemWorldPoe2.Table("quests.json"));
        Assert.Equal(64, quests.BrokenFaceFlags.Count);
        Assert.Equal(2, quests.BrokenFaces(["MillerDefeated", "Act5BossDefeated", "MillerSeen"]));
    }
}
