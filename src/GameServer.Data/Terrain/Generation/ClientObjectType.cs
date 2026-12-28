namespace GameServer.Data.Terrain.Generation;

/// <summary>What the client's type loader takes from an object type's .ot and the ones it extends that matters for the ground.</summary>
/// <param name="Created">The client makes it itself from a room or tile line (<see cref="DoodadStage"/>).</param>
/// <param name="Static">Positioned's <c>static</c>: no body; its model's Hull closes the ground (<see cref="ObjectHull"/>).</param>
/// <param name="Size">Positioned's object_size of a <c>blocking</c> type, else null.</param>
/// <param name="Switched">It has a TriggerableBlockage.</param>
/// <param name="Model">Its Animated's, for an object placed without one.</param>
public sealed record ClientObjectType(bool Created, bool Static, int? Size, bool Switched, string? Model)
{
    /// <summary>The model whose Hull closes the ground once the client has the object, or null: static, not made by the client itself, without a
    /// TriggerableBlockage.</summary>
    public string? Closing(string? own) => !Created && Static && !Switched && (own is { Length: > 0 } ? own : Model) is { } model && !model.Contains(';') ? model : null;

    public static ClientObjectType Read(Func<string, string?> text, string type)
    {
        bool? noSerialise = null, clientOnly = null, serverOnly = null;
        bool league = false, found = false, isStatic = false, switched = false;
        string? model = null;
        bool? blocking = null;
        int? size = null;
        string? t = type;
        // The .ot and the ones it extends, nearest first: the first value of a key wins.
        for (int depth = 0; t is { Length: > 0 } && t != "nothing" && depth < 16; depth++)
        {
            var file = text(t + ".ot");
            if (file is null) break;
            found = true;
            var lines = TerrainText.Lines(file).Select(l => l.Trim()).ToList();
            // A component is a top-level block (the client section's blocks are one level down).
            int braces = 0;
            string block = "";
            foreach (var l in lines)
            {
                if (braces == 0 && l.Length > 0 && l != "{" && l != "}") block = l;
                if (braces == 1 && block == "Positioned" && l.Replace(" ", "").Replace("\t", "") == "static=true") isStatic = true;
                if (braces == 0 && block == "TriggerableBlockage") switched = true;
                if (braces == 1 && block == "Animated" && model is null && l.StartsWith("animated_object", StringComparison.Ordinal)) model = l.Split('"').ElementAtOrDefault(1);
                if (braces == 1 && block == "Positioned" && size is null && l.Replace(" ", "").Replace("\t", "") is var kv
                    && kv.StartsWith("object_size=", StringComparison.Ordinal) && int.TryParse(kv["object_size=".Length..], out int sz)) size = sz;
                if (braces == 1 && block == "Positioned" && blocking is null && l.Replace(" ", "").Replace("\t", "") is var bv
                    && bv.StartsWith("blocking=", StringComparison.Ordinal)) blocking = bv == "blocking=true";
                braces += l.Count(c => c == '{') - l.Count(c => c == '}');
            }
            foreach (var l in lines.Select(l => l.Replace(" ", "").Replace("\t", "")))
            {
                if (l.StartsWith("no_serialise=", StringComparison.Ordinal)) noSerialise ??= l.EndsWith("=true", StringComparison.Ordinal);
                else if (l.StartsWith("client_only=", StringComparison.Ordinal)) clientOnly ??= l.EndsWith("=true", StringComparison.Ordinal);
                else if (l.StartsWith("server_only=", StringComparison.Ordinal)) serverOnly ??= l.EndsWith("=true", StringComparison.Ordinal);
                else if (l.StartsWith("league_category=", StringComparison.Ordinal)) league = true;
            }
            t = lines.Where(l => l.StartsWith("extends ", StringComparison.Ordinal))
                .Select(l => TerrainText.Tokenize(l).Skip(1).FirstOrDefault().Text).FirstOrDefault();
        }
        string name = type[(type.LastIndexOf('/') + 1)..];
        bool created = found && name != "DoodadLayerDoodad" && !league && (noSerialise == true || clientOnly == true) && serverOnly != true;
        return new(created, isStatic, blocking == true ? size ?? 0 : null, switched, model);
    }
}
