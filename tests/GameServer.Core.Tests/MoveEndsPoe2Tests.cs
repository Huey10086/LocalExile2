using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Where leaps, charges and jumps back end near walls (Poe2MoveEnd; PORTING-POE2.md, "Where a leap or a charge ends"). The ground
// here: open up to x = 204, a gap from 205 to 209 (closed to feet, open to projectiles), open again to 214, then a wall.
public sealed class MoveEndsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static bool Lands(int x, int y) => x is < 205 or (> 209 and < 215);
    static bool Crosses(int x, int y) => x < 215;
    static Poe2Pathfinder.Area Layer(Func<int, int, bool> open) => new(460, 460, (x, y) => open(x, y) ? 255 : 0);

    static Poe2Gems.Gem Gem(string name, params string[] types) =>
        new("Metadata/Items/Gems/SkillGem1", 1, name, 1, 1, 1, 1, Poe2Gems.SkillKind, 1, 100, 0, 0, new Poe2Gems.Effect(1, name, 1, name, name),
            [new Poe2Gems.Level(1, 1, [1], new(0, 0, [new(0, 3, Flags: Poe2Gems.HitFlags.Area)]))], SkillTypes: types);

    static readonly Poe2Gems.Gem Leap = Gem("Leap Slam", "Attack", "Melee", "Slam", "Area", "Travel", "Jumping");
    static readonly Poe2Gems.Gem Charge = Gem("Shield Charge", "Attack", "Melee", "Area", "Travel", "Channel");
    static readonly Poe2Gems.Gem Escape = Gem("Escape Shot", "Attack", "RangedAttack", "Area", "Jumping");

    static readonly Poe2Gems.Gem Disengage = Gem("Disengage", "Attack", "Melee", "Jumping") with { Levels = [new Poe2Gems.Level(1, 1, [1],
        new(0, -10, [new(0, 3, Flags: Poe2Gems.HitFlags.Area)]))] };

    static (int X, int Y) EndOf(Poe2Gems.Gem gem, int aim, bool layer)
    {
        int[] gems = [Poe2Gems.Encode(gem.Row, 1, 0)];
        var table = new Poe2Gems([gem], []);
        var warrior = Poe2Classes.Of(CharacterClass.Warrior);
        var hand = new InstanceGemsPoe2.Hand(Poe2StartingSkills.MainHandStats(warrior, null), 0);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: warrior.Index,
                Skills: [.. Poe2StartingSkills.For(warrior), .. InstanceGemsPoe2.Skills(table, gems, hand)]),
            random: new Random(1), gems: gems, gemTable: table, walkable: Lands)
        {
            ProjectileLayer = layer ? Layer(Crosses) : null,
            WalkArea = new(460, 460, (x, y) => !Lands(x, y) ? 0 : x == 204 ? 1 : 255),   // the edge of the gap is narrow ground
        };
        session.Handle(AreaGenerated, 0);
        session.Handle(Convert.FromHexString("01A500" + InstanceGemsPoe2.GemSkillId(0).ToString("X8") + "0400FF00" + aim.ToString("X8") + 0.ToString("X8")), 0);
        session.Handle(Convert.FromHexString("01AC00"), 0.01);   // the button let go: one use
        for (double t = 0.05; t < 4; t += 0.05) session.Tick(t);
        return session.Walk.Cell(4);
    }

    public static TheoryData<string, int, bool, int> Moves()
    {
        var data = new TheoryData<string, int, bool, int>();
        foreach (string move in (string[])["leap", "charge"])
        {
            data.Add(move, 3, true, 203);
            data.Add(move, 7, true, 204);     // the gap is no place to end
            data.Add(move, 12, true, 212);    // over it
            data.Add(move, 25, true, 214);    // before the wall
            data.Add(move, 12, false, 204);   // no projectile layer known: the walk layer stands in
        }
        data.Add("escape", 7, true, 204);
        data.Add("escape", 12, true, 204);     // a jump back crosses no gap
        data.Add("disengage", 3, true, 203);
        data.Add("disengage", 12, true, 203);  // and Disengage's not the narrow edge either
        return data;
    }

    [Theory, MemberData(nameof(Moves))]
    public void The_players_leaps_and_charges_end_on_open_ground(string move, int cells, bool layer, int end) =>
        Assert.Equal((end, 200), move switch
        {
            "leap" => EndOf(Leap, cells, layer),
            "charge" => EndOf(Charge, cells, layer),
            "disengage" => EndOf(Disengage, -cells, layer),
            _ => EndOf(Escape, -cells, layer),
        });

    [Theory]
    [InlineData(207, 204)]
    [InlineData(212, 212)]
    [InlineData(230, 214)]
    public void The_monsters_leaps_and_charges_end_on_open_ground(int target, int end)
    {
        Assert.Equal((end, 200), BossBodyMovesPoe2.DashDestination((200, 200), (target, 200), 0, 0, 0, Lands, Crosses));
        Assert.Equal((end, 200), BossBodyMovesPoe2.ShieldChargeEnd((200, 200), (target, 200), 0, Lands, Crosses));
    }

    [Fact]
    public void The_line_is_the_clients()
    {
        // 0x1422fe230: the mover's own cell first, the shorter axis steps when -(longer / 2) + shorter * n passes 0.
        List<(int, int)> Line((int X, int Y) to)
        {
            var cells = new List<(int, int)>();
            Poe2MoveEnd.Of((0, 0), to, (_, _) => true, (x, y) => { cells.Add((x, y)); return true; });
            return cells;
        }
        Assert.Equal([(0, 0), (1, 0), (2, 1), (3, 1), (4, 2)], Line((4, 2)));
        Assert.Equal([(0, 0), (0, -1), (-1, -2), (-1, -3), (-2, -4)], Line((-2, -4)));
        Assert.Equal((0, 0), Poe2MoveEnd.Of((0, 0), (9, 3), (_, _) => true, (_, _) => false));   // a mover inside a wall stays
    }
}
