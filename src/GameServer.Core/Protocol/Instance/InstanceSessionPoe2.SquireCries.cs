using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Squire's warcries: what each does is the player's rule for the same gem (InstanceSessionPoe2.WarriorCries.cs, Intimidate.cs,
/// LinkedFates.cs), with him as its user. The Guard is his, the empowered attacks are his, and the skills a cry triggers (Combust, Shield
/// Wave, Intimidate's shockwave) hit with his weapon, his items and the supports beside the cry.
/// <para>Inferred: a cry's own damage (Seismic Cry) takes his items' increases of damage, physical and area damage in one sum with the
/// player's for minions. Not shown: the client gets no effect of the triggered skills, only their hits.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // What a cry gives the attacks it empowers. Only: the one skill type it is for; AnyAttack: not melee alone.
    private sealed record SquireEmpowers(SquireSkill Cry)
    {
        public string? Only { get; init; }
        public int Fire { get; init; }
        public int Chaos { get; init; }
        public int Aftershocks { get; init; }
        public int AftershockMore { get; init; }
        public int Shockwaves { get; init; }
        public bool Waves { get; init; }
    }

    private static readonly Dictionary<string, string> SquireCryTriggers = new(StringComparer.Ordinal)
    {
        ["InfernalCryPlayer"] = CryCombustEffect, ["FortifyingCryPlayer"] = ShieldWaveEffect, ["IntimidatePlayer"] = IntimidateShockwaveEffect,
    };

    // What a skill of his triggers, a cry or Earthrend (InstanceSessionPoe2.SquireBlades.cs).
    private static string? SquireTriggered(string effect) => SquireCryTriggers.GetValueOrDefault(effect) ?? (effect == BuriedBladesPoe2.Fissures ? BuriedBladesPoe2.BladeOf(effect) : null);

    // The warcries built here: those above, and two that trigger nothing.
    private static readonly HashSet<string> SquireWarcries = new(SquireCryTriggers.Keys, StringComparer.Ordinal) { "SeismicCryPlayer", "WhispersOfTheDamnedPlayer" };

    private int _squireEmpowered;               // his attacks the last cry still empowers
    private SquireEmpowers? _squireCry;
    private int _squireShockwavesLeft;          // of the attack in use
    private bool _squireWaveLeft;
    private readonly Dictionary<int, (double Until, Minion By, SquireSkill Combust)> _squireDestabilised = [];

    // Whether the last cry empowers this attack: "subsequent Melee Attacks", all of his are.
    private bool SquireEmpowered(SquireSkill k) => _squireEmpowered > 0 && k.Use is SquireUse.Attack or SquireUse.Leap && _squireCry is { } cry
        && (cry.Only is not { } only || k.Gem?.Effect.Is(only) == true) && k.Gem?.Effect.Flag(0, "cannot_be_empowered_by_warcries") != true;

    // Ours: he cries again when no attack is empowered, or none that he has can use it up.
    private bool SquireNeedsCry(Squire squire) => _squireEmpowered == 0 || !SquireSkills(squire).Any(k => k.Command is null && SquireEmpowered(k));

    private List<byte[]> SquireCries(Minion m, SquireSkill k, double now)
    {
        if (SquireNow() is not { } squire || k.Gem is not { } gem || k.Combat is not { } combat) return [];
        var at = MinionCell(m, now);
        double radius = SquireRadius(m, k) + AreaSlack;
        var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, at, radius, now)).ToList();
        foreach (int i in near) Provoke(i, m.Id);
        var modifiers = k.Modifiers ?? new SkillModifiers();
        int power = CountedPower(modifiers, near.Sum(i => Poe2SkillKinds.Power(_monsters[i].Object.Rarity)) * (1 + squire.Of("warcry_monster_power_+%") / 100.0));
        const string Waves = "shielding_cry_an_additional_empowered_attack_per_X_mp";
        bool waves = k.Stat(Waves) > 0, quakes = combat.BaseMaximum > 0 && gem.Effect.Flag(0, CrushingBlow);
        int per = Math.Max(1, k.Stat(waves ? Waves : "warcry_empowers_per_X_monster_power")), cap = k.Stat(waves ? Waves + "_mp_cap" : "warcry_empowers_per_X_monster_power_mp_cap");
        int empowered = power == 0 ? 0 : Math.Max(1, Math.Min(power, cap > 0 ? cap : power) / per) + squire.Of("warcry_empowers_next_x_melee_attacks");
        var sent = new List<byte[]>();
        if (quakes && !SquireQuakes(m, k, near, at, now, sent)) empowered = 0;
        if (empowered > 0)
            (_squireEmpowered, _squireCry) = (empowered, new(k)
            {
                Only = quakes ? "Slam" : waves ? "ShieldSkill" : null,
                Fire = Math.Max(0, k.Stat("infernal_cry_exerted_attack_all_damage_%_to_gain_as_fire_%")),
                Chaos = Math.Max(0, k.Stat("dark_whispers_cry_gain_all_damage_%_as_chaos")),
                Aftershocks = k.Stat("seismic_cry_slam_skill_additional_aftershocks"), AftershockMore = k.Stat("seismic_cry_slam_skill_aftershock_damage_+%_final"),
                Shockwaves = k.Stat("insulting_cry_max_triggered_shockwaves_per_action"), Waves = waves,
            });
        double lasts = k.Stat("base_skill_effect_duration") / 1000.0 * modifiers.DurationMultiplier;
        if (k.Follows is { } combust && combust.Gem?.Effect.Id == CryCombustEffect)
            foreach (int i in near)
            {
                _squireDestabilised[i] = (now + lasts, m, combust);
                sent.AddRange(ShowBuff(MonsterId(i), DestabilisedBuff, lasts, now));
            }
        if (k.Stat("shielding_cry_grant_X_guard_per_5_mp") is > 0 and var each && power > 0
            && Guarded(now < m.GuardUntil ? m.Guard : 0, m.GuardUntil - now, m.GuardSeconds, Math.Min(each * Math.Max(1, Math.Min(power, k.Stat("shielding_cry_grant_X_guard_per_5_mp_mp_cap")) / 5), 2 * m.MaximumLife),
                k.Stat("base_secondary_skill_effect_duration") / 1000.0 * modifiers.DurationMultiplier) is { } given)
        {
            (m.Guard, m.GuardSeconds, m.GuardUntil) = (given.Amount, given.Original, now + given.Left);
            sent.AddRange(ApplyBuff(m.Id, GuardBuff, given.Left, now, m.SkillId, data: [(uint)given.Amount]));
        }
        if (k.Stat("warcry_intimidate_for_ms") is > 0 and var ms)
            foreach (int i in near) sent.AddRange(IntimidateMonster(i, ms / 1000.0, now));
        sent.AddRange(LinkFates(near, gem, combat, now));
        sent.AddRange(ShatterProtrusions(at, radius, now));     // the player's Karui Standard
        return sent;
    }

    // Seismic Cry's hits; whether one of them heavily stunned its enemy or met a heavily stunned one.
    private bool SquireQuakes(Minion m, SquireSkill k, IReadOnlyList<int> monsters, (int X, int Y) at, double now, List<byte[]> sent)
    {
        if (SquireNow() is not { } squire) return false;
        bool empowers = false;
        var before = (_bonebreaker, _hitStunnedHeavily, _squireParts, _squireStun);
        try
        {
            foreach (int i in monsters)
            {
                if (!MonsterAlive(i)) continue;
                empowers |= MonsterHeavyStunned(i, now);
                var to = MonsterCell(i, now);
                byte angle = InstanceSkillsPoe2.HitAngle(to.X - at.X, to.Y - at.Y);
                short? push = KnockbackOf(k.Stat, k.Gem!.Effect.Flag(0, "global_knockback"), k.Modifiers ?? NoSupports, i, at, radius: MinionReach(m), players: false);
                sent.Add(TrackHit(InstanceSkillsPoe2.ActionHit(m.Id, MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags, angle, sequence: null, knockback: push), i, now));
                if (push is short percent) PushMonster(i, angle, percent, now);
                double increase = MinionDamageIncreaseOn(m, i, now) + (squire.Of("damage_+%") + squire.Of("physical_damage_+%") + squire.Of("area_damage_+%")) / 100.0;
                double damage = _random.Next(k.Combat!.BaseMinimum, k.Combat.BaseMaximum + 1) * Math.Max(0, increase);
                (_bonebreaker, _hitStunnedHeavily, _squireStun) = (m, false, k.Combat.Hits is [var hit, ..] ? hit.Stun : 0);
                _squireParts = new DamagePoe2(damage, 0, 0, 0, 0);
                sent.AddRange(MinionHitsMonster(m, i, Math.Max(1, (int)Math.Round(damage, MidpointRounding.AwayFromZero)), now));
                empowers |= _hitStunnedHeavily;
                if (_hitStunnedHeavily) SquireStunned(i);
            }
        }
        finally { (_bonebreaker, _hitStunnedHeavily, _squireParts, _squireStun) = before; }
        return empowers;
    }

    // A skill that one of his others sets off, round a place.
    private List<byte[]> SquireTriggers(Minion m, SquireSkill k, (int X, int Y) centre, double now, IReadOnlyDictionary<string, int>? added = null)
    {
        if (m.Life <= 0 || !_minions.Contains(m) || k.Combat?.Hits is not [var hit, ..]) return [];
        var before = _squireUses;
        _squireUses = k;
        try { return SquireStrikes(m, k, hit, -1, centre, null, m.Commanded, now, centre, added: added); }
        finally { _squireUses = before; }
    }

    // An empowered attack hit an enemy: Intimidate's shockwave round it, and one Shield Wave a use round him.
    private List<byte[]> SquireEmpoweredHit(Minion m, SquireEmpowers by, int i, double now)
    {
        var sent = new List<byte[]>();
        if (by.Cry.Follows is not { } follows) return sent;
        if (_squireShockwavesLeft > 0)
        {
            _squireShockwavesLeft--;
            sent.AddRange(SquireTriggers(m, follows, MonsterCell(i, now), now));
        }
        if (_squireWaveLeft)
        {
            _squireWaveLeft = false;
            sent.AddRange(SquireTriggers(m, follows, MinionCell(m, now), now));
        }
        return sent;
    }

    // A monster his Infernal Cry destabilised died: Combust at its corpse, as CombustOnDeath.
    private void SquireCombusts(int i, double now)
    {
        if (!_squireDestabilised.Remove(i, out var d) || now >= d.Until) return;
        var at = MonsterCell(i, now);
        var power = new Dictionary<string, int> { ["infernal_cry_explosion_corpse_power"] = (int)PowerOf(i) };
        double delay = (_gemTable.Gems.FirstOrDefault(g => g.Effect.Id == "InfernalCryPlayer")?.Effect.Sets?[0].Stats.GetValueOrDefault("infernal_cry_explosion_delay_ms") ?? 0) / 1000.0;
        Schedule(now + delay, t => SquireTriggers(d.By, d.Combust, at, t, power));
    }
}
