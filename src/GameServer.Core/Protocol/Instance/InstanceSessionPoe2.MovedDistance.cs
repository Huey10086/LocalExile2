using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// What a support asks of one use as a whole. How far the player moved: Momentum ("After moving at least 2 metres during a single use of a Supported
// Skill, the rest of that use deals 40% more Damage") and Hit and Run ("Supported Skills become usable after you have moved 10
// metres", "become unusable again after use").
// And what the channel before it leaves to it: Overchannel.
public sealed partial class InstanceSessionPoe2
{
    // ---- Momentum ----

    private const string MomentumDistance = "support_momentum_distance_travelled_to_gain_momentum";

    // The way during one use: DirectionWalk.Moved when its action started, and when it ended (null: not yet). A channel is one
    // use until it is let go.
    internal sealed class UseWay(uint skillId)
    {
        public uint SkillId => skillId;
        public double? From { get; set; }
        public double? Ended { get; set; }
        // What it deals more by the Overchannel of the channel before it.
        public int More { get; init; }
        public double Length(double moved) => From is { } from ? (Ended ?? moved) - from : 0;
    }

    private UseWay? _useWay;    // the last use's
    private UseWay? _hitWay;    // that of the hit being worked out

    private UseWay? WayOf(uint skillId) => _useWay is { } way && way.SkillId == skillId ? way : null;

    internal double MovedBy(double now) { Walk.Cell(now); return Walk.Moved; }

    private bool Channels(uint skillId) => _channel is { Until: null } on && on.Skill == skillId;

    // A use of the skill begins: its way, null without Momentum. The last use's ends. A channel is one use, but it may have begun in this moment, before its
    // attack is made (Shield Charge).
    private UseWay? OpenUseWay(uint skillId, double now)
    {
        if (Channels(skillId) && (_channel?.From < now || WayOf(skillId) is { Ended: null })) return WayOf(skillId);
        if (_useWay is { } last) last.Ended ??= MovedBy(now);
        int more = TakeOverchannel(skillId, now);
        return _useWay = more != 0 || GemModifiers(skillId).Stat(MomentumDistance) > 0 ? new(skillId) { More = more } : null;
    }

    // Its action's start and time.
    private void StartUseWay(uint skillId, double start, double seconds, double now)
    {
        var way = WayOf(skillId) is { From: null } opened ? opened : OpenUseWay(skillId, now);
        if (way is null || way.From is not null) return;
        if (start <= now) way.From = MovedBy(now);
        else ScheduleAction(start, t => way.From ??= MovedBy(t));
        ScheduleAction(start + seconds, t => { if (!Channels(skillId) && WayOf(skillId) == way) EndUseWay(skillId, t); });
    }

    // A Shield Charge that was let go runs on to its end: that is still its use.
    private void EndUseWay(uint skillId, double now) { if (_charging?.Use.SkillId != skillId && WayOf(skillId) is { } way) way.Ended ??= MovedBy(now); }

    // Momentum: "Teleportation does not count towards the distance travelled." These two "teleport to" those they strike, by their own texts; the jumps of
    // the others (Leap Slam) are travelled.
    private bool Teleports(uint skillId) => GemOf(skillId)?.Gem.Effect.Id is FlickerStrike or EviscerateEffect;

    // An attack takes the player along: that is part of its use.
    private void CarryPlayer(UseWay? way, (int X, int Y) to, double now)
    {
        double before = MovedBy(now);
        SetDown(to, now);
        if (way is not null && Teleports(way.SkillId)) { if (way.Ended is null) way.From += Walk.Moved - before; }
        else if (way?.Ended is { } ended) way.Ended = ended + Walk.Moved - before;
    }

    private T WithWay<T>(UseWay? way, Func<T> hit)
    {
        var outer = _hitWay;
        _hitWay = way ?? outer;
        try { return hit(); }
        finally { _hitWay = outer; }
    }

    // The distance is counted as the client counts Hit and Run's, a tenth of a metre a cell (inferred: the client never reads
    // Momentum's stat, the server alone decides it).
    private bool HasMomentum(SkillModifiers m, uint skillId, double now) => m.Stat(MomentumDistance) is > 0 and var least
        && (_hitWay ?? WayOf(skillId))?.Length(MovedBy(now)) >= least;

    // ---- Overchannel ----

    private const string OverchannelAfter = "support_overflowing_channel_become_prepared_after_X_ms_of_channel_time", OverchannelMore = "support_overflowing_channel_damage_+%_final",
        OverchannelBuff = "overflowing_channel_support";

    private (uint Skill, int More)? _overchannel;

