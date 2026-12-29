using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Supports that take or give flask charges with a use or a corpse, and Shocking Leap's ground.
public sealed partial class InstanceSessionPoe2
{
    // ---- Ambrosia, Concoct ----

    private const string TakesManaFlask = "consume_%_of_maximum_mana_flask_charges_on_skill_use", GainPerManaCharge = "gain_%_damage_as_lighting_per_mana_flask_charge_consumed",
        TakesLifeFlask = "consume_%_of_maximum_life_flask_charges_on_skill_use", BleedPerLifeCharge = "support_concoct_bleed_effect_+%_final_per_life_flask_charge_consumed";

    private readonly Dictionary<uint, (int Life, int Mana)> _flasksConsumed = [];   // by the skill's last use

    // "Supported Skills consume {1}% of your maximum Mana (Life) Flask charges on use": of the flask's own maximum, rounded down,
    // and what it has when that is less (both inferred: the client has no reader of these stats). A channel's repeats are one use.
    private IEnumerable<byte[]> ConsumeFlasks(uint skillId)
    {
        var m = GemModifiers(skillId);
        int lifeShare = m.Stat(TakesLifeFlask), manaShare = m.Stat(TakesManaFlask);
        if (lifeShare <= 0 && manaShare <= 0) { _flasksConsumed.Remove(skillId); return []; }
        if (Channels(skillId)) return [];
        var sent = new List<byte[]>();
        int Take(Poe2FlaskRules.Kind kind, int share)
        {
            if (share <= 0) return 0;
            int taken = 0;
            foreach (var entry in _flasks.Items.ToList())
            {
                if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { Flask: { } flask } type || Poe2FlaskRules.KindOf(flask) != kind) continue;
                int charges = Math.Min(entry.Item.Charges, FlaskMaxCharges(entry.Item, type, flask) * share / 100);
                if (charges <= 0) continue;
                taken += charges;
                if (_flasks.Replace(entry.Id, entry.Item with { Charges = entry.Item.Charges - charges }) is { } change) sent.Add(change);
            }
            return taken;
        }
        _flasksConsumed[skillId] = (Take(Poe2FlaskRules.Kind.Life, lifeShare), Take(Poe2FlaskRules.Kind.Mana, manaShare));
        return sent;
    }

    // The modifiers of a skill with what the charges its use consumed add.
    private static SkillModifiers WithFlasks(SkillModifiers m, (int Life, int Mana) charges)
    {
        if (charges.Mana > 0 && m.Stat(GainPerManaCharge) is > 0 and var gain)
        {
            var key = ((DamageType?)null, DamageType.Lightning);
            (m = m.Copy()).Gain[key] = m.Gain.GetValueOrDefault(key) + gain * charges.Mana;
        }
        if (charges.Life > 0 && m.Stat(BleedPerLifeCharge) is not 0 and var more)
            (m = m.Copy()).AilmentEffectMore[AilmentPoe2.Bleed] = m.AilmentEffectMore.GetValueOrDefault(AilmentPoe2.Bleed, 1) * (1 + more * charges.Life / 100.0);
        return m;
    }

    // ---- Holy Descent ----

    // "Supported Skills create Consecrated Ground for {0} seconds on landing": radius with the skill's area, to a whole unit
    // (0x141d7d10a, 0x14065fcc0), duration with the skill's, as any ground's (0x1427b4db0). The client works both out at the landing too, but
    // hands them to an empty method of its Actor (0x14012f4b0): it draws the ground object alone, so the record goes without them.
    private void HolyDescent(AttackUse use, double at, (int X, int Y)? land)
    {
        var m = use.Modifiers;
        if (m.Stat("support_holy_descent_consecrated_ground_on_landing") == 0) return;
        double radius = AreaCells(Math.Round(m.Stat("support_holy_descent_consecrated_ground_on_landing_radius") * m.RadiusMultiplier, MidpointRounding.AwayFromZero)),
            seconds = m.Stat("support_holy_descent_consecrated_ground_base_duration_ms") / 1000.0 * GroundDuration(m);
        ScheduleAction(at, t => _stormMessages.AddRange(AddGround(new("Consecration", 0, land ?? Walk.Cell(t), radius, seconds, Hostile: false, Dot: [], Key: $"holy:{use.SkillId}") { Limit = int.MaxValue, Grows = GroundGrowth(m, 0, 0) }, t)));
    }

    /// <summary>What Consecrated Ground gives those of its side in it (KeywordPopups ConsecratedGround): 5 % of maximum life
    /// regenerated a second, 50 % reduced effect of Curses on them.</summary>
    public const int ConsecratedRegeneration = 5, ConsecratedCurses = -50;

    private const string ConsecratedBuff = "ground_consecration";
    private double _consecratedAt = double.NaN;

    // The player and its minions on Consecrated Ground, at the grounds' pace.
    private IEnumerable<byte[]> ConsecratedTick(double now)
    {
        if (now - _consecratedAt < GroundTickSeconds) return [];
        double dt = double.IsNaN(_consecratedAt) ? 0 : Math.Min(1, now - _consecratedAt);
        _consecratedAt = now;
        bool stands = _playerLife > 0 && OnConsecratedGround(Walk.Look(now), now), had = HasBuff(PlayerId, ConsecratedBuff, now);
        var sent = new List<byte[]>();
        if (stands && !had) sent.AddRange(ApplyBuff(PlayerId, ConsecratedBuff, double.PositiveInfinity, now));
        if (!stands && had) sent.AddRange(RemoveBuff(PlayerId, ConsecratedBuff));
        sent.AddRange(stands
            ? GiveSpiritStats(ConsecratedBuff, now, ("life_regeneration_rate_per_minute_%", 0x1b9, ConsecratedRegeneration * 60), ("curse_effect_on_self_+%", 0x4f2u, ConsecratedCurses))
            : GiveSpiritStats(ConsecratedBuff, now));
        if (stands != had) sent.AddRange(RescalePlayerCurses(now));
        foreach (var m in _minions.Where(m => m.Life > 0 && m.Life < m.MaximumLife && OnConsecratedGround(MinionCell(m, now), now)).ToList())
            if (HealAlly(m, m.MaximumLife * ConsecratedRegeneration / 100.0 * dt) is { } healed) sent.Add(healed);
        return sent;
    }

    // ---- Atmospheric Mana ----

    private bool _onLowMana;
    private double _lowManaAt = double.NegativeInfinity;

    // "Insufficient Mana doesn't prevent casting or Triggering Spells if you reached Low Mana Recently while a Supported Skill is
    // active": for the milliseconds of the stat (4 s, what Recently is) from the moment it was reached with the skill on.
    private double AtmosphericSeconds() =>
        _activePersistent.Values.Max(a => (int?)GemModifiers(a.SkillId).Stat("support_atmospheric_mana_spells_usable_without_mana_cost_for_X_ms_on_reaching_low_mana")) / 1000.0 ?? 0;

    internal void LowManaTick(double now)
    {
        bool low = PlayerOnLowMana && _playerLife > 0;
        if (low && !_onLowMana && AtmosphericSeconds() > 0) _lowManaAt = now;
        _onLowMana = low;
    }

    private bool AtmosphericMana(double now)
    {
        LowManaTick(now);
        return AtmosphericSeconds() is > 0 and var seconds && now - _lowManaAt < seconds;
    }

    // ---- Gorge, Corpse Conservation ----

    // A skill consumes a corpse: "Supported Skills grant {0} Life (Mana) Flask Charges for each Corpse Consumed", in one sum with the player's own, with what the
    // player gains more of them, and "Corpses consumed by Supported Skills have {0}% chance to not be destroyed".
    // `goneAt`: when its object goes, for a skill whose action on the client still needs it; else at once.
    private IEnumerable<byte[]> ConsumeCorpse(Corpse c, uint skillId, double now, double? goneAt = null)
    {
        var m = GemModifiers(skillId);
        int Of(string stat) => m.Stat(stat);   // the player's: CorpseConsumed
        int life = Of("gain_X_life_flask_charges_on_using_corpse"), mana = Of("gain_X_mana_flask_charges_on_using_corpse");
        var sent = new List<byte[]>();
        if (life > 0 || mana > 0)
        {
            var stats = PlayerStatBag();
            sent.AddRange(AddFlaskCharges((kind, local) => kind switch { Poe2FlaskRules.Kind.Life => life, Poe2FlaskRules.Kind.Mana => mana, _ => 0 }
                * Poe2FlaskRules.ChargeGainFactor(kind, local, stats)));
        }
        // The skill's own (Profane Ritual's quality) and its supports'; UseCorpse adds the player's.
        sent.AddRange(UseCorpse(c, now, SkillStatBag(skillId).GetValueOrDefault("base_chance_to_not_consume_corpse_%"), goneAt));
        return sent;
    }

    // ---- Shocking Leap ----

    // "Supported Skills create Shocked Ground for {0} seconds when they Critically Hit, no more than once per Skill use": under the
    // monster (inferred: the text names no place), its radius with the skill's area (0x1427b5600).
    private IEnumerable<byte[]> ShockingLeap(AttackUse use, int i, double now)
    {
        var m = use.Modifiers;
        if (!LastAttackCritical || m.Stat("support_shocking_leap_create_shocked_ground_on_leap") == 0 || use.Once.ShockedGround) return [];
        use.Once.ShockedGround = true;
        var cell = MonsterCell(i, now);
        return AddGround(new("ShockedGround", 0, (cell.X, cell.Y), AreaCells(Math.Round(m.Stat("support_shocking_leap_shocked_ground_radius") * m.RadiusMultiplier, MidpointRounding.AwayFromZero)),
            m.Stat("support_shocking_leap_shocked_ground_duration_ms") / 1000.0 * GroundDuration(m), Hostile: false, Dot: [], Key: $"leap:{use.SkillId}") { Grows = GroundGrowth(m, 0, 0) }, now);
    }

    // What one use does at most once, shared by the use's copies.
    internal sealed class UseOnce { public bool ShockedGround { get; set; } public int PoisonsTaken { get; set; } public bool Burst { get; set; } public bool Empowers { get; set; } public bool Fury { get; set; } public bool Rune { get; set; } }
}
