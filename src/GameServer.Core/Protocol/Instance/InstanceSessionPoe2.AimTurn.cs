using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The aim of the player's own action while it plays. Once the client is told of its aims (0x1af and 0x1b0, InstanceSessionPoe2.InputAnswers.cs) its
/// running action follows them (Actor vtable +0x138, 0x14223ba20 on build 27643583): only one of the same skill without a target object, and only
/// within a window that the clip opens (its start_target_update events, <see cref="Poe2PlayerClips.AimWindows"/>). There the action turns towards the
/// wanted place by the event's degrees a second (the frame at 0x141c26356; +0x298 the place relative to her, +0x178 the action's cell), at once when that
/// is 0. What the action does at its contact goes where it is turned then: so do the hits here. The bow's clips keep the window open to the contact.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Game_POE2_TURN_DELAY: an action turns to a new aim <see cref="TurnDelay"/> after the client is told of it, as the client's does.</summary>
    public static bool TurnsLater { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_TURN_DELAY") != "0";

    // Seconds from the message of a new aim to the turn. Recorded on the official server, 28 Dec, 1.0.1: 22 Lightning Arrows without a target, turned by more
    // than 8 degrees, whose drawn way fits a delay of 16 ms best (10 to 26 in 90 of 100 redrawn samples), the contact being reckoned from the clip.
    private const double TurnDelay = 0.016;

    /// <summary>Game_POE2_TURN_FRAMES (off unless "1"): an action turns in the client's frames, in place of <see cref="TurnsLater"/>: an aim is followed from the
    /// start of the frame it goes into, and the frame that reaches the contact turns no more. The 22 recorded shots fit this as well as the delay (median error
    /// 1.9 and 1.8 degrees), but in our client (29 Dec) 10 of 10 casts turned 2 to 7 degrees less than it says, and 11 of 11 as the delay says.</summary>
    public static bool TurnsInFrames { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_TURN_FRAMES") == "1";

    // From, Aim: the cells the action was started with. Wanted: the last aim, relative to the player. Angle: where it is turned at the time At.
    private sealed class AimTurn(uint shown, ushort sequence, (int X, int Y) from, (int X, int Y) aim, double start)
    {
        public uint Shown => shown;
        public ushort Sequence => sequence;
        public (int X, int Y) From => from;
        public (int X, int Y) Aim => aim;
        public double Angle = Math.Atan2(aim.Y - from.Y, aim.X - from.X), At = start;
        public (int X, int Y)? Wanted;
        // The aims told of that it does not follow yet, and from when it does.
        public readonly Queue<(double At, (int X, int Y) Wanted)> Next = new();
        public Poe2PlayerClips.AimWindow[]? Windows;
        public double Contact;
        // With TurnsInFrames: the start of the client's frame that the action's start goes into, from which its clip plays.
        public double? Frames;
        // Else its start less what the client was ahead with it (PlayerAction.Lead), as its contact is reckoned.
        public double Begins(PlayerAction action) => Frames ?? action.Start - (ContactsAhead ? action.Lead : 0);
        // Up to when it has turned at a time: the last end of a frame, before the contact.
        public double Until(double at)
        {
            if (Frames is not { } first) return at;
            const double frame = FrameMs / 1000.0, close = 1e-6;
            double last = Math.Ceiling((Contact - first) / frame - close) - 1;
            return first + Math.Max(0, Math.Min(last, Math.Floor((at - first) / frame + close))) * frame;
        }
        public bool Landed;
    }

    private AimTurn? _aimTurn;

    private void BeginAimTurn(uint shown, (int X, int Y) from, (int X, int Y) aim, bool target, double now) =>
        _aimTurn = !_tellsKeys || target || aim == from ? null : new(shown, _clientSequence, from, aim, TurnsInFrames ? FrameBegins() : now)
        { Frames = TurnsInFrames ? FrameBegins() : null };

    // An aim the client is told of, at an absolute cell.
    private void SteerAction(uint skill, (int X, int Y) cell, double now)
    {
        if (_aimTurn is not { Landed: false } turn || turn.Shown != skill || _playerAction is not { } action || now >= action.End) return;
        if (turn.Windows is null)
        {
            string? effect = PlayerEffectId(action.SkillId);
            turn.Windows = effect is null || !Poe2AnimationClips.Enabled ? []
                : PlayerClips.AimWindows(ClassRow.ObjectType, ReadiedClip(effect)!, MainHand?.Stance, OffHand?.Stance, action.Seconds) ?? [];
            turn.Contact = turn.Frames is { } first ? first + (ClipContacts(effect, action.Seconds) is [var clip, ..] ? clip : action.Seconds * SpellReleasePoint)
                : action.Start + PlayerContact(effect, action.SkillId, action.Seconds, SpellReleasePoint);
        }
        // An aim told in the beat goes into the frame that beat ends, as the action did: both are taken back alike, so that it turns as long as before.
        double told = ContactsAhead && turn.Frames is null ? now - PlayedAhead(now) : now;
        double start = turn.Begins(action), into = told - start;
        // The start of the frame the aim goes into, on the grid of the action's frames, whose lengths differ by a millisecond.
        double follows = turn.Frames is null ? told : turn.Until(FrameBegins() + FlushedBefore);
        if (follows >= turn.Until(turn.Contact) || !turn.Windows.Any(w => into >= w.From && into <= w.To)) return;
        var her = Walk.Cell(now);
        double from = turn.Frames is not null ? follows : TurnsLater ? told + TurnDelay : told;
        if (cell != her && from < turn.Contact) turn.Next.Enqueue((from, (cell.X - her.X, cell.Y - her.Y)));
        TurnOn(turn, start, follows);
    }

    private static double WantedAngle(AimTurn turn) => Math.Atan2(turn.Wanted!.Value.Y, turn.Wanted.Value.X);

    // The turn from where it was last taken up to `now`, each aim followed from its time on.
    private static void TurnOn(AimTurn turn, double start, double now)
    {
        while (turn.Next.TryPeek(out var next) && next.At <= now)
        {
            TurnTo(turn, start, next.At);
            turn.Wanted = turn.Next.Dequeue().Wanted;
            double into = next.At - start;
            if (turn.Windows!.Any(w => w.Rate <= 0 && w.Change <= 0 && into >= w.From && into <= w.To)) turn.Angle = WantedAngle(turn);
        }
        TurnTo(turn, start, now);
    }

    private static void TurnTo(AimTurn turn, double start, double now)
    {
        double from = turn.At - start, to = now - start;
        turn.At = Math.Max(turn.At, now);
        if (turn.Wanted is null || turn.Windows is null || to <= from) return;
        double left = Math.IEEERemainder(WantedAngle(turn) - turn.Angle, 2 * Math.PI);
        foreach (var w in turn.Windows)
        {
            double a = Math.Max(from, w.From), b = Math.Min(to, w.To);
            if (b <= a || w.Rate <= 0 && w.Change <= 0) continue;
            // The rate goes evenly from Rate by Change over the window.
            double middle = w.Rate + w.Change * ((a + b) / 2 - w.From) / (w.To - w.From);
            double most = Math.Max(0, middle) * (b - a) * Math.PI / 180, step = Math.Clamp(left, -most, most);
            turn.Angle += step;
            left -= step;
        }
    }

    // Where the action of the use that was started at this cell aims at `at`; null when nothing has turned it.
    private (int X, int Y)? TurnedAim((int X, int Y) aimCell, double at)
    {
        if (_aimTurn is not { } turn || turn.Aim != aimCell || _playerAction is not { } action) return null;
        TurnOn(turn, turn.Begins(action), turn.Until(at));
        if (turn.Wanted is not { } wanted) return null;
        double far = Math.Sqrt((double)wanted.X * wanted.X + (double)wanted.Y * wanted.Y);
        var her = Walk.Cell(at);
        return (her.X + (int)Math.Round(Math.Cos(turn.Angle) * far), her.Y + (int)Math.Round(Math.Sin(turn.Angle) * far));
    }

    // At the action's contact its hits, and what it throws then, go where it is turned: at the cell it aims at, or as far round the player as it has
    // turned. Not a blow that carries him to its place, nor one at a monster.
    private void LandAimTurn(double now)
    {
        if (_aimTurn is not { Landed: false, Windows: not null } turn || now < turn.Contact) return;
        if (TurnedAim(turn.Aim, turn.Contact) is not { } aims) return;
        turn.Landed = true;
        double by = turn.Angle - Math.Atan2(turn.Aim.Y - turn.From.Y, turn.Aim.X - turn.From.X);
        if (aims == turn.Aim) return;
        double cos = Math.Cos(by), sin = Math.Sin(by);
        (double X, double Y) Round((double X, double Y) way) => (way.X * cos - way.Y * sin, way.X * sin + way.Y * cos);
        (int X, int Y) Cell((int X, int Y) cell)
        {
            if (cell == turn.Aim) return aims;
            var (x, y) = Round((cell.X - turn.From.X, cell.Y - turn.From.Y));
            return (turn.From.X + (int)Math.Round(x), turn.From.Y + (int)Math.Round(y));
        }
        (int X, int Y) Way((int X, int Y) way) { var (x, y) = Round(way); return ((int)Math.Round(x), (int)Math.Round(y)); }
        for (int k = 0; k < _skillHits.Count; k++)
        {
            var h = _skillHits[k];
            if (h.Use?.Sequence != turn.Sequence || h.Use.Actor is not null || h.Target is not null || h.Carry is not null || h.RolledTo is not null
                || Math.Max(h.At, h.Released ?? h.At) < turn.Contact - 1e-6) continue;
            _skillHits[k] = h with
            {
                Centre = Cell(h.Centre), Swing = h.Swing is { } s ? s with { Aim = Way(s.Aim) } : null,
                Line = h.Line is { } line ? (Cell(line.From), Cell(line.To)) : null,
                Square = h.Square is { } square ? Round(square) : null, Cone = h.Cone is { } cone ? (Way(cone.Way), cone.Half) : null,
            };
        }
        for (int k = 0; k < _areaHits.Count; k++)
            if (_areaHits[k] is var h && h.At >= turn.Contact - 1e-6)
                _areaHits[k] = h with { Centre = Cell(h.Centre), Swing = h.Swing is { } s ? s with { Aim = Way(s.Aim) } : null };
        for (int k = 0; k < _plannedGrenades.Count; k++)
            if (_plannedGrenades[k] is var g && g.Use.Sequence == turn.Sequence && g.Released >= turn.Contact - 1e-6) _plannedGrenades[k] = g with { Cell = Cell(g.Cell) };
    }
}
