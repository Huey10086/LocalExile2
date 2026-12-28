using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Hand of Chayula (ActiveSkills hand_of_chayula, build 27491293): "Dash to an enemy and Strike them, triggering socketed Marks with
/// increased effect and applying socketed Curses with increased duration." Its support effect gives them mark_effect_+% (20 to 29) and
/// base_curse_duration_+% (100), increases that add up with the player's.
/// Inferred: a mark is triggered as the meta gems' other skills are, so with its cost and its cooldown; a curse is applied, not used, so
/// at once, without cost, and to the struck enemy alone; of more curses than the enemy can have the last socketed stay.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string HandOfChayula = "HandOfChayulaPlayer";

    private IEnumerable<byte[]> HandOfChayulaHit(AttackUse use, int i, double now)
    {
        if (use.Gem.Effect.Id != HandOfChayula) return [];
        if (use.Combat?.Meta is not { } meta) return [];
        var sent = new List<byte[]>();
        foreach (uint id in _socketedSkills.Keys.Where(id => (id & ~0xf00u) == use.SkillId).Order())
        {
            if (SocketedGemOf(id) is not { } inner || Poe2SkillKinds.Of(inner.Gem.Effect.Id) is not { } info || GemCombat(id) is not { } combat) continue;
            if (info.Kind == Poe2SkillKinds.Kind.Curse && _monsters[i].Level <= LevelLimit(combat) && MonsterCurseShare(i) > 0)
            {
                double increased = Math.Max(1, 100 + GemModifiers(id).DurationIncrease);
                double seconds = Keystone("curses_never_expire") ? EndlessSeconds : combat.Stat("base_skill_effect_duration", 6000) / 1000.0
                    * (increased + meta.GetValueOrDefault("base_curse_duration_+%")) / increased;
                sent.AddRange(SetCurse(i, CurseDebuff(inner.Gem.Effect.Id, info, combat, now + seconds, seconds, skill: id), now));
            }
            else if (info.Kind == Poe2SkillKinds.Kind.Mark)
            {
                var at = MonsterCell(i, now);
                var cast = CastOf(_socketedSkills[id], inner.Gem.Effect.Id, 0, MonsterId(i), (0, 0), now, repeat: false, null);
                if (!CooldownReady(cast, now) || !SpendMana(id, out var spent)) continue;
                StartCooldown(cast);
                sent.AddRange([InstanceSkillsPoe2.TriggeredAction(PlayerId, id, NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags), .. spent,
                    .. Curse(id, inner.Gem.Effect.Id, info, combat, at, MonsterId(i), now, meta.GetValueOrDefault("mark_effect_+%"))]);
            }
        }
        return sent;
    }
}
