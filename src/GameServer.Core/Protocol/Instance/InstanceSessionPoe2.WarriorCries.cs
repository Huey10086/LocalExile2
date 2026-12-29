using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Warrior's warcries beside what every warcry does (Agents/docs/poe2-gem-mechanics.md, "The Warrior's warcries"):
/// <list type="bullet">
/// <item>Infernal Cry: "Enemies in the warcry's area are destabilised and will Combust on death". The buff infernal_cry (BuffDefinitions:
/// "You will explode if you die with this debuff") is on them, not on the player.</item>
/// <item>Fortifying Cry: "grants Guard and Triggers Shield Wave when subsequent Shield Attacks deal damage".</item>
/// <item>Seismic Cry: "Knocking Back nearby enemies and Heavy Stunning enemies that are Primed for Stun. If an enemy is Heavy Stunned or a
/// currently Heavy Stunned enemy is Hit, this Skill Empowers subsequent Slams to perform an additional Aftershock".</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string DestabilisedBuff = "infernal_cry", CryCombustEffect = "InfernalCryCorpseExplosionPlayer", ShieldWaveEffect = "FortifyingCryShockwavePlayer";

    // What the last warcry's empowerment gives: extra fire in percent, the skill type it is for alone, further aftershocks and how
    // much more every aftershock deals, and whether a shield attack sets off a wave.
    private int _empowerAftershocks, _empowerAftershockMore;
    private string? _empowersOnly;
    private bool _empowerWaves, _waveLeft;

    private readonly Dictionary<int, (double Until, uint Skill)> _destabilised = [];

    /// <summary>Whether the i-th monster will combust when it dies.</summary>
    public bool MonsterDestabilised(int i, double now) { lock (_lock) return _destabilised.TryGetValue(i, out var d) && now < d.Until; }

    private IEnumerable<byte[]> Destabilise(IReadOnlyList<int> monsters, uint skillId, double seconds, double now)
    {
        foreach (int i in monsters)
        {
            _destabilised[i] = (now + seconds, skillId);
            foreach (var m in ShowBuff(MonsterId(i), DestabilisedBuff, seconds, now)) yield return m;
        }
    }

    // A destabilised monster died: Combust at its corpse infernal_cry_explosion_delay_ms later, with the corpse's own Power
    // (infernal_cry_explosion_corpse_power, which the client's calculators count).
    private void CombustOnDeath(int i, double now)
    {
        SquireCombusts(i, now);
        if (!_destabilised.Remove(i, out var d) || now >= d.Until || GemOf(d.Skill) is not { } g || _gemTable.Triggered(CryCombustEffect) is not { } combust) return;
        var at = MonsterCell(i, now);
        int power = (int)PowerOf(i);
        double delay = (g.Gem.Effect.Sets?[0].Stats.GetValueOrDefault("infernal_cry_explosion_delay_ms") ?? 0) / 1000.0;
        Schedule(now + delay, t =>
        {
            if (_playerLife <= 0 || TriggeredUse(d.Skill, combust, t, added: new Dictionary<string, int> { ["infernal_cry_explosion_corpse_power"] = power }) is not { } use) return [];
            return [.. ShowTriggered(d.Skill, combust, at), .. AttackArea(use, 0, at, SetRadius(use, 0), t)];
        });
    }

    // "Guard granted per 5 enemy Power (max Power)": at least one part when any enemy was counted
    // (warcry_minimum_benefit_if_monster_power_present).
    private IEnumerable<byte[]> FortifyingGuard(Poe2Gems.Gem gem, Poe2Gems.Combat c, SkillModifiers m, int power, double now)
    {
        int each = gem.Effect.Stat(c, 0, "shielding_cry_grant_X_guard_per_5_mp"), cap = gem.Effect.Stat(c, 0, "shielding_cry_grant_X_guard_per_5_mp_mp_cap");
        if (each <= 0 || power <= 0) return [];
        double more = QualityGifts ? 1 + gem.Effect.Stat(c, 0, "fortifying_cry_guard_gained_+%_final") / 100.0 : 1;
        return GainGuard((int)(more * each * Math.Max(gem.Effect.Flag(0, "warcry_minimum_benefit_if_monster_power_present") ? 1 : 0, Math.Min(power, cap) / 5)), c.Stat("base_secondary_skill_effect_duration", 0) / 1000.0 * m.DurationMultiplier, now);
    }

    // An empowered shield attack dealt damage: one Shield Wave a use, where the player is (inferred: the skill is AttackInPlace, its
    // action's class is not in the client's table).
    private IEnumerable<byte[]> ShieldWave(uint skillId, double now)
    {
        if (!_waveLeft || !_empoweredUse || skillId != _empoweredSkill || _hitBy is not null || _gemTable.Triggered(ShieldWaveEffect) is not { } wave
            || TriggeredUse(_empoweredBy, wave, now) is not { } use) yield break;
        _waveLeft = false;
        var at = Walk.Cell(now);
        foreach (var m in ShowTriggered(_empoweredBy, wave, at)) yield return m;
        foreach (var m in AttackArea(use, 0, at, SetRadius(use, 0), now)) yield return m;
    }

    // The walls that spent one: the warcry, and whom their waves have hit.
    private readonly Dictionary<int, (uint By, HashSet<int> Struck)> _wallWaves = [];

    // The player shatters segments of his Shield Walls: "only consumes one stack when you detonate a shield wall to create a shockwave around
    // each shield wall segment", and those "from a single Shield Wall cannot hit the same enemy multiple times" (patch 0.5.0, read on the web
    // only: it is the server's alone).
    private IEnumerable<byte[]> WallWaves(IReadOnlyList<WallSegment> broken, double now)
    {
        foreach (var wall in broken.GroupBy(o => o.Wall))
        {
            if (!_wallWaves.TryGetValue(wall.Key, out var waves))
            {
                if (!_empowerWaves || _empowered <= 0) continue;
                if (EmpowermentCounts()) _empowered--;
                _wallWaves[wall.Key] = waves = (_empoweredBy, []);
            }
            if (_gemTable.Triggered(ShieldWaveEffect) is { } gem && TriggeredUse(waves.By, gem, now) is { } use)
                foreach (var o in wall)
                {
                    foreach (var m in ShowTriggered(waves.By, gem, o.Cell)) yield return m;
                    foreach (var m in AttackArea(use, 0, o.Cell, SetRadius(use, 0), now, waves.Struck.Add)) yield return m;
                }
            if (!_shieldWall.Any(o => o.Wall == wall.Key)) _wallWaves.Remove(wall.Key);
        }
    }

    // Seismic Cry over the monsters in range: its hits, and whether it empowers.
    private (List<byte[]> Sent, bool Empowers) Quake(uint skillId, Poe2Gems.Gem gem, Poe2Gems.Combat c, IReadOnlyList<int> monsters, double now)
    {
        var sent = new List<byte[]>();
        bool empowers = false;
        var from = Walk.Cell(now);
        var modifiers = GemModifiers(skillId);
        foreach (int i in monsters)
        {
            if (!MonsterAlive(i)) continue;
            empowers |= MonsterHeavyStunned(i, now);
            var rolled = KindRoll(skillId, c, Poe2DamageType.Physical, i, now);
            var to = MonsterCell(i, now);
            short? push = KnockbackOf(s => gem.Effect.Stat(c, 0, s), gem.Effect.Flag(0, "global_knockback"), modifiers, i, from);
            byte angle = InstanceSkillsPoe2.HitAngle(to.X - from.X, to.Y - from.Y);
            var was = LookBefore(i, now);
            NoteHitSkill(i, skillId);
            sent.Add(TrackHit(InstanceSkillsPoe2.ActionHit(PlayerId, MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags, angle, sequence: null, knockback: push), i, now));
            if (push is short percent) PushMonster(i, angle, percent, now);
            (_hitCrushes, _hitStunnedHeavily) = (gem.Effect.Flag(0, CrushingBlow), false);
            try
            {
                int before = _monsterLife[i];
                sent.AddRange(HitWith(ElementsOf(rolled, Poe2SkillKinds.Element.Physical), null, () => DamageMonster(i, rolled.Sum(r => r.Amount), now)));
                TraceKindHit(i, gem.Effect.Id, from, rolled, before, now);
                empowers |= _hitStunnedHeavily;
            }
            finally { (_hitCrushes, _hitStunnedHeavily) = (false, false); }
            sent.AddRange(WarcryHit(skillId, i, was, rolled, now));
        }
        return (sent, empowers);
    }
}
