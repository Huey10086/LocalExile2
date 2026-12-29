using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace GameServer.TestSupport;

/// <summary>
/// Reads the compiled code of this test project and of the server assemblies it uses, and finds the test classes that can
/// change state the whole process shares: a static field or switch, an environment variable, the current directory, the
/// console. Such a class must be in the <see cref="SharedState"/> collection, which xUnit runs alone; elsewhere its change
/// would reach the tests running next to it, and one of them would fail once in a while. It also finds the tests that take
/// an unseeded random generator.
/// </summary>
public class SharedStateGuard
{
    /// <summary>State every session can change without another noticing: tables with an entry per character (tests use names
    /// of their own, and the Atlas is off unless a test here turns it on), what was logged once, and the run counter.</summary>
    static readonly HashSet<string> Separate = ["Poe2TownPortals.ByCharacter", "Poe2Endgame.States", "Poe2Endgame.Open",
        "Poe2Endgame.Layouts", "Poe2Endgame._runs", "Poe2AnimationClips.Gaps", "Poe2ActionStart.Seen",
        // The hashes of files, kept by path, length and time under a lock; and the tests' own object numbers, each given once.
        "Fingerprint.Known", "NavSim.s_ids",
        // From where a shape reaches, worked out once from what is in the key: the same whoever asks first.
        "Poe2GeometryAttack.Starts",
        // The names and hashes of the monsters' types, worked out from variety, row and level alone.
        "MonsterTypeNamesPoe2.Paths", "MonsterTypeNamesPoe2.ByHash",
        // What a gem takes of its supports, worked out once from the gem and these supports alone; and how often, a count of each thread's own.
        "SupportsPoe2.Fits", "SupportsPoe2._fitsMade"];

    static readonly Dictionary<(Type, string), string> SharedCalls = new()
    {
        [(typeof(Environment), nameof(Environment.SetEnvironmentVariable))] = "the environment",
        [(typeof(Environment), "set_CurrentDirectory")] = "the current directory",
        [(typeof(Directory), nameof(Directory.SetCurrentDirectory))] = "the current directory",
        [(typeof(Console), nameof(Console.SetOut))] = "the console",
        [(typeof(Console), nameof(Console.SetError))] = "the console",
        [(typeof(Console), nameof(Console.SetIn))] = "the console",
        [(typeof(System.Globalization.CultureInfo), "set_DefaultThreadCurrentCulture")] = "the culture",
    };

    [Fact]
    public void Tests_that_change_shared_state_run_alone()
    {
        var code = Read.Value;
        var suspects = code.ReachedFrom(code.SharedWrite);
        var faults = code.TestClasses.Where(t => !RunsAlone(t) && suspects.Contains(t)).SelectMany(t => code.Reaches(t, code.SharedWrite)
            .Select(w => $"{t.FullName}: {w}")).ToList();
        Assert.True(faults.Count == 0, "These change process-wide state while other tests run. Put the class in "
            + $"[Collection(SharedState.Name)] and derive it from SharedState: {string.Join("; ", faults)}");
    }

    [Fact]
    public void Tests_draw_from_seeded_random_generators_only()
    {
        var code = Read.Value;
        var suspects = code.ReachedFrom(Code.Unseeded);
        var faults = code.TestClasses.Where(t => t != typeof(SharedStateGuard) && suspects.Contains(t)).SelectMany(t => code.Reaches(t, Code.Unseeded).Select(w => $"{t.FullName}: {w}")).ToList();
        Assert.True(faults.Count == 0, $"These use a generator, or a hash that differs from run to run (ServerRandom.Seed does not), without a seed:\n{string.Join("\n", faults)}");
    }

    static readonly Lazy<Code> Read = new(() => new(typeof(SharedStateGuard).Assembly));

