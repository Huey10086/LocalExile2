using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What stops a projectile (PORTING-POE2.md, "What stops a projectile"): the level's projectile grid, not the ground
/// that is closed to walking. The scene is Zalmarath's: a body over a pit that nobody walks on.</summary>
public sealed class ShotGridPoe2Tests
{
    const int Life = 100_000, Pit = 220, Size = 400;
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    static bool Ground(int x, int y) => x < Pit;

    // The pit's columns with this projectile value, the ground open.
    static (byte[], int, int) Grid(byte pit) => ([.. Enumerable.Range(0, Size * Size).Select(i => i % Size < Pit ? (byte)5 : pit)], Size, Size);

    static readonly Poe2Gems.Gem Bolt = SpellsPoe2Tests.SpellGem("FrostboltPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Cold"], 800,
        [new("FrostboltPlayer", ["base_is_projectile"], SpellsPoe2Tests.S(("projectile_maximum_range_override", 60)),
            SpellsPoe2Tests.S(("spell_minimum_base_cold_damage", 5), ("spell_maximum_base_cold_damage", 8)))]);

    static int LifeAfter(string attack, byte? pit, int x = 240) => LifeAfter(attack, pit is { } v ? Grid(v) : null, x);

    static int LifeAfter(string attack, (byte[], int, int)? grid, int x)
    {
        bool spell = attack == "spell", wand = attack.StartsWith("wand"), armed = wand || attack is "arrow" or "crossbow";
        var row = Poe2Classes.Of(spell || wand ? CharacterClass.Witch : CharacterClass.Ranger);
        var weapon = armed ? PresetWorldPoe2.Items["Metadata/Items/Weapons/" + (wand ? "OneHandWeapons/Wands/FourWand1" : attack == "arrow" ? "TwoHandWeapons/Bows/FourBow1" : "TwoHandWeapons/Crossbows/FourCrossbow1")] : null;
        var gems = armed ? PresetWorldPoe2.Gems : new Poe2Gems(spell ? [Bolt] : [], []);
        int[] slots = spell ? [Poe2Gems.Encode(Bolt.Row, 1, 0)] : [];
        var own = Poe2StartingSkills.For(row, weapon, gems: armed ? gems : null);
        IReadOnlyList<GrantedSkillPoe2> skills = spell ? [.. own, .. InstanceGemsPoe2.Skills(gems, slots, InstanceGemsPoe2.HandOf(own))] : own;
        var boss = new Poe2Monsters.Variety("Metadata/Monsters/TitanBoss/TitanBoss", 429, [], ObjectSize: 4);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58, Mana: 48, ClassRow: row.Index, Skills: skills),
            objectType: row.ObjectType, weapon: weapon, random: new Random(1), gems: slots, gemTable: gems, itemTypes: armed ? PresetWorldPoe2.Items : null,
            walkable: Ground, monsters: [new Poe2Monster(boss.Id, 429, 2, new MonsterObjectPoe2(x, 200, Life, MonsterObjectPoe2.BaseComponents), boss)])
        { WalkArea = new Poe2Pathfinder.Area(Size, Size, (a, b) => Ground(a, b) ? 255 : 0), ShotGrid = grid };
        s.Handle(AreaGenerated, 0);
        uint skill = wand ? Poe2StartingSkills.WeaponGrantedSkillId : armed ? Poe2StartingSkills.WeaponAttackId : InstanceGemsPoe2.FirstGemSkillId;
        s.Handle(attack == "wand at the ground" ? Convert.FromHexString($"01A500{skill:X8}0400FF00{x - 200:X8}{0:X8}")
            : PresetWorldPoe2.UseOn(skill, s.MonsterId(0), x, 200), 0);
        s.Handle(InstanceCombatPoe2Tests.Release, 0);
        for (double t = 0; t < 4; t += 1 / 30.0) s.Tick(t);
        return s.MonsterLife(0);
    }

    // Over the pit the plain shots (one stat set, so nothing that goes off at the edge), the wand's bolt and a spell's reach him.
    [Theory]
    [InlineData("arrow")]
    [InlineData("crossbow")]
    [InlineData("wand")]
    [InlineData("wand at the ground")]
    [InlineData("spell")]
    public void A_body_over_a_pit_is_hit(string attack)
    {
        if (attack != "spell" && !PresetWorldPoe2.Ready) return;
        Assert.True(LifeAfter(attack, 5) < Life);
    }

    // A wall stops them; so does ground too narrow for them: the client needs a value above the collision radius (arrow 1,
    // Frostbolt 2, 0x1420f4852: it stops where size + 1 is above the ground's value). The crossbow's own bolt has radius 0, and the
    // client copies the row's radius into the projectile's size as it is (0x141d0d445, 0x141d091f1, 0x141d09e7d): value 1 lets it by.
    [Theory]
    [InlineData("arrow", 0, false)]
    [InlineData("arrow", 1, false)]
    [InlineData("arrow", 2, true)]
    [InlineData("crossbow", 0, false)]
    [InlineData("crossbow", 1, true)]
    [InlineData("crossbow", 2, true)]
    [InlineData("wand", 0, false)]
    [InlineData("wand", 2, false)]
    [InlineData("wand", 3, true)]
    [InlineData("wand at the ground", 2, false)]
    [InlineData("wand at the ground", 3, true)]
    [InlineData("wand at the ground", 0, false)]
    [InlineData("spell", 0, false)]
    [InlineData("spell", 2, false)]
    [InlineData("spell", 3, true)]
    public void A_wall_stops_a_projectile(string attack, byte value, bool hit)
    {
        if (attack != "spell" && !PresetWorldPoe2.Ready) return;
        Assert.Equal(hit, LifeAfter(attack, value) < Life);
    }

    // Beside a wall (value 1 where the player stands and on the next cells): a projectile starts at the hand, walked out over every
    // cell of value 1 and more, and only the cells it steps into from there ask for its size. A strip that goes on past the hand
    // stops it.
    [Theory]
    [InlineData("arrow", 201, true)]
    [InlineData("wand", 201, true)]
    [InlineData("wand at the ground", 201, true)]
    [InlineData("spell", 201, true)]
    [InlineData("arrow", 212, false)]
    [InlineData("wand", 212, false)]
    [InlineData("wand at the ground", 212, false)]
    [InlineData("spell", 212, false)]
    public void Beside_a_wall_a_projectile_leaves_the_hand(string attack, int narrow, bool hit)
    {
        if (attack != "spell" && !PresetWorldPoe2.Ready) return;
        (byte[], int, int) strip = ([.. Enumerable.Range(0, Size * Size).Select(i => i % Size <= narrow ? (byte)1 : (byte)5)], Size, Size);
        Assert.Equal(hit, LifeAfter(attack, strip, 219) < Life);
    }

    // A wall right beside the shooter still takes what is shot into it: the walk to the hand ends before it.
    [Theory]
    [InlineData("arrow")]
    [InlineData("crossbow")]
    [InlineData("wand")]
    [InlineData("wand at the ground")]
    [InlineData("spell")]
    public void A_shot_into_the_wall_beside_the_player_stops(string attack)
    {
        if (attack != "spell" && !PresetWorldPoe2.Ready) return;
        foreach (int first in new[] { 201, 202 })
        {
            (byte[], int, int) wall = ([.. Enumerable.Range(0, Size * Size).Select(i => i % Size < first ? (byte)1 : i % Size < first + 2 ? (byte)0 : (byte)5)], Size, Size);
            Assert.Equal(Life, LifeAfter(attack, wall, 219));
        }
    }

    // Without a projectile grid (a captured level) the walk map stands in.
    [Theory]
    [InlineData("arrow")]
    [InlineData("spell")]
    public void Without_a_grid_the_walk_map_stops_it(string attack)
    {
        if (attack != "spell" && !PresetWorldPoe2.Ready) return;
        Assert.Equal(Life, LifeAfter(attack, null));
    }
}
