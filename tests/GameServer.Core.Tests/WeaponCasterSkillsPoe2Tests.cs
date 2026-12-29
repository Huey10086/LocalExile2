using System.Buffers.Binary;
using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The skills caster weapons bring: Galvanic Field (Galvanic Wand), Burning Effigy (Searing Wand), Dark Pact (Dark Staff),
/// Abyssal Pact (Rotwood Oar) and Spiralling Conspiracy (Perching Staff).</summary>
public class WeaponCasterSkillsPoe2Tests
{
    const int Big = 10_000_000;

    static Poe2Monster At(int x, int y = 200, int life = Big) => Still(x, y, life, level: 1);

    static InstanceSessionPoe2 World(string effect, int level, string[] others, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Witch, [], others);
        (s.CombatRules, s.StunBar, s.BonusSpirit, s.CombatRandom) = (true, true, 2000, new ItemWorldPoe2.Always(0.9999));
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    static IList Minions(InstanceSessionPoe2 s) => (IList)SkillsEastWorldPoe2.Field(s, "_minions")!;
    static T Get<T>(object of, string field) => (T)of.GetType().GetField(field)!.GetValue(of)!;
    static void Set(object of, string field, object? value) => of.GetType().GetField(field)!.SetValue(of, value);
    static object? Call(InstanceSessionPoe2 s, string method, params object?[] with) => SkillsEastWorldPoe2.Call(s, method, with);
    static ushort Id(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);
    // A detached action's or an action event's own bytes: after the object, the action, the skill, the sequence, the clone and the length.
    static byte[] Data(byte[] m) => m[24..];
    static byte[] Named(byte first, uint id) { var b = new byte[5]; b[0] = first; BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(1), id); return b; }
    static Poe2Gems.LevelSet Set(string effect, int level, int set) => Gem(effect).At(level)!.Combat!.Sets!.First(x => x.Set == set);

    // ---- Galvanic Field ----

    // The cast is the buff; a shock takes it and makes the orb, which the client hears of by the monster that carries it.
    [Fact]
    public void A_shock_turns_galvanic_fields_buff_into_an_orb()
    {
        if (!Ready) return;
        var s = World("GalvanicFieldBuffPlayer", 1, [], At(220), At(230));
        Assert.Empty((IEnumerable<byte[]>)Call(s, "FieldOnShock", 0, 0.5)!);           // without the buff nothing
        Assert.Equal(1.0, (double)Call(s, "FieldShockChance", 0.5)!);
        Use(s, 1, 3, 20);
        Assert.True((bool)Call(s, "HasBuff", s.PlayerId, "galvanic_field_bonus", 3.0)!);
        Assert.Equal(1.3, (double)Call(s, "FieldShockChance", 3.0)!, 9);
        Assert.Empty(s.GalvanicFields);

        var sent = (List<byte[]>)Call(s, "FieldOnShock", 0, 3.0)!;
        Assert.False((bool)Call(s, "HasBuff", s.PlayerId, "galvanic_field_bonus", 3.0)!);
        Assert.Equal(1.0, (double)Call(s, "FieldShockChance", 3.0)!);
        Assert.Equal(Named(1, s.MonsterId(0)), Data(Assert.Single(sent, m => Id(m) == InstanceSkillsPoe2.DetachedActionId)));
        Assert.Equal([(0, (220, 200))], s.GalvanicFields);
        Assert.Empty((IEnumerable<byte[]>)Call(s, "FieldOnShock", 1, 3.0)!);           // one shock, one orb
    }

    // A real shock does it too: Arc's on a monster of little life.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_players_own_shock_makes_the_orb(bool buff)
    {
        if (!Ready) return;
        var s = World("GalvanicFieldBuffPlayer", 1, ["ArcPlayer"], At(220));
        s.BonusPlayerStats["shock_chance_+%"] = 100_000_000;
        if (buff) Use(s, 1, 3, 20);
        for (double t = 3; t < 9 && s.GalvanicFields.Count == 0; t += 1.5) Use(s, t, t + 1.5, 20, slot: 1, target: 0);
        Assert.Equal(buff ? 1 : 0, s.GalvanicFields.Count);
    }

    // It strikes every 0.6 s for 8 s the nearest within its radius, its carrier first, then jumps on.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_orb_strikes_its_carrier_and_chains(int level)
    {
        if (!Ready) return;
        var bolt = Set("GalvanicFieldBuffPlayer", level, 1).Damage["lightning"];
        // Five in a row, ten cells apart: a bolt goes from the first over the second to the fourth, never back to the last two.
        var s = World("GalvanicFieldBuffPlayer", level, [], [.. Enumerable.Range(0, 5).Select(k => At(220 + 10 * k)), At(400)]);
        Use(s, 1, 3, 20);
        Call(s, "FieldOnShock", 0, 3.0);
        Run(s, 3, 3.5);
        Assert.Equal(0, Lost(s, 0, Big));
        Run(s, 3.5, 3.65);
        Assert.InRange(Lost(s, 0, Big), bolt.Min * 0.95, bolt.Max * 1.05);
        Run(s, 3.65, 12);
        // 13 bolts: at 0.6 s, 1.2 s ... 7.8 s.
        Assert.InRange(Lost(s, 0, Big), 13 * bolt.Min * 0.95, 13 * bolt.Max * 1.05);
        for (int i = 1; i < 4; i++) Assert.True(Lost(s, i, Big) > 0, $"{i}");
        Assert.Equal(0, Lost(s, 4, Big));       // three chains only
        Assert.Equal(0, Lost(s, 5, Big));
        Assert.Empty(s.GalvanicFields);
        double all = Lost(s, 0, Big);
        Run(s, 12, 14);
        Assert.Equal(all, Lost(s, 0, Big));
    }

    [Fact]
    public void The_orb_stays_where_its_carrier_died_and_a_second_takes_its_place()
    {
        if (!Ready) return;
        var s = World("GalvanicFieldBuffPlayer", 1, [], At(220, life: 1000), At(230), At(236));
        Use(s, 1, 3, 20);
        Call(s, "FieldOnShock", 0, 3.0);
        _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), 3.1).Count();
        var told = Assert.Single(Run(s, 3.1, 3.3), m => Id(m.Message) == InstanceSkillsPoe2.DetachedActionEventId).Message;
        Assert.Equal((220, 200), (BinaryPrimitives.ReadInt32LittleEndian(Data(told)), BinaryPrimitives.ReadInt32LittleEndian(Data(told).AsSpan(4))));
        Assert.Equal([(null, (220, 200))], s.GalvanicFields);
        Run(s, 3.3, 4);
        Assert.True(Lost(s, 1, Big) > 0);
        Use(s, 4, 6, 20);
        Call(s, "FieldOnShock", 1, 6.0);
        Assert.Equal([(1, (230, 200))], s.GalvanicFields);
    }

    // ---- Burning Effigy ----

    // "Fires one Projectile at each nearby Ignited enemy": one each, however many debuffs burn it.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Burning_effigy_fires_at_each_ignited_enemy(int level)
    {
        if (!Ready) return;
        double[] Fires(bool first, bool second)
        {
            var s = World("FlameEffigyPlayer", level, [], At(260), At(260, 260), At(400));
            foreach (int i in new[] { first ? 0 : -1, second ? 1 : -1, 2 })
                if (i >= 0) Call(s, "ApplyBuff", s.MonsterId(i), "ignited", 100.0, 0.5, 0u);
            Use(s, 1, 9, 30);
            return [Lost(s, 0, Big), Lost(s, 1, Big), Lost(s, 2, Big)];
        }
        Assert.Equal([0, 0, 0], Fires(false, false));
        var (min, max) = PresetWorldPoe2.Gems.Triggered("FlameEffigyProjectilePlayer")!.At(level)!.Combat!.Sets!.First(x => x.Set == 0).Damage["fire"];
        var one = Fires(true, false);
        Assert.InRange(one[0], 6 * min * 0.95, 8 * max * 1.05);
        Assert.Equal([0, 0], one[1..]);
        var both = Fires(true, true);
        Assert.InRange(both[0], 6 * min * 0.95, 8 * max * 1.05);
        Assert.InRange(both[1], 6 * min * 0.95, 8 * max * 1.05);
        Assert.Equal(0, both[2]);
    }

    // ---- the pacts ----

    // A pact's cast with one skeleton of 1000 of 2000 life next to the monster; what that and the player lost, and the damage done.
    static (int Minion, int Player, double Damage, double Far, List<byte[]> Told, uint MinionId, uint PlayerId) Pact(string effect, int level, bool minion, bool untargetable = false)
    {
        var s = World(effect, level, minion ? ["SummonSkeletalWarriorsPlayer"] : [], At(minion ? 230 : 215), At(290));
        s.SetPools(life: 1000);
        Run(s, 0.1, 0.5);
        object? m = minion ? Minions(s)[0] : null;
        while (Minions(s).Count > 1) Minions(s).RemoveAt(1);
        if (m is not null)
        {
            var kind = Get<Poe2Monster>(m, "Monster");
            Set(m, "Monster", kind with { Object = kind.Object with { Life = 2000 } });
            Set(m, "Life", 1000);
            Set(m, "Untargetable", untargetable);
            Set(m, "FreeAt", 100.0);       // it does not strike
        }
        int before = (int)s.PlayerLife;
        var sent = Use(s, 0.5, 2, 10).Select(x => x.Message).Where(x => Id(x) == InstanceSkillsPoe2.ActionDataId).ToList();
        return (m is null ? 0 : 1000 - Get<int>(m, "Life"), before - (int)s.PlayerLife, Lost(s, 0, Big), Lost(s, 1, Big), sent, m is null ? 0 : Get<uint>(m, "Id"), s.PlayerId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Dark_pact_takes_a_minions_life_and_deals_it_as_chaos_damage(int level)
    {
        if (!Ready) return;
        var (min, max) = Set("DarkPactPlayer", level, 0).Damage["chaos"];
        var with = Pact("DarkPactPlayer", level, minion: true);
        Assert.Equal((130, 0), (with.Minion, with.Player));            // 13 % of the 1000 it has
        Assert.InRange(with.Damage, (130 + min) * 0.95, (130 + max) * 1.05);
        Assert.Equal(0, with.Far);
        Assert.Equal([Named(1, with.MinionId), [.. Named(0, with.MinionId), 0]], with.Told.Select(Data));

        var alone = Pact("DarkPactPlayer", level, minion: false);
        Assert.Equal(130, alone.Player);
        Assert.InRange(alone.Damage, 2 * (130 + min) * 0.95, 2 * (130 + max) * 1.05);
        Assert.Equal([Named(1, alone.PlayerId), [.. Named(0, alone.PlayerId), 0]], alone.Told.Select(Data));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Abyssal_pact_takes_a_share_of_the_maximum_life_of_a_minion_that_can_be_damaged(int level)
    {
        if (!Ready) return;
        var set = Set("AbyssalPactPlayer", level, 0);
        int life = 2000 * set.Stats["skeletal_chains_aoe_%_health_dealt_as_physical_damage"] / 100;
        var (min, max) = set.Damage["physical"];
        var with = Pact("AbyssalPactPlayer", level, minion: true);
        Assert.Equal((life, 0), (with.Minion, with.Player));
        Assert.InRange(with.Damage, (life + min) * 0.8, (life + max) * 1.05);   // less the monster's armour
        foreach (var none in new[] { Pact("AbyssalPactPlayer", level, minion: false), Pact("AbyssalPactPlayer", level, minion: true, untargetable: true) })
        {
            Assert.Equal((0, 0, 0.0), (none.Minion, none.Player, none.Damage));
            Assert.Empty(none.Told);
        }
    }

    // ---- Spiralling Conspiracy ----

    const string FlockEffect = "SummonSpiralingConspiracyPlayer";
    static readonly uint Command = InstanceGemsPoe2.FurtherSkillId(0);

    static InstanceSessionPoe2 Flock(int level, params Poe2Monster[] monsters)
    {
        var s = World(FlockEffect, level, [], monsters);
        Run(s, 0.1, 1);
        return s;
    }

    static void SetRavens(InstanceSessionPoe2 s, int n) =>
        typeof(InstanceSessionPoe2).GetField("_ravens", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, n);

    // Its level's chaos and physical damage a minute (GEPL's resolved values at level 1: 746 and 186), 5 % more for each raven.
    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    public void The_flock_damages_what_is_near_the_player(int ravens)
    {
        if (!Ready) return;
        double Hurts(bool flock)
        {
            var s = flock ? Flock(1, At(215), At(215 + 40)) : World("SparkPlayer", 1, [], At(215), At(215 + 40));
            SetRavens(s, ravens);
            Run(s, 1, 2);
            double before = Lost(s, 0, Big);
            for (double t = 2; t < 12; t += 1 / 30.0) { SetRavens(s, ravens); s.Tick(t); }
            Assert.Equal(0, Lost(s, 1, Big));        // beyond its area, also beyond the 58 % wider one of 30 ravens
            return Lost(s, 0, Big) - before;
        }
        Assert.Equal(0, Hurts(false));
        // The minion of level 2; the monster of level 1 has no resistance.
        double perMinute = (1.6 + 0.4) * Poe2BossesLate.SpellBase(new Poe2BossesLate.StatSet("", 7.2, 0.0415, Growth: 0.25), 2) / Poe2BossesLate.DotDivisor * 60;
        Assert.InRange(Hurts(true), perMinute / 6 * (1 + 0.05 * ravens) * 0.95 - 2, perMinute / 6 * (1 + 0.05 * ravens) * 1.05 + 2);
    }

    // One raven for each power of the slain, and one every 2 s near a rare or unique enemy; at most 30, told as the buff's stacks.
    [Fact]
    public void Ravens_come_for_the_slain_and_near_the_dangerous()
    {
        if (!Ready) return;
        var s = Flock(1, At(260, life: 1000), At(270, life: 1000), Still(220, 222, Big, MonsterRarity.Rare, 1));
        Run(s, 1, 9);
        Assert.InRange(s.Ravens, 4, 5);
        int had = s.Ravens;
        _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), 9).Count();
        Assert.Equal(had + 1, s.Ravens);
        SetRavens(s, 30);
        _ = s.DamageMonsterQuietly(1, s.MonsterLife(1), 9).Count();
        Assert.Equal(30, s.Ravens);

        var calm = Flock(1, At(260), Still(260, 260, Big, MonsterRarity.Magic, 1));
        Run(calm, 1, 9);
        Assert.Equal(0, calm.Ravens);
        var none = World("SparkPlayer", 1, [], At(260, life: 1000));
        _ = none.DamageMonsterQuietly(0, 1000, 1).Count();
        Assert.Equal(0, none.Ravens);
    }

    // Mad Flight: ten ravens leave, and 41 hits fall between the mirrors, 7 metres by 2.2 along the way to the aim.
    [Fact]
    public void Mad_flight_hits_the_ground_between_its_mirrors()
    {
        if (!Ready) return;
        // On the line at the aim, near its end, beyond it, and beside it.
        InstanceSessionPoe2 Made() => Flock(1, At(260), At(288), At(300), At(260, 214));
        var s = Made();
        SetRavens(s, 9);
        void Order(InstanceSessionPoe2 of, double at)
        {
            of.Handle(PresetWorldPoe2.UseAt(Command, 60, 0), at);
            of.Handle(Release, at + 0.05);
            for (double t = at; t < at + 8; t += 1 / 30.0) of.Tick(t);
        }
        Order(s, 1);
        Assert.Equal((9, 0.0), (s.Ravens, Lost(s, 0, Big)));            // nine are too few

        s = Made();
        SetRavens(s, 15);
        var by = Get<Poe2Monster>(Minions(s)[0]!, "Monster").Kit!.Command!;
        Order(s, 1);
        Assert.Equal(5, s.Ravens);
        Assert.InRange(Lost(s, 0, Big), 41 * by.Damage.Min * 0.8, 41 * by.Damage.Max * 1.05);
        Assert.InRange(Lost(s, 1, Big), 41 * by.Damage.Min * 0.8, 41 * by.Damage.Max * 1.05);
        Assert.Equal((0.0, 0.0), (Lost(s, 2, Big), Lost(s, 3, Big)));
    }

    // ---- from the weapon itself ----

    [Theory]
    [InlineData("Galvanic Wand", "GalvanicFieldBuffPlayer")]
    [InlineData("Searing Wand", "FlameEffigyPlayer")]
    [InlineData("Dark Staff", "DarkPactPlayer")]
    [InlineData("Rotwood Oar", "AbyssalPactPlayer")]
    [InlineData("Perching Staff", FlockEffect)]
    public void The_weapon_brings_the_skill(string weapon, string effect)
    {
        if (!Ready) return;
        var type = PresetWorldPoe2.Items.Values.First(t => t.Name == weapon && t.Grants?.Id == effect);
        // The Oar's chains take 1 % of a minion's life at level 1, so it gets 2000; it does not strike.
        bool pact = effect == "AbyssalPactPlayer";
        var s = World(pact ? "SummonSkeletalWarriorsPlayer" : "SparkPlayer", 1, [], At(215));
        s.Arrange("wear", 0.1, type.Id);
        if (pact)
        {
            Run(s, 0.1, 0.5);
            while (Minions(s).Count > 1) Minions(s).RemoveAt(1);
            var kind = Get<Poe2Monster>(Minions(s)[0]!, "Monster");
            Set(Minions(s)[0]!, "Monster", kind with { Object = kind.Object with { Life = 2000 } });
            Set(Minions(s)[0]!, "Life", 2000);
            Set(Minions(s)[0]!, "FreeAt", 100.0);
        }
        uint id = Poe2StartingSkills.WeaponGrantedSkillId;
        s.Handle(PresetWorldPoe2.UseAt(id, 10, 0), 1);
        s.Handle(Release, 1.05);
        Run(s, 1.05, 3);
        switch (effect)
        {
            case "GalvanicFieldBuffPlayer":
                Assert.True((bool)Call(s, "HasBuff", s.PlayerId, "galvanic_field_bonus", 3.0)!);
                break;
            case "FlameEffigyPlayer":
                Assert.Single(s.MinionsOf(id));
                Call(s, "ApplyBuff", s.MonsterId(0), "ignited", 100.0, 3.0, 0u);
                Run(s, 3, 6);
                Assert.True(Lost(s, 0, Big) > 0);
                break;
            case FlockEffect:
                Assert.True(Lost(s, 0, Big) > 0);
                SetRavens(s, 10);
                double before = Lost(s, 0, Big);
                s.Handle(PresetWorldPoe2.UseAt(id | 1u << 12, 15, 0), 3);
                s.Handle(Release, 3.05);
                Run(s, 3.05, 9);
                Assert.Equal(0, s.Ravens);
                Assert.True(Lost(s, 0, Big) - before > 41 * 0.8 * Get<Poe2Monster>(Minions(s)[0]!, "Monster").Kit!.Command!.Damage.Min);
                break;
            case "AbyssalPactPlayer":
                Assert.InRange(2000 - Get<int>(Minions(s)[0]!, "Life"), 20, 400);
                Assert.True(Lost(s, 0, Big) > 0);
                break;
            default:
                Assert.True(Lost(s, 0, Big) > 0);
                break;
        }
    }
}
