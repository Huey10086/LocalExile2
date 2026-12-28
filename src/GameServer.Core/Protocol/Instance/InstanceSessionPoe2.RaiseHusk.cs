using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Raise Husk, the skill of the unique wand Grasp of Undeath (UniqueGrantsRaiseHuskSkill1, ModGrantedSkills: RaiseHuskPlayer; build
/// 27491293): "Trigger Raise Husk if a Minion is killed this way", that is by its "Spells you cast remove {0}% of your maximum Life from
/// a nearby Minion" (<see cref="SpellDrains"/>). The Husk (MinionType HuskMinion) rises where that minion fell (inferred: the trigger
/// names no place), stays base_skill_effect_duration (20 s), at most base_number_of_husks_allowed (10, the oldest goes), and loses
/// zombie_base_decay_rate_permyriad (6 %) of its maximum life a second, zombie_decay_rate_increase_+%_final (50 %) more each second;
/// client 1.0.1 names it husk_decay_rate_increase_+%_final (25 %).
/// One that is killed leaves its RaiseHuskTriggeredPoisonCloud: a growing cloud as the Sniper's, whose poison is dealt as though Hitting
/// with 10 % of its maximum life as Chaos.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The minions Raise Husk makes.</summary>
    public const string HuskVariety = "Metadata/Monsters/Zombies/PlayerSummoned/PlayerSummonedHusk";

    /// <summary>The level Grasp of Undeath grants it at (its item text "Grants Skill: Level 7 Raise Husk", poe2db.tw; ModGrantedSkills has the
    /// skill without a level).</summary>
    public const int HuskLevel = 7;

    // No skill of the client's list: the wand's skill is triggered, never used. It only tells the Husks from the other minions.
    private const uint HuskSkillId = 0x00FF_0001;

    private const string HuskGemEffect = "RaiseHuskPlayer", HuskCloudEffect = "RaiseHuskTriggeredPoisonCloud";

    private (Poe2Gems.Gem Gem, Poe2Gems.Combat Combat)? HuskSkill()
    {
        if (PassiveStat("spells_trigger_raise_husk_when_they_kill_a_nearby_minion") <= 0 || _gemTable.FindEffect(HuskGemEffect) is not { } gem) return null;
        return gem.At(ItemSkill(HuskRaiser)?.Level ?? EquippedLevel(gem, HuskLevel))?.Combat is { } combat ? (gem, combat) : null;
    }

    private IEnumerable<byte[]> RaiseHusk((int X, int Y) cell, double now)
    {
        if (HuskSkill() is not { } husk || SkillMinionType(HuskVariety, husk.Combat) is not { } type) return [];
        int Of(string stat) => husk.Combat.Stat(stat) is not 0 and var own ? own : husk.Gem.Effect.Sets is [var set, ..] ? set.Stats.GetValueOrDefault(stat) : 0;
        double seconds = Of("base_skill_effect_duration") / 1000.0;
        return SpawnMinion(type, cell, seconds, HuskSkillId, Of("base_number_of_husks_allowed"), now, m =>
            (m.DecayPercent, m.DecayMore) = (Of("zombie_base_decay_rate_permyriad") / 100.0, (Of("zombie_decay_rate_increase_+%_final") + Of("husk_decay_rate_increase_+%_final")) / 100.0));
    }

    // The decaying minions' life loss, each full second since they rose; it can kill.
    private IEnumerable<byte[]> DecayTick(double now)
    {
        foreach (var m in _minions.Where(m => m.DecayPercent > 0 && m.Life > 0).ToList())
            while (m.DecayPaid + 1 <= now - m.SummonedAt + 1e-9 && m.Life > 0)
            {
                double percent = m.DecayPercent * Math.Pow(1 + m.DecayMore, m.DecayPaid++);
                foreach (var msg in HurtMinion(m, (int)Math.Max(1, Math.Round(m.MaximumLife * percent / 100, MidpointRounding.AwayFromZero)), now)) yield return msg;
            }
    }

    // A Husk that was killed; one that its time or the limit takes away was not ("Minions are only Killed if they reach 0 life").
    private IEnumerable<byte[]> HuskCloud(Minion m, double now)
    {
        if (m.Life > 0 || m.Monster.Kit?.DeathCloud is not { } cloud) return [];
        int poison = (int)Math.Round(m.MaximumLife * cloud.Skill.Stat("triggered_poison_cloud_base_chaos_damage_%_of_minion_maximum_life") / 100.0, MidpointRounding.AwayFromZero);
        return LayMinionGas(new MinionGas(m, MinionCell(m, now), cloud.Skill.Stat("active_skill_base_area_of_effect_radius"), cloud.Skill.Stat(GasGrowth) / 100.0,
            cloud.Skill.Stat(GasGrowth + "_max") / 100.0, now, now + cloud.Skill.Stat("base_skill_effect_duration") / 1000.0)
        {
            Poison = (poison, poison), Blast = cloud.Damage, Element = Poe2SkillKinds.Element.Chaos, Command = false,
        }, now);
    }
}
