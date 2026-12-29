using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skills that some persistent gems give to be used by hand, and the banners' Glory. Such a gem has two effects (GemEffects
/// AdditionalGrantedEffects): the reservation, which is switched on, and the skill the player uses (<see cref="HandRules"/>), a
/// further skill of the gem (<see cref="InstanceGemsPoe2.GemSkillId"/>, k = 1). The banners need
/// <c>active_skill_requires_X_glory</c> (100). Each has a Glory of its own; one banner stands at a time (KeywordPopups Banner).
/// <para>Glory by the game's texts (KeywordPopups Glory, Banner, Power) and the effect's constant stats: an attack's hit gives
/// the monster's Power (normal 1, magic 2, rare 5, unique always 20), once every 0.5 s per monster, half from uniques;
/// 2 a second are lost once none came for 15 s. The Power of single monster types (0.5 to 3) is not in a known column:
/// every type counts as 1.</para>
/// <para>The client keeps the amounts in an object task (<see cref="InstanceTasksPoe2.Glory"/>). Its own check of the skill
/// (<c>0x141c1a7e0</c>) compares the amount with <c>virtual_amount_of_glory_required</c> of the skill's record and
/// darkens the icon; the use is sent all the same (poe2-gem-mechanics.md, "A use that is refused").</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the client is told of the Glory and gets the gems' second skills: env <c>Game_POE2_GLORY</c>, on
    /// unless "0" (then the reservation's own use plants the banner, as it does without the effect in gems.json).</summary>
    public static bool GloryEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_GLORY") != "0";

    // What a banner gives inside it: the buff, its object in the world and its stats (the id and client key the player gets, and the
    // effect's stat that has the value). War Banner's damage is BannerAttackMore.
    internal sealed record BannerRule(string Buff, (string Id, uint Key, string From)[] Stats);

    // A persistent gem's reservation effect and the skill it gives to be used by hand.
    // `OwnCooldown`: its cooldown does not start with the use but where Release says so (Convalescence: when it ends).
    // `Release` is what it does at its clip's contact, `Ready` whether it can be used beside the reservation being on.
    internal sealed record HandRule(string Reservation, string Effect, BannerRule? Banner = null,
        Func<InstanceSessionPoe2, SkillCastPoe2, double, IEnumerable<byte[]>>? Release = null, Func<InstanceSessionPoe2, double, bool>? Ready = null,
        bool OwnCooldown = false, bool Stance = false);

    private static readonly HandRule[] HandRules =
    [
        new(WarBannerEffect, "WarBannerPlayer", new(WarBannerBuff,
            [("attack_speed_+%", 71, "base_skill_buff_banner_attack_speed_+%_to_apply"), ("accuracy_rating_+%", 85, "base_skill_buff_banner_accuracy_+%_to_apply")])),
        new("DefianceBannerReservationPlayer", "DefianceBannerPlayer", new("armour_evasion_banner_buff_aura",
            [("armour_evasion_+%_final_from_defiance_banner", 0x4be2u, "base_skill_buff_armour_evasion_+%_final_to_apply"),
                ("base_movement_velocity_+%", 173, "base_skill_buff_movement_speed_+%_to_apply")])),
        new("DreadBannerReservationPlayer", "DreadBannerPlayer", new("puresteel_banner_buff_aura",
            [("ailment_threshold_+%_final_from_dread_banner", 0x5c20u, "base_skill_buff_ailment_threshold_+%_final_to_apply"),
                ("generate_x_charges_for_any_flask_per_minute", 0x4addu, "base_skill_buff_flask_charge_per_min_to_apply"),
                ("additional_maximum_all_elemental_resistances_%", 0x3b4, "base_skill_buff_additional_maximum_all_elemental_resistances_%_to_apply")])),
        new(IronWardEffect, "IronWardNovaPlayer", Release: (s, cast, now) => s.ReleaseIronWard(cast, now), Ready: (s, _) => s._ironWard >= 1),
        new(PlagueBearerEffect, "PlagueBearerNovaPlayer", Release: (s, cast, now) => s.ReleasePlague(cast, now), Ready: (s, _) => s._plague >= 1),
        new(ConvalescenceEffect, "ConvalescenceActivePlayer", Release: (s, cast, now) => s.Convalesce(cast, now), Ready: (s, now) => s._convalescing is null && s._playerEnergyShield < s._maximumEnergyShield, OwnCooldown: true),
        new(GrimFeastEffect, "GrimFeastResummonPlayer", Release: (s, cast, now) => s.GrimResurrection(cast, now), Ready: (s, _) => s._reviving.Any(dead => dead.Life <= s._grimLife)),
        new(BloodReservoirEffect, "LeechBearerActivePlayer", Release: (s, cast, now) => s.ExpelBlood(cast, now), Ready: (s, _) => s._blood >= 1),
        new(SavageFury, SavageFrenzy, Release: (s, cast, now) => s.BeginFrenzy(cast, now), Ready: (s, _) => s._fury > 0 && s._frenzy is null),
        new(StoneWardEffect, "StoneWardActivePlayer", Release: (s, cast, now) => s.RaiseStoneWard(cast, now), Ready: (s, _) => s._stoneWard >= 1),
        // Not used by hand: what these buffs of unique armour trigger (InstanceSessionPoe2.ItemBuffs.cs).
        new(SerpentBearerEffect, "SerpentBearerNovaPlayer", Stance: true),
        new(FrostflameEffect, "TriggeredFrostflamePlayer", Stance: true),
        new(ArcticTombEffect, "TriggeredArcticTombPlayer", Stance: true),
        new(BlinkEffect, "BlinkPlayer", Release: (s, cast, now) => s.BlinkAway(cast, now)),
        new(BlitzEffect, "BlackPowderBlitzPlayer", Release: (s, cast, now) => s.BlitzAway(cast, now)),
        // Not used by hand: what the gem's attack goes over into (InstanceSessionPoe2.ReadyStance.cs).
        .. ReadyStancePoe2.Gems.Select(g => new HandRule(g.Gem, ReadyStancePoe2.Effect, Stance: true)),
        .. CommandRules(),
    ];

    /// <summary>Whether an effect is the second skill of a reservation gem, used by hand.</summary>
    internal static bool IsHandSkill(string effect) => HandRules.Any(r => r.Effect == effect);

    // A socketed one: the hand skill's id, its gem's slot, its effect and the gem's level.
    internal readonly record struct HandSkill(uint Id, byte Slot, Poe2Gems.Gem Effect, int Level, HandRule Rule);

    internal sealed class GloryHeld
    {
        public double Amount, At;
        public readonly Dictionary<int, double> From = [];   // by monster, when it gives Glory again
        public (uint SkillId, int Amount, double At)? Told;
        public double Owed;     // spent, and not told yet: its action has to start first (GloryBehindStarts)
        public bool OwedLeft;   // that action has left
        public bool Emptied;    // its skill's record went out since the amount was told: the client holds 0
    }

    internal readonly Dictionary<string, GloryHeld> _glory = [];   // by the banner's reservation effect
    private object? _handSkillsSeen;                  // the skill list the hand skills' records were made for
    private bool _gloryHolderSent;

    /// <summary>The Glory War Banner holds.</summary>
    public double Glory => GloryOf(WarBannerEffect);

    /// <summary>The Glory the banner of a reservation effect holds.</summary>
    public double GloryOf(string reservation) { lock (_lock) return _glory.GetValueOrDefault(reservation)?.Amount ?? 0; }

    private GloryHeld HeldGlory(HandRule rule) => _glory.TryGetValue(rule.Reservation, out var held) ? held : _glory[rule.Reservation] = new();

    /// <summary>The skill on each key of the bar.</summary>
    internal IReadOnlyDictionary<byte, uint> SkillBar { get { lock (_lock) return new Dictionary<byte, uint>(_slots); } }

    internal IEnumerable<HandSkill> SecondSkills()
    {
        if (!GloryEnabled || !InstanceGemsPoe2.LocationSkillIds) yield break;
        foreach (var (slot, g) in _gems)
            if (HandRules.FirstOrDefault(r => r.Reservation == g.Gem.Effect.Id) is { } rule && SecondEffect(g.Gem, rule.Effect) is { } effect)
                yield return new(InstanceGemsPoe2.FurtherSkillId(slot), slot, effect, EquippedLevel(g.Gem, g.Level, slot), rule);
        // The weapon's own skill has its second one the same way (the Perching Staff's Mad Flight).
        if (WeaponSkillKind() is { } own && HandRules.FirstOrDefault(r => r.Reservation == own.Gem.Effect.Id) is { } with && SecondEffect(own.Gem, with.Effect) is { } second)
            yield return new(Poe2StartingSkills.WeaponGrantedSkillId | FurtherSkill, WeaponSkillSlot, second, own.Level, with);
        foreach (byte place in ModSkillPlaces)
            if (ModSkillOf(place) is { } granted && HandRules.FirstOrDefault(r => r.Reservation == granted.Gem.Effect.Id) is { } its && SecondEffect(granted.Gem, its.Effect) is { } further)
                yield return new(ModSkillId(place) | FurtherSkill, (byte)(FirstModSkillSlot + place), further, granted.Level, its);
    }

    internal HandSkill? HandSkillOf(uint skillId)
    {
        if (InstanceGemsPoe2.IsFurtherSkill(skillId) || IsFurtherOfItem(skillId))
            foreach (var hand in SecondSkills()) if (hand.Id == skillId) return hand;
        return null;
    }

    internal HandSkill? HandSkillOf(HandRule rule)
    {
        foreach (var hand in SecondSkills()) if (hand.Rule == rule) return hand;
        return null;
    }

    // The skill a key of the bar uses: the gem's second one, as the reservation is not used by hand (ActiveSkills
    // IsManuallyCasted). Saves from before 2026-12-25 have the reservation there.
    internal uint BarSkill(uint skillId)
    {
        foreach (var hand in SecondSkills()) if (!hand.Rule.Stance && skillId == (hand.Id & ~FurtherSkill)) return hand.Id;
        return skillId;
    }

    // The effect's stats at the gem's level, and what the supports that fit it make of it.
    private (IReadOnlyDictionary<string, int> Stats, SkillModifiers Modifiers) HandStats(HandSkill hand) =>
        (SkillCooldownPoe2.SkillStats(hand.Effect, hand.Level), SupportsPoe2.Modifiers(hand.Effect, SupportsOf(hand.Slot), SkillPlayerStats()));

    // What the banner's effect has at the gem's level, with the supports that fit the effect.
    private (int Required, int PerPower, int FromUniques, double Radius, double Seconds) BannerValues(HandRule rule)
    {
        if (HandSkillOf(rule) is not { } hand)
        {
            if (rule == ChariotBanner && GlorySkills().FirstOrDefault(s => s.Effect == ChariotEffect) is { Required: > 0 } chariot) return (chariot.Required, 0, 0, 0, 0);
            var own = SocketedSkill(WarBannerEffect) is uint reservation ? GemModifiers(reservation) : new SkillModifiers();
            int level = SocketedSkill(WarBannerEffect) is uint id ? GemOf(id)?.Level ?? 1 : 1;
            return (WarBannerGlory, 100, -50, SkillModifiers.Radius(Math.Max(45, 41 + level), own.RadiusMultiplier), WarBannerSeconds * own.DurationMultiplier);
        }
        var (stats, m) = HandStats(hand);
        var planter = SocketedSkill(rule.Reservation) is uint by && GemOf(by) is { } socketed ? socketed.Gem : hand.Effect;     // the quality is the reservation's
        int required = stats.GetValueOrDefault("active_skill_requires_X_glory", WarBannerGlory);
        required = (int)Math.Round(required * Math.Max(0, 100 + m.Stat("support_glory_required_+%_final")) / 100.0, MidpointRounding.AwayFromZero);
        return (required, stats.GetValueOrDefault("active_skill_generates_mp_%_glory_per_attack_hit", 100),
            stats.GetValueOrDefault("glory_generated_from_unique_monsters_+%_final", -50),
            SkillModifiers.Radius(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius", 45), m.RadiusMultiplierWith(1 + SupportsPoe2.OwnArea(planter) / 100.0)),
            stats.GetValueOrDefault("base_skill_effect_duration", (int)(WarBannerSeconds * 1000)) / 1000.0 * m.DurationMultiplier);
    }

    private bool BannerReady(HandRule rule) => PersistentOn(rule.Reservation) && (_glory.GetValueOrDefault(rule.Reservation)?.Amount ?? 0) >= BannerValues(rule).Required;

    // An attack hit a monster.
    private void GainGlory(int i, double now)
    {
        foreach (var rule in HandRules) if (rule.Banner is not null) GainGloryOf(rule, i, now);
    }

    private void GainGloryOf(HandRule rule, int i, double now)
    {
        if (!PersistentOn(rule.Reservation)) return;
        var held = HeldGlory(rule);
        if (held.From.TryGetValue(i, out double again) && now < again) return;
        held.From[i] = now + GloryPerMonsterSeconds;
        var rarity = _monsters[i].Object.Rarity;
        var (required, perPower, fromUniques, _, _) = BannerValues(rule);
        var bag = PassiveStatBag();
        double gain = WholePower(i) * perPower / 100.0 * (rarity == MonsterRarity.Unique ? (100 + fromUniques) / 100.0 : 1)
            * (100 + bag.GetValueOrDefault("glory_generation_+%") + bag.GetValueOrDefault("glory_generation_+%_for_banners")) / 100.0;
        held.Amount = Math.Min(GloryMaximum(required), held.Amount + gain);
        held.At = now;
    }

    // Tactician's Whoever Pays Best, "Skills can store up to double their maximum Glory".
    private int GloryMaximum(int required) => required * (PassiveStatBag().GetValueOrDefault(Poe2PassiveStats.DoubleGlory) != 0 ? 2 : 1);

    private double _nextGloryGift = double.NaN, _nextBannerGift = double.NaN;

    // Knight, "Skills which require Glory generate {0} Glory every 2 seconds". Inferred: the increases of Glory generation count, and
    // it puts off the loss as any other Glory does.
    private void GiveGlory(double now)
    {
        var bag = PassiveStatBag();
        GiveGlory(bag, bag.GetValueOrDefault("skill_glory_gain_per_2_seconds"), 2, ref _nextGloryGift, now, gems: true);
        GiveGlory(bag, bag.GetValueOrDefault("banners_gain_X_glory_per_second"), 1, ref _nextBannerGift, now);   // "Banners gain {0} Glory per second"
    }

    private void GiveGlory(Dictionary<string, int> bag, int gift, double every, ref double next, double now, bool gems = false)
    {
        if (gift <= 0) { next = double.NaN; return; }
        if (double.IsNaN(next)) next = now + every;
        for (; now >= next; next += every)
        {
            if (gems)
                foreach (var skill in GlorySkills())
                {
                    var own = _glory.TryGetValue(skill.Effect, out var had) ? had : _glory[skill.Effect] = new();
                    (own.Amount, own.At) = (Math.Min(GloryMaximum(skill.Required), own.Amount + gift * (100 + bag.GetValueOrDefault("glory_generation_+%")) / 100.0), now);
                }
            foreach (var rule in HandRules.Where(r => r.Banner is not null && PersistentOn(r.Reservation)))
            {
                var held = HeldGlory(rule);
                held.Amount = Math.Min(GloryMaximum(BannerValues(rule).Required), held.Amount + gift
                    * (100 + bag.GetValueOrDefault("glory_generation_+%") + bag.GetValueOrDefault("glory_generation_+%_for_banners")) / 100.0);
                held.At = now;
            }
        }
    }

    // 2 a second once none came for 15 s.
    private void LoseGlory(double now)
    {
        GiveGlory(now);
        foreach (var held in _glory.Values)
            if (held.Amount > 0 && now >= held.At + GloryKeptSeconds + 1) (held.Amount, held.At) = (Math.Max(0, held.Amount - GloryLostPerSecond), held.At + 1);
    }

    private GrantedSkillPoe2? HandRecord(HandSkill hand, InstanceGemsPoe2.Hand held)
    {
        if (InstanceGemsPoe2.Skill(hand.Effect, hand.Level, hand.Slot, held, SupportsOf(hand.Slot), playerStats: SkillPlayerStats(), playerRecoveryPercent: PlayerCooldownRecovery()) is not { } record) return null;
        if (hand.Rule.Reservation == BlinkEffect) return record with { Id = hand.Id, SkillStats = [.. record.SkillStats ?? [], .. BlinkStats(hand)] };
        if (hand.Rule.Reservation == BlitzEffect) return record with { Id = hand.Id, SkillStats = [.. (record.SkillStats ?? []).Where(s => BlitzStats(hand).All(b => b.Key != s.Key)), .. BlitzStats(hand)] };
        if (hand.Rule.Banner is null) return record with { Id = hand.Id };
        int required = BannerValues(hand.Rule).Required;
        // The most a skill holds is what it needs, twice that with skills_maximum_glory_is_double_required_glory.
        return record with { Id = hand.Id, SkillStats = [.. record.SkillStats ?? [], (InstanceGemsPoe2.GloryRequiredStat, required), (InstanceGemsPoe2.GloryMaximumStat, GloryMaximum(required))] };
    }

    private List<GrantedSkillPoe2> HandRecords(IReadOnlyList<GrantedSkillPoe2>? skills)
    {
        var held = HandOf(skills);
        // With what the panel shows, as RecordsOf makes them: else each renewal of the records sent these twice.
        return [.. WithPanelDamage([.. SecondSkills().Select(h => HandRecord(h, held)).OfType<GrantedSkillPoe2>()]), .. AmmunitionRecords(skills, held)];
    }

    // Before the player object goes out: the second skills are among its skills, and on the bar in the reservations' place.
    private void InitHandSkills()
    {
        foreach (var record in HandRecords(_player.Skills)) KeepHandRecord(record);
        MoveHandSkillsOnBar();
    }

    private void KeepHandRecord(GrantedSkillPoe2 record)
    {
        _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => s.Id != record.Id), record] };
        _clientSkills.Add(record.Id);
    }

    private List<uint> MoveHandSkillsOnBar()
    {
        var moved = new List<uint>();
        foreach (var (key, id) in _slots.ToList())
            if (BarSkill(id) != id) { _slots[key] = BarSkill(id); moved.Add(id); }
        return moved;
    }

    // The skills whose Glory the client is told: the banners and the gems' own.
    private IEnumerable<(uint Id, GloryHeld Held)> ShownGlory() =>
        SecondSkills().Where(h => h.Rule.Banner is not null).Select(h => (h.Id, HeldGlory(h.Rule)))
            .Concat(GlorySkills().Select(s => (s.Id, _glory.TryGetValue(s.Effect, out var held) ? held : _glory[s.Effect] = new())));

    // The second skills follow their gems, the supports and the player's stats; then the holder and the amounts. An added record
    // sets the client's amount to 0 (0x1422775d0), so the amounts go out again after every change of the skills.
    internal IEnumerable<byte[]> GloryTick(double now)
    {
        if (!ReferenceEquals(_handSkillsSeen, _player.Skills))
        {
            var had = (_player.Skills ?? []).Where(s => InstanceGemsPoe2.IsFurtherSkill(s.Id)).ToList();
            var records = HandRecords(_player.Skills);
            uint[] gone = [.. had.Select(h => h.Id).Where(id => records.All(r => r.Id != id))];
            if (gone.Length > 0)
            {
                _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => !gone.Contains(s.Id))] };
                foreach (uint id in gone) _clientSkills.Remove(id);
                yield return SkillsUpdate([], gone);
            }
            var changed = records.Where(r => _player.Skills?.FirstOrDefault(h => h.Id == r.Id) is not { } old || !SameRecord(old, r)).ToList();
            if (changed.Count > 0)
            {
                foreach (var record in changed) KeepHandRecord(record);
                yield return SkillsUpdate(changed);
                var moved = MoveHandSkillsOnBar();
                if (moved.Count > 0) SaveSkillBar();
                yield return SkillListUpdate([.. changed.Select(r => r.Id), .. moved]);
            }
            _handSkillsSeen = _player.Skills;
            foreach (var held in _glory.Values) held.Told = null;
            if (!_gloryHolderSent && ShownGlory().Any())
            {
                _gloryHolderSent = true;
                yield return InstanceTasksPoe2.AddGlory(PlayerId);
            }
        }
        if (!_gloryHolderSent) yield break;
        foreach (var held in _glory.Values.Where(h => h.OwedLeft)) (held.Owed, held.OwedLeft) = (0, false);
        foreach (var (id, held) in ShownGlory().ToList())
        {
            int amount = (int)Math.Round((held.Amount + held.Owed) * 100);
            var told = held.Told;
            if (told?.SkillId != id || told?.Amount != amount)
            {
                (held.Told, held.Emptied) = ((id, amount, held.At), false);
                yield return InstanceTasksPoe2.SetGlory(PlayerId, id, amount, gained: told is { } t && t.SkillId == id && amount > t.Amount);
            }
            // Full, and hit again: only the client's own 15 s start anew. Once a second is enough for them (ours).
            else if (held.At >= told.Value.At + 1)
            {
                held.Told = (id, amount, held.At);
                yield return InstanceTasksPoe2.KeepGlory(PlayerId, id);
            }
        }
    }

    // As the costs (InstanceSessionPoe2.Flasks.cs): the client asks whether the skill has its Glory after it has read the whole frame of the
    // action (0x141c2b490), and drops the action without a word when not. So the frame of an action tells no Glory it spent, and tells what
    // was gained before it if the client has not heard of that yet. A record of the skill in that frame (the banner's own aura changes them)
    // sets the client's amount to 0: then it is told once more behind it.
    private IReadOnlyList<byte[]> GloryBehindStarts(IReadOnlyList<byte[]> batch)
    {
        if (!_gloryHolderSent || !InWorld || LeavingTo is not null || !_glory.Values.Any(h => h is { Owed: > 0, OwedLeft: false })) return batch;
        List<byte[]> before = [], behind = [];
        foreach (var (id, held) in ShownGlory().ToList())
        {
            int amount = (int)Math.Round((held.Amount + held.Owed) * 100);
            if (held.Owed <= 0 || held.OwedLeft || held.Told is { } t && t.SkillId == id && t.Amount == amount) continue;
            (held.Emptied ? behind : before).Add(InstanceTasksPoe2.SetGlory(PlayerId, id, amount, gained: !held.Emptied));
            (held.Told, held.Emptied) = ((id, amount, held.At), false);
        }
        return before.Count + behind.Count == 0 ? batch : [.. before, .. batch, .. behind];
    }

    // An added record makes the skill's entry in the client anew, at 0 (GloryTick).
    private void GloryEmptied(IReadOnlyList<GrantedSkillPoe2> added)
    {
        if (!_gloryHolderSent || added.Count == 0) return;
        foreach (var (id, held) in ShownGlory().ToList())
            if (added.Any(s => s.Id == id)) (held.Told, held.Emptied) = (null, true);
    }

    // Whether a hand skill can be used now.
    private bool HandSkillReady(HandSkill hand, double now) => PersistentOn(hand.Rule.Reservation)
        && (hand.Rule.Banner is null || BannerReady(hand.Rule)) && hand.Rule.Ready?.Invoke(this, now) != false;

    // A use of a second skill: refused when it is not ready (the client sends it all the same). Its action takes the effect's CastTime.
    private IReadOnlyList<byte[]> UseHandSkill(HandSkill hand, UseSkillPoe2 use, double now)
    {
        if (!HandSkillReady(hand, now) || _player.Skills?.FirstOrDefault(s => s.Id == hand.Id) is not { } record) return [];
        var (x, y) = Walk.Cell(now);
        var aim = AimOf(use, now);
        if (hand.Rule.Release is not { } release)
        {
            CancelAttack(now);
            BeginCast(use.SkillId, hand.Effect.Effect.CastMs / 1000.0, now);
            return [StartPlayerAction(x, y, x + aim.X, y + aim.Y, use.SkillId, use.Flags, use.TargetId), .. PlantBanner(hand.Rule, use.SkillId, now)];
        }
        var cast = CastOf(record, hand.Effect.Effect.Id, use.Flags, use.TargetId, aim, now, repeat: false, null);
        if (!CooldownReady(cast, now) || !SpendMana(hand.Id, out var spent)) return [];
        CancelAttack(now);
        double faster = hand.Effect.Effect.Id.StartsWith("Command", StringComparison.Ordinal) ? 1 + Puppet(PuppetCommandSpeed, now) / 100 : 1;
        var action = BeginCast(use.SkillId, hand.Rule.Reservation == BlitzEffect ? BlitzSeconds() : hand.Effect.Effect.CastMs / 1000.0 / faster, now);
        double contact = PlayerContacts(hand.Effect.Effect.Id, hand.Id, action.Seconds) is [var first, ..] ? first : action.Seconds;
        if (!hand.Rule.OwnCooldown) StartUseCooldown(cast with { Start = action.Start, Seconds = action.Seconds }, contact);
        Schedule(action.Start + contact, t => release(this, cast, t), cancellable: true);
        return [StartPlayerAction(x, y, x + aim.X, y + aim.Y, use.SkillId, use.Flags, use.TargetId), .. spent, .. GainTailwind(use.SkillId, now)];
    }

    // Refraction: "causing those affected by Auras they create to gain Refractive Plating": the armour counts for so much of elemental
    // hits, and "Deflection Rating equal to {0}% of Evasion Rating". Inferred: the aura's magnitude does not raise it, the text calls it
    // a buff of its own. The client's table has no buff of that name, so none is sent beside the stats.
    private IEnumerable<(string Id, uint Key, int Value)> RefractivePlating(HandRule rule)
    {
        if (SocketedSkill(rule.Reservation) is not uint gem) return [];
        var m = GemModifiers(gem);
        return new (string Id, uint Key, int Value)[]
        {
            ("armour_%_applies_to_fire_cold_lightning_damage", 0x3c62u, m.Stat("support_tempered_valour_%_armour_to_apply_to_elemental_damage")),
            ("base_deflection_rating_%_of_evasion_rating", 0x437bu, m.Stat("support_tempered_valour_deflection_rating_%_of_evasion_rating")),
        }.Where(s => s.Value != 0);
    }

    // The banner at the player's feet; it spends the Glory, and the one that stood goes.
    private IEnumerable<byte[]> PlantBanner(HandRule rule, uint skill, double now)
    {
        if (rule.Banner is not { } banner || !BannerReady(rule)) return [];
        var values = BannerValues(rule);
        ConsumeGlory(HeldGlory(rule), values.Required, now);
        var sent = BannerPlaced(now);
        if (_banner is { } old) sent.AddRange(TakeBannerDown(old));
        var effect = HandSkillOf(rule) is { } hand ? HandStats(hand).Stats : null;
        _banner = BannerAt(rule, AreaCells(values.Radius), now + values.Seconds, skill, from => effect?.GetValueOrDefault(from)
            ?? WarBannerWithoutEffect(banner.Stats.First(s => s.From == from).Id), Walk.Cell(now));
        sent.AddRange(BuiltUpTick(now));
        if (SocketedSkill(rule.Reservation) is uint gem) sent.AddRange(GainTailwind(gem, now));
        return sent;
    }

    // What the player gets for placing one.
    private List<byte[]> BannerPlaced(double now)
    {
        var sent = new List<byte[]>();
        var nodes = CombatStatsLocked(now);
        // "Recover {0}% of maximum Life (Mana) when you place a Banner", "Remove all Damaging Ailments on you when you place a Banner".
        if (S(nodes, "recover_%_maximum_life_when_you_place_a_banner") is > 0 and var life && Poe2PassiveStats.LifeRecoveryAllowed(nodes))
            sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * life / 100.0));
        if (S(nodes, "recover_%_maximum_mana_when_you_place_a_banner") is > 0 and var mana)
            sent.AddRange(RecoverPlayer(InstanceCombatPoe2.ManaPool, _maximumMana * mana / 100.0));
        if (S(nodes, "remove_all_damaging_ailments_when_you_place_a_banner") != 0)
            foreach (var ailment in new[] { PlayerAilmentPoe2.Ignite, PlayerAilmentPoe2.Bleed, PlayerAilmentPoe2.Poison }) CleansePlayerAilment(ailment, now, sent);
        return sent;
    }

    // A banner with what its stats and the player's give inside it.
    private PlacedBanner BannerAt(HandRule rule, double radius, double until, uint skill, Func<string, int> value, (int X, int Y) cell)
    {
        var nodes = CombatStatsLocked(observationTime);
        // "Banners also grant {0}% of Life Regenerated per second to affected targets": with the aura's magnitude as the banner's own (0x14281b741).
        int regenerated = Poe2PassiveStats.Enabled ? AuraMagnitude(S(PassiveStatBag(), "base_banner_life_regeneration_rate_per_minute_%_to_apply"), banner: true) : 0;
        return new(rule, cell, radius, until, skill, _clientSequence,
            [.. rule.Banner!.Stats.Select(s => (s.Id, s.Key, AuraMagnitude(value(s.From), banner: true))), .. RefractivePlating(rule),
                .. regenerated != 0 ? new[] { (BannerRegeneration, BannerRegenerationKey, regenerated) } : [],
                // "Banners also grant +{0}% to all Elemental Resistances for affected targets" (skill_banner_resist_all_elements_%_magnitude_to_apply, 0x14281b570).
                .. S(nodes, "base_banner_resist_all_elements_%_to_apply") is not 0 and var resist ? new[] { ("base_resist_all_elements_%", 137u, AuraMagnitude(resist, banner: true)) } : []]);
    }

    // With a gems.json from before the hand skills: War Banner's level 1 to 20, which are the same.
    private static int WarBannerWithoutEffect(string stat) => stat == "attack_speed_+%" ? 25 : 50;

    private const string BannerRegeneration = "life_regeneration_rate_per_minute_%";
    private const uint BannerRegenerationKey = 0x1b9;

    /// <summary>ActionTypes "PlaceBanner": the action of the three banners' second skills.</summary>
    public const ushort PlaceBannerAction = 0xf468;

    // The client makes the standard and the ring of its area itself: PlaceBanner's contact (0x141fb77b0) detaches a copy of the action, and
    // the copy places them (0x1417867d0) and keeps them until it ends (0x1417864d0). It has no time of its own; 0x30e ends it (0x1415faf40).
    // Seen in the real client on 2026-12-26: the standard goes with it, at its end and when the next one is planted.
    private byte[][] TakeBannerDown(PlacedBanner banner) => banner.Rule == ChariotBanner ? [] : [InstanceSkillsPoe2.DetachedActionEvent(PlayerId,
        PlaceBannerAction, banner.Skill, banner.Sequence, InstanceSkillsPoe2.FirstDetachedClone, [])];

    // A banner that stands, with the skill and the sequence of the action that placed it.
    private sealed record PlacedBanner(HandRule Rule, (int X, int Y) Cell, double Radius, double Until, uint Skill, ushort Sequence, (string Id, uint Key, int Value)[] Stats)
    {
        // The Liberator's Chariot carries its own along and leaves it behind (InstanceSessionPoe2.LiberatorsChariot.cs).
        public (int X, int Y) Cell { get; set; } = Cell;
        public double Until { get; set; } = Until;
    }

    private double _bannerLeftAt = double.NegativeInfinity;
    private PlacedBanner? _banner, _bannerInside;   // the one that stands, and the one the player is in

    /// <summary>The War Banner that stands.</summary>
    public ((int X, int Y) Cell, double Radius, double Until)? WarBanner => BannerOf(WarBannerEffect);

    /// <summary>The banner of a reservation effect that stands.</summary>
    public ((int X, int Y) Cell, double Radius, double Until)? BannerOf(string reservation)
    {
        lock (_lock) return _banner is { } b && b.Rule.Reservation == reservation ? (b.Cell, b.Radius, b.Until) : null;
    }

    private IEnumerable<byte[]> BannerTick(double now)
    {
        var sent = new List<byte[]>();
        if (_banner is { } banner && now >= banner.Until)
        {
            sent.AddRange(TakeBannerDown(banner));
            // "When a Banner expires, recover {0}% of the Glory required for that Banner".
            if (S(CombatStatsLocked(now), "on_banner_expiry_recover_%_of_required_glory") is > 0 and var back && HeldGlory(banner.Rule) is var glory)
                (glory.Amount, glory.At) = (Math.Min(BannerValues(banner.Rule).Required, glory.Amount + BannerValues(banner.Rule).Required * back / 100.0), now);
            _banner = null;
        }
        sent.AddRange(SubjugationTick(now));
        var inside = _playerLife > 0 && _banner is { } b && Distance(Walk.Cell(now), b.Cell) <= b.Radius ? b : null;
        // "Banner Buffs linger on you for {0} seconds after you leave the Area".
        if (inside is not null) _bannerLeftAt = now;
        else if (_bannerInside is { } left && _playerLife > 0 && now < Math.Min(left.Until, _bannerLeftAt + S(CombatStatsLocked(now), "banner_buff_lingers_for_X_seconds_after_leaving_area"))) inside = left;
        if (inside == _bannerInside) return sent;
        var before = _bannerInside;
        _bannerInside = inside;
        if (before is not null && before.Rule != inside?.Rule) sent.AddRange(RemoveBuff(PlayerId, before.Rule.Banner!.Buff));
        if (inside is not null) sent.AddRange(ApplyBuff(PlayerId, inside.Rule.Banner!.Buff, inside.Until - now, now, values: BannerBuffValues(inside)));
        sent.AddRange(BuiltUpChanged(now));
        return sent;
    }
}
