using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Forged in Flame: "Each time you use a Slam Skill, expend 1 Forged in Flame to Gain 25% of damage as Extra Fire Damage for that
// Slam. Maximum of 10 stacks." (KeywordPopups ForgedInFlame, BuffDefinitions row 3347). The client looks for a stack when it makes
// a slam's action (0x141d7ed9b, current_forged_in_flame) and marks the action. No row has a duration: the stacks stay until they
// are spent (inferred). Stunforged grants them; the Molten Forge's own are not built.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The most stacks, and what one gives a slam of its damage as extra fire, percent.</summary>
    public const int ForgedInFlameMost = 10, ForgedInFlameGain = 25;

    private const string ForgedInFlameBuff = "forged_in_flame";

    private int _forgedInFlame;

    /// <summary>The player's stacks of Forged in Flame.</summary>
    public int ForgedInFlame { get { lock (_lock) return _forgedInFlame; } }

    private IEnumerable<byte[]> SetForgedInFlame(int stacks, double now)
    {
        stacks = Math.Clamp(stacks, 0, ForgedInFlameMost);
        if (stacks == _forgedInFlame) return [];
        _forgedInFlame = stacks;
        return stacks == 0 ? RemoveBuff(PlayerId, ForgedInFlameBuff) : ApplyBuff(PlayerId, ForgedInFlameBuff, double.PositiveInfinity, now, stacks: stacks);
    }

    // A use of `gem` begins: what it gains as fire, a stack spent for a slam.
    private int SpendForgedInFlame(Poe2Gems.Gem gem, double now)
    {
        if (_forgedInFlame == 0 || !gem.Effect.Is("Slam")) return 0;
        _stormMessages.AddRange(SetForgedInFlame(_forgedInFlame - 1, now));
        return ForgedInFlameGain;
    }

    // ---- Stunforged: "Targets grant Forged in Flame when Heavily Stunned by Supported Skills, or when Hit by Strikes while Heavily
    // Stunned by Supported Skills. Each Target can grant Forged in Flame this way no more than once per different Strike every {0}
    // seconds" ----

    // What each monster a supported strike stunned heavily grants, how often, and when it last did for each strike.
    private sealed record Anvil(int Grants, double Cooldown)
    {
        public Dictionary<uint, double> Granted { get; } = [];
    }

    private readonly Dictionary<int, Anvil> _anvils = [];

    private IEnumerable<byte[]> StunforgedStun(int i, uint skill, double now)
    {
        var m = GemModifiers(skill);
        int grants = m.Stat(_monsters[i].Object.Rarity switch
        {
            MonsterRarity.Unique => "support_stunforged_gain_X_forged_in_flame_on_striking_unique_anvil_enemy",
            MonsterRarity.Rare => "support_stunforged_gain_X_forged_in_flame_on_striking_rare_anvil_enemy",
            _ => "support_stunforged_gain_X_forged_in_flame_on_striking_anvil_enemy",
        });
        if (grants <= 0) return [];
        _anvils[i] = new(grants, m.Stat("support_stunforged_forged_in_flame_base_gain_cooldown_ms") / 1000.0);
        return StunforgedGrant(i, skill, now);
    }

    // A strike of the player's hit the i-th monster.
    private IEnumerable<byte[]> StunforgedStrike(int i, AttackUse use, double now) =>
        use.Actor is null && _anvils.ContainsKey(i) && use.Gem.Effect.Is("Strike") ? StunforgedGrant(i, use.SkillId, now) : [];

    private IEnumerable<byte[]> StunforgedGrant(int i, uint strike, double now)
    {
        var anvil = _anvils[i];
        if (!MonsterAlive(i) || !PoiseOf(i).HeavyStunned(now)) { _anvils.Remove(i); return []; }
        if (anvil.Granted.TryGetValue(strike, out double last) && now < last + anvil.Cooldown) return [];
        anvil.Granted[strike] = now;
        return SetForgedInFlame(_forgedInFlame + anvil.Grants, now);
    }
}