    // The skill's channel has gone on for the 1.5 s (0x141d827b0: once its time is past them, for the rest of it).
    private bool Overchannelled(SkillModifiers m, uint skillId, double now) =>
        m.Stat(OverchannelAfter) is > 0 and var ms && _channel is { } c && c.Skill == skillId && (c.Until ?? now) - c.From > ms / 1000.0;

    // Buff overflowing_channel_support: "The Skill you are currently Channelling and the next Skill you use deal more damage." No row
    // gives it a time, so it stays until that next use (inferred: the support's description says "immediately after").
    private void OverchannelTick(double now)
    {
        if (_overchannel is not null && _playerLife <= 0) _overchannel = null;
        if (_channel is not { Until: null } on || _overchannel is not null) return;
        var m = GemModifiers(on.Skill);
        if (!Overchannelled(m, on.Skill, now)) return;
        _overchannel = (on.Skill, m.Stat(OverchannelMore));
        _stormMessages.AddRange(ApplyBuff(PlayerId, OverchannelBuff, double.PositiveInfinity, now, on.Skill));
    }

    // The next use takes it: a skill that is not channelled deals more by it.
    private int TakeOverchannel(uint skillId, double now)
    {
        if (_overchannel is not { } held) return 0;
        _overchannel = null;
        _stormMessages.AddRange(RemoveBuff(PlayerId, OverchannelBuff));
        return GemOf(skillId)?.Gem.Effect.Is("Channel") == true ? 0 : held.More;
    }

    // ---- Hit and Run ----

    private const string UnusableUntilMoved = "skill_unusable_until_moved_X_distance", UnusableUntilMovedBuff = "skill_instance_unusable_until_moved_X_distance";

    internal readonly Dictionary<uint, (double From, int Least)> _movedSince = [];
    private readonly Dictionary<uint, (ushort Instance, ushort Action)> _movedShown = [];   // the buff of each such skill (ApplyBuff keeps one of a name only)
    private object? _movedSkills;

    // Whether the player has moved as far as the skill asks since its last use. The client asks the same: ActiveSkillRequirements gives the
    // two supports the invisible buff as what the skill needs, as many of it as the stat says. It counts only the buffs of the skill's own id
    // and action (0x141c1a360: +0x44, +0x48) and otherwise refuses the action without a word, whatever the server answers. The count it adds
    // up itself, a cell for a cell (0x142469530), and starts it again with the skill's action (0x1424695d0).
    private bool MovedEnough(uint skillId, double now) =>
        !_movedSince.TryGetValue(skillId, out var way) || MovedBy(now) - way.From >= way.Least;

    private void SpendMovedDistance(uint skillId, double now)
    {
        if (_movedSince.TryGetValue(skillId, out var way)) _movedSince[skillId] = way with { From = MovedBy(now) };
    }

    // The skills that ask for it, looked at again when the skills change; a new one starts at nothing, as its buff does.
    private IEnumerable<byte[]> MovedDistanceTick(double now)
    {
        if (ReferenceEquals(_movedSkills, _player.Skills)) return [];
        _movedSkills = _player.Skills;
        var asking = (_player.Skills ?? []).Select(s => (s.Id, Least: GemModifiers(s.Id).Stat(UnusableUntilMoved))).Where(s => s.Least > 0).ToList();
        var sent = new List<byte[]>();
        foreach (uint gone in _movedSince.Keys.Where(id => asking.All(s => s.Id != id)).ToList()) _movedSince.Remove(gone);
        // Another gem in the same place is another skill, with another action.
        foreach (var (id, shown) in _movedShown.Where(b => asking.All(s => s.Id != b.Key || GemOf(s.Id)?.Gem.Effect.Action != b.Value.Action)).ToList())
        {
            _movedShown.Remove(id);
            _movedSince.Remove(id);
            sent.Add(InstanceBuffsPoe2.RemoveBuff(PlayerId, shown.Instance));
        }
        foreach (var (id, least) in asking)
        {
            if (_movedSince.TryGetValue(id, out var way)) { _movedSince[id] = way with { Least = least }; continue; }
            _movedSince[id] = (MovedBy(now), least);
            if (Buffs.Find(UnusableUntilMovedBuff) is not { } def || GemOf(id) is not { } g) continue;
            if (UntriedBuffWithheld(UnusableUntilMovedBuff) || !def.Sendable(0)) { BuffsWithheld++; continue; }
            ushort instance = NextBuffInstance(PlayerId);
            _movedShown[id] = (instance, g.Gem.Effect.Action);
            sent.Add(InstanceBuffsPoe2.AddBuff(PlayerId, instance, (ushort)def.Row, PlayerId, 0, skillId: id, values: new int[def.Values],
                extra: def.Extra ? (ushort)0 : null, action: g.Gem.Effect.Action));
        }
        return sent;
    }
}
