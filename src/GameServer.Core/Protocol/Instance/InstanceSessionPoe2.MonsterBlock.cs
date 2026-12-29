using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Monsters that block. The chance and what of a blocked hit still passes are their own modifiers' (MonsterVarieties Mods: monster_base_block_%,
/// base_block_%_damage_taken, additional_maximum_block_%; data/poe2/monster-mods.json "drops"): MonsterAttackBlock30Bypass10 is 20 % and 10 %, a Skeletal
/// Knight's MonsterBlock100 is capped at 50 + 25 % and lets nothing through. Recorded on the official server, 28 Dec, 1.0.1: shield skeletons blocked 64 of 313
/// hits (65.1 expected), the knights 56 of 74. "You will still take any Stun from the Blocked hit" (KeywordPopups 72): the build-up came in full.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether monsters block (env <c>Game_POE2_MONSTER_BLOCK</c>, on unless "0").</summary>
    public static bool MonstersBlock { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_BLOCK") != "0";

    private const byte BlockedHitFlag = 0x40, HitTypeFlags = 0x1f;

    /// <summary>The i-th monster's chance to block a hit, in percent.</summary>
    public int MonsterBlockChance(int i) => !MonstersBlock ? 0
        : Math.Clamp(OwnBlockStat(i, "monster_base_block_%"), 0,
            Math.Min(Poe2CombatRules.AbsoluteMaxBlock, Poe2CombatRules.BaseMaxBlock + OwnBlockStat(i, "additional_maximum_block_%")));

    // A magic, rare or unique one's roll has its type's own modifiers in it; a normal one has no roll, and a rare's follower only the pack's.
    private int OwnBlockStat(int i, string stat) => MonsterModStat(i, stat) is var rolled and not 0 ? rolled
        : i >= 0 && i < _monsters.Count ? MonsterMods.DropsOf(_monsters[i].VarietyId).GetValueOrDefault(stat) : 0;

    // What is left of a hit that the i-th monster blocks; null: it does not block it. "You can't Block while Stunned or Frozen."
    private int? BlockedByMonster(int i, int damage, double now)
    {
        if (damage <= 0 || MonsterBlockChance(i) is not (> 0 and var chance) || PoiseOf(i).Stunned(now) || IsMonsterFrozen(i, now)) return null;
        int roll = CombatRandom.Next(100);
        measure?.Emit("block_check", now, PlayerId, MonsterId(i), new { chance_percent = chance, roll_percent = roll });
        if (roll >= chance) return null;
        double passes = Math.Clamp(OwnBlockStat(i, "base_block_%_damage_taken"), 0, 100) / 100.0;
        if (_trackedHits.TryGetValue(i, out var t) && t.At == now)
        {
            // The hit names only the types that did damage.
            t.Hit[StunPoe2.ActionHitFlagsAt + 1] |= BlockedHitFlag;
            if (damage * passes < 1) t.Hit[StunPoe2.ActionHitFlagsAt + 1] &= unchecked((byte)~HitTypeFlags);
            else if (_hitPhysicalShare is { } physical && damage * physical * passes < 1) t.Hit[StunPoe2.ActionHitFlagsAt + 1] &= 0xfe;
        }
        return (int)Math.Floor(damage * passes + 1e-9);
    }
}
