using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The fuel of Incinerate (1.0): "Gain fuel by spending Mana on any Skill, then use the accumulated fuel… Cannot gain fuel
/// while using this skill" (ActiveSkills). In milliseconds of use, by the skill's own stat texts: at most
/// incinerate_maximum_fuel (5000), incinerate_fuel_gain_per_mana_spent (7) for each point of mana spent, and no use below
/// incinerate_minimum_fuel_to_use (1000). It starts at 0 and burns 1000 a second (the client's channel,
/// <c>0x141e2c580</c>, with the constant <c>0x143bd72b8</c>); at 0 the channel ends. That is the channel action's own frame
/// update, so nothing burns while another action, a stun or a freeze has replaced it, nor while the client is paused.
/// PORTING-POE2.md, "Incinerate's fuel".
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether Incinerate needs its fuel: env <c>Game_POE2_INCINERATE_FUEL</c>, on unless "0" (then it is
    /// free on the server, and the client, which is told of no fuel, does not use it).</summary>
    public static bool FuelEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_INCINERATE_FUEL") != "0";

    private const double FuelPerSecond = 1000;

    internal readonly Dictionary<uint, double> _fuel = [];
    private (uint SkillId, double From)? _fuelBurn;   // the channel that burns, and since when
    private uint? _fuelCut;                           // the skill whose burn an interruption ended, its amount not sent yet
    internal bool _fuelHolderSent;
    private object? _fuelSkillsSeen;                  // the skill list the client's entries are for

    // The fuel a skill's gem may hold, needs for a use, and gains per point of mana; null: a skill without fuel.
    internal (int Maximum, int Minimum, int PerMana)? FuelOf(uint skillId)
    {
        if (!FuelEnabled || GemOf(skillId) is not { } g) return null;
        if (g.Gem.Effect.Sets?.FirstOrDefault()?.Stats.GetValueOrDefault("incinerate_maximum_fuel") is not > 0) return null;
        return Poe2Spells.Resolve(g.Gem, g.Level) is { } def
            ? (def.First.Stat("incinerate_maximum_fuel"), def.First.Stat("incinerate_minimum_fuel_to_use"), def.First.Stat("incinerate_fuel_gain_per_mana_spent"))
            : null;
    }

    internal IEnumerable<uint> FuelSkills() => (_player.Skills ?? []).Select(s => s.Id).Where(id => FuelOf(id) is not null);

    /// <summary>The fuel a skill holds (tests).</summary>
    public int SkillFuel(uint skillId) { lock (_lock) return (int)_fuel.GetValueOrDefault(skillId); }

    private bool LacksFuel(uint skillId) => FuelOf(skillId) is { } f && _fuel.GetValueOrDefault(skillId) < Math.Max(1, f.Minimum);

    // Whether a use of a skill with fuel starts its channel: the press, or the hold going on after an interruption.
    private bool StartsFuelChannel(uint skillId) => _fuelBurn?.SkillId != skillId && FuelOf(skillId) is not null;

    private void BeginFuelBurn(uint skillId, double start)
    {
        if (FuelOf(skillId) is not null) _fuelBurn = (skillId, start);
    }

    // Mana spent on a skill, by the player or a copy of it: fuel for the skills that hold it, but not while one burns.
    private byte[][] GainFuel(int mana)
    {
        if (mana <= 0 || _fuelBurn is not null) return [];
        var skills = FuelSkills().ToArray();
        if (skills.Length == 0) return [];
        foreach (uint id in skills)
        {
            var f = FuelOf(id)!.Value;
            _fuel[id] = Math.Min(f.Maximum, _fuel.GetValueOrDefault(id) + mana * f.PerMana);
        }
        return _fuelHolderSent ? [FuelMessage(skills)] : [];
    }

    internal byte[] FuelMessage(IEnumerable<uint> skills) =>
        InstanceTasksPoe2.SetFuel(PlayerId, [.. skills.Select(id => (id, (int)_fuel.GetValueOrDefault(id)))]);

    // The holder once the player has such a skill, the amounts again when its skills change (the client's new entries are
    // at 0), and the burn of the channel in progress.
    private IEnumerable<byte[]> FuelTick(double now)
    {
        if (!ReferenceEquals(_fuelSkillsSeen, _player.Skills))
        {
            _fuelSkillsSeen = _player.Skills;
            var skills = FuelSkills().ToArray();
            foreach (uint gone in _fuel.Keys.Except(skills).ToArray()) _fuel.Remove(gone);   // the gem taken out
            if (skills.Length > 0)
            {
                if (!_fuelHolderSent) yield return InstanceTasksPoe2.AddFuel(PlayerId);
                _fuelHolderSent = true;
                yield return FuelMessage(skills);
            }
        }
        if (_fuelCut is uint cut)
        {
            _fuelCut = null;
            yield return FuelMessage([cut]);
        }
        if (_fuelBurn is not { } burn) yield break;
        BurnFuel(now);
        if (_fuel.GetValueOrDefault(burn.SkillId) <= 0 && _held?.SkillId == burn.SkillId)
        {
            _held = null;
            foreach (var m in ReleaseRegistered(now)) yield return m;
        }
        // Let go, or given up for another action.
        else if (_held?.SkillId != burn.SkillId) foreach (var m in EndFuelBurn(now)) yield return m;
    }

    // The client's channel is gone: another action of the player replaced it (its 0x1c8), or a stun or a freeze cut it. The
    // hold may go on after that, as a new channel (StartsFuelChannel).
    private void CutFuelChannel(double now)
    {
        if (_fuelBurn is not { } burn) return;
        BurnFuel(now);
        (_fuelBurn, _fuelCut) = (null, burn.SkillId);
        if (_spellChannel?.SkillId == burn.SkillId) _spellChannel = null;   // the next cast sends the action again
    }

    private void BurnFuel(double now)
    {
        if (_fuelBurn is not { } burn || now <= burn.From) return;
        _fuel[burn.SkillId] = Math.Max(0, _fuel.GetValueOrDefault(burn.SkillId) - (now - burn.From) * FuelPerSecond);
        _fuelBurn = burn with { From = now };
    }

    private byte[][] EndFuelBurn(double now)
    {
        if (_fuelBurn is not { } burn) return [];
        BurnFuel(now);
        _fuelBurn = null;
        return [FuelMessage([burn.SkillId])];
    }
}
