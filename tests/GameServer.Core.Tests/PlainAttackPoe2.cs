using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the hands' own attacks (Mace Strike, Bow Shot, Punch) deal of the weapon's damage at a character level, read from gems.json by
/// itself: the highest level whose required character level is reached. 1 at level 1, 3.12 at level 90 for all but Crossbow Shot and Spear Throw.</summary>
static class PlainAttackPoe2
{
    static readonly Lazy<double> Mace = new(() => Share("Melee1HMacePlayer", 90));

    /// <summary>For the benches' characters of level 90 and 100, any weapon but a crossbow.</summary>
    public static double Grown => Mace.Value;

    /// <summary>The whole points it deals of this much of the weapon and the added damage of one type, at level 90 and 100.</summary>
    public static int Of(double weapon) => (int)Math.Round(weapon * Grown);

    /// <summary>The weapon's damage behind a hit of the own attack of this session: what the shares of skills are of.</summary>
    public static double Weapon(InstanceSessionPoe2 s, double hit) => hit / Share(s.PlayerEffectId(Poe2StartingSkills.WeaponAttackId)!, (int)WornStats.Get(s, "_level")!);

    public static double Share(string effect, int characterLevel) => Share(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect), characterLevel);

    /// <summary>The attack this weapon has by itself; 1 for a talisman, which has none of its own.</summary>
    public static double Share(Poe2Items.ItemType held, int characterLevel) => held.Attack is null ? 1 :
        Share(PresetWorldPoe2.Gems.Gems.First(g => g.Levels.Any(l => l.EffectsPerLevelRow == held.Attack!.EffectsPerLevelRow)), characterLevel);

    static double Share(Poe2Gems.Gem gem, int characterLevel)
    {
        int level = gem.RequiredLevels.Where(r => r.Character <= characterLevel).Max(r => r.GemLevel);
        return 1 + gem.Levels.Single(l => l.GemLevel == level).Combat!.Sets![0].Multiplier / 10_000.0;
    }
}
