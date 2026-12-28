using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The magnitude and duration of the damaging ailments the player inflicts, each a sum of its own and the shared
/// increases (the client, build 27491293: ignite 0x142787980, bleeding 0x142786e30, poison 0x142788eb0, the shared part
/// 0x142786600; bleeding's duration 0x142789ac0, poison's 0x14278a630, the shared part 0x142784160).</summary>
public class GearAilmentMagnitudePoe2Tests
{
    const string Shared = "base_damaging_ailment_effect_+%", All = "ailment_effect_+%", Lasting = "damaging_ailment_duration_+%";
    static readonly Poe2ModTable Mods = WornStats.Mods("base_ignite_effect_+%", "base_bleeding_effect_+%", "base_poison_effect_+%", Shared, All, Lasting);

    // The damage a second and the time of the ailment one sure hit leaves on a zombie.
    static (double PerSecond, double Seconds) Inflicted(string ailment, params (string Stat, int Value)[] with)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100),
            monsters: [new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(210, 200, 5000, MonsterObjectPoe2.BaseComponents), variety)],
            random: new Random(1), itemTypes: WornStats.Types, mods: Mods, items: [WornStats.RingWith(Mods, with)], startingFlasks: false);
        session.Handle(WornStats.AreaGenerated, 0);
        string sure = ailment switch { "ignite" => "always_ignite", "poison" => "global_poison_on_hit", _ => "global_bleed_on_hit" };
        (Poe2DamageType, int)[] rolled = [(ailment == "ignite" ? Poe2DamageType.Fire : Poe2DamageType.Physical, 1000)];
        WornStats.Call(session, "ApplyHitAilments", 0u, (Func<string, int>)(_ => 0), (Func<string, bool>)(f => f == sure), new SkillModifiers(), 0, rolled, 1.0, false);
        var dots = (IEnumerable)typeof(InstanceSessionPoe2).GetField("_spellDots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session)!;
        var dot = dots.Cast<object>().Single(d => ((string)Read(d, "Key")).StartsWith(ailment));
        return ((double)Read(dot, "PerSecond"), (double)Read(dot, "Until") - 1);
    }

    static object Read(object dot, string name) =>
        dot.GetType().GetProperty(name)?.GetValue(dot) ?? dot.GetType().GetField(name)!.GetValue(dot)!;

    [Theory]
    [InlineData("ignite", "base_ignite_effect_+%", "base_poison_effect_+%")]
    [InlineData("bleeding", "base_bleeding_effect_+%", "base_ignite_effect_+%")]
    [InlineData("poison", "base_poison_effect_+%", "base_bleeding_effect_+%")]
    public void The_magnitude_grows_by_the_sum_of_the_ailments_and_the_shared_increases(string ailment, string own, string others)
    {
        var (plain, seconds) = Inflicted(ailment, (WornStats.Other, 1));
        Assert.True(plain > 0);
        Assert.Equal(1.2, Inflicted(ailment, (own, 20)).PerSecond / plain, 6);
        Assert.Equal(1.45, Inflicted(ailment, (own, 20), (Shared, 15), (All, 10)).PerSecond / plain, 6);
        Assert.Equal((plain, seconds), Inflicted(ailment, (others, 20)));
    }

    [Theory]
    [InlineData("ignite")]
    [InlineData("bleeding")]
    [InlineData("poison")]
    public void Damaging_ailments_last_longer_by_their_shared_increase(string ailment) =>
        Assert.Equal(1.25, Inflicted(ailment, (Lasting, 25)).Seconds / Inflicted(ailment, (WornStats.Other, 1)).Seconds, 6);

    [Fact]
    public void Increased_bleeding_duration_reaches_the_skills() =>
        Assert.Contains(("bleeding_duration_+%", 15), Poe2PassiveStats.SkillStats(new Dictionary<string, int> { ["base_bleed_duration_+%"] = 15 }, ["Attack"]));

    // The client's virtual_shock_effect_+% (0x142788840) is one sum: the skill's own shock_effect_+% (Arc 50), the player's and the
    // supports'. active_skill_shock_effect_+%_final (Fulminating Concoction 50) is a more on it. The base is 20 %.
    [Theory]
    [InlineData(0, 0, 0, 0.20)]
    [InlineData(50, 0, 0, 0.30)]     // 20 x 1.5
    [InlineData(50, 30, 0, 0.36)]    // 20 x (1 + 0.5 + 0.3); one after the other, 1.5 x 1.3, it would be 39
    [InlineData(50, 30, 50, 0.54)]   // 36 x 1.5
    public void A_skills_own_shock_effect_adds_to_the_players(int skill, int player, int final, double shock)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100),
            monsters: [new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(210, 200, 5000, MonsterObjectPoe2.BaseComponents), variety)],
            random: new Random(1), itemTypes: WornStats.Types, mods: Mods, startingFlasks: false);
        session.Handle(WornStats.AreaGenerated, 0);
        var mods = new SkillModifiers();
        SupportsPoe2.ApplyStat(mods, "shock_effect_+%", player);
        (Poe2DamageType, int)[] rolled = [(Poe2DamageType.Lightning, 100000)];   // far over the threshold: it shocks for certain
        WornStats.Call(session, "ApplyHitAilments", 0u, (Func<string, int>)(id => id switch { "shock_effect_+%" => skill, "active_skill_shock_effect_+%_final" => final, _ => 0 }),
            (Func<string, bool>)(_ => false), mods, 0, rolled, 1.0, false);
        Assert.Equal(1 + shock, session.MonsterShockFactor(0, 1.1), 6);
    }

    // Chill and shock have the general and the non-damaging increase (0x1427883d0, 0x142788840), no damaging one.
    [Fact]
    public void Chill_and_shock_take_the_non_damaging_increase()
    {
        Func<string, int> s = id => id switch
        {
            Shared => 100, All => 1, "non_damaging_ailment_effect_+%" => 2, "elemental_ailment_magnitude_+%" => 4,
            "cold_ailment_effect_+%" => 8, "lightning_ailment_effect_+%" => 16, _ => 0,
        };
        Assert.Equal(15, Poe2HitStats.EffectIncrease(AilmentPoe2.Chill, s));
        Assert.Equal(23, Poe2HitStats.EffectIncrease(AilmentPoe2.Shock, s));
        Assert.Equal(105, Poe2HitStats.EffectIncrease(AilmentPoe2.Ignite, s));
        Assert.Equal(101, Poe2HitStats.EffectIncrease(AilmentPoe2.Bleed, s));
    }
}
