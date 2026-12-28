using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The supports of persistent buffs that give the player a stat while the skill is on, with the real gem data
/// (InstanceSessionPoe2.SupportBuffs.cs).</summary>
public class PersistentSupportsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static uint Hash(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name).Hash;

    // Heralds in the first slots, each with a support or none.
    static InstanceSessionPoe2 With(params (string Herald, string? Support)[] skills)
    {
        List<SavedGem> gems = [];
        for (int slot = 0; slot < skills.Length; slot++)
        {
            gems.Add(new(Hash(skills[slot].Herald), 1, slot));
            if (skills[slot].Support is { } support) gems.Add(new(Hash(support), 1, slot, 0));
        }
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, []);
        s.CombatRules = true;
        s.Tick(0.1);
        return s;
    }

    [Theory]
    [InlineData("Precision I", "accuracy_rating_+%", 30)]
    [InlineData("Precision II", "accuracy_rating_+%", 50)]
    [InlineData("Clarity I", "mana_regeneration_rate_+%", 30)]
    [InlineData("Clarity II", "mana_regeneration_rate_+%", 50)]
    [InlineData("Vitality I", "life_regeneration_rate_per_minute_%", 60)]
    [InlineData("Vitality II", "life_regeneration_rate_per_minute_%", 120)]
    [InlineData("Herbalism II", "flask_life_to_recover_+%", 50)]
    [InlineData("Cannibalism II", "recover_%_maximum_life_on_kill", 3)]
    [InlineData("Thornskin II", "thorns_damage_+%", 70)]
    [InlineData("Direstrike II", "attack_damage_+%_on_low_life", 70)]
    [InlineData("Herbalism I", "flask_life_to_recover_+%", 30)]
    [InlineData("Cannibalism I", "recover_%_maximum_life_on_kill", 2)]
    [InlineData("Thornskin I", "thorns_damage_+%", 40)]
    [InlineData("Direstrike I", "attack_damage_+%_on_low_life", 50)]
    [InlineData("Upwelling I", "minion_damage_+%_while_missing_mana", 30)]
    [InlineData("Warm Blooded", "freeze_duration_on_self_+%_final_from_warm_blooded", -50)]
    [InlineData("Cool Headed", "ignite_duration_on_self_+%_final_from_cool_headed", -50)]
    [InlineData("Strong Hearted", "shock_duration_on_self_+%_final_from_strong_hearted", -50)]
    public void Gives_the_player_its_stat_while_the_skill_is_on(string support, string stat, int value)
    {
        if (!Ready) return;
        int plain = With(("Herald of Ash", null)).PassiveStatBag().GetValueOrDefault(stat);
        var s = With(("Herald of Ash", support));
        Assert.Equal(plain + value, s.PassiveStatBag().GetValueOrDefault(stat));
        // The skill off: nothing.
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 205, 200), 0.2);
        for (double t = 0.2; t < 2; t += 0.05) s.Tick(t);
        Assert.Equal(plain, s.PassiveStatBag().GetValueOrDefault(stat));
        // What reads the player's stat has its own tests (accuracy, regeneration, flasks, kills, thorns); the ones with none before are below.
        if (support is not ("Direstrike I" or "Direstrike II" or "Upwelling I"))
            SupportProof.Of(support, [.. InstanceSessionPoe2.PersistentSupports.Where(p => p.Player == stat).Select(p => p.Support)]);
    }

    [Fact]
    public void Two_supported_skills_add_up()
    {
        if (!Ready) return;
        var s = With(("Herald of Ash", "Precision I"), ("Herald of Ice", "Precision II"));
        Assert.Equal(80, s.PassiveStatBag().GetValueOrDefault("accuracy_rating_+%"));
        Assert.Equal(1.8, s.PlayerAccuracy(0.1) / With(("Herald of Ash", null), ("Herald of Ice", null)).PlayerAccuracy(0.1), 2);
    }

    [Theory]
    [InlineData("Warm Blooded", "freeze")]
    [InlineData("Cool Headed", "ignite")]
    [InlineData("Strong Hearted", "shock")]
    public void Halves_its_ailment_on_the_player_and_no_other(string support, string ailment)
    {
        if (!Ready) return;
        var (plain, s) = (With(("Herald of Ash", null)), With(("Herald of Ash", support)));
        foreach (string other in new[] { "freeze", "ignite", "shock", "chill" })
            Assert.Equal((double)WornStats.Call(plain, "OnSelf", other, 4.0, 0.1)! * (other == ailment ? 0.5 : 1),
                (double)WornStats.Call(s, "OnSelf", other, 4.0, 0.1)!, 6);
    }

    [Theory]
    [InlineData(false, "Direstrike I", 1.51)]
    [InlineData(true, "Direstrike I", 1.51)]
    [InlineData(false, "Direstrike II", 1.71)]
    [InlineData(true, "Direstrike II", 1.71)]
    public void Direstrike_counts_only_on_low_life(bool low, string name, double most)
    {
        if (!Ready) return;
        double Dealt(string? support)
        {
            List<SavedGem> gems = [new(Hash("Armour Breaker"), 20, 0), new(Hash("Herald of Ash"), 1, 1)];
            if (support is not null) gems.Add(new(Hash(support), 1, 1, 0));
            var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
                new MonsterObjectPoe2(205, 200, 1_000_000, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [monster]);
            s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t))
                .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
            s.Arrange("mana", 0.01, "on");
            s.Tick(0.1);
            if (low) typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s, 100);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 0.2);
            s.Handle(Convert.FromHexString("01AC00"), 0.3);
            for (double t = 0.3; t < 2.5; t += 1 / 30.0) s.Tick(t);
            return 1_000_000 - s.MonsterLife(0);
        }
        double plain = Dealt(null);
        Assert.True(plain > 100, $"{plain}");
        double ratio = Dealt(name) / plain;
        // An increase, beside those she has: with none it would be 1.5 (I), 1.7 (II).
        if (low) Assert.InRange(ratio, most - 0.41, most); else Assert.Equal(1, ratio, 2);
        if (low) SupportProof.Of(name, "support_attack_damage_spirit_cost_attack_damage_+%_on_low_life");
    }

    [Fact]
    public void Every_stat_of_a_persistent_support_is_named_by_its_buff()
    {
        if (!Ready) return;
        var named = InstanceSessionPoe2.PersistentSupports.Select(s => s.Player).ToHashSet();
        var buffs = System.Text.Json.JsonDocument.Parse(File.ReadAllText(PresetWorldPoe2.Table("buffs.json"))).RootElement.GetProperty("rows").EnumerateArray()
            .Where(b => b.GetProperty("implementation").GetString() == "SupportPersistentBuff")
            .SelectMany(b => b.GetProperty("stats").EnumerateArray().Select(s => s.GetString()!)).ToHashSet();
        Assert.Subset(buffs, named);
        // Not built: Tangmazu's, Atmospheric Mana and Puppet Master.
        Assert.Equal(5, buffs.Except(named).Count());
    }
}
