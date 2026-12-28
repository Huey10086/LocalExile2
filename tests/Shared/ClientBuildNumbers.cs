namespace GameServer.Core.Tests;

/// <summary>A number of the game's data that client 1.0.1 changed: the tests run with either build's data.</summary>
static class ClientNumbers
{
    public static T By<T>(T on100, T on101) => Protocol.Poe2Build.Is101 ? on101 : on100;
}
