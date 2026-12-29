using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Briarpatch (ActiveSkills briarpatch, build 27491293): "While active, a portion of the Physical Attack damage you deal is stored.
/// Casting a Spell uses the stored damage to create a patch of Thorny Ground that deals Spell damage to moving enemies."
/// briarpatch_stores_permyriad_of_physical_damage_dealt of it, up to briarpatch_maximum_stored_physical_damage; one patch each
/// briarpatch_ground_creation_delay_ms, base_briarpatch_ground_limit at once. Thorny Ground (KeywordPopups): "deals Spell damage to
/// enemies upon being created, then continues to damage enemies that move over the Ground, no more than twice per second". Each hit's
/// base is the stored damage; the calculators add the spell's and the thorns' increases (thorns_damage_modifiers_apply_to_spell_damage).
/// "Overgrown Thorny Ground deals damage 50% more frequently and expires 50% slower" (the skill's stat descriptions; the numbers are in no stat).
/// Inferred: the patch lies where the spell goes; what is left of an overgrown one's time runs at half the rate. Not here: the stored amount
/// on a buff.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string Briarpatch = "BriarpatchPlayer", Thorns = "Briarpatch";
    private const double ThornsEvery = 0.5;

    private double _briarStored, _briarReady;

    /// <summary>The physical damage Briarpatch has stored.</summary>
    public double BriarpatchStored { get { lock (_lock) return _briarStored; } }

    // An attack hit of the player's dealt this much physical damage.
    private void StoreBriar(double physical)
    {
        if (physical <= 0 || _hitBy is not null || StatsWhileOn(Briarpatch) is not { } stats) return;
        _briarStored = Math.Min(stats.GetValueOrDefault("briarpatch_maximum_stored_physical_damage"),
            _briarStored + physical * stats.GetValueOrDefault("briarpatch_stores_permyriad_of_physical_damage_dealt") / 10_000.0);
    }

    // A spell was cast at the cell.
    private IEnumerable<byte[]> GrowBriar((int X, int Y) cell, double now)
    {
        if (StatsWhileOn(Briarpatch) is not { } stats) { _briarStored = 0; return []; }
        int stored = (int)Math.Round(_briarStored, MidpointRounding.AwayFromZero);
        if (stored < 1 || now < _briarReady || SocketedSkill(Briarpatch) is not uint skill || GemOf(skill) is not { } gem
            || _player.Skills?.FirstOrDefault(s => s.Id == skill) is not { } record) return [];
        var cast = CastOf(record, gem.Gem.Effect.Id, 0, null, (0, 0), now, repeat: false, null);
        if (cast.Effect is not { } effect || Poe2Spells.Resolve(effect, cast.Combat) is not { } def) return [];
        var (more, area) = SpellSupports(cast);
        var part = def.First with { Hit = [new SpellDamage(Poe2DamageType.Physical, stored, stored)] };
        var spell = new SpellCast(cast, def with { Parts = [part] }, more, area);
        _briarStored = 0;
        _briarReady = now + stats.GetValueOrDefault("briarpatch_ground_creation_delay_ms") / 1000.0;
        var met = new Dictionary<int, (int Steps, double Due)>();
        Ground? patch = null;
        var ground = new GroundSpecPoe2(Thorns, 0, cell, SpellRadius(part.Radius, spell), part.DurationMs / 1000.0 * GroundDuration(GemModifiers(skill)), Hostile: false, Dot: [],
            Key: $"briar:{skill}", Limit: Math.Max(1, stats.GetValueOrDefault("base_briarpatch_ground_limit")))
        {
            Grows = GroundGrowth(GemModifiers(skill), 0, 0),
            Stand = (i, t) =>
            {
                int steps = _monsterStates[i].Walk.Steps(t);   // not its cell: it may have gone and come back between two ticks
                bool again = met.TryGetValue(i, out var last);
                if (again && (last.Steps == steps || t < last.Due - 1e-6)) return [];
                // The grounds are asked in steps: from when it was due, so that the steps do not make it rarer.
                met[i] = (steps, (again && t - last.Due < GroundTickSeconds ? last.Due : t) + (patch?.Overgrown == true ? ThornsEvery / 1.5 : ThornsEvery));
                return SpellHit(spell, part, i, cell, t);
            },
        };
        var sent = AddGround(ground, now).ToList();
        patch = _grounds.Find(g => ReferenceEquals(g.Spec, ground));
        if (patch is not null) patch.Plant = skill;
        if (patch is not null && Overgrows(cell, now))
        {
            patch.Overgrown = true;
            sent.AddRange(LengthenGround(patch, patch.Ends - now, now));
            sent.AddRange(PlantOvergrew(skill, cell, now));
        }
        return sent;
    }
}
