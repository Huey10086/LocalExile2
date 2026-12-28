using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>A tamed beast's projectiles, mortars and spells (InstanceSessionPoe2.BeastCasts.cs), with real beasts.</summary>
[Collection(SharedState.Name)]
public sealed class BeastCastsPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public BeastCastsPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const int Big = 1_000_000_000;
    const double Began = 4;
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() => Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json")));
    static readonly Lazy<Dictionary<ushort, Poe2Monsters.Variety>> Beasts = new(() => Poe2Monsters.Beasts(Varieties.Value));
    static readonly Lazy<Poe2MonsterRarity.Table> Mods = new(() => Poe2MonsterRarity.Load(PresetWorldPoe2.Table("monster-mods.json")));
    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));

    static object Of(object from, string field) => from.GetType().GetField(field, Any)!.GetValue(from)!;
    static void Put(object to, string field, object? value) => to.GetType().GetField(field, Any)!.SetValue(to, value);
    static object Call(InstanceSessionPoe2 s, string method, params object?[] given) =>
        typeof(InstanceSessionPoe2).GetMethods(Any).First(m => m.Name == method && m.GetParameters().Length == given.Length).Invoke(s, given)!;
    static object Beast(InstanceSessionPoe2 s) => ((IList)Of(s, "_minions"))[0]!;
    static IReadOnlyList<MonsterMove> Casts(InstanceSessionPoe2 s) => (IReadOnlyList<MonsterMove>)Call(s, "BeastCasts", Beast(s));

    // The beast at (200, 220) in open ground (but where `closed`), held still, the player out of its way.
    static InstanceSessionPoe2 World(string beast, Func<int, int, bool>? closed, params Poe2Monster[] monsters)
    {
        var tamed = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "SummonBeastPlayer");
        var variety = Varieties.Value.Values.First(v => v.Beast != 0 && v.TamedAs is null && v.Id.EndsWith("/" + beast, StringComparison.Ordinal));
        var gem = new SavedGem(tamed.Hash, 20, 0, null, new SavedItem(0, 0, 0, tamed.Hash, 1, Tamed: new(variety.Beast, (byte)MonsterRarity.Normal, [])));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, [gem], monsters);
        typeof(InstanceSessionPoe2).GetProperty("TamedAs")!.SetValue(s, (Func<ushort, Poe2Monsters.Variety?>)(h => Beasts.Value.GetValueOrDefault(h)));
        typeof(InstanceSessionPoe2).GetProperty("MonsterMods")!.SetValue(s, Mods.Value);
        (s.BonusSpirit, s.CombatRules, s.CombatRandom, s.HitTypes, s.AnimationClips) = (2000, true, new ItemWorldPoe2.Always(0.9999), HitTypes.Value, Clips.Value);
        s.AilmentRandom = new ItemWorldPoe2.Always(0.9999);
        s.WalkArea = new Poe2Pathfinder.Area(460, 460, (x, y) => closed?.Invoke(x, y) == true ? 0 : 255);
        // The shots ask their own layer.
        s.ShotGrid = ([.. Enumerable.Range(0, 460 * 460).Select(k => (byte)(closed?.Invoke(k % 460, k / 460) == true ? 0 : 255))], 460, 460);
        Run(s, 0.1, 0.2);
        Hold(s);
        To(s, 0.2, Began);
        ((MonsterWalk)Of(Beast(s), "Walk")).Place((200, 220), Began);
        return s;
    }

    static void Hold(InstanceSessionPoe2 s) { Put(Beast(s), "FreeAt", 1000.0); Put(Beast(s), "Hit", null); }
    static void To(InstanceSessionPoe2 s, double from, double until)
    {
        for (double t = from; t < until - 1e-9; t += 1 / 30.0) { Hold(s); Run(s, t, Math.Min(until, t + 1 / 30.0)); }
    }

    static Poe2Monster Foe(int x, int y = 220) => Still(x, y, Big, level: 1);
    static int Lost(InstanceSessionPoe2 s, int i) => Big - s.MonsterLife(i);
    static void Uses(InstanceSessionPoe2 s, MonsterMove move) => Call(s, "BeastUses", Beast(s), move, 0, (200, 220), Began, null);

    [Theory]
    [InlineData("HyenaCentaurSpearBossMinion_", "HyenaCentaurSpearThrow", MonsterMoveKind.Projectile)]
    [InlineData("HuhuGrubLarvaeRanged1Spectre", "HuhuGrubLarvaeMortar", MonsterMoveKind.Mortar)]
    public void Its_projectile_flies_there_and_hits(string beast, string effect, MonsterMoveKind kind)
    {
        if (!Ready) return;
        var s = World(beast, null, Foe(225), Foe(200, 260));
        var move = Assert.Single(Casts(s), x => x.Effect == effect);
        Assert.Equal(kind, move.Kind);
        Uses(s, move);
        double? struck = null;
        for (double t = Began; t < Began + 5; t += 1 / 30.0)
        {
            To(s, t, t + 1 / 30.0);
            if (struck is null && Lost(s, 0) > 0) struck = t;
        }
        Assert.NotNull(struck);
        // Not before its flight's end.
        Assert.True(struck > Began + 15 / move.Shot!.CellsPerSecond, $"struck at {struck}");
        Assert.Equal(0, Lost(s, 1));
    }

    [Fact]
    public void A_wall_stops_its_projectile()
    {
        if (!Ready) return;
        var s = World("HyenaCentaurSpearBossMinion_", (x, _) => x is > 210 and < 214, Foe(225));
        Uses(s, Casts(s).First(x => x.Effect == "HyenaCentaurSpearThrow"));
        To(s, Began, Began + 5);
        Assert.Equal(0, Lost(s, 0));
    }

    // It shoots at what its own swing does not reach, and only once in its cooldown (4.5 s).
    [Fact]
    public void It_throws_by_itself_when_its_enemy_is_out_of_reach()
    {
        if (!Ready) return;
        var s = World("HyenaCentaurSpearBossMinion_", null, Foe(222));
        var move = Casts(s).First(x => x.Effect == "HyenaCentaurSpearThrow");
        Put(Beast(s), "FreeAt", Began);
        Put(Beast(s), "NextDecision", Began);
        Run(s, Began, Began + 0.1);
        var ready = (IDictionary)Of(Beast(s), "MovesReady");
        Assert.True((double)ready[move.SkillId]! >= Began + move.CooldownSeconds);
        To(s, Began + 0.1, Began + 4);
        Assert.True(Lost(s, 0) > 0);
    }

    // A minion's spell has all of the monster spell damage; a monster of this server deals DamageScalePercent of it.
    [Fact]
    public void Its_spell_deals_the_whole_of_a_monsters_spell_damage()
    {
        if (!Ready) return;
        var s = World("ChimeraWetlandsBossMinion1", null, Foe(212));
        var move = Casts(s).First(x => x.Spell && x.Kind == MonsterMoveKind.Area);
        var monster = (Poe2Monster)Of(Beast(s), "Monster");
        var row = monster.Kit!.Rows!.First(r => r.Id == (move.HitEffect ?? move.Effect));
        Assert.Equal(Poe2MonsterSkills.SpellHit(row.Spell!, row.Multiplier, monster.Level, scale: 1), move.Damage);
        Uses(s, move);
        To(s, Began, Began + 8);
        Assert.True(Lost(s, 0) > 0);
        Assert.False((bool)Of(Beast(s), "Casts"));
    }
}
