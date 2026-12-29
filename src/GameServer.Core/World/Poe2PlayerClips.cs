using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>
/// The player's animation clips (data/poe2/player-clips.json, scripts/re/poe2/player_clips.py) and when the client's
/// animation of a player action reaches its contact (PORTING-POE2.md, "Hit timing from animation data", "The player").
/// A skill the data cannot time is a gap: <see cref="Contact"/> says why, and the session logs it once
/// (<see cref="Poe2AnimationClips.NoteGap"/>) and keeps its earlier rule.
/// </summary>
public sealed class Poe2PlayerClips
{
    public const string DefaultPath = "data/poe2/player-clips.json";

    /// <summary>A pool entry: the clip ("timeline|clip") and its ACT modifiers (the parser 0x142934d90); Hand the hand its
    /// chain part names (<see cref="Poe2AttackTime.HandTag"/>: with_main_hand 1, with_off_hand 2, with_both_hands 3; 0
    /// none or a file written before the tags).</summary>
    public sealed record Entry(string Clip, double? Weight, double? MinDuration, double? MaxDuration, double? MinSpeed,
        double? MaxSpeed, bool Other, int Hand = 0);

    /// <summary>A clip: its length, its contact events and its lock_cancelling windows (ms from its start; null when the
    /// file predates them), and where its first contact is (the event's model-space "position", world units; null when
    /// the event has none or the file predates it). Patterns: what its melee swing covers, null without. RepeatZone and
    /// SlowZone: its first barrage_repeat_zone and unleashed_slow_zone (<see cref="Repeats"/>).</summary>
    public sealed record Clip(int Length, int[] Contacts, (int From, int To)[]? Locks = null, (float X, float Y, float Z)? ContactAt = null,
        Poe2AnimationClips.Pattern[]? Patterns = null, (int From, int To)? RepeatZone = null, (int From, int To)? SlowZone = null, (int From, int To)? Perfect = null, int[]? Stages = null, (int From, int To)? Volley = null,
        int[]? Steps = null, Move[]? Moves = null, (int From, int To)? Dodge = null)
    {
        /// <summary>Its first event 0xf41f, dash_start and leave_ground (ms from its start), which may spend the skill's use
        /// (<see cref="Poe2PlayerClips.UseSpentAt"/>).</summary>
        public int? CooldownMark { get; init; }
        /// <inheritdoc cref="CooldownMark"/>
        public int? DashStart { get; init; }
        /// <inheritdoc cref="CooldownMark"/>
        public int? LeaveGround { get; init; }
        /// <summary>Its start_target_update windows: from and to (ms), and by how many degrees a second the action turns to a new aim there, first
        /// and how much more at the end; 0 at once. Empty without, or when the file predates them.</summary>
        public (int From, int To, double Rate, double Change)[] AimUpdates { get; init; } = [];
        /// <summary>How its PathfindActionComponentType events carry the player; null without, or when the file predates them.</summary>
        public Glide[]? Glides { get; init; }
        /// <summary>The clips of a heavy stun: how far the clip has moved its root ahead (world units, negative: back) at evenly spaced
        /// moments of its length; null without a root motion, or when the file predates them.</summary>
        public double[]? Root { get; init; }
        /// <summary>How far a slam's clip carries the player (<see cref="Travel"/>); null when the data has none.</summary>
        public Travel? Travel { get; init; }
    }

    /// <summary>How far a clip carries the player (its rig's root motion, world units, evenly spaced from its start to its
    /// end), and its "_step" and "_moving" variants. Measured live on 1.0.1 (2026-12-24) for Rolling Slam: 33.1 cells
    /// after 1.33 s of 1.83 s and 25.8 after 1.30 s of 1.69 s, against 32.6 and 27.2 for "_step".</summary>
    public sealed record Travel(double[] Still, double[]? Step = null, double[]? Moving = null)
    {
        /// <summary>The distance at a share (0..1) of the clip. Which variant plays is not decoded: here "_moving" while the
        /// player walks, "_step" for an aim out of the weapon's reach.</summary>
        public double At(double share, bool moving, bool step)
        {
            var frames = (moving ? Moving : step ? Step : null) ?? Still;
            double x = Math.Clamp(share, 0, 1) * (frames.Length - 1);
            int i = Math.Min((int)x, frames.Length - 2);
            return frames[i] + (frames[i + 1] - frames[i]) * (x - i);
        }
    }
    /// <summary>What the client plays for a player's heavy stun (0x142223a90), struck from behind and else; without that one, <see cref="HeavyStun"/>.</summary>
    public const string HeavyStunForward = "HeavyStunForward", HeavyStunBack = "HeavyStunBack", HeavyStun = "HeavyStun";

    /// <summary>
    /// How far the reaction the client plays for a heavy stun moves the player ahead (world units, negative: back) by a time after it
    /// starts. The clip lasts as long as the stun (recorded: the bow's 3 s stagger in a stun of 2.5 s follows its curve at 1.2 times the
    /// speed). Null when the stance has none, or its clips may differ.
    /// </summary>
    public Func<double, double>? StunWay(string classId, bool forward, int? mainStance, int? offStance, double seconds)
    {
        if (!(seconds > 0) || !double.IsFinite(seconds) || Stance(mainStance, offStance) is not { } stance
            || !_classes.TryGetValue(classId, out var act) || !_characters.TryGetValue(act, out var stances)
            || !stances.TryGetValue(stance, out var keys)
            || !keys.TryGetValue(forward ? HeavyStunForward : HeavyStunBack, out int at) && !keys.TryGetValue(HeavyStun, out at)) return null;
        if (_chains[at] is not [var pool] || Passing(pool, seconds).Item1 is not { Count: > 0 } passing || passing[0].Clip.Root is not { Length: > 1 } root
            || !passing.All(p => p.Clip.Root?.SequenceEqual(root) == true)) return null;
        return t =>
        {
            double x = Math.Clamp(t / seconds, 0, 1) * (root.Length - 1);
            int i = Math.Min((int)x, root.Length - 2);
            return root[i] + (root[i + 1] - root[i]) * (x - i);
        };
    }

    /// <summary>A stretch of a clip over which the client carries the player along (PathfindActionComponentType, 0x141d7ca50): from and
    /// to (ms), how far (world units), where it is to end by the target, "Specified" that many cells from it, whether away from the aim, and
    /// its speed: (share of the stretch, value) from point to point; empty: even.</summary>
    public sealed record Glide(int From, int To, double Units, GlideEnd End, int Cells, bool Back, (double At, double Value)[] Curve)
    {
        /// <summary>Whether the curve leads from the speed of his walk to its own; if not, from its own speed with his movement speed's increase to
        /// that without (0x141ed75a0, by its byte +0x7a). That the sixth word of the clip's data sets the byte is inferred from the real client's
        /// Bloodied Blade, Falling Thunder and Rolling Slam.</summary>
        public bool FromWalk { get; init; }

