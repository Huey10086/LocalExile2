using System.Runtime.CompilerServices;

namespace GameServer.Core.Tests;

static class TestEnvironment
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        // Most tests compare whole messages in the moment their objects are made, where Game_POE2_OBJECTS_AT_END gives each the header of the frame's end.
        // They keep the plain header; NewObjectsPoe2Tests turns the rule on and looks at it, and the Gateway tests run with it.
        GameServer.Core.Protocol.Instance.InstanceProtocolPoe2.ObjectsAtEnd = false;
    }
}
