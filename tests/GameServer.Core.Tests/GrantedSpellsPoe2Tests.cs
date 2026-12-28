using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The spells that unique gloves grant, used from the worn item at the first level an item gives and at level 20 (item level 90):
/// Candlemaker's Incinerate of Candlemaker and Untether of The Master's Reach.</summary>
[Collection(SharedState.Name)]
public class GrantedSpellsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    const int Full = 100_000_000;
    const string Incinerate = "CandlemakersIncineratePlayer", Untether = "AbyssalLivingBomb";
    static readonly uint Skill = InstanceSessionPoe2.ModSkillId(Poe2Equipment.GlovesRow);

    // The gloves with the line that grants the skill and no other; nothing is critical.
    static InstanceSessionPoe2 Wearing(string unique, string effect, int itemLevel, params (int, int)[] cells)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(effect);
        var own = ItemWorldPoe2.Uniques.ByName(unique)!;
        var grant = own.Mods.Single(m => ItemWorldPoe2.ModSkills.Of(m.Hash)?.Effect == effect);
        var gloves = ItemWorldPoe2.Item(ItemWorldPoe2.Types[own.Base], [new SavedMod(grant.Hash, [.. grant.Stats.Select(x => x.Max)])], unique: true, word: own.Word)
            with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.GlovesRow) };
        var s = ItemWorldPoe2.World([gloves], CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, cells), roll: 0.5);
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        return s;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 60.0) s.Tick(t); }

    static int Lost(InstanceSessionPoe2 s, int i) => Full - s.MonsterLife(i);

    static (int Min, int Max) Damage(string effect, int level, string type) =>
        PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).At(level)!.Combat!.Sets![0].Damage[type];

    // "Gains 1 Stage every 0.25 seconds while Channelling", "30% more Damage per Stage", "8 maximum Stages".
    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void The_flames_of_Candlemaker_grow_with_each_stage(int itemLevel, int level)
    {
        if (Off) return;
        var (min, max) = Damage(Incinerate, level, "fire");
        var s = Wearing("Candlemaker", Incinerate, itemLevel, (220, 200), (265, 200));
        s.Handle(PresetWorldPoe2.UseAt(Skill, 20, 0), 1);
        var hits = new List<(double At, int Damage)>();
        for (double t = 1; t < 4.5; t += 1 / 60.0)
        {
            int before = s.MonsterLife(0);
            s.Tick(t);
            if (before - s.MonsterLife(0) is var lost && lost >= min) hits.Add((t, lost));
        }
        s.Handle(Convert.FromHexString("01AC00"), 4.5);
        string all = string.Join(' ', hits);
        Assert.True(hits.Count >= 10, all);
        Assert.True(hits[0].Damage <= max * 1.3 * 1.1, all);
        Assert.InRange(hits[^1].Damage, min * 3.4, max * 3.4 * 1.1);
        Assert.InRange(hits[^1].Damage / (double)hits[^3].Damage, 0.95, 1.05);          // no ninth stage
        foreach (var (at, damage) in hits)
            Assert.InRange(damage / (double)hits[^1].Damage, (1 + 0.3 * Math.Clamp(Math.Floor((at - 1) / 0.25) - 1, 0, 8)) / 3.4 * 0.93,
                (1 + 0.3 * Math.Clamp(Math.Floor((at - 1) / 0.25), 0, 8)) / 3.4 * 1.07);
        Assert.Equal(0, Lost(s, 1));                                     // 45 units are 41.4 cells
    }

    // "Consumes a Fire Infusion every 8 seconds while Channelling to remain Infused", "Fire Infusion grants 100% more Cone Length",
    // "... grants a Cone that applies Exposure" (30 %).
    [Fact]
    public void A_fire_infusion_doubles_the_flames_and_exposes()
    {
        if (Off) return;
        string seen = "";
        (InstanceSessionPoe2 S, int AtEight, int Late) Burn(int infusions)
        {
            var s = Wearing("Candlemaker", Incinerate, 1, (220, 200), (265, 200), (300, 200));
            if (infusions > 0) _ = s.GainInfusion(InfusionPoe2.Fire, infusions, 0.9).Count();
            s.Handle(PresetWorldPoe2.UseAt(Skill, 20, 0), 1);
            for (double t = 1; t < 8.5; t += 0.5)
            {
                Run(s, t, t + 0.5);
                seen += $"{infusions}@{t + 0.5}: {string.Join(' ', Enumerable.Range(0, 3).Select(i => $"{s.MonsterCell(i, t + 0.5)} {Lost(s, i)}"))} fire {s.Infusions(InfusionPoe2.Fire)}; ";
            }
            int eight = Lost(s, 1);
            Run(s, 8.5, 11);
            int from = Lost(s, 1);
            Run(s, 11, 12.5);
            return (s, eight, Lost(s, 1) - from);
        }
        var plain = Burn(0);
        Assert.True((plain.AtEight, plain.Late) == (0, 0), seen);
        Assert.Equal(0, plain.S.MonsterExposure(0, Poe2DamageType.Fire, 12.4));

        var one = Burn(1);
        Assert.True(one.AtEight > 0);
        Assert.Equal((0, 0), (one.Late, one.S.Infusions(InfusionPoe2.Fire)));

        var three = Burn(3);
        Assert.True(three.Late > 0);
        Assert.Equal(1, three.S.Infusions(InfusionPoe2.Fire));
        Assert.Equal(30, three.S.MonsterExposure(1, Poe2DamageType.Fire, 12.4));
        Assert.Equal(0, Lost(three.S, 2));                               // 90 units are 82.8 cells
    }

    // "Explodes after enemy is dealt damage equal to 100% of its Ailment Threshold", "Seed duration is 6 seconds", "Limit 5 active Seeds".
    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void The_seeds_of_Untether_wait_for_the_ailment_threshold(int itemLevel, int level)
    {
        if (Off) return;
        var (min, max) = Damage(Untether, level, "physical");
        // 21 units are 19.3 cells: the second monster is within them of the first, the third is not.
        InstanceSessionPoe2 Planted(int seeds, out double t)
        {
            var s = Wearing("The Master's Reach", Untether, itemLevel, (225, 200), (242, 200), (252, 200));
            t = 1;
            for (int n = 0; n < seeds; n++)
            {
                s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 225, 200), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
                Run(s, t + 0.01, t + 0.7);
                t += 0.7;
            }
            Assert.Equal(0, Lost(s, 1));
            return s;
        }
        var s = Planted(1, out double at);
        int enough = (int)Math.Ceiling(s.MonsterAilmentThreshold(0));
        _ = s.DamageMonsterQuietly(0, enough - 1, at).Count();
        Run(s, at, at + 0.2);
        Assert.Equal(0, Lost(s, 1));
        _ = s.DamageMonsterQuietly(0, 1, at + 0.2).Count();
        Run(s, at + 0.2, at + 0.4);
        int burst = Lost(s, 1);
        Assert.InRange(burst, min, max);
        Assert.Equal(0, Lost(s, 2));
        Assert.Equal(0, s.Infusions(InfusionPoe2.Fire));

        s = Planted(1, out at);                                          // 6 seconds after the cast it is gone
        Run(s, at, 7.9);
        _ = s.DamageMonsterQuietly(0, enough, 7.9).Count();
        Run(s, 7.9, 8.2);
        Assert.Equal(0, Lost(s, 1));

        s = Planted(6, out at);                                          // the sixth takes the place of the first
        _ = s.DamageMonsterQuietly(0, enough, at).Count();
        Run(s, at, at + 0.3);
        Assert.InRange(Lost(s, 1), 5 * burst - 5, 5 * burst + 5);
    }
}
