using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Finished gems moved by hand into and out of the skill slots (inventory 63), with the client's own rules
/// (0x142139840, build 27491293).</summary>
public class GemSlotsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    const uint Main = 1, Slots = 63;

    static readonly Poe2Gems.Gem RollingSlam = Skill("SkillGemRollingSlam", 589, "Rolling Slam", 984173153, 6113);
    static readonly Poe2Gems.Gem Earthquake = Skill("SkillGemEarthquake", 590, "Earthquake", 984173199, 6213);
    static readonly Poe2Gems.Gem Brutality = new("Metadata/Items/Gems/SupportGemBrutality", 4100, "Brutality I", 0x51A2B3C4, 1100, 900, 1,
        Poe2Gems.SupportKind, 1, 100, 0, 0, new Poe2Gems.Effect(600, "Brutality I", 0x51A2B3C5, null, null),
        [new Poe2Gems.Level(1, 19917, [25133], new Poe2Gems.Combat(0, 0, [new(0, 0)], 0, Support: new Poe2Gems.Support(120, 25, 0, 0)))]);
    static readonly Poe2Gems Table = new([RollingSlam, Earthquake, Brutality], []);

    static Poe2Gems.Gem Skill(string id, int row, string name, uint hash, uint gepl) =>
        new("Metadata/Items/Gems/" + id, row, name, hash, row - 100, row - 300, 1, Poe2Gems.SkillKind, 1, 100, 0, 0,
            new Poe2Gems.Effect(row - 400, name + "Player", hash + 1, "slam", name),
            [.. Enumerable.Range(1, 20).Select(l => new Poe2Gems.Level(l, gepl + (uint)l - 1, [7797], new Poe2Gems.Combat(1000, 20, [new(0, 14)], 14)))]);

    static readonly IReadOnlyDictionary<string, Poe2Items.ItemType> Types = Table.Gems.ToDictionary(g => g.Id, g =>
        new Poe2Items.ItemType(g.Id, g.Row, g.Name, g.Hash, 1, 1, 1, 9450,
            g.Kind == Poe2Gems.SupportKind ? ["Base", "SkillGem", "Quality"] : ["Base", "SkillGem", "Quality", "Sockets"]));

    sealed class Character
    {
        public List<int> Gems = [];
        public SavedGem[]? Saved;
        public List<SavedItem> Items = [];
        public List<int> Bar = [];

        // A new session of the same character, as a change of area or a relog makes it.
        public InstanceSessionPoe2 Enter()
        {
            var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: 6,
                Skills: [.. WarriorSkills, .. InstanceGemsPoe2.Skills(Table, Gems)]);
            var s = new InstanceSessionPoe2(player, itemTypes: Types, gems: [.. Gems], savedGems: Saved,
                onGems: g => (Saved, Gems) = (System.Text.Json.JsonSerializer.Deserialize<SavedGem[]>(System.Text.Json.JsonSerializer.Serialize(g)), [.. Poe2SavedGems.ToRows(Table, g, out _)]), gemTable: Table,
                items: [.. Items], onItems: i => Items = [.. i], skillSlots: [.. Bar], onSkillSlots: b => Bar = [.. b]);
            s.Handle(AreaGenerated, 0);
            return s;
        }
    }

    static byte[] Take(uint inventory, uint item) => Convert.FromHexString($"002A00{inventory:X8}{item:X8}000000");
    static byte[] Put(uint inventory, uint x, uint y = 0) => Convert.FromHexString($"002C00{inventory:X8}{x:X8}{y:X8}000000");
    static byte[] Bind(byte slot, uint skill) => Convert.FromHexString($"005C00{slot:X2}{skill:X8}");
    static SavedItem Loose(Poe2Gems.Gem gem, byte x, int level = 1) => new(Main, x, 0, gem.Hash, 1, GemExperience: gem.ItemExperience(level));
    static uint InBag(InstanceSessionPoe2 s, Poe2Gems.Gem gem) => s.MainInventory.Single(e => e.Item.TypeHash == gem.Hash).Id;
    static bool Has(InstanceSessionPoe2 s, int slot) => s.PlayerSkills.Any(k => k.Id == InstanceGemsPoe2.GemSkillId(slot));
    static List<string> Ids(IEnumerable<byte[]> messages) => [.. messages.Select(m => Convert.ToHexString(m, 0, 2))];

    [Fact]
    public void A_gem_goes_from_the_bag_into_a_slot_and_is_still_there_after_a_relog()
    {
        var c = new Character { Items = [Loose(RollingSlam, 0)] };
        var s = c.Enter();
        Assert.NotEmpty(s.Handle(Take(Main, InBag(s, RollingSlam)), 1));

        var sent = s.Handle(Put(Slots, 3), 1);

        // The slots, the cursor, the skill on the Actor and the skill list.
        Assert.Equal(["00DE", "00DE", "02F9", "0066"], Ids(sent));
        Assert.Equal(3, Assert.Single(s.SkillSlots).X);
        Assert.True(Has(s, 3));
        Assert.Empty(c.Items);
        var again = c.Enter();
        Assert.True(Has(again, 3));
        Assert.Equal(RollingSlam.Hash, Assert.Single(again.SkillSlots).Item.TypeHash);
    }

    [Fact]
    public void A_gem_comes_out_with_its_support_and_goes_back_with_it_after_a_relog()
    {
        var c = new Character { Gems = [Poe2Gems.Encode(589, 1, 0), Poe2Gems.EncodeSupport(4100, 1, 0, 1)] };
        var s = c.Enter();
        s.Handle(Bind(5, InstanceGemsPoe2.GemSkillId(0)), 1);

        Assert.Equal(["00DE", "00DE", "02F9"], Ids(s.Handle(Take(Slots, s.SkillSlots[0].Id), 1)));

        Assert.False(Has(s, 0));
        Assert.Empty(s.SkillSlots);
        Assert.Empty(c.Gems);
        s.Handle(Put(Main, 4), 1);
        s = c.Enter();
        var loose = Assert.Single(s.MainInventory);
        Assert.Equal(Brutality.Hash, loose.Item.Sockets[1].Gem!.TypeHash);
        s.Handle(Take(Main, loose.Id), 1);
        s.Handle(Put(Slots, 0), 1);
        Assert.Equal([Poe2Gems.Encode(589, 1, 0), Poe2Gems.EncodeSupport(4100, 1, 0, 1)], c.Gems);
        Assert.Contains((int)(5u << 24 | InstanceSessionPoe2.SavedSkillId(InstanceGemsPoe2.GemSkillId(0))), c.Bar);
    }

    [Fact]
    public void A_taken_slot_swaps_its_gem_to_the_cursor()
    {
        var c = new Character { Gems = [Poe2Gems.Encode(589, 1, 0)], Items = [Loose(Earthquake, 0)] };
        var s = c.Enter();
        s.Handle(Take(Main, InBag(s, Earthquake)), 1);

        Assert.Equal(["00DE", "00DE", "00DE", "02F9", "0066"], Ids(s.Handle(Put(Slots, 0), 1)));

        Assert.Equal(Earthquake.Hash, Assert.Single(s.SkillSlots).Item.TypeHash);
        Assert.Equal([Poe2Gems.Encode(590, 1, 0)], c.Gems);
        s.Handle(Put(Main, 2), 1);
        Assert.Equal(RollingSlam.Hash, Assert.Single(s.MainInventory).Item.TypeHash);
    }

    [Fact]
    public void A_gem_the_client_refuses_stays_in_the_hand()
    {
        // The same gem in another slot; a support; a slot that is not open; a level or attribute not reached.
        var same = new Character { Gems = [Poe2Gems.Encode(589, 1, 0)], Items = [Loose(RollingSlam, 0)] };
        Refused(same, RollingSlam, 1);
        Refused(new() { Items = [Loose(Brutality, 0)] }, Brutality, 1);
        Refused(new() { Items = [Loose(RollingSlam, 0)] }, RollingSlam, InstanceGemsPoe2.OpenSkillSlotCount);
        Refused(new() { Items = [Loose(RollingSlam, 0, level: 5)] }, RollingSlam, 1);

        // The slot's own gem may be exchanged for the same one.
        var s = same.Enter();
        s.Handle(Take(Main, InBag(s, RollingSlam)), 1);
        Assert.NotEmpty(s.Handle(Put(Slots, 0), 1));

        static void Refused(Character c, Poe2Gems.Gem gem, uint slot)
        {
            var gems = c.Gems.ToList();
            var s = c.Enter();
            s.Handle(Take(Main, InBag(s, gem)), 1);
            Assert.Empty(s.Handle(Put(Slots, slot), 1));
            Assert.Equal(gems, c.Gems);
            Assert.NotEmpty(s.Handle(Put(Main, 6), 1));   // still in the hand
            Assert.Contains(s.MainInventory, e => e.Item.TypeHash == gem.Hash);
        }
    }

    // "Grants 1 additional Skill Slot": the tenth slot takes a gem, the eleventh does not; the gem stays when the slot closes and is not used.
    [Fact]
    public void An_additional_slot_takes_a_gem()
    {
        if (!Poe2Build.Is100) return;
        var c = new Character { Items = [Loose(RollingSlam, 0)] };
        var s = c.Enter();
        s.BonusPlayerStats["num_additional_skill_slots"] = 1;
        Assert.Equal(10, s.OpenSkillSlots);
        s.Handle(Take(Main, InBag(s, RollingSlam)), 1);
        Assert.Empty(s.Handle(Put(Slots, 10), 1));
        Assert.NotEmpty(s.Handle(Put(Slots, 9), 1));
        Assert.Equal(9, Assert.Single(s.SkillSlots).X);
        bool Refused() => (bool)WornStats.Call(s, "ChargesRefused", InstanceGemsPoe2.GemSkillId(9), 2.0)!;
        Assert.False(Refused());
        s.BonusPlayerStats["num_additional_skill_slots"] = 0;
        Assert.Equal(9, s.OpenSkillSlots);
        Assert.True(Refused());
        Assert.Equal(9, Assert.Single(s.SkillSlots).X);
        s.BonusPlayerStats["num_additional_skill_slots"] = 7;
        Assert.Equal(12, s.OpenSkillSlots);
    }

    [Fact]
    public void A_gem_keeps_its_quality_corruption_and_sockets_in_a_slot_and_out_of_it()
    {
        var support = Loose(Brutality, 0) with { InventoryId = 0, X = 0, Craft = new SavedCraft(Quality: 7, Corrupted: true) };
        var gem = Loose(RollingSlam, 0) with
        {
            Craft = new SavedCraft(Quality: 13, Corrupted: true, GemSockets: 5, InherentSupports: new Dictionary<int, SavedItem> { [3] = support }),
        };
        var c = new Character { Items = [gem] };
        var s = c.Enter();
        s.Handle(Take(Main, InBag(s, RollingSlam)), 1);
        Assert.NotEmpty(s.Handle(Put(Slots, 2), 1));
        Check(Assert.Single(s.SkillSlots).Item);

        s = c.Enter();   // a relog
        var inSlot = Assert.Single(s.SkillSlots);
        Assert.Equal(2, inSlot.X);
        Check(inSlot.Item);
        Assert.Equal([Poe2Gems.Encode(589, 1, 2), Poe2Gems.EncodeSupport(4100, 1, 2, 3), Poe2Gems.EncodeSupportState(7, true, 2, 3)], s.Gems);

        Assert.NotEmpty(s.Handle(Take(Slots, inSlot.Id), 1));
        Assert.NotEmpty(s.Handle(Put(Main, 6), 1));
        Check(Assert.Single(c.Enter().MainInventory).Item);

        static void Check(Item item)
        {
            Assert.Equal((13, true, 5), (item.Quality, item.Corrupted, item.Sockets.Count));
            Assert.Equal([3], Enumerable.Range(0, 5).Where(i => item.Sockets[i].Gem is not null));
            Assert.Equal((Brutality.Hash, 7, true), (item.Sockets[3].Gem!.TypeHash, item.Sockets[3].Gem!.Quality, item.Sockets[3].Gem!.Corrupted));
        }
    }

    // A save from before SavedGem had an item: loaded as it was, and saved in the same words again.
    [Fact]
    public void An_older_save_of_the_slots_loads_unchanged()
    {
        string old = $$"""[{"TypeHash":{{RollingSlam.Hash}},"Level":3,"Slot":1,"Socket":null},{"TypeHash":{{Brutality.Hash}},"Level":1,"Slot":1,"Socket":1},{"TypeHash":77,"Level":4,"Slot":5,"Socket":null}]""";
        var saved = System.Text.Json.JsonSerializer.Deserialize<SavedGem[]>(old)!;
        var s = new Character { Saved = saved }.Enter();
        var item = Assert.Single(s.SkillSlots).Item;
        Assert.Equal((0, false, 2, RollingSlam.ItemExperience(3)), (item.Quality, item.Corrupted, item.Sockets.Count, item.GemExperience));
        Assert.Equal(Brutality.Hash, item.Sockets[1].Gem!.TypeHash);
        Assert.Equal(saved, s.SavedGems);   // gem 77 is not in the table: kept
    }

    // ItemExperiencePerLevel Level, and the attribute formula of 0x14290c070.
    [Fact]
    public void A_gem_asks_for_what_the_client_asks()
    {
        Assert.Equal([0, 3, 36, 90], new[] { 1, 2, 10, 20 }.Select(RollingSlam.AskedLevel));
        Assert.Equal(0, Brutality.AskedLevel(1));
        Assert.Equal(41, (RollingSlam with { Experience = new int[11] }).AskedLevel(11));
        Assert.Equal(0, (RollingSlam with { Experience = new int[20] }).AskedLevel(20));
        Assert.Equal([0, 9, 65], new[] { 0, 3, 36 }.Select(l => Poe2Gems.RequiredAttribute(l, 100)));
        Assert.Equal(0, Poe2Gems.RequiredAttribute(36, 0));
    }
}
