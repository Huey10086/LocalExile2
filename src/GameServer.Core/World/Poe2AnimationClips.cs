using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameServer.Core.World;

/// <summary>
/// The monsters' animation clips (data/poe2/animation-clips.json, scripts/re/poe2/animation_clips.py) and the swing timing
/// the client plays from them (<see cref="Swing"/>; PORTING-POE2.md, "Hit timing from animation data"). A swing the data
/// cannot time is a gap: <see cref="Swing"/> says why, and <see cref="NoteGap"/> logs it once per variety and key and
/// counts it.
/// </summary>
public sealed class Poe2AnimationClips
{
    public const string DefaultPath = "data/poe2/animation-clips.json";

    /// <summary>Whether hits follow the animation clock (env <c>Game_POE2_ANIMATION_CLOCK=0</c> turns it off: the
    /// averaged contactMs and the half-way contact of before).</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ANIMATION_CLOCK") != "0";

    /// <param name="Excludes">How many patterns before it keep whom they struck from this one (previous_patterns_to_exclude_from).</param>
    /// <param name="Set">The stat set of the action's effect the strike deals its damage by (<c>damage_statset_index</c>, client
    /// 0x141d540e0: 0 the main set, n the n-th further one); null when the pattern names none.</param>
    /// <param name="Stays">Its sweep does not go with an actor that the clip moves (move_with_initiator false, is_detached), as every other does.</param>
    /// <param name="Anew">When it begins, whether the swing's place and direction are taken anew (client 1.0.1, 0x141d67d50): 1 defer_damage_prediction,
    /// without which they stay the start's; 2 update_target_direction, also when he stands where he stood; 4 always_face_target_location.</param>
    public sealed record Pattern(string? Shape, string? Direction, double Rotation, double Angle, double Length, double Width,
        double XScale, double[] Offset, double[] LocalOffset, double[][] Keys, bool Stage = false, bool Fixed = false, int Excludes = 0,
        int? Set = null, bool Stays = false, int[]? Push = null, int Anew = 0);

    /// <param name="ContactAt">Where each "contact" of <paramref name="Events"/> is (x, y: model space, world units; null
    /// for one without a position).</param>
    /// <param name="ContactRef">Its second point in the same way ("contact_ref"; null for one without).</param>
    /// <param name="ContactUp">How high above the ground (world units) each of <paramref name="ContactAt"/> is; null in a file from before it was read.</param>
    /// <param name="Root">Its root motion: how far ahead (world units) the clip has its object, evenly spaced over its length.</param>
    /// <param name="At">Where its other named events are, in the same way ("at"; null in a file from before it was read).</param>
    /// <param name="Aims">When it takes the action's aim along to its target, [from ms, to ms, degrees a second (0: at once), change].</param>
    /// <param name="Faces">When it turns the object alone to its target, the action's aim staying: [from ms, to ms, left, range, right], as the "face" of <see cref="Turn"/>.</param>
    public sealed record Clip(int Length, Dictionary<string, int[]>? Events = null, int[]? Trail = null, int[]? Slow = null,
        Pattern[]? Patterns = null, float[]?[]? ContactAt = null, float[]?[]? ContactRef = null, Move[]? Moves = null, Turn[]? Turns = null,
        float[]? Root = null, double[][]? Aims = null, Dictionary<string, float[]?[]>? At = null,
        float?[]? ContactUp = null, double[][]? Faces = null)
    {
        /// <summary>Where the n-th event of a name is; null when the data has no position for it.</summary>
        public StrikePlace? PlaceOf(string name, int n) => name == "contact" ? Strike(n)
            : At?.GetValueOrDefault(name) is { } at && n < at.Length && at[n] is [float x, float y, .. var second] ? new(x, y, second is [float tx, float ty] ? (tx, ty) : null) : null;

        /// <summary>Where the n-th contact strikes; null when the data has no position for it.</summary>
        public StrikePlace? Strike(int n) => ContactAt is { } at && n < at.Length && at[n] is [float x, float y]
            ? new(x, y, ContactRef is { } to && n < to.Length && to[n] is [float tx, float ty] ? (tx, ty) : null) : null;

        /// <summary><see cref="Moves"/> as the straight ways they are when the event has its own vector, and one that follows the clip's
        /// root motion instead (a path of more than two points) with that path; none that goes nowhere.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public BodyMove[]? BodyMoves => Moves?.Where(m => m.Path.Length > 2 || m.Path is [_, var end] && (end[1] != 0 || m.Side != 0))
            .Select(m => new BodyMove(m.From, m.To, m.Side, -m.Path[^1][1], m.Mode, m.Turns, m.ToTarget)
                { Path = m.Path.Length > 2 ? m.Path : null }).ToArray() is { Length: > 0 } ways ? ways : null;
    }

    /// <summary>A MoveEventType event of a clip: the client moves the object itself while an action plays it
    /// (PORTING-POE2.md, "A clip that moves its actor").</summary>
    /// <param name="Path">[ms, units ahead since the move's start], the last one the whole way.</param>
    /// <param name="Mode">What stops it: "Everything" (walls and bodies), "Terrain" (walls), ...</param>
    /// <param name="Turns">A turn of the facing aims the rest again.</param>
    /// <param name="ToTarget">It stops at the action's target.</param>
    /// <param name="Dash">It goes by the action's own step in place of the path.</param>
    public sealed record Move(int From, int To, string Mode, double[][] Path, bool Turns = false, bool ToTarget = false,
        bool Dash = false, int Push = 0, double Side = 0);

    /// <summary>A clip's own move of the object (<see cref="Clip.BodyMoves"/>): its vector (world units, ahead is -y) over
    /// <paramref name="At"/> to <paramref name="End"/> (ms) and what stops it. <paramref name="Steers"/>: its way turns with
    /// the object while it lasts; else it keeps the direction of its start. <paramref name="ToTarget"/>: towards the target.</summary>
    public sealed record BodyMove(int At, int End, double X, double Y, string Stops, bool Steers = false, bool ToTarget = false)
    {
        /// <summary>The way it goes along the clip's root motion ([ms of the clip, units ahead since its start]); null: straight, at one speed.</summary>
        public double[][]? Path { get; init; }

        /// <summary>How far ahead <see cref="Path"/> has it at a time of the clip (ms).</summary>
        public double Ahead(double ms)
        {
            if (Path is not { Length: > 0 } path) return 0;
            if (ms <= path[0][0]) return path[0][1];
            for (int n = 1; n < path.Length; n++)
                if (ms <= path[n][0])
                    return path[n - 1][1] + (path[n][1] - path[n - 1][1]) * (ms - path[n - 1][0]) / Math.Max(1e-9, path[n][0] - path[n - 1][0]);
            return path[^1][1];
        }
    }

    /// <summary>How the object turns over <paramref name="At"/> to <paramref name="End"/> (ms): "update" [rate, change, _, _, _, left, right] (the last two instead of the rate, when one is above 0),
    /// "face" [left, range, right], "rotate" [degrees, _] (degrees a second, 0 at once; animation_clips.py).</summary>
    public sealed record Turn(int At, int End, string Kind, float[] Data);


    public sealed record Rig(string? Amd, Dictionary<string, Clip> Clips);

