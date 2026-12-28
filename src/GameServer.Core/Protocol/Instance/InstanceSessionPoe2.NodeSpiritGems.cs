using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Persistent skills that ascendancy nodes grant (client build 27491293; their numbers are gems.json's).
/// <list type="bullet">
/// <item>Life Remnants: a remnant for 25 % of the enemies killed and for a hit, at most every 3 s; one lasts 8 s and gives
/// life_remnants_gain_per_globe (the node's own share too), "which can Overflow maximum Life" (up to 1.5 times it).</item>
/// <item>Sorcery Ward: a barrier takes the elemental damage of hits before life, mana and energy shield. Its size is 30 % of armour
/// and 30 % of evasion, each rounded, at most aegis_unique_shield_max_value_unscalable_cap, then aegis_+%_strength (the client's
/// 0x1427dcc40). It is full again aegis_recharge_delay_ms after the last damage it took. With
/// sorcery_ward_applies_to_physical_chaos it takes every type. Inferred: it stands before Guard, and takes what the hit's
/// mitigation leaves, as the energy shield does.</item>
/// <item>Virtuous Barrier: a Mote of a random attribute every base_active_skill_buff_stack_gain_frequency_ms, one at random lost to a
/// hit. The most of an attribute: base_maximum_number_of_gemling_barrier_stacks and the skill gems' shares of it, twice
/// their sum over a hundred, rounded up (0x14272df10). Inferred: a gem socketed in a meta gem counts too; only attributes with
/// room are drawn.</item>
/// <item>Pyromantic Pact: a spell that is not channelled costs 8 to 6.1 % of the maximum mana more (0x14281e160) and gains 4 % of its
/// damage as fire for each whole 100 mana held (0x14281e0b0); both twice from 65 % of the mana on (KeywordPopups HighMana).</item>
/// <item>Blood Reservoir: stores the life recovered from leech, and twice the life of Life Remnants, up to 58 to 20343. Used, it
/// deals "unscalable Physical damage per second equal to the stored blood" to the enemies within its radius round the player,
/// for 4 s and 1 % more of it per percent of the most it can store. Inferred: the area goes with the player, and leech that a full
/// life has no room for stores nothing.</item>
/// </list>
/// Fire Spell on Hit and Spellslinger gather energy as the other meta gems do (InstanceSessionPoe2.TriggerGems.cs).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string LifeRemnantsEffect = "LifeRemnantsPlayer", SorceryWardEffect = "SorceryWardPlayer", VirtuousBarrierEffect = "VirtuousBarrierPlayer",
        PyromanticPactEffect = "PyromanticPactPlayer";

    private IEnumerable<byte[]> NodeSpiritGemsTick(double now) => [.. SorceryWardTick(now), .. FuturePastTick(now), .. VirtuousBarrierTick(now), .. PyromanticPactTick(now), .. BloodReservoirTick(now)];

    // ---- Life Remnants ----

    private double _lifeRemnantReady;
    private bool _lifeOverflows;

    // The most life the player keeps when its maximum is set anew: what overflowed stays until it is lost.
    private int LifeStaying()
    {
        if (_playerLife <= LifeKept()) _lifeOverflows = false;
        return _lifeOverflows ? LifeKept() * 3 / 2 : LifeKept();
    }

    // "Life Recovery from Flasks (Life Leech, Life Regeneration) can Overflow Maximum Life" (0x1421ed650), up to one and a half times it
    // (KeywordPopups Overflow): the most life this recovery fills up to. Life that is above it already stays.
    private const string FlaskLifeOverflows = "life_flask_recovery_can_overcap_life", LeechOverflows = "life_leech_can_overcap_life",
        RegenerationOverflows = "life_regeneration_can_overcap_life";

    private int LifeRoom(string? overflows) =>
        overflows is not null && Poe2PassiveStats.Enabled && S(PassiveStatBag(), overflows) != 0 ? LifeKept() * 3 / 2 : LifeKept();

    // Life back up to there: how much it was.
    private int FillLife(int give, int room)
    {
        int before = _playerLife;
        if (give > 0 && before < room && !LifeHeld) _playerLife = Math.Min(room, before + give);
        if (_playerLife > LifeKept()) _lifeOverflows = true;
        return _playerLife - before;
    }

    private void LeaveLifeRemnant(int i, double now)
    {
        if (StatsWhileOn(LifeRemnantsEffect) is not { } stats || SocketedSkill(LifeRemnantsEffect) is not uint skill) return;
        double seconds = stats.GetValueOrDefault("base_remnant_duration_ms") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        int Gain() => RemnantGain(stats.GetValueOrDefault("life_remnants_gain_per_globe") + PassiveStatBag().GetValueOrDefault("life_remnants_gain_per_globe"), skill);
        LeaveRemnant(MonsterCell(i, now), seconds, skill, now, at =>
            {
                int life = Gain();
                return [.. GainOverflowingLife(life), .. RemnantHealsAllies(life, at)];
            },
            allies: at => [.. _minions.Where(m => InPresence(m, at)).Select(m => HealAlly(m, Gain())).OfType<byte[]>()], look: new(RemnantKindPoe2.Life));
    }

    private IEnumerable<byte[]> GainOverflowingLife(int gain)
    {
        if (_playerLife <= 0 || LifeHeld) return [];
        int most = Math.Max(_playerLife, LifeKept() * 3 / 2), before = _playerLife;
        _playerLife = Math.Min(most, _playerLife + gain);
        _lifeOverflows = _playerLife > LifeKept();
        StoreBlood(_playerLife - before, "leech_bearer_gains_%_of_base_physical_damage_to_deal_per_second_from_life_remnants_life_restored");
        return _playerLife == before ? [] : [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife)];
    }

    // The player hit the i-th monster.
    private void LifeRemnantOnHit(int i, double now)
    {
        if (now < _lifeRemnantReady || StatsWhileOn(LifeRemnantsEffect) is not { } stats) return;
        _lifeRemnantReady = now + stats.GetValueOrDefault("life_remnants_spawn_remnant_on_hit_vs_enemy_every_X_ms") / 1000.0;
        LeaveLifeRemnant(i, now);
    }

    private void LifeRemnantOnKill(int i, double now)
    {
        if (_hitBy is null && StatsWhileOn(LifeRemnantsEffect) is { } stats
            && Roll(stats.GetValueOrDefault("life_remnants_chance_to_spawn_orb_on_killing_enemy_%"))) LeaveLifeRemnant(i, now);
    }

    // ---- Blood Reservoir ----

    private const string BloodReservoirEffect = "LeechBearerPlayer", BloodStoreBuff = "leech_bearer_buff", BloodDamageBuff = "leech_bearer_damage";
    private double _blood;
    private int _bloodShown = -1;    // what the client was told of the store (BloodShown), -1 no buff
    private readonly HashSet<int> _bled = [];
    private (double PerSecond, double Radius, double Until, uint Skill)? _expelled;

    /// <summary>The blood that Blood Reservoir has stored.</summary>
    public int BloodStored { get { lock (_lock) return (int)_blood; } }

    private void StoreBlood(double life, string share)
    {
        if (life > 0 && StatsWhileOn(BloodReservoirEffect) is { } stats)
            _blood = Math.Min(stats.GetValueOrDefault("leech_bearer_maximum_stored_physical_damage"), _blood + life * stats.GetValueOrDefault(share) / 100.0);
    }

    private IEnumerable<byte[]> ExpelBlood(SkillCastPoe2 cast, double now)
    {
        if (cast.Gem is not { } gem || StatsWhileOn(BloodReservoirEffect) is not { } held) return [];
        var stats = SkillCooldownPoe2.SkillStats(gem, cast.Level);
        var mods = ModifiersOf(cast);
        int full = (int)(100 * _blood / Math.Max(1, held.GetValueOrDefault("leech_bearer_maximum_stored_physical_damage")));
        double seconds = stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * mods.DurationMultiplier
            * (1 + full * stats.GetValueOrDefault("leech_bearer_duration_+%_final_per_incubation_+%") / 100.0);
        _expelled = (_blood, AreaCells(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius"), mods.RadiusMultiplier), now + seconds, cast.SkillId);
        _blood = 0;
        return BloodStoreTick(now);
    }

    // The store's buff is on while the gem is: BuffDefinitions' text says "While active, store ...", and its object compares what is
    // held with the most (0x141abd9d0). Its list cannot be changed, only sent again: when the store fills from nothing, is full, is
    // empty, and at each tenth between (the tenths are ours, to keep the messages few).
    private int BloodShown()
    {
        if (_playerLife <= 0 || StatsWhileOn(BloodReservoirEffect) is not { } stats) return -1;
        int most = stats.GetValueOrDefault("leech_bearer_maximum_stored_physical_damage"), held = (int)_blood;
        return held <= 0 ? 0 : held >= most ? 11 : 1 + (int)(10L * held / most);
    }

    private IEnumerable<byte[]> BloodStoreTick(double now)
    {
        int shown = BloodShown();
        if (shown == _bloodShown) return [];
        _bloodShown = shown;
        return shown < 0 ? RemoveBuff(PlayerId, BloodStoreBuff)
            : ApplyBuff(PlayerId, BloodStoreBuff, double.PositiveInfinity, now, SocketedSkill(BloodReservoirEffect) ?? 0);
    }

    // The enemies the expelled blood reaches carry leech_bearer_damage (its stat: base_physical_damage_taken_per_minute).
    private IEnumerable<byte[]> Bleed(int i, bool reached, double until, uint skill, double now) =>
        reached ? _bled.Add(i) ? ApplyBuff(MonsterId(i), BloodDamageBuff, until - now, now, skill) : []
            : _bled.Remove(i) ? RemoveBuff(MonsterId(i), BloodDamageBuff) : [];

    private IEnumerable<byte[]> BloodReservoirTick(double now)
    {
        if (_playerLife <= 0 || !PersistentOn(BloodReservoirEffect)) _blood = 0;
        var sent = new List<byte[]>(BloodStoreTick(now));
        if (_expelled is not { } e) return sent;
        if (_playerLife <= 0 || now >= e.Until)
        {
            _expelled = null;
            foreach (int i in _bled.ToList()) sent.AddRange(Bleed(i, false, 0, 0, now));
            return sent;
        }
        var at = Walk.Cell(now);
        for (int i = 0; i < _monsters.Count; i++)
            if (!MonsterAlive(i)) _bled.Remove(i);
            else if (!InArea(i, at, e.Radius, now)) sent.AddRange(Bleed(i, false, 0, 0, now));
            else
            {
                Provoke(i);
                sent.AddRange(Bleed(i, true, e.Until, e.Skill, now));
                sent.AddRange(SpellAddDot(i, "blood_reservoir:Physical", e.PerSecond * DotMultiplier(Poe2DamageType.Physical), Math.Min(e.Until, now + DotTickSeconds), now));
            }
        return sent;
    }

    // ---- Sorcery Ward ----

    private const string WardBuff = "aegis_spell_buff", WardDepleted = "aegis_spell_depleted";

    private double _wardTaken, _wardHitAt = double.NegativeInfinity;
    private int _wardShown = -1;     // what the client was told: the damage left, 0 depleted, -1 no ward

    /// <summary>The elemental damage Sorcery Ward can take now.</summary>
    public int SorceryWardLeft(double now) { lock (_lock) return WardLeft(now); }

    private int WardMaximum(double now)
    {
        if (StatsWhileOn(SorceryWardEffect) is not { } stats) return 0;
        int percent = stats.GetValueOrDefault("aegis_unique_shield_max_value_from_%_armour_evasion");
        int Share(double rating) => (int)((int)rating * (double)percent / 100 + 0.5);
        int cap = Math.Min(32000, stats.GetValueOrDefault("aegis_unique_shield_max_value_unscalable_cap"));
        return Math.Min(cap, Share(PlayerArmour(now)) + Share(PlayerEvasion(now)))
            * (100 + stats.GetValueOrDefault("aegis_+%_strength") + PassiveStatBag().GetValueOrDefault("aegis_+%_strength")) / 100;
    }

    private int WardLeft(double now)
    {
        if (StatsWhileOn(SorceryWardEffect) is not { } stats) { _wardTaken = 0; return 0; }
        if (_wardTaken > 0 && now >= _wardHitAt + stats.GetValueOrDefault("aegis_recharge_delay_ms") / 1000.0) _wardTaken = 0;
        return (int)Math.Max(0, WardMaximum(now) - _wardTaken);
    }

    // What the ward takes of a hit's `damage`, whose parts are the last hit's (_playerHitParts).
    private void SorceryWardTakes(ref int damage, double now)
    {
        if (damage <= 0 || WardLeft(now) is not (> 0 and var left)) return;
        double whole = _playerHitParts.Sum(p => p.Amount), against = PassiveStatBag().GetValueOrDefault("sorcery_ward_applies_to_physical_chaos") != 0 ? whole
            : HitPart(Poe2DamageType.Fire) + HitPart(Poe2DamageType.Cold) + HitPart(Poe2DamageType.Lightning);
        if (whole <= 0) return;
        int taken = Math.Min(left, (int)Math.Round(damage * against / whole, MidpointRounding.AwayFromZero));
        if (taken <= 0) return;
        damage -= taken;
        _wardTaken += taken;
        _wardHitAt = now;
        _wardStruck = true;
    }

    /// <summary>ActionTypes' HASH16 of Aegis, Sorcery Ward's action.</summary>
    public const ushort WardAction = 57439;

    /// <summary><c>Game_POE2_UNTRIED</c>'s name for the message below; no real client has been sent it.</summary>
    internal const string WardImpactShown = "sorcery_ward_impact";

    private bool _wardStruck;
    private (uint Skill, ushort Sequence)? _wardAction;     // the detached action the client was given

    // The effect at the player's chest when the ward takes a hit (0x30e, 0x14174c3f0). That it shows the type with the greatest part of
    // the hit, and that its angle is the hit's way (the client turns it by pi, to the enemy), are inferred.
    private byte[]? SorceryWardImpact(int monster, double now)
    {
        if (!_wardStruck) return null;
        _wardStruck = false;
        if (_wardAction is not { } action || !Untried.Contains(WardImpactShown)) return null;
        bool all = PassiveStatBag().GetValueOrDefault("sorcery_ward_applies_to_physical_chaos") != 0;
        var type = _playerHitParts.Where(p => all || p.Type is Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning).MaxBy(p => p.Amount).Type;
        var (from, to) = (monster < 0 ? Walk.Cell(now) : MonsterCell(monster, now), Walk.Cell(now));
        return InstanceSkillsPoe2.DetachedActionEvent(PlayerId, WardAction, action.Skill, action.Sequence, InstanceSkillsPoe2.FirstDetachedClone,
            InstanceSkillsPoe2.WardImpact(type, (float)(Math.Atan2(to.Y - from.Y, to.X - from.X) + Math.PI / 2)));
    }

    // The action the impacts belong to: made with the ward, ended with it.
    private IEnumerable<byte[]> SorceryWardAction(bool on, uint skill)
    {
        if (!Untried.Contains(WardImpactShown) || on == _wardAction is not null) yield break;
        if (_wardAction is { } ended)
        {
            _wardAction = null;
            yield return InstanceSkillsPoe2.DetachedActionEvent(PlayerId, WardAction, ended.Skill, ended.Sequence, InstanceSkillsPoe2.FirstDetachedClone, [0]);
            yield break;
        }
        _wardAction = (skill, NextActionSequence(PlayerId));
        yield return InstanceSkillsPoe2.DetachedAction(PlayerId, WardAction, skill, _wardAction.Value.Sequence, InstanceSkillsPoe2.FirstDetachedClone, []);
    }

    private IEnumerable<byte[]> SorceryWardTick(double now)
    {
        int left = StatsWhileOn(SorceryWardEffect) is null || WardMaximum(now) <= 0 ? -1 : WardLeft(now);
        if (left == _wardShown) return [];
        int before = _wardShown;
        _wardShown = left;
        uint skill = SocketedSkill(SorceryWardEffect) ?? 0;
        IEnumerable<byte[]> action = SorceryWardAction(left >= 0, skill);
        return left < 0 ? [.. action, .. RemoveBuff(PlayerId, WardBuff), .. RemoveBuff(PlayerId, WardDepleted)]
            : left == 0 ? [.. action, .. RemoveBuff(PlayerId, WardBuff), .. ApplyBuff(PlayerId, WardDepleted, double.PositiveInfinity, now, skill)]
            : [.. action, .. before == 0 ? RemoveBuff(PlayerId, WardDepleted) : [], .. ApplyBuff(PlayerId, WardBuff, double.PositiveInfinity, now, skill, values: [left])];
    }

    // ---- Virtuous Barrier ----

    private static readonly string[] MoteBuffs = ["gemling_barrier_red", "gemling_barrier_green", "gemling_barrier_blue"];
    private readonly int[] _motes = new int[3];      // strength, dexterity, intelligence
    private double _nextMote;

    /// <summary>The Motes of strength, dexterity and intelligence.</summary>
    public IReadOnlyList<int> Motes { get { lock (_lock) return [.. _motes]; } }

    private int[] MoteMaximums()
    {
        int flat = PassiveStatBag().GetValueOrDefault("base_maximum_number_of_gemling_barrier_stacks");
        var gems = _gems.Values.Select(g => g.Gem).Concat(_socketedSkills.Keys.Select(id => SocketedGemOf(id)?.Gem).OfType<Poe2Gems.Gem>()).ToList();
        int Most(Func<Poe2Gems.Gem, int> share) => flat + (int)Math.Ceiling(gems.Sum(share) * 2 / 100.0);
        return [Most(g => g.Strength), Most(g => g.Dexterity), Most(g => g.Intelligence)];
    }

    private IEnumerable<byte[]> VirtuousBarrierTick(double now)
    {
        if (StatsWhileOn(VirtuousBarrierEffect) is not { } stats)
        {
            _nextMote = 0;
            if (_motes.Sum() == 0) return [];
            Array.Clear(_motes);
            return ShowMotes(now);
        }
        double every = stats.GetValueOrDefault("base_active_skill_buff_stack_gain_frequency_ms") / 1000.0;
        if (every <= 0) return [];
        if (_nextMote == 0) _nextMote = now + every;
        if (now < _nextMote) return [];
        _nextMote += every;
        var most = MoteMaximums();
        for (int k = 0; k < 3; k++) _motes[k] = Math.Min(_motes[k], most[k]);
        int[] room = [.. Enumerable.Range(0, 3).Where(k => _motes[k] < most[k])];
        if (room.Length > 0) _motes[room[_random.Next(room.Length)]]++;
        return ShowMotes(now);
    }

    private IEnumerable<byte[]> LoseMote(double now)
    {
        int held = _motes.Sum();
        if (held == 0) return [];
        int lost = _random.Next(held), k = 0;
        while (lost >= _motes[k]) lost -= _motes[k++];
        _motes[k]--;
        return ShowMotes(now);
    }

    private readonly int[] _motesShown = new int[3];

    private IEnumerable<byte[]> ShowMotes(double now)
    {
        var sent = new List<byte[]>();
        uint skill = SocketedSkill(VirtuousBarrierEffect) ?? 0;
        for (int k = 0; k < 3; k++)
            if (_motes[k] != _motesShown[k])
            {
                sent.AddRange(_motes[k] > 0 ? ApplyBuff(PlayerId, MoteBuffs[k], double.PositiveInfinity, now, skill, stacks: _motes[k]) : RemoveBuff(PlayerId, MoteBuffs[k]));
                _motesShown[k] = _motes[k];
            }
        if (StatsWhileOn(VirtuousBarrierEffect) is not { } stats) return [.. sent, .. GiveSpiritStats(VirtuousBarrierEffect, now)];
        // The Dexterity Motes' energy shield is the stat named ..._energy_shield_delay_-%; the text and the buff's row say increased.
        (string, uint, int)[] given =
        [
            ("maximum_life_+%", 0x77, _motes[0] * stats.GetValueOrDefault("gem_barrier_red_grants_maximum_life_+%")),
            ("evasion_rating_+%", 0x73, _motes[1] * stats.GetValueOrDefault("gem_barrier_green_grants_evasion_rating_+%")),
            ("physical_damage_reduction_rating_+%", 0x70, _motes[1] * stats.GetValueOrDefault("gem_barrier_green_grants_physical_damage_reduction_rating_+%")),
            ("maximum_energy_shield_+%", 0x82, _motes[1] * stats.GetValueOrDefault("gem_barrier_green_grants_energy_shield_delay_-%")),
            ("life_regeneration_rate_+%", Poe2Build.Stat(0x918), _motes[2] * stats.GetValueOrDefault("gem_barrier_blue_grants_life_regeneration_rate_+%")),
            ("mana_regeneration_rate_+%", 0x7d, _motes[2] * stats.GetValueOrDefault("gem_barrier_blue_grants_mana_regeneration_rate_+%")),
        ];
        return [.. sent, .. GiveSpiritStats(VirtuousBarrierEffect, now, [.. given.Where(g => g.Item3 != 0)])];
    }

    // ---- Pyromantic Pact ----

    private const string PactGain = "non_skill_base_all_damage_%_to_gain_as_fire_with_non_channelling_spells";

    private IEnumerable<byte[]> PyromanticPactTick(double now)
    {
        if (StatsWhileOn(PyromanticPactEffect) is not { } stats) return GiveSpiritStats(PyromanticPactEffect, now);
        int twice = _playerMana > 0 && _playerMana * 100L >= _maximumMana * 65L ? 2 : 1;
        return GiveSpiritStats(PyromanticPactEffect, now,
            (PactGain, Poe2Build.Stat(0x6cc7), _playerMana / 100 * twice
                * stats.GetValueOrDefault("pyromantic_pact_all_damage_%_to_gain_as_fire_to_grant_to_non_channelling_spells_per_100_current_mana")),
            (Poe2PassiveStats.SpellCostAdded, Poe2Build.Stat(0x4cf6), (int)(_maximumMana * twice
                * stats.GetValueOrDefault("pyromantic_pact_max_mana_permyriad_to_add_to_non_channelled_spell_mana_cost") / 10000f + 0.5f)));
    }
}
