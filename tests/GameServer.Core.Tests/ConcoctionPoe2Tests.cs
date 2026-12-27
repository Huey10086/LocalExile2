using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class ConcoctionPoe2Tests
{
    const uint Id = InstanceGemsPoe2.FirstGemSkillId;
    static readonly byte[] Ready = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] Use(uint id = Id) => Convert.FromHexString("01A500" + id.ToString("X8") + "0400FF000000000600000000");
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static readonly Poe2Items.ItemType LifeFlask = new(Poe2Items.LesserLifeFlask, 2623, "Lesser Life Flask", 2593649162, 1, 2, 1, 36521,
        ["Base", "Quality", "LocalStats", "Charges", "Mods", "Usable", "Flask"], Flask: new(1, 50, 0, 30, 60, 10));
    static readonly Poe2Items.ItemType ManaFlask = new(Poe2Items.LesserManaFlask, 2632, "Lesser Mana Flask", 2132925928, 1, 2, 1, 36530,
        ["Base", "Quality", "LocalStats", "Charges", "Mods", "Usable", "Flask"], Flask: new(2, 0, 50, 20, 60, 10));
    static readonly IReadOnlyDictionary<string, Poe2Items.ItemType> TestFlasks = new Dictionary<string, Poe2Items.ItemType> { [LifeFlask.Id] = LifeFlask, [ManaFlask.Id] = ManaFlask };

    static Poe2Monster Target(int x = 206)
    {
        const string id = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        return new Poe2Monster(id, 1736, 2, new MonsterObjectPoe2(x, 200, 10000, MonsterObjectPoe2.BaseComponents),
            new Poe2Monsters.Variety(id, 1736, [], ObjectSize: 3));
    }

    private static readonly uint Bar = InstanceFlasksPoe2.FlaskInventoryId;

    static InstanceSessionPoe2 Thrower(int? charges, int cost = 5, int manaCost = 0, int cooldown = 0,
        Action<IReadOnlyList<SavedItem>>? save = null, IReadOnlyList<SavedItem>? restored = null)
    {
        string[] tags = ["Attack", "Hit", "Area", "Projectile", "ProjectileNoCollision", "GroundTargetedProjectile"];
        var gem = new Poe2Gems.Gem("Throw", 4453, "Throw", 123, 571, 572, 4, Poe2Gems.SkillKind, 1, 0, 0, 0,
            new(9076, "ExplosiveConcoctionPlayer", 123, "explosive_concoction", "Throw", Types: tags,
                Sets: [new("Throw", [], new Dictionary<string, int> { ["flask_throw_base_charges_used"] = cost })]),
            [new(1, 101, [201], new(0, 0, [new(0, 20, 3, Flags: Poe2Gems.HitFlags.Projectile | Poe2Gems.HitFlags.Area)],
                Mana: manaCost, CooldownMs: cooldown, Uses: 1))], SkillTypes: tags, Weapons: [0]);
        var table = new Poe2Gems([gem], []);
        int[] load = [Poe2Gems.Encode(gem.Row, 1, 0)];
        var items = new List<SavedItem> { new(Bar, 0, 0, LifeFlask.Hash, 1) };
        if (charges != null) items.Add(new(Bar, 1, 0, ManaFlask.Hash, 1, FlaskCharges: charges));
        var innate = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch));
        var player = new PlayerObjectPoe2(200, 200, Life: 200, Mana: 40, ClassRow: 1,
            Skills: [.. innate, .. InstanceGemsPoe2.Skills(table, load, InstanceGemsPoe2.HandOf(innate))]);
        var s = new InstanceSessionPoe2(player, random: new Random(1), gems: load, gemTable: table, monsters: [Target(), Target(207)],
            itemTypes: TestFlasks, items: restored ?? items, onItems: save);
        s.Handle(Ready, 0);
        return s;
    }

    static int ChargesOf(InstanceSessionPoe2 s) => s.Flasks.Single(e => e.X == 1).Item.Charges;

    [Theory]
    [InlineData(null, 1)]
    [InlineData(0, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 99)]
    public void A_refused_throw_spends_no_pool_charges_or_cooldown(int? charges, int manaCost)
    {
        var s = Thrower(charges, manaCost: manaCost, cooldown: 3000);
        var before = s.PlayerMana;
        Assert.Empty(s.Handle(Use(), .2));
        s.Tick(3);
        Assert.Equal(10000, s.MonsterLife(0));
        Assert.Equal(60, s.Flasks.First(e => e.X == 0).Item.Charges);
        Assert.Equal(before, s.PlayerMana);
        Assert.Null(s.CooldownEnds(Id));
        if (charges.HasValue) Assert.Equal(charges.Value, ChargesOf(s));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    public void Throw_cost_is_data_driven_and_paid_once_per_accepted_action(int cost)
    {
        var s = Thrower(cost * 2, cost, manaCost: 2, cooldown: 3000);
        _ = s.SkillUsesLeft(Id, .1);
        Assert.Equal(2 * cost, ChargesOf(s));
        int mana = s.PlayerMana;
        var messages = s.Handle(Use(), .2);
        Assert.Single(messages, m => m[0] == 0 && m[1] == InstanceInventoriesPoe2.InventoryChangeId);
        Assert.Equal(mana - 2, s.PlayerMana);
        Assert.Equal(cost, ChargesOf(s));
        s.Handle(Release, .21);
        s.Tick(1.8);
        Assert.True(s.MonsterLife(0) < 10000 && s.MonsterLife(1) < 10000);
        Assert.Empty(s.Handle(Use(), 2));
        Assert.Equal(cost, ChargesOf(s));
        Assert.NotEmpty(s.Handle(Use(), 4));
        Assert.Equal(0, ChargesOf(s));
        Assert.Equal(60, s.Flasks.First(e => e.X == 0).Item.Charges);
    }

    [Fact]
    public void Holding_stops_when_the_next_payment_fails_and_flushes_the_remaining_charges_once()
    {
        var writes = new List<IReadOnlyList<SavedItem>>();
        var s = Thrower(14, save: writes.Add);
        s.FlushFlaskCharges();
        Assert.NotEmpty(s.Handle(Use(), .2));
        for (int tick = 1; tick < 180; tick++) s.Tick(.2 + tick / 30d);
        Assert.Equal(4, ChargesOf(s));
        Assert.Empty(writes);
        s.FlushFlaskCharges();
        s.FlushFlaskCharges();
        var saved = Assert.Single(writes);
        var json = System.Text.Json.JsonSerializer.Serialize(saved);
        var back = Thrower(null, restored: System.Text.Json.JsonSerializer.Deserialize<SavedItem[]>(json));
        Assert.Equal(4, ChargesOf(back));
        Assert.Empty(back.Handle(Use(), .2));
    }

    [Fact]
    public void Interrupting_a_paid_throw_does_not_pay_again_or_restart_a_released_hold()
    {
        var s = Thrower(10);
        // No animation clip is loaded in this fixture. Force an immediate roll to cover cancellation.
        s.QueuePlayerActions = false;
        Assert.NotEmpty(s.Handle(Use(), .2));
        var roll = s.Handle(Use(Poe2StartingSkills.DodgeRollId), .21);
        Assert.NotEmpty(roll);
        s.Handle(Release, .22);
        s.Tick(4);
        Assert.Equal(5, ChargesOf(s));
        Assert.NotEmpty(s.Handle(Use(), 5));
        Assert.Equal(0, ChargesOf(s));
        var back = Thrower(null, restored: s.SavedItems);
        Assert.Equal(0, ChargesOf(back));
        Assert.Empty(back.Handle(Use(), .2));
    }
}

