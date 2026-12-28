using System.Text.Json;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a test has shown of a support: called after the test's last assertion, and written beside the file of
/// Game_POE2_SUPPORT_LEDGER_OUT for scripts/re/poe2/support_ledger.py. A stat a support does not have is an error, so that a
/// proof cannot stand for a name.</summary>
static class SupportProof
{
    static readonly object Gate = new();

    /// <summary>The ledger's file (Game_POE2_SUPPORT_LEDGER_OUT; a folder: ledger.json in it, so that a run elsewhere can give back
    /// the ledger and its proofs together), or null.</summary>
    public static string? Ledger => Environment.GetEnvironmentVariable("Game_POE2_SUPPORT_LEDGER_OUT") is not { Length: > 0 } path ? null
        : path[^1] is '/' or '\\' || Directory.Exists(path) ? Path.Combine(Directory.CreateDirectory(path).FullName, "ledger.json") : path;

    /// <summary>The mana cost of the support, beside its stats (support_ledger.py).</summary>
    public const string Cost = "(cost multiplier)";

    /// <summary>At its first level.</summary>
    public static void Of(string support, params string[] stats) => At(support, 1, stats);

    /// <summary>At the level given; the ledger wants the first and the last where a value depends on it.</summary>
    public static void At(string support, int level, params string[] stats)
    {
        var gem = PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SupportKind && g.Name == support)
            .OrderByDescending(g => g.SupportData?.Obtainable == true).First();   // the one a player can have, of several with a name
        Assert.All(stats.Where(s => s != Cost), s => Assert.Contains(s, gem.SupportData!.At(level)!.Stats.Keys));
        if (Ledger is not { } file) return;
        lock (Gate)
            File.AppendAllText(file + ".proofs", JsonSerializer.Serialize(new { gem.Row, gem.Name, Level = level, Stats = stats }) + "\n");
    }
}
