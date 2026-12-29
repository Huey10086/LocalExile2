using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Honourbound Blade (ascendancy node Honourbound): "Generate Valour in combat to become Honourbound, causing your Strikes to consume Valour to
/// launch forward Waves of Justice."
/// <list type="bullet">
/// <item>Valour from the node: 4 every 2 seconds with a Rare or Unique monster in the Presence, 4 per 10 Glory consumed (each full ten of one
/// use: inferred).</item>
/// <item>At the most Valour (triggered_on_reaching_max_valour) the player is Honourbound: he gains no Valour (skill_cannot_gain_valour_while_honourbound)
/// and each Strike takes 5 (honourbound_blade_consumes_X_valour_per_attack), until none is left.</item>
/// <item>The wave is HonourboundBladeShockwavePlayer: an attack of the gem's level in a cone of 5 metres, its tip drawn back by 40 %, at most one in
/// 0.25 s. Its angle is a parameter of the client's action (0x1416cb0ed) that is not found: the server's usual cone (inferred).</item>
/// <item>Oathsworn: "When you become Honourbound, gain a random non-damaging Shrine buff": the shrines The Hammer of Faith picks from, each as
/// likely (inferred).</item>
/// </list>
/// The wave is not drawn: its action asks for the height of the ground (0x142008cf8), which the server does not have.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string HonourboundEffect = "HonourboundBladeEmpowermentPlayer", JusticeEffect = "HonourboundBladeShockwavePlayer", HonourboundBuff = "is_honourbound";
    private const int JusticeSkill = 2;
    private bool _honourbound;
    private double _nextPresenceValour = double.NaN;

    /// <summary>Whether the player is Honourbound.</summary>
    public bool Honourbound { get { lock (_lock) return _honourbound; } }

    private IEnumerable<byte[]> PresenceValourTick(Dictionary<string, int> s, double now)
    {
        if (S(s, "gain_X_valour_every_2_seconds_while_rare_unique_monster_in_presence") is not (> 0 and var each)) { _nextPresenceValour = double.NaN; return []; }
        if (double.IsNaN(_nextPresenceValour)) _nextPresenceValour = now + 2;
        if (now < _nextPresenceValour) return [];
        _nextPresenceValour += 2;
        return EnemiesInPresence(now).Any(MonsterRareOrUnique) ? GainValour(each, now) : [];
    }

    private void ValourOfGlory(int consumed, double now)
    {
        if (Poe2PassiveStats.Enabled && S(PassiveStatBag(), "gain_X_valour_per_10_glory_consumed") is > 0 and var each && consumed >= 10)
            _stormMessages.AddRange(GainValour(consumed / 10 * each, now));
    }

    // After a gain.
    private IEnumerable<byte[]> BecomeHonourbound(double now)
    {
        if (_honourbound || _valour < MaximumValour || SocketedSkill(HonourboundEffect) is not uint skill) return [];
        _honourbound = true;
        List<byte[]> sent = [.. ApplyBuff(PlayerId, HonourboundBuff, double.PositiveInfinity, now, skill)];
        if (S(PassiveStatBag(), "honourbound_blade_gain_shrine_buff_for_x_seconds_when_honourbound") is > 0 and var seconds)
        {
            sent.AddRange(GainRandomShrine(seconds, now));
            ForgetCombatStats();
            sent.AddRange(BuiltUpChanged(now));
        }
        return sent;
    }

    private IEnumerable<byte[]> ValourLost()
    {
        _valour = 0;
        ForgetCombatStats();
        List<byte[]> sent = [.. RemoveBuff(PlayerId, ValourBuff)];
        if (_honourbound) sent.AddRange(RemoveBuff(PlayerId, HonourboundBuff));
        _honourbound = false;
        return sent;
    }

    private (uint Skill, ushort Sequence)? _justStrike;

    // A strike of the player's reaches its contact, whether it hits or not: Valour is consumed "per attack".
    private void StrikeHonourbound(AttackUse strike, (int X, int Y) player, (int X, int Y) centre, double now)
    {
        if (!_honourbound || strike.Actor is not null || !strike.Gem.Is("Strike") || strike.Gem.Effect.Is("Triggered") || _justStrike == (strike.SkillId, strike.Sequence)
            || SocketedSkill(HonourboundEffect) is not uint skill || GemOf(skill) is not { } g) return;
        _justStrike = (strike.SkillId, strike.Sequence);
        var wave = _gemTable?.Triggered(JusticeEffect) is { } gem ? TriggeredUse(skill, gem, now) : null;
        _valour = Math.Max(0, _valour - g.Gem.Effect.Stat(g.Gem.At(g.Level)?.Combat, 0, "honourbound_blade_consumes_X_valour_per_attack"));
        _valourGainedAt = now;                                               // "not gained or consumed Valour in the last 20 seconds"
        ForgetCombatStats();
        _stormMessages.AddRange(_valour > 0 ? ApplyBuff(PlayerId, ValourBuff, ValourSeconds, now, stacks: _valour) : ValourLost());
        if (wave is null || !_skillCooldowns.TrySpend(skill | JusticeSkill << 12, SkillCooldownPoe2.Of(wave.Combat, wave.Modifiers, PlayerCooldownRecovery()), now)) return;
        (double X, double Y) way = centre == player ? strike.Aim : (centre.X - player.X, centre.Y - player.Y);
        double far = Math.Sqrt(way.X * way.X + way.Y * way.Y), length = SetRadius(wave, 0), back = length * wave.Value(0, "active_skill_cone_pullback_%") / 100;
        way = far <= 0 ? (1, 0) : (way.X / far, way.Y / far);
        Schedule(now, t =>
        {
            var (min, max) = wave.Damage(0);
            return [.. MonstersInCone((player.X - way.X * back, player.Y - way.Y * back), way, length + back, AttackFollowUpsPoe2.ConeDegrees / 2, t)
                .Where(i => { var c = MonsterCell(i, t); return (c.X - player.X) * way.X + (c.Y - player.Y) * way.Y >= -AreaSlack; })
                .SelectMany(i => HitMonster(i, min, max, 0, player, melee: true, t, wave, 0))];
        });
    }
}
