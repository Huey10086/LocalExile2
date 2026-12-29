using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What Dusk Vigil, Earthbound, Choir of the Storm and Murkshaft trigger (InstanceSessionPoe2.UniqueWeaponTriggers): each with the
/// line and without it, at the level the item level gives.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponCastTriggersPoe2Tests : SharedState
{
    // What the weapons trigger is off until a client has shown it.
    public UniqueWeaponCastTriggersPoe2Tests() => InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(',', InstanceSessionPoe2.ItemSkillsUnseen));

    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    const int Full = 100_000_000;

    static SavedItem Of(string unique, int level, string stat, int value)
    {
        string id = ItemWorldPoe2.Uniques.All.First(u => u.Name == unique).Base;
        var type = ItemWorldPoe2.Types.Values.First(t => t.Id == id);
        return Low.Worn(type, (stat, value)) with { ItemLevel = (byte)level, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static InstanceSessionPoe2 World(IReadOnlyList<SavedItem> items, CharacterClass @class, string? gem, double roll, params (int X, int Y)[] cells)
    {
        var s = ItemWorldPoe2.World(items, @class, ItemWorldPoe2.Dummies(null, cells), gem is null ? null : [new SavedGem(Bench.GemOf(gem).Hash, 1, 0)], roll);
        (s.DebuffRandom, s.MaimRandom) = (new ItemWorldPoe2.Always(0), new ItemWorldPoe2.Always(0));
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.5);
        return s;
    }

    static Poe2Gems.Combat Level(string effect, int level) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).At(level)!.Combat!;

    static void SetLife(InstanceSessionPoe2 s, int i, int life) =>
        ((int[])typeof(InstanceSessionPoe2).GetField("_monsterLife", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[i] = life;

    // The first loss of the i-th monster after a use at the monster 0, and when.
    static (int Loss, double At) Used(InstanceSessionPoe2 s, uint skill, int i, (int X, int Y) at, double until = 5)
    {
        int before = s.MonsterLife(i);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), at.X, at.Y), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.01);
        for (double t = 1.02; t < until; t += 1 / 60.0)
        {
            s.Tick(t);
            if (s.MonsterLife(i) != before) return (before - s.MonsterLife(i), t);
        }
        return (0, double.NaN);
    }

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(45, 11, false)]
    [InlineData(45, 11, true)]
    public void Casting_a_spell_puts_an_ember_above_the_player(int itemLevel, int level, bool defaults)
    {
        if (Off) return;
        if (defaults) InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(null);
        const string Stat = "local_display_triggers_level_x_ember_fusillade_on_spell_cast";
        var (least, most) = Level("UniqueDuskVigilTriggeredBlazingClusterPlayer", level).Sets![0].Damage!["fire"];
        // The nova itself does not reach the monster.
        (int Loss, double At) Cast(int on, double x) => Used(World([Of("Dusk Vigil", itemLevel, Stat, on)], CharacterClass.Sorceress, "IceNovaPlayer", x, (240, 200)),
            InstanceGemsPoe2.GemSkillId(0), 0, (240, 200));
        var ember = Cast(1, 0.5);
        Assert.InRange(ember.Loss, 2 * least, 2 * most);      // the ember and its explosion, as the gem's
        Assert.InRange(ember.At, 1 + 1.3, 1 + 1.3 + 1.5);     // it hovers for 1.3 seconds
        Assert.Equal(0, Cast(0, 0.5).Loss);
    }

    [Theory]
    [InlineData("Earthbound", 1, 1, false)]
    [InlineData("Earthbound", 45, 11, false)]
    [InlineData("Choir of the Storm", 45, 11, false)]
    [InlineData("Earthbound", 45, 11, true)]
    [InlineData("Choir of the Storm", 45, 11, true)]
    public void A_critical_hit_calls_a_lightning_bolt(string unique, int itemLevel, int level, bool defaults)
    {
        if (Off) return;
        if (defaults) InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(null);
        const string Stat = "local_display_triggers_level_x_lightning_bolt_on_critical_strike";
        var (least, most) = Level("UniqueBreachLightningBoltPlayer", level).Sets![0].Damage!["lightning"];
        // The monster beside the one attacked: only the bolt's area reaches it.
        int Beside(int on, double roll)
        {
            var s = World([Of(unique, itemLevel, Stat, on)], CharacterClass.Sorceress, "FireballPlayer", roll, (215, 200), (215, 200));
            return Used(s, InstanceGemsPoe2.GemSkillId(0), 0, (215, 200), 3) is var first ? Full * 2 - s.MonsterLife(0) - s.MonsterLife(1) : 0;
        }
        int without = Beside(0, 0), with = Beside(1, 0);
        // Its own hits on the two are critical too: 100% more.
        Assert.InRange(with - without, least * 2, most * 2 * 2);
        Assert.Equal(Beside(0, 0.999), Beside(1, 0.999));      // none without a critical hit
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(45, 11)]
    public void Killing_a_shocked_enemy_sends_sparks_from_where_it_was(int itemLevel, int level)
    {
        if (Off) return;
        const string Stat = "local_display_triggers_level_x_spark_on_killing_shocked_enemy_with_enemy_location_as_origin";
        var set = Level("UniqueEarthboundTriggeredSparkPlayer", level).Sets![0];
        var (least, most) = set.Damage!["lightning"];
        // Behind it a monster in every cell across the sparks' way, as they have no body: a spark strikes the one whose cell it enters.
        // The Fireball's explosion does not reach them.
        (int Sparks, List<int> Hits) Behind(int on, bool shocked)
        {
            var s = World([Of("Earthbound", itemLevel, Stat, on)], CharacterClass.Sorceress, "FireballPlayer", 0.5, [(214, 200), .. Enumerable.Range(0, 180).Select(k => (236, 110 + k))]);
            SetLife(s, 0, 1);
            if (shocked) InfusionsPoe2Tests.Afflict(s, 0, "ShockUntil", 9);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 214, 200), 1);       // the staff has no attack of its own
            s.Handle(Convert.FromHexString("01AC00"), 1.01);
            var had = Enumerable.Range(1, 180).Select(k => s.MonsterLife(k)).ToArray();
            var hits = new List<int>();
            for (double t = 1.02; t < 5; t += 1 / 60.0)
            {
                s.Tick(t);
                for (int k = 0; k < 180; k++)
                    if (had[k] - s.MonsterLife(k + 1) is > 0 and var lost) { hits.Add(lost); had[k] -= lost; }
            }
            Assert.Equal(0, s.MonsterLife(0));
            // From where the enemy was, not from the player's own cell at 200.
            Assert.All(s.LastSparks, k => Assert.True(Poe2SparkPath.At(k.Flight, 0).X >= 214));
            return (s.LastSparks.Count, hits);
        }
        var (sparks, struck) = Behind(1, true);
        Assert.Equal(set.Stats["base_number_of_projectiles"], sparks);
        Assert.InRange(struck.Count, 1, sparks);
        Assert.All(struck, lost => Assert.InRange(lost, least, most));
        foreach (var (on, shocked) in new[] { (1, false), (0, true) })
        {
            var none = Behind(on, shocked);
            Assert.Equal((0, 0), (none.Sparks, none.Hits.Count));
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(45, 11)]
    public void A_toad_explodes_where_an_enemy_died(int itemLevel, int level)
    {
        if (Off) return;
        const string Stat = "local_display_triggers_level_x_toad_on_kill";
        var gem = Level("ExplodingPoisonToadPlayer", level).Sets![0];
        var (least, most) = gem.Weapon!["physical"];
        double share = 1 + gem.Multiplier / 10_000.0;
        (int Loss, bool Poisoned) Beside(int on, double chance)
        {
            var bow = ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Bow")) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
            var s = World([bow, Of("Murkshaft", itemLevel, Stat, on)], CharacterClass.Ranger, null, 0.5, (215, 200), (215, 202));
            s.MaimRandom = new ItemWorldPoe2.Always(chance);
            SetLife(s, 0, 1);
            var hit = Used(s, Poe2StartingSkills.WeaponAttackId, 1, (215, 200), 3);
            Assert.Equal(0, s.MonsterLife(0));
            return (hit.Loss, hit.Loss > 0 && s.HasBuff(s.MonsterId(1), "poison", hit.At));
        }
        var (loss, poisoned) = Beside(1, 0.24);
        Assert.InRange(loss, (int)(least * share), (int)Math.Ceiling(most * share));
        Assert.True(poisoned);
        Assert.Equal(((0, false), (0, false)), (Beside(1, 0.26), Beside(0, 0)));
    }
}
