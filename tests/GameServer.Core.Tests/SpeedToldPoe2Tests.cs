using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Every slow, and what speeds up: the client's speed (its own sum of the two stats it was sent) is the server's, on a monster, a minion
/// and the player, while it lasts and after it (InstanceSessionPoe2.SpeedTold.cs).</summary>
public class SpeedToldPoe2Tests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    // The client's stats of one object after these messages, on top of its creation's.
    sealed class Client(uint id, IEnumerable<(uint Key, int Value)> created)
    {
        readonly Dictionary<uint, int> _has = created.GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.Last().Value);
        public int Updates;

        public void Gets(IEnumerable<byte[]> sent)
        {
            foreach (var m in sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceCombatPoe2.StatsUpdateId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == id && m[13] == 0))
            {
                var stats = GearSpiritPoe2Tests.StatsOf(m);
                if (stats.ContainsKey(0xed)) Updates++;
                foreach (var (key, value) in stats) _has[key] = value;
            }
        }

        // 0x1422003a0, build 27491293.
        public double More => (1 + Math.Max(_has.GetValueOrDefault(0xedu), -10000) / 10000.0) * (1 + Math.Max(_has.GetValueOrDefault(InstanceSessionPoe2.ActionSpeedStat), -100) / 100.0);
        public int Action => _has.GetValueOrDefault(InstanceSessionPoe2.ActionSpeedStat);
    }

    static void Put(object of, string name, object value)
    {
        if (of.GetType().GetField(name, Any) is { } field) field.SetValue(of, value);
        else of.GetType().GetProperty(name, Any)!.SetValue(of, value);
    }

    static object Made(Type type, params (string Name, object Value)[] with)
    {
        object made = Activator.CreateInstance(type, true)!;
        foreach (var (name, value) in with) Put(made, name, value);
        return made;
    }

    internal static void Slow(InstanceSessionPoe2 s, string slow, double now)
    {
        const double seconds = 2;
        T Held<T>(string field) => (T)WornStats.Get(s, field)!;
        switch (slow)
        {
            case "maim":
                Held<Dictionary<int, double>>("_maimedUntil")[0] = now + seconds;
                Held<Dictionary<int, double>>("_maimSlow")[0] = 30;
                break;
            case "hinder":
                Held<Dictionary<int, double>>("_hinderedUntil")[0] = now + seconds;
                Held<Dictionary<int, double>>("_hinderSlow")[0] = 30;
                break;
            case "chill":
                object ailment = WornStats.Call(s, "SpellAilmentOf", 0)!;
                Put(ailment, "Slow", 0.4);
                Put(ailment, "ChillUntil", now + seconds);
                break;
            case "jagged ground":
                var ground = Held<IDictionary>("_onJagged");
                ground[0] = Made(ground.GetType().GetGenericArguments()[1], ("Until", now + seconds), ("Slow", 20));
                break;
            case "temporal chains":
                var on = Held<IDictionary>("_debuffs");
                var list = (IList)Activator.CreateInstance(on.GetType().GetGenericArguments()[1])!;
                var type = list.GetType().GetGenericArguments()[0];
                var made = type.GetConstructors(Any).First(c => c.GetParameters().Length > 5);
                object?[] values = ["TemporalChainsPlayer", Poe2SkillKinds.Kind.Curse, null, now + seconds, 1.0, 0.6, new Dictionary<Poe2SkillKinds.Element, int>()];
                list.Add(made.Invoke([.. values, .. made.GetParameters().Skip(values.Length).Select(p => p.DefaultValue)]));
                on[0] = list;
                break;
            case "all": foreach (string each in Slows) Slow(s, each, now); break;
        }
    }

    static readonly string[] Slows = ["maim", "hinder", "chill", "jagged ground", "temporal chains"];

    [Theory]
    [InlineData("maim", 0.7, 0)]
    [InlineData("hinder", 0.7, 0)]
    [InlineData("jagged ground", 0.8, 0)]
    [InlineData("chill", 0.6, -40)]
    [InlineData("temporal chains", 0.6, -40)]
    [InlineData("all", 0.25, -64)]
    public void A_slowed_monster_is_as_slow_on_the_client(string slow, double share, int action)
    {
        const string id = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        var variety = new Poe2Monsters.Variety(id, 1736, [], MovementSpeed: 37, ObjectSize: 3);
        var monster = new Poe2Monster(id, 1736, 2, new MonsterObjectPoe2(290, 200, 100, MonsterObjectPoe2.BaseComponents), variety);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch))), monsters: [monster], random: new Random(1));
        var client = new Client(s.MonsterId(0), []);
        client.Gets(s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0));
        void Till(double from, double to) { for (double t = from; t < to; t += 1 / 60.0) client.Gets(s.Tick(t)); }
        Till(0, 1);
        Assert.Equal((0, 1.0), (client.Updates, client.More));

        // On a leg already begun, too.
        var walk = s.MonsterWalkOf(0);
        walk.Go((250, 200), 1);
        Slow(s, slow, 1);
        Till(1, 1.2);
        Assert.Equal(share, s.MonsterMoveSpeed(0, 1.2), 6);
        Assert.Equal(share, client.More, 3);
        Assert.Equal(action, client.Action);
        Assert.Equal(1, client.Updates);
        Assert.Equal(37 * share, walk.Speed, 3);

        Till(1.2, 3.2);
        Assert.Equal((2, 1.0, 0), (client.Updates, client.More, client.Action));

        // Turned off it takes what it told back; on again it tells it anew.
        Slow(s, slow, 4);
        Till(4, 4.2);
        Assert.Equal(share, client.More, 3);
        s.SpeedTold = false;
        Till(4.2, 4.4);
        Assert.Equal((1.0, 0), (client.More, client.Action));
    }

    [Theory]
    [InlineData(0.4, 1)]
    [InlineData(0, 1.3)]
    [InlineData(0.4, 1.3)]
    public void A_minion_is_as_fast_on_the_client(double chill, double more)
    {
        if (!Ready) return;
        var s = Fight("SummonSkeletalWarriorsPlayer", 1, [], CharacterClass.Witch, []);
        (s.BonusSpirit, s.CombatRules) = (2000, true);
        Run(s, 0.1, 1);
        object minion = ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!;
        double Server(double t) => (double)WornStats.Call(s, "MinionMoveMore", minion, t)!;
        var client = new Client((uint)minion.GetType().GetField("Id", Any)!.GetValue(minion)!, []);
        client.Gets(Run(s, 1, 1.3).Select(x => x.Message));
        double before = Server(1.3);

        Put(minion, "WalkMore", more);
        var ailments = minion.GetType().GetField("Ailments", Any)?.FieldType ?? minion.GetType().GetProperty("Ailments", Any)!.PropertyType;
        if (chill > 0) Put(minion, "Ailments", Made(ailments, ("Chill", chill), ("ChillUntil", 3.0)));
        client.Gets(Run(s, 1.3, 1.6).Select(x => x.Message));
        Assert.Equal(before * more * (1 - chill), Server(1.6), 6);
        Assert.Equal(Server(1.6), client.More, 3);
        Assert.Equal((int)Math.Round(-100 * chill), client.Action);

        Put(minion, "WalkMore", 1.0);
        client.Gets(Run(s, 1.6, 3.3).Select(x => x.Message));
        Assert.Equal(before, client.More, 3);
        Assert.Equal(0, client.Action);
    }

    [Theory]
    [InlineData("maim", 0.7)]
    [InlineData("hinder", 0.7)]
    [InlineData("temporal chains", 0.7)]
    [InlineData("chill", 0.6)]
    [InlineData("tailwind", 1.05)]
    public void The_player_is_as_fast_on_the_client(string what, double share)
    {
        if (!ItemWorldPoe2.Ready) return;
        var s = ItemWorldPoe2.World([]);
        var client = new Client(s.PlayerId, s.PlayerObject.Stats ?? []);
        void Till(double from, double to) { for (double t = from; t < to; t += 1 / 60.0) client.Gets(s.Tick(t)); }
        Till(0.5, 1);
        double speed = s.Walk.Speed, first = client.More;
        IEnumerable<byte[]> put = what switch
        {
            "maim" => s.MaimPlayer(1),
            "hinder" => s.HinderPlayer(1, 3),
            "temporal chains" => s.CursePlayer(InstanceSessionPoe2.TemporalChainsCurse, 3,
                [("action_speed_+%_final_from_temporal_chains", -30), ("buff_time_passed_+%_other_than_temporal_chains", 0)], 1),
            "tailwind" => (IEnumerable<byte[]>)WornStats.Call(s, "GainTailwind", 0u, 5, 1.0)!,
            _ => Chill(),
        };
        IEnumerable<byte[]> Chill()
        {
            WornStats.Set(s, "_playerChill", 40.0);
            return (IEnumerable<byte[]>)WornStats.Call(s, "ApplyBuff", s.PlayerId, "chilled", 3.0, 1.0)!;
        }
        client.Gets(put.ToList());
        Till(1, 1.3);
        Assert.InRange(s.Walk.Speed / speed, share - 0.001, share + 0.051);     // Tailwind's 10 % are of the increases
        Assert.Equal(s.Walk.Speed / speed, client.More / first, 3);
        Assert.Equal(what is "chill" ? -40 : what is "temporal chains" ? -30 : 0, client.Action);
        if (what == "tailwind") return;
        Till(1.3, 6);
        Assert.Equal((speed, first), (s.Walk.Speed, client.More));
    }
}
