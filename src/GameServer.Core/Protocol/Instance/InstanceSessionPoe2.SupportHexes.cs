using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the supports of curses and marks trigger (build 27491293, the stats' texts):
/// <list type="bullet">
/// <item>Decaying Hex: "trigger Profane Decay on each target Cursed", a debuff that deals nothing and inflicts Decay;</item>
/// <item>Hex Bloom: "Curses from Supported Skills spread to enemies within 3 metres when a Cursed enemy dies". Inferred: to all of them
/// (the text has no number, the stat's id has an X that is 1), and the spread curse keeps the time that was left;</item>
/// <item>Burning Inscription: "Triggers Burning Inscription on expiry" of a Runic Inscription (a curse's circle when the curse lands,
/// Bone Blast's when it bursts, Profane Ritual's at its end): Ignited Ground "as though dealing Fire Damage equal to {0}% of your Maximum Mana";</item>
/// <item>Charged Mark: Shocked Ground at the target when the mark activates.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Hex Bloom's 3 metres, in area units.</summary>
    private const int HexBloomReach = 30;

    // What the supports of a curse do to a monster it has just been put on.
    private IEnumerable<byte[]> OnCursed(Debuff curse, int i, double now) => WastingHex(curse, i, now).Concat(DecayingHex(curse, i, now));

    private IEnumerable<byte[]> DecayingHex(Debuff curse, int i, double now)
    {
        if (SocketedSkill(curse.EffectId) is not uint skill || GemModifiers(skill).Stat("curse_triggers_decaying_hex") == 0
            || _gemTable.Triggered("TriggeredDecayingHexPlayer") is not { } hex || TriggeredSpell(skill, hex, MonsterCell(i, now), now) is not { } spell) return [];
        var (first, m) = (spell.Def.First, ModifiersOf(spell.Cast));
        string key = $"decaying hex:{skill}";
        var sent = SpellAddDot(i, key, 0, now + first.Stat("base_skill_effect_duration", first.DurationMs) / 1000.0 * m.DurationMultiplier, now, null, spell).ToList();
        if (_spellDots.FirstOrDefault(d => d.Monster == i && d.Key == key) is { } decay)
            decay.Inflicts = first.Stat("base_decay_to_inflict_per_minute") / 60.0
                * Math.Max(0, 1 + (m.Stat("decay_inflicted_+%") + S(CombatStatsLocked(now), "decay_inflicted_+%")) / 100.0)
                * Math.Max(0, 1 + m.Stat("support_decay_decay_inflicted_+%_final") / 100.0);
        return sent;
    }

    // The i-th monster died: the curses that spread. After the death, so that what it sets off meets the monsters as they are then.
    private void HexBloomOnDeath(int i, double now)
    {
        if (!_debuffs.TryGetValue(i, out var list)) return;
        var blooms = list.Where(d => d.Kind == Poe2SkillKinds.Kind.Curse && now < d.Until && SocketedSkill(d.EffectId) is uint s
            && GemModifiers(s).Stat("transfer_hexes_to_X_nearby_enemies_on_kill") + BagStat("transfer_hexes_to_X_nearby_enemies_on_kill") > 0).ToList();
        if (blooms.Count == 0) return;
        var at = MonsterCell(i, now);
        Schedule(now, t =>
        {
            var sent = new List<byte[]>();
            foreach (var curse in blooms)
            {
                if (SocketedSkill(curse.EffectId) is not uint skill || GemCombat(skill) is not { } combat) continue;
                for (int k = 0; k < _monsters.Count; k++)
                {
                    if (!MonsterAlive(k) || _monsters[k].Level > LevelLimit(combat) || MonsterCurseShare(k) <= 0 || !InArea(k, at, AreaCells(HexBloomReach) + AreaSlack, t)
                        || DebuffsOn(k, t).Any(d => d.EffectId == curse.EffectId && d.Until >= curse.Until)) continue;
                    sent.AddRange(SetCurse(k, curse, t));
                    sent.AddRange(OnCursed(curse, k, t));
                }
            }
            return sent;
        });
    }

    // A Runic Inscription of the skill has run out at a cell.
    private IEnumerable<byte[]> InscriptionExpired(uint skillId, SkillModifiers m, (int X, int Y) at, double now)
    {
        if (m.Stat("triggers_burning_runes_on_placing_ground_rune") == 0 || _gemTable.Triggered("TriggeredBurningRunesPlayer") is not { } rune
            || TriggeredSpell(skillId, rune, at, now) is not { } spell) return [];
        var (first, own) = (spell.Def.First, ModifiersOf(spell.Cast));
        int fire = (int)(_maximumMana * (long)first.Stat("support_burning_runes_base_fire_damage_equal_to_%_maximum_mana") / 100);
        if (fire <= 0) return [];
        return ShowTriggered(skillId, rune, at).Concat(AddGround(new("IgnitedGround", first.Stat("ground_fire_art_variation"), at,
            SpellRadius(first.Stat("active_skill_base_area_of_effect_radius", first.Radius), spell) - SpellSlack, first.Stat("base_skill_effect_duration", first.DurationMs) / 1000.0 * own.DurationMultiplier,
            Hostile: false, Dot: [], Key: $"burning inscription:{skillId}") { Stand = IgnitedGroundOf(spell, Dealing(first, (Poe2DamageType.Fire, fire))), Grows = GroundGrowth(own, 0, 0) }, now));
    }

    // Whether the skill's own circle is a Runic Inscription, a curse's apart.
    private static bool PlacesInscription(SpellCast c) => c.Cast.Is("CreatesGroundRune");

    // A mark of the skill's activated on the i-th monster (KeywordPopups MarkActivate): for its support, and for all that marks activating do.
    private List<byte[]> MarkActivated(uint skillId, int i, double now)
    {
        GloryOfMark(now);
        return [.. ChargedMark(skillId, i, now), .. OnMarkActivated(now)];
    }

    private IEnumerable<byte[]> ChargedMark(uint skillId, int i, double now)
    {
        if (GemModifiers(skillId).Stat("support_trigger_shocked_ground_on_mark_activate") == 0 || _gemTable.Triggered("TriggeredChargedMarkPlayer") is not { } mark) return [];
        var at = MonsterCell(i, now);
        if (TriggeredSpell(skillId, mark, at, now) is not { } spell || !TriggerRolled(spell.Def.First.Stat("chance_to_trigger_shocked_ground_on_mark_activated_%"))) return [];
        var (first, own) = (spell.Def.First, ModifiersOf(spell.Cast));
        return AddGround(new("ShockedGround", 0, at, SpellRadius(first.Stat("active_skill_base_area_of_effect_radius", first.Radius), spell) - SpellSlack,
            first.Stat("base_skill_effect_duration", first.DurationMs) / 1000.0 * own.DurationMultiplier, Hostile: false, Dot: [], Key: $"charged mark:{skillId}")
            { Grows = GroundGrowth(own, 0, 0) }, now);
    }
}