        /// <summary>The course of the clip's root over the glide's time: shares of its way at even steps; empty when the data has none.
        /// Clips that differ only in it count as the same way.</summary>
        public double[] Course { get; init; } = [];

        public bool Equals(Glide? other) => other is not null && (From, To, Units, End, Cells, Back) == (other.From, other.To, other.Units, other.End, other.Cells, other.Back)
            && Curve.SequenceEqual(other.Curve);
        public override int GetHashCode() => HashCode.Combine(From, To, Units, End, Cells, Back);
    }

    /// <summary>The end of a <see cref="Glide"/> (its data's third-last word, the client's numbers).</summary>
    public enum GlideEnd { DontPlace, ThreatRange, MaximumActionDistance, Specified }

    /// <summary>A <see cref="Glide"/> of an action played over some time: from and to in seconds after it starts, and how much faster than
    /// the clip the action is.</summary>
    public readonly record struct Carried(double From, double To, double Rate, Glide Way);

    /// <summary>A stretch of a clip that moves the player (its MoveEventType, 0x142333a70): from and to (ms), the way in world units
    /// (model space: -y is ahead), and whether it leaps over what does not stop a projectile. Bodies: monsters stop it too
    /// ("Everything"). End: how the client takes the way (<see cref="MoveEnd"/>).</summary>
    public sealed record Move(int From, int To, double X, double Y, bool Leaps, bool Bodies = false, MoveEnd End = MoveEnd.Unknown)
    {
        /// <summary>The course of the clip's root over the movement's time, as a <see cref="Glide"/> has it: of an event without a way of its own, which
        /// goes the root's. Empty: evenly. Clips that differ only in it count as the same movement.</summary>
        public double[] Course { get; init; } = [];

        public bool Equals(Move? other) => other is not null && (From, To, X, Y, Leaps, Bodies, End) == (other.From, other.To, other.X, other.Y, other.Leaps, other.Bodies, other.End);
        public override int GetHashCode() => HashCode.Combine(From, To, X, Y, Leaps, Bodies, End);
    }

    /// <summary>How the client takes a move event's way (0x142334060): all of it, as far as into reach of the target, or, whatever
    /// the way, a step towards the target as long as the action's step distance. Unknown: a file written before it.</summary>
    public enum MoveEnd { Unknown, Way, Target, Step }

    /// <summary>A stretch of an action's clip that moves the player: from and to (seconds after it starts), the rest as <see cref="Move"/>.</summary>
    public readonly record struct Stretch(double From, double To, double X, double Y, bool Leaps, bool Bodies, MoveEnd End, double[]? Course = null);

    readonly Dictionary<string, (int Row, bool Additive)> _animations;
    readonly Dictionary<string, string> _effects, _classes;
    readonly List<(string Id, bool OffHand, int? Alternative)> _stances;
    readonly Dictionary<string, Dictionary<string, Dictionary<string, int>>> _characters;
    readonly List<Entry[][]> _chains;
    readonly Dictionary<string, Clip> _clips;
    readonly Dictionary<string, string> _forms = new(StringComparer.Ordinal);   // the ACT of the animal form a skill is used in

    readonly Dictionary<string, float> _contactScale = new(StringComparer.OrdinalIgnoreCase);   // by class, or by the ACT of a form

    /// <summary>What the client multiplies the place of a clip's contact event by for this class, or for the animal form the skill is used in: its .ao's
    /// contact_position_scale (read in 1.0.1: 0x142090340); 1 without. Seen in the client, 29 Dec: a Ranger's arrows (0.9) start 6 cells ahead of her, not 7.</summary>
    public float ContactScale(string classId, string effectId) =>
        _contactScale.GetValueOrDefault(_forms.GetValueOrDefault(effectId.Split('|')[0]) ?? classId, 1f);

    Poe2PlayerClips(Dictionary<string, (int, bool)> animations, Dictionary<string, string> effects, Dictionary<string, string> classes,
        List<(string, bool, int?)> stances, Dictionary<string, Dictionary<string, Dictionary<string, int>>> characters,
        List<Entry[][]> chains, Dictionary<string, Clip> clips)
    {
        (_animations, _effects, _classes, _stances, _characters, _chains, _clips) =
            (animations, effects, classes, stances, characters, chains, clips);
    }

    public static readonly Poe2PlayerClips Empty = new([], [], [], [], [], [], []);

    public int ClassCount => _classes.Count;

    static Poe2PlayerClips? _shared;

    /// <summary>The file at <see cref="DefaultPath"/>, loaded once (empty without it); its coverage goes to
    /// <see cref="Poe2AnimationClips.Log"/>.</summary>
    public static Poe2PlayerClips Shared => _shared ??= LoadAndReport();

    static Poe2PlayerClips LoadAndReport()
    {
        var clips = Load();
        var (chains, timed) = clips.Coverage();
        Poe2AnimationClips.Log?.Invoke(clips.ClassCount == 0
            ? $"[poe2] player clips: no {DefaultPath} (scripts/re/poe2/player_clips.py): the player's hits keep the earlier timing (a gap)"
            : $"[poe2] player clips: {clips.ClassCount} classes, {chains} key chains, {timed} with every clip's contact known, {clips._clips.Values.Count(c => c.Glides is { Length: > 0 })} clips that carry the player");
        if (clips.OldFile is { } old) Poe2AnimationClips.Log?.Invoke(old);
        return clips;
    }

    public static Poe2PlayerClips Load(string path = DefaultPath) => File.Exists(path) ? Parse(File.ReadAllText(path)) : Empty;

