using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The skills a belt triggers at the use of a flask (InstanceSessionPoe2.FlaskSkills.cs): Keelhaul's Geyser and the Conquerors'
/// Blood Nova, each with the line and without it.</summary>
[Collection(SharedState.Name)]
public class FlaskSkillsPoe2Tests : SharedState
{
    // What a belt triggers is off until a client has shown it.
    public FlaskSkillsPoe2Tests() => InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(',', InstanceSessionPoe2.ItemSkillsUnseen));

    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    const string GeyserLine = "trigger_geyser_on_flask_use", NovaLine = "display_trigger_blood_nova_on_using_life_flask", None = "stun_threshold_+";
    const byte Life = 0, Mana = 1;

    // A belt with the line, a life and a mana flask full of charges, and a dummy at each cell; the player stands at (200, 200).
    static InstanceSessionPoe2 With(string line, int itemLevel, params (int X, int Y)[] cells)
    {
        // Blood Nova's line is one of the general table (the Conquerors'), Geyser's only Keelhaul's.
        var type = ItemWorldPoe2.Base("Linen Belt");
        var belt = (line == NovaLine ? ItemWorldPoe2.Item(type, [ItemWorldPoe2.With((line, 1))]) : Low.Worn(type, (line, 1))) with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BeltRow) };
        SavedItem Flask(string id, byte x) => ItemWorldPoe2.Item(ItemWorldPoe2.Types["Metadata/Items/Flasks/" + id]) with { InventoryId = 12, X = x };
        var s = ItemWorldPoe2.World([belt, Flask("FourFlaskLife1", Life), Flask("FourFlaskMana1", Mana)], monsters: ItemWorldPoe2.Dummies(null, cells), roll: 0.999);
        s.GroundEffectsEnabled = true;
        s.Tick(0.5);
        var flasks = (Poe2Inventory)SkillsEastWorldPoe2.Field(s, "_flasks")!;
        foreach (var f in s.Flasks.ToList()) flasks.Replace(f.Id, f.Item with { Charges = 60 });
        return s;
    }

    static void Use(InstanceSessionPoe2 s, byte flask, double at) => s.Handle(Convert.FromHexString($"008C00000000{flask:X2}"), at);
    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t <= to + 1e-9; t += 0.05) s.Tick(t); }
    static Poe2Gems.Combat Level(string effect, int level) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).At(level)!.Combat!;

    [Theory]
    [InlineData(Life)]
    [InlineData(Mana)]
    public void Using_a_flask_opens_a_geyser_round_the_player(byte flask)
    {
        if (Off) return;
        (int Near, int Far, int Out) Lost(string line)
        {
            var s = With(line, 1, (203, 200), (240, 200));
            int near = s.MonsterLife(0), far = s.MonsterLife(1);
            Use(s, flask, 1);
            int spouts = s.Geysers;
            Run(s, 1, 9);
            Assert.Equal(0, s.Geysers);
            return (near - s.MonsterLife(0), far - s.MonsterLife(1), spouts);
        }
        var (least, most) = Level("GeyserPlayer", 1).Sets![0].Damage!["cold"];
        Assert.Equal(least, most);
        Assert.Equal((6000 / 150 * least, 0, 1), Lost(GeyserLine));
        Assert.Equal((0, 0, 0), Lost(None));
    }

    [Fact]
    public void Fifteen_geysers_at_most()
    {
        if (Off) return;
        var s = With(GeyserLine, 1, (203, 200));
        for (int n = 1; n <= 17; n++)
        {
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "GeyserOnFlask", 1.0)!) { }
            Assert.Equal(Math.Min(15, n), s.Geysers);
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(45, 11)]
    public void A_life_flask_sends_a_nova_of_a_quarter_of_the_life(int itemLevel, int level)
    {
        if (Off) return;
        (int Life, int Near, int Far, double Blood) Lost(string line, byte flask)
        {
            var s = With(line, itemLevel, (210, 200), (260, 200));
            s.SetPools(life: 41);
            int near = s.MonsterLife(0), far = s.MonsterLife(1);
            Use(s, flask, 1);
            int left = s.PlayerLife;
            s.Tick(1.01);
            return (41 - left, near - s.MonsterLife(0), far - s.MonsterLife(1), s.MonsterCorruptedBlood(0));
        }
        // 41 × 25 / 100 in whole points; the level's multiplier in ten thousandths.
        double hit = 10 * (1 + Level("TriggeredBloodNovaFromLifeFlaskPlayer", level).Sets![0].Multiplier / 10000.0);
        var (life, dealt, beyond, blood) = Lost(NovaLine, Life);
        Assert.Equal((10, 0), (life, beyond));
        Assert.InRange(dealt, Math.Floor(hit), Math.Ceiling(hit));
        Assert.InRange(blood, Math.Floor(hit), Math.Ceiling(hit));
        Assert.Equal((0, 0, 0, 0), Lost(NovaLine, Mana));
        Assert.Equal((0, 0, 0, 0), Lost(None, Life));
    }

    [Fact]
    public void The_nova_waits_four_seconds_and_leaves_a_pool_for_eight()
    {
        if (Off) return;
        var s = With(NovaLine, 1, (210, 200));
        int Pools(double at) { s.Tick(at); return s.GroundEffectsNow.Count(g => g.Type == "Blood" && !g.Hostile); }
        Use(s, Life, 1);
        Assert.Equal(1, Pools(1.1));
        Run(s, 1.1, 1.6);
        // 605 a minute (GrantedEffectStatSetsPerLevel 38821), nothing raises it.
        Assert.Equal(605 / 60.0, s.MonsterSpellDot(0), 3);
        Use(s, Life, 3);
        Assert.Equal(1, Pools(3.1));
        Use(s, Life, 5.1);
        Assert.Equal(2, Pools(5.2));
        Run(s, 5.2, 9.2);
        Assert.Equal(1, Pools(9.25));
        Run(s, 9.25, 13.2);
        Assert.Equal(0, Pools(13.3));
    }
}
