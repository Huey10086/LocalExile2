using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>"Allies in your Presence ..." of a worn item on the player's minions, against the same item without it
/// (InstanceSessionPoe2.Presence.cs).</summary>
public class GearPresencePoe2Tests
{
    const string Damage = "allies_in_presence_damage_+%", Attack = "allies_in_presence_attack_speed_+%", Cast = "allies_in_presence_cast_speed_+%",
        Regeneration = "allies_in_presence_life_regeneration_rate_per_minute", OwnShare = Regeneration + "_equal_to_their_maximum_life_%",
        Granted = "total_base_life_regeneration_rate_per_minute_%_granted_to_allies_in_your_presence", Area = "presence_area_+%",
        Low = "allies_in_presence_attack_minimum_added_fire_damage", High = "allies_in_presence_attack_maximum_added_fire_damage";
    static readonly Poe2ModTable Mods = WornStats.Mods(["recovery_from_flasks_applies_to_allies_in_presence_%", Granted, "base_life_regeneration_rate_per_minute", "life_regeneration_rate_+%", Damage, Attack, Cast, Regeneration, OwnShare, Area,
        .. new[] { "physical", "fire", "cold", "lightning", "chaos" }.SelectMany(t => new[] { Added("minimum", t), Added("maximum", t) })]);
    static string Added(string end, string type) => $"allies_in_presence_attack_{end}_added_{type}_damage";

