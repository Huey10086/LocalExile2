using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Which part of an ACT `then` chain a monster's action plays (Poe2AnimationClips.ThenNextPart): a swing that starts within 0.6 s of the
/// last one's end goes on with the next part, which has its own length, contact and way (Yama's second swing steps 8 cells ahead).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a skill whose GrantedEffects row names no Animation is timed and moved by the clip its action class asks for (env
    /// <c>Game_POE2_ASKED_CLIP</c>, on unless "0"; Poe2AnimationClips.AskedKey). Recorded: Jamanra's 0x10e, a cast time of 1 s, played
    /// SpellAreaOfEffect's 5.27 s; the server was four seconds ahead of the client from there on.</summary>
    public static bool AskedClips { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ASKED_CLIP") != "0";

    // The key a skill without one of its own plays; null when not known or its class moves the monster itself.
    private string? AskedKeyOf(int i, int effect, bool carries) =>
        AskedClips && !carries && Poe2AnimationClips.Enabled && _monsters[i].Variety is { } v && AnimationClips.AskedKey(v.Id, effect) is { } key
            && AnimationClips.PlayedKey(Stanced(i, key), key) is not null ? key : null;

    private string? KeyOfMove(int i, MonsterMove move) => move.Animation ?? AskedKeyOf(i, move.Row, move.CarriesItself);

    private string? KeyOfSkill(int i, Poe2Bosses.Skill skill, bool carries = false) =>
        skill.Active == DriveByCharge ? "ChargeStart" : skill.Played ?? AskedKeyOf(i, skill.Effect, carries || skill.Active is "table_charge" or "shield_charge");

    /// <summary>The chain of a monster's last action that was one: how many parts it has, the part that comes next, until when, and the
    /// action's sequence.</summary>
    private readonly record struct ClipChain(int Parts, int Next, double Until, ushort Sequence);

    // The key of the part the i-th monster's action plays that starts now with the sequence of its state (SwingSequence), which is counted;
    // ChainEnds says when it is over.
    private string? TakeChainPart(int i, string? key, double now)
    {
        if (key is null || !Poe2AnimationClips.Enabled || _monsters[i].Variety is not { } v || AnimationClips.ChainParts(Stanced(i, key), key) is not (> 1 and var parts)) return key;
        var s = _monsterStates[i];
        int part = s.Chain.Parts == parts && now < s.Chain.Until ? s.Chain.Next : 0;
        s.Chain = new(parts, (part + 1) % parts, double.PositiveInfinity, s.SwingSequence);
        return AnimationClips.ChainKey(Stanced(i, key), key, part);
    }

    // The key of the part it would play if it started now.
    private string? NextChainPart(int i, string? key)
    {
        if (key is null || !Poe2AnimationClips.Enabled || _monsters[i].Variety is not { } v || i >= _monsterStates.Length
            || _monsterStates[i].Chain is not { Parts: > 1, Next: > 0 } chain || observationTime >= chain.Until || AnimationClips.ChainParts(Stanced(i, key), key) != chain.Parts) return key;
        return AnimationClips.ChainKey(Stanced(i, key), key, chain.Next);
    }

    // A stun's own animation takes over from the i-th monster's action.
    private void ChainCut(int i, double now)
    {
        var s = _monsterStates[i];
        s.Chain = s.Chain with { Until = Math.Min(s.Chain.Until, now + Poe2AnimationClips.ChainSeconds), Sequence = NoActionSequence };
    }

    // The i-th monster's action in progress ends then on the client; nothing when it is no part of a chain.
    private void ChainEnds(int i, double end)
    {
        var s = _monsterStates[i];
        if (s.Chain.Parts > 1 && s.Chain.Sequence == s.SwingSequence) s.Chain = s.Chain with { Until = end + Poe2AnimationClips.ChainSeconds };
    }
}