    static bool RunsAlone(Type test)
    {
        string? name = test.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType == typeof(CollectionAttribute))
            ?.ConstructorArguments[0].Value as string;
        return name is not null && test.Assembly.GetTypes().SelectMany(t => t.GetCustomAttributesData())
            .Any(a => a.AttributeType == typeof(CollectionDefinitionAttribute) && a.ConstructorArguments[0].Value as string == name
                && a.NamedArguments.Any(n => n.MemberName == nameof(CollectionDefinitionAttribute.DisableParallelization) && n.TypedValue.Value is true));
    }

    /// <summary>The methods of the test assembly and the assemblies of this repository it uses, and what each one calls.</summary>
    sealed class Code
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        static readonly Dictionary<short, OpCode> OpCodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

        readonly HashSet<Assembly> _ours;
        readonly Dictionary<MethodBase, List<(OpCode Op, MemberInfo Member)>> _uses = [];

        public Code(Assembly tests)
        {
            _ours = [tests, .. SharedState.OwnAssemblies(tests)];
            TestClasses = [.. tests.GetTypes().Where(t => t.GetMethods(All)
                .Any(m => m.GetCustomAttributesData().Any(a => typeof(FactAttribute).IsAssignableFrom(a.AttributeType))))];
        }

        public IReadOnlyList<Type> TestClasses { get; }

        /// <summary>What <paramref name="found"/> says of the members the class' methods use, directly or through others.</summary>
        public IEnumerable<string> Reaches(Type test, Func<MethodBase, IReadOnlyList<(OpCode Op, MemberInfo Member)>, int, string?> found)
        {
            var from = new Dictionary<MethodBase, MethodBase?>();
            var queue = new Queue<MethodBase>();
            void Visit(MethodBase m, MethodBase? by) { if (_ours.Contains(m.Module.Assembly) && from.TryAdd(m, by)) queue.Enqueue(m); }
            foreach (var m in Methods(test)) Visit(m, null);
            var seen = new HashSet<string>();
            while (queue.TryDequeue(out var method))
                for (int i = 0; i < Uses(method).Count; i++)
                {
                    if (found(method, Uses(method), i) is { } what && seen.Add(what))
                    {
                        var path = new List<string>();
                        for (MethodBase? m = method; m is not null; m = from[m]) path.Insert(0, $"{m.DeclaringType?.Name}.{m.Name}");
                        yield return $"{what} ({string.Join(" > ", path)})";
                    }
                    if (Uses(method)[i].Member is MethodBase called) Visit(Definition(called), method);
                }
        }

        Dictionary<MethodBase, List<MethodBase>>? _callers;

        /// <summary>The test classes whose methods use, directly or through others, a member <paramref name="found"/> names: what
        /// <see cref="Reaches"/> finds something for, in one walk for all classes. Ways through a method whose name has
        /// <paramref name="not"/> do not count.</summary>
        public HashSet<Type> ReachedFrom(Func<MethodBase, IReadOnlyList<(OpCode Op, MemberInfo Member)>, int, string?> found, string? not = null)
        {
            if (_callers is null)
            {
                _callers = [];
                var queue = new Queue<MethodBase>();
                void Visit(MethodBase m) { if (_ours.Contains(m.Module.Assembly) && _callers.TryAdd(m, [])) queue.Enqueue(m); }
                foreach (var t in TestClasses) foreach (var m in Methods(t)) Visit(m);
                while (queue.TryDequeue(out var by))
                    foreach (var called in Uses(by).Select(u => u.Member).OfType<MethodBase>().Select(Definition).Distinct())
                    {
                        Visit(called);
                        if (_callers.TryGetValue(called, out var callers)) callers.Add(by);
                    }
            }
            var reaching = new HashSet<MethodBase>();
            var back = new Queue<MethodBase>();
            foreach (var m in _callers.Keys)
                if (Enumerable.Range(0, Uses(m).Count).Any(i => found(m, Uses(m), i) is not null) && reaching.Add(m)) back.Enqueue(m);
            while (back.TryDequeue(out var m))
                foreach (var caller in _callers[m]) if (!(not is not null && caller.Name.Contains(not, StringComparison.Ordinal)) && reaching.Add(caller)) back.Enqueue(caller);
            return [.. TestClasses.Where(t => Methods(t).Any(reaching.Contains))];
        }

        static MethodBase Definition(MethodBase m)
        {
            if (m is MethodInfo { IsGenericMethod: true } g) m = g.GetGenericMethodDefinition();
            return m.DeclaringType is { IsConstructedGenericType: true } t ? m.Module.ResolveMethod(m.MetadataToken)! : m;
        }

        // An async method or iterator starts a generated type whose MoveNext holds its code; starting it is a newobj or a
        // local, so the generated types nested in a class count as the class' own.
        static IEnumerable<MethodBase> Methods(Type t)
        {
            foreach (var m in t.GetMethods(All)) yield return m;
            foreach (var c in t.GetConstructors(All)) yield return c;
            for (var b = t.BaseType; b is not null && b.Assembly == t.Assembly; b = b.BaseType)
                foreach (var m in b.GetMethods(All)) yield return m;
            foreach (var n in t.GetNestedTypes(All).Where(SharedState.IsGenerated))
                foreach (var m in Methods(n)) yield return m;
        }

        /// <summary>The shared state the i-th use changes: a static field it sets, a static table it adds to or takes from.</summary>
        public string? SharedWrite(MethodBase by, IReadOnlyList<(OpCode Op, MemberInfo Member)> uses, int i)
        {
            var (op, member) = uses[i];
            if (member is MethodBase m && SharedCalls.TryGetValue((m.DeclaringType!, m.Name), out var what)) return what;
            if (member is not FieldInfo { IsStatic: true } f || !_ours.Contains(f.Module.Assembly) || by is ConstructorInfo { IsStatic: true }
                || Separate.Contains($"{f.DeclaringType!.Name}.{f.Name}")) return null;
            var next = i + 1 < uses.Count ? uses[i + 1].Member as MethodBase : null;
            bool writes = SharedState.IsShared(f)
                ? op == System.Reflection.Emit.OpCodes.Stsfld || op == System.Reflection.Emit.OpCodes.Ldsflda && next?.Name != nameof(Volatile.Read)
                : !SharedState.IsGenerated(f.DeclaringType!) && f.IsInitOnly
                    && uses.Skip(i + 1).TakeWhile(u => u.Op != System.Reflection.Emit.OpCodes.Newobj || u.Member.DeclaringType != f.FieldType).Any(u => u.Member is MethodBase c && Mutates(c, f.FieldType));
            return writes ? $"{f.DeclaringType!.Name}.{f.Name}" : null;
        }

        // Read from the method as a whole: a table it loads and a call that changes a table of that type.
        static bool Mutates(MethodBase call, Type table) =>
            table.IsGenericType && call.DeclaringType is { IsGenericType: true } on && on.GetGenericTypeDefinition() == table.GetGenericTypeDefinition()
            && on.GenericTypeArguments.SequenceEqual(table.GenericTypeArguments)
            && (call.Name is "set_Item" or "Clear" or "Push" or "Pop" or "Insert"
                || new[] { "Add", "TryAdd", "GetOrAdd", "Remove", "TryRemove", "TryUpdate", "Enqueue", "Dequeue", "TryDequeue" }.Any(n => call.Name.StartsWith(n, StringComparison.Ordinal)));

        // RunMonitor.Progress compares hashes made in the same process, so that they differ between processes does not matter.
        public static string? Unseeded(MethodBase by, IReadOnlyList<(OpCode Op, MemberInfo Member)> uses, int i) => uses[i].Member switch
        {
            ConstructorInfo c when c.DeclaringType == typeof(Random) && c.GetParameters().Length == 0 => Where(by),
            MethodInfo { Name: "get_Shared" } m when m.DeclaringType == typeof(Random) => Where(by),
            MethodInfo m when by.Name != nameof(GetHashCode) && Where(by) != "RunMonitor.Progress" && (m.DeclaringType == typeof(HashCode)
                || m.Name == nameof(GetHashCode) && (m.DeclaringType == typeof(string) || m.DeclaringType == typeof(object))) => Where(by),
            _ => null,
        };

        static string Where(MethodBase by) => $"{by.DeclaringType!.Name}.{by.Name}";

        List<(OpCode Op, MemberInfo Member)> Uses(MethodBase method)
        {
            if (_uses.TryGetValue(method, out var known)) return known;
            var uses = _uses[method] = [];
            if (method.GetCustomAttribute<StateMachineAttribute>() is { } state)
                foreach (var m in state.StateMachineType.GetMethods(All)) uses.Add((System.Reflection.Emit.OpCodes.Call, m));
            if (method.GetMethodBody()?.GetILAsByteArray() is not { } il) return uses;
            Type[]? typeArgs = method.DeclaringType is { IsGenericType: true } d ? d.GetGenericArguments() : null;
            Type[]? methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
            for (int i = 0; i < il.Length;)
            {
                short value = il[i++];
                if (value == 0xfe) value = unchecked((short)(0xfe00 | il[i++]));
                var op = OpCodes[value];
                switch (op.OperandType)
                {
                    case OperandType.InlineField or OperandType.InlineMethod or OperandType.InlineTok:
                        if (method.Module.ResolveMember(BitConverter.ToInt32(il, i), typeArgs, methodArgs) is { } member) uses.Add((op, member));
                        i += 4;
                        break;
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar: i++; break;
                    case OperandType.InlineVar: i += 2; break;
                    case OperandType.InlineI8 or OperandType.InlineR: i += 8; break;
                    case OperandType.InlineSwitch: i += 4 + 4 * BitConverter.ToInt32(il, i); break;
                    default: i += 4; break;
                }
            }
            return uses;
        }
    }
}
