using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Lunar Blessing (gems.json, wolf_lunar_blessing.csd, build 27491293), a werewolf's warcry: it spends all Rage, each point of it
/// adding skill_lunar_blessing_extend_buff_by_X_ms_per_rage to the buff's duration, and knocks back what is near. The buff gains
/// damage as cold, and with it a werewolf's melee attack calls down Moonbeams on hit, once a second at most:
/// WolfLunarBlessingBeamAttackPlayer on the enemy hit and on up to N others within its secondary radius, each
/// wolf_lunar_blessing_beam_attack_delay_ms after it was called and called ..._delay_between_beams_ms after the one before.
/// <para>Ours: the others are the nearest, a beam comes down where its enemy stood when it was called, and the Rage's part of the
/// duration is not increased with the skill's own (the text gives it apart from the increased duration). Wolf Pack's
/// wolves gain the same, and Werewolf Pack's by that skill's text ("Werewolves can be Buffed by Lunar Blessing"); inferred: as long as it works for
/// the player. Those Pounce's mark calls gain nothing: no text and no stat of theirs speaks of it.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string LunarBlessingEffect = "WolfLunarBlessingPlayer", LunarMoonbeam = "WolfLunarBlessingBeamAttackPlayer", LunarBlessingBuff = "wolf_lunar_blessing";

    private (uint Skill, double Until, int Cold) _blessing;
    private double _moonbeamReady;

    /// <summary>Until when Lunar Blessing lasts.</summary>
    public double LunarBlessingUntil { get { lock (_lock) return _blessing.Until; } }

    // "{0}% increased Warcry Buff Effect", which the client reads for this blessing's gain (0x142828ce0) and Blessing of Lunaris' (0x142828df0) alone.
    private int BlessedCold(int gain) => (int)Math.Round(gain * Math.Max(0, 100 + BagStat("warcry_buff_effect_+%")) / 100.0, MidpointRounding.AwayFromZero);

    // The buff's object works in the wolf's form alone, or in any animal form with Blood's talisman suffix (0x14245e1f0). Its time goes on.
    private bool BlessedNow(double now) => now < _blessing.Until && _playerLife > 0
        && (_form == Poe2ShapeShiftForm.Wolf || Shapeshifted && S(PassiveStatBag(), "lunar_blessing_is_allowed_in_wyvern_and_bear_form") != 0);

    private int BlessingCold(double now) => BlessedNow(now) ? _blessing.Cold : 0;

    // What the blessing gives a minion: damage gained as cold, in percent.
    private int WolfCold(Minion m, double now) => now < _blessing.Until && GemOf(m.SkillId)?.Gem.Effect.Id is "WolfPackPlayer" or "WerewolfPackPlayer" ? BlessingCold(now) : 0;

    private List<byte[]> OfferToTheMoon(uint skillId, Poe2Gems.Gem gem, Poe2Gems.Combat c, SkillModifiers m, IReadOnlyList<int> near, double now)
    {
        int Of(string stat) => gem.Effect.Stat(c, 0, stat);
        var sent = new List<byte[]>();
        int offered = _rage;
        if (offered > 0) SpendRage(offered, now, sent);
        double seconds = Of("base_skill_effect_duration") / 1000.0 * m.DurationMultiplier + offered * Of("skill_lunar_blessing_extend_buff_by_X_ms_per_rage") / 1000.0;
        _blessing = (skillId, now + seconds, BlessedCold(Of("wolf_lunar_blessing_all_damage_%_to_gain_as_cold_damage")));
        ForgetCombatStats();
        ScheduleAction(_blessing.Until, _ => ForgetCombatStats());
        // Its object in the client asks for three values and reads none of them.
        sent.AddRange(ApplyBuff(PlayerId, LunarBlessingBuff, seconds, now, skillId, data: [0, 0, 0]));
        var from = Walk.Cell(now);
        foreach (int i in near)
        {
            if (!MonsterAlive(i) || KnockbackOf(Of, gem.Effect.Flag(0, "global_knockback"), m, i, from) is not short percent) continue;
            var to = MonsterCell(i, now);
            byte angle = InstanceSkillsPoe2.HitAngle(to.X - from.X, to.Y - from.Y);
            sent.Add(TrackHit(InstanceSkillsPoe2.ActionHit(PlayerId, MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags, angle, sequence: null, knockback: percent), i, now));
            PushMonster(i, angle, percent, now);
        }
        return sent;
    }

    // After a melee hit of the player's.
    private IEnumerable<byte[]> CallMoonbeams(AttackUse by, int i, double now)
    {
        if (!HitDebuffs || now >= _blessing.Until || now < _moonbeamReady - 1e-9 || !by.Gem.Effect.Is("Wolf") || _gemTable.Triggered(LunarMoonbeam) is not { } gem
            || TriggeredUse(_blessing.Skill, gem, now) is not { Combat: { } combat } use) yield break;
        var cooldown = SkillCooldownPoe2.Of(combat, use.Modifiers, PlayerCooldownRecovery());
        _moonbeamReady = now + (cooldown.Rate > 0 ? cooldown.BaseSeconds / cooldown.Rate : double.PositiveInfinity);
        double delay = use.Value(0, "wolf_lunar_blessing_beam_attack_delay_ms") / 1000.0, between = use.Value(0, "wolf_lunar_blessing_beam_attack_delay_between_beams_ms") / 1000.0;
        double reach = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius")) * use.Modifiers.RadiusMultiplier;
        var centre = MonsterCell(i, now);
        int[] targets = [i, .. Enumerable.Range(0, _monsters.Count).Where(k => k != i && MonsterAlive(k) && InArea(k, centre, reach, now))
            .OrderBy(k => Distance(MonsterCell(k, now), centre)).Take(use.Value(0, "wolf_lunar_blessing_beam_attack_extra_beams_to_trigger"))];
        uint skill = _blessing.Skill;
        for (int n = 0; n < targets.Length; n++)
        {
            int target = targets[n], order = n;
            Schedule(now + n * between, t =>
            {
                if (order > 0 && !MonsterAlive(target)) return [];
                var at = MonsterCell(target, t);
                Schedule(t + delay, u => AttackArea(use, 0, at, SetRadius(use, 0), u));
                return ShowTriggered(skill, gem, at);
            });
        }
    }
}
