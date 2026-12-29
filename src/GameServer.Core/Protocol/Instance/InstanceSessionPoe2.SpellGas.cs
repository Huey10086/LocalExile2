using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The gas cloud of a corpse: Corpsewade's "Trigger Decompose every 1.2 metres travelled" (CorpsewadeCorpseCloudPlayer, "Consume a Corpse
/// to create a cloud of flammable gas that inflicts Necrotic Poison on enemies within it. Detonator Skills will explode the gas cloud").
/// It is a cloud as the grenades' (InstanceSessionPoe2.GasClouds.cs), but of a spell and of a corpse's life.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string DecomposeStat = "local_display_triggers_corpse_cloud_on_12_units_travelled", DecomposeEffect = "CorpsewadeCorpseCloudPlayer";

    private sealed class SpellGas(SpellCast cast, (int X, int Y) cell, double first, double poison, double since, double until)
    {
        public SpellCast Cast { get; } = cast;
        public (int X, int Y) Cell { get; } = cell;
        // The damage that its poison is of.
        public double Poison { get; } = poison;
        public double Until { get; private set; } = until;
        public double First => first;
        public (double PerSecond, double Most) Grows { get; init; }
        // The ground its client object is.
        public string Key { get; init; } = "";
        private double _since = since;

        public double Radius(double now) => first * (1 + Math.Min(Grows.Most, Grows.PerSecond * (now - _since)));
    }

    private readonly List<SpellGas> _spellGas = [];
    private int _spellGasSerial;
    private double _decomposeWalked;
    private (double X, double Y)? _decomposeAt;

    /// <summary>The gas clouds of corpses: their cell and their radius (cells) at <paramref name="now"/>.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Radius)> CorpseClouds(double now)
    {
        lock (_lock) return [.. _spellGas.Where(c => now < c.Until).Select(c => (c.Cell, c.Radius(now)))];
    }

    // trigger_on_X_units_travelled 12: at the corpse nearest to the player, as far as the skills that are cast look for one (CorpsePickCells;
    // inferred: no stat of the skill has a range). A stretch without a corpse near its end triggers nothing.
    private IEnumerable<byte[]> DecomposeTick(double now)
    {
        var sent = new List<byte[]>();
        int k = ItemSkillNumber(DecomposeEffect);
        if (_playerLife <= 0 || ItemSkill(k) is not { } own || AreaCells(TriggerChance(own, "trigger_on_X_units_travelled")) is not (> 0 and var every))
        {
            (_decomposeWalked, _decomposeAt) = (0, null);
            return sent;
        }
        var at = Walk.Position(now);
        if (_decomposeAt is { } last) _decomposeWalked += Math.Sqrt((at.X - last.X) * (at.X - last.X) + (at.Y - last.Y) * (at.Y - last.Y));
        _decomposeAt = (at.X, at.Y);
        for (; _decomposeWalked >= every; _decomposeWalked -= every)
        {
            if (PickCorpse(null, Walk.Cell(now), now) is not { } corpse || TriggerItemSpell(k, -1, corpse.Cell, now, sent) is not { } c) continue;
            // The cloud comes when the corpse bursts, explosion_delay_ms after it is used, as Detonate Dead's explosion does (inferred).
            double bursts = now + c.Def.First.Stat("explosion_delay_ms") / 1000.0;
            sent.AddRange(ConsumeCorpse(corpse, c.SkillId, now, bursts + BurstCorpseSeconds));
            Schedule(bursts, t => LaySpellGas(c, corpse, t));
        }
        return sent;
    }

    // "Inflicts Necrotic Poison on targets within the cloud as though dealing Chaos damage equal to {0}% of Corpse's maximum Life": what
    // stands in it is poisoned at once and at each tick. The corpse's share takes none of the player's increases to damage, as Detonate
    // Dead's takes none (ours: the client has no reader of the stat); those to poison count.
    private List<byte[]> LaySpellGas(SpellCast c, Corpse corpse, double now)
    {
        var part = c.Def.First;
        var modifiers = ModifiersOf(c.Cast);
        var cloud = new SpellGas(c, corpse.Cell, SpellRadius(part.Radius, c) - SpellSlack, corpse.Life * part.Stat("corpse_explosion_monster_life_permillage_chaos") / 1000.0,
            now, now + part.DurationMs / 1000.0)
        {
            Grows = GroundGrowth(modifiers, part.Stat("active_skill_ground_effect_radius_+%_final_per_second"), part.Stat("active_skill_ground_effect_radius_+%_final_per_second_max")),
            Key = $"spell-gas:{++_spellGasSerial}",
        };
        _spellGas.Add(cloud);
        AddResidue(modifiers, cloud.Cell, cloud.Radius, now, cloud.Until, _ => _spellGas.Contains(cloud));
        for (double after = PoisonCloudTickSeconds; now + after <= cloud.Until + 1e-6; after += PoisonCloudTickSeconds)
            Schedule(now + after, t => _spellGas.Contains(cloud) ? SpellGasPoisons(cloud, t) : []);
        Schedule(cloud.Until, _ => { _spellGas.Remove(cloud); return []; });
        RiddleWithVipers(c.SkillId, modifiers, cloud.Cell, t => _spellGas.Contains(cloud) && t < cloud.Until ? cloud.Radius(t) + SpellSlack : null, now);
        // Variation 1 of the kind is the cloud of a corpse (necromancer_detonatedead/toxic_cloud.ao).
        List<byte[]> sent = [.. AddGround(new GroundSpecPoe2(GasGround, part.Stat("ground_caustic_art_variation"), (cloud.Cell.X, cloud.Cell.Y), cloud.First,
            cloud.Until - now, Hostile: false, Dot: [], Key: cloud.Key) { Grows = cloud.Grows }, now)];
        sent.AddRange(SpellGasPoisons(cloud, now));
        return sent;
    }

    private List<byte[]> SpellGasPoisons(SpellGas cloud, double now)
    {
        var sent = new List<byte[]>();
        var part = cloud.Cast.Def.First;
        PoisonObjectsBySpell(cloud.Cast, part, PoisonablesFor(cloud.Cast.Def.EffectId, cell => Distance(cell, cloud.Cell) <= cloud.Radius(now) + SpellSlack), now, cloud.Poison);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || !InArea(i, cloud.Cell, cloud.Radius(now) + SpellSlack, now)) continue;
            Provoke(i);
            NoteHitSkill(i, cloud.Cast.SkillId);
            sent.AddRange(AddPoison(cloud.Cast.SkillId, s => SpellStat(part, s), f => SpellFlag(part, f), ModifiersOf(cloud.Cast.Cast), i, cloud.Poison, null, now, gas: true));
        }
        return sent;
    }

    // The area of a Detonator skill touches a corpse's cloud: a hit of its explosion set, all over the cloud as large as it is then.
    private IEnumerable<byte[]> DetonateSpellGas((int X, int Y) centre, double radius, double now)
    {
        var lit = _spellGas.Where(c => now < c.Until && Distance(c.Cell, centre) <= radius + c.Radius(now)).ToList();
        _spellGas.RemoveAll(lit.Contains);
        foreach (var ground in _grounds.Where(g => lit.Any(c => c.Key == g.Spec.Key)).ToList())
            foreach (var msg in EndGround(ground, now, fade: false)) yield return msg;
        foreach (var cloud in lit)
            if (cloud.Cast.Def.Explosion is { } blast)
                foreach (var msg in WithHitConditions(DetonationOnly, 0, () => SpellHitArea(cloud.Cast, blast, cloud.Cell, cloud.Radius(now) + SpellSlack, now))) yield return msg;
    }
}
