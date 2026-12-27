using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class SkillModifiers
{
    internal int TremorOne, TremorTwo, TremorThree;
    internal int ComboDecay, ChargeOnCombo;
    internal int DetonationIncrease, ReloadIncrease;
    internal int CryRagePerFive, ConserveExert;
    internal int ChargedEvery, ChargedLightning, ChargedRefund;

    internal bool ApplyRhythmSupport(string stat, int value)
    {
        switch (stat)
        {
            case "support_slam_chance_for_one_additional_aftershock_%": TremorOne += value; return true;
            case "support_slam_chance_for_two_additional_aftershocks_%": TremorTwo += value; return true;
            case "support_slam_chance_for_three_additional_aftershocks_%": TremorThree += value; return true;
            case "combo_falloff_speed_+%": ComboDecay += value; return true;
            case "chance_%_to_gain_a_power_charge_per_combo_spent": ChargeOnCombo += value; return true;
            case "skill_detonation_time_+%": DetonationIncrease += value; return true;
            case "reload_speed_+%": ReloadIncrease += value; return true;
            case "warcry_grant_X_rage_per_5_power": CryRagePerFive += value; return true;
            case "chance_for_exerted_attacks_to_not_reduce_count_%": ConserveExert += value; return true;
            case "support_charged_shots_applies_every_X_shots": ChargedEvery = Math.Max(ChargedEvery, value); return true;
            case "support_charged_shots_%_damage_to_gain_as_lightning": ChargedLightning += value; return true;
            case "support_charged_shots_recover_%_mana_cost_on_use": ChargedRefund += value; return true;
            default: return false;
        }
    }

    internal double EffectiveReload => Math.Max(.01, ReloadSpeed * (1 + ReloadIncrease / 100d));
}

public sealed partial class InstanceSessionPoe2
{
    private int _keepEmpower, _keepCry, _keepChaos;

    // The payment gate runs once per accepted attack. A multi-projectile volley shares this snapshot.
    private void PaidShot(uint id, int manaBefore, SkillModifiers? mods, ref byte[][] sent)
    {
        if (mods is not { ChargedEvery: > 0 } || GemOf(id) is not { } g || !g.Gem.Is("Attack")) return;
        var clock = ClockFor(id, g.Gem.Row);
        clock.Charged = ++clock.Shots >= mods.ChargedEvery;
        if (!clock.Charged) return;
        clock.Shots = 0;
        int refund = Math.Max(0, manaBefore - _playerMana) * Math.Clamp(mods.ChargedRefund, 0, 100) / 100;
        if (refund == 0) return;
        _playerMana = Math.Min(_maximumMana, _playerMana + refund);
        sent = [.. sent, InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool)];
    }

    private int AftershockCount(AttackUse slam)
    {
        int count = Roll(slam.AftershockChance) ? 1 : 0;
        if (slam.Gem.Is("Slam"))
        {
            // Tremors makes three independent rolls, including when the slam has no native proc.
            if (Roll(slam.Modifiers.TremorOne)) count++;
            if (Roll(slam.Modifiers.TremorTwo)) count += 2;
            if (Roll(slam.Modifiers.TremorThree)) count += 3;
        }
        return count;
    }
}
