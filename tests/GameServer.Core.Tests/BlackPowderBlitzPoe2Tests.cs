using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Black Powder Blitz of Shankgonne (InstanceSessionPoe2.BlackPowderBlitz.cs), used from the worn boots.</summary>
[Collection(SharedState.Name)]
public class BlackPowderBlitzPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100 || PresetWorldPoe2.Gems.Triggered("BlackPowderBlitzPlayer") is null;
    const int Full = 100_000_000;
    const string Effect = "BlackPowderBlitzReservationPlayer";
    static readonly uint Leap = InstanceSessionPoe2.ModSkillId(Poe2Equipment.BootsRow) | 0x1000;

    // The boots with the line that grants the skill and no other, and what else is worn; nothing is critical.
    static InstanceSessionPoe2 World(int itemLevel, bool worn, SavedItem? other, IReadOnlyList<SavedGem>? gems, params (int, int)[] cells)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("");
        var own = ItemWorldPoe2.Uniques.ByName("Shankgonne")!;
        var grant = own.Mods.Single(m => ItemWorldPoe2.ModSkills.Of(m.Hash)?.Effect == Effect);
        var boots = ItemWorldPoe2.Item(ItemWorldPoe2.Types[own.Base], [new SavedMod(grant.Hash, [.. grant.Stats.Select(x => x.Max)])], unique: true, word: own.Word)
            with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BootsRow) };
        List<SavedItem> items = [];
        if (worn) items.Add(boots);
        if (other is not null) items.Add(other);
        var s = ItemWorldPoe2.World(items, CharacterClass.Mercenary, ItemWorldPoe2.Dummies(null, cells), gems, roll: 0.5);
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        return s;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 60.0) s.Tick(t); }

    static void Jump(InstanceSessionPoe2 s, double at, int x = 30, int y = 0)
    {
        s.Handle(PresetWorldPoe2.UseAt(Leap, x, y), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
    }

    [Theory]
    [InlineData(1, 1, 15, 28)]
    [InlineData(90, 20, 521, 967)]
    public void The_round_burns_and_blinds_where_the_leap_begins(int itemLevel, int level, int min, int max)
    {
        if (Off) return;
        var hit = PresetWorldPoe2.Gems.Triggered("BlackPowderBlitzPlayer")!.At(level)!.Combat!;
        Assert.Equal((min, max), hit.Sets![0].Damage["physical"]);
        // 24 units are 22.1 cells: the first two are within them, the third is where the leap ends.
        {
            var none = World(itemLevel, false, null, null, (205, 200));
            Jump(none, 1);
            Run(none, 1.01, 2.5);
            Assert.Equal((Full, (200, 200)), (none.MonsterLife(0), none.Walk.Cell(2.5)));
        }
        var s = World(itemLevel, true, null, null, (205, 200), (200, 219), (275, 206));
        Jump(s, 1);
        Run(s, 1.01, 1.06);
        foreach (int i in new[] { 0, 1 })
        {
            Assert.InRange(Full - s.MonsterLife(i), min, max * 1.05 + 1);
            Assert.True(s.MonsterBlinded(i, 1.06));
            Assert.True(s.MonsterSpellDot(i) > 0);                       // always ignites
        }
        Run(s, 1.06, 2.5);
        Assert.Equal(Full, s.MonsterLife(2));
        Assert.False(s.MonsterBlinded(2, 2.5));
    }

    [Fact]
    public void The_leap_goes_75_cells_by_the_clips_motion_once_a_cooldown()
    {
        if (Off) return;
        var s = World(1, true, null, null, (300, 300));
        var record = s.PlayerSkills.Single(k => k.Id == Leap);
        Assert.Contains((Protocol.Poe2Build.Stat(0x5c54), 75), record.SkillStats!);
        Jump(s, 1);
        Run(s, 1.01, 1.5);
        Assert.InRange(s.Walk.Cell(1.5).X, 200 + 75 * 0.80, 200 + 75 * 0.83);      // 408 of its 500 units at half the time
        Assert.False(s.Rolling(1.5));                                           // no dodge roll
        Run(s, 1.5, 2.2);
        Assert.InRange(s.Walk.Cell(2.2).X, 274, 276);
        Assert.Equal(200, s.Walk.Cell(2.2).Y);
        double cooldown = PresetWorldPoe2.Gems.Triggered("BlackPowderBlitzPlayer")!.At(1)!.Combat!.CooldownMs / 1000.0;
        Assert.Equal(4.5, cooldown);
        var there = s.Walk.Cell(2.2);
        Jump(s, 4, -30);
        Run(s, 4.01, 5.3);
        Assert.Equal(there, s.Walk.Cell(5.3));
        Jump(s, 5.7, -30);
        Run(s, 5.71, 7);
        Assert.InRange(s.Walk.Cell(7).X, there.X - 76, there.X - 74);
    }

    // dodge_roll_is_replaced_by_black_powder_blitz among the player's stats, which the client's dodge key asks (0x1401ae6aa).
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void The_boots_tell_the_client_that_the_leap_replaces_the_dodge_roll(bool worn, int flag)
    {
        if (Off) return;
        var s = World(1, worn, null, null, (300, 300));
        Assert.Equal(flag, s.PlayerObject.Stats!.Where(x => x.Key == Protocol.Poe2Build.Stat(0x5854)).Select(x => x.Value).SingleOrDefault());
    }

    // The final movement_velocity_+permyriad of the player's stat list.
    static int Speed(InstanceSessionPoe2 s) => (int)typeof(InstanceSessionPoe2).GetProperty("MovementPermyriad", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;

    [Fact]
    public void Movement_speed_makes_the_leap_longer_and_shorter_in_time()
    {
        if (Off) return;
        // The way and the speed by the square root of the movement speed: 44 % more are 20 %.
        var s = World(1, true, null, null, (300, 300));
        int permyriad = Speed(s);
        double root = Math.Sqrt(1 + permyriad / 10000.0);
        Assert.Equal(1 / root, (double)WornStats.Call(s, "BlitzSeconds")!, 6);
        var mod = ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Amulet"), [ItemWorldPoe2.With(("base_movement_velocity_+%", 44))]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.AmuletRow) };
        var fast = World(1, true, mod, null, (300, 300));
        int more = Speed(fast);
        Assert.True(more > permyriad);
        double quick = Math.Sqrt(1 + more / 10000.0);
        Jump(fast, 1);
        Run(fast, 1.01, 1 + 1 / quick + 0.1);
        Assert.InRange(fast.Walk.Cell(1 + 1 / quick + 0.1).X, 200 + (int)(75 * quick) - 1, 200 + (int)(75 * quick) + 1);
    }

    [Fact]
    public void The_round_sets_off_grenades_in_its_area()
    {
        if (Off) return;
        var bow = ItemWorldPoe2.Item(ItemWorldPoe2.Types[East.Best(Poe2Items.CrossbowWieldable)]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
        var gem = new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Explosive Grenade" && g.Kind == Poe2Gems.SkillKind).Hash, 1, 0);
        // A grenade 20 cells away; the monster beside it is out of the round's own area.
        double Bursts(bool leaps)
        {
            var s = World(1, true, bow, [gem], (231, 200));
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.01);
            (double At, int Loss) most = (0, 0);
            bool leapt = false;
            for (double t = 1.02; t < 7; t += 1 / 60.0)
            {
                if (leaps && !leapt && t >= 3) { Jump(s, t, 0, 30); leapt = true; }
                int before = s.MonsterLife(0);
                s.Tick(t);
                if (before - s.MonsterLife(0) > most.Loss) most = (t, before - s.MonsterLife(0));
            }
            return most.At;
        }
        double alone = Bursts(false);
        Assert.True(alone > 3.5, $"{alone}");
        Assert.InRange(Bursts(true), 3, 3.4);
    }
}