    public sealed record Entry(string Clip, double? Weight = null, double? Speed = null,
        [property: JsonPropertyName("attack_time")] double? AttackTime = null,
        [property: JsonPropertyName("min_speed")] double? MinSpeed = null,
        [property: JsonPropertyName("max_speed")] double? MaxSpeed = null,
        [property: JsonPropertyName("min_duration")] double? MinDuration = null,
        [property: JsonPropertyName("max_duration")] double? MaxDuration = null,
        [property: JsonPropertyName("max_slow_time")] double? MaxSlowTime = null,
        double? Variation = null, string[]? Other = null);

    public sealed record Key(Entry[]? Pool = null, Entry[][]? Then = null, string? Ref = null);

    /// <summary>A variety's clips. <paramref name="Stance"/> is its MonsterVarieties Stance (the ACT stance the client
    /// creates it in, e.g. Beira's "stance2", whose only key is her pre-emerge Idle); null: the ACT's top level.
    /// <paramref name="StanceActs"/>: what each other stance plays otherwise than <paramref name="Acts"/> (null: not at all), "stance1" the top level
    /// once a creation stance is left (<see cref="InStance"/>); null in a file from before it was read. <paramref name="StanceNumber"/>: that stance's place in its ACT, as the creation data names it.</summary>
    public sealed record Variety(string[] Aos, bool? SlowToIdle, bool UsesAnimationLength, Dictionary<string, Key> Acts,
        Dictionary<string, string>? Skills = null, string? Stance = null, Dictionary<string, string>? Asks = null,
        Dictionary<string, string[]>? Stances = null, int? EmergeMs = null, Dictionary<string, Dictionary<string, Key?>>? StanceActs = null, byte? StanceNumber = null);

    /// <summary>
    /// Whether an ACT key the variety's ACT lacks is played as its Animation.dat fallback (env
    /// <c>Game_POE2_ANIMATION_FALLBACK=0</c> turns it off: such a key is a gap, as before). The client's ACT lookup
    /// 0x141e63680 binary-searches the actor's stance entries for the asked row and, when the ACT lacks it, reads the
    /// row's +0xa (0x141e63905: the shared schema's "Mainhand_AnimationKey"), turns it into a row index (0x14261af40) and
    /// looks that up instead, recursively; with no fallback nothing plays (PlayAnimation 0x141e66040 leaves at
    /// 0x141e66237). Live (poe2-hit-timing.js on PlayAnimation, logs of 2026-11-30 and 2026-12-01): every MeleeCombo
    /// asked by MeleeUrchin1 and SlingUrchin1 played row 1 Melee, every DeathWhileMoving of the Fungus zombies Death.
    /// </summary>
    public static bool FallbacksEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ANIMATION_FALLBACK") != "0";

