using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Puppet Master (KeywordPopups): "a stacking Buff which grants: 10% increased Skill Speed with Command Skills, 10% reduced Movement
/// Speed Penalty with Command Skills, Minions deal 10% increased damage with Command Skills, Minions have 2% increased Movement Speed,
/// Minions have 3% increased Skill Speed. Each stack has an independent duration of 8 seconds. Maximum 5 stacks." The movement
/// penalty is the client's own walk, which the server follows.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const int PuppetCommandSpeed = 10, PuppetCommandDamage = 10, PuppetMoveSpeed = 2, PuppetSkillSpeed = 3, PuppetLimit = 5;
    public const double PuppetSeconds = 8;
    private const string PuppetBuff = "puppet_master",
        PuppetOnRevive = "surpassing_chance_%_to_gain_1_puppeteer_stack_when_one_of_your_minions_is_revived",
        PuppetOnCommand = "surpassing_chance_%_to_gain_1_puppeteer_stack_on_using_command_skill";

    private readonly List<double> _puppets = [];   // when each stack ends

    /// <summary>The stacks of Puppet Master at a time.</summary>
    public int PuppetStacks(double now) { lock (_lock) return PuppetsNow(now); }

    internal int PuppetsNow(double now) => _puppets.Count(until => now < until);

    private int PassiveStat(string stat) => Poe2PassiveStats.Enabled ? PassiveStatBag().GetValueOrDefault(stat) : 0;

    // What a stack's percentage is worth now: every stack, with "{0}% increased Effect of Puppet Master".
    private double Puppet(int each, double now) => _puppets.Count == 0 ? 0 : PuppetsNow(now) * each * Math.Max(0, 1 + PassiveStat("puppet_master_effect_+%") / 100.0);

    // "{0}% Surpassing Chance": each whole hundred is a stack for certain, the rest is the chance of one more.
    internal IEnumerable<byte[]> GainPuppets(int chance, double now)
    {
        if (chance <= 0) return [];
        int gained = chance / 100 + (_random.Next(100) < chance % 100 ? 1 : 0);
        if (gained == 0) return [];
        _puppets.RemoveAll(until => until <= now);
        double seconds = PuppetSeconds * Math.Max(0, 1 + PassiveStat("puppet_master_duration_+%") / 100.0);
        int limit = Math.Max(0, PuppetLimit + PassiveStat("max_puppet_master_stacks_+"));
        for (; gained > 0; gained--) _puppets.Add(now + seconds);
        while (_puppets.Count > limit) _puppets.RemoveAt(0);
        return ShowPuppets(now);
    }

    // The buff with its count until the first stack ends, then again with those that are left.
    private List<byte[]> ShowPuppets(double now)
    {
        int stacks = PuppetsNow(now);
        if (stacks == 0) return [.. HideBuff(PlayerId, PuppetBuff, now)];
        double[] each = [Puppet(PuppetCommandDamage, now), Puppet(PuppetCommandSpeed, now), -Puppet(10, now), Puppet(PuppetMoveSpeed, now), Puppet(PuppetSkillSpeed, now)];
        double next = _puppets.Where(until => until > now).Min();
        if (!_puppetsHeld) Schedule(next, then => !_puppetsHeld && _puppets.Count > 0 && _puppets.RemoveAll(until => until <= then) > 0 ? ShowPuppets(then) : []);
        return [.. ApplyBuff(PlayerId, PuppetBuff, _puppets.Max() - now + (_puppetsHeld ? HeldPuppetSeconds : 0), now, stacks: stacks, values: [.. each.Select(v => (int)v)])];
    }

    private bool _puppetsHeld;
    private double _puppetsHeldAt;

    /// <summary>What the client is told a held Puppet Master lasts beyond its own time (seconds; ours: longer than an Archon does; the
    /// true time follows when the Archon ends).</summary>
    public const double HeldPuppetSeconds = 120;

    // "Puppet Master does not expire while you have Archon of Undeath". Ours: its time stands still, and runs on afterwards.
    private List<byte[]> HoldPuppets(double now)
    {
        bool held = _archon?.Buff == UndeathArchon && PassiveStat("puppet_master_does_not_expire_while_you_have_archon_of_undeath") > 0;
        if (!held && !_puppetsHeld) return [];
        if (_puppetsHeld) for (int k = 0; k < _puppets.Count; k++) _puppets[k] += Math.Max(0, now - _puppetsHeldAt);
        _puppetsHeldAt = now;
        if (held == _puppetsHeld) return [];
        _puppetsHeld = held;
        _puppets.RemoveAll(until => until <= now);
        return _puppets.Count > 0 ? ShowPuppets(now) : [];
    }

    // One of the minions came back: the passives' chance and those of the supports of the skills that are active.
    private IEnumerable<byte[]> PuppetsOnRevive(double now) => GainPuppets(PassiveStat(PuppetOnRevive)
        + _activePersistent.Values.Select(a => a.SkillId).Distinct().Sum(id => GemModifiers(id).Stat("support_puppet_master_" + PuppetOnRevive)), now);
}
