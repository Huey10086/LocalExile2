using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Dark Effigy: "Raise a Totem that bombards enemies afflicted by Chaos damage over time Debuffs." Its spell (DarkEffigyProjectilePlayer):
/// "Fire a Projectile at every nearby enemy that is afflicted by a Chaos damage over time Debuff. Fires multiple Projectiles at enemies
/// afflicted by multiple Debuffs, but Projectile count cannot be otherwise modified." Nearby is the spell's area radius (120 units);
/// each projectile bursts in the secondary radius (12). The spell is the player's, at the gem's level and with its supports.
/// Burning Effigy (FlameEffigyPlayer, the Searing Wand's own skill) is the same with "one Projectile at each nearby Ignited enemy".
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The effigies' totems and what each fires.
    private const string FlameEffigy = "Metadata/Monsters/Totems/FlameEffigyTotem";
    private static readonly Dictionary<string, string> EffigyBolts = new()
    {
        ["Metadata/Monsters/Totems/DarkEffigyTotem_"] = "DarkEffigyProjectilePlayer", [FlameEffigy] = "FlameEffigyProjectilePlayer",
    };

    private static bool IsEffigy(string variety) => EffigyBolts.ContainsKey(variety);

    private Poe2Gems.Gem? EffigyBolt(uint skillId) => SkillKind(skillId)?.Info.Variety is { } variety && EffigyBolts.GetValueOrDefault(variety) is { } bolt
        ? _gemTable.Triggered(bolt) : null;

    private SpellCast? EffigyCast(uint skillId, (int X, int Y) from, double now)
    {
        if (GemOf(skillId) is not { } g || _player.Skills?.FirstOrDefault(s => s.Id == skillId) is not { } record || EffigyBolt(skillId) is not { } gem
            || EffigySkill(skillId) is not { } bolt) return null;
        var supports = SupportsOf(g.Slot);
        var cast = CastOf(record, gem.Effect.Id, 0, null, (1, 0), now, repeat: false, null, origin: from);
        var combat = InstanceGemsPoe2.SupportedCombat(gem, g.Level, supports, SkillPlayerStats());
        cast = cast with { Skill = bolt with { Id = skillId }, Gem = gem, Effect = gem.Effect, Combat = combat, TypedDamage = null };
        cast = cast with { Seconds = ActionSeconds(gem.Effect, combat, null) * TotemTime(ModifiersOf(cast), attack: false) };
        if (OffenceDamage(cast, now) is { } typed) cast = cast with { TypedDamage = typed };
        if (SpellDefOf(cast) is not { } def) return null;
        var (more, area) = SpellSupports(cast);
        return new SpellCast(cast, def, more, area) { Way = WayOf(skillId) };
    }

    // The spell as a skill record of its own: the client draws the projectiles from the totem's record.
    private GrantedSkillPoe2? EffigySkill(uint skillId) => GemOf(skillId) is { } g && EffigyBolt(skillId) is { } gem
        ? InstanceGemsPoe2.Skill(gem, g.Level, g.Slot, null, SupportsOf(g.Slot), 0, SkillPlayerStats()) : null;

    private GrantedSkillPoe2 EffigyRecord(uint skillId, Poe2Monsters.Attack attack)
    {
        var plain = Poe2Monsters.MinionSkill(attack);
        if (EffigySkill(skillId)?.SkillStats is not { } own) return plain;
        var times = plain.SkillStats!.Where(s => s.Item1 == Poe2StartingSkills.MainHandTotalBaseAttackDurationMs || s.Item1 == InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat);
        // Its cast time is the whole one: the speed is in it.
        own = [.. own.Where(s => s.Item1 != InstanceGemsPoe2.CombinedCastSpeedStat && s.Item1 != InstanceGemsPoe2.CombinedCastSpeedFinalStat)];
        return plain with { SkillStats = [.. times.Concat(own).Append((Poe2SkillStatKeys.ByName["base_is_projectile"], 1)).DistinctBy(s => s.Item1).OrderBy(s => s.Item1)] };
    }

    // How many Debuffs of Chaos damage over time the i-th monster has: poisons are one Debuff each (KeywordPopups Poison stacks).
    private int ChaosDebuffs(int i, double now) =>
        _spellDots.Count(d => d.Monster == i && now < d.Until && d.PerSecond > 0 && d.Chaos);

    // How many projectiles an effigy fires at the i-th monster.
    private int EffigyAims(string variety, int i, double now) => variety == FlameEffigy ? HasBuff(MonsterId(i), "ignited", now) ? 1 : 0 : ChaosDebuffs(i, now);

    private void EffigyFires(Minion m, (int X, int Y) at, double now)
    {
        if (EffigyCast(m.SkillId, at, now) is not { } c) return;
        c = c with { More = c.More * MinionIncrease("totem_damage_+%", AllyDamageIncrease(m, now)) * AllyDamageMore(m, now) };
        var part = c.Def.First;
        double burst = AreaCells(part.Stat("active_skill_base_secondary_area_of_effect_radius")) * c.Area + AreaSlack, speed = SpellProjectileSpeed(c);
        for (int i = 0; i < _monsters.Count; i++)
        {
            var cell = MonsterCell(i, now);
            if (!MonsterTargetable(i, now) || Distance(at, cell) > m.TotemRange) continue;
            Provoke(i, m.Id);
            for (int n = EffigyAims(m.Monster.VarietyId, i, now); n > 0; n--)
                Schedule(now + Distance(at, cell) / speed, then => SpellHitArea(c, part, cell, burst, then, projectile: true));
        }
    }
}
