using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The four lineage supports of curses (build 27491293, the stats' texts):
/// <list type="bullet">
/// <item>Atziri's Allure: "Curse reflects back to self" (the action's own flag, 0x141d1e9c0: once a use, not once an enemy) and "Curse ignores
/// Curse limit" (0x1427c3660);</item>
/// <item>Kalisa's Crescendo: "Enemies affected by Curses from Supported Skills are Pacified for the final {0}% of Supported Curse's
/// duration", then "cannot be Pacified again for {0} second". KeywordPopups Pacification: "Pacified Enemies cannot deal damage";</item>
/// <item>Hayoxi's Fulmination: "Trigger Annihilation when Cursed Ground from Supported Skills have persisted for {0} second": its hits are
/// annihilation_blast_duration_ms / annihilation_hit_intervals apart (0x141e504f0), its physical damage "Converted to other Damage Types
/// matching the Supported Curse Gem's Tags";</item>
/// <item>Doedre's Undoing: "Each Cursed Ground area from Supported Skills spawns a Witchtoad every {0} second, up to a Limit of {1}"
/// (0x142760df0), and each "leaps at enemies" with Dark Consequences.</item>
/// </list>
/// Inferred: a curse that ignores the limit neither takes a place nor loses one; a curse that ends early ends the Pacification with it, and
/// the 8 seconds begin there; with several types an Annihilation's damage goes to them in equal parts, its first hit is at once, and one
/// that is on cooldown comes when it is ready; the limit of toads is of those that live, they appear anywhere on their ground, the first
/// after one interval, burst where the enemy stood as they leapt, and go with the ground.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private int CurseSupport(Debuff curse, string stat) => curse.Kind == Poe2SkillKinds.Kind.Curse && SocketedSkill(curse.EffectId) is uint skill ? GemModifiers(skill).Stat(stat) : 0;

    // ---- Atziri's Allure ----

    private bool IgnoresCurseLimit(Debuff curse) => CurseSupport(curse, "curse_ignores_curse_limit") != 0;

    private IEnumerable<byte[]> ReflectCurse(Debuff curse, double now)
    {
        if (CurseSupport(curse, "curses_reflected_to_self") == 0 || curse.Buff is not { } buff || Buffs.Find(buff) is not { } row) return [];
        return CursePlayer(buff, curse.Seconds, [.. row.Stats.Zip(curse.Shown(1))], now, PlayerId, IgnoresCurseLimit(curse));
    }

    // ---- Kalisa's Crescendo ----

    private const string PacifyBuff = "pacify", UnpacifiableBuff = "unaffected_by_pacifying_curses";

    private readonly Dictionary<int, string> _pacified = [];        // the monster, and the curse that does it (its effect)

    /// <summary>Whether the i-th monster is Pacified.</summary>
    public bool MonsterPacified(int i) { lock (_lock) return _pacified.ContainsKey(i); }

    private IEnumerable<byte[]> PacifyTick(double now)
    {
        if (_debuffs.Count == 0 && _pacified.Count == 0) return [];
        var sent = new List<byte[]>();
        bool Final(Debuff d) => now < d.Until && CurseSupport(d, "curse_pacify_for_final_%_of_duration") is > 0 and var percent && d.Until - now <= d.Seconds * percent / 100;
        foreach (var (i, effect) in _pacified.ToList())
        {
            if (!MonsterAlive(i)) { _pacified.Remove(i); continue; }
            if (_debuffs.GetValueOrDefault(i)?.Any(d => d.EffectId == effect && Final(d)) == true) continue;
            _pacified.Remove(i);
            sent.AddRange(HideBuff(MonsterId(i), PacifyBuff, now));
            int free = SocketedSkill(effect) is uint skill ? GemModifiers(skill).Stat("apply_unaffected_by_pacifying_curses_for_x_ms_on_curse_expiry") : 0;
            if (free > 0) sent.AddRange(ApplyBuff(MonsterId(i), UnpacifiableBuff, free / 1000.0, now));
        }
        foreach (var (i, list) in _debuffs)
        {
            if (_pacified.ContainsKey(i) || !MonsterAlive(i) || list.FirstOrDefault(Final) is not { } curse || HasBuff(MonsterId(i), UnpacifiableBuff, now)) continue;
            _pacified[i] = curse.EffectId;
            sent.AddRange(ShowBuff(MonsterId(i), PacifyBuff, curse.Until - now, now));
        }
        return sent;
    }

    // ---- What the ground of a curse does while it lies ----

    private IEnumerable<byte[]> CursedGroundTick(double now)
    {
        if (_curseZones.Count == 0 && _toads.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var zone in _curseZones.ToList())
        {
            if (SocketedSkill(zone.Curse.Debuff.EffectId) is not uint skill || GemModifiers(skill) is not { } m) continue;
            if (!zone.Erupted && m.Stat("trigger_from_hayhoxis_binding_after_x_ms") is > 0 and var ms && now >= zone.Laid + ms / 1000.0 - 1e-6)
                sent.AddRange(Annihilation(skill, zone, now));
            if (m.Stat("spawn_doedre_toads_on_cursed_ground") != 0) sent.AddRange(SpawnToads(skill, m, zone, now));
        }
        foreach (var (toad, zone) in _toads.ToList())
        {
            if (_minions.Contains(toad) && (toad.Leaps || _curseZones.Contains(zone))) continue;
            _toads.Remove(toad);
            if (_minions.IndexOf(toad) is >= 0 and var k) sent.AddRange(Unsummon(k, now));
        }
        return sent;
    }

    // ---- Hayoxi's Fulmination ----

    internal static readonly (string Word, Poe2DamageType Type)[] AnnihilationTypes =
        [("Fire", Poe2DamageType.Fire), ("Cold", Poe2DamageType.Cold), ("Lightning", Poe2DamageType.Lightning), ("Chaos", Poe2DamageType.Chaos)];

    private IEnumerable<byte[]> Annihilation(uint skillId, CurseZone zone, double now)
    {
        var at = zone.Curse.Centre;
        if (GemOf(skillId) is not { } curse || _gemTable.Triggered("SupportTriggeredAnnihilationPlayer") is not { } gem
            || TriggeredSpell(skillId, gem, at, now) is not { } spell || !TakeBlast(skillId, gem.Effect.Id, spell.Cast.Combat, now)) return [];
        zone.Erupted = true;
        var part = spell.Def.First;
        int hits = Math.Max(1, part.Stat("annihilation_hit_intervals"));
        double each = part.Stat("annihilation_blast_duration_ms") / 1000.0 / hits, radius = SpellRadius(part.Radius, spell);
        var types = AnnihilationTypes.Where(t => curse.Gem.Effect.Is(t.Word)).Select(t => t.Type).ToList();
        if (types.Count > 0)
            part = part with { Hit = [.. part.Hit.SelectMany(h => h.Type != Poe2DamageType.Physical ? [h]
                    : types.Select((t, n) => new SpellDamage(t, Share(h.Minimum, n), Share(h.Maximum, n)))).GroupBy(h => h.Type)
                .Select(g => new SpellDamage(g.Key, g.Sum(h => h.Minimum), g.Sum(h => h.Maximum)))] };
        int Share(int amount, int n) => amount * (n + 1) / types.Count - amount * n / types.Count;     // whole parts that add up to it
        for (int k = 0; k < hits; k++)
            Schedule(now + k * each, t =>
            {
                var sent = new List<byte[]>();
                for (int i = 0; i < _monsters.Count; i++)
                    if (MonsterAlive(i) && InArea(i, at, radius, t)) sent.AddRange(SpellHit(spell, part, i, at, t));
                return sent;
            });
        return ShowTriggered(skillId, gem, at);
    }

    // ---- Doedre's Undoing ----

    /// <summary>The Witchtoad's MonsterVarieties id, and when in its leap (explode_01 of its .ao) it bursts, and when in emerge_01 it is up.</summary>
    public const string WitchtoadVariety = "Metadata/Monsters/UniqueItemMonsters/DoedresUndoingToad/DoedreExplodingToad";
    public const double WitchtoadBurst = 0.2646385133266449, WitchtoadEmerges = 0.8330000042915344;

    private readonly Dictionary<Minion, CurseZone> _toads = [];

    /// <summary>The Witchtoads that live.</summary>
    public int Witchtoads() { lock (_lock) return _toads.Count(t => _minions.Contains(t.Key)); }

    private IEnumerable<byte[]> SpawnToads(uint skillId, SkillModifiers m, CurseZone zone, double now)
    {
        double each = m.Stat("doedre_cursed_ground_toad_spawn_interval_ms") / 1000.0;
        int most = m.Stat("max_toads_per_doedre_cursed_ground") + m.Stat("virtual_total_limit_+");
        if (each <= 0 || most <= 0 || ToadType() is not { } type) return [];
        var sent = new List<byte[]>();
        for (; now >= zone.Laid + (zone.Spawned + 1) * each - 1e-6; zone.Spawned++)
        {
            if (_toads.Count(t => t.Value == zone && _minions.Contains(t.Key)) >= most) continue;
            double angle = TriggerRandom.NextDouble() * Math.Tau, far = Math.Sqrt(TriggerRandom.NextDouble()) * Math.Max(0, zone.Curse.Radius - AreaSlack);
            var (x, y) = zone.Curse.Centre;
            (int X, int Y) cell = (x + (int)Math.Round(far * Math.Cos(angle)), y + (int)Math.Round(far * Math.Sin(angle)));
            if (_walkable?.Invoke(cell.X, cell.Y) == false) cell = zone.Curse.Centre;
            sent.AddRange(SpawnMinion(type, cell, zone.Curse.Debuff.Until - now, skillId, 0, now, toad =>
            {
                (toad.Untargetable, toad.Toad, toad.FreeAt) = (true, true, now + WitchtoadEmerges);
                _toads[toad] = zone;
            }));
        }
        return sent;
    }

    private Poe2Monster? ToadType()
    {
        int at = Math.Clamp((int)_level, 1, 100);
        if (!_skillTypes.TryGetValue((WitchtoadVariety, at), out var type) && MinionOf?.Invoke(WitchtoadVariety, (byte)at) is { } made) _skillTypes[(WitchtoadVariety, at)] = type = made;
        return type;
    }

    // It leaps at an enemy in its reach and bursts there.
    private IEnumerable<byte[]> WitchtoadLeaps(Minion m, (int X, int Y) at, int target, double now)
    {
        if (m.Leaps || _gemTable.Triggered("ChaosFrogExplosionPlayer") is not { } gem) return [];
        (m.Leaps, m.FreeAt) = (true, double.PositiveInfinity);
        m.Expires = Math.Max(m.Expires, now + WitchtoadBurst + 1);      // a leap begun as the ground ends is finished
        var cell = MonsterCell(target, now);
        Schedule(now + WitchtoadBurst, t =>
        {
            if (!_minions.Contains(m)) return [];
            m.Walk.Place(cell, t);
            List<byte[]> sent = [.. ShowTriggered(m.SkillId, gem, cell)];
            if (Ready(m.SkillId, gem, cell, t) is { } blast) sent.AddRange(TriggeredArea(blast, cell, t));
            _toads.Remove(m);
            if (_minions.IndexOf(m) is >= 0 and var k) sent.AddRange(Unsummon(k, t));
            return sent;
        });
        return [InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, cell.X, cell.Y, ActorSkillsPoe2.FirstSkillId, MonsterActionFlags, MonsterId(target), NextActionSequence(m.Id))];
    }
}
