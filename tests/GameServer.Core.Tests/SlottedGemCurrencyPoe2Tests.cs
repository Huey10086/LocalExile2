using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Currency used on a gem in the skill panel (C→S 0x8f, 1.0's wire 0x9a, with the skill slots' inventory).</summary>
public class SlottedGemCurrencyPoe2Tests
{
    const uint Main = 1, SkillSlots = 63;
    static readonly Poe2Gems.Gem Slam = new("Metadata/Items/Gems/SkillGemRollingSlam", 589, "Rolling Slam", 984173153, 440, 204, 1,
        Poe2Gems.SkillKind, 1, 100, 0, 0, new Poe2Gems.Effect(175, "RollingSlamPlayer", 840600159, "rolling_slam", "Rolling Slam"),
        [new Poe2Gems.Level(1, 6113, [7797]), new Poe2Gems.Level(2, 6114, [7798])]);
    static readonly Poe2Gems.Gem Support = new("Metadata/Items/Gems/SupportGemMartialTempo", 600, "Martial Tempo", 984173154, 441, 205, 1,
        Poe2Gems.SupportKind, 1, 0, 0, 0, new Poe2Gems.Effect(176, "SupportMartialTempoPlayer", 840600160, "", ""), [new Poe2Gems.Level(1, 6200, [7900])]);
    static readonly Poe2Gems Table = new([Slam, Support], [new("Metadata/Items/Gems/SkillGemUncut2", 700, "Uncut Skill Gem", 984173155, 2, Poe2Gems.SkillKind)]);

