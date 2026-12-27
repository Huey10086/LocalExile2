using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Readied attacks consume their limited uses while preparing a successful action, not once
// per projectile. Follow-up hits keep the original action's snapshot, including after expiry.
public sealed partial class InstanceSessionPoe2
{
    private const string StaffBuff = "ChargedStaffPlayer", SwordBuff = "SlicingWindsPlayer",
        EchoBuff = "EchoingStrikesPlayer", ArrowsBuff = "IceTippedArrowsPlayer", MantraBuff = "MantraOfDestructionPlayer",
        FlameBuff = "PurpleFlames", RoarBuff = "FerociousRoarMetaPlayer", MoonBuff = "WolfLunarBlessingPlayer",
        StormBuff = "ManaTempestPlayer", BloomBuff = "ToxicDomainPlayer",
        BoltBuff = "ShockAndAwePlayer", MeteorBuff = "WalkingCalamityPlayer";
    private static readonly HashSet<string> ReadyKeys = [StaffBuff, SwordBuff, EchoBuff, ArrowsBuff, MantraBuff,
        RoarBuff, MoonBuff, StormBuff, BloomBuff, BoltBuff, MeteorBuff];

    private static void RegisterReadySkills(SkillRegistryPoe2 registry)
    {
        foreach (string key in ReadyKeys)
            registry.Add(key, new SkillBehaviourPoe2((s, cast) => s.ReadyCast(cast)) { Held = false });
    }

    private sealed class ReadyState(SkillCastPoe2 cast, double until, int count)
    {
        public readonly SkillCastPoe2 Cast = cast;
        public double Until = until, Last = cast.Now, Fraction, Rate, MeteorAt = cast.Now;
        public int Count = count, Meteors;
        public bool Left;
    }

    private readonly Dictionary<string, ReadyState> _readied = [];
    private readonly Dictionary<byte, int> _readyGlory = [];
    private bool _readyBear;

    private ReadyState? Readied(string key, double now) =>
        _readied.TryGetValue(key, out var s) && now < s.Until && s.Count > 0 && _playerLife > 0
        && GemOf(s.Cast.SkillId)?.Gem.Effect.Id == s.Cast.Key ? s : null;

    internal int ReadiedUses(string key, double now) => Readied(key, now)?.Count ?? 0;
    internal int ReadyGlory(byte slot) => _readyGlory.GetValueOrDefault(slot) / 100;

    private void EarnGlory(string key, string stat, int amount)
    {
        if (amount <= 0) return;
        foreach (var (slot, gem) in _gems)
        {
            if (gem.Gem.Effect.Id != key) continue;
            var values = SkillCooldownPoe2.SkillStats(gem.Gem, gem.Level);
            int cap = values.GetValueOrDefault("active_skill_requires_X_glory");
            if (cap > 0)
                _readyGlory[slot] = Math.Min(cap * 100, _readyGlory.GetValueOrDefault(slot) + amount * values.GetValueOrDefault(stat));
        }
    }

    private void ExcessRage(int amount) =>
        EarnGlory(MeteorBuff, "active_skill_generates_%_of_excess_rage_gained_as_glory", amount);

    private static bool ChargeUseBlocked(SkillCastPoe2 cast) => cast.ResolvedSupports?.Stats.Keys.Any(
        name => name.Contains("cannot_consume") && name.Contains("charge")) == true;

    private bool ReadyWeapon(uint id, Poe2Gems.Gem gem) => gem.Weapons is not { Count: > 0 } ||
        _player.Skills?.FirstOrDefault(skill => skill.Id == id) is { } skill
        && AttacksPoe2.WeaponAllows(gem, AttackPoe2.WieldableOf(skill));

    private bool CanReady(SkillCastPoe2 cast, double now)
    {
        if (!ReadyKeys.Contains(cast.Key)) return true;
        if (cast.Gem is null || !ReadyWeapon(cast.SkillId, cast.Gem)) return false;
        return cast.Key switch
        {
            StaffBuff => !ChargeUseBlocked(cast) && Charges(ChargeTypePoe2.Power, now) >= Math.Max(1, cast.Stat("active_skill_requires_X_power_charges")),
            SwordBuff or EchoBuff => !ChargeUseBlocked(cast) && Charges(ChargeTypePoe2.Frenzy, now) >= Math.Max(1, cast.Stat("active_skill_requires_X_frenzy_charges")),
            MantraBuff => _finishers.ContainsKey(cast.SkillId),
            StormBuff => _playerMana > 0 && cast.Combat?.ManaPercentPerMinute > 0,
            BoltBuff or MeteorBuff => cast.Stat("active_skill_requires_X_glory") is > 0 and var cost
                && ReadyGlory((byte)(cast.SkillId - InstanceGemsPoe2.FirstGemSkillId)) >= cost,
            _ => true
        };
    }

