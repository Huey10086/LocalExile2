using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The pause between a boss's attacks (PORTING-POE2.md, "A boss lets his line end"). Neither the data nor the client names one; it is our
// choice (2026-12-27): no attack starts before the running clip is over, none whose voice line would stop the running one before that has
// ended, and a small random time comes on top.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a boss lets his voice line end before the next one (env <c>Game_POE2_BOSS_VOICE_PAUSE</c>, on unless "0"); without
    /// voice-lines.json nothing waits.</summary>
    public static bool BossVoicePauseDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_VOICE_PAUSE") != "0";

    /// <inheritdoc cref="BossVoicePauseDefault"/>
    public bool BossVoicePause { get; set; } = BossVoicePauseDefault;

    /// <summary>The lines' lengths.</summary>
    public Poe2VoiceLines VoiceLines { get; set; } = Poe2VoiceLines.Shared;

    /// <summary>User's choice, in no data: the most that is added at random (evenly spread from 0) to each pause between two attacks.</summary>
    public const double BossPauseRandomSeconds = 0.4;

    // Ours: he turns to her while he waits when he faces so far past her, and only if there is time for the step it takes.
    private const double WaitTurnDegrees = 45, WaitTurnSeconds = 0.6;

    private bool BossesPause => BossVoicePause && VoiceLines.Count > 0;

    // Ours: a line that plays less often than this (percent) is not waited for: Count Geonor speaks at one in six of two of his four blows,
    // and waiting for each took him more than half of his attacks. His attacks that may speak so still wait for a line that does play.
    private const int LikelyPercent = 50;

    /// <summary>The line an action of the i-th monster starts: by its skill, or by the clip of the action's sequence; without a sequence by
    /// any clip the skill's key may play.</summary>
    internal Poe2VoiceLines.Line? VoiceOf(int i, string? effect, ushort? sequence = null)
    {
        if (VoiceLines.Count == 0) return null;
        string variety = _monsters[i].VarietyId;
        string? key = BossSkillData(i, effect ?? "") is { } skill ? KeyOfSkill(i, skill) ?? DefaultMeleeKey : null;
        if (key is not null && sequence is { } n && AnimationClips.Played(Stanced(i, key), key, n, _monsters[i].Object.Model, 1) is { } played)
            return VoiceLines.Of(variety, effect, [played.Clip]);
        return VoiceLines.Of(variety, effect, key is null ? [] : AnimationClips.ClipNames(Stanced(i, key), key));
    }

    // The client starts the line, unless a stronger one runs: that one goes on.
    private void Speaks(int i, string action, Poe2VoiceLines.Line? line, double now, ushort? sequence = null, double waited = 0)
    {
        if (line is null || !_bosses.TryGetValue(i, out var b)) return;
        double from = now + line.From / 1000.0;
        bool refused = from < b.SpeaksUntil && line.Priority < b.SpeaksPriority;
        BossVoiceLog?.Invoke(FormattableString.Invariant($"boss-voice 0x{MonsterId(i):x} {action} seq={(sequence is { } n ? $"{n}" : "-")} ")
            + FormattableString.Invariant($"line={line.Name} from={line.From} length={line.Longest} chance={line.Chance} wait={waited * 1000:0}{(refused ? " refused=1" : "")}"));
        if (refused || line.Chance < LikelyPercent) return;
        (b.SpeaksUntil, b.SpeaksPriority) = (from + line.Longest / 1000.0, line.Priority);
        b.HeldBack.Clear();
    }

    /// <summary>For the lab: a line of text as a boss's action with a voice line begins (the longest line it may play; the wait, in ms, is the
    /// random rest and the time since an attack was first held back), and one the first time a running line holds an attack back.</summary>
    public Action<string>? BossVoiceLog { get; set; }

    /// <summary>For the lab: a line of text for each action a boss picks: his phase, life, distance, what he took and what he could have taken.</summary>
    public Action<string>? BossChoiceLog { get; set; }

    /// <summary>An action of his that is no attack (an intro, a change of phase) starts its line at once: it waits for none.</summary>
    internal void BossSpeaks(int i, string effect, double now) => Speaks(i, effect, VoiceOf(i, effect), now);

    // Whether the move's own line would stop the running one. (One of a lower priority is refused, so its attack is as good as a silent one.)
    private bool StopsHisLine(int i, BossState b, BossMovePoe2 move, double now)
    {
        if (!BossesPause || b.Script.NeverWaits || now >= b.SpeaksUntil + b.Rest || VoiceOf(i, move.Effect) is not { } line || line.Priority < b.SpeaksPriority
            || now + line.From / 1000.0 >= b.SpeaksUntil + b.Rest) return false;
        if (double.IsNaN(b.HeldSince)) b.HeldSince = now;
        if (b.HeldBack.Add(move))
            BossVoiceLog?.Invoke(FormattableString.Invariant(
                $"boss-voice-held 0x{MonsterId(i):x} {move.Effect ?? move.Name} left={(b.SpeaksUntil + b.Rest - now) * 1000:0}"));
        return true;
    }

    // What the pause added before the attack that starts now.
    private static double Waited(BossState b, double now)
    {
        double waited = b.Rest + (double.IsNaN(b.HeldSince) ? 0 : now - b.HeldSince);
        b.HeldSince = double.NaN;
        return waited;
    }

    // Once after each attack, when its time is over: how long he rests.
    private void Rests(BossState b, double over)
    {
        if (!b.Rested) return;
        b.Rested = false;
        b.Rest = b.Script.Rest?.Invoke(_random) ?? _random.NextDouble() * BossPauseRandomSeconds;
        b.RestsUntil = over + b.Rest;
    }

    // He faces past her and has the time to turn.
    private bool TurnsWhileWaiting(int i, BossState b, (int X, int Y) at, (int X, int Y) player, double now)
    {
        if (!BossesPause || b.Script.NeverWaits || b.Script.KeepsHeading || Math.Max(b.RestsUntil, b.SpeaksUntil) - now < WaitTurnSeconds || at == player
            || _monsterStates[i] is not { Walk.Walking: false, Facing: { } facing }) return false;
        double off = Math.Abs(Math.IEEERemainder(Math.Atan2(player.Y - at.Y, player.X - at.X) - facing, 2 * Math.PI));
        return off * 180 / Math.PI > WaitTurnDegrees;
    }
}