    static Poe2Items.ItemType Currency(string id, uint hash) => new(id, (int)hash, id, hash, 1, 1, 1, 1, ["Base", "Stack", "Usable"], 20);
    static readonly Poe2Items.ItemType Lesser = Currency(Poe2Crafting.LesserJewellersOrb, 0x501), Perfect = Currency(Poe2Crafting.PerfectJewellersOrb, 0x502),
        Prism = Currency(Poe2Crafting.GemcuttersPrism, 0x503), Vaal = Currency(Poe2Crafting.VaalOrb, 0x504),
        Crystallised = Currency(Poe2Crafting.CrystallisedCorruption, 0x505), Flux1 = Currency(Poe2Crafting.KalguuranFlux + "1", 0x506), Flux2 = Currency(Poe2Crafting.KalguuranFlux + "2", 0x507);
    static readonly Poe2Items.ItemType GemType = new(Slam.Id, Slam.Row, Slam.Name, Slam.Hash, 1, 1, 1, 9450, ["Base", "SkillGem", "Quality", "Sockets"], Tags: ["default", "gem", Poe2Crafting.KalguuranTag]);
    static readonly Poe2Items.ItemType SupportType = new(Support.Id, Support.Row, Support.Name, Support.Hash, 1, 1, 1, 9451, ["Base", "SkillGem", "Quality"]);
    static readonly Poe2Items.ItemType Uncut = new("Metadata/Items/Gems/SkillGemUncut2", 700, "Uncut Skill Gem", 984173155, 1, 1, 1, 1, ["Base", "Stack"], 20);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Lesser, Perfect, Prism, Vaal, Crystallised, Flux1, Flux2, GemType, SupportType, Uncut }.ToDictionary(t => t.Id);

    sealed class World(IReadOnlyList<SavedGem> gems, params SavedItem[] items)
    {
        public readonly List<string> Log = [];
        public IReadOnlyList<SavedGem>? KeptGems;
        public IReadOnlyList<SavedItem>? KeptItems;
        public int Seed { get; init; } = 1;
        public InstanceSessionPoe2 Session { get; private set; } = null!;

        public World Enter()
        {
            Session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48), itemTypes: Types, items: items,
                savedGems: gems, gemTable: Table, random: new Random(Seed), onGems: g => KeptGems = g, onItems: i => KeptItems = i) { CurrencyLog = Log.Add };
            Session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            return this;
        }

        public IReadOnlyList<byte[]> Use(Poe2Items.ItemType orb) => Session.Handle(Convert.FromHexString("008F00" + Main.ToString("X8")
            + Session.MainInventory.Single(e => e.Item.TypeHash == orb.Hash).Id.ToString("X8") + SkillSlots.ToString("X8") + Session.SkillSlots.Single().Id.ToString("X8")), 0);

        public Item Gem => Session.SkillSlots.Single().Item;
        public int Left(Poe2Items.ItemType orb) => Session.MainInventory.Where(e => e.Item.TypeHash == orb.Hash).Sum(e => e.Item.StackSize);
    }

    static World With(Poe2Items.ItemType orb, bool support = false) => new World(
        [new(Slam.Hash, 2, 0), .. support ? new[] { new SavedGem(Support.Hash, 1, 0, 1) } : []], new SavedItem(Main, 0, 0, orb.Hash, 2)).Enter();

    // Its level goes up in the panel too, and the save keeps it; one of its own level does nothing.
    [Fact]
    public void A_thaumaturgic_flux_sets_the_level_of_a_gem_in_the_panel()
    {
        var world = new World([new(Slam.Hash, 1, 0), new(Support.Hash, 1, 0, 1)], new SavedItem(Main, 0, 0, Flux2.Hash, 2), new SavedItem(Main, 1, 0, Flux1.Hash, 2)).Enter();
        Assert.Empty(world.Use(Flux1));
        Assert.NotEmpty(world.Use(Flux2));
        Assert.Equal((768, 1, 2), (world.Gem.GemExperience, world.Left(Flux2), world.Left(Flux1)));
        Assert.Equal(Support.Hash, world.Gem.Sockets[1].Gem?.TypeHash);
        Assert.Equal(2, world.KeptGems!.Single(g => g.Socket is null).Level);
        Assert.Empty(world.Use(Flux2));
        Assert.Equal(1, world.Left(Flux2));
    }

    // Below the flux's level both times, so that only the gem's kind and its highest level decide.
    [Theory]
    [InlineData(true, 2, true)]
    [InlineData(false, 2, false)]     // a support: no Sockets component
    [InlineData(true, 1, false)]      // its table ends at level 1
    public void A_thaumaturgic_flux_wants_a_skill_gem_that_has_the_level(bool sockets, int maximum, bool taken)
    {
        var type = GemType with { Components = sockets ? GemType.Components : [.. GemType.Components.Where(c => c != "Sockets")] };
        var context = new Poe2Crafting.Context(Poe2ModTable.Empty, new Random(1)) { GemLevel = _ => (1, maximum), GemAtLevel = (item, level) => item with { GemExperience = level } };
        var outcome = Poe2Crafting.Apply(Flux2.Id, Poe2Items.Create(type), type, context);
        Assert.Equal(taken ? (int?)2 : null, outcome?.Item.GemExperience);
    }

    [Fact]
    public void A_jewellers_orb_adds_sockets_and_the_gem_keeps_its_level_supports_and_place()
    {
        var world = With(Lesser, support: true);
        uint before = world.Session.SkillSlots.Single().Id;
        var reply = world.Use(Lesser);
        Assert.Equal(3, world.Gem.Sockets.Count);
        Assert.Equal(Support.Hash, world.Gem.Sockets[1].Gem?.TypeHash);
        Assert.All(world.Gem.Sockets, s => Assert.Equal(Poe2Items.SupportSocketColour, s.Colour));
        Assert.Equal(1, world.Left(Lesser));
        Assert.NotEqual(before, world.Session.SkillSlots.Single().Id);                 // replaced: a new item for the client
        Assert.Equal(["00DE", "02F9", "00DE"], reply.Select(m => Convert.ToHexString(m, 0, 2)));
        Assert.Empty(world.Log);

        var again = new World(world.Session.SavedGems, [.. world.Session.SavedItems]).Enter();
        Assert.Equal((3, Support.Hash), (again.Gem.Sockets.Count, again.Gem.Sockets[1].Gem?.TypeHash));
        Assert.Contains(Poe2Gems.Encode(Slam.Row, 2, 0), again.Session.Gems);
    }

    [Fact]
    public void A_gemcutters_prism_adds_quality_that_stays()
    {
        var world = With(Prism);
        Assert.NotEmpty(world.Use(Prism));
        Assert.Equal(5, world.Gem.Quality);
        Assert.Equal(5, new World(world.Session.SavedGems).Enter().Gem.Quality);
        // Saved at once, not only with the next change.
        Assert.Equal(5, new World(world.KeptGems!).Enter().Gem.Quality);
        Assert.Equal(1, Assert.Single(world.KeptItems!, i => i.TypeHash == Prism.Hash).Stack);
    }

    [Fact]
    public void A_refused_use_spends_nothing_and_is_logged()
    {
        var full = With(Perfect);
        Assert.NotEmpty(full.Use(Perfect));
        Assert.Empty(full.Use(Perfect));                                               // five sockets already
        Assert.Equal((1, 5), (full.Left(Perfect), full.Gem.Sockets.Count));
        Assert.Contains("refused", Assert.Single(full.Log));

        // "Item's Sockets are not empty": a gem with a support in it (client 0x14214ed90).
        var vaal = With(Vaal, support: true);
        Assert.Empty(vaal.Use(Vaal));
        Assert.Equal(2, vaal.Left(Vaal));
        Assert.Contains("ItemErrorSocketsNotEmpty", Assert.Single(vaal.Log));
    }

    // The Vaal Orb on a skill gem (web:poe2wiki.net/wiki/Corrupted): nothing, a level, a socket or quality, for good.
    [Fact]
    public void A_vaal_orb_corrupts_a_gem_and_every_outcome_stays()
    {
        int nothing = 0, level = 0, socket = 0, quality = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var world = new World([new(Slam.Hash, 2, 0)], new SavedItem(Main, 0, 0, Vaal.Hash, 2)) { Seed = seed }.Enter();
            var before = world.Gem;
            Assert.NotEmpty(world.Use(Vaal));
            var gem = world.Gem;
            Assert.True(gem.Corrupted);
            Assert.Equal(1, world.Left(Vaal));
            Assert.InRange(gem.GemLevelBonus, -1, 1);
            Assert.InRange(gem.Sockets.Count, 1, 3);
            Assert.InRange(gem.Quality, 0, 10);
            int changes = (gem.GemLevelBonus != 0 ? 1 : 0) + (gem.Sockets.Count != before.Sockets.Count ? 1 : 0) + (gem.Quality != 0 ? 1 : 0);
            Assert.InRange(changes, 0, 1);
            if (gem.GemLevelBonus != 0) level++; else if (gem.Sockets.Count != before.Sockets.Count) socket++; else if (gem.Quality != 0) quality++; else nothing++;
            Assert.Equal(before.GemExperience, gem.GemExperience);                      // its own level is untouched
            Assert.Equal(Math.Max(1, 2 + gem.GemLevelBonus), world.Session.GemLevelInUse(0));

            var again = new World(world.Session.SavedGems, [.. world.Session.SavedItems]).Enter();
            Assert.Equal(Convert.ToHexString(gem.Payload()), Convert.ToHexString(again.Gem.Payload()));
            Assert.Equal(world.Session.GemLevelInUse(0), again.Session.GemLevelInUse(0));
            Assert.Empty(world.Use(Vaal));                                             // corrupted already
            Assert.Equal(1, world.Left(Vaal));
        }
        // Four outcomes as likely each (100 of 400), the level up past level 2 of this two-level gem and ten of the
        // twenty-one quality changes below 0 doing nothing: 100 + 50 + 52 / 50 / 100 / 48.
        Assert.InRange(nothing, 160, 245);
        Assert.InRange(level, 30, 75);
        Assert.InRange(socket, 70, 130);
        Assert.InRange(quality, 28, 70);
    }

    // Crystallised Corruption may destroy the gem: a gem in the panel is refused, whatever would have come of it.
    [Fact]
    public void A_gem_in_the_panel_is_not_corrupted_twice()
    {
        var corrupted = new SavedItem(SkillSlots, 0, 0, Slam.Hash, 1, Craft: new SavedCraft(Corrupted: true, GemSockets: 2));
        for (int seed = 0; seed < 40; seed++)
        {
            var world = new World([new(Slam.Hash, 2, 0, null, corrupted)], new SavedItem(Main, 0, 0, Crystallised.Hash, 2)) { Seed = seed }.Enter();
            string before = Convert.ToHexString(world.Gem.Payload());
            Assert.Empty(world.Use(Crystallised));
            Assert.Equal((before, 2), (Convert.ToHexString(world.Gem.Payload()), world.Left(Crystallised)));
            Assert.Contains("the gem is in the skill panel", Assert.Single(world.Log));
        }
    }

    // The skill takes the quality at once, not only after the next entry.
    [Fact]
    public void A_prism_raises_the_quality_of_the_skill_in_use()
    {
        var world = With(Prism);
        world.Use(Prism);
        world.Use(Prism);
        Assert.Equal(10, world.Gem.Quality);
        Assert.Equal(10, world.Session.GemOfSlot(0)!.Quality);
    }

    // A corrupted skill gem can still be levelled (web:poe2wiki.net/wiki/Corrupted, read by the currency team): the corruption's level stays on top.
    [Fact]
    public void An_uncut_gem_still_raises_a_corrupted_gem_and_the_corruptions_level_stays()
    {
        var corrupted = new SavedItem(SkillSlots, 0, 0, Slam.Hash, 1, Craft: new SavedCraft(Corrupted: true, GemLevelBonus: 1, GemSockets: 2));
        var world = new World([new(Slam.Hash, 1, 0, null, corrupted)], new SavedItem(Main, 0, 0, Uncut.Hash, 1)).Enter();
        Assert.True(world.Gem.Corrupted);
        Assert.NotEmpty(world.Session.Handle(Convert.FromHexString("006000" + Main.ToString("X8") + world.Session.MainInventory.Single().Id.ToString("X8")
            + SkillSlots.ToString("X8") + world.Session.SkillSlots.Single().Id.ToString("X8") + "FF"), 0));
        Assert.Equal((true, 1, Slam.ItemExperience(2)), (world.Gem.Corrupted, world.Gem.GemLevelBonus, world.Gem.GemExperience));
        Assert.Equal(0, world.Left(Uncut));
    }

    // The player's "+{0}% to Quality of all Skills" makes the gem in use anew: the corruption's level is still in it.
    [Fact]
    public void Quality_the_player_adds_keeps_the_corruptions_level()
    {
        var corrupted = new SavedItem(SkillSlots, 0, 0, Slam.Hash, 1, Craft: new SavedCraft(Corrupted: true, GemLevelBonus: 1, GemSockets: 2));
        var world = new World([new(Slam.Hash, 1, 0, null, corrupted)]).Enter();
        Assert.Equal((2, 0), (world.Session.GemLevelInUse(0), world.Session.GemQualityInUse(0)));
        world.Session.BonusPlayerStats["all_skill_gem_quality_+"] = 5;
        WornStats.Call(world.Session, "ForgetCombatStats");
        WornStats.Call(world.Session, "GemsAtQuality");
        Assert.Equal((2, 5), (world.Session.GemLevelInUse(0), world.Session.GemQualityInUse(0)));
        Assert.Equal(0, world.Gem.Quality);

        var plain = With(Prism);
        plain.Session.BonusPlayerStats["all_skill_gem_quality_+"] = 5;
        WornStats.Call(plain.Session, "ForgetCombatStats");
        plain.Use(Prism);
        Assert.Equal((5, 10), (plain.Gem.Quality, plain.Session.GemQualityInUse(0)));
    }
}
