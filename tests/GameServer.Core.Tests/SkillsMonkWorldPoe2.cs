using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The fights of the Monk's skill tests: SkillsEastWorldPoe2's, with gem quality and with Power Charges.</summary>
static class SkillsMonkWorldPoe2
{
    public static uint SkillAt(int slot) => InstanceGemsPoe2.GemSkillId(slot);

    /// <summary>The quarterstaff of the highest item level.</summary>
    public static Poe2Items.ItemType Staff => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 16 && t.DropLevel > 0 && !t.Id.Contains("Dev") && !t.Id.Contains("Unique")
        && !t.Id.Contains("Test") && t.Weapon is not null && Item.CanSerialize(t.Components)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First();

    /// <summary>A level 90 Monk with the best quarterstaff and the gems in slots 0, 1 ..., all of one level and quality.</summary>
    public static InstanceSessionPoe2 Monk(string[] effects, int level, int seed, int quality, params Poe2Monster[] monsters)
    {
        var gems = effects.SelectMany((e, slot) => new[] { new SavedGem(Gem(e).Hash, level, slot) }
            .Concat(quality == 0 ? [] : [new SavedGem(Gem(e).Hash, quality, slot, Poe2Gems.QualitySocket)])).ToList();
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Monk, gems, monsters, new Random(seed));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.GroundEffectsEnabled = true;
        s.Arrange("wear", 0.01, Staff.Id);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    public static (int X, int Y) PlayerAt(InstanceSessionPoe2 s, double now) => ((int X, int Y))Call(s, "PlayerCellAt", now)!;

    /// <summary>The monster is Primed for Stun.</summary>
    public static void Prime(InstanceSessionPoe2 s, int i, double now)
    {
        var poise = (StunPoe2.Poise)Call(s, "PoiseOf", i)!;
        (poise.LastHit, poise.NoDecayUntil, poise.Buildup) = (now, now + 30, (double)Call(s, "MonsterStunThreshold", i)! * 0.9);
        Assert.True(s.MonsterPrimedForStun(i));
    }

    public static void Charge(InstanceSessionPoe2 s, int count, double now) => s.GainCharges(ChargeTypePoe2.Power, count, now);
}
