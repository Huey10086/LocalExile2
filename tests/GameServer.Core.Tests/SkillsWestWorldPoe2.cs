using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Fights for the tests of single skills (team skills-west): a level 90 character that has nothing but the skill, the
/// weapon it needs and mana without end, at (200, 200), among still monsters. The same seed gives the same rolls.</summary>
static class SkillsWestWorldPoe2
{
    public const int Life = 100_000_000;
    public static readonly byte[] Release = Convert.FromHexString("01AC00");

    public static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    public static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
    public static int Last(Poe2Gems.Gem gem) => gem.Levels.Where(l => l.GemLevel <= 20).Max(l => l.GemLevel);

    public static Poe2Monster Still(int x, int y, int life = Life, MonsterRarity rarity = MonsterRarity.Normal, int level = 60) =>
        new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, (byte)level, new MonsterObjectPoe2(x, y, (uint)life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity });

    /// <summary>The same with a zombie's body (object size 2, secondary 4): a skill whose clip carries the player along the aim is stopped by it.
    /// Without one he runs on through the point it stands on, as he never does in the client.</summary>
    public static Poe2Monster Solid(int x, int y, MonsterRarity rarity = MonsterRarity.Normal) =>
        Still(x, y, rarity: rarity) is var m ? m with { Variety = new(m.VarietyId, m.Row, [.. MonsterObjectPoe2.BaseComponents], ObjectSize: 2, SecondarySize: 4) } : m;

    /// <summary>The lowest base of a kind of weapon (ItemClasses' wieldable row).</summary>
    public static string Base(int wield) => PresetWorldPoe2.Items.Values
        .Where(t => t.Wieldable == wield && t.DropLevel > 0 && !t.Id.Contains("Dev") && !t.Id.Contains("Unique") && !t.Id.Contains("Test") && Item.CanSerialize(t.Components))
        .OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    /// <summary>What the hands hold for a gem that is not told otherwise (the main hand's kind, then the off hand's): one that wants
    /// both hands gets the two-handed weapon if it takes one, else two of the first (AttacksPoe2.HandsAllow).</summary>
    public static int[] Hands(Poe2Gems.Gem gem) => gem.Weapons is not { Count: > 0 } w ? []
        : gem.Is("DualWieldOnly") ? [w[0], w[0]] : !gem.Is("RequiresBothHands") ? [w[0]] : w.Contains(8) ? [8] : [w[0], w[0]];

    /// <summary>The base of the main hand's weapon among them.</summary>
    public static string Blade(string effect) => Base(Hands(Gem(effect))[0]);

    /// <summary>What the next worlds of this thread roll from.</summary>
    [ThreadStatic] public static int Seed;

    /// <summary>The mean physical damage of a base weapon.</summary>
    public static double WeaponMean(string item) => PresetWorldPoe2.Items[item].Weapon is { } w ? (w.MinimumDamage + w.MaximumDamage) / 2.0 : 0;

    /// <summary>While set, the fights' player has a full life flask in the belt's first place (without it there is none to drink).</summary>
    [ThreadStatic] public static bool LifeFlask;

    static SavedItem[]? Belt => LifeFlask ? [new SavedItem(12, 0, 0, PresetWorldPoe2.Items["Metadata/Items/Flasks/FourFlaskLife1"].Hash, 1)] : null;

    public static InstanceSessionPoe2 Fight(string effect, int level, IReadOnlyList<Poe2Monster> monsters, CharacterClass @class = CharacterClass.Warrior,
        IReadOnlyList<string>? wear = null, params string[] others)
    {
        var gem = Gem(effect);
        List<SavedGem> gems = [new(gem.Hash, level, 0), .. others.Select((o, k) => new SavedGem(Gem(o).Hash, 1, k + 1))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, @class, gems, monsters, random: new Random(1 + Seed), items: Belt);
        s.PlayerClips = PresetWorldPoe2.Clips;
        if (Seed > 0) s.CombatRandom = new Random(1 + Seed);       // whether an attack misses
        // One command wears all of them ("a + b"): a second one would take the first item off again.
        if (string.Join(" + ", wear ?? [.. Hands(gem).Select(Base)]) is { Length: > 0 } items) s.Arrange("wear", 0.01, items);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    public static uint Slot(int slot = 0) => InstanceGemsPoe2.GemSkillId((byte)slot);

    /// <summary>One use towards (dx, dy) from the player, the button held for <paramref name="hold"/> seconds, and the world run
    /// on until <paramref name="until"/>; every message with its time.</summary>
    public static List<(double At, byte[] Message)> Use(InstanceSessionPoe2 s, double at, double until, int dx, int dy = 0, double hold = 0.05, int slot = 0, int? target = null)
    {
        uint id = Slot(slot);
        var c = target is int i ? s.MonsterCell(i, at) : default;
        var sent = s.Handle(target is int m ? PresetWorldPoe2.UseOn(id, s.MonsterId(m), c.X, c.Y) : PresetWorldPoe2.UseAt(id, dx, dy), at).Select(x => (at, x)).ToList();
        bool held = true;
        for (double t = at + 1 / 30.0; t < until; t += 1 / 30.0)
        {
            if (held && t >= at + hold) { held = false; sent.AddRange(s.Handle(Release, t).Select(x => (t, x))); }
            sent.AddRange(s.Tick(t).Select(x => (t, x)));
        }
        return sent;
    }

    public static List<(double At, byte[] Message)> Run(InstanceSessionPoe2 s, double from, double until)
    {
        var sent = new List<(double, byte[])>();
        for (double t = from; t < until; t += 1 / 30.0) sent.AddRange(s.Tick(t).Select(x => (t, x)));
        return sent;
    }

    public static double Lost(InstanceSessionPoe2 s, int i, int life = Life) => life - (double)s.MonsterLife(i);
}
