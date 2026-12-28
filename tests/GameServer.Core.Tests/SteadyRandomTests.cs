using System.Reflection;
using System.Reflection.Emit;

namespace GameServer.Core.Tests;

public class SteadyRandomTests
{
    sealed class Steady(double share) : SteadyRandom
    {
        public override double NextDouble() => share;
        public override int Next(int max) => (int)(share * max);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.5, 500)]
    [InlineData(1, 999)]
    public void A_fixed_generator_gives_a_share_of_a_long_range(double share, long expected)
    {
        var random = new Steady(share);
        Assert.Equal(expected, random.NextInt64(1000));
        Assert.Equal(expected + 7, random.NextInt64(7, 1007));
        Assert.InRange(random.NextInt64(), 0, long.MaxValue - 1);
        Assert.False(SteadyRandomGuard.CanHang(typeof(Steady)));
    }

    // Made while the test runs: the guard would stop the whole project for a class like these in its code.
    [Theory]
    [InlineData("Next", true)]
    [InlineData("Sample", true)]
    [InlineData("NextDouble", false)]
    [InlineData(null, false)]
    public void The_guard_finds_a_generator_that_can_hang(string? fixes, bool hangs)
    {
        var module = AssemblyBuilder.DefineDynamicAssembly(new("Generators"), AssemblyBuilderAccess.Run).DefineDynamicModule("Generators");
        var type = module.DefineType("Generator", TypeAttributes.Public, typeof(Random));
        if (fixes is not null)
        {
            var from = typeof(Random).GetMethod(fixes, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, fixes == "Next" ? [typeof(int)] : [])!;
            var method = type.DefineMethod(fixes, from.Attributes & ~MethodAttributes.NewSlot, from.ReturnType, [.. from.GetParameters().Select(p => p.ParameterType)]);
            var il = method.GetILGenerator();
            if (from.ReturnType == typeof(int)) il.Emit(OpCodes.Ldc_I4_0); else il.Emit(OpCodes.Ldc_R8, 0.5);
            il.Emit(OpCodes.Ret);
        }
        Assert.Equal(hangs, SteadyRandomGuard.CanHang(type.CreateType()));
    }
}
