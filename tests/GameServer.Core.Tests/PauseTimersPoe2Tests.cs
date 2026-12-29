using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What runs by the session's time waits for the end of a pause: its clock stands (InstanceSessionPoe2.Pause.cs).</summary>
public class PauseTimersPoe2Tests
{
    /// <summary>The client's pause (the Esc menu) from <paramref name="from"/> to <paramref name="to"/>, with the server's ticks in between.</summary>
    internal static void Pause(InstanceSessionPoe2 s, double from, double to)
    {
        s.Handle(Convert.FromHexString("01FF0001"), from);
        for (double t = from; t < to; t += 0.25) s.Tick(t);
        s.Handle(Convert.FromHexString("01FF0000"), to);
    }

    // The game's clock stands and every time the session keeps is of that clock (InstanceSessionPoe2.Pause.cs), so a pause moves
    // none of them: a shift of its own, as each timer had before, would let it run by the pause too long.
    [Fact]
    public void A_pause_moves_the_clock_and_nothing_else_the_session_keeps()
    {
        var s = MadeUpSession();
        var before = Numbers(s);
        Assert.True(before.Count > 100, $"{before.Count}");     // else this test looks at less than it says
        foreach (string held in new[] { "_spellDots", "_spellGrounds", "_spellStorms", "_spellAilments", "_playerDots", "_playerWithered", "_freezeBars", "_pinBars", "_withered",
            "_whirlwinds", "_blades", "_traps", "_standing", "_tornados", "_seals", "_glory", "_banner", "_bark", "_combo", "_bosses", "_monsterPoise", "_playerPoise" })
            Assert.Contains(before, n => n.Key.StartsWith(held + ".", StringComparison.Ordinal) || n.Key.StartsWith(held + "[", StringComparison.Ordinal));

        WornStats.Call(s, "SetPaused", true, 10.0);
        Assert.Equal((10.0, 10.0), (s.GameTime(10), s.GameTime(15)));
        WornStats.Call(s, "SetPaused", false, 20.0);
        Assert.Equal((10.0, 15.0), (s.GameTime(20), s.GameTime(25)));

        var after = Numbers(s);
        static bool Clock(string way) => way.StartsWith("_paused", StringComparison.Ordinal) || way == "observationTime";
        Assert.DoesNotContain(before.Keys, way => !Clock(way) && !after.ContainsKey(way));
        Assert.Empty(after.Where(n => !Clock(n.Key) && (!before.TryGetValue(n.Key, out double then) || !then.Equals(n.Value)))
            .Select(n => $"{n.Key}: {before.GetValueOrDefault(n.Key)} to {n.Value}"));
    }

