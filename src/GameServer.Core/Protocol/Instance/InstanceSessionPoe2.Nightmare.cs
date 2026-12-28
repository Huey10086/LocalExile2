using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Nightmare (NightmarePlayer, client build 27491293): with full Glory "create a new Shade, then transform all of your Shades into
/// invulnerable creatures of nightmare. These demonic shades act on their own … can move and Attack freely until the energy animating them
/// expires". Its Glory is gain_X_glory_when_a_shade_is_created (InstanceSessionPoe2.GemGlory.cs).
/// A demonic Shade is the variety NightmareDemonShadePlayerSummoned (MinionType 119, invulnerable, reach 14, speed 40) and attacks with
/// NightmareStrikePlayer. That effect is UsedByProxy, as a Ballista's bolt is, and the variety has no attack time or damage spread of its
/// own: it strikes with the player's weapon, not the skill the player uses. skill_used_by_demon_shade also lets the player's
/// damage_with_shades_+% in (0x14282f240). Its duration takes shade_duration_+% too (0x142731fc0, 0x14276ac16).
/// Ours: a Shade that is transformed did not end, so nothing answers its end; Darkness spent while they stand infuses them (no text of the
/// client says when); the strike hits its target alone (it names an area, but no size) at the share of its time every melee attack has.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The demonic Shade's MonsterVarieties id.</summary>
    public const string DemonShadeVariety = "Metadata/Monsters/DemonShade/NightmareDemonShadePlayerSummoned";

    internal const string NightmareEffect = "NightmarePlayer", NightmareStrike = "NightmareStrikePlayer", DemonInfused = "demon_shade_infused_by_darkness";

    // What infuses a demonic Shade: percent more to its increases, until then.
    private readonly Dictionary<uint, (int Percent, double Until)> _demonInfusions = [];

    // A skill with a minion type whose use is the player's own attack, not a summoning: its record keeps the minion mark.
    private bool AttacksItself(uint skillId) => GemOf(skillId)?.Gem.Effect.Id == NightmareEffect;

    // The type at the gem level's minion level: registered on entering, as the other skills' minions.
    private IEnumerable<Poe2Monster> DemonShadeTypes()
    {
        foreach (byte slot in _gems.Keys.Order().ToList())
            if (_gems[slot].Gem.Effect.Id == NightmareEffect && GemCombat(InstanceGemsPoe2.GemSkillId(slot)) is { } combat
                && SkillMinionType(DemonShadeVariety, combat) is { } type) yield return type;
    }

    // The contact of the use.
    private void InvokeNightmare(AttackUse use, (int X, int Y) from, double contact) => Schedule(contact, t =>
    {
        var sent = CreateShade(use.SkillId, from, t).ToList();
        if (use.Combat is not { } combat || SkillMinionType(DemonShadeVariety, combat) is not { } type) return sent;
        double seconds = ShadesPoe2.Seconds(use.Value(0, "base_skill_effect_duration"), 0,
            use.Modifiers.DurationIncrease + PassiveStatBag().GetValueOrDefault("shade_duration_+%"), use.Modifiers.DurationMore);
        foreach (var shade in StandingShades().ToList())
        {
            var cell = MinionCell(shade, t);
            _minions.Remove(shade);
            sent.Add(RemoveWorldObject(shade.Id));
            sent.AddRange(SpawnMinion(type, cell, seconds, use.SkillId, 0, t, m => (m.Untargetable, m.Demon) = (true, true)));
        }
        sent.AddRange(ShowShades(t));
        return sent;
    });

    // Its attack: the client's action, and the hit at the contact if the target is still in reach.
    private IEnumerable<byte[]> DemonStrikes(Minion m, (int X, int Y) at, int target, double now)
    {
        if (_gemTable?.Triggered(NightmareStrike) is not { } gem || TriggeredUse(m.SkillId, gem, now, infused: DemonInfusion(m.Id, now)) is not { } use) yield break;
        ushort sequence = NextActionSequence(m.Id);
        use = use with { Sequence = sequence, Actor = m.Id };
        double seconds = PlayerAttackClock(m.SkillId, use.Weapon, use.Combat, sequence).Seconds;
        m.FreeAt = now + seconds;
        var cell = MonsterCell(target, now);
        Schedule(now + seconds * ContactPoint, t =>
        {
            if (!_minions.Contains(m) || !MonsterAlive(target) || Distance(MinionCell(m, t), MonsterCell(target, t)) > SwingReach(m, m.Monster.Attack!) + MinionHitLeeway) return [];
            var (min, max) = use.Damage(0);
            return HitMonster(target, min, max, 0, MinionCell(m, t), melee: true, t, use, 0, by: m.Id);
        });
        yield return InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, cell.X, cell.Y, ActorSkillsPoe2.FirstSkillId, MonsterActionFlags, MonsterId(target), sequence);
    }

    /// <summary>How much infuses a demonic Shade now, percent.</summary>
    internal int DemonInfusion(uint id, double now) => _demonInfusions.TryGetValue(id, out var on) && now < on.Until ? on.Percent : 0;

    // The player spent Darkness.
    private IEnumerable<byte[]> InfuseDemons(int spent, double now)
    {
        foreach (var m in _minions.Where(m => m.Demon).ToList())
        {
            if (GemOf(m.SkillId) is not { } g || g.Gem.At(g.Level)?.Combat is not { } combat) continue;
            int percent = spent * g.Gem.Effect.Stat(combat, 0, "demon_shade_buff_damage_+%_per_darkness_consumed");
            double seconds = g.Gem.Effect.Stat(combat, 0, "demon_shade_infusion_duration_ms") / 1000.0;
            if (percent <= 0 || seconds <= 0) continue;
            _demonInfusions[m.Id] = (percent, now + seconds);
            foreach (var msg in ApplyBuff(m.Id, DemonInfused, seconds, now, m.SkillId, values: [percent])) yield return msg;
        }
    }
}
