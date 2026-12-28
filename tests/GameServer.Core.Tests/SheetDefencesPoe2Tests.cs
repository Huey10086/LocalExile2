using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The character sheet's defences: the client shows the final stats it is sent and derives none from the base_*
/// ones, so the server sends the numbers it reckons a hit with (InstanceSessionPoe2.SheetDefences.cs).</summary>
public sealed class SheetDefencesPoe2Tests
{
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    // +134 % fire on one piece, as the level 88 Ranger's four pieces have together, with 40 % cold and chaos.
    static readonly Poe2Items.ItemType Coat = new("Metadata/Items/Armours/TestCoat", 1, "Test Coat", 0x0A0B0C0E, 2, 3, 1, 1,
        ["Base", "Mods", "Armour"], Armour: new(2000, 1500, 0), ClassName: "Body Armour",
        Implicits: [new("TestResistances", 1836, [new("base_fire_damage_resistance_%", 134, 134),
            new("base_cold_damage_resistance_%", 40, 40), new("base_chaos_damage_resistance_%", 40, 40)])]);

    static readonly Poe2Items.ItemType Shield = new("Metadata/Items/Armours/TestShield", 2, "Test Shield", 0x0A0B0C0F, 2, 2, 1, 1,
        ["Base", "Mods", "Armour"], ItemClass: 26, Armour: new(0, 0, 0), ClassName: "Shield", Block: 26);