    // A session each of whose fields has one made up entry.
    static InstanceSessionPoe2 MadeUpSession()
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100), random: new Random(1), startingFlasks: false,
            monsters: [Still(230, 200)]);
        s.Handle(WornStats.AreaGenerated, 0);
        foreach (var f in FieldsOf(typeof(InstanceSessionPoe2)).Where(f => !f.Name.StartsWith("_paused", StringComparison.Ordinal)))
            if (f.FieldType == typeof(double)) f.SetValue(s, 5.0);
            else if (f.GetValue(s) is var held && (held is null || held is ICollection { Count: 0 } and not Array) && MadeUp(f.FieldType, 7) is { } made) f.SetValue(s, made);
        var poise = WornStats.Get(s, "_playerPoise")!.GetType();
        var poises = Array.CreateInstance(poise, 1);
        poises.SetValue(MadeUp(poise, 4), 0);
        WornStats.Set(s, "_monsterPoise", poises);
        WornStats.Set(s, "_playerPoise", MadeUp(poise, 4)!);
        var state = ((Array)WornStats.Get(s, "_monsterStates")!).GetValue(0)!;
        var clip = state.GetType().GetField("ClipMove")!;
        clip.SetValue(state, MadeUp(clip.FieldType, 4));
        return s;
    }

    static IEnumerable<FieldInfo> FieldsOf(Type type)
    {
        for (var t = type; t is not null && t != typeof(object); t = t.BaseType)
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) yield return f;
    }

    static bool Ours(Type type) => type.Assembly == typeof(InstanceSessionPoe2).Assembly || type.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal);

    static object? MadeUp(Type type, int depth)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner) return MadeUp(inner, depth);
        if (type == typeof(double)) return 5.0;
        if (type == typeof(string)) return "";
        if (type.IsPrimitive || type.IsEnum) return Activator.CreateInstance(type);
        if (type == typeof(double[])) return new[] { 5.0 };
        if (type.IsArray) return Array.CreateInstance(type.GetElementType()!, 0);
        if (type.IsInterface && type.IsGenericType && type.GetGenericArguments() is [var element] && type.IsAssignableFrom(element.MakeArrayType()))
            return Array.CreateInstance(element, 0);
        if (depth == 0 || type.IsAbstract || type.IsInterface || typeof(Delegate).IsAssignableFrom(type)) return null;
        if (type.IsGenericType && type.GetGenericTypeDefinition() is var of && (of == typeof(List<>) || of == typeof(Dictionary<,>) || of == typeof(HashSet<>)))
        {
            object made = Activator.CreateInstance(type)!;
            var entry = type.GetGenericArguments().Select(a => MadeUp(a, depth - 1)).ToArray();
            if (made is IList list && entry[0] is not null) list.Add(entry[0]);
            if (made is IDictionary pairs && entry[0] is not null && entry[1] is not null) pairs[entry[0]!] = entry[1];
            return made;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(System.Collections.Immutable.ImmutableArray<>)) return type.GetField("Empty")!.GetValue(null);
        if (!Ours(type)) return null;
        object one = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        foreach (var f in FieldsOf(type)) if (MadeUp(f.FieldType, depth - 1) is { } value) f.SetValue(one, value);
        return one;
    }

    // Every number within the session by its way there.
    static Dictionary<string, double> Numbers(object of)
    {
        var numbers = new Dictionary<string, double>();
        void Look(object? value, string way, int depth)
        {
            if (value is double number) { numbers[way] = number; return; }
            if (value is null or string || depth == 0) return;
            if (value is IDictionary pairs) { int k = 0; foreach (var v in pairs.Values) Look(v, $"{way}[{k++}]", depth - 1); return; }
            if (value is IList list) { for (int k = 0; k < Math.Min(list.Count, 3); k++) Look(list[k], $"{way}[{k}]", depth - 1); return; }
            if (value is Delegate || value.GetType() is var type && (type.IsPrimitive || type.IsEnum || !Ours(type))) return;
            foreach (var f in FieldsOf(value.GetType())) Look(f.GetValue(value), way.Length == 0 ? f.Name : $"{way}.{f.Name}", depth - 1);
        }
        Look(of, "", 9);
        return numbers;
    }

    [Fact]
    public void A_buried_blade_stands_its_own_time_over_a_pause()
    {
        if (!Ready) return;
        var s = Fight("EarthrendPlayer", 1, [], CharacterClass.Duelist, null, []);
        Use(s, 1, 3.5, 20);
        Assert.Single(s.BuriedBlades);
        Pause(s, 3.5, 33.5);
        Run(s, 33.5, 39);
        Assert.Single(s.BuriedBlades);
        Run(s, 39, 40.5);
        Assert.Empty(s.BuriedBlades);
    }

    [Fact]
    public void Bonestorms_spikes_are_no_older_after_a_pause()
    {
        if (!Ready) return;
        var s = Fight("BonestormPlayer", 1, [], CharacterClass.Sorceress, []);
        List<double> Spikes() => [.. (List<double>)WornStats.Get(s, "_boneSpikes")!];
        Use(s, 1, 1.9, 40, hold: 10);
        var before = Spikes();
        Assert.NotEmpty(before);
        Pause(s, 1.9, 21.9);
        Assert.Equal(before, Spikes().Take(before.Count));
        Assert.Equal(1.9, s.GameTime(21.9), 6);
    }

    [Fact]
    public void The_time_to_let_a_channel_go_waits_for_the_end_of_the_pause()
    {
        if (!Ready) return;
        var s = SkillsEastWorldPoe2.InFight("SnipePlayer", 1, 1);
        s.Handle(PresetWorldPoe2.UseAt(SkillsEastWorldPoe2.Skill, 10, 0), 1);
        if (s.PerfectWindow is not { } before) return;
        double least = s.ChannelLeast!.Value;
        Pause(s, 1.05, 21.05);
        var after = s.PerfectWindow!.Value;
        Assert.Equal((before.From, before.To, least), (after.From, after.To, s.ChannelLeast!.Value));
        Assert.Equal(1.05, s.GameTime(21.05), 6);
    }
}
