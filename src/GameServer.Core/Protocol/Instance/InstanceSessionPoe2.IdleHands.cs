using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Idle Hands (Sectioned Bracers): "periodically creating Puppets of yourself to cast one of your Spells from your first valid Weapon Set.
/// For each different Spell your Puppets cast, you gain increased Skill Speed. Puppets can only cast damaging, non-Channelling, non-Buff
/// Spells you could cast that have no cooldown." A Puppet every base_cooldown_modifiable_repeat_interval_ms, more often by
/// spellflux_frequency_+%_final_per_socketed_valid_spell for each such spell; 3 % skill speed for each different one of the last 20 s.
/// Inferred: the spell is drawn at random; the Puppet stands where you do, takes your cast time and pays nothing; it comes only with an enemy
/// in a minion's reach (the client has a buff idle_hands_ready beside idle_hands_delay). Not done: the spells of the set that is not in
/// use, spells that summon, and the spell a weapon grants.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string IdleHandsEffect = "IdleHandsPlayer", IdleHandsBuff = "idle_hands";

    // How much of the time to the next Puppet has passed, 1: it is ready.
    private double _idleHandsReady;
    // The spells the Puppets cast, by gem, with the time each counts until.
    private readonly Dictionary<uint, double> _idleSpells = [];
    private int _idleShown;

    /// <summary>The spells cast by Puppets that count now, and the Puppets created.</summary>
    internal int IdleHandsSpells(double now) { lock (_lock) return _idleSpells.Values.Count(until => now < until); }
    internal int PuppetsCreated { get; private set; }

    private List<GrantedSkillPoe2> PuppetSpells() => [.. (_player.Skills ?? []).Where(s => GemOf(s.Id)?.Gem is { } gem && gem.Effect is var e
        && e.Is("Spell") && (e.Is("Hit") || e.Is("DamageOverTime")) && !e.Is("Channel") && !e.Is("Buff") && !e.Is("CreatesMinion") && !e.Is("Triggered")
        && (gem.Weapons is not { Count: > 0 } weapons || weapons.Contains(MainHandBase?.Wieldable ?? 0)) && GemCombat(s.Id) is not { CooldownMs: > 0 })];

    private IEnumerable<byte[]> IdleHandsTick(double passed, double now)
    {
        var sent = new List<byte[]>();
        if (_playerLife <= 0 || StatsWhileOn(IdleHandsEffect) is not { } stats)
        {
            _idleHandsReady = 0;
            _idleSpells.Clear();
            sent.AddRange(ShowIdleHands(0, now));
            return sent;
        }
        var spells = PuppetSpells();
        if (spells.Count > 0)
        {
            double often = 1 + spells.Count * stats.GetValueOrDefault("spellflux_frequency_+%_final_per_socketed_valid_spell") / 100.0;
            _idleHandsReady = Math.Min(1, _idleHandsReady + passed * often / RepeatSeconds(stats));
            if (_idleHandsReady >= 1 - 1e-9 && PuppetTarget(now) is { } target)
            {
                _idleHandsReady = 0;
                var spell = spells[_random.Next(spells.Count)];
                sent.AddRange(CreatePuppet(spell, target, now));
                _idleSpells[GemOf(spell.Id)!.Value.Gem.Hash] = now + stats.GetValueOrDefault("gain_idle_hands_per_number_of_different_spells_used_in_last_x_seconds_by_clone");
            }
        }
        foreach (uint gone in _idleSpells.Where(s => now >= s.Value).Select(s => s.Key).ToList()) _idleSpells.Remove(gone);
        sent.AddRange(ShowIdleHands(stats.GetValueOrDefault("skill_speed_+%_from_idle_hands_per_number_of_different_spells_used_in_last_x_seconds_by_clone"), now));
        return sent;
    }

    // The stacks' skill speed and the buff that shows them, sent when their number changes.
    private IEnumerable<byte[]> ShowIdleHands(int each, double now)
    {
        int count = _idleSpells.Count;
        if (count == _idleShown) return [];
        _idleShown = count;
        return count == 0 ? [.. RemoveBuff(PlayerId, IdleHandsBuff), .. GiveSpiritStats(IdleHandsBuff, now)]
            : [.. ApplyBuff(PlayerId, IdleHandsBuff, double.PositiveInfinity, now, stacks: count, values: [each * count]),
                .. GiveSpiritStats(IdleHandsBuff, now, ("skill_speed_+%", Poe2Build.Stat(19624), each * count))];
    }

    private int? PuppetTarget(double now)
    {
        var from = Walk.Cell(now);
        int best = -1;
        double nearest = MinionAggro;
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterTargetable(i, now) && MonsterCell(i, now) is var cell && Distance(from, cell) is var d && d <= nearest
                && (ShotOpen() is not { } open || GridPath.Clear(open, from, cell))) (best, nearest) = (i, d);
        return best < 0 ? null : best;
    }

    private IEnumerable<byte[]> CreatePuppet(GrantedSkillPoe2 spell, int target, double now)
    {
        var cell = Walk.Cell(now);
        var cast = CastOf(spell, GemOf(spell.Id)!.Value.Gem.Effect.Id, 0x400, MonsterId(target), (0, 0), now, repeat: false, null, cell);
        if (SpellDefOf(cast) is not { } def) return [];
        PuppetsCreated++;
        uint id = _nextItemId++;
        ushort sequence = NextActionSequence(id);   // its own actions, its own rolls
        cast = cast with { Sequence = sequence };
        def = SupportMechanicsPoe2.WithDuration(def, cast.DurationMore);
        var (more, area) = SpellSupports(cast);
        var c = new SpellCast(cast, def, more, area);
        TakeStartCell(cast.Monster, now, now, cast.AimCell, c.AtStart);
        double seconds = Math.Max(0.1, cast.Seconds);
        Schedule(now + PlayerContact(cast.Key, spell.Id, seconds, SpellRelease), t => _playerLife <= 0 ? [] : SpellReleaseAt(c, t, cell));
        _removals.Add((now + seconds, id));
        var actor = _player with
        {
            Name = "Puppet", GridX = cell.X, GridY = cell.Y, Skills = [spell], QuestFlags = null, LeagueQuestFlags = null, Life = Math.Max(1u, _player.Life),
        };
        var at = MonsterCell(target, now);
        return [InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(_objectType), actor.Blob()), WeaponRecordsOf(id),
            InstanceSkillsPoe2.ActionStarted(id, cell.X, cell.Y, at.X, at.Y, spell.Id, 0x400, MonsterId(target), sequence)];
    }
}
