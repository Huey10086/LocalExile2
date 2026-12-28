using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The supports of a minion's or totem's skill whose effect depends on the fight: what the minion was summoned with is kept with
// it (Minion.Supports), as its support "more" of damage, damage taken and life are.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>How long a recoup takes on 1.0 (KeywordPopups Recoup: "over 8 seconds").</summary>
    public const double RecoupSeconds = 8;

    /// <summary>"Gigantic Minions have 20% more Maximum Life, 20% more Damage and 20% increased size" (KeywordPopups Gigantic).</summary>
    public const double GiganticMore = 1.2;

    // By a support of the minions' gem or a node of the player's ("Your Minions are Gigantic", "Your Companions are Gigantic"), once; a totem is no minion.
    private double GiganticFactor(SkillModifiers? m, bool totem, uint skillId) => m is not null && (m.Stat("minions_are_gigantic") != 0 || m.Stat("companions_are_gigantic") != 0)
        || !totem && Poe2PassiveStats.Enabled && (S(PassiveStatBag(), "minions_are_gigantic") != 0
            || S(PassiveStatBag(), "companions_are_gigantic") != 0 && GemOf(skillId)?.Gem.Effect.Is(CreatesCompanion) == true) ? GiganticMore : 1;

    // The size the client draws it at (actor_scale_+%, as a rare monster's).
    private static readonly (uint Key, int Value) GiganticSize = (Poe2MonsterRarity.ActorScaleKey, 20);

    // "Your Minions are Gigantic if they have Revived Recently": it grows as it comes back and shrinks again, keeping at most its own
    // life (ours: it comes back with the larger life whole).
    private List<byte[]> GrowRevived(uint skillId, double now)
    {
        if (PassiveStat("minions_are_gigantic_if_have_revived_recently") <= 0 || _minions.LastOrDefault(m => m.SkillId == skillId && m.RevivedAt == now) is not { } m
            || GiganticFactor(m.Supports, false, m.SkillId) != 1) return [];
        int own = m.MaximumLife;
        double damage = m.SupportDamageMore;
        Schedule(now + RecentlySeconds, _ => m.Life <= 0 ? [] : Sized(own, damage, Math.Min(m.Life, own), 0));
        return Sized((int)Math.Round(own * GiganticMore, MidpointRounding.AwayFromZero), damage * GiganticMore, (int)Math.Round(m.Life * GiganticMore, MidpointRounding.AwayFromZero), GiganticSize.Value);

        List<byte[]> Sized(int maximum, double more, int life, int size)
        {
            m.Monster = m.Monster with { Object = m.Monster.Object with { Life = (uint)maximum } };
            (m.SupportDamageMore, m.Life) = (more, life);
            return [.. InstanceCombatPoe2.StatsUpdate(m.Id, m.Monster.Object.WeaponSets, [(Poe2CharacterStats.MaximumLife, maximum), (GiganticSize.Key, size)]), InstanceCombatPoe2.LifeUpdate(m.Id, life)];
        }
    }

    // The "more" damage of a minion's supports that depends on the moment: Muster ("{0}% more damage for each different type of
    // Reviving Undead Minion you have summoned"), Crazed Minions ("if they have Revived Recently").
    private double MinionSupportMore(Minion m, double now)
    {
        if (m.Supports is not { } s) return 1;
        double more = 1;
        if (s.Stat("support_undead_minion_damage_+%_final_per_different_persistent_undead_minion") is not 0 and var each)
            more *= 1 + each * _minions.Where(o => o.Persistent && o.Life > 0 && GemOf(o.SkillId)?.Gem.Effect.Is("CreatesUndeadMinion") == true)
                .Select(o => o.Monster.VarietyId).Distinct().Count() / 100.0;
        if (now - m.RevivedAt <= RecentlySeconds) more *= 1 + s.Stat("support_crazed_minions_minion_damage_+%_final_if_revived_recently") / 100.0;
        return more;
    }

    // A reviving minion died: Deathmarch heals the player's minions near it by a share of its maximum life and
    // removes their ailments, Essence Harvest recoups a share of the player's maximum mana.
    private IEnumerable<byte[]> SupportsOnMinionDeath(Minion m, double now)
    {
        if (m.Supports is not { } s || _playerLife <= 0 || !m.Persistent || !_activePersistent.Values.Any(a => a.SkillId == m.SkillId)) yield break;
        if (s.Stat("minion_on_death_heal_nearby_minions_for_%_of_life_and_remove_ailments") is > 0 and var share)
        {
            double radius = AreaCells(s.Stat("minion_on_death_heal_radius"));
            var at = MinionCell(m, now);
            foreach (var near in _minions.Where(o => o.TotemRadius <= 0 && Distance(MinionCell(o, now), at) <= radius).ToList())
            {
                if (HealAlly(near, m.MaximumLife * share / 100.0) is { } healed) yield return healed;
                foreach (var cured in CleanseMinion(near, now)) yield return cured;
            }
        }
        if (s.Stat("recoup_mana_%_on_minion_death") is > 0 and var mana)
        {
            if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
            double amount = _maximumMana * mana / 100.0;
            _recoup.Add(new Recoup { Pool = InstanceCombatPoe2.ManaPool, Left = amount, PerSecond = amount / RecoupSeconds });
        }
    }

    // ---- Minion Pact ----

    private readonly HashSet<uint> _minionPacts = [];     // the skills whose last use drained a minion

    // "Supported Skills remove {0}% of your maximum Life from a nearby Minion on use to deal {1}% more damage"; "Only takes effect if
    // you have a Minion with enough Life to drain the full amount". Nearby is the player's Presence and the nearest such minion
    // is taken (both inferred: the data has no distance); one with exactly that life dies of it. A channel's repeats are one use.
    private IEnumerable<byte[]> DrainMinion(uint skillId, double now)
    {
        int share = GemModifiers(skillId).Stat("support_minion_pact_user_life_%_removed_from_nearby_minion");
        if (share > 0 && Channels(skillId)) return [];
        _minionPacts.Remove(skillId);
        if (share <= 0) return [];
        int life = _maximumLife * share / 100;
        var player = Walk.Cell(now);
        double reach = PresenceCells();
        if (_minions.Where(m => m.TotemRadius <= 0 && m.Life >= life && Distance(MinionCell(m, now), player) <= reach)
            .OrderBy(m => Distance(MinionCell(m, now), player)).FirstOrDefault() is not { } drained) return [];
        _minionPacts.Add(skillId);
        return HurtMinion(drained, life, now);
    }

    // The one place where a minion or totem loses life, whatever takes it: what keeps it at one point, and what lets it fight on a while.
    // What is meant to kill it (a command, a sacrifice) does not go through here. Gives what it lost, before it may be kept fighting on at one.
    private int LoseLife(Minion m, int life, double now)
    {
        // "Your Totems cannot die if they have been Summoned Recently": one point stays.
        int least = m.IsTotem && now - m.SummonedAt < RecentlySeconds && S(PassiveStatBag(), "totems_cannot_die_if_summoned_recently") != 0 ? Math.Min(1, m.Life) : 0;
        int before = m.Life, left = m.Life = UndeadLeft(m, Math.Max(least, m.Life - life));
        GaspOn(m, now);
        return before - left;
    }

    // Life taken from a minion that no monster's hit takes: at 0 it dies.
    private IEnumerable<byte[]> HurtMinion(Minion m, int life, double now, bool damage = false)
    {
        if (m.DiesAt is not null || m.OnlyCommanded || m.SwarmReach > 0 || damage && Undamageable(m, now)) return [];
        int before = m.Life;
        if (LoseLife(m, life, now) > 0 && damage) m.DamagedAt = now;
        if (m.Life > 0) return [InstanceCombatPoe2.LifeUpdate(m.Id, m.Life), .. Instability(m, before, now)];
        // Killed: "Minions are only Killed if they reach 0 life, though this can be caused by their summoner" (KeywordPopups MinionDeath).
        _minionKilledAt = now;
        return [.. OnMinionKilled(m, now), .. Unsummon(_minions.IndexOf(m), now)];
    }

    // ---- Healing of the undamaged ----

    /// <summary>"Reviving Minions will rapidly heal if they have not taken damage for 8 seconds" (KeywordPopups row 189).</summary>
    public const double UndamagedHealSeconds = 8;

    // The client supplies the delay, but not the rate. This is a local tuning value (percent of max life
    // per second). A host can turn rapid recovery off without disabling regeneration or revival.
    internal static double RevivingHealRate(string? text) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
            out var rate) && rate is >= 0 and <= 100 ? rate : 10;

    public double UndamagedHealPercent { get; set; } =
        RevivingHealRate(Environment.GetEnvironmentVariable("Game_POE2_REVIVING_HEAL_PERCENT"));

    // Account only for the part of this tick after the last damage + 8s. Apply ordinary recovery modifiers
    // once with other sources of healing, keeping a single fractional remainder and life update per tick.
    private double RevivingRecovery(Minion m, double now, double elapsed)
    {
        if (!m.Persistent || m.DiesAt is not null || m.Life >= m.MaximumLife || m.TotemRadius > 0 ||
            !(UndamagedHealPercent > 0)) return 0;
        // A newly raised minion has not earned any idle time. The first damage-over-time tick
        // can fall after this frame's life tick, so an active ailment also suppresses the fast heal.
        // Keep the escalating drain of an enraged Reaver. The out-of-combat heal would otherwise
        // erase its opening life payments. This local rule leaves leech, recoup and regeneration intact.
        if (!double.IsNaN(m.EnragedAt) || m.Ailments is { Dots.Count: > 0 }) return 0;
        double seconds = Math.Min(elapsed, now - (Math.Max(m.SummonedAt, m.DamagedAt) + UndamagedHealSeconds));
        if (seconds <= 0) return 0;
        return m.MaximumLife * Math.Min(1, seconds * (UndamagedHealPercent / 100.0));
    }

    // ---- Minion Instability ----

    /// <summary>The radius of Minion Instability's explosion, in area units. Inferred: neither the client's data nor the text has one for the
    /// support; the first game's keystone of the same name and text has 2.2 metres.</summary>
    public const int InstabilityRadius = 22;

    // "Minions from Supported Skills explode when reduced to Low Life, dealing {0}% of their maximum Life as Fire Damage to surrounding
    // Enemies": once each time its life falls past the limit; one killed outright does not explode. The minion lives on.
    private List<byte[]> Instability(Minion m, int before, double now)
    {
        double low = m.MaximumLife * LowLifeFraction;
        if (m.Life <= 0 || m.DiesAt is not null || m.Life > low || before <= low || m.Supports?.Stat("explode_on_low_life_%_maximum_life_to_deal") is not (> 0 and var share)) return [];
        int damage = (int)Math.Round(m.MaximumLife * share / 100.0, MidpointRounding.AwayFromZero);
        return CommandHits(m, MinionCell(m, now), InstabilityRadius, Poe2SkillKinds.Element.Fire, () => damage, now, command: false);
    }

    // ---- Last Gasp ----

    // "Minions from Supported Skills die {0} seconds after their Life is reduced to 0": until then it fights on, nothing more hurts or
    // heals it, and it is kept (and shown) at one point of life, since the client takes a body at 0 for dead (ours).
    private void GaspOn(Minion m, double now)
    {
        // Unnamed Heartwood, "Totems die {0} second after their Life is reduced to 0".
        if (m.Life > 0 || m.DiesAt is not null || Math.Max(m.Supports?.Stat("support_last_gasp_duration_ms") ?? 0, m.TotemRadius > 0 ? BagStat("last_tremor_duration_ms") : 0) is not (> 0 and var ms)) return;
        (m.Life, m.DiesAt) = (1, now + ms / 1000.0);
    }

    // ---- Infernal Legion ----

    /// <summary>How often Infernal Legion's minions burn and ignite (seconds; ours: an ignite deals its own damage over time, and
    /// a newer one of the same strength only lasts longer).</summary>
    public const double InfernalLegionSeconds = 0.25;

    private double _infernalLegionAt;

    // "Minions from Supported Skills take {0}% of their maximum Life as Fire Damage per second" (a minute's in the stat), less their
    // fire resistance, and "Ignite Enemies within a radius of {1} metres as though dealing Base Fire Damage equal to {0}% of
    // Minion's Maximum Life".
    private IEnumerable<byte[]> InfernalLegionTick(double now)
    {
        if (now < _infernalLegionAt) return [];
        double seconds = Math.Min(now - _infernalLegionAt + InfernalLegionSeconds, 2 * InfernalLegionSeconds);
        _infernalLegionAt = now + InfernalLegionSeconds;
        var sent = new List<byte[]>();
        foreach (var m in _minions.Where(m => m.TotemRadius <= 0 && !DealsNoDamage(m) && m.Supports?.Stat("infernal_legion_minion_burning_effect_radius") > 0).ToList())
        {
            var s = m.Supports!;
            var at = MinionCell(m, now);
            double fire = m.MaximumLife * s.Stat("support_minions_ignite_for_%_max_life") / 100.0, radius = AreaCells(s.Stat("infernal_legion_minion_burning_effect_radius"), s.RadiusMultiplier) + AreaSlack;
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && InArea(i, at, radius, now))
                    sent.AddRange(SpellAddDot(i, "ignite", fire * IgnitePerSecond * s.AilmentEffectOf(AilmentPoe2.Ignite), now + IgniteSeconds * s.AilmentDurationOf(AilmentPoe2.Ignite), now, "ignited"));
            int resistance = Poe2CombatRules.CappedResistance(s.Stat("minion_fire_damage_resistance_%") + s.Stat("minion_elemental_resistance_%")
                + (Poe2PassiveStats.Enabled ? PassiveStatBag().GetValueOrDefault("minion_elemental_resistance_%") + PassiveStatBag().GetValueOrDefault("minion_fire_damage_resistance_%") : 0));
            m.Burnt += m.MaximumLife * s.Stat("minion_fire_damage_%_of_maximum_life_taken_per_minute") / 100.0 / 60 * seconds * Poe2CombatRules.ResistFactor(resistance) * MinionTakenMore(m, now);
            int whole = (int)m.Burnt;
            if (whole <= 0) continue;
            m.Burnt -= whole;
            sent.AddRange(HurtMinion(m, whole, now, damage: true));
        }
        return sent;
    }

    // Escalating Totems: "{0}% increased Skill Speed per second they've existed, up to a maximum of {1}%", added to the increases
    // the totem's time was made with.
    private static double TotemEscalation(Minion m, double now)
    {
        if (m.Supports is not { } s || s.Stat("totem_skill_skill_speed_+%_per_second_of_totem_current_lifetime_up_to_cap") is not (> 0 and var each)) return 1;
        double more = Math.Min(s.Stat("totem_skill_skill_speed_+%_from_totem_current_lifetime_cap"), Math.Floor(now - m.SummonedAt + 1e-6) * each);
        double own = 100 + s.AttackSpeedIncrease;
        return own <= 0 ? 1 : own / (own + more);
    }
}
