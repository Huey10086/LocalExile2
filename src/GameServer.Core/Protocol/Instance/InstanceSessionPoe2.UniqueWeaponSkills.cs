using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What single unique weapons and quivers change in how a skill is used: Ancestral Boosts, final strikes, repeats, what a shot takes
/// from the flasks, the bolts of the ammunition not in use. Functions named are the client's (build 27491293); what neither they nor
/// the texts say is named as ours.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Ancestral Boost --------------------------------------------------------------------------------------------

    /// <summary>What each of the two spirits of an Ancestrally Boosted Strike deals of it: "Ancestrally Boosted Strikes summon two
    /// ancestral spirits that Echo the Strike", "The Echo deals 50% less damage" (KeywordPopups AncestralBoost, Echo).</summary>
    public const double EchoDamage = 0.5;
    public const int EchoSpirits = 2;

    private int _formSlams, _formStrikes;
    private int _boostedFireSpells;

    /// <summary>The fire spells still to come that Ashcaller boosts.</summary>
    public int BoostedFireSpells { get { lock (_lock) return _boostedFireSpells; } }

    // "Ancestral Boost has {0}% increased effect on your skills per summoned Spirit of Ngamahu".
    private double AncestralBoostEffect()
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "ancestral_boost_effect_+%_per_summoned_raging_ancestral_spirit") is not (> 0 and var per)) return 1;
        return 1 + per * _minions.Count(m => SkillKind(m.SkillId)?.Info.Kind == Poe2SkillKinds.Kind.RagingSpirits) / 100.0;
    }

    // Whether a unique boosts this use of a Slam or a Strike: "Every second Slam (Strike) Skill you use while Shapeshifted is Ancestrally
    // Boosted", "Strikes are Ancestrally Boosted, no more than once every {0} seconds". A use counts whether another source boosts it or not (ours).
    private bool UniqueBoosts(Poe2Gems.Gem gem, double now)
    {
        if (!Poe2PassiveStats.Enabled) return false;
        bool slam = gem.Is("Slam"), strike = !slam && gem.Is("Strike"), boosted = false;
        if (Shapeshifted && (slam || strike) && S(PassiveStatBag(), "ancestral_slam_strike_every_other_strike_or_slam_while_shapeshifted") != 0)
            boosted = (slam ? ++_formSlams : ++_formStrikes) % 2 == 0;
        // "Strike skills which create Bells are Ancestrally Boosted" (0x141d5358b, with is_bell_skill): each spirit's echo puts its own down.
        return boosted || CreatesBells(gem) && S(PassiveStatBag(), "your_bell_skills_are_ancestrally_boosted") != 0;
    }

    private static bool CreatesBells(Poe2Gems.Gem gem) => gem.Effect.Sets is [var main, ..] && main.Flags.Contains("is_bell_skill");

    // The spirits' echoes of the blows a Strike has queued since `from`: at the same moment, "otherwise identical" and part of the
    // same use. That they come at the same moment is ours.
    private void EchoStrikes(int from, int to)
    {
        const double share = EchoDamage;
        int Share(int damage) => (int)Math.Round(damage * share, MidpointRounding.AwayFromZero);
        foreach (var hit in _skillHits.Take(to).Skip(from).ToList())
            for (int k = 0; k < EchoSpirits; k++)
                _skillHits.Add(hit with { Minimum = Share(hit.Minimum), Maximum = Share(hit.Maximum), Carry = null, Use = hit.Use is { } use ? Weaker(use, share) with { More = use.More * share } : null });
    }

    // "The next {0} Fire Spells you cast after gaining a Fire Infusion are Ancestrally Boosted": the count starts anew with each gain (ours).
    private IEnumerable<byte[]> BoostFireSpells(InfusionPoe2 type, double now)
    {
        if (type != InfusionPoe2.Fire || !Poe2PassiveStats.Enabled || S(PassiveStatBag(), "next_X_fire_spells_are_ancestrally_boosted_after_gaining_a_fire_infusion") is not (> 0 and var spells)) return [];
        _boostedFireSpells = spells;
        return ApplyBuff(PlayerId, AshcallerBuff, double.PositiveInfinity, now, stacks: spells);
    }

    private const string AshcallerBuff = "ashcaller_ancestral_boosted_spells_tracker";

    // The damage and area of a spell that such a boost takes ("30% more damage and 25% increased area of effect"); `increased` is the
    // area it has increased already.
    private (double More, double Area) TakeSpellBoost(uint skillId, int increased, double now)
    {
        if (_boostedFireSpells <= 0 || !IsFireSpell(skillId)) return (1, 1);
        _boostedFireSpells--;
        _stormMessages.AddRange(_boostedFireSpells > 0 ? ApplyBuff(PlayerId, AshcallerBuff, double.PositiveInfinity, now, stacks: _boostedFireSpells) : RemoveBuff(PlayerId, AshcallerBuff));
        double effect = AncestralBoostEffect();
        return (1 + AncestralBoostDamage * effect, Math.Sqrt((100 + increased + AncestralBoostArea * effect) / Math.Max(1.0, 100 + increased)));
    }

    // ---- Final strikes ----------------------------------------------------------------------------------------------

    /// <summary>"100% increased Critical Hit Chance with Final Strikes" (KeywordPopups Finality; the buff's
    /// critical_strike_chance_+%_with_final_strike).</summary>
    public const int FinalityCritical = 100;

    private double _finalityUntil = double.NegativeInfinity;
    private bool _hitFinal;

    /// <summary>Whether Duality's Finality is on: Strikes skip to their final one and no Combo is gained.</summary>
    public bool Finality(double now) => now < _finalityUntil;

    // "Gain Finality for {0} seconds per Combo expended when using Skills": more Combo spent while it lasts starts it anew when that is
    // longer (ours).
    private IEnumerable<byte[]> GainFinality(int combo, double now)
    {
        if (combo <= 0 || !Poe2PassiveStats.Enabled || S(PassiveStatBag(), "gain_finality_for_x_ms_per_combo_lost_using_skills") is not (> 0 and var ms)) return [];
        double seconds = combo * ms / 1000.0;
        if (now + seconds <= _finalityUntil) return [];
        _finalityUntil = now + seconds;
        return ApplyBuff(PlayerId, "finality", seconds, now);
    }

    private int FinalStrikeCritical(double now) => _hitFinal && Finality(now) ? FinalityCritical : 0;

    // ---- What a shot takes ------------------------------------------------------------------------------------------

    // "Bow Attacks consume {0}% of your maximum Life Flask Charges if possible to deal added Physical damage equal to {1}% of Flask's Life
    // Recovery amount": the first life flask that has them (ours), whole charges, at least one (ours), and what the flask itself recovers.
    private int FlaskForArrows(Poe2Gems.Gem gem)
    {
        if (!Poe2PassiveStats.Enabled || !gem.Is("Bow") || !gem.Is("Attack")) return 0;
        var s = PassiveStatBag();
        if (S(s, "consume_%_of_maximum_life_flask_charges_on_bow_attack") is not (> 0 and var share)) return 0;
        foreach (var entry in _flasks.Items.OrderBy(e => e.X))
        {
            if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { Flask: { } flask } type || Poe2FlaskRules.KindOf(flask) != Poe2FlaskRules.Kind.Life) continue;
            int charges = Math.Max(1, FlaskMaxCharges(entry.Item, type, flask) * share / 100);
            if (entry.Item.Charges < charges) continue;
            if (_flasks.Replace(entry.Id, entry.Item with { Charges = entry.Item.Charges - charges }) is { } change) _stormMessages.Add(change);
            return Poe2FlaskRules.OwnValues(flask, entry.Item.Quality, LocalFlaskStats(entry.Item, type)).Life
                * S(s, "bow_attacks_deal_added_physical_damage_equal_to_x%_of_life_flask_recovery_amount") / 100;
        }
        return 0;
    }

    // "Repeatable Attacks with this Bow Repeat +{0} times if no enemies are in your Presence" (0x1427a1a20, 0x141d82f60: a bow in hand and
    // number_of_enemies_in_presence 0).
    private int LioneyeRepeats(Poe2Gems.Gem gem, double now) => MayRepeat(gem) && gem.Is("Bow")
        && MainHandLocal("unique_bow_attacks_repeat_x_times_when_no_enemies_in_your_presence") is > 0 and var times && !EnemiesInPresence(now).Any() ? times : 0;

    // ---- Penance ----------------------------------------------------------------------------------------------------

    private double _nextOverload = double.NaN;

    /// <summary>The most bolts Overloaded ammunition holds: "up to 1.5 times their maximum number of bolts", whole (0x14211b570).</summary>
    public static int Overloaded(int bolts) => bolts + bolts * 50 / 100;

    // "Inactive Ammunition Skills Overload a bolt every second": every ammunition skill but the one used last.
    private void OverloadTick(double now)
    {
        if (MainHandLocal("inactive_crossbow_ammo_skills_overload_a_bolt_every_X_ms") is not (> 0 and var ms)) { _nextOverload = double.NaN; return; }
        double every = ms / 1000.0;
        if (double.IsNaN(_nextOverload)) _nextOverload = now + every;
        for (; now >= _nextOverload; _nextOverload += every)
            foreach (byte slot in _gems.Keys)
            {
                uint skill = InstanceGemsPoe2.GemSkillId(slot);
                if (skill == _activeAmmo || GemOf(skill) is not { } g || !g.Gem.Effect.Is("CrossbowAmmoSkill") || GemCombat(skill)?.Shot is null) continue;
                if (_bolts.GetValueOrDefault(skill) >= Overloaded(ClipOf(skill, now))) continue;
                _bolts[skill] = _bolts.GetValueOrDefault(skill) + 1;
                TellBolts(skill);
            }
    }
}
