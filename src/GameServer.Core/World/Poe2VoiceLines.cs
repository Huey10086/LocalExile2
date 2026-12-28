using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>How long the bosses' attacks speak (data/poe2/voice-lines.json, scripts/re/poe2/voice_lines.py): the client plays a boss's lines
/// itself, by the clip or the skill of his action, so the server only knows from the data that one runs.</summary>
public sealed class Poe2VoiceLines
{
    public const string DefaultPath = "data/poe2/voice-lines.json";

    /// <summary>The lines one clip or skill can start.</summary>
    /// <param name="From">When the line starts, in ms after the action.</param>
    /// <param name="Longest">The longest of the lines the client picks from (ms).</param>
    /// <param name="Priority">NPCTextAudio's: a line stops the speaker's running one of the same priority or a lower one.</param>
    /// <param name="Chance">How often one plays at all, percent.</param>
    /// <param name="Name">The NPCTextAudio row the client starts from (which of its numbered ones it plays, only the client knows).</param>
    public sealed record Line(int From, int Longest, int Priority, int Chance = 100, string Name = "-");

    public static Poe2VoiceLines Empty { get; } = new([]);

    static readonly Lazy<Poe2VoiceLines> LoadedOnce = new(() => Load());
    public static Poe2VoiceLines Shared => LoadedOnce.Value;

    readonly Dictionary<(string Variety, bool Clip, string Name), Line> _lines;

    Poe2VoiceLines(Dictionary<(string, bool, string), Line> lines) => _lines = lines;

    public int Count => _lines.Count;

    /// <summary>The line a boss's skill (GrantedEffects Id) or one of the clips it plays starts, the one that is over last; null: none.</summary>
    public Line? Of(string variety, string? effect, IEnumerable<string> clips)
    {
        if (_lines.Count == 0) return null;
        var line = effect is null ? null : _lines.GetValueOrDefault((variety, false, effect));
        foreach (string clip in clips)
            if (_lines.TryGetValue((variety, true, clip), out var other) && (line is null || other.From + other.Longest > line.From + line.Longest)) line = other;
        return line;
    }

    public static Poe2VoiceLines Load(string path = DefaultPath) => File.Exists(path) ? Parse(File.ReadAllText(path)) : Empty;

    public static Poe2VoiceLines Parse(string json)
    {
        var lines = new Dictionary<(string, bool, string), Line>();
        using var file = JsonDocument.Parse(json);
        foreach (var variety in file.RootElement.GetProperty("varieties").EnumerateObject())
            foreach (var kind in variety.Value.EnumerateObject())
                foreach (var of in kind.Value.EnumerateObject())
                {
                    int Of(string name) => of.Value.GetProperty(name).GetInt32();
                    // (A line with no chance never plays.)
                    if (Of("chance") > 0) lines[(variety.Name, kind.Name == "clips", of.Name)] = new(Of("ms") - Of("longest"), Of("longest"), Of("priority"), Of("chance"),
                        of.Value.TryGetProperty("line", out var row) ? row.GetString() ?? "-" : "-");
                }
        return new(lines);
    }
}
