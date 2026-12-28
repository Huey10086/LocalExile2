using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The ailments that a monster's hit leaves on a minion, with <see cref="PlayerAilments"/> and <see cref="CombatRules"/>: chill
/// (it acts and walks slower), freeze (it stands and does nothing), shock (more damage taken from hits), ignite, poison and
/// bleeding (life over time). The chances and amounts are those of the monsters' hits on the player (InstanceSessionPoe2.PlayerAilments.cs);
/// the thresholds and times are the monsters' and not the player's. Inferred: a minion is an object of a monster variety with a
/// level, and the client's GameConstants have rows of their own for the player only (…DurationPlayer, …ScalePlayer,
/// PlayerAilmentThresholdLifeFactor). A totem takes them too: its object file names what it is immune to (curses,
/// Metadata/Monsters/Totems/TotemBase.ot) and no ailment, and the elemental ailments of allies can be redirected to a melee totem
/// (chance_%_for_elemental_ailments_targeting_allies_in_presence_of_your_melee_totems_to_redirect_to_one_of_those_totems).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal sealed class MinionAilment
    {
        public readonly TimedModifiersPoe2 Flammability = new(), Thresholds = new();
        public readonly Bar FreezeBar = new();
        public double Chill, ChillUntil, Shock, ShockUntil, FrozenUntil, From = double.NaN, Due, PastShieldDue;
        public readonly List<PlayerDot> Dots = [];
    }

    /// <summary>The ailments on a minion at <paramref name="now"/>: its chill and shock (shares), whether it is frozen, and the life
    /// it loses per second by kind.</summary>
    public (double Chill, double Shock, bool Frozen, IReadOnlyDictionary<string, double> Dots) MinionAilments(uint id, double now)
    {
        lock (_lock)
            return FindMinion(id) is not { Ailments: { } a } m ? (0, 0, false, new Dictionary<string, double>())
                : (MinionChill(m, now), MinionShock(m, now), now < a.FrozenUntil,
                    DealtRates(a.Dots, now));
    }

    private double MinionChill(Minion m, double now) => m.Ailments is { } a && now < a.ChillUntil
        ? a.Chill * Math.Max(0, 1 + HolyRareStat(m, now, "monster_slow_potency_+%_final") / 100.0) : 0;
    private static double MinionShock(Minion m, double now) => m.Ailments is { } a && now < a.ShockUntil ? a.Shock : 0;
    private static bool MinionFrozen(Minion m, double now) => m.Ailments is { } a && now < a.FrozenUntil;

    private double MinionAilmentThreshold(Minion m, double now) => (HitTypes.AilmentThreshold(m.Monster.Level) is > 0 and var level ? level : m.MaximumLife)
        * Math.Max(0.01, 1 + AllyStat(m, "ailment_threshold_+%_final_from_dread_banner", now) / 100.0);

    private double MinionFreezeThreshold(Minion m) => HitTypes.PoiseThreshold(m.Monster.Level) is > 0 and var level
        ? Math.Max(1, level * (HitTypes.Of(m.Monster.VarietyId)?.PoisePercent ?? 100) / 100.0) : m.MaximumLife;

    // After a hit it survived. `raw` is the hit by type before its armour and resistances, `landed` after them.
    private List<byte[]> AilmentsOnMinion(Minion m, Poe2HitTypes.Hit hit, DamagePoe2 raw, DamagePoe2 landed, double now, int by = -1)
    {
        var sent = new List<byte[]>();
        if (!PlayerAilments || !CombatRules || m.Life <= 0 || Undamageable(m, now) || landed.Total <= 0) return sent;
        var a = m.Ailments ??= new MinionAilment();
        double threshold = MinionAilmentThreshold(m, now);
        if (landed.Cold > 0 && !hit.Has("cold_damage_cannot_chill") && !hit.Has("never_freeze_or_chill"))
        {
            double effect = Math.Min(Poe2AilmentConstants.ChillMaxEffect, Poe2AilmentConstants.ChillEffectMultiplier * landed.Cold / threshold
                * (1 + hit.Stat("active_skill_chill_effect_+%_final") / 100.0));
            if (effect >= Poe2AilmentConstants.ChillMinimumEffect - 1e-9)
            {
                (a.Chill, a.ChillUntil) = (Math.Max(now < a.ChillUntil ? a.Chill : 0, effect / 100), now + Poe2AilmentConstants.ChillSeconds);
                sent.AddRange(ApplyBuff(m.Id, "chilled", Poe2AilmentConstants.ChillSeconds, now, values: [-(int)Math.Round(MinionChill(m, now) * 100)]));
            }
        }
        if (landed.Cold > 0 && !MinionFrozen(m, now) && !hit.Has("never_freeze") && !hit.Has("never_freeze_or_chill"))
        {
            double freezeAt = MinionFreezeThreshold(m);
            if (a.FreezeBar.Add(landed.Cold * Poe2AilmentConstants.FreezeDamageScale * (1 + hit.Stat("active_skill_hit_damage_freeze_multiplier_+%_final") / 100.0)
                    / a.Thresholds.Factor(now), freezeAt, now))
            {
                a.Thresholds.Add(Poe2AilmentConstants.FreezeThresholdModifier, Poe2AilmentConstants.FreezeModifierSeconds, now);
                a.FrozenUntil = now + Poe2AilmentConstants.FreezeSeconds;
                (m.Hit, m.FreeAt, m.NextDecision) = (null, Math.Max(m.FreeAt, a.FrozenUntil), Math.Max(m.NextDecision, a.FrozenUntil));
                if (m.Walk.Stop(now) is { } stop) sent.Add(SendWalk(m.Id, m.Walk, stop, now));
                sent.AddRange(ApplyBuff(m.Id, "frozen", Poe2AilmentConstants.FreezeSeconds, now));
            }
        }
        if (landed.Lightning > 0 && !hit.Has("never_shock") && Rolled(landed.Lightning / threshold * Poe2AilmentConstants.ShockChanceMultiplier / 100.0
                * (1 + hit.Stat("shock_chance_+%") / 100.0) * (1 + hit.Stat("active_skill_shock_chance_+%_final") / 100.0)))
        {
            (a.Shock, a.ShockUntil) = (Poe2AilmentConstants.BaseShockMagnitude / 100.0, now + Poe2AilmentConstants.ShockSeconds);
            sent.AddRange(ApplyBuff(m.Id, "shocked", Poe2AilmentConstants.ShockSeconds, now, values: [(int)Math.Round(a.Shock * 100)]));
        }
        if (landed.Fire > 0 && !hit.Has("never_ignite"))
        {
            a.Flammability.Add(landed.Fire / threshold * Poe2AilmentConstants.IgniteChanceMultiplier * (1 + hit.Stat("ignite_chance_+%") / 100.0)
                * (1 + hit.Stat("active_skill_ignite_chance_+%_final") / 100.0), Poe2AilmentConstants.FlammabilitySeconds, now);
            if (Rolled(a.Flammability.Sum(now) / 100))
                sent.AddRange(MinionDot(m, a, "ignite", "ignited", raw.Fire * Poe2CombatRules.ResistFactor(AllyResistance(m, Poe2DamageType.Fire, now))
                    * Poe2AilmentConstants.IgnitePercentPerMinute / 6000.0, Poe2AilmentConstants.IgniteSeconds, false, now));
        }
        if (landed.Physical + landed.Chaos > 0 && Rolled(PoisonChance(hit)))
            sent.AddRange(MinionDot(m, a, "poison", "poison", (raw.Physical + raw.Chaos) * Poe2CombatRules.ResistFactor(AllyResistance(m, Poe2DamageType.Chaos, now))
                * Poe2AilmentConstants.PoisonPercentPerMinute / 6000.0, Poe2AilmentConstants.PoisonSeconds, true, now, 1 + AdditionalPoisons(hit, by), by));
        if (landed.Physical > 0 && Rolled(BleedChance(hit)))
            sent.AddRange(MinionDot(m, a, "bleeding", "bleeding", raw.Physical * Poe2AilmentConstants.BleedingPercentPerMinute / 6000.0,
                Poe2AilmentConstants.BleedingSeconds, false, now));
        return sent;
    }

    /// <summary>A light stun of a player's minion: stun_base_duration_override_ms 500 (PlayerMinionIntrinsicStats).</summary>
    public const double MinionLightStunSeconds = 0.5;

    // A monster's hit light-stuns a minion as it does the player: with its stun damage's share of the threshold, none under 15 %.
    // Its physical part counts double, a melee hit a third more (Monster.ot). No heavy stun: the client keeps every object with
    // is_player_minion free of it (StunPoe2.PlayerHeavyStunnable). Inferred: the threshold is the monsters' poise threshold of its
    // level, as for the freeze. A totem too, for as long (Monster.ot's stun_base_duration_override_ms): inferred, since TotemBase.ot
    // makes it immune to curses only and "Totems cannot be Stunned" (totems_cannot_be_stunned) is a stat of its own. Spikes: open.
    private IEnumerable<byte[]> LightStunOnMinion(Minion m, Poe2Monsters.Attack attack, int damage, double now)
    {
        if (!StunMessages || m.TotemRadius > 0 && PassiveStat("totems_cannot_be_stunned") > 0 || m.Spike is not null || m.Life <= 0) return [];
        var landed = m.HitLanded.Total > 0 ? m.HitLanded : new DamagePoe2(damage, 0, 0, 0, 0);
        double stun = (landed.Total + landed.Physical * (StunPoe2.MonsterPhysicalMore - 1)) * (attack.Projectile is null ? StunPoe2.MonsterMeleeMore : 1),
            chance = StunPoe2.LightStunChance(stun, MinionFreezeThreshold(m));
        if (chance <= 0 || StunRandom.NextDouble() >= chance) return [];
        double until = now + MinionLightStunSeconds;
        (m.Hit, m.FreeAt, m.NextDecision) = (null, Math.Max(m.FreeAt, until), Math.Max(m.NextDecision, until));
        var sent = new List<byte[]>();
        if (m.Walk.Stop(now) is { } stop) sent.Add(SendWalk(m.Id, m.Walk, stop, now));
        sent.AddRange(ShowStun(m.Id, StunPoe2.Outcome.Light, MinionLightStunSeconds, now));
        return sent;
    }

    // As the player's (LayDot).
    private IEnumerable<byte[]> MinionDot(Minion m, MinionAilment a, string kind, string buff, double perSecond, double seconds, bool stacks, double now, int limit = 1, int by = -1)
    {
        if (perSecond <= 0) return [];
        if (a.Dots.Count == 0) (a.From, a.Due, a.PastShieldDue) = (now, 0, 0);
        LayDot(a.Dots, kind, perSecond, now + seconds, now, limit, by);
        var alike = a.Dots.Where(d => d.Kind == kind && now < d.Until).ToList();
        return ApplyBuff(m.Id, buff, alike.Max(d => d.Until) - now, now, stacks: stacks ? alike.Count(d => Deals(a.Dots, d, now)) : 1);
    }

    // The life the ailments take: an ignite from the energy shield first, poison and bleeding past it (KeywordPopups), bleeding
    // more from one that walks.
    private IEnumerable<byte[]> MinionAilmentTick(double now)
    {
        foreach (var m in _minions.Where(m => m.Ailments is { Dots.Count: > 0 } && m.Life > 0).ToList())
        {
            var a = m.Ailments!;
            if (now - a.From < DotTickSeconds) continue;
            foreach (var (d, damage) in CountDots(a.Dots, now))
            {
                double due = damage * (d.Kind == "bleeding" && m.Walk.Walking ? Poe2AilmentConstants.BleedingMovingFactor : 1);
                if (d.Kind == "ignite") a.Due += due; else a.PastShieldDue += due;
            }
            (a.From, m.DamagedAt) = (now, now);
            a.Dots.RemoveAll(d => now >= d.Until);
            int whole = (int)a.Due, past = (int)a.PastShieldDue;
            (a.Due, a.PastShieldDue) = (a.Due - whole, a.PastShieldDue - past);
            if (whole > 0 && m.EnergyShield > 0)
            {
                int absorbed = (int)Math.Min(whole, m.EnergyShield);
                (m.EnergyShield, m.RechargeFrom, whole) = (m.EnergyShield - absorbed, now + Poe2CombatRules.EnergyShieldRechargeDelaySeconds, whole - absorbed);
                foreach (var msg in AllyShieldTick(m, 0, now)) yield return msg;
            }
            int lost = m.Life;
            if (whole + past > 0) foreach (var msg in HurtMinion(m, whole + past, now, damage: true)) yield return msg;
            MinionRecoups(m, lost - m.Life);
        }
    }

    // Deathmarch: "remove all Ailments".
    private List<byte[]> CleanseMinion(Minion m, double now)
    {
        if (m.Ailments is null) return [];
        bool frozen = MinionFrozen(m, now);
        m.Ailments = null;
        if (frozen) (m.FreeAt, m.NextDecision) = (now, now);
        return [.. new[] { "chilled", "frozen", "shocked", "ignited", "poison", "bleeding" }.Where(b => HasBuff(m.Id, b, now)).SelectMany(b => RemoveBuff(m.Id, b))];
    }
}