    /// <summary>
    /// Whether a key with a `then` chain is timed only when all its parts time it alike (env
    /// <c>Game_POE2_ACT_THEN_PARTS=0</c>: by its first part, which is how the statement form was timed before the
    /// generator read it). An ACT writes the chain inline (`Melee = "a" then "b";`) or as statements (`Melee =
    /// "attack_02"; then "attack_01";`: the statement parser 0x142937c90 reads `then` at 0x14293864f, calls the key
    /// builder's vtable +0x20 and parses the next part with 0x1429376c0); 91 moves of the Act 1-3 packs' monsters play
    /// one whose parts time differently (monster_hit_timing_audit.py). Which part a swing plays was not found
    /// (the ACT entry's +0x21c redirect in the lookup 0x141e63680 is the moving-animation row, taken while the actor
    /// moves during its action, 0x14197b890 → 0x141e50a00, not a `then` part), so a chain whose parts differ is a gap.
    /// </summary>
    public static bool ThenPartsMustAgree { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ACT_THEN_PARTS") != "0";

    /// <summary>
    /// Whether a monster's swing of a `then` chain is timed by the chain's first part (env
    /// <c>Game_POE2_ACT_THEN_FIRST</c>; on unless "0", which falls back to <see cref="ThenPartsMustAgree"/>). Decoded
    /// statically on Steam build 26744644 (PORTING-POE2.md, "ACT `then` chains"): `then` (the key builder 0x141d34440 sets
    /// its +0x8c, and 0x141d34ae0 links a new ACT entry to the last one's +0x230 with index +0x22c = last + 1) makes the
    /// key a linked list of entries. The Actor keeps a record of the last base-layer play (+0x8b0: row, entry, "is a
    /// chain"; the previous one at +0x8c8). The resolver 0x141e63160 plays the head (part 0) unless the record is a
    /// chain of the same length (or the record's Animation row lists the asked row), and then plays the record's index;
    /// the record steps to the next part (wrapping to the head, 0x141e50340; held at the last with stat 0x4a04) only
    /// when the base animation is replaced (0x141e502d0 from 0x141e5aba0), which then records the new base row through
    /// PlayAnimation 0x141e66040 → 0x141e635d0. So any other base animation between two swings (the stance idle the
    /// actor returns to when an action ends, a walk) resets the chain, and a monster the server orders one action
    /// after the previous one ended plays part 0. (That last step was wrong: <see cref="ThenNextPart"/>.)
    /// </summary>
    public static bool ThenFirstPart { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ACT_THEN_FIRST") != "0";

    /// <summary>
    /// Whether a swing that follows the last one of a `then` chain closely is timed by the chain's next part (env
    /// <c>Game_POE2_ACT_THEN_NEXT</c>, on unless "0"). Read from the 1.0 client (build 27491293) and recorded. The actor keeps two
    /// records, the base animation it plays (+0x8d0) and a chain it played before that (+0x8e8), which counts for
    /// <see cref="ChainSeconds"/> after another animation took over (0x142226ae0 sets +0x8c8 to 0.6, the actor's update 0x142213390
    /// takes each frame from it and clears the record at 0). The resolver 0x142226580 goes on with either record when it is a chain
    /// with as many parts as the asked one (0x142208de0), with the part after the one played, the first after the last. So neither the
    /// idle nor a walk between two swings ends the chain, only the time. In the films of 2026-12-26 and 27 every swing up to 0.47 s
    /// after the last one played the next part (Yama, Azarian, Draven, Rathbreaker, the Bramblegast's three), and one at 0.65 s
    /// (Nero) the first. Not modelled: an Animation row that lists the asked one as its continuation.
    /// </summary>
    public static bool ThenNextPart { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ACT_THEN_NEXT") != "0";

    /// <summary>How long (seconds) after a swing of a `then` chain ended the next one goes on with it (<see cref="ThenNextPart"/>).</summary>
    public const double ChainSeconds = 0.6;

    private const string ThenMark = " then ";

    /// <summary>How many parts the `then` chain has that a variety plays for an ACT key; 1 without a chain.</summary>
    public int ChainParts(string varietyId, string key) =>
        ThenFirstPart && ThenNextPart && Known(varietyId, out var v) && PlayedKey(v, key) is { } played && ActOf(v, played) is { Then: { Length: > 0 } then }
            ? then.Length + 1 : 1;

    /// <summary>The key of a chain's part (0 the first, which is the key itself): every reader of a clip here takes it as any other key.</summary>
    public string ChainKey(string varietyId, string key, int part) =>
        part > 0 && part < ChainParts(varietyId, key) ? PlayedKey(varietyId, key) + ThenMark + part.ToString(System.Globalization.CultureInfo.InvariantCulture) : key;

    // The ACT entry of a key, or of a chain's part (ChainKey).
    static Key? ActOf(Variety v, string key) =>
        v.Acts.TryGetValue(key, out var k) ? k
            : key.IndexOf(ThenMark, StringComparison.Ordinal) is > 0 and var at && v.Acts.TryGetValue(key[..at], out var chain)
                && int.TryParse(key.AsSpan(at + ThenMark.Length), out int part) && chain.Then is { } then && part >= 1 && part <= then.Length ? new Key(then[part - 1]) : null;

    // The `then` parts a swing is timed by: the first only (ThenFirstPart), else every part that must agree.
    static Entry[][] TimedParts(Entry[] pool, Key k) =>
        !ThenFirstPart && ThenPartsMustAgree ? [pool, .. k.Then ?? []] : [pool];

    /// <summary>Whether the clips file has the variety.</summary>
    public bool HasVariety(string varietyId) => Known(varietyId, out _);

    /// <summary>The ACT key the client plays when an action asks a variety for <paramref name="key"/>: the key itself when
    /// the variety's ACT has it, else its Animation.dat fallback chain's first key the ACT has (MeleeCombo → Melee,
    /// OffFrenzy → Frenzy, SpellAreaOfEffectFire → SpellProjectileFire → SpellProjectile → SpellAreaOfEffect); null when
    /// none is there (the client plays nothing) or the variety is unknown.</summary>
    public string? PlayedKey(string varietyId, string key) =>
        Known(varietyId, out var v) ? PlayedKey(v, key) : null;

    string? PlayedKey(Variety v, string key)
    {
        string? k = key;
        for (int hop = 0; hop < 32 && k is not null; hop++)
        {
            if (ActOf(v, k) is not null) return k;
            if (!FallbacksEnabled) return null;
            k = _fallbacks.GetValueOrDefault(k);
        }
        return null;
    }

    /// <summary>The key the client asks for when a variety's GrantedEffects row starts as an action: its Animation, else its
    /// action class's ("skills", "asks"); null when not known.</summary>
    public string? AskedKey(string varietyId, int effect) =>
        KeyOf(varietyId, effect) ?? (Known(varietyId, out var v)
            ? v.Asks?.GetValueOrDefault(effect.ToString(System.Globalization.CultureInfo.InvariantCulture)) : null);

    /// <summary>Whether the client finds an animation for a key, or for one of its fallbacks, in a stance of the actor (null:
    /// the ACT's top level only; "*": any stance). An older file has no "stances": the keys of the creation stance count.</summary>
    public bool Finds(Variety v, string key, string? stance)
    {
        bool In(string? s, string k) => s is not null && v.Stances is { } all
            && all.Any(x => string.Equals(x.Key, s, StringComparison.OrdinalIgnoreCase) && x.Value.Contains(k, StringComparer.Ordinal));
        string? k = key;
        for (int hop = 0; hop < 32 && k is not null; hop++)
        {
            if (v.Acts.ContainsKey(k) && !(v.Stance is not null && In(v.Stance, k)) || In(stance, k)
                || stance == Poe2ActionStart.AnyStance && (v.Acts.ContainsKey(k) || v.Stances?.Values.Any(x => x.Contains(k, StringComparer.Ordinal)) == true)) return true;
            k = _fallbacks.GetValueOrDefault(k);
        }
        return false;
    }

    /// <summary>The ACT key a variety's GrantedEffects row plays (its Animation row's Id), or null (no row, or a row
    /// without an Animation: InstanceSessionPoe2.DefaultMeleeKey covers the plain melee).</summary>
    public string? KeyOf(string varietyId, int effect) =>
        Known(varietyId, out var v) && v.Skills?.GetValueOrDefault(effect.ToString(System.Globalization.CultureInfo.InvariantCulture)) is { } k ? k : null;

    /// <summary>What a strike of each stat set of an effect deals (1/10000 of the hit; the main set first), null where it is
    /// open (animation-clips.json "strikeShares").</summary>
    public sealed record EffectShares(int Effect, int?[] Shares);

    /// <summary>
    /// What each strike of a swing deals of the hit the main stat set gives, for a clip whose damage patterns name their
    /// stat sets (<see cref="Pattern.Set"/>): such a clip is a combo whose every pattern strikes for itself (the client sweeps
    /// each pattern on its own and keeps its own list of whom it struck: 0x141d58a70, 0x141d54810), a pattern that names none
    /// with the main set. Null when no pattern names one, or when a share is not known: the swing then hits once, as the
    /// server did for all (what the unnamed patterns of a clip do together is open). Null for all without <see cref="SweepHits"/>.
    /// </summary>
    public double[]? StrikeShares(string? effect, IReadOnlyList<int?> sets) =>
        effect is not null && _shares.TryGetValue(effect, out var e) ? StrikeShares(e, sets) : null;

    /// <inheritdoc cref="StrikeShares(string?, IReadOnlyList{int?})"/>
    public double[]? StrikeShares(int effect, IReadOnlyList<int?> sets) =>
        _sharesByRow.TryGetValue(effect, out var e) ? StrikeShares(e, sets) : null;

    double[]? StrikeShares(EffectShares e, IReadOnlyList<int?> sets)
    {
        if (!SweepHits || sets.All(s => s is null) || e.Shares is not [int main and > 0, ..]) return null;
        var shares = new double[sets.Count];
        for (int p = 0; p < shares.Length; p++)
        {
            // An index the effect has no set for is the main one (0x141d540e0 logs an error and returns 0).
            int set = sets[p] is int n && n < e.Shares.Length ? n : 0;
            if (e.Shares[set] is not int share) return null;
            shares[p] = Math.Max(0, share) / (double)main;
        }
        return shares;
    }

    sealed record FileData(string? Build, Dictionary<string, JsonElement>? Animations, Dictionary<string, Rig>? Rigs,
        Dictionary<string, Variety>? Varieties, Dictionary<string, string>? Fallbacks, Dictionary<string, EffectShares>? StrikeShares,
        Dictionary<string, TableCharge>? TableCharges = null);

    /// <summary>How a table_charge skill runs (its TableCharge row): whether ChargeStart comes first, its speed (world units a
    /// second), how many cells past its target its aim lies, and the least and the most distance its action starts from (the row's _8 and _9,
    /// read by the class's slots +0x270 and +0x278, 1.0 0x14169e600 and 0x14169e620; null in an older file). <c>Speed</c> only paces its clip: the run goes at
    /// the actor's own movement speed with <c>Haste</c> percent more, which grows by <c>HasteASecond</c> up to <c>HasteMost</c> (0x141c90130, 0x141c8ed0b;
    /// the row's _18, _20 and _19; null in an older file, whose runs go at Speed as before). <c>Push</c>: where its run pushes those in its way
    /// (<see cref="Poe2Shove.Push"/>, the row's _31, 0x141c9f5ed; 0, also in an older file: straight away). <c>Onward</c> (_13): past its goal it runs on to the end of its
    /// clip's loop (0x141c9fa30, 0x141c9e8c0). <c>Through</c> (_12): its hit on the target it names does not stop it (0x141c9fb70; null in an older file: nothing is known). <c>Passes</c>
    /// (_29 not set): actors do not stop it (0x141c9f1b0). <c>Reach</c> (_23): the cells round it its hit takes (0x141c9fad0). <c>Length</c> and <c>Takes</c>
    /// (_1, world units, and _2): what its clip goes by (<see cref="Poe2TableCharge"/>).</summary>
    public sealed record TableCharge(bool Start, double Speed, double Past, int? Near = null, int? Far = null, int? Haste = null, int HasteMost = 0, int HasteASecond = 0,
        int Push = 0, bool Onward = false, bool? Through = null, bool Passes = false, int Reach = 0, double Length = 0, double Takes = 0);

    /// <summary>The TableCharge rows by their number, a skill's SkillId (empty for an older file).</summary>
    public IReadOnlyDictionary<string, TableCharge> TableCharges { get; init; } = new Dictionary<string, TableCharge>();

    readonly Dictionary<string, Variety> _varieties;
    readonly Dictionary<string, Rig> _rigs;
    readonly Dictionary<string, (int Row, bool Second)> _animations;
    readonly Dictionary<string, string> _fallbacks;
    readonly Dictionary<string, EffectShares> _shares;
    readonly Dictionary<int, EffectShares> _sharesByRow;

    /// <param name="fallbacks">Animation.dat Id → its fallback's Id (animation-clips.json "fallbacks"; an older file has
    /// none, and every key the ACT lacks is then a gap).</param>
    /// <param name="shares">GrantedEffects Id → its stat sets' shares (an older file has none: every swing then hits once).</param>
    public Poe2AnimationClips(Dictionary<string, Variety> varieties, Dictionary<string, Rig> rigs,
        Dictionary<string, (int Row, bool Second)> animations, Dictionary<string, string>? fallbacks = null,
        Dictionary<string, EffectShares>? shares = null)
    {
        _varieties = new(varieties, StringComparer.OrdinalIgnoreCase);
        _rigs = new(rigs, StringComparer.OrdinalIgnoreCase);
        _animations = new(animations, StringComparer.Ordinal);
        _fallbacks = new(fallbacks ?? [], StringComparer.Ordinal);
        _shares = new(shares ?? [], StringComparer.Ordinal);
        _sharesByRow = _shares.Values.ToDictionary(e => e.Effect);
    }

    /// <summary>Whether each sweep of a monster's combo hits for itself (<see cref="StrikeShares(string?, IReadOnlyList{int?})"/>): env
    /// Game_POE2_MONSTER_SWEEP_HITS, on unless "0". That the official server deals each of them is inferred.</summary>
    public bool SweepHits { get; init; } = SweepHitsByDefault;

    static readonly bool SweepHitsByDefault = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_SWEEP_HITS") != "0";

    /// <summary>The effects whose stat sets' shares the file has (0: a file from before they were read).</summary>
    public int ShareCount => _shares.Count;

    public static readonly Poe2AnimationClips Empty = new([], [], []);

    // Identifies the animation data only. A standalone export can predate the installed client.
    public string? SourceBuild { get; private init; }

    public int VarietyCount => _varieties.Count;

    /// <summary>How many Animation.dat fallbacks the file carries (0 for a file written before they were).</summary>
    public int FallbackCount => _fallbacks.Count;

    static Poe2AnimationClips? _shared;

    /// <summary>The file at <see cref="DefaultPath"/>, loaded once (empty without it).</summary>
    public static Poe2AnimationClips Shared => _shared ??= Load();

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static Poe2AnimationClips Load(string path = DefaultPath) => File.Exists(path) ? Parse(File.ReadAllText(path)) : Empty;

    /// <param name="sweepHits"><see cref="SweepHits"/>, for a test; null: as the environment says.</param>
    public static Poe2AnimationClips Parse(string json, bool? sweepHits = null)
    {
        var f = JsonSerializer.Deserialize<FileData>(json, JsonOptions);
        var animations = new Dictionary<string, (int, bool)>();
        foreach (var (id, v) in f?.Animations ?? [])
            if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 2)
                animations[id] = (v[0].GetInt32(), v[1].GetBoolean());
        return new(f?.Varieties ?? [], f?.Rigs ?? [], animations, f?.Fallbacks, f?.StrikeShares)
            { SweepHits = sweepHits ?? SweepHitsByDefault, TableCharges = f?.TableCharges ?? [], SourceBuild = f?.Build };
    }

    public Variety? VarietyOf(string id) => Known(id, out var v) ? v : null;

    const char InStanceMark = '#';
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, Variety> _inStance = new(StringComparer.OrdinalIgnoreCase);

    bool Known(string id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Variety? v) => _varieties.TryGetValue(id, out v) || _inStance.TryGetValue(id, out v);

    /// <summary>
    /// The name every lookup here takes for a variety that has changed to an ACT stance ("stance3"; "stance1": the ACT's top level): a stance's
    /// block replaces keys of the same name, so its clips, their lengths and their events are others (the Crowbell's Flurry, 2500 ms with contacts at
    /// 777 and 1484, is bell_combo_01 of 4000 ms in stance3; recorded 2026-12-27, our client). The variety's own name when
    /// `stance` is null or the one it is created in, when that stance plays nothing otherwise, and with a file that does not say.
    /// </summary>
    public string InStance(string varietyId, string? stance)
    {
        if (stance is null || !_varieties.TryGetValue(varietyId, out var v) || stance == v.Stance || v.StanceActs?.GetValueOrDefault(stance) is not { Count: > 0 } other) return varietyId;
        string name = varietyId + InStanceMark + stance;
        _inStance.GetOrAdd(name, _ =>
        {
            var acts = new Dictionary<string, Key>(v.Acts);
            foreach (var (key, entry) in other)
                if (entry is null) acts.Remove(key);
                else acts[key] = entry;
            return v with { Acts = acts };
        });
        return name;
    }

    /// <summary>The variety's own name of an <see cref="InStance"/> one.</summary>
    public static string WithoutStance(string varietyId) => varietyId.IndexOf(InStanceMark) is >= 0 and var at ? varietyId[..at] : varietyId;

    // The clips a variety may play for an ACT key, on each of its rigs; empty when one is not known.
    List<Clip> ClipsOf(string varietyId, string key)
    {
        if (!Known(varietyId, out var v) || ActOf(v, PlayedKey(v, key) ?? key)?.Pool is not { } pool) return [];
        var clips = v.Aos.SelectMany(ao => pool.Select(e => ClipOf(ao, e.Clip))).ToList();
        return clips.Contains(null) ? [] : [.. clips.OfType<Clip>()];
    }

    /// <summary>When the clip a variety plays for a key has its user die or removed (its first "die" or "delete" event), as a share of the
    /// clip's length; null when one of the clips it may play has neither.</summary>
    public double? UserEndsAt(string varietyId, string key)
    {
        double? share = null;
        foreach (var c in ClipsOf(varietyId, key))
        {
            var ends = (c.Events ?? []).Where(e => e.Key is "die" or "delete").SelectMany(e => e.Value).ToList();
            if (ends.Count == 0 || c.Length <= 0) return null;
            share = Math.Min(share ?? 1, (double)ends.Min() / c.Length);
        }
        return share;
    }

    /// <summary>Whether a clip a variety may play for a key has an event of that name.</summary>
    public bool HasEvent(string varietyId, string key, string name) => ClipsOf(varietyId, key).Any(c => c.Events?.ContainsKey(name) == true);

    /// <summary>A clip a variety may play for a key that has no event of that name; null when all have it or one is not known.</summary>
    public string? Lacks(string varietyId, string key, string name)
    {
        if (!Known(varietyId, out var v) || ActOf(v, PlayedKey(v, key) ?? key)?.Pool is not { } pool || ClipsOf(varietyId, key).Count == 0) return null;
        return v.Aos.SelectMany(ao => pool.Where(e => ClipOf(ao, e.Clip)!.Events?.GetValueOrDefault(name) is not { Length: > 0 })).FirstOrDefault()?.Clip;
    }

    /// <summary>Whether a variety plays for a key only clips that its ACT has for a death.</summary>
    public bool PlaysDeath(string varietyId, string key)
    {
        if (!Known(varietyId, out var v) || ActOf(v, PlayedKey(v, key) ?? key)?.Pool is not { Length: > 0 } pool) return false;
        var deaths = v.Acts.Where(a => a.Key.StartsWith("Death", StringComparison.Ordinal)).SelectMany(a => a.Value.Pool ?? []).Select(e => e.Clip).ToHashSet(StringComparer.Ordinal);
        return pool.All(e => deaths.Contains(e.Clip));
    }

    /// <summary>The one clip a variety plays for a key whatever the client draws: its pool has one entry, no part follows, and it moves the object
    /// alike on every rig it may have; null otherwise.</summary>
    public Clip? OnlyClip(string varietyId, string key, string? model)
    {
        if (!Known(varietyId, out var v) || ActOf(v, PlayedKey(v, key) ?? key) is not { Pool: [var only] } k || k.Then is { Length: > 0 }) return null;
        Clip? found = null;
        foreach (var ao in model is not null && v.Aos.Contains(model, StringComparer.OrdinalIgnoreCase) ? [model] : v.Aos)
        {
            if (ClipOf(ao, only.Clip) is not { } clip || found is not null && !SameWay(found, clip)) return null;
            found ??= clip;
        }
        return found;

        static bool SameWay(Clip a, Clip b) => a.Length == b.Length && (a.Root ?? []).SequenceEqual(b.Root ?? [])
            && (a.BodyMoves ?? []).Select(m => (m.At, m.End, m.X, m.Y, m.Stops)).SequenceEqual((b.BodyMoves ?? []).Select(m => (m.At, m.End, m.X, m.Y, m.Stops)));
    }

    public Clip? ClipOf(string ao, string clip) => _rigs.TryGetValue(ao, out var r) ? r.Clips.GetValueOrDefault(clip) : null;

    /// <summary>The damage patterns of a clip of a variety, on the first of its AOFiles that has it; none when it has none.</summary>
    public Pattern[] PatternsOf(string varietyId, string clip) =>
        Known(varietyId, out var v) ? v.Aos.Select(ao => ClipOf(ao, clip)?.Patterns).FirstOrDefault(p => p is not null) ?? [] : [];

    /// <summary>The length (ms) of the clip a variety plays for an ACT key (its pool's entries must agree on every
    /// AOFile), or null when the data does not say (a stance change's emerge: Draven's ChangeToStance1 = emerge_01).</summary>
    public int? KeyLengthMs(string varietyId, string key)
    {
        if (!Known(varietyId, out var v) || ActOf(v, PlayedKey(v, key) ?? key) is not { } k
            || k.Pool is not { Length: > 0 } pool) return null;
        int? length = null;
        foreach (var ao in v.Aos)
            foreach (var e in pool)
            {
                if (ClipOf(ao, e.Clip) is not { } c) return null;
                if (length is int l && l != c.Length) return null;
                length = c.Length;
            }
        return length;
    }

    /// <summary>The times (ms) of a named event (StandardEventType: Beira's raise_freeze_01 has <c>stop_beams</c> 2424 and
    /// <c>revive_wave</c> 3634) in the clip a variety plays for an ACT key, when every pool entry on every AOFile gives the
    /// same ones; null otherwise or without the event.</summary>
    public int[]? KeyEventMs(string varietyId, string key, string eventName)
    {
        if (!Known(varietyId, out var v) || ActOf(v, PlayedKey(v, key) ?? key) is not { } k
            || k.Pool is not { Length: > 0 } pool) return null;
        int[]? times = null;
        foreach (var ao in v.Aos)
            foreach (var e in pool)
            {
                if (ClipOf(ao, e.Clip)?.Events?.GetValueOrDefault(eventName) is not { Length: > 0 } t) return null;
                if (times is not null && !times.SequenceEqual(t)) return null;
                times = t;
            }
        return times;
    }

    /// <summary>Where each time of <see cref="KeyEventMs"/> is on the model, null for one without a place or that the rigs have in different ones.</summary>
    public IReadOnlyList<StrikePlace?>? KeyEventPlaces(string varietyId, string key, string eventName) =>
        KeyEventMs(varietyId, key, eventName) is { } times && ClipsOf(varietyId, key) is { Count: > 0 } clips
            ? [.. times.Select((_, n) => clips.Select(c => c.PlaceOf(eventName, n)).Distinct().ToList() is [var one] ? one : null)] : null;

    /// <summary>The length (ms) of a named clip of a variety (one its ACT names outside the creation stance's keys:
    /// a stance block's ChangeToStance clip), when every AOFile has it with the same length; else null.</summary>
    public int? ClipLengthMs(string varietyId, string clip)
    {
        if (!Known(varietyId, out var v) || v.Aos.Length == 0) return null;
        int? length = null;
        foreach (var ao in v.Aos)
        {
            if (ClipOf(ao, clip) is not { } c || length is int l && l != c.Length) return null;
            length = c.Length;
        }
        return length;
    }

    /// <summary>A swing as the client plays it: the clip, its length, when its hit lands and how long it lasts (seconds
    /// after the action starts, before the action-speed factor, which <see cref="ActionClock"/> applies), and the event
    /// that gave the hit ("sweep" for a damage pattern, else the event's name).</summary>
    public sealed record SwingTiming(string Ao, string Clip, int LengthMs, double ContactSeconds, double DurationSeconds, string Source)
    {
        /// <summary>Every "contact" event of the clip in order (seconds, as <see cref="ContactSeconds"/>): a clip that
        /// releases several times (Beira's ice_spear_combo_01: five spears at 502, 950, 1400, 1704, 2171 ms) has one per
        /// release; a sweep-timed swing has its contact only.</summary>
        public IReadOnlyList<double> ContactsSeconds { get; init; } = [ContactSeconds];

        /// <summary>For a sweep-timed swing, when each of the clip's damage patterns passes over the target (seconds, as
        /// <see cref="ContactSeconds"/>, which is the earliest), in the clip's order; null for one that never does. Empty
        /// for any other swing.</summary>
        public IReadOnlyList<double?> SweepsSeconds { get; init; } = [];

        /// <summary>The stat set each pattern of <see cref="SweepsSeconds"/> names (<see cref="Pattern.Set"/>).</summary>
        public IReadOnlyList<int?> SweepSets { get; init; } = [];

        /// <summary>How many patterns before each of <see cref="SweepsSeconds"/> keep whom they struck from it
        /// (<see cref="Pattern.Excludes"/>).</summary>
        public IReadOnlyList<int> SweepExcludes { get; init; } = [];

        /// <summary>Where the first "contact" event is (<see cref="Clip.ContactAt"/>); null for a sweep, for an event
        /// without a position, and when the AOFiles the monster may have put it in different places.</summary>
        public StrikePlace? ContactAt { get; init; }

        /// <summary>Where each contact of <see cref="ContactsSeconds"/> is, as <see cref="ContactAt"/>; empty for a sweep.</summary>
        public IReadOnlyList<StrikePlace?> ContactsAt { get; init; } = [];

        /// <summary>How high above the ground each of <see cref="ContactsAt"/> is (<see cref="Clip.ContactUp"/>); empty when the data has none
        /// or the AOFiles the monster may have differ.</summary>
        public IReadOnlyList<float?> ContactsUp { get; init; } = [];
    }

    /// <summary>
    /// The timing of a monster's action <paramref name="key"/> (an ACT key: Melee, Snipe, a skill's Animation), or the
    /// gap that stops it. <paramref name="sequence"/> is the action sequence its 0x1c8 carries (the selector's seed).
    /// <paramref name="model"/> the .ao the monster object names (Animated), when the server set one; without it every
    /// AOFile of the variety must agree. <paramref name="facing"/> and <paramref name="target"/> (cells, from the
    /// monster) place a damage pattern's sweep. <paramref name="attackSeconds"/> is the requested duration for a variety
    /// that does not time its actions by the clip (action_attack_or_cast_time_uses_animation_length unset).
    /// <paramref name="near"/>: a melee whose sweeps all miss the target is timed too, by the sweep that comes nearest to it first
    /// (<see cref="SwingTiming.Source"/> "near"; ours, so that its hit falls while the blow is seen).
    /// </summary>
    public (SwingTiming? Timing, string? Gap) Swing(string varietyId, string key, ushort sequence, string? model,
        (double X, double Y) facing, (double X, double Y) target, double attackSeconds, bool melee,
        Poe2AnimationClock.Reach? reach = null, bool near = false) =>
        Swing(varietyId, key, sequence, null, model, facing, target, attackSeconds, melee, reach, near);

    // The same with the pool entry chosen by the caller (entry), instead of by the selector (the coverage report).
    (SwingTiming? Timing, string? Gap) Swing(string varietyId, string key, ushort sequence, int? entry, string? model,
        (double X, double Y) facing, (double X, double Y) target, double attackSeconds, bool melee,
        Poe2AnimationClock.Reach? reach = null, bool near = false)
    {
        if (!Known(varietyId, out var v)) return (null, "no clips for the variety");
        string asked = key;
        bool byClip = ByClip(varietyId, v, key);
        key = PlayedKey(v, key) ?? key;
        if (ActOf(v, key) is not { } k || k.Pool is not { Length: > 0 } pool)
            return (null, !FallbacksEnabled || !_fallbacks.ContainsKey(asked)
                ? $"no ACT key {asked}" : $"no ACT key {asked} nor its Animation.dat fallbacks (the client plays nothing)");
        // A `then` chain's parts (`Melee = "attack_02"; then "attack_01";`): the client plays the first after any other
        // base animation (ThenFirstPart); with it off, the swing is timed only when every part times it alike.
        Entry[][] parts = TimedParts(pool, k);
        if (parts.SelectMany(p => p).FirstOrDefault(e => e.Other is { Length: > 0 } || e.Speed is not null || e.Variation is not null) is { } odd)
            return (null, $"{key}: ACT modifier not modelled on {odd.Clip}");
        var aos = model is not null && v.Aos.Contains(model, StringComparer.OrdinalIgnoreCase) ? [model] : v.Aos;
        if (aos.Length == 0) return (null, "no AOFiles");
        SwingTiming? first = null;
        foreach (var part in parts)
            foreach (var ao in aos)
            {
                var (t, gap) = SwingOn(v, byClip, ao, key, part, sequence, part == pool ? entry : null, facing, target, attackSeconds, melee,
                    reach ?? Poe2AnimationClock.Reach.Default, near);
                if (t is null) return (null, gap);
                if (first is null) first = t;
                else if (Math.Abs(first.ContactSeconds - t.ContactSeconds) > 1e-6 || Math.Abs(first.DurationSeconds - t.DurationSeconds) > 1e-6
                    || !SameTimes(first.SweepsSeconds, t.SweepsSeconds))
                    return (null, part == pool
                        ? $"{key}: its AOFiles time it differently and the object names none"
                        : $"{key} is a 'then' chain whose parts time it differently (Game_POE2_ACT_THEN_FIRST=0)");
                else
                {
                    if (!first.ContactsAt.SequenceEqual(t.ContactsAt)) first = first with { ContactAt = first.ContactAt == t.ContactAt ? t.ContactAt : null, ContactsAt = [] };
                    if (!first.ContactsUp.SequenceEqual(t.ContactsUp)) first = first with { ContactsUp = [] };
                }
            }
        return (first, null);
    }

    static bool SameTimes(IReadOnlyList<double?> a, IReadOnlyList<double?> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First is double x && p.Second is double y ? Math.Abs(x - y) <= 1e-6 : p.First is null && p.Second is null);

    // The pool entry the client plays: the requested duration is the clip's own length when the actor times its actions
    // by the animation (Monster.ot's action_attack_or_cast_time_uses_animation_length, or the skill's own: ByClip), else the attack time; the entries
    // whose duration and speed limits pass are drawn with the action's sequence. -1 when none passes.
    static int PickEntry(bool byClip, Entry[] pool, Clip?[] clips, ushort sequence, double attackSeconds)
    {
        var allowed = new (uint, bool)[pool.Length];
        for (int n = 0; n < pool.Length; n++)
        {
            var e = pool[n];
            double length = clips[n]!.Length / 1000.0, duration = byClip ? length : attackSeconds;
            double speed = duration > 0 ? length / duration : 1;
            bool ok = !(e.MinDuration is { } a && a > duration) && !(e.MaxDuration is { } b && duration >= b)
                && !(e.MinSpeed is { } c && c > speed) && !(e.MaxSpeed is { } d && speed >= d);
            allowed[n] = ((uint)Math.Max(0, Math.Round(e.Weight ?? 1)), ok);
        }
        return Poe2AnimationClock.Select(sequence, allowed);
    }

    /// <summary>
    /// How long the action that plays ACT key <paramref name="key"/> lasts on the client (seconds at action speed 1),
    /// whether or not its clip can time a hit: the picked clip's length when the variety times its actions by the
    /// animation, else <paramref name="attackSeconds"/>. Null when the variety, the key or a clip is unknown, or when the
    /// AOFiles disagree and <paramref name="model"/> names none.
    /// </summary>
    public double? ActionSeconds(string varietyId, string key, ushort sequence, string? model, double attackSeconds) =>
        PlayedClip(varietyId, key, sequence, model, attackSeconds)?.Seconds;

    /// <summary>The same with the clip (of several AOFiles, the first one's).</summary>
    public (Clip Clip, double Seconds)? PlayedClip(string varietyId, string key, ushort sequence, string? model, double attackSeconds)
    {
        if (!Known(varietyId, out var v) || ActOf(v, PlayedKey(v, key) ?? key) is not { } k
            || k.Pool is not { Length: > 0 } pool) return null;
        var aos = model is not null && v.Aos.Contains(model, StringComparer.OrdinalIgnoreCase) ? [model] : v.Aos;
        (Clip Clip, double Seconds)? played = null;
        bool byClip = ByClip(varietyId, v, key);
        // A `then` chain's first part (ThenFirstPart), else every part must agree, as in Swing.
        foreach (var part in TimedParts(pool, k))
            foreach (var ao in aos)
            {
                var clips = part.Select(e => ClipOf(ao, e.Clip)).ToArray();
                if (clips.Any(c => c is null)) return null;
                int pick = PickEntry(byClip, part, clips, sequence, attackSeconds);
                if (pick < 0) return null;
                double s = byClip ? clips[pick]!.Length / 1000.0 : attackSeconds;
                if (played is { } first && Math.Abs(first.Seconds - s) > 1e-6) return null;
                played ??= (clips[pick]!, s);
            }
        return played;
    }

    /// <summary>The clip an action plays, on its rig, and how long it lasts (seconds at action speed 1), whether or not its hit
    /// can be timed; null when the clips do not know it or its rigs or parts differ.</summary>
    public (string Ao, string Clip, double Seconds)? Played(string varietyId, string key, ushort sequence, string? model, double attackSeconds)
    {
        if (ActionSeconds(varietyId, key, sequence, model, attackSeconds) is not { } seconds) return null;
        Known(varietyId, out var known);
        var v = known!;
        bool byClip = ByClip(varietyId, v, key);
        var k = ActOf(v, PlayedKey(v, key) ?? key)!;
        var aos = model is not null && v.Aos.Contains(model, StringComparer.OrdinalIgnoreCase) ? [model] : v.Aos;
        var played = new HashSet<(string, string)>();
        foreach (var part in TimedParts(k.Pool!, k))
            foreach (var ao in aos)
                played.Add((ao, part[PickEntry(byClip, part, [.. part.Select(e => ClipOf(ao, e.Clip))], sequence, attackSeconds)].Clip));
        return played.Count == 1 ? (played.First().Item1, played.First().Item2, seconds) : null;
    }

    /// <summary>Every clip an ACT key may play for a variety, the parts of a `then` chain too.</summary>
    public IEnumerable<string> ClipNames(string varietyId, string key) =>
        Known(varietyId, out var v) && ActOf(v, PlayedKey(v, key) ?? key) is { } k
            ? (k.Pool ?? []).Concat((k.Then ?? []).SelectMany(p => p)).Select(e => e.Clip) : [];

    /// <summary>Whether a variety's actions last as long as their clips (false: the attack or cast time); true when it is unknown.</summary>
    public bool TimesByClip(string varietyId) => !Known(varietyId, out var v) || v.UsesAnimationLength;

    /// <summary>The same for the action that plays one animation key: the skill may say so where its monster does not (<see cref="Poe2SkillClipLength"/>).</summary>
    public bool TimesByClip(string varietyId, string key) => TimesByClip(varietyId) || Poe2SkillClipLength.Of(WithoutStance(varietyId), key);

    static bool ByClip(string varietyId, Variety v, string key) => v.UsesAnimationLength || Poe2SkillClipLength.Of(WithoutStance(varietyId), key);

    /// <summary>What <see cref="Swing"/>'s gap ends with when the clip's sweep never passes over the target.</summary>
    public const string NotCovered = "sweep does not cover the target's bearing";

    /// <summary>The events that are the blow of a melee clip with neither a contact nor a damage pattern, the likeliest first. By their names
    /// (inferred): the vulture's ground_peck, the Beast's stomp, the flicker's teleport, the end of a whirling leap.</summary>
    static readonly string[] BlowEvents = ["ground_peck", "stomp", "slash", "teleport", "hit_ground"];

    /// <summary>The blow of clips that have no such event either, read off what their .ao shows and plays (inferred): the forward slam's
    /// slam_forward.pet, the sound of the clones' throws.</summary>
    static readonly Dictionary<(string Ao, string Clip), int> ShownBlows = new()
    {
        [("Metadata/Monsters/RootSerpent/RootSerpent.ao", "slam_forward_01")] = 2079,
        [("Metadata/Monsters/Balbala/BalbalaSpirit.ao", "attack_ranged_01")] = 378,
        [("Metadata/Monsters/Balbala/BalbalaSpirit.ao", "attack_ranged_02")] = 400,
    };

    static int? BlowOf(string ao, string name, Clip clip) =>
        BlowEvents.Select(e => clip.Events?.GetValueOrDefault(e)).FirstOrDefault(e => e is { Length: > 0 }) is { } at ? at[0]
            : ShownBlows.TryGetValue((ao, name), out int ms) ? ms : null;

    readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string, string, int, int), bool> _ahead = new();

    /// <summary>
    /// Whether a melee of the variety can strike what it faces: not when every sweep of the clip it would play misses each cell ahead, from
    /// where the two bodies touch to <paramref name="cells"/> (a starfish's hind arms, the root serpent's slam behind it), unless the clip moves or turns its monster.
    /// True for a clip with a contact, or that is not known.
    /// </summary>
    public bool StrikesAhead(string varietyId, string key, ushort sequence, string? model, int cells, double attackSeconds, Poe2AnimationClock.Reach reach)
    {
        if (!Known(varietyId, out var v)) return true;
        // (It may have any of its models while the object names none.)
        if (model is null && v.Aos.Length > 1) return v.Aos.Any(ao => StrikesAhead(varietyId, key, sequence, ao, cells, attackSeconds, reach));
        if (Played(varietyId, key, sequence, model, attackSeconds) is not { } played || ClipOf(played.Ao, played.Clip) is not { Patterns: { Length: > 0 } patterns } clip
            || clip.Events?.ContainsKey("contact") == true || clip.Moves is { Length: > 0 } || clip.Turns is { Length: > 0 }) return true;
        int bodies = Math.Max(1, reach.AttackerSize + reach.Target.Size);
        return _ahead.GetOrAdd((varietyId, played.Ao, played.Clip, cells, reach.Target.Size), _ => patterns.Any(p => Poe2AnimationClock.Unported(p) is not null
            || Enumerable.Range(bodies, Math.Max(1, cells - bodies + 1)).Any(d => Poe2AnimationClock.SweepProgress(p, (0, d), (0, d), reach.ActorScale, reach) is not null)));
    }

    /// <summary>Whether the client plays nothing at all for an action of the variety: its ACT has neither the key nor a fallback.</summary>
    public bool PlaysNothing(string varietyId, string key) =>
        FallbacksEnabled && Known(varietyId, out var v) && ActOf(v, PlayedKey(v, key) ?? key)?.Pool is not { Length: > 0 };

    (SwingTiming?, string?) SwingOn(Variety v, bool byClip, string ao, string key, Entry[] pool, ushort sequence, int? entryIndex, (double X, double Y) facing,
        (double X, double Y) target, double attackSeconds, bool melee, Poe2AnimationClock.Reach reach, bool near)
    {
        var clips = pool.Select(e => ClipOf(ao, e.Clip)).ToArray();
        if (clips.Any(c => c is null)) return (null, $"{key}: clip missing in {ao}");
        int pick = entryIndex ?? PickEntry(byClip, pool, clips, sequence, attackSeconds);
        if (pick < 0) return (null, $"{key}: no pool entry passes");
        var entry = pool[pick];
        var clip = clips[pick]!;
        double period = byClip ? clip.Length / 1000.0 : attackSeconds;
        int? contactMs = null;
        int[] allContacts = [];
        int?[] sweepsMs = [];
        string source;
        // The clip's "contact" event first: the strike frame the animator set, which the client fires as the swing's
        // gameplay event (live 2026-11-30, scripts/re/frida/poe2-hit-timing.js: UrchinHag1's attack_01 contact at 697 ms,
        // fired 697-698 ms into the action). Without one, a melee clip's sweep reaching the target. The offsets scale by
        // the action's +0x588 (0x141a18e21: the Melee component data's own scale when its .ot sets one, else the actor's
        // scale), taken as the actor's.
        if (clip.Events?.GetValueOrDefault("contact") is { Length: > 0 } contacts)
        {
            contactMs = contacts[0];
            allContacts = contacts;
            source = "contact";
        }
        else if (melee && clip.Patterns is { Length: > 0 } patterns)
        {
            // The first hit is the earliest of the clip's patterns, so every pattern must be timed: one the server cannot
            // time could hit first.
            if (patterns.Select(Poe2AnimationClock.Unported).FirstOrDefault(r => r is not null) is { } unported)
                return (null, $"{key}: {entry.Clip}'s damage pattern {unported}");
            sweepsMs = [.. patterns.Select(p => Poe2AnimationClock.SweepProgress(p, facing, target, reach.ActorScale, reach) is { } progress
                && Poe2AnimationClock.FractionAt(p.Keys, progress) is { } fraction ? (int)Math.Round(fraction * clip.Length) : (int?)null)];
            contactMs = sweepsMs.Min();
            source = "sweep";
            if (contactMs is null)
            {
                if (!near) return (null, $"{key}: {entry.Clip}'s {NotCovered}");
                contactMs = patterns.Min(p => Poe2AnimationClock.FractionAt(p.Keys, Poe2AnimationClock.NearestProgress(p, facing, target, reach.ActorScale, reach)) is { } fraction
                    ? (int)Math.Round(fraction * clip.Length) : (int?)null);
                if (contactMs is null) return (null, $"{key}: {entry.Clip}'s {NotCovered}");
                source = "near";
                sweepsMs = [];
            }
        }
        else if (melee && BlowOf(ao, entry.Clip, clip) is { } blow) (contactMs, source) = (blow, "blow");
        else return (null, $"{key}: {entry.Clip} has no contact event{(melee ? " and no damage pattern" : "")}");
        bool clamped = _animations.TryGetValue(key, out var row)
            ? v.SlowToIdle == true && !row.Second || Poe2AnimationClock.AlwaysClamped(row.Row)
            : v.SlowToIdle == true;
        int? slowBegin = clip.Slow is { Length: 2 } s ? s[0] : null, slowEnd = clip.Slow is { Length: 2 } s2 ? s2[1] : null;
        double? SecondsAt(int ms) =>
            Poe2AnimationClock.EventSeconds(clip.Length, ms, period, clamped, slowBegin, slowEnd, entry.AttackTime, entry.MaxSlowTime);
        if (SecondsAt(contactMs.Value) is not { } contact)
            return (null, $"{key}: {entry.Clip} cannot be timed");
        double busy = clamped && period < clip.Length / 1000.0 ? clip.Length / 1000.0 : period;
        var each = new List<double> { contact };
        foreach (int ms in allContacts.Skip(1))
            if (SecondsAt(ms) is { } t)
                each.Add(t);
        return (new SwingTiming(ao, entry.Clip, clip.Length, contact, Math.Max(busy, period), source)
        {
            ContactsSeconds = each, SweepsSeconds = [.. sweepsMs.Select(ms => ms is int at ? SecondsAt(at) : null)],
            SweepSets = source == "sweep" ? [.. clip.Patterns!.Select(p => p.Set)] : [],
            SweepExcludes = source == "sweep" ? [.. clip.Patterns!.Select(p => p.Excludes)] : [],
            ContactAt = source == "contact" ? clip.Strike(0) : null,
            ContactsAt = source == "contact" && clip.ContactAt is { } places ? [.. places.Select((_, n) => clip.Strike(n))] : [],
            ContactsUp = source == "contact" ? clip.ContactUp ?? [] : [],
        }, null);
    }

    /// <summary>
    /// The startup report: for every variety with a Melee key, whether every entry of its pool (the monsters' actions
    /// carry their own sequences, so any entry can play) is timed, a target <paramref name="targetCells"/> straight
    /// ahead: by a sweep (any entry timed by its damage pattern), by contact events only, or a gap (the first entry's
    /// reason), and the gaps counted by reason (the reason's text after the clip name).
    /// </summary>
    public (int Varieties, int Sweep, int Contact, Dictionary<string, int> Gaps) MeleeCoverage(double targetCells = 6)
    {
        int n = 0, sweep = 0, contact = 0;
        var gaps = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, v) in _varieties)
        {
            if (!v.Acts.TryGetValue("Melee", out var k)) continue;
            n++;
            string? gap = null;
            bool swept = false;
            for (int e = 0; e < Math.Max(1, k.Pool?.Length ?? 0) && gap is null; e++)
            {
                var (t, g) = Swing(id, "Melee", 0xffff, e, null, (0, targetCells), (0, targetCells), 1, melee: true);
                gap = g;
                swept |= t?.Source == "sweep";
            }
            if (gap is null)
            {
                if (swept) sweep++;
                else contact++;
                continue;
            }
            string reason = gap.Contains(": ") ? gap[(gap.IndexOf(": ", StringComparison.Ordinal) + 2)..] : gap;
            reason = System.Text.RegularExpressions.Regex.Replace(reason, @"^\S+('s)? ", "");
            gaps[reason] = gaps.GetValueOrDefault(reason) + 1;
        }
        return (n, sweep, contact, gaps);
    }

    // ---- Gaps ---------------------------------------------------------------------------------------------------------

    static readonly ConcurrentDictionary<string, string> Gaps = new(StringComparer.Ordinal);

    /// <summary>Where gap lines go (the Gateway's console; null: nowhere).</summary>
    public static Action<string>? Log { get; set; }

    /// <summary>Records a gap once per <paramref name="what"/> (variety and key); the first time it is logged.</summary>
    public static void NoteGap(string what, string reason)
    {
        if (Gaps.TryAdd(what, reason)) Log?.Invoke($"[poe2] animation clock gap: {what}: {reason}");
    }

    /// <summary>The gaps met so far, by variety and key.</summary>
    public static IReadOnlyDictionary<string, string> GapsSeen => Gaps;
}
