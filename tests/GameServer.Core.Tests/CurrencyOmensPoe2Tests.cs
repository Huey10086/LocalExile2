using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The omens that act without a currency (InstanceSessionPoe2.Omens.cs), made active and spent through the client's
/// messages and the monsters' own hits.</summary>
public class CurrencyOmensPoe2Tests
{
    const uint Main = 1, FlaskBar = 12;
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly uint[] Starts = [0, 525, 1760, 3781];
    static readonly Poe2Areas.Area Map = new("MapTest", 1, 65, [], Act: Poe2ProgressionRules.EndgameAct);

    static Poe2Items.ItemType Omen(string id, uint hash) => new("Metadata/Items/Currency/" + id, (int)hash, id, hash, 1, 1, 1, 1, ["Base", "Stack", "Toggleable", "Usable"], 10);
    static readonly Poe2Items.ItemType Resurgence = Omen(InstanceSessionPoe2.OmenResurgence, 0x701), Refreshment = Omen(InstanceSessionPoe2.OmenRefreshment, 0x702),
        Amelioration = Omen(InstanceSessionPoe2.OmenAmelioration, 0x703);
    static readonly Poe2Items.ItemType LifeFlask = new(Poe2Items.LesserLifeFlask, 2623, "Lesser Life Flask", 2593649162, 1, 2, 1, 36521, ["Base", "Mods", "Charges", "Flask"], Flask: new(1, 20, 0, 20, 60, 10));
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Resurgence, Refreshment, Amelioration, LifeFlask }.ToDictionary(t => t.Id);


    // A pool of the session, a field or a property.
    static void Set(InstanceSessionPoe2 s, string pool, int value)
    {
        if (typeof(InstanceSessionPoe2).GetField(pool, BindingFlags.Instance | BindingFlags.NonPublic) is { } field) field.SetValue(s, value);
        else typeof(InstanceSessionPoe2).GetProperty(pool, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(s, value);
    }
    static int Of(InstanceSessionPoe2 s, string pool) => (int)(typeof(InstanceSessionPoe2).GetField(pool, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(s)
        ?? typeof(InstanceSessionPoe2).GetProperty(pool, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s))!;

    static InstanceSessionPoe2 Fight(int hit, Poe2Items.ItemType omen, bool active, int stack = 2, List<IReadOnlyList<SavedItem>>? saves = null, List<SavedWithItems>? together = null, Action<uint, uint>? onProgress = null, params SavedItem[] more)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(205, 200, 1000, MonsterObjectPoe2.BaseComponents), variety, null,
            new Poe2Monsters.Attack(hit, hit, 2000, 7, 21391, 26777));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, Experience: 1025,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), itemTypes: Types, monsters: [zombie], random: new Random(1),
            levelStarts: Starts, area: Map, items: [new SavedItem(Main, 0, 0, omen.Hash, stack), .. more], onItems: saves is null ? null : saves.Add, onProgress: onProgress) { ProgressionRules = true, OnWithItems = together is null ? null : together.Add };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        if (active)
        {
            s.Handle(Convert.FromHexString("007000" + Main.ToString("X8") + s.MainInventory.Single().Id.ToString("X8")), -1);
            Assert.Equal([omen.Id], s.ActiveOmens);
        }
        return s;
    }

    static int Left(InstanceSessionPoe2 s) => s.MainInventory.Sum(e => e.Item.StackSize);

    [Fact]
    public void Resurgence_fills_the_life_once_when_it_falls_to_low_life()
    {
        foreach (bool active in new[] { false, true })
        {
            var s = Fight(12, Resurgence, active);
            int full = s.PlayerLife, low = (int)(s.Sheet.MaximumLife * InstanceSessionPoe2.LowLifeFraction);
            bool healed = false;
            double t = 0;
            int before = full;
            while (t < 60 && s.PlayerLife > 0 && !healed)
            {
                s.Tick(t += 0.05);
                if (Left(s) == 2) Assert.True(s.PlayerLife > low || !active, "it waits for low life");
                healed = s.PlayerLife == full && before < full;
                before = s.PlayerLife;
            }
            Assert.Equal(active, healed);
            Assert.Equal(active ? 1 : 2, Left(s));
            Assert.Empty(s.ActiveOmens);                                               // the second one waits for a click
            if (!active) continue;
            while (t < 120 && s.PlayerLife > 0) s.Tick(t += 0.05);
            Assert.Equal((0, 1), (s.PlayerLife, Left(s)));
        }
    }

    [Fact]
    public void Refreshment_is_spent_at_low_life_and_leaves_the_life()
    {
        var s = Fight(12, Refreshment, active: true, stack: 1);
        int low = (int)(s.Sheet.MaximumLife * InstanceSessionPoe2.LowLifeFraction);
        double t = 0;
        while (t < 60 && s.PlayerLife > low) { Assert.Equal(1, Left(s)); s.Tick(t += 0.05); }
        s.Tick(t += 0.05);
        Assert.Equal(0, Left(s));
        Assert.InRange(s.PlayerLife, 1, low);
    }

    // "fully recover your Life, Mana and Energy Shield", each told to the client, and "fully recover your flask and charm charges"; the
    // spent omen is saved at once.
    [Fact]
    public void Resurgence_fills_mana_and_energy_shield_and_refreshment_the_flask()
    {
        var saves = new List<IReadOnlyList<SavedItem>>();
        var s = Fight(12, Resurgence, active: true, saves: saves);
        saves.Clear();
        Set(s, "_maximumEnergyShield", 40);
        double t = 0;
        List<byte[]> sent = [];
        while (t < 60 && Left(s) == 2)
        {
            Set(s, "_playerMana", 5);
            Set(s, "_playerEnergyShield", 0);
            sent = [.. s.Tick(t += 0.05)];
        }
        Assert.Equal(1, Left(s));
        Assert.Equal((Of(s, "_maximumMana"), 40), (s.PlayerMana, Of(s, "_playerEnergyShield")));
        foreach (var change in new[] { InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, s.PlayerMana, InstanceCombatPoe2.ManaPool), InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 40, InstanceCombatPoe2.EnergyShieldPool) })
            Assert.Contains(Convert.ToHexString(change), sent.Select(Convert.ToHexString));
        Assert.Equal(1, saves[^1].Single(i => i.TypeHash == Resurgence.Hash).Stack);

        s = Fight(12, Refreshment, active: true, saves: saves, more: new SavedItem(FlaskBar, 0, 0, LifeFlask.Hash, 1));
        Assert.NotEmpty(s.Handle(Convert.FromHexString("008C0000000000"), 0));
        int used = Assert.Single(s.Flasks).Item.Charges;
        Assert.True(used < 60);
        for (t = 0; t < 60 && Left(s) == 2;) s.Tick(t += 0.05);
        Assert.Equal((1, 60), (Left(s), Assert.Single(s.Flasks).Item.Charges));
        // Low life goes on: the rest, made active again, waits until the life has been above it.
        s.Handle(Convert.FromHexString("007000" + Main.ToString("X8") + s.MainInventory.Single().Id.ToString("X8")), t);
        Assert.Single(s.ActiveOmens);
        s.Tick(t + 0.01);
        Assert.Equal(1, Left(s));
    }

    [Fact]
    public void Amelioration_leaves_a_quarter_of_the_loss()
    {
        foreach (var (active, loss, left) in new[] { (false, 123u, 2), (true, 30u, 1) })
        {
            var saves = new List<IReadOnlyList<SavedItem>>();
            var s = Fight(500, Amelioration, active, saves: saves);
            for (double t = 0; t < 1.5; t += 0.1) s.Tick(t);
            Assert.Equal(0, s.PlayerLife);
            Assert.Equal(1025u - loss, s.Experience);
            Assert.Equal(left, Left(s));
            if (active) Assert.Equal(left, saves[^1].Single().Stack);
        }
    }

    // The omen and the experience it kept: one lost between two writes would take the omen for nothing, or keep it for the next death.
    [Fact]
    public void The_spent_omen_and_the_experience_are_one_save()
    {
        var (saves, together, alone) = (new List<IReadOnlyList<SavedItem>>(), new List<SavedWithItems>(), new List<uint>());
        var s = Fight(500, Amelioration, true, 1, saves, together, (experience, _) => alone.Add(experience));
        saves.Clear();
        for (double t = 0; t < 1.5; t += 0.1) s.Tick(t);
        Assert.Equal((0, 995u), (s.PlayerLife, s.Experience));
        Assert.Equal(995u, Assert.Single(together).Progress!.Experience);
        Assert.Empty(Assert.Single(saves));                                          // the last one of its stack
        Assert.Empty(alone);
    }
}
