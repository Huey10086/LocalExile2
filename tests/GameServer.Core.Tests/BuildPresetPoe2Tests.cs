using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The characters the tests are built from (Data/Presets, SceneSetupPoe2.Preset.cs) and the gem rules a level 88 character needs.</summary>
[Collection(SharedState.Name)]      // its second builds switch the uniques on for the whole process
public class BuildPresetPoe2Tests
{
    [Fact]
    public void The_preset_is_saved_whole_and_loads_again()
    {
        if (!PresetWorldPoe2.Ready) return;
        var saved = PresetWorldPoe2.Default;
        Assert.DoesNotContain("no passive node", saved.Text);
        Assert.DoesNotContain("no gem", saved.Text);
        Assert.DoesNotContain("cannot be worn", saved.Text);
        Assert.DoesNotContain("not connected", saved.Text);
        Assert.DoesNotContain("points spent than", saved.Text);
        Assert.DoesNotContain("Mirage Deadeye:", saved.Text);   // its supports support the meta gem or the arrow in it
        Assert.Equal(118, saved.Passives.Count);   // the 117 nodes and the ascendancy's own entry
        var sheet = Sheet(PresetWorldPoe2.InWorld(100));
        // Path of Building's sheet of the same build has 2791 life, with the boots' two Greater Body Runes at 75 each: it leaves out
        // the boots' "60% increased effect of Socketed Augment Items", which the client counts (0x142910fd0): 45 more each.
        Assert.InRange(sheet.GetProperty("life").GetInt32(), 2791 + 90 - 10, 2791 + 90 + 10);
        Assert.Equal(100, sheet.GetProperty("spirit").GetInt32());   // the campaign's, the build reserves 90
        var arrow = sheet.GetProperty("skills").EnumerateArray().First(s => s.GetProperty("name").GetString() == "Lightning Arrow");
        Assert.Contains(Poe2SkillKinds.AttackTag, PresetWorldPoe2.Gems.Tags(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Lightning Arrow")));
        Assert.Equal(27, arrow.GetProperty("level").GetInt32());     // 19 + 6 projectile + 2 attack levels of the gear
        Assert.Equal(5, arrow.GetProperty("supports").GetArrayLength());
    }

    static bool InBag(GameServer.Core.Accounts.SavedItem i) => i.InventoryId == InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.MainInventoryRow);
    static string Worn(PresetWorldPoe2.Saved s) => string.Join(" ", s.Items.Where(i => !InBag(i)).Select(i => $"{i.InventoryId}:{i.X}:{i.TypeHash}").Order());
    static string BotPreset(string name) => File.ReadAllText(Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data", "Presets", name + ".json"));

    static void WithUniques(Action test)
    {
        if (!PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100) return;
        var before = (Poe2Uniques.Current, Poe2ModSkills.Current, Poe2UniqueJewels.Current);
        (Poe2Uniques.Current, Poe2ModSkills.Current, Poe2UniqueJewels.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills, Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json")));
        try { test(); }
        finally { (Poe2Uniques.Current, Poe2ModSkills.Current, Poe2UniqueJewels.Current) = before; }
    }

    [Fact]
    public void A_preset_with_a_wrong_part_names_it()
    {
        Assert.Throws<JsonException>(() => Poe2BuildPreset.Parse("{"));
        if (!PresetWorldPoe2.Ready) return;
        string json = """{"name":"x","class":"Ranger","level":2,"nodes":[{"id":65001,"name":"Nowhere"}],"skills":[{"gems":[{"gem":"Nothing","name":"Nothing","level":1}]}]}""";
        string text = PresetWorldPoe2.Build(json).Text;
        Assert.Contains("no passive node 65001 Nowhere", text);
        Assert.Contains("no gem Nothing", text);
    }

    [Theory]
    [InlineData(new[] { 11, 14, 5, 2 }, 8)]     // a lightning projectile attack
    [InlineData(new[] { 11, 14, 8 }, 2)]        // a melee attack
    [InlineData(new[] { 12, 4, 5 }, 6)]         // a projectile spell
    public void Gear_adds_levels_to_the_gems_whose_tags_it_names(int[] tags, int levels)
    {
        if (!GameServer.Core.Protocol.Poe2Build.Is100) return;
        var stats = new Dictionary<string, int> { ["attack_skill_gem_level_+"] = 2, ["projectile_skill_gem_level_+"] = 6, ["minion_skill_gem_level_+"] = 4 };
        Assert.Equal(levels, Poe2SkillKinds.GemLevelsAdded(stats, tags));
    }

    [Fact]
    public void A_socketed_gem_keeps_its_level_and_its_fifth_socket_in_the_save()
    {
        foreach (int level in new[] { 1, 15, 16, 19, 40 })
            Assert.Equal((526, level, 14, 4), Poe2Gems.DecodeSupport(Poe2Gems.EncodeSupport(526, level, 14, 4)));
    }

    [Fact]
    public void An_attack_gem_deals_the_damage_the_tree_and_the_gear_give_it()
    {
        if (!PresetWorldPoe2.Ready) return;
        int Dealt(bool withStats)
        {
            var session = PresetWorldPoe2.InWorld(1_000_000, (215, 200));
            session.OffenceCalc = withStats;
            session.Handle(PresetWorldPoe2.UseOn(PresetWorldPoe2.Skill("Lightning Arrow"), session.MonsterId(0), 215, 200), 1);
            // The first thing that happens to it: before any ailment or a second use.
            for (double t = 1; t < 3; t += 0.02)
            {
                session.Tick(t);
                if (session.MonsterLife(0) is { } life && life < 1_000_000) return 1_000_000 - life;
            }
            return 0;
        }
        int whole = Dealt(true), weapon = Dealt(false);
        Assert.True(weapon > 0);
        Assert.True(whole > 3 * weapon, $"{whole} with the tree and the gear, {weapon} with the bow alone");
        // The bow's elements stay what they are, and the gem converts 80 % of its physical damage.
        var damage = Sheet(PresetWorldPoe2.InWorld(100)).GetProperty("skills").EnumerateArray()
            .First(s => s.GetProperty("name").GetString() == "Lightning Arrow").GetProperty("damage").ToString();
        foreach (string type in new[] { "Lightning", "Fire", "Cold", "Physical" }) Assert.Contains(type, damage);
    }

    // A found bow of physical damage alone, no passive and no other item that changes a skill: what a new character enters with.
    [Fact]
    public void A_gems_supports_count_from_the_moment_the_character_enters()
    {
        if (!PresetWorldPoe2.Ready || !Protocol.Poe2Build.Is100) return;
        string Damage(string supports)
        {
            var session = PresetWorldPoe2.Made(DamageOrderPoe2Tests.Archer(27, DamageOrderPoe2Tests.Mod(49237, 11, 15), supports: supports), 88).Session;
            var record = session.PlayerObject.Skills!.First(s => s.Id == InstanceGemsPoe2.GemSkillId(0));
            Assert.Contains(record.Stats!, s => s.Key == InstanceGemsPoe2.ManaCostStat && s.Value > 0);
            return Sheet(session).GetProperty("skills").EnumerateArray().First(s => s.GetProperty("name").GetString() == "Lightning Arrow").GetProperty("damage").ToString();
        }
        string plain = Damage(""), fire = Damage(""",{"gem":"Metadata/Items/Gems/SupportGemFireInfusion","name":"Fire Attunement","skill":"SupportAddedFireDamagePlayer","level":1}""");
        Assert.DoesNotContain("Fire", plain);
        Assert.Contains("Fire", fire);
    }

    internal static JsonElement Sheet(InstanceSessionPoe2 session) =>
        JsonSerializer.SerializeToElement(session.Arrange("sheet", 1).Result.Data);
}
