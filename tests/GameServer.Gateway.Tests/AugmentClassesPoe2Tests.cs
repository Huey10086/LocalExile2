using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Runes, soul cores and idols from the cursor into the clicked socket, with the extracted tables: every item
/// class with augment sockets, and saves whose items already carry some.</summary>
[Collection("Private campaign")]
public sealed class AugmentClassesPoe2Tests(ITestOutputHelper output)
{
    sealed class RealDataFactAttribute : FactAttribute { public RealDataFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    const uint Main = 1;

    static string Stage(string path) => LocalStage.Of(path);

    [RealDataFact]
    public void Every_item_class_takes_its_augments_into_the_clicked_socket_and_keeps_them()
    {
        var types = Poe2Items.Load(Stage(Poe2Items.DefaultPath));
        var data = Poe2CraftingData.Load(Stage(Poe2CraftingData.DefaultPath));
        var cores = data.SoulCores.Select(c => (Core: c, Type: types.GetValueOrDefault(c.Id)))
            .Where(c => c.Type is { Socketable: not null } && Item.CanSerialize(c.Type.Components)).ToList();
        Assert.NotEmpty(cores);
        var hosts = types.Values.Where(t => t.Components.Contains("Sockets") && t.Components.Contains("Mods") && t.RuneSockets > 0
            && !Poe2Items.IsBejewelled(t) && Item.CanSerialize(t.Components)).GroupBy(t => t.ClassName).Select(g => g.First()).ToList();
        Assert.True(hosts.Count > 20, $"{hosts.Count} classes");

        InstanceSessionPoe2 Enter(IEnumerable<SavedItem> items)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), itemTypes: types, items: [.. items]) { CraftingData = data };
            s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
            return s;
        }
        // Runes that need more than an empty socket. The Masterwork Rune raises the augment in the clicked socket a tier and is never in one
        // itself (an empty one: SocketErrorNoAugmentToUpgrade, client 0x142b6f900); the runes of Aldur transform modifiers, which these items
        // do not have (ItemErrorRuneConvertNoModToConvert, 0x142b706d0). Both are refused here; what they do: TattoosPoe2Tests, AldurRunesPoe2Tests.
        static bool NeedsMore(string id) => id == Poe2Crafting.MasterworkRune || id.Contains("/RuneConvert", StringComparison.Ordinal);
        // Cadigan's Epiphany takes every socket away for a jewel socket (0x142b70a60), so nothing of the old ones is kept.
        cores.RemoveAll(c => c.Core.Id == Poe2Crafting.JewelSocketRune);
        foreach (var host in hosts)
        {
            // item-types.json (what a socketed augment gives) and crafting.json (what may go in) are two generators' files.
            var fitting = cores.Where(c => Poe2ItemProperties.SocketedStats(c.Type!, host).Count > 0 && !NeedsMore(c.Core.Id)).Select(c => c.Type!).ToList();
            var refused = cores.Where(c => Poe2ItemProperties.SocketedStats(c.Type!, host).Count == 0).Select(c => c.Type!).Take(1)
                .Concat(cores.Where(c => NeedsMore(c.Core.Id)).Select(c => c.Type!));
            output.WriteLine($"{host.ClassName}: {fitting.Count} of {cores.Count} augments fit");
            Assert.True(fitting.Count >= 2, host.ClassName);
            var old = fitting[0];
            foreach (var augment in fitting.Skip(1).Concat(refused))
            {
                bool fits = fitting.Contains(augment);
                var session = Enter([new(Main, 0, 0, host.Hash, 1, Craft: new(Sockets: [old.Hash, 0])), new(Main, 10, 0, augment.Hash, 1)]);
                var before = session.MainInventory.Single(e => e.Item.TypeHash == host.Hash);
                Assert.Equal((old.Hash, 3), (before.Item.Sockets[0].Gem!.TypeHash, (int)before.Item.Sockets[0].Colour));
                session.Handle(Convert.FromHexString($"002A00{Main:X8}{session.MainInventory.Single(e => e.Item.TypeHash == augment.Hash).Id:X8}000000"), 0);
                var reply = session.Handle(Convert.FromHexString($"003900{Main:X8}{before.Id:X8}00000001FF0000"), 0);
                Assert.True(fits == reply.Count > 0, $"{augment.Id} into {host.ClassName}: {reply.Count} messages");
                Assert.Equal(fits, session.Held is null);
                var kept = Enter(session.SavedItems).MainInventory.Single(e => e.Item.TypeHash == host.Hash).Item;
                Assert.Equal([old.Hash, fits ? augment.Hash : 0u], kept.Sockets.Select(k => k.Gem?.TypeHash ?? 0));
                Assert.All(kept.Sockets, k => Assert.Equal(3, (int)k.Colour));
            }
        }
    }
}
