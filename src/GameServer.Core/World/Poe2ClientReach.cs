namespace GameServer.Core.World;

/// <summary>
/// The PoE2 client's test of whether an action that names a target is in range, or must first walk into range (Steam
/// build 26744644; PORTING-POE2.md, "The client's walk-in range test"). A monster's 0x1c8 goes through StartAction
/// (0x141e4d4d0) and the Actor's queue (0x141e4ef20): an action whose vtable +0x48 (0x14197b170) says it must approach
/// (every action of an object without the Player component's flag, unless the skill does not pathfind) is moved into the
/// movement slot (Actor +0x240, 0x141e50030) and started with the Pathfinding component's MoveTo (0x141e50b10 →
/// 0x141dd95f0), towards the target object's own cell (the action's +0xd8: target +0x98 +0x444, read every frame). MoveTo
/// first asks this test (0x141dd8ed0); when it holds, the action starts at once (the swing plays in the same frame);
/// otherwise the client walks (Run) and asks again as the object moves, and the swing starts on the first frame it holds.
/// <para>All distances are whole grid cells: d² = (target cell − own cell)², the two objects' Positioned +0x444. The
/// parameters come from the action (0x141986570): the minimum and maximum distance (vtable +0x218, +0x228), each less 1;
/// the target's targeting size (+0x248: target Positioned +0x1fa); a line-of-sight flag (+0x240).</para>
/// </summary>
public static class Poe2ClientReach
{
    /// <summary>A Positioned body (constructor 0x141de5750, the .ot parser 0x141de3a40): object_size (+0x1f8),
    /// secondary_object_size (+0x1f9) and the targeting size (+0x1fa: object_targeting_size when the .ot sets it, else
    /// the larger of the two).</summary>
    public readonly record struct Body(int ObjectSize, int SecondarySize, int TargetingSize)
    {
        /// <summary>The size the range test adds for the mover itself: the larger of object_size and
        /// secondary_object_size (0x141dd9347).</summary>
        public int Size => Math.Max(ObjectSize, SecondarySize);

        /// <summary>A monster: its MonsterVarieties row gives the object size (+0x1c), the secondary size (+0x363) and,
        /// where it is not 0, the targeting size (+0x380); client 1.0 copies them at 0x1421f64c0. A quill crab is 2 and 3,
        /// so its body is 3. An object with one size (a chest) gives only that.</summary>
        public static Body Monster(int objectSize, int secondarySize = 0, int targetingSize = 0) =>
            new(objectSize, secondarySize, targetingSize != 0 ? targetingSize : Math.Max(objectSize, secondarySize));
    }

    /// <summary>The player (Metadata/Characters/Character.ot, Positioned): object_size 0, secondary_object_size 4,
    /// object_targeting_size 3.</summary>
    public static readonly Body Player = new(0, 4, 3);

    /// <summary>The most a distance parameter can be (MoveTo clamps both at 0x400).</summary>
    public const int MaxParameter = 0x400;

    /// <summary>
    /// The maximum distance (cells) of a monster's melee attack, the Melee action's vtable +0x220 (0x141a17520; +0x228
    /// subtracts +0x258, the conditional step distance, 0 for monsters): with melee_swing_not_scaled_by_area_modifiers
    /// (Monster.ot sets it for every monster) the hand's maximum attack distance plus attack_maximum_action_distance_+
    /// (0x141a4b270); then, for an attacker with a Monster component whose target's body is larger than its targeting
    /// size (the player: 4 against 3), at least the attacker's size + the target's body − its targeting size + 2.
    /// </summary>
    /// <param name="maximumAttackDistance">The hand's maximum attack distance (MonsterVarieties MaximumAttackDistance).</param>
    /// <param name="bonus">attack_maximum_action_distance_+ of the skill.</param>
    public static int MeleeMaximumDistance(int maximumAttackDistance, int bonus, Body attacker, Body target)
    {
        int range = maximumAttackDistance + bonus;
        if (target.Size > target.TargetingSize) range = Math.Max(range, attacker.Size + target.Size - target.TargetingSize + 2);
        return range;
    }

    /// <summary>
    /// The maximum distance (cells) of the player's melee attack, the Melee action's vtable +0x228 (0x1413d33c0: +0x220
    /// less +0x258). For an owner without melee_swing_not_scaled_by_area_modifiers (Character.ot does not set it) and
    /// without use_melee_pattern_range_for_maximum_action_distance, +0x220 (0x141a17520, from 0x141a1763f) is
    /// attack_maximum_action_distance_+ (0x431e) − trunc(A / −100 × H) + the step (+0x258), so +0x228 is
    /// <paramref name="bonus"/> + trunc(A × H / 100): H the hands' maximum attack distance (<see cref="HandMaximumDistance"/>),
    /// A the area modifier 0x14197cec0 (100 + total_skill_area_of_effect_radius_+%_including_final, at least 0, for an
    /// action without its own area terms vt+0x4b8 / vt+0x4c0). No body clamp: that is for an owner with a Monster
    /// component (0x141a1777c).
    /// </summary>
    public static int PlayerMeleeMaximumDistance(int handMaximum, int bonus, int areaPercent = 100) =>
        bonus + (int)(Math.Max(0, areaPercent) / 100f * handMaximum);

