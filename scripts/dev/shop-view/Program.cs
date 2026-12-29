using GameServer.Core.World;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: ShopView <source.json> <new-offline-copy.json>");
    return 2;
}

try
{
    byte[] input = File.ReadAllBytes(args[0]);
    byte[] output = Poe2OfflineShopCatalogue.Filter(input, out int hidden) ?? input;
    // Never overwrite an existing file, including a source alias or the live cache.
    using var file = new FileStream(args[1], FileMode.CreateNew, FileAccess.Write, FileShare.None);
    file.Write(output);
    Console.WriteLine($"Hidden offers: {hidden}. Source preserved.");
    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
