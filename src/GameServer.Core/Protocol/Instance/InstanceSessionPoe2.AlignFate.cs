using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Align Fate (Oracle; ActiveSkills align_fate, build 27491293): "visages of yourself from alternate timelines will occasionally appear and
/// cast one of your Spells ... Until the next visage appears, your next cast of the same Spell aligns your fate, Empowering that Spell".
/// One every base_cooldown_modifiable_repeat_interval_ms (12 s at level 1, 9.15 s at 20), shorter with cooldown recovery and 25 % more
/// often for each valid spell; the aligned spell deals 30 % more damage (spell_damage_+%_final_from_spellflux). Valid: damaging spells
/// without a cooldown that are neither channelled nor a buff.
/// Inferred: the spell is chosen at random; the visage costs nothing, stands with the player and casts at the nearest enemy he sees, and
/// waits for one; its spell leaves at ContactPoint of the cast time. Not here: weapon sets, the visage and its buffs (spell_flux_*) in the client.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string AlignFateEffect = "AlignFatePlayer";

    private double _nextVisage;
    private uint _fatedSpell;

    /// <summary>The skill whose next cast aligns the player's fate; 0 without one.</summary>
    public uint FatedSpell { get { lock (_lock) return _fatedSpell; } }

    private List<(uint Id, GrantedSkillPoe2 Record, Poe2Gems.Gem Gem)> VisageSpells()
    {
        var spells = new List<(uint, GrantedSkillPoe2, Poe2Gems.Gem)>();
        foreach (var record in _player.Skills ?? [])
            if (GemOf(record.Id) is { Gem: var gem } && gem.Effect is var e && e.Is("Spell") && !e.Is("Channel") && !e.Is("Buff") && !e.Is("Meta") && !e.Is("Persistent")
                && !e.Is("Triggered") && !e.Is("HasUsageCondition") && !e.Is("Cooldown") && GemCombat(record.Id) is { CooldownMs: 0 } combat
                && Poe2Spells.Resolve(e, combat) is { Kind: not SpellKind.None, Main: { } main } && (main.Hit.Count > 0 || main.Dot.Count > 0)) spells.Add((record.Id, record, gem));
        return spells;
    }

    private IEnumerable<byte[]> AlignFateTick(double now)
    {
        if (_playerLife <= 0 || StatsWhileOn(AlignFateEffect) is not { } stats) { (_nextVisage, _fatedSpell) = (0, 0); return []; }
        if (_nextVisage > 0 && now < _nextVisage) return [];
        var spells = VisageSpells();
        if (spells.Count == 0) { _nextVisage = 0; return []; }
        double every = RepeatSeconds(stats) / (1 + stats.GetValueOrDefault("spellflux_frequency_+%_final_per_socketed_valid_spell") * spells.Count / 100.0);
        if (_nextVisage == 0) { _nextVisage = now + every; return []; }
        var from = Walk.Cell(now);
        var open = ShotOpen();
        int target = Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && Distance(from, MonsterCell(i, now)) <= MirageAggroCells
            && (open is null || GridPath.Clear(open, from, MonsterCell(i, now)))).DefaultIfEmpty(-1).MinBy(i => i < 0 ? 0 : Distance(from, MonsterCell(i, now)));
        if (target < 0) return [];
        var (id, record, gem) = spells[_random.Next(0, spells.Count)];
        var aimed = MonsterCell(target, now);
        ushort sequence = NextActionSequence(PlayerId);
        var cast = CastOf(record, gem.Effect.Id, 0, MonsterId(target), (aimed.X - from.X, aimed.Y - from.Y), now, repeat: false, null) with { Sequence = sequence };
        if (SpellDefOf(cast) is not { Main: { } main } def) return [];
        (_nextVisage, _fatedSpell) = (now + every, id);
        def = SupportMechanicsPoe2.WithDuration(def, cast.DurationMore);
        var (more, area) = SpellSupports(cast);
        var spell = new SpellCast(cast, def, more, area);
        Schedule(now + Math.Max(0.05, cast.Seconds) * ContactPoint, t =>
        {
            var to = MonsterAlive(target) ? MonsterCell(target, t) : aimed;
            return SpellLands(spell with { Cast = cast with { From = from, Aim = (to.X - from.X, to.Y - from.Y), Monster = MonsterAlive(target) ? target : null } }, main, from, to, t);
        });
        return [InstanceSkillsPoe2.TriggeredAction(PlayerId, id, sequence, aimed.X, aimed.Y, TriggeredPartFlags)];
    }

    // The player's own cast of the fated spell leaves: it is the aligned one, once.
    private SpellCast WithAlignedFate(SpellCast c)
    {
        if (_fatedSpell == 0 || c.SkillId != _fatedSpell || c.Cast.Triggered || StatsWhileOn(AlignFateEffect) is not { } stats) return c;
        _fatedSpell = 0;
        return c with { Cast = c.Cast with { FateMore = stats.GetValueOrDefault("spellflux_spell_damage_+%_final_if_matching_flux_cast") } };
    }
}