public partial class AscendantGrantTests
{
    [LocalGrantFact]
    public void Pathfinder_brew_choices_pay_the_equipped_mana_flask_without_a_socketed_gem()
    {
        var (tree, nodes, gems) = Catalog.Value;
        var types = Poe2Items.Load(Path.Combine(Environment.GetEnvironmentVariable("LE2_STAGE")!, Poe2Items.DefaultPath));
        foreach (var choice in new ushort[] { 38004, 18940, 56618, 58379, 9710 })
        {
            int row = nodes.Find(choice)!.GrantedSkill!.Value;
            var innate = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Ranger));
            var target = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(203, 200, 5000, MonsterObjectPoe2.BaseComponents));
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 500, ClassRow: 2, Skills: innate),
                monsters: [target], random: new Random(5), passives: [Poe2Passives.EncodeAscendancy(3), 49503, Poe2Passives.Encode(57141, choice)],
                passiveNodes: nodes, questFlags: Proof, gemTable: gems, itemTypes: types, startingFlasks: true) { AscendancySkillsOn = true };
            s.SetUpPassiveRules(tree, rules: true, ascendancy: true);
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            Assert.Equal(1, s.ActiveAscendantGrants);
            Assert.Contains(s.PlayerSkills, g => g.Id == First + row);
            Assert.NotEmpty(s.Handle(Use(row), .2));
            s.Handle(Convert.FromHexString("01AC00"), .21);
            s.Tick(3);
            Assert.Equal(55, s.Flasks.Single(e => e.X == 1).Item.Charges);
            Assert.Equal(60, s.Flasks.Single(e => e.X == 0).Item.Charges);
            Assert.True(s.MonsterLife(0) < 5000, $"No damage from granted skill {row}");
        }
    }
}
