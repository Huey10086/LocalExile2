using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GameServer.Core.World;

/// <summary>Optional offline view of the client's catalogue. The caller owns the input and the output.
/// This does not access the client's cache or change server-side purchase eligibility.</summary>
public static class Poe2OfflineShopCatalogue
{
    internal static bool IsHideout(string id) => id is
        "MembraneHideout" or "RedQueensChambersHideout" or "BlackCathedralHideout" or "ChaosHideout" or
        "TranscendentHideout" or "HourglassHideout" or "MonolithHideout" or "CanopyHideout" or "TwistedHideout" or
        "VastiriPlainsHideout" or "MausoleumHideout" or "CivicSquareHideout" or "AlpinePlateauHideout";

    public static bool Hidden(string id)
    {
        if (id == "GuildMemberSlotBundle") return true;
        string product = id.StartsWith("Guild", StringComparison.Ordinal) ? id[5..] : id;
        return IsHideout(product) || product == "HideoutMusicPlayer";
    }

    /// <summary>Return a filtered copy, or null if unchanged. Keep skin transfers visible.
    /// Only catalogue entries and their variants are filtered. Never edit the contents of a bundle.</summary>
    public static byte[]? Filter(ReadOnlySpan<byte> utf8, out int removed)
    {
        if (utf8.StartsWith("\uFEFF"u8)) utf8 = utf8[3..];
        if (JsonNode.Parse(utf8) is not JsonObject root || root["data"] is not JsonArray rows)
            throw new JsonException("Expected a catalogue with a data array.");
        removed = FilterRows(rows);
        if (removed == 0) return null;
        if (rows.Count == 0) throw new JsonException("Refusing to stage an empty catalogue.");
        return JsonSerializer.SerializeToUtf8Bytes(root, new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    private static int FilterRows(JsonArray rows)
    {
        int removed = 0;
        for (int i = rows.Count - 1; i >= 0; --i)
        {
            if (rows[i] is not JsonObject row || row["id"] is not JsonValue key ||
                !key.TryGetValue<string>(out var id) || string.IsNullOrWhiteSpace(id))
                throw new JsonException("Expected a shop item ID.");
            if (Hidden(id))
            {
                rows.RemoveAt(i);
                removed++;
            }
            else if (row["variants"] is JsonArray variants && variants.Count != 0)
            {
                removed += FilterRows(variants);
                if (variants.Count == 0) rows.RemoveAt(i);
            }
        }
        return removed;
    }
}