    public static Poe2PlayerClips Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var animations = new Dictionary<string, (int, bool)>(StringComparer.Ordinal);
        foreach (var a in Children(root, "animations"))
            animations[a.Name] = (a.Value[0].GetInt32(), a.Value[1].GetBoolean());
        var effects = Children(root, "effects").ToDictionary(e => e.Name, e => e.Value.GetString()!, StringComparer.Ordinal);
        var classes = Children(root, "classes").ToDictionary(e => e.Name, e => e.Value.GetString()!, StringComparer.OrdinalIgnoreCase);
        var stances = new List<(string, bool, int?)>();
        if (root.TryGetProperty("stances", out var st))
            foreach (var s in st.EnumerateArray())
                stances.Add((s[0].GetString()!, s[1].GetBoolean(), s[2].ValueKind == JsonValueKind.Number ? s[2].GetInt32() : null));
        var characters = new Dictionary<string, Dictionary<string, Dictionary<string, int>>>(StringComparer.OrdinalIgnoreCase);
        foreach (var act in Children(root, "characters"))
            characters[act.Name] = act.Value.EnumerateObject().ToDictionary(s => s.Name,
                s => s.Value.EnumerateObject().ToDictionary(k => k.Name, k => k.Value.GetInt32(), StringComparer.Ordinal), StringComparer.Ordinal);
        var chains = new List<Entry[][]>();
        if (root.TryGetProperty("chains", out var ch))
            foreach (var chain in ch.EnumerateArray())
                chains.Add([.. chain.EnumerateArray().Select(part => part.EnumerateArray().Select(EntryOf).ToArray())]);
        var clips = new Dictionary<string, Clip>(StringComparer.Ordinal);
        bool hasLocks = HasLocks(root);
        foreach (var c in Children(root, "clips"))
            clips[c.Name] = new(c.Value.GetProperty("length").GetInt32(),
                c.Value.TryGetProperty("contact", out var k) ? [.. k.EnumerateArray().Select(x => x.GetInt32())] : [],
                // A file written before the lock windows has none anywhere: unknown, not "none".
                c.Value.TryGetProperty("lock", out var l) ? [.. l.EnumerateArray().Select(w => (w[0].GetInt32(), w[1].GetInt32()))]
                : hasLocks ? [] : null,
                c.Value.TryGetProperty("contactAt", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() == 3
                    ? (p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle()) : null,
                c.Value.TryGetProperty("patterns", out var swing) ? swing.Deserialize<Poe2AnimationClips.Pattern[]>(PatternJson) : null,
                Zone(c.Value, "repeatZone"), Zone(c.Value, "slowZone"), Zone(c.Value, "perfect"),
                c.Value.TryGetProperty("stages", out var gained) ? [.. gained.EnumerateArray().Select(x => x.GetInt32())] : null,
                c.Value.TryGetProperty("volley", out var window) ? (window[0].GetInt32(), window[1].GetInt32()) : null,
                c.Value.TryGetProperty("steps", out var feet) ? [.. feet.EnumerateArray().Select(x => x.GetInt32())] : null,
                c.Value.TryGetProperty("moves", out var moves) ? [.. moves.EnumerateArray().Select(m => new Move(m[0].GetInt32(), m[1].GetInt32(), m[2].GetDouble(), m[3].GetDouble(), m[4].GetString() == "LeapOver", m[4].GetString() == "Everything",
                    m.GetArrayLength() > 5 ? Enum.Parse<MoveEnd>(m[5].GetString()!, ignoreCase: true) : MoveEnd.Unknown)
                    { Course = m.GetArrayLength() > 6 ? [.. m[6].EnumerateArray().Select(x => x.GetDouble())] : [] })] : null,
                c.Value.TryGetProperty("dodge", out var dodge) && dodge.GetArrayLength() > 0 ? (dodge[0][0].GetInt32(), dodge[0][1].GetInt32()) : null)
                { AimUpdates = c.Value.TryGetProperty("aim", out var updates) ? [.. updates.EnumerateArray().Select(u => (u[0].GetInt32(), u[1].GetInt32(), u[2].GetDouble(), u[3].GetDouble()))] : [],
                  Travel = c.Value.TryGetProperty("travel", out var travel) && Frames(travel, "still") is { } still ? new(still, Frames(travel, "step"), Frames(travel, "moving")) : null, Root = c.Value.TryGetProperty("root", out var way) ? [.. way.EnumerateArray().Select(x => x.GetDouble())] : null, Glides = c.Value.TryGetProperty("glides", out var glides) ? [.. glides.EnumerateArray().Select(GlideOf)] : null, CooldownMark = Time(c.Value, "cooldownMark"), DashStart = Time(c.Value, "dashStart"), LeaveGround = Time(c.Value, "leaveGround") };
        var read = new Poe2PlayerClips(animations, effects, classes, stances, characters, chains, clips);
        foreach (var form in Children(root, "forms")) read._forms[form.Name] = form.Value.GetString()!;
        foreach (var scale in Children(root, "contactScale")) read._contactScale[scale.Name] = scale.Value.GetSingle();
        return read;
    }

    static int? Time(JsonElement clip, string name) => clip.TryGetProperty(name, out var at) ? at.GetInt32() : null;

    static (int, int)? Zone(JsonElement clip, string name) =>
        clip.TryGetProperty(name, out var z) ? (z[0].GetInt32(), z[1].GetInt32()) : null;

    static readonly JsonSerializerOptions PatternJson = new(JsonSerializerDefaults.Web);

    // Whether the file was written with the lock windows (player_clips.py since 2026-12-01): any clip has one.
    static bool HasLocks(JsonElement root) =>
        root.TryGetProperty("clips", out var clips) && clips.ValueKind == JsonValueKind.Object
        && clips.EnumerateObject().Any(c => c.Value.ValueKind == JsonValueKind.Object && c.Value.TryGetProperty("lock", out _));

    static double[]? Frames(JsonElement travel, string variant) =>
        travel.TryGetProperty(variant, out var f) && f.GetArrayLength() > 1 ? [.. f.EnumerateArray().Select(x => x.GetDouble())] : null;

    static IEnumerable<JsonProperty> Children(JsonElement root, string name) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Object ? e.EnumerateObject() : [];

