using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Blood Sacrifice, used through the worn Viper's Pledge (InstanceSessionPoe2.BloodSacrament.cs).</summary>
[Collection(SharedState.Name)]
public class BloodSacrificePoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    const uint OnDagger = 0x80C00000;

    static InstanceSessionPoe2 Pledge(int itemLevel, bool grants, params (int X, int Y)[] at)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(grants ? "BloodSacrificePlayer" : "");
        var unique = ItemWorldPoe2.Uniques.ByName("Viper's Pledge")!;
        var type = ItemWorldPoe2.Types[unique.Base];
        var item = ItemWorldPoe2.Item(type, [new SavedMod(ItemWorldPoe2.ModSkills.All.Single(g => g.Effect == "BloodSacrificePlayer").Hash, [1]), ItemWorldPoe2.With(("base_maximum_life", 20_000))], unique: true, word: unique.Word)
            with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
        return ItemWorldPoe2.World([item], CharacterClass.Huntress, ItemWorldPoe2.Dummies(null, at), roll: 0.5);
    }

    static void Use(InstanceSessionPoe2 s, double at)
    {
        s.Handle(PresetWorldPoe2.UseOn(OnDagger, s.MonsterId(0), 205, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
    }

    [Theory]
    [Trait("Confirms", "BloodSacrificePlayer")]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Life_is_sacrificed_and_the_enemies_near_gain_corrupted_blood_each_second(int itemLevel, int level)
    {
        if (Off) return;
        var s = Pledge(itemLevel, true, (210, 200), (900, 900));
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "BloodSacrificePlayer");
        int percent = gem.At(level)!.Combat!.Sets![0].Stats["blood_sacrament_enemies_in_presence_gain_%_of_your_maximum_life_as_corrupted_blood_per_second"];
        int maximum = s.PlayerLife;
        Use(s, 1);
        double gained = 0, until = 0;
        int lowest = maximum;
        for (double t = 1.02; t < 4; t += 1 / 60.0)
        {
            s.Tick(t);
            lowest = Math.Min(lowest, s.PlayerLife);
            if (until == 0 && s.SacramentUntil > 0) until = s.SacramentUntil - t;
            if (s.SacramentUntil > 0 && gained == 0) gained = s.MonsterCorruptedBlood(0);
        }
        Assert.Equal(maximum - maximum * 25 / 100, lowest);
        Assert.Equal(8 + maximum * 25 / 100 / 100, until, 1);
        Assert.Equal(maximum * percent / 100.0, gained, 3);
        Assert.Equal(0, s.MonsterCorruptedBlood(1));
        for (double t = 4; t < 4 + until; t += 1 / 60.0) s.Tick(t);
        Assert.Equal(0, s.SacramentUntil);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Attack_hits_bleed_while_it_lasts(bool used)
    {
        if (Off) return;
        var s = Pledge(90, true, (205, 200));
        if (used) Use(s, 1);
        for (double t = 1.02; t < 3; t += 1 / 60.0) s.Tick(t);
        ItemWorldPoe2.Attack(s, 3);
        Assert.Equal(used, s.MonsterDots(0).Any(d => d.Key.Contains("bleed", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Without_the_switch_the_dagger_grants_nothing()
    {
        if (Off) return;
        Assert.DoesNotContain(Pledge(90, false, (205, 200)).PlayerSkills, k => k.Id == OnDagger);
    }
}
