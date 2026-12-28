using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Fights for the Warrior's skills: SkillsWestWorldPoe2's with every roll in the middle of its range, a quality for the
/// gem and the grounds switched on, so that two fights differ by nothing but what a test changes.</summary>
static class WarriorWorldPoe2
{
    public static InstanceSessionPoe2 Fight(string effect, int level, int quality, IReadOnlyList<Poe2Monster> monsters, IReadOnlyList<string>? wear = null,
        double roll = 0.5, int added = 10_000, bool rules = false, IReadOnlyDictionary<string, int>? made = null, string? support = null, params (string Effect, int Level)[] others)
    {
        SavedGem Of(string id, int l, int slot, int q) => new(Gem(id).Hash, l, slot,
            Item: q == 0 ? null : new SavedItem(0, 0, 0, Gem(id).Hash, 1, Craft: new SavedCraft(Quality: (byte)q)));
        var gem = Gem(effect);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior,
            [Of(effect, level, 0, quality), .. others.Select((o, k) => Of(o.Effect, o.Level, k + 1, 0)),
            .. support is null ? Array.Empty<SavedGem>() : [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == support).Hash, 1, 0, 0)]], monsters, new ItemWorldPoe2.Always(roll), made: made);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.GroundEffectsEnabled = true;
        // One command: it puts on these items and nothing else.
        IReadOnlyList<string> items = wear ?? [.. Hands(gem).Select(Base)];
        if (items.Count > 0) Assert.True(s.Arrange("wear", 0.01, string.Join(" + ", items)).Result.Ok);
        s.Arrange("mana", 0.01, "on");
        s.BonusPlayerStats["global_always_hit"] = 1;
        // A blow so strong that whole points of damage do not show in the ratio of two hits (0: the bare weapon).
        if (added > 0) s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = added;
        s.CombatRules = rules;      // armour and evasion
        if (rules) s.CombatRandom = new ItemWorldPoe2.Always(0.999);      // no critical hits
        s.Tick(0.1);
        return s;
    }

    /// <summary>The same fight without the clips' ways: a slam's area measured from where he stands. What carries him: ClipMovesPoe2Tests,
    /// EarthshatterBuildPoe2Tests, WarriorTextPoe2Tests.</summary>
    public static InstanceSessionPoe2 FromAStand(this InstanceSessionPoe2 s) { s.ClipMoves = false; return s; }

    /// <summary>The monster with these defences; <c>Still</c> has none.</summary>
    public static Poe2Monster With(this Poe2Monster m, int armour, int evasion = 0) =>
        m with { LevelStats = new(m.Level, (int)m.Object.Life, 0, 0, 0, evasion, armour) };

    /// <summary>A stat set's share of the weapon's damage at a gem level, 1 for all of it.</summary>
    public static double Share(string effect, int level, int set) =>
        1 + Gem(effect).At(level)!.Combat!.Sets!.First(s => s.Set == set).Multiplier / 10_000.0;

    /// <summary>The i-th monster is filled for a heavy stun up to 90 % of its threshold.</summary>
    public static void Prime(InstanceSessionPoe2 s, int i, double now, double part = 0.9)
    {
        var poise = (StunPoe2.Poise)WornStats.Call(s, "PoiseOf", i)!;
        (poise.LastHit, poise.NoDecayUntil, poise.Buildup) = (now, now + 30, (double)WornStats.Call(s, "MonsterStunThreshold", i)! * part);
    }

    /// <summary>What every monster lost from <paramref name="from"/> on, tick by tick, after a use of the slot's skill towards (dx, dy)
    /// or on a monster.</summary>
    public static List<(double At, int Monster, double Life)> Hits(InstanceSessionPoe2 s, double from, double until, int monsters, (int X, int Y)? aim = null,
        int? target = null, int slot = 0, double hold = 0.05, double step = 1 / 60.0, uint? skill = null)
    {
        var lost = new List<(double, int, double)>();
        var life = Enumerable.Range(0, monsters).Select(s.MonsterLife).ToArray();
        void See(double t) { for (int i = 0; i < monsters; i++) if (s.MonsterLife(i) != life[i]) { lost.Add((t, i, (double)life[i] - s.MonsterLife(i))); life[i] = s.MonsterLife(i); } }
        uint id = skill ?? Slot(slot);
        if (aim is { } a) s.Handle(PresetWorldPoe2.UseAt(id, a.X, a.Y), from);
        else if (target is int i) { var c = s.MonsterCell(i, from); s.Handle(PresetWorldPoe2.UseOn(id, s.MonsterId(i), c.X, c.Y), from); }
        bool held = aim is not null || target is not null;
        See(from);
        for (double t = from + step; t < until; t += step)
        {
            if (held && t >= from + hold) { held = false; s.Handle(Release, t); }
            s.Tick(t);
            See(t);
        }
        return lost;
    }
}