    static Poe2Monster Monster(string id, ushort row, int x, uint life, int damage) => new(id, row, 2,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents, Skills: [new(ActorSkillsPoe2.FirstSkillId, 21391, 26777)]),
        new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 6, MovementSpeed: 30, MaxAgroRange: 40),
        null, new Poe2Monsters.Attack(damage, damage, 1000, 6, 21391, 26777));

    // The raised minion's life, hurt to 100 at once, and the damage a monster beside it takes in five seconds.
    static (int Life, int Damage) Raised(params (string, int)[] worn) => Raised(null, worn);

    internal static (int Life, int Damage) Raised(Action<InstanceSessionPoe2>? then, params (string, int)[] worn) => Raised(then, false, worn);

    internal static (int Life, int Damage) Raised(Action<InstanceSessionPoe2>? then, bool undead, params (string, int)[] worn)
    {
        var gem = new Poe2Gems.Gem("Metadata/Items/Gem/SkillGemUnearth", 3951, "Unearth", 2721096530, 389, 390, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(332, "UnearthPlayer", 928848927, "unearth", "Unearth", Minion: true, Types: undead ? ["CreatesUndeadMinion"] : null),
            [new Poe2Gems.Level(1, 10993, [13759], new Poe2Gems.Combat(0, 0, [], MinionLevel: 2, MinionLimit: 2, DurationMs: 9000))]);
        var table = new Poe2Gems([gem], []);
        int[] gems = [Poe2Gems.Encode(3951, 1, 0)];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100, Skills: [.. InstanceGemsPoe2.Skills(table, gems)]),
            monsters: [Monster("Metadata/Monsters/Zombies/Corpse", 1736, 210, 0, 1), Monster("Metadata/Monsters/Zombies/Live", 1735, 214, 5000, 1)],
            gems: gems, gemTable: table, minionAt: _ => Monster(Poe2Monsters.UnearthMinion, 1706, 0, 1000, damage: 10), random: new Random(1),
            itemTypes: WornStats.Types, mods: Mods, items: [WornStats.RingWith(Mods, worn)], startingFlasks: false);
        session.Handle(WornStats.AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Handle(Convert.FromHexString("01A500" + InstanceGemsPoe2.FirstGemSkillId.ToString("X8") + "0400FF00" + "0000000A" + "00000000"), 0);
        session.Tick(0.6);
        uint id = session.MinionIds.Single();
        var minion = ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_minions", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session)!).Cast<object>().Single();
        minion.GetType().GetField("Life")!.SetValue(minion, 100);
        then?.Invoke(session);
        for (int i = 13; i < 120; i++) session.Tick(i * 0.05);
        return (session.MinionLife(id)!.Value, 5000 - session.MonsterLife(1));
    }

    // Sacred Flame's line, at its two ends: what the ally gains is fire damage; a presence that does not reach it gives none.
    [Theory]
    [InlineData(20)]
    [InlineData(30)]
    public void An_ally_in_the_presence_gains_fire_damage(int value)
    {
        const string Stat = "allies_in_presence_damage_%_to_gain_as_fire";
        DamagePoe2 Parts(int gain, int area)
        {
            DamagePoe2? parts = null;
            Raised(s =>
            {
                if (gain > 0) s.BonusPlayerStats[Stat] = gain;
                s.BonusPlayerStats["presence_area_+%"] = area;
                var minion = ((System.Collections.IEnumerable)WornStats.Get(s, "_minions")!).Cast<object>().Single();
                parts = (DamagePoe2)WornStats.Call(s, "MinionParts", minion, 1000.0, 0.6)!;
            }, (WornStats.Other, 50));
            return parts!.Value;
        }
        var plain = Parts(0, 1);
        Assert.Equal(1000, plain.Total, 1e-6);
        Assert.Equal(plain with { Fire = plain.Fire + 10 * value }, Parts(value, 1));
        Assert.Equal(plain, Parts(value, -100));
    }

    [Fact]
    public void An_ally_in_the_presence_deals_more_and_attacks_faster()
    {
        var plain = Raised((WornStats.Other, 50));
        Assert.True(plain.Damage >= 20, $"{plain.Damage}");
        Assert.Equal(plain.Damage * 3 / 2, Raised((Damage, 50)).Damage);
        Assert.Equal(plain.Damage * 2, Raised((Low, 10), (High, 10)).Damage);                // 10 a hit without it
        Assert.True(Raised((Attack, 100)).Damage > plain.Damage);
        Assert.Equal(plain.Damage, Raised((Cast, 100)).Damage);                              // it attacks, it does not cast
    }

    [Theory]
    [InlineData("physical")]
    [InlineData("fire")]
    [InlineData("cold")]
    [InlineData("lightning")]
    [InlineData("chaos")]
    public void An_ally_deals_the_added_damage_of_each_type(string type) =>
        Assert.Equal((Dealt(0) * 3 / 2, Dealt(0.999999) * 5 / 2), (Dealt(0, (Added("minimum", type), 5), (Added("maximum", type), 15)),
            Dealt(0.999999, (Added("minimum", type), 5), (Added("maximum", type), 15))));   // 10 a hit without it

    // With every roll of the minion's damage the same.
    static int Dealt(double roll, params (string, int)[] worn) => Raised(s => { WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll)); s.CombatRandom = new ItemWorldPoe2.Always(0.5); },
        worn.Length == 0 ? [(WornStats.Other, 50)] : worn).Damage;

    // The speed of an attacking and of a casting minion, each by its own stat only.
    [Theory]
    [InlineData(6)]
    [InlineData(20)]
    public void An_ally_attacks_or_casts_faster_by_its_own_stat(int value)
    {
        double Speed(string stat, bool caster)
        {
            double speed = 0;
            Raised(s =>
            {
                var minion = ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_minions", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!).Cast<object>().Single();
                if (caster) minion.GetType().GetField("Healer")!.SetValue(minion, true);
                speed = (double)WornStats.Call(s, "MinionSpeedMore", minion, 0.7)!;
            }, (stat, value));
            return speed;
        }
        double plain = Speed(WornStats.Other, false);
        Assert.Equal(plain + value / 100.0, Speed(Attack, false), 6);
        Assert.Equal(plain + value / 100.0, Speed(Cast, true), 6);
        Assert.Equal(plain, Speed(Attack, true), 6);
        Assert.Equal(plain, Speed(Cast, false), 6);
    }

    // "Minions have {0}% increased Attack and Cast Speed": of both kinds.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_minion_attacks_and_casts_faster_by_the_players_stat(bool caster)
    {
        double Speed(int value)
        {
            double speed = 0;
            Raised(s =>
            {
                s.BonusPlayerStats["minion_attack_and_cast_speed_+%"] = value;
                var minion = ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_minions", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!).Cast<object>().Single();
                minion.GetType().GetField("Healer")!.SetValue(minion, caster);
                speed = (double)WornStats.Call(s, "MinionSpeedMore", minion, 0.7)!;
            }, (WornStats.Other, 1));
            return speed;
        }
        Assert.Equal(1.08, Speed(8) / Speed(0), 6);
    }

    [Fact]
    public void An_ally_in_the_presence_regenerates_life() =>
        Assert.InRange(Raised((Regeneration, 600)).Life - Raised((WornStats.Other, 600)).Life, 45, 55);   // 10 a second

    // Half of the player's 20 a second, without its increases.
    [Fact]
    public void An_ally_gets_a_share_of_the_players_base_regeneration()
    {
        int Life(int share, int increased) => Raised(("base_life_regeneration_rate_per_minute", 1200), (Granted, share), ("life_regeneration_rate_+%", increased)).Life;
        Assert.InRange(Life(50, 1) - Life(0, 1), 45, 55);
        Assert.Equal(Life(50, 1), Life(50, 100));
    }

    // Sacred Flame, 2% to 3% a second: the ally has 1000 life, so 20 to 30 a second for five seconds.
    [Theory]
    [InlineData(120, 100)]
    [InlineData(180, 150)]
    public void An_ally_in_the_presence_regenerates_its_own_share_of_life(int perMinute, int healed) =>
        Assert.InRange(Raised((OwnShare, perMinute)).Life - Raised((WornStats.Other, perMinute)).Life, healed * 9 / 10, healed * 11 / 10);

    // The Guiding Palms: a share of the player's flat regeneration and of its share of the maximum life, 20 a second here, for five
    // seconds. What makes the player regenerate faster does not count; the ally's own recovery rate does.
    [Theory]
    [InlineData(50, false, 50)]
    [InlineData(50, true, 50)]
    [InlineData(100, false, 100)]
    [InlineData(50, false, 50, "life_regeneration_rate_+%", 100)]
    [InlineData(50, false, 100, "minion_life_recovery_rate_+%", 100)]
    [InlineData(50, false, 0, "no_life_regeneration", 1)]
    public void An_ally_in_the_presence_is_granted_a_share_of_the_players_base_regeneration(int percent, bool ofMaximum, int healed, string? other = null, int value = 0)
    {
        int Life(string worn) => Raised(s =>
        {
            s.CombatRules = true;
            int maximum = (int)typeof(InstanceSessionPoe2).GetField("_maximumLife", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;
            if (ofMaximum) s.BonusPlayerStats["life_regeneration_rate_per_minute_%"] = 120_000 / maximum;
            else s.BonusPlayerStats["base_life_regeneration_rate_per_minute"] = 1200;
            if (other is not null) s.BonusPlayerStats[other] = value;
        }, (worn, percent)).Life;
        Assert.InRange(Life(Granted) - Life(WornStats.Other), healed * 9 / 10, healed * 11 / 10);
    }

    // "Grants {0}% of Life Recovery to Minions" (InstanceSessionPoe2.Flasks.cs).
    [Fact]
    public void A_flask_heals_the_minions_by_its_share()
    {
        var minion = new Dictionary<int, int>();
        foreach (int percent in new[] { 0, 50 }) minion[percent] = Raised(s => WornStats.Call(s, "FlaskHealsAllies", InstanceCombatPoe2.LifePool, 200.0, percent, 1.0), (WornStats.Other, 50)).Life;
        Assert.Equal(100, minion[50] - minion[0]);
    }

    // Alchemist's Boon's share (InstanceSessionPoe2.SpiritBuffs.cs), of life recovery and in the presence only.
    [Theory]
    [Trait("Confirms", "AlchemistsBoonPlayer")]
    [InlineData(InstanceCombatPoe2.LifePool, 0, 60)]
    [InlineData(InstanceCombatPoe2.ManaPool, 0, 0)]
    [InlineData(InstanceCombatPoe2.LifePool, -100, 0)]
    public void A_flask_heals_the_allies_in_the_presence_by_the_players_share(byte pool, int presence, int healed)
    {
        int Life(int percent) => Raised(s => WornStats.Call(s, "FlaskHealsAllies", pool, 200.0, 0, 1.0),
            ("recovery_from_flasks_applies_to_allies_in_presence_%", percent), (Area, presence == 0 ? 1 : presence)).Life;
        Assert.Equal(healed, Life(30) - Life(0));
    }

    [Fact]
    public void Beyond_the_presence_there_is_nothing()
    {
        var plain = Raised((WornStats.Other, 50));
        Assert.Equal(plain, Raised((Damage, 50), (Attack, 100), (Regeneration, 600), (Area, -100)));
    }
}
