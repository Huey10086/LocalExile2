using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>What makes a monster's attacks and walk faster or slower than its variety's row (data/poe2/monster-speeds.json,
/// scripts/re/poe2/monster_speeds.py): an attack's own speed, a variety's, and its walk's by stance.</summary>
public sealed class Poe2MonsterSpeeds(IReadOnlyDictionary<string, int> skills, IReadOnlyDictionary<string, int> attack, IReadOnlyDictionary<string, int[]> stances,
    IReadOnlyDictionary<int, int>? rows = null)
{
    public const string DefaultPath = "data/poe2/monster-speeds.json";

    /// <summary>Whether they count (env <c>Game_POE2_MONSTER_SPEEDS</c>, on unless "0").</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_SPEEDS") != "0";

    sealed record File_(Dictionary<string, int>? Skills, Dictionary<int, int>? Rows, Dictionary<string, int>? Attack, Dictionary<string, int[]>? Stances);

    public static readonly Poe2MonsterSpeeds Empty = new(new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int[]>());

    /// <summary>active_skill_attack_speed_+%_final of an attack by this variety, percent: the skill's own (GrantedEffects Id) and the variety's, added.
    /// (Recorded on the official server, 27 Dec 2026: the sling urchin's shot, -24 and -10, plays at 0.66.)</summary>
    public int Attack(string? variety, string? effect) => !Enabled ? 0
        : (effect is null ? 0 : skills.GetValueOrDefault(effect)) + (variety is null ? 0 : attack.GetValueOrDefault(variety));

    /// <summary>The skill's part of <see cref="Attack"/>: only an attack with one needs a speed in its record.</summary>
    public int Skill(string? effect) => !Enabled || effect is null ? 0 : skills.GetValueOrDefault(effect);

    /// <summary>The same by the skill's GrantedEffects row (a variety's plain attack and its shot).</summary>
    public int Attack(string? variety, int row) => !Enabled ? 0 : Attack(variety, null) + (rows?.GetValueOrDefault(row) ?? 0);

    /// <summary>What an attack's record carries for it: the whole speed, as the official server's does (recorded: Lightning Rod's 20 % with 18 %
    /// increased is 42). The client asks the record first and the monster only without one (0x141c175b0, build 27491293).</summary>
    public IReadOnlyList<(uint Key, int Value)> Record(string? variety, string? effect) => Skill(effect) == 0 ? []
        : [(Poe2AttackTime.MainHandAttackSpeedStat, Attack(variety, effect)), (Poe2AttackTime.OffHandAttackSpeedStat, Attack(variety, effect))];

    /// <summary>Such a record with the monster's own increased attack speed in it.</summary>
    public static IReadOnlyList<(uint Key, int Value)>? Faster(IReadOnlyList<(uint Key, int Value)>? record, int increased) => record is null || increased == 0 ? record
        : [.. record.Select(s => s.Key == Poe2AttackTime.MainHandAttackSpeedStat || s.Key == Poe2AttackTime.OffHandAttackSpeedStat
            ? (s.Key, Told(increased, s.Value)) : s)];

    /// <summary>stance_movement_speed_+%_final of a variety in "stance&lt;n&gt;" (null: stance1), percent.</summary>
    public int Walk(string? variety, string? stance)
    {
        if (!Enabled || variety is null || !stances.TryGetValue(variety, out var all)) return 0;
        int n = stance is ['s', 't', 'a', 'n', 'c', 'e', .. var digits] && int.TryParse(digits, out int own) ? own : 1;
        return n >= 1 && n <= all.Length ? all[n - 1] : 0;
    }

    /// <summary>main_hand_attack_speed_+% as the client is told it: the increased speed with the final one on it, one whole percent.</summary>
    public static int Told(int increased, int final) =>
        final == 0 ? increased : (int)Math.Round((100 + increased) * (1 + final / 100.0) - 100, MidpointRounding.AwayFromZero);

    static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static Poe2MonsterSpeeds Parse(string json) =>
        JsonSerializer.Deserialize<File_>(json, Options) is { } f ? new(f.Skills ?? [], f.Attack ?? [], f.Stances ?? [], f.Rows) : Empty;

    public static Poe2MonsterSpeeds Load(string path = DefaultPath) => File.Exists(path) ? Parse(File.ReadAllText(path)) : Empty;

    static readonly Lazy<Poe2MonsterSpeeds> Shared = new(() => Load());

    static Poe2MonsterSpeeds? _given;

    /// <summary>The table at <see cref="DefaultPath"/>, loaded once (a test may give another).</summary>
    public static Poe2MonsterSpeeds Default { get => _given ?? Shared.Value; set => _given = value; }
}