    static InstanceSessionPoe2 Session(bool worn, int areaLevel, Poe2DamageType hit = Poe2DamageType.Fire, bool rules = true, bool shield = false)
    {
        var variety = new Poe2Monsters.Variety(Zombie, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000,
            MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var monster = new Poe2Monster(Zombie, 1736, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, new Poe2Monsters.Attack(200, 200, 2000, 7, 21391, 26777));
        var hits = new Poe2HitTypes.VarietyHits(new("test", new Dictionary<Poe2DamageType, int> { [hit] = 100 },
            new Dictionary<string, int> { ["never_ignite"] = 1 }), null);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 2000,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [monster], random: new Random(1), area: new Poe2Areas.Area("G3_1", 1, (byte)areaLevel, []),
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Coat.Id] = Coat, [Shield.Id] = Shield },
            items: [.. worn ? [new SavedItem(Poe2Equipment.BodyArmourRow + 1, 0, 0, Coat.Hash, 1, Implicits: [new(1836, [134, 40, 40])])] : Array.Empty<SavedItem>(),
                .. shield ? [new SavedItem(Poe2Equipment.Offhand1Row + 1, 0, 0, Shield.Hash, 1)] : Array.Empty<SavedItem>()],
            // An item worn or not, the same life (the sheet reckons it again with gear).
            passives: [1000], passiveNodes: new(new Dictionary<ushort, Poe2Passives.Node> { [1000] = new(1000, "test", "Test", [("base_maximum_life", 0, 5000)]) }))
        {
            CombatRules = rules, HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { [Zombie] = hits }),
            MonsterLevels = [new(1, 20, 600.7, 10, Accuracy: 1500, 0, 0)],
        };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // The value the player's base list was last sent for a stat, null if none was.
    internal static int? Sent(IEnumerable<byte[]> messages, uint key)
    {
        int? value = null;
        foreach (var m in messages.Where(m => m.Length > 14 && (m[0] << 8 | m[1]) == InstanceCombatPoe2.StatsUpdateId && m[13] == 0))
        {
            int at = 14;
            for (uint n = Compact(m, ref at); n > 0; n--)
            {
                uint k = Compact(m, ref at);
                Assert.True(InstanceMovementPoe2.TryReadCompactInt(m, ref at, out int v));
                if (k == key) value = v;
            }
        }
        return value;
    }

    // InstanceProtocol.CompactUInt's reader.
    static uint Compact(byte[] m, ref int at)
    {
        int more = m[at] switch { < 0x80 => 0, < 0xc0 => 1, < 0xe0 => 2, < 0xf0 => 3, _ => 4 };
        uint v = more switch { 0 => m[at], 1 => m[at] & 0x3fu, 2 => m[at] & 0x1fu, 3 => m[at] & 0xfu, _ => 0 };
        at++;
        for (; more > 0; more--) v = v << 8 | m[at++];
        return v;
    }

    static int Lost(InstanceSessionPoe2 s)
    {
        int before = s.PlayerLife;
        Assert.InRange(before, 1000, 10_000);
        for (double t = 0.05; t < 1.9; t += 0.05) s.Tick(t);
        return before - s.PlayerLife;
    }

    [Theory]
    [InlineData(1, 25)]     // 134 %, capped at 75
    [InlineData(65, 26)]    // 134 − 60 = 74
    public void The_same_fire_hit_takes_less_with_the_gear_and_the_sheet_shows_why(int areaLevel, int percentTaken)
    {
        int penalty = Poe2CombatRules.ResistancePenalty(areaLevel);
        Assert.Equal(200 * (100 - penalty) / 100, Lost(Session(worn: false, areaLevel)));

        var s = Session(worn: true, areaLevel);
        var first = s.Tick(0);
        Assert.Equal(200 * percentTaken / 100, Lost(s));
        Assert.Equal(100 - percentTaken, Sent(first, 0x12c));
        Assert.Equal(134 + penalty, Sent(first, Protocol.Poe2Build.Stat(0x7df)));
        Assert.Equal(75, Sent(first, 0x8b));
    }

    [Fact]
    public void Every_defence_on_the_sheet_is_the_one_a_hit_uses()
    {
        var s = Session(worn: true, 65);
        var sent = s.Tick(0);
        foreach (var (type, keys) in InstanceSessionPoe2.ResistanceKeys) Assert.Equal(s.PlayerResistance(type, 0), Sent(sent, keys.Capped));
        Assert.Equal((-20, 40, -60), (Sent(sent, 0x12b), Sent(sent, 0x12e), Sent(sent, 0x12d)));   // chaos has no penalty
        Assert.Equal((int)Math.Round(s.PlayerArmour(0)), Sent(sent, Poe2CharacterStats.Armour));
        Assert.Equal((int)Math.Round(s.PlayerEvasion(0)), Sent(sent, Poe2CharacterStats.EvasionRating));
        // Vectors of the client's own calculators (0x142757ea0, 0x142756be0): 2000 armour against a hit of 600.
        Assert.Equal(25, Sent(sent, InstanceSessionPoe2.PhysicalReductionEstimateKey));
        Assert.Equal((int)Math.Round(95 * 1507 / (1507 + 4 * 1500.0)), Sent(sent, InstanceSessionPoe2.EvadeEstimateKey));
    }

    // The panel's big number (CharacterPanelStats rows 37, 39 and 103) is display_effective_block_%, block_% is its popup's
    // first line (row 38). All four alike, or 0x14263ce50 shows projectiles apart.
    [Theory]
    [InlineData(true, 26)]
    [InlineData(false, 0)]
    public void The_block_chance_of_a_shield_is_the_sheets_effective_one_too(bool shield, int block)
    {
        var s = Session(worn: false, 1, shield: shield);
        var sent = s.Tick(0);
        Assert.Equal(block, s.PlayerBlockChance(0));
        foreach (uint key in new uint[] { 0x3ad, 0x54ee, 0x429, 0x54f1 }) Assert.Equal(block, Sent(sent, Protocol.Poe2Build.Stat(key)));
    }

    [Fact]
    public void The_sheet_is_sent_again_only_when_a_defence_changes()
    {
        var s = Session(worn: true, 1, Poe2DamageType.Physical);
        s.Tick(0);
        Assert.Null(Sent(Enumerable.Range(1, 8).SelectMany(i => s.Tick(i * 0.1)), 0x12c));
        s.BonusPlayerStats["base_maximum_fire_damage_resistance_%"] = 5;
        var sent = Enumerable.Range(9, 6).SelectMany(i => s.Tick(i * 0.1)).ToList();
        Assert.Equal(80, Sent(sent, 0x12c));
        Assert.Equal(134, Sent(sent, Protocol.Poe2Build.Stat(0x7df)));
    }

    [Fact]
    public void Without_the_combat_rules_a_hit_uses_no_defences_and_the_sheet_shows_none() =>
        Assert.Null(Sent(Session(worn: true, 1, rules: false).Tick(0), 0x12c));
}
