namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The buff that shows a target's Flammability (flammability_ignite_chance_buildup) and the short one that a heavy stun leaves when it ends (was_just_heavy_stunned).
/// Recorded on the official server, 28 Dec, 1.0.1: 6,375 messages of the first, on monsters and on the player, without a source, a skill or a time. Its stacks are
/// the chance to ignite in whole percent, rounded down and at least 1 (93 first fire hits against 20 x fire / threshold), sent anew under the same instance as hits
/// add to it and as each one's 8 s (4 on the player) end. The second comes as a heavy stun ends, by its time (16) or by the death of
/// the stunned (28), and lasts 0.2 s, without a source.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the client is told of both (env <c>Game_POE2_FLAMMABILITY_SHOWN</c>, on unless "0").</summary>
    public static bool FlammabilityShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FLAMMABILITY_SHOWN") != "0";

    /// <summary>Whether an ailment's buff names who inflicted it, a monster too, and no skill (env <c>Game_POE2_AILMENT_SOURCES</c>, on unless "0"). Recorded on
    /// the official server, 28 Dec, 1.0.1: so do shocked, ignited, poison, frozen and chilled, on monsters and on the player.</summary>
    public static bool AilmentSources { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_AILMENT_SOURCES") != "0";

    private static readonly HashSet<string> AilmentBuffs = ["shocked", "ignited", "poison", "frozen", "chilled"];

    private uint? _ailmentFrom;      // the monster whose hit is putting its ailments on the player

    // Taken at once: the messages are made while the monster is known.
    private List<byte[]> AilmentsFrom(int monster, double now)
    {
        _ailmentFrom = monster >= 0 ? MonsterId(monster) : null;
        try { return [.. AilmentsOnPlayer(now, monster)]; }
        finally { _ailmentFrom = null; }
    }

    private const string FlammabilityBuff = "flammability_ignite_chance_buildup", JustHeavyStunned = "was_just_heavy_stunned";
    private const double JustHeavyStunnedSeconds = 0.2;

    private readonly Dictionary<uint, double> _flammabilityDue = [];

    // `added`: a hit has just added to it; else only a buff that is there is brought up to date.
    private IEnumerable<byte[]> ShowFlammability(uint target, TimedModifiersPoe2 on, double now, bool added = false)
    {
        if (!FlammabilityShown || Buffs.Find(FlammabilityBuff) is not { } def) return [];
        bool shown = _buffs.TryGetValue((target, def.Row), out var had);
        if (!shown && !added) return [];
        double sum = on.Sum(now);
        if (sum <= 0) return RemoveBuff(target, FlammabilityBuff);
        if (on.NextEnd(now) is { } end && !(_flammabilityDue.TryGetValue(target, out double due) && due > now && due <= end))
        {
            _flammabilityDue[target] = end;
            Schedule(end, t =>
            {
                if (_flammabilityDue.GetValueOrDefault(target) == end) _flammabilityDue.Remove(target);
                return ShowFlammability(target, on, t);
            });
        }
        int stacks = Math.Max(1, (int)Math.Min(100, Math.Floor(sum + 1e-9)));
        return shown && had!.Stacks == stacks ? [] : ApplyBuff(target, FlammabilityBuff, double.PositiveInfinity, now, stacks: stacks, inPlace: true, sourceless: true);
    }

    private IEnumerable<byte[]> ShowJustHeavyStunned(int i, double now) =>
        FlammabilityShown ? ApplyBuff(MonsterId(i), JustHeavyStunned, JustHeavyStunnedSeconds, now, sourceless: true) : [];
}
