using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // These zero-reservation grants come from one active hand. Use the same first
    // level and stat set as the actor record. Some keys are absent from Combat.Stats.
    private readonly record struct WeaponAura(int Shield = 0, string? Resistance = null, int Resist = 0,
        int Speed = 0, int Recovery = 0, int IntervalMs = 0, int DurationMs = 0, int FreezeThreshold = 0,
        int ColdMin = 0, int ColdMax = 0, uint Source = 0);

    private WeaponAura _weaponAura;
    private bool _showAuraResistances;

    // Once shown, keep sending the underlying resistance on removal and set swaps.
    // Use the same area penalty and caps as the damage calculation.
    private Poe2CharacterStats.Sheet AuraDefences(Poe2CharacterStats.Sheet sheet)
    {
        if (_weaponAura.Shield != 0)
            sheet = sheet with { MaximumEnergyShield = sheet.MaximumEnergyShield + _weaponAura.Shield };
        if (!_showAuraResistances) return sheet;
        var extra = (sheet.Extra ?? []).ToDictionary(s => s.Key, s => s.Value);
        void Set(Poe2DamageType type, uint key, uint uncapped)
        {
            extra[Poe2Build.Stat(key)] = PlayerResistanceLocked(type, observationTime, out int value);
            extra[Poe2Build.Stat(uncapped)] = value;
        }
        Set(Poe2DamageType.Fire, 0x12c, 0x7df);
        Set(Poe2DamageType.Cold, 0x12b, 0x7e0);
        Set(Poe2DamageType.Lightning, 0x12d, 0x7e1);
        Set(Poe2DamageType.Chaos, 0x12e, 0x7e2);
        return sheet with { Extra = [.. extra.Select(s => (s.Key, s.Value))] };
    }

    private readonly Dictionary<int, (double Until, int Stacks)> _weakness = [];
    private int WeaponWeakness(int i, double now) =>
        _weakness.TryGetValue(i, out var w) && w.Until > now ? w.Stacks : 0;

    private int WeaponAuraTime(int ms, int attackSpeed = 0)
    {
        int speed = _weaponAura.Speed + attackSpeed;
        return speed == 0 ? ms : Math.Max(1, (int)Math.Round(ms * 100d / Math.Max(1, 100 + speed)));
    }

    private GrantedSkillPoe2 WithWeaponAura(GrantedSkillPoe2 skill) =>
        _weaponAura.Speed != 0 && skill.Spell is { } spell
            ? skill with { Spell = spell with { AttackMs = WeaponAuraTime(spell.AttackMs) } } : skill;


    private void RefreshWeaponEffects()
    {
        var main = WornType(Poe2Equipment.MainRow(_weaponSet));
        _weaponUtility = WeaponUtility(main);
        var off = OffHand;
        bool right = Poe2Equipment.IsSceptre(off);
        var item = right ? off : main;
        var previous = _weaponAura;
        _weaponAura = ReadWeaponAura(item, right ? Poe2StartingSkills.OffHandGrantedSkillId : Poe2StartingSkills.WeaponGrantedSkillId);
        _showAuraResistances |= Poe2Build.Is100 && _weaponAura.Resistance != null;
        if (_weaponAura != previous) _maliceNext.Clear();
    }

    private WeaponAura ReadWeaponAura(Poe2Items.ItemType? item, uint source)
    {
        if (item?.Grants is not { Levels: [var first, ..] } grant || first.Length < 5 || first[0] != 1
            || !(Poe2Equipment.IsSceptre(item) || grant.Id == "HeartOfIcePlayer")) return default;
        var gem = _gemTable.Gems.FirstOrDefault(g => g.Effect.Id == grant.Id && g.At(1)?.EffectsPerLevelRow == first[1]);
        if (gem?.At(1) is not { Combat: { Reservation: 0 } combat, StatSetRows: [var row, ..] }
            || row != first[2] || !gem.Effect.Is("Aura") || !gem.Effect.Is("Persistent")) return default;
        var stats = combat.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats;
        int Value(string key) => stats?.GetValueOrDefault(key, combat.Stat(key)) ?? combat.Stat(key);
        WeaponAura Resist(string element) => new(Resistance: $"base_{element}_damage_resistance_%",
            Resist: Value($"base_skill_buff_{element}_damage_resistance_%_to_apply"));
        return grant.Id switch
        {
            "DisciplinePlayer" => new(Shield: Value("base_skill_buff_total_maximum_energy_shield_+_to_apply")),
            "PurityOfFirePlayer" => Resist("fire"),
            "PurityOfIcePlayer" => Resist("cold"),
            "PurityOfLightningPlayer" => Resist("lightning"),
            "ImpurityPlayer" => Resist("chaos"),
            "TransiencePlayer" => new(Speed: Value("base_skill_aura_buff_skill_speed_+%_to_apply"),
                Recovery: Value("base_skill_aura_buff_cooldown_recovery_speed_+%_to_apply")),
            "MalicePlayer" => new(IntervalMs: Value("critical_chance_against_aura_apply_brittle_every_x_ms"),
                DurationMs: Value("base_skill_effect_duration"), Source: source),
            "HeartOfIcePlayer" => new(FreezeThreshold: Value("enemies_in_presence_freeze_threshold_+%_final"),
                ColdMin: combat.BaseMinimum, ColdMax: combat.BaseMaximum, Source: source),
            _ => default,
        };
    }

    // Keep the same presence radius as PresenceTick. Read positions on demand for
    // Ice so a normal chill can outlast the aura and a stronger slow always wins.
    private bool InWeaponPresence(int i, double now, (int X, int Y)? centre = null) => _playerLife > 0 && MonsterAlive(i)
        && !BossUntargetable(i, now) && Dist(MonsterPosition(i, now), centre ?? Walk.Cell(now)) <= AreaCells(40) + AreaSlack;

    private double WeaponChill(int i, double now)
    {
        if (_weaponAura.ColdMax <= 0 || !InWeaponPresence(i, now)) return 0;
        // Use the mean cold roll to estimate a continuous magnitude, never a damaging hit.
        double cold = (_weaponAura.ColdMin + (double)_weaponAura.ColdMax) / 2;
        return Poe2CombatRules.ChillEffect(cold, SpellMaximumLife(i)) / 100;
    }

    private double FreezeLimit(int i, double threshold, double now) =>
        _weaponAura.FreezeThreshold != 0 && InWeaponPresence(i, now)
            ? Math.Max(1, threshold * (1 + _weaponAura.FreezeThreshold / 100.0)) : threshold;

    // Only Malice needs timers. Time outside the aura cannot grant missed stacks.
    private readonly Dictionary<int, double> _maliceNext = [];
    private IEnumerable<byte[]> MaliceTick(double now)
    {
        if (_weaponAura.IntervalMs <= 0 || _weaponAura.DurationMs <= 0) yield break;
        double interval = _weaponAura.IntervalMs / 1000.0;
        var centre = Walk.Cell(now);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!InWeaponPresence(i, now, centre))
            {
                _maliceNext.Remove(i);
                continue;
            }
            if (!_maliceNext.TryGetValue(i, out var due))
            {
                _maliceNext[i] = now + interval;
                continue;
            }
            if (now < due) continue;
            int pulses = 1 + (int)Math.Floor((now - due) / interval);
            _maliceNext[i] = due + pulses * interval;
            int stacks = Math.Min(10, WeaponWeakness(i, now) + pulses);
            double until = Math.Max(now + _weaponAura.DurationMs / 1000.0, _weakness.GetValueOrDefault(i).Until);
            _weakness[i] = (until, stacks);
            foreach (var msg in ApplyBuff(MonsterId(i), "critical_weakness", until - now, now,
                _weaponAura.Source, values: [stacks * 100])) yield return msg;
        }
    }
}