    /// <summary>
    /// The hands' maximum attack distance as 0x141a17520 (and 0x141a4b270 for the other attacks) takes it, by the hands
    /// that can use the skill (<see cref="Poe2AttackTime.Hands"/>): the off hand's off_hand_maximum_attack_distance
    /// (0x4ce) when it alone can, the smaller of the two when both can, else main_hand_maximum_attack_distance (0x4cd).
    /// </summary>
    public static int HandMaximumDistance(int hands, int mainMaximum, int offMaximum) => hands switch
    {
        2 => offMaximum,
        3 => Math.Min(offMaximum, mainMaximum),
        _ => mainMaximum,
    };

    /// <summary>
    /// The melee step distance (cells), the Melee action's vtable +0x258 (0x141a4de40) for an attack:
    /// melee_conditional_step_distance (0x3e30), over s = 1 + main_hand_attack_speed_+% × vt+0x758 / 100 rounded
    /// (0x1405258b0) when s &gt; 1. The range test (0x141dd8ed0's fourth argument, from the action queue 0x141e4ec57) takes
    /// it as a reach beyond the maximum that the action steps across (0x141dd9439).
    /// </summary>
    public static int MeleeStepDistance(int conditionalStep, int mainHandSpeedPercent, double actionFactor = 1)
    {
        if (conditionalStep == 0) return 0;
        float s = (float)actionFactor * mainHandSpeedPercent / 100f + 1f;
        return s > 1f ? (int)Math.Floor(conditionalStep / s + 0.5f) : conditionalStep;
    }

    /// <summary>
    /// Whether the client starts the action now (0x141dd8ed0, its branch for a target size of 0 or more, 0x141dd92e0;
    /// with a step distance <paramref name="step"/> beyond the maximum, vtable +0x258). From <paramref name="self"/> to
    /// <paramref name="target"/> (whole cells):
    /// <list type="number">
    /// <item>closer than (min − 1 − T)² (when min − 1 is not 0): out of range (too close);</item>
    /// <item>within (T + 1 + A)², the two bodies touching: in range;</item>
    /// <item>beyond (max − 1 + T)²: out of range, unless there is a step distance S and it lies within
    /// (max − 1 + S + T)² (0x141dd9439, 1.0 0x1421ff1ff): then the action steps to the point max − 1 + T from the target
    /// when the line from there to the target is clear as in 4 and every cell from self to there is open (1.0
    /// 0x14218bd20, 0x14218b8a0; other bodies on that way, 0x1422031e0, are not looked at);</item>
    /// <item>else in range when the cells are the same, when T ≥ max − 1, when the skill needs no line of sight, or when
    /// the terrain line from self to target is clear (0x141d1d4f0); a blocked line still counts when the point where it
    /// is blocked lies within T of the target.</item>
    /// </list>
    /// T is the target's targeting size, A the mover's <see cref="Body.Size"/>.
    /// </summary>
    /// <param name="lineBlockedAt">The first blocked cell of the terrain line from self to target, null when clear; null
    /// to treat the line as clear (the server does not have the client's line test, 0x141d1d4f0).</param>
    /// <param name="wayBlockedAt">The same for the step's way, which is walked; null: <paramref name="lineBlockedAt"/>.</param>
    public static bool InRange((int X, int Y) self, (int X, int Y) target, int minimumDistance, int maximumDistance,
        Body attacker, Body targetBody, bool needsLineOfSight = true, Func<(int X, int Y), (int X, int Y), (int X, int Y)?>? lineBlockedAt = null,
        int step = 0, Func<(int X, int Y), (int X, int Y), (int X, int Y)?>? wayBlockedAt = null)
    {
        int min1 = Math.Min(Math.Max(minimumDistance, 1) - 1, MaxParameter);
        int max1 = Math.Min(Math.Max(maximumDistance, 1) - 1, MaxParameter);
        int t = targetBody.TargetingSize, a = attacker.Size;
        long dx = target.X - self.X, dy = target.Y - self.Y, d2 = dx * dx + dy * dy;
        long lo = min1 == 0 ? 0 : (long)(min1 - t) * (min1 - t);
        if (d2 < lo) return false;
        long touch = t + 1 + a;
        if (d2 <= touch * touch) return true;
        long hi = max1 + t;
        if (d2 > hi * hi)
        {
            long stepped = max1 + step + t;
            if (step == 0 || d2 > stepped * stepped) return false;
            if (lineBlockedAt is null) return true;
            // The point hi cells from the target on the way to it (0x1401d67a0).
            double part = hi / Math.Sqrt(d2);
            var near = (target.X - (int)(dx * part), target.Y - (int)(dy * part));
            return (!needsLineOfSight || LineOpen(near)) && (wayBlockedAt ?? lineBlockedAt)(self, near) is null;
        }
        return d2 == 0 || t >= max1 || !needsLineOfSight || lineBlockedAt is null || LineOpen(self);

        bool LineOpen((int X, int Y) point)
        {
            if (lineBlockedAt(point, target) is not { } blocked) return true;
            long bx = target.X - blocked.X, by = target.Y - blocked.Y;
            return bx * bx + by * by <= (long)t * t;
        }
    }