    private IEnumerable<byte[]> ReadyCast(SkillCastPoe2 cast)
    {
        double now = cast.Now, until = now + cast.Stat("base_skill_effect_duration") / 1000d;
        int count = 1;
        switch (cast.Key)
        {
            case StaffBuff:
            case SwordBuff:
                var previous = Readied(cast.Key, now);
                bool staff = cast.Key == StaffBuff;
                int spent = ConsumedCharges(staff ? ChargeTypePoe2.Power : ChargeTypePoe2.Frenzy);
                count = (previous?.Count ?? 0) + spent;
                until = (previous?.Until ?? now) + spent * cast.Stat(staff ?
                    "charged_staff_buff_duration_per_stack_ms" : "charged_sword_buff_duration_per_stack_ms") / 1000d;
                break;
            case EchoBuff:
            case ArrowsBuff:
            case MantraBuff:
                until = now + cast.Stat("base_osm_duration") / 1000d;
                count = cast.Key switch
                {
                    EchoBuff => cast.Stat("skill_echoing_strikes_spawn_x_duplicants") +
                        ConsumedCharges(ChargeTypePoe2.Frenzy) * cast.Stat("skill_echoing_strikes_spawn_x_duplicants_per_frenzy_charge_consumed"),
                    ArrowsBuff => cast.Stat("shearing_bolts_number_of_empowered_attacks"),
                    _ => cast.Stat("skill_empowers_next_x_melee_attacks")
                };
                break;
            case RoarBuff:
                _readyBear = true;
                int power = MonstersInRadius(cast.From, cast.RadiusCells(), now)
                    .Where(i => MonsterAliveInWorld(i) && ShotLineClear(cast.From, MonsterCell(i, now)))
                    .Sum(i => Poe2SkillKinds.Power(_monsters[i].Object.Rarity));
                int gain = power * cast.Stat("bear_warcry_gain_X_centirage_per_enemy_power") / 100;
                if (gain > 0)
                {
                    ExcessRage(RageAt(now) + gain - RagePool.Maximum);
                    _rage.Adjust(gain, now);
                }
                int per = Math.Max(1, cast.Stat("warcry_empowers_per_X_monster_power"));
                count = (Math.Min(power, cast.Stat("warcry_empowers_per_X_monster_power_mp_cap")) + per - 1) / per;
                until = double.PositiveInfinity;
                break;
            case MoonBuff:
                _readyBear = false;
                int rage = RageAt(now);
                _rage.Adjust(-rage, now);
                _spentRage += rage;
                until += rage * cast.Stat("skill_lunar_blessing_extend_buff_by_X_ms_per_rage") / 1000d;
                break;
            case StormBuff:
                until = double.PositiveInfinity;
                break;
            case BoltBuff:
            case MeteorBuff:
                _readyGlory.Remove((byte)(cast.SkillId - InstanceGemsPoe2.FirstGemSkillId));
                if (cast.Key == MeteorBuff) _readyBear = true;
                break;
        }
        _readied[cast.Key] = new(cast, until, count);
        return [];
    }

    private bool InsideReadyArea(SkillCastPoe2 source, double now) =>
        Distance(Walk.Cell(now), source.From) <= source.RadiusCells();
    private SkillCastPoe2? InBloom(double now) =>
        Readied(BloomBuff, now)?.Cast is { } bloom && InsideReadyArea(bloom, now) ? bloom : null;

    private void LeaveStorm(ReadyState storm, double now)
    {
        if (storm.Left) return;
        storm.Left = true;
        storm.Until = now + storm.Cast.Stat("mana_tempest_effects_linger_X_ms") / 1000d;
    }

    private void TempestPayment(int amount, double now)
    {
        if (Readied(StormBuff, now) is not { Left: false } storm) return;
        if (_playerMana <= 0 || !InsideReadyArea(storm.Cast, now)) LeaveStorm(storm, now);
        else storm.Rate += amount * storm.Cast.Stat("mana_tempest_mana_cost_%_to_add_to_cost_per_second") / 100d;
    }

    private void EmpowerSpell(SkillCastPoe2 cast, SkillModifiers m)
    {
        if (!cast.Is("Spell") || cast.Combat is not { Mana: > 0 }) return;
        if (Readied(StormBuff, cast.Now) is { } storm)
        {
            if (!InsideReadyArea(storm.Cast, cast.Now)) LeaveStorm(storm, cast.Now);
            if (cast.Now < storm.Until)
                GainElement(m, DamageType.Lightning, storm.Cast.Stat("non_skill_base_all_damage_%_to_gain_as_lightning_with_spells_from_buff"));
        }
        if (Readied(FlameBuff, cast.Now) is { } flame)
            GainElement(m, DamageType.Chaos, flame.Count * flame.Cast.Stat("mantra_of_destruction_purple_flame_all_damage_%_gained_as_chaos"));
    }

    private void TickReadySkills(double now, List<byte[]> sent)
    {
        foreach (var (key, state) in _readied)
        {
            if (Readied(key, now) is null)
            {
                _readied.Remove(key);
                continue;
            }
            double elapsed = Math.Max(0, now - state.Last);
            state.Last = now;
            var cast = state.Cast;
            switch (key)
            {
                case StormBuff when !state.Left:
                    if (_playerMana <= 0 || !InsideReadyArea(cast, now)) { LeaveStorm(state, now); break; }
                    state.Fraction += elapsed * (state.Rate + _maximumMana * cast.Combat!.ManaPercentPerMinute / 6000d);
                    if (state.Fraction < 1) break;
                    int cost = Math.Min(_playerMana, (int)state.Fraction);
                    _playerMana -= cost;
                    state.Fraction -= cost;
                    sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool));
                    if (_playerMana <= 0) LeaveStorm(state, now);
                    break;
                case BloomBuff when InsideReadyArea(cast, now):
                    state.Fraction += elapsed * cast.Stat("toxic_domain_healing_per_minute_+") / 60d;
                    if (state.Fraction < 1) break;
                    sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, (int)state.Fraction));
                    state.Fraction %= 1;
                    break;
                case MeteorBuff when _readyBear:
                    state.Fraction += elapsed * cast.Stat("walking_calamity_base_rage_regeneration_per_minute") / 60d;
                    if (state.Fraction >= 1) { _rage.Adjust((int)state.Fraction, now); state.Fraction %= 1; }
                    if (state.MeteorAt <= now) DropMeteor(state, now, sent);
                    break;
            }
        }
    }
}
