using System.Net.Sockets;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

partial class Program
{
    // Whether Auth, which writes every character, knows the same fields of the save as this Gateway (SaveFields): one line in the log when
    // it does not. Beside the start, which does not wait for it; an Auth that starts later is asked when it is there.
    static void StartPoe2SaveFieldsCheck(CancellationToken stop) => Task.Run(async () =>
    {
        try
        {
            if (await Poe2SaveFieldsCheck(InstanceControl.Port, TimeSpan.FromSeconds(2), stop) is { } line) Console.WriteLine($"[gateway] {line}");
        }
        catch (OperationCanceledException) { }
    });

    // The players this Gateway's last run had in Auth's instances are gone. After a crash nothing told Auth so, and it kept those
    // instances for ever. No Auth yet: one that starts later has no instances from before.
    internal static async Task TellPoe2AuthOfStart(int port)
    {
        var told = await InstanceControl.CallAsync(new ControlRequest { Op = "gateway_started" }, port);
        if (!told.Ok) Console.WriteLine($"[gateway] Auth was not told of the start ({told.Error}): right when it is not running yet");
    }

    internal static async Task<string?> Poe2SaveFieldsCheck(int port, TimeSpan again, CancellationToken stop)
    {
        while (true)
        {
            bool there = false;
            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync("127.0.0.1", port, stop);
                there = true;
            }
            catch (SocketException) { }
            if (there)
            {
                var answer = await InstanceControl.CallAsync(new ControlRequest { Op = "save_fields", Build = SaveFields.Build, SaveFields = [.. SaveFields.Known] }, port, stop);
                // An older Auth refuses the question with a reason; one that is just going away gives none of its own.
                if (answer.Ok || answer.Error?.StartsWith("unknown", StringComparison.Ordinal) == true)
                    return SaveFields.Difference("this Gateway", "Auth", answer.Build, answer.SaveFields);
            }
            await Task.Delay(again, stop);
        }
    }
}
