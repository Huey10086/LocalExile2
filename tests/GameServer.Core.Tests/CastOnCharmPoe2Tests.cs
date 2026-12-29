using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Cast on Charm Use, which the belt Bijouborne grants, with a spell in the belt's own socket: "When a Charm is used gains 2 Energy per
/// Charge used" (skill_stat_descriptions.csd), and at the most, a point for each 10 ms of the spells' cast time, it triggers them.</summary>
[Collection(SharedState.Name)]
public class CastOnCharmPoe2Tests : SharedState
{
    const string Meta = "MetaCastOnCharmUsePlayer", Ruby = "Metadata/Items/Flasks/FourCharm8", Stone = "Metadata/Items/Flasks/FourCharm6", Golden = "Metadata/Items/Flasks/FourCharm12";
    const int Charm = 2, Full = 1_000_000;

    static bool Off => !ItemWorldPoe2.Ready;
    static readonly uint OnBelt = InstanceSessionPoe2.ModSkillId(Poe2Equipment.BeltRow);

    static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
    static Poe2Monster Still(int x, int y = 200, MonsterRarity rarity = MonsterRarity.Normal) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
        new MonsterObjectPoe2(x, y, Full, MonsterObjectPoe2.BaseComponents) { Rarity = rarity }) { Variety = ItemWorldPoe2.ZombieBody };

    // The belt with a spell gem in its first socket, a charm in the first charm slot, and enemies on two sides, out of each other's reach.
    static InstanceSessionPoe2 World(string? spell, int itemLevel = 60, string charm = Ruby, bool worn = true, MonsterRarity rarity = MonsterRarity.Normal)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var own = ItemWorldPoe2.Uniques.ByName("Bijouborne")!;
        var type = ItemWorldPoe2.Types[own.Base];
        List<SavedItem> items = [ItemWorldPoe2.Item(ItemWorldPoe2.Types[charm], []) with { InventoryId = 12, X = Charm }];
        if (worn)
            items.Add(ItemWorldPoe2.Item(type, [.. own.Mods.Where(m => m.Hash != 0 && !m.Implicit).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]))], unique: true, word: own.Word) with
            {
                ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BeltRow),
                Craft = new(InherentSupports: spell is null ? [] : new Dictionary<int, SavedItem> { [0] = new(1, 5, 0, Gem(spell).Hash, 1, GemExperience: Gem(spell).ItemExperience(1)) }),
            });
        var s = ItemWorldPoe2.World(items, CharacterClass.Sorceress, [Still(240, rarity: rarity), Still(160)], roll: 0.5);
        (s.CharmTriggers, s.PlayerAilments) = (true, true);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        return s;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 60.0) s.Tick(t); }

    // A hit of fire on the player by an enemy: the Ruby Charm's condition. The charges it took.
    static int Burnt(InstanceSessionPoe2 s, int by, double at)
    {
        s.SetFlaskCharges(Charm, 80);
        s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits>
        {
            ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Fire] = 100 }, new Dictionary<string, int>()), null),
        });
        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(20, 20, 2000, 7, 21391, 26777), at, by, false)!) { }
        return 80 - s.FlaskCharges(Charm);
    }

    static int Lost(InstanceSessionPoe2 s, int i) => Full - s.MonsterLife(i);

    [Theory]
    [Trait("Confirms", Meta)]
    [InlineData(1)]
    [InlineData(60)]
    public void A_charms_use_gives_two_energy_for_each_charge(int itemLevel)
    {
        if (Off) return;
        int level = InstanceSessionPoe2.GrantedGemLevel(itemLevel);
        double generated = 1 + Gem(Meta).At(level)!.Combat!.Sets![0].Stats["energy_generated_+%"] / 100.0;
        var s = World("CometPlayer", itemLevel);
        Assert.Equal(0, s.EnergyOf(OnBelt));
        int used = Burnt(s, 0, 1);
        Assert.True(used > 0);
        Assert.Equal(2 * used * generated, s.EnergyOf(OnBelt), 6);
        Assert.Equal(0, Burnt(s, 0, 1.1));                                  // its effect is on: no other use, no more energy
        Assert.Equal(2 * used * generated, s.EnergyOf(OnBelt), 6);
        // A use that takes no charges gives none.
        var free = World("CometPlayer", itemLevel);
        free.BonusPlayerStats["charms_use_no_charges"] = 1;
        Assert.Equal(0, Burnt(free, 0, 1));
        Assert.True(free.HasBuff(free.PlayerId, "utility_charm_fire_resistance", 1.01));
        Assert.Equal(0, free.EnergyOf(OnBelt));
    }

    [Theory]
    [Trait("Confirms", Meta)]
    [InlineData(0)]
    [InlineData(1)]
    public void At_the_most_the_spell_goes_at_the_enemy_whose_hit_brought_the_charm_on(int by)
    {
        if (Off) return;
        var s = World("CometPlayer");
        double asks = Gem("CometPlayer").Effect.CastMs / 10.0, each = 0, t = 1;
        int uses = 0;
        do
        {
            Assert.Equal((0, 0), (Lost(s, 0), Lost(s, 1)));
            Burnt(s, by, t);
            if (uses++ == 0) each = s.EnergyOf(OnBelt);
            Run(s, t, t + 10);
            t += 10;
        }
        while (s.EnergyOf(OnBelt) > 0 && uses < 100);
        Assert.Equal((int)Math.Ceiling(asks / each), uses);
        Assert.True(Lost(s, by) > 0);
        Assert.Equal(0, Lost(s, 1 - by));
    }

    [Fact]
    [Trait("Confirms", Meta)]
    public void Without_a_spell_or_without_the_belt_nothing_is_cast()
    {
        if (Off) return;
        foreach (var s in new[] { World(null), World("CometPlayer", worn: false) })
        {
            for (int n = 0; n < 8; n++) { Assert.True(Burnt(s, 0, 1 + n * 10) > 0); Run(s, 1 + n * 10, 11 + n * 10); }
            Assert.Equal((0.0, 0, 0), (s.EnergyOf(OnBelt), Lost(s, 0), Lost(s, 1)));
        }
    }

    // What brings the other charms on: the death of a rare enemy (Golden), a stun (Stone), and one that no enemy did.
    [Theory]
    [Trait("Confirms", Meta)]
    [InlineData("kill")]
    [InlineData("stun")]
    [InlineData("none")]
    public void Each_cause_of_a_charm_is_what_the_spell_goes_at(string cause)
    {
        if (Off) return;
        var s = World("CometPlayer", charm: cause == "kill" ? Golden : cause == "stun" ? Stone : Ruby, rarity: MonsterRarity.Rare);
        double generated = 1 + Gem(Meta).At(InstanceSessionPoe2.GrantedGemLevel(60))!.Combat!.Sets![0].Stats["energy_generated_+%"] / 100.0;
        WornStats.Call(s, "AddEnergy", OnBelt, WornStats.Call(s, "SkillStatBag", OnBelt)!, (Gem("CometPlayer").Effect.CastMs / 10.0 - 1) * 100 / generated, -1, 1.0, null!);
        Assert.Equal(Gem("CometPlayer").Effect.CastMs / 10.0 - 1, s.EnergyOf(OnBelt), 6);      // one short of it
        s.SetFlaskCharges(Charm, 80);
        if (cause == "kill") WornStats.Call(s, "KillCharms", 0, 1.0);
        else if (cause == "stun")
        {
            // The hit stuns, and the tick after it sees the stun.
            (s.StunMessages, s.StunRandom) = (true, new ItemWorldPoe2.Always(0));
            int big = s.PlayerLife / 2;
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(big, big, 2000, 7, 21391, 26777), 1.0, 0, false)!) { }
            Assert.True(s.PlayerStunned(1.01));
            s.Tick(1.02);
        }
        else s.OnPlayerDamageTaken(DamageType.Fire, 10, 1);
        Assert.True(s.FlaskCharges(Charm) < 80);
        Run(s, 1, 6);
        Assert.Equal(0, s.EnergyOf(OnBelt));
        Assert.Equal((cause != "none", false), (Lost(s, 0) > 0, Lost(s, 1) > 0));        // at the player's own place it reaches neither
    }
}