    /// <summary>
    /// <see cref="InRange"/> for an action at the ground: its target size slot gives -1 (1.0 0x141c1d57b), and the test
    /// takes its other branch (0x1421feeb0): within max − 1 cells of the aimed cell, with a clear line unless that cell
    /// itself is closed to walking (the line slot 0x141c1d470 then gives 2); and not nearer to it than min − 1 (its first comparison, 0x1421feece).
    /// Beyond it, and within the action's step distance more, he starts too when his body can go straight on to max − 1 cells from the
    /// aimed cell (0x1421fef51: 0x14218b8a0; other bodies on that way, 0x1422031e0, are not looked at): his clip's step takes him there.
    /// Outside of that the client walks the attacker first and only then plays the action.
    /// </summary>
    public static bool GroundInRange((int X, int Y) self, (int X, int Y) target, int maximumDistance,
        Func<(int X, int Y), (int X, int Y), (int X, int Y)?>? lineBlockedAt = null, bool? targetClosed = null, int minimumDistance = 0,
        int step = 0, Func<(int X, int Y), (int X, int Y), (int X, int Y)?>? wayBlockedAt = null)
    {
        long min1 = Math.Min(Math.Max(minimumDistance, 1) - 1, MaxParameter), max1 = Math.Min(Math.Max(maximumDistance, 1) - 1, MaxParameter), dx = target.X - self.X, dy = target.Y - self.Y;
        long d2 = dx * dx + dy * dy;
        if (d2 < min1 * min1) return false;
        if (d2 > max1 * max1)
        {
            if (step <= 0 || d2 > (max1 + step) * (max1 + step)) return false;
            double part = max1 / Math.Sqrt(d2);     // the point max − 1 cells from the aimed cell on the way to it (0x1401d67a0)
            return wayBlockedAt?.Invoke(self, (target.X - (int)(dx * part), target.Y - (int)(dy * part))) is null;
        }
        return self == target || lineBlockedAt is null || (targetClosed ?? lineBlockedAt(target, target) is not null) || lineBlockedAt(self, target) is null;
    }

    /// <summary>
    /// The maximum distance of the interaction with an object, for <see cref="InRange"/>: its Positioned object_size + 13,
    /// or its InteractionAction's interaction_distance_override when that is more (1.0 0x141c26430, 0x141c264c5; a
    /// WorldItem's is 20 instead, an override with the minimum ignored stands as it is). 1.0 adds the player's own size
    /// (slot +0x278, 0x141c27800); the live stops of 0.5.5 are those without it.
    /// </summary>
    public static int InteractionMaximum(int objectSize, int distanceOverride = 0) =>
        Math.Max(objectSize + 13, distanceOverride) + (Protocol.Poe2Build.Is100 ? Player.Size : 0);

    /// <summary>The same for a player whose Player component names a gamepad (<see cref="Protocol.Instance.PlayerInputPoe2"/>; 1.0.1
    /// 0x141c35e40): object_size + 30, for a WorldItem too, and console_interaction_distance_override in place of the other one. No
    /// data file here has that: of the types the server places only the checkpoint names it, and its 10 is less anyway.</summary>
    public static int GamepadInteractionMaximum(int objectSize) => objectSize + 30 + (Protocol.Poe2Build.Is100 ? Player.Size : 0);

    /// <summary>Whether <see cref="InRange"/> fails only because the mover is closer than the minimum distance allows
    /// (step 1). MoveTo then paths with the same minimum (0x141edeb10; PoE1's goal test was 0 inside [min, max], the
    /// PoE2 one is not traced), a step the server does not walk.</summary>
    public static bool TooClose((int X, int Y) self, (int X, int Y) target, int minimumDistance, Body targetBody)
    {
        int min1 = Math.Min(Math.Max(minimumDistance, 1) - 1, MaxParameter), t = targetBody.TargetingSize;
        long dx = target.X - self.X, dy = target.Y - self.Y;
        return min1 != 0 && dx * dx + dy * dy < (long)(min1 - t) * (min1 - t);
    }

    /// <summary>The farthest whole-cell distance (centre to centre) at which <see cref="InRange"/> holds on a clear line:
    /// the larger of max − 1 + T (+ the step distance) and A + T + 1.</summary>
    public static int Reach(int maximumDistance, Body attacker, Body target, int step = 0) =>
        Math.Max(Math.Min(Math.Max(maximumDistance, 1) - 1, MaxParameter) + target.TargetingSize + Math.Max(0, step),
            target.TargetingSize + 1 + attacker.Size);
}
