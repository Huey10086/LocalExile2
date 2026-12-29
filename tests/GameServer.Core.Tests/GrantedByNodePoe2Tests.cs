using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The skills of ascendancy nodes whose numbers the tests of their own gems have (Trait "Confirms"): here the node on the real tree
/// gives the skill, and in play it does the same as the gem in a slot; without either there is nothing of it.</summary>
[Collection(SharedState.Name)]
public sealed class GrantedByNodePoe2Tests : SharedState
{
    // Game_POE2_BOSSES=1, as the server is played: some of the minions' types have a Preload.
    public GrantedByNodePoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;

    enum By { Node, Gem, Nothing }

    const ushort Bannerlord = 36189;
    const int Life = 100_000_000;
    static bool Ready => SpiritKitPoe2.Ready;
    static Poe2Gems.Gem Gem(string effect) => SpiritKitPoe2.Gem(effect);
    static uint SlotOf(By by) => InstanceGemsPoe2.GemSkillId(by == By.Node ? InstanceGemsPoe2.FirstAscendancySlot : (byte)2);
    static void Run(InstanceSessionPoe2 s, double from, double to) => SpiritKitPoe2.Run(s, from, to);
    static Poe2Monster Still(int x) => SpiritKitPoe2.Still(x, Life);

    // A level 90 character of the node's ascendancy, with a mace, `own` in slots 0 and 1, and the skill from the node alone or its gem in slot 2.
    static InstanceSessionPoe2 World(By by, int node, string effect, string? inner, string?[] own, params Poe2Monster[] monsters)
    {
        bool banner = PresetWorldPoe2.PassiveTree.Find((ushort)node) is null;
        ushort allocated = banner ? Bannerlord : (ushort)node;
        var pick = PresetWorldPoe2.PassiveTree.Ascendancies.First(a => a.Row == PresetWorldPoe2.PassiveTree.Find(allocated)!.Ascendancy);
        var @class = Enum.GetValues<CharacterClass>().First(c => Poe2Classes.Of(c).Index == pick.Character);
        List<int> passives = [Poe2Passives.EncodeAscendancy((byte)pick.ClassNo)];
        if (by == By.Node) passives.Add(Poe2Passives.Encode(allocated, banner ? (ushort)node : (ushort)0));
        List<SavedGem> gems = [.. own.Select((g, k) => (g, k)).Where(g => g.g is not null).Select(g => new SavedGem(Gem(g.g!).Hash, 20, (byte)g.k))];
        // With a socketed skill both are in the save, as it is played, and without the node the same save does nothing.
        byte slot = by == By.Gem ? (byte)2 : InstanceGemsPoe2.FirstAscendancySlot;
        if (by == By.Gem || inner is not null) gems.Add(new(Gem(effect).Hash, 20, slot));
        if (inner is not null) gems.Add(new(Gem(inner).Hash, 20, slot, Socket: 0));
        var s = PresetWorldPoe2.WithTree(@class, passives, 90, gems, monsters);
        s.CombatRules = true;
        s.GroundEffectsEnabled = true;
        s.BonusSpirit = 2000;
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.Arrange("wear", 0.01, SpiritKitPoe2.Mace);
        s.Arrange("mana", 0.01, "on");
        SpiritKitPoe2.Even(s);
        Run(s, 0.1, 1);
        return s;
    }

    // The node as its gem, and something that is not there without them.
    static void Same(Func<By, double[]> of)
    {
        double[] node = of(By.Node), gem = of(By.Gem), none = of(By.Nothing);
        string all = $"node {string.Join(", ", node)}; gem {string.Join(", ", gem)}; none {string.Join(", ", none)}";
        Assert.True(node.SequenceEqual(gem), all);
        Assert.False(node.SequenceEqual(none), all);
    }

    // The first monster's loss and the time of each of its hits.
    static double[] Hits(InstanceSessionPoe2 s, double from, double seconds)
    {
        var seen = new List<double>();
        int life = s.MonsterLife(0);
        for (double t = from; t < from + seconds; t += 1 / 60.0)
        {
            s.Tick(t);
            if (s.MonsterLife(0) < life) seen.AddRange([Math.Round(t - from, 2), life - s.MonsterLife(0)]);
            life = s.MonsterLife(0);
        }
        return [.. seen];
    }

    [Fact]
    public void Grasp_of_the_Voids_Shade_explodes_when_it_is_destroyed()
    {
        if (!Ready) return;
        Same(by =>
        {
            var s = World(by, 31116, "VoidIllusionPlayer", null, ["ArmourBreakerPlayer"], Still(300), Still(215));
            SpiritKitPoe2.Roll(s, 2);
            var shades = s.Shades(2.1);
            foreach (var shade in shades) SpiritKitPoe2.HitIllusion(s, shade.Id, 1, 2.5);
            Run(s, 2.5, 2.7);
            return [shades.Count, Life - s.MonsterLife(1)];
        });
    }

    [Theory]
    [InlineData(18826, "ChayulaClonePlayer", "GaleStrikePlayer")]
    [InlineData(13174, "DemonMagusPlayer", "ArcPlayer")]
    [InlineData(37782, "AlignFatePlayer", null)]
    [InlineData(47184, "ManifestWeaponPlayer", null)]
    public void What_the_node_calls_uses_its_skills_by_itself(int node, string effect, string? inner)
    {
        if (!Ready) return;
        // Align Fate's Visages cast the player's own spells.
        Same(by => Hits(World(by, node, effect, inner, effect == "AlignFatePlayer" ? ["ArcPlayer"] : ["RollingSlamPlayer"], Still(220)), 1, 20));
    }

    [Fact]
    public void Hollow_Form_Techniques_images_strike_while_it_is_channelled()
    {
        if (!Ready) return;
        Same(by =>
        {
            var s = World(by, 1739, "MetaHollowFormPlayer", "ArmourBreakerPlayer", ["RollingSlamPlayer"], Still(220));
            s.Handle(PresetWorldPoe2.UseAt(SlotOf(by), 20, 0), 2);
            return Hits(s, 2, 5);
        });
    }

    // The War Banner planted: the Standard's own objects and what the enemy and the player have of them.
    [Theory]
    [InlineData(55212, "CulturalBannerEzomytePlayer", "EnfeeblePlayer")]
    [InlineData(4106, "CulturalBannerKalguurPlayer", null)]
    [InlineData(21650, "CulturalBannerKaruiPlayer", null)]
    [InlineData(20710, "CulturalBannerMarakethPlayer", null)]
    [InlineData(44073, "CulturalBannerVaalPlayer", null)]
    public void A_Bannerlords_Standard_stands_at_the_planted_banner(int node, string effect, string? curse)
    {
        if (!Ready) return;
        Same(by =>
        {
            var s = World(by, node, effect, curse, ["InfernalCryPlayer", "WarBannerReservationPlayer"], Still(205), SpiritKitPoe2.Still(900, Life, MonsterRarity.Unique));   // the Glory comes from the unique
            double at = 1;
            for (int k = 0; k < 12; k++, at += 0.5) { WornStats.Call(s, "GainGlory", 1, at); Run(s, at, at + 0.5); }
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), at);
            Run(s, at, at + 3);
            Assert.NotNull(s.WarBanner);
            return [s.MonsterDebuffs(0, at + 3).Count(), s.Runemarks.Count, s.Protrusions.Count, s.Whirlwinds.Count, s.BloodFields.Count, Life - s.MonsterLife(0)];
        });
    }
}