    static Entry EntryOf(JsonElement e)
    {
        double? N(string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        return new(e.GetProperty("clip").GetString()!, N("weight"), N("min_duration"), N("max_duration"), N("min_speed"), N("max_speed"),
            e.TryGetProperty("other", out _) || N("speed") is not null || N("variation") is not null || N("attack_time") is not null,
            (int)(N("hand") ?? 0));
    }

    /// <summary>Key chains, and those whose every clip has a contact event.</summary>
    public (int Chains, int Timed) Coverage() =>
        (_chains.Count, _chains.Count(c => c.All(part => part.All(e => _clips.GetValueOrDefault(e.Clip)?.Contacts.Length > 0))));

    /// <summary>
    /// The stance the client looks an action's key up in, as 0x141e61800 builds it from the hands' ItemStances rows
    /// (ItemClasses ItemStance): the main hand's Id (its alternative row's, ItemStances +9, when there is an off hand),
    /// else "Unarmed" unless the off hand's row is an off-hand one (+8); then the off hand's Id; "StaffSpiritShield" is
    /// "Staff" and "TalismanSceptre" "Talisman"; the town suffix is not added (no hits there). Null for an unknown row.
    /// </summary>
    public string? Stance(int? mainRow, int? offRow)
    {
        if (mainRow is int m && (m < 0 || m >= _stances.Count) || offRow is int o && (o < 0 || o >= _stances.Count)) return null;
        string name;
        if (mainRow is int main)
        {
            var row = _stances[main];
            name = offRow is not null && row.Alternative is int alt && alt < _stances.Count ? _stances[alt].Id : row.Id;
            if (offRow is int off) name += _stances[off].Id;
        }
        else if (offRow is int off && _stances[off].OffHand) name = _stances[off].Id;
        else name = "Unarmed";
        return name switch { "StaffSpiritShield" => "Staff", "TalismanSceptre" => "Talisman", _ => name };
    }

    /// <summary>The ACT key of a GrantedEffects Id (its Animation row's Id) and whether it plays on the additive layer
    /// (Animation +0x1a: layer 0xa, 0x141a4853d), or null.</summary>
    public (string Key, bool Additive)? KeyOf(string effectId) =>
        effectId.EndsWith(ReadiedSuffix, StringComparison.Ordinal) ? KeyOf(effectId[..^ReadiedSuffix.Length]) is { } plain ? (plain.Key + "Readied", plain.Additive) : null
        : effectId.EndsWith(MovingSuffix, StringComparison.Ordinal) ? KeyOf(effectId[..^MovingSuffix.Length]) is { } still ? (still.Key + MovingSuffix, still.Additive) : null
        : _effects.TryGetValue(effectId, out var key) ? (key, _animations.TryGetValue(key, out var a) && a.Additive) : null;

    /// <summary>Behind an effect's Id: its animation from Ready Stance.</summary>
    public const string ReadiedSuffix = "|readied";

    /// <summary>Behind the Id of a weapon's own strike: its animation when it begins out of a walk (moving_animation MeleeWithStep of a mace, a sword,
    /// a sceptre and a flail), which glides on towards the enemy.</summary>
    public const string MovingSuffix = "|moving";

    /// <summary>The player action's timing: the clip played, its length, the contacts (seconds after the action starts)
    /// and the requested duration; and where the first contact is (model space), null when the data has none or the
    /// clips that may play put it in different places.</summary>
    public sealed record ActionTiming(string Clip, int LengthMs, double[] Contacts, double DurationSeconds,
        (float X, float Y, float Z)? ContactAt = null, Travel? Travel = null);

    /// <summary>
    /// When the client's animation of a player action reaches its contacts. <paramref name="classId"/> is the Characters
    /// Id (its ACT file), <paramref name="effectId"/> the skill's GrantedEffects Id, <paramref name="mainStance"/> /
    /// <paramref name="offStance"/> the hands' ItemStances rows, <paramref name="durationSeconds"/> the action's requested
    /// duration (the action's time, 0x141a48000: (base × speed + added) × action speed). The client's generic action
    /// request (0x141a482a0) passes that duration (+0x4c, present +0x50) and the animation's seed (+8: the action's
    /// sequence + use counter); the chooser 0x141e64d40 picks the pool entry with 0x141e64460 (min/max_duration against
    /// the duration, min/max_speed against length / duration) and plays it at rate length / 1000 / duration
    /// (0x141e64eb9). A `then` chain alternates its parts (<paramref name="partIndex"/>, the one played: the session's
    /// ClipPart); without it a chain whose parts time differently is a gap; so is a pool where more than one entry passes and they differ (the use counter, action
    /// +0x398, is the client's own and not known here).
    /// </summary>
    /// <param name="durationOfHand">For an attack, the duration the client asks for when the played part names a hand
    /// (<see cref="Poe2AttackTime.UsesMainHand"/>: the dual-wield Melee's a / b swings, with_main_hand then with_off_hand),
    /// by the part's tag; null takes <paramref name="durationSeconds"/> for every part.</param>
    public (ActionTiming? Timing, string? Gap) Contact(string classId, string effectId, int? mainStance, int? offStance,
        double durationSeconds, Func<Poe2AttackTime.HandTag, double>? durationOfHand = null, int? partIndex = null)
    {
        var (chain, where, chainGap) = ChainOf(classId, effectId, mainStance, offStance);
        if (chain is null) return (null, chainGap);
        if (partIndex is int only && only < chain.Length) chain = [chain[only]];
        if (!(durationSeconds > 0) || !double.IsFinite(durationSeconds)) return (null, "no action duration");
        ActionTiming? first = null;
        foreach (var part in chain)
        {
            double d = part is [{ Hand: > 0 and var hand }, ..] && durationOfHand is not null
                ? durationOfHand((Poe2AttackTime.HandTag)hand) : durationSeconds;
            if (!(d > 0) || !double.IsFinite(d)) return (null, "no action duration");
            var (t, gap) = PartTiming(part, d);
            if (t is null) return (null, $"{where}: {gap}");
            if (first is null) first = t;
            else if (!first.Contacts.SequenceEqual(t.Contacts, Close))
                return (null, $"{where}: its 'then' parts time differently (their order is not known)");
            else first = Agreed(first, t);
        }
        return (first, null);
    }

    /// <summary>The mean share of its length at which a clip of the effect's pool has its first contact, for a skill whose clip is drawn by the
    /// client's own count of uses (Flicker Strike's three: 115 to 169 of 666 ms); null when one has none. Ours: that the mean stands for the draw.</summary>
    public double? MeanContactShare(string classId, string effectId, int? mainStance, int? offStance)
    {
        if (ChainOf(classId, effectId, mainStance, offStance).Chain is not [var part, ..]) return null;
        var timings = part.Select(e => _clips.TryGetValue(e.Clip, out var clip) ? Timing(e, clip, 1) : null).ToList();
        return timings.Count > 0 && timings.All(t => t is { Contacts.Length: > 0 }) ? timings.Average(t => t!.Contacts[0]) : null;
    }

    /// <summary>The "leeway" and "max_stage" events of a channel's clip (seconds after it starts), played over
    /// <paramref name="durationSeconds"/>: a Perfect Timing counts from the first, and for the skill's window after the second.</summary>
    public (double Leeway, double MaxStage)? PerfectMarks(string classId, string effectId, int? mainStance, int? offStance, double durationSeconds)
    {
        if (ChainOf(classId, effectId, mainStance, offStance).Chain is not [var part, ..] || Passing(part, durationSeconds).Item1 is not { Count: > 0 } passing) return null;
        var marks = passing.Select(p => p.Clip.Perfect is { } at ? (Poe2AnimationClock.EventSeconds(p.Clip.Length, at.From, durationSeconds, clamped: false),
            Poe2AnimationClock.EventSeconds(p.Clip.Length, at.To, durationSeconds, clamped: false)) : default).Distinct().ToList();
        return marks is [({ } leeway, { } most)] ? (leeway, most) : null;
    }

    /// <summary>Whether the file has the events that spend a skill's use before its contact (one written before them has none).</summary>
    public bool HasUseMarks => _clips.Values.Any(c => c.CooldownMark is not null) && _clips.Values.Any(c => c.DashStart is not null);

    /// <summary>
    /// When an action spends its skill's use (seconds after it starts), as the client chooses it at the action's start (0x141c25860):
    /// for <paramref name="rule"/> (<see cref="Poe2Gems.Effect.CooldownAt"/>) 3 the clip's event 0xf41f, for 4 its contact, for 2 the
    /// event 0xf41f wherever it is, else the earliest of the contact, dash_start, leave_ground and, for a strike, the first key frame of
    /// its melee pattern. At null: the clip has none, or there is no clip, so the use is spent as the action starts. Known false: the
    /// clips that may play differ.
    /// </summary>
    public (double? At, bool Known) UseSpentAt(string classId, string effectId, int? mainStance, int? offStance, double durationSeconds,
        int rule, bool strike, Func<Poe2AttackTime.HandTag, double>? durationOfHand = null, int? partIndex = null)
    {
        if (ChainOf(classId, effectId, mainStance, offStance).Chain is not { Length: > 0 } chain) return (null, true);
        if (partIndex is int only && only < chain.Length) chain = [chain[only]];
        var times = new List<double?>();
        foreach (var part in chain)
        {
            double d = part is [{ Hand: > 0 and var hand }, ..] && durationOfHand is not null ? durationOfHand((Poe2AttackTime.HandTag)hand) : durationSeconds;
            if (!(d > 0) || !double.IsFinite(d) || Passing(part, d).Item1 is not { Count: > 0 } passing) return (null, false);
            times.AddRange(passing.Select(p => UseMark(p.Clip, rule, strike) is double ms ? ms / p.Clip.Length * d : (double?)null));
        }
        // The file has whole milliseconds, so the same time in two clips of a pool may differ by that much.
        return times.All(t => t is null == times[0] is null && Math.Abs((t ?? 0) - (times[0] ?? 0)) < 0.002) ? (times[0], true) : (null, false);
    }

    // The marker of a clip (ms from its start), null without one.
    static double? UseMark(Clip clip, int rule, bool strike)
    {
        int? contact = clip.Contacts is [var first, ..] ? first : null;
        if (rule == 4) return contact;
        if (clip.CooldownMark is not null || rule != 2) return rule is 2 or 3 ? clip.CooldownMark : null;
        double before = clip.Length;
        double? at = null;
        foreach (int? mark in (int?[])[contact, clip.DashStart, clip.LeaveGround])
            if (mark < before) at = before = mark.Value;
        // The client compares the key frame, a share of the clip, with the seconds as they are (0x141c25a25).
        if (strike && clip.Patterns is [{ Keys: [[var frame, ..], ..] }, ..] && frame < before / 1000) at = frame * clip.Length;
        return at;
    }

    /// <summary>Whether the file has the stages of the channels that gain them (one written before them has none).</summary>
    public bool HasStages => _clips.Values.Any(c => c.Stages is not null);

    /// <summary>When a channel's clip gains its stages (seconds after it starts), played over <paramref name="durationSeconds"/>; null
    /// without them, or when the clips it may be differ.</summary>
    public double[]? StageMarks(string classId, string effectId, int? mainStance, int? offStance, double durationSeconds) =>
        MarksOf(c => c.Stages, classId, effectId, mainStance, offStance, durationSeconds);

    /// <summary>Whether the file has the steps (one written before them has none).</summary>
    public bool HasSteps => _clips.Values.Any(c => c.Steps is not null);

    /// <summary>When the player steps in an action's clip (its footstepleft and footstepright events, seconds after it starts), as
    /// <see cref="StageMarks"/>.</summary>
    public double[]? StepMarks(string classId, string effectId, int? mainStance, int? offStance, double durationSeconds) =>
        MarksOf(c => c.Steps, classId, effectId, mainStance, offStance, durationSeconds);

    private double[]? MarksOf(Func<Clip, int[]?> events, string classId, string effectId, int? mainStance, int? offStance, double durationSeconds)
    {
        if (ChainOf(classId, effectId, mainStance, offStance).Chain is not [var part, ..] || Passing(part, durationSeconds).Item1 is not { Count: > 0 } passing) return null;
        var marks = passing.Select(p => events(p.Clip)?.Select(at => Poe2AnimationClock.EventSeconds(p.Clip.Length, at, durationSeconds, clamped: false) ?? double.NaN).ToArray()).ToList();
        return marks[0] is { } first && marks.All(m => m is not null && m.SequenceEqual(first, Close)) && !first.Any(double.IsNaN) ? first : null;
    }

    /// <summary>Whether the file says how the client takes the clips' movements.</summary>
    public bool HasMoveEnds => _clips.Values.Any(c => c.Moves is [{ End: not MoveEnd.Unknown }, ..]);

    /// <summary>Whether the file has the windows in which an action turns to a new aim (<see cref="AimWindow"/>).</summary>
    public bool HasAims => _clips.Values.Any(c => c.AimUpdates.Length > 0);

    /// <summary>What to say when the file was written before the aim windows; null when it has them or there is none.</summary>
    public string? OldFile => ClassCount == 0 || HasAims ? null
        : $"[poe2] WARNING: {DefaultPath} is OLD, it has no \"aim\" windows: the client turns the player's shots and blows to a new aim and the server does not, "
            + "so they miss what they are seen to hit. Run python scripts/re/poe2/player_clips.py";

    /// <summary>Whether the file has the clips' glides (one written before them has none).</summary>
    public bool HasGlides => _clips.Values.Any(c => c.Glides is not null);

    /// <summary>Whether the glides have the course of their clip's root.</summary>
    public bool HasCourses => _clips.Values.Any(c => c.Glides?.Any(g => g.Course.Length > 1) == true);

    /// <summary>Whether the movements have the course of their clip's root.</summary>
    public bool HasMoveCourses => _clips.Values.Any(c => c.Moves?.Any(m => m.Course.Length > 1) == true);

    static Glide GlideOf(JsonElement g) => new(g.GetProperty("from").GetInt32(), g.GetProperty("to").GetInt32(), g.GetProperty("units").GetDouble(),
        Enum.Parse<GlideEnd>(g.GetProperty("end").GetString()!), g.TryGetProperty("cells", out var cells) ? cells.GetInt32() : 0,
        g.TryGetProperty("back", out var back) && back.GetBoolean(),
        g.TryGetProperty("curve", out var curve) ? [.. curve.EnumerateArray().Select(p => (p[0].GetDouble(), p[1].GetDouble()))] : [])
        {
            FromWalk = g.TryGetProperty("conditional", out var fromWalk) && fromWalk.GetBoolean(),
            Course = g.TryGetProperty("course", out var course) ? [.. course.EnumerateArray().Select(p => p.GetDouble())] : [],
        };

    /// <summary>Where an action's clip carries the player along, played over <paramref name="durationSeconds"/>; none without such an event,
    /// or when the clips it may be differ.</summary>
    public Carried[] Glides(string classId, string effectId, int? mainStance, int? offStance, double durationSeconds, int? partIndex = null)
    {
        if (ChainOf(classId, effectId, mainStance, offStance).Chain is not { Length: > 0 } chain) return [];
        var part = chain[partIndex is int only && only < chain.Length ? only : 0];
        if (Passing(part, durationSeconds).Item1 is not { Count: > 0 } passing || passing[0].Clip is not { Glides: { } glides } clip) return [];
        if (!passing.All(p => p.Clip.Length == clip.Length && p.Clip.Glides?.SequenceEqual(glides) == true)) return [];
        double At(int ms) => Poe2AnimationClock.EventSeconds(clip.Length, ms, durationSeconds, clamped: false) ?? 0;
        return [.. glides.Select(g => new Carried(At(g.From), At(g.To), clip.Length / 1000.0 / durationSeconds, g))];
    }

    /// <summary>When a strike's dash starts (its clip's event dash_start, seconds after it starts), played over <paramref name="durationSeconds"/>;
    /// null without one, or when the clips it may be differ.</summary>
    public double? DashStartsAt(string classId, string effectId, int? mainStance, int? offStance, double durationSeconds, int? partIndex = null)
    {
        if (ChainOf(classId, effectId, mainStance, offStance).Chain is not { Length: > 0 } chain) return null;
        var part = chain[partIndex is int only && only < chain.Length ? only : 0];
        if (Passing(part, durationSeconds).Item1 is not { Count: > 0 } passing || passing[0].Clip is not { DashStart: { } dash } clip) return null;
        return passing.All(p => p.Clip.Length == clip.Length && p.Clip.DashStart == dash)
            ? Poe2AnimationClock.EventSeconds(clip.Length, dash, durationSeconds, clamped: false) : null;
    }

    /// <summary>Whether the file has the clips' movements (one written before them has none).</summary>
    public bool HasMoves => _clips.Values.Any(c => c.Moves is not null);

    /// <summary>How an action's clip moves the player and while when he dodges (seconds after it starts), played over
    /// <paramref name="durationSeconds"/>; null without a movement, or when the clips it may be differ.</summary>
    public (Stretch[] Moves, double? DodgesUntil)? Movement(string classId, string effectId, int? mainStance, int? offStance, double durationSeconds, int? partIndex = null)
    {
        if (ChainOf(classId, effectId, mainStance, offStance).Chain is not { Length: > 0 } chain) return null;
        var part = chain[partIndex is int only && only < chain.Length ? only : 0];
        if (Passing(part, durationSeconds).Item1 is not { Count: > 0 } passing) return null;
        if (passing[0].Clip is not { Moves: { } moves } clip) return null;
        if (!passing.All(p => p.Clip.Length == clip.Length && p.Clip.Dodge == clip.Dodge && p.Clip.Moves?.SequenceEqual(moves) == true)) return null;
        double At(int ms) => Poe2AnimationClock.EventSeconds(clip.Length, ms, durationSeconds, clamped: false) ?? 0;
        return ([.. moves.Select(m => new Stretch(At(m.From), At(m.To), m.X, m.Y, m.Leaps, m.Bodies, m.End, m.Course.Length > 1 ? m.Course : null))], clip.Dodge is { } dodge ? At(dodge.To) : null);
    }

    /// <summary>When an attack that fires over a stretch of its clip begins and ends to (seconds after it starts: "contact_start" and
    /// "contact_end"); null without them, or when the clips it may be differ.</summary>
    public (double From, double To)? VolleyWindow(string classId, string effectId, int? mainStance, int? offStance, double durationSeconds)
    {
        if (ChainOf(classId, effectId, mainStance, offStance).Chain is not [var part, ..] || Passing(part, durationSeconds).Item1 is not { Count: > 0 } passing) return null;
        var marks = passing.Select(p => p.Clip.Volley is { } at ? (Poe2AnimationClock.EventSeconds(p.Clip.Length, at.From, durationSeconds, clamped: false),
            Poe2AnimationClock.EventSeconds(p.Clip.Length, at.To, durationSeconds, clamped: false)) : default).ToList();
        // The file has whole milliseconds, so the same time in two clips of a pool may differ by that much.
        return marks is [({ } first, { } last), ..] && marks.All(m => m is ({ } a, { } b) && Math.Abs(a - first) < 0.002 && Math.Abs(b - last) < 0.002) ? (first, last) : null;
    }

    static readonly IEqualityComparer<double> Close = EqualityComparer<double>.Create((a, b) => Math.Abs(a - b) < 1e-6, a => 0);

    /// <summary>How many parts the `then` chain of the effect's animation has in the hands' stance; 0 without one.</summary>
    public int Parts(string classId, string effectId, int? mainStance, int? offStance) => ChainOf(classId, effectId, mainStance, offStance).Chain?.Length ?? 0;

    /// <summary>How long the effect's animation is at its clips' own speed (ms), when every clip it may be has one length, in every
    /// stance that has it; null without the animation or when they differ. For actions without a contact (Mount, Dismount).</summary>
    public int? OwnLength(string classId, string effectId)
    {
        if (!_classes.TryGetValue(classId, out var act) || !_characters.TryGetValue(act, out var stances) || KeyOf(effectId) is not { } k) return null;
        var chains = stances.Values.Where(keys => keys.ContainsKey(k.Key)).Select(keys => _chains[keys[k.Key]]).ToList();
        if (chains.Count == 0 || chains.Any(c => c.Length != 1)) return null;
        var lengths = chains.SelectMany(c => c[0]).Select(e => _clips.TryGetValue(e.Clip, out var clip) ? clip.Length : -1).Distinct().ToList();
        return lengths is [> 0] ? lengths[0] : null;
    }

    /// <summary>Whether the player's ACT has the effect's animation in the hands' stance.</summary>
    public bool Has(string classId, string effectId, int? mainStance, int? offStance) =>
        ChainOf(classId, effectId, mainStance, offStance).Chain is not null;

    bool SameTimes(Entry[][] a, Entry[][] b) =>
        ReferenceEquals(a, b) || a.Length == b.Length && a.Zip(b).All(p => p.First.Length == p.Second.Length && p.First.Zip(p.Second).All(e =>
            _clips.GetValueOrDefault(e.First.Clip) is { } x && _clips.GetValueOrDefault(e.Second.Clip) is { } y && x.Length == y.Length && x.Contacts.SequenceEqual(y.Contacts)));

    // The chain the client plays for an effect in the hands' stance, and where (key and stance) for the gaps.
    (Entry[][]? Chain, string? Where, string? Gap) ChainOf(string classId, string effectId, int? mainStance, int? offStance)
    {
        if (!_classes.TryGetValue(classId, out var act) || !_characters.TryGetValue(act, out var stances))
            return (null, null, $"no ACT for class {classId}");
        if (KeyOf(effectId) is not { } k) return (null, null, $"{effectId} has no Animation key");
        // An animal's ACT knows no hands. A bear's has its clips again for when it stands, a wyvern's for when it flies: when it
        // does is not decoded, so a key that times otherwise there is a gap (Maul). Furious Slam's is the one it has on four feet: in the
        // real client it went 5 cells back and then 9 on, both times out of a walk (2026-12-27).
        if (_forms.TryGetValue(effectId.Split('|')[0], out var animal) && _characters.TryGetValue(animal, out var own) && own.TryGetValue("default", out var animalKeys))
            return !animalKeys.TryGetValue(k.Key, out int at) ? (null, null, $"{k.Key} not in {animal}")
                : k.Key != "BearSlam" && own.Values.Any(o => o.TryGetValue(k.Key, out int other) && !SameTimes(_chains[at], _chains[other])) ? (null, null, $"{k.Key} times differently in {animal}'s other stance")
                : (_chains[at], $"{k.Key} in {animal}", null);
        if (Stance(mainStance, offStance) is not { } stance) return (null, null, "unknown ItemStances row");
        if (!stances.TryGetValue(stance, out var keys)) return (null, null, $"stance {stance} not in {act}");
        if (!keys.TryGetValue(k.Key, out int chainIndex)) return (null, null, $"{k.Key} not in stance {stance}");
        return (_chains[chainIndex], $"{k.Key} in {stance}", null);
    }

    /// <summary>
    /// The lock_cancelling windows of a player action (seconds after it starts), from the clip the client plays for it,
    /// scaled as the contacts are (<see cref="Contact"/>; a clip need not have a contact: the dodge roll's has none).
    /// Within a window the client does not let another action cancel this one (the action's vtable +0x290, 0x141986ba0);
    /// past the last window's start it is "past the lock" (+0x2a0, 0x141986e80). Null with a gap when the file predates
    /// the windows, or the pool entries or chain parts that may play lock differently.
    /// </summary>
    public ((double From, double To)[]? Locks, string? Gap) LockWindows(string classId, string effectId, int? mainStance,
        int? offStance, double durationSeconds)
    {
        var (chain, where, chainGap) = ChainOf(classId, effectId, mainStance, offStance);
        if (chain is null) return (null, chainGap);
        if (!(durationSeconds > 0) || !double.IsFinite(durationSeconds)) return (null, "no action duration");
        (double From, double To)[]? first = null;
        foreach (var part in chain)
        {
            var (passing, gap) = Passing(part, durationSeconds);
            if (passing is null) return (null, $"{where}: {gap}");
            foreach (var (_, clip) in passing)
            {
                if (clip.Locks is not { } windows) return (null, $"{where}: no lock windows (player-clips.json written before them)");
                var timed = windows.Select(w => (From: Poe2AnimationClock.EventSeconds(clip.Length, w.From, durationSeconds, clamped: false),
                    To: Poe2AnimationClock.EventSeconds(clip.Length, w.To, durationSeconds, clamped: false))).ToArray();
                if (timed.Any(w => w.From is null || w.To is null)) return (null, $"{where}: a lock window cannot be timed");
                (double, double)[] locks = [.. timed.Select(w => (w.From!.Value, w.To!.Value))];
                if (first is null) first = locks;
                else if (!SameLocks(first, locks))
                    return (null, $"{where}: the clips that may play lock differently (the choice needs the client's use counter)");
            }
        }
        return (first, null);
    }

    /// <summary>A repeated action's shots: when each leaves (seconds after the action starts, the first and then the
    /// repeats) and how much longer the action takes.</summary>
    public sealed record RepeatTiming(double[] Shots, double Longer);

    /// <summary>
    /// When an attack that Barrage lets repeat <paramref name="repeats"/> times shoots (the rapid-fire action's event handler
    /// 0x141d7ca50 and its update 0x141d7b780). In a bow clip's barrage_repeat_zone the clip plays its normal contact, goes
    /// back to the zone's start at the zone's end (0x141d832c0) and plays the zone again for each repeat; with no contact
    /// after the zone's start, the shot is at the start each time. In a spear clip's unleashed_slow_zone the contact itself is
    /// left out: the first shot is at the zone's start, the repeats evenly over it, and the clip is slowed in it so that it
    /// lasts longer by the greater of 0.05 s and 5 % of the action for each repeat (<paramref name="slowed"/>: action +0x3a8).
    /// Null with a gap when the clip has no zone or the clips that may play differ.
    /// </summary>
    public (RepeatTiming? Timing, string? Gap) Repeats(string classId, string effectId, int? mainStance, int? offStance,
        double durationSeconds, int repeats, bool slowed)
    {
        var (chain, where, chainGap) = ChainOf(classId, effectId, mainStance, offStance);
        if (chain is null) return (null, chainGap);
        if (!(durationSeconds > 0) || !double.IsFinite(durationSeconds)) return (null, "no action duration");
        RepeatTiming? first = null;
        foreach (var part in chain)
        {
            var (passing, gap) = Passing(part, durationSeconds);
            if (passing is null) return (null, $"{where}: {gap}");
            foreach (var (entry, clip) in passing)
            {
                double At(int ms) => Poe2AnimationClock.EventSeconds(clip.Length, ms, durationSeconds, clamped: false) ?? 0;
                RepeatTiming timing;
                if (clip.SlowZone is { } slow && !(clip.RepeatZone is { } before && before.From < slow.From))
                {
                    double from = At(slow.From), window = At(slow.To) - from;
                    double longer = slowed ? Math.Max(repeats * RepeatSlowSeconds, repeats * RepeatSlowShare * durationSeconds) : 0;
                    timing = new([.. Enumerable.Range(0, repeats + 1).Select(k => from + k * (window + longer) / repeats)], longer);
                }
                else if (clip.RepeatZone is { } zone)
                {
                    double window = At(zone.To) - At(zone.From);
                    double shot = At(clip.Contacts.Where(c => c >= zone.From && c < zone.To).DefaultIfEmpty(zone.From).First());
                    timing = new([.. Enumerable.Range(0, repeats + 1).Select(k => shot + k * window)], repeats * window);
                }
                else return (null, $"{where}: {entry.Clip} has no repeat zone");
                if (first is null) first = timing;
                else if (Math.Abs(first.Longer - timing.Longer) > 1e-6 || !first.Shots.SequenceEqual(timing.Shots, Close))
                    return (null, $"{where}: the clips that may play repeat differently");
            }
        }
        return (first, null);
    }

    /// <summary>Whether the file has the repeat zones (it was written since they were added).</summary>
    public bool HasRepeatZones => _clips.Values.Any(c => c.RepeatZone is not null);

    /// <summary>What a spear attack's slow zone gains per repeat: seconds (0x141d7d9bf) and share of the action (0x141d7d9d7).</summary>
    public const double RepeatSlowSeconds = 0.05, RepeatSlowShare = 0.05;

    /// <summary>
    /// The damage patterns of the clip the client plays for a player's melee attack (<see cref="Poe2PlayerSwing"/>). The
    /// clips that may play must cover the same: the a and b swings of a weapon differ in the way they sweep, which does not
    /// change what the whole swing covers. Null with a gap when they do not, or a clip has none.
    /// </summary>
    public (Poe2AnimationClips.Pattern[]? Patterns, string? Gap) Swing(string classId, string effectId, int? mainStance,
        int? offStance, double durationSeconds, int? only = null)
    {
        var (chain, where, chainGap) = ChainOf(classId, effectId, mainStance, offStance);
        if (chain is null) return (null, chainGap);
        if (!(durationSeconds > 0) || !double.IsFinite(durationSeconds)) return (null, "no action duration");
        Poe2AnimationClips.Pattern[]? first = null;
        // One strike of a sequence alone (InstanceSessionPoe2.ComboStrikes.cs), else all of them.
        foreach (var part in only is int one && one < chain.Length ? [chain[one]] : chain)
        {
            var (passing, gap) = Passing(part, durationSeconds);
            if (passing is null) return (null, $"{where}: {gap}");
            foreach (var (entry, clip) in passing)
            {
                if (clip.Patterns is not { Length: > 0 } patterns) return (null, $"{where}: {entry.Clip} has no damage pattern");
                if (patterns.Select(Poe2PlayerSwing.Unported).FirstOrDefault(u => u is not null) is { } unported) return (null, $"{where}: {unported}");
                if (first is null) first = patterns;
                else if (!SameCover(first, patterns))
                    return (null, $"{where}: the clips that may play cover different ground");
            }
        }
        return (first, null);
    }

    /// <summary>Whether the effect, or one of its suffixes ("|end"), has an animation.</summary>
    public bool Knows(string effectId) => KeyOf(effectId) is not null;

    internal static bool SameCover(Poe2AnimationClips.Pattern[] a, Poe2AnimationClips.Pattern[] b) =>
        a.Length == b.Length && a.Zip(b).All(p => SameCover(p.First, p.Second));

    static bool SameCover(Poe2AnimationClips.Pattern a, Poe2AnimationClips.Pattern b) =>
        a.Excludes == b.Excludes && a.Shape == b.Shape && a.Rotation == b.Rotation && a.Angle == b.Angle && a.Width == b.Width && a.Fixed == b.Fixed
        && (!a.Fixed || a.Length == b.Length) && a.Offset.SequenceEqual(b.Offset) && a.LocalOffset.SequenceEqual(b.LocalOffset);

    /// <summary>A window in which an action turns to a new aim (seconds after its start; <see cref="Clip.AimUpdates"/>).</summary>
    public readonly record struct AimWindow(double From, double To, double Rate, double Change);

    /// <summary>The windows of an action as long as this; null without a clip. Of clips that may play, those of the first: which one the client
    /// takes needs its use counter, and they differ by some hundredths.</summary>
    public AimWindow[]? AimWindows(string classId, string effectId, int? mainStance, int? offStance, double durationSeconds)
    {
        if (!(durationSeconds > 0) || !double.IsFinite(durationSeconds) || ChainOf(classId, effectId, mainStance, offStance).Chain is not [var part, ..]
            || Passing(part, durationSeconds).Item1 is not { Count: > 0 } passing) return null;
        var clip = passing[0].Clip;
        return [.. clip.AimUpdates.Select(w => new AimWindow((double)w.From / clip.Length * durationSeconds, (double)w.To / clip.Length * durationSeconds, w.Rate, w.Change))];
    }

    static bool SameLocks((double From, double To)[] a, (double From, double To)[] b) =>
        a.Length == b.Length && a.Zip(b).All(p => Math.Abs(p.First.From - p.Second.From) < 1e-6 && Math.Abs(p.First.To - p.Second.To) < 1e-6);

    // The pool entries that pass the duration (0x141e64460), or a gap.
    (List<(Entry Entry, Clip Clip)>?, string?) Passing(Entry[] pool, double duration)
    {
        var passing = new List<(Entry Entry, Clip Clip)>();
        foreach (var e in pool)
        {
            if (!_clips.TryGetValue(e.Clip, out var clip)) return (null, $"clip {e.Clip} unknown");
            double speed = clip.Length / 1000.0 / duration;
            bool ok = !(e.MinDuration is { } a && a > duration) && !(e.MaxDuration is { } b && duration >= b)
                && !(e.MinSpeed is { } c && c > speed) && !(e.MaxSpeed is { } d && speed >= d) && (e.Weight ?? 1) > 0;
            if (ok) passing.Add((e, clip));
        }
        if (passing.Count == 0) return (null, "no pool entry passes the duration");
        if (passing.Any(p => p.Entry.Other)) return (null, $"ACT modifier not modelled on {passing.First(p => p.Entry.Other).Entry.Clip}");
        // A clip asked to last longer than it is long is stretched: the Actor clamps to natural speed only when its
        // resource's slow_animations_go_to_idle (+0x102) is set. The 1.0 constructor clears it (0x14220d9f2 writes the qword
        // 0x3f000000 at +0xfc), no .ot of the player sets it, and with 0 the clamp is skipped (0x142229e4a; the rows clamped
        // whatever it says, Poe2AnimationClock.AlwaysClamped, are hit reactions, not actions).
        return (passing, null);
    }

    (ActionTiming?, string?) PartTiming(Entry[] pool, double duration)
    {
        var (passing, gap) = Passing(pool, duration);
        if (passing is null) return (null, gap);
        var timings = passing.Select(p => Timing(p.Entry, p.Clip, duration)).ToList();
        if (timings.Any(t => t is null)) return (null, $"{passing[timings.FindIndex(t => t is null)].Entry.Clip} has no contact event");
        if (timings.Skip(1).Any(t => !t!.Contacts.SequenceEqual(timings[0]!.Contacts, Close)))
            return (null, "several pool entries pass and time differently (the choice needs the client's use counter)");
        // Where the contact is must not depend on the choice either (Spark's four clips all put it at (0, -65, 0)).
        return (timings.Skip(1).Aggregate(timings[0]!, (all, t) => Agreed(all, t!)), null);
    }

    // What two clips that may play both say beyond their contacts' times.
    static ActionTiming Agreed(ActionTiming a, ActionTiming b) =>
        a with { ContactAt = a.ContactAt == b.ContactAt ? a.ContactAt : null, Travel = a.Clip == b.Clip ? a.Travel : null };

    static ActionTiming? Timing(Entry e, Clip clip, double duration)
    {
        if (clip.Contacts.Length == 0) return null;
        var contacts = clip.Contacts.Select(c => Poe2AnimationClock.EventSeconds(clip.Length, c, duration, clamped: false)).ToArray();
        if (contacts.Any(c => c is null)) return null;
        return new(e.Clip, clip.Length, [.. contacts.Select(c => c!.Value)], duration, clip.ContactAt, clip.Travel);
    }
}
